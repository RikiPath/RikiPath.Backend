using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using RikiPath.Application.EmailTemplates;
using RikiPath.Application.Helpers;
using RikiPath.Application.IClients;
using RikiPath.Application.IServices;
using RikiPath.Application.Requests.Homework;
using RikiPath.Application.Responses;
using RikiPath.Application.Responses.Homework;
using RikiPath.Application.Responses.Lessons;
using RikiPath.Domain;
using RikiPath.Domain.Entities;
using RikiPath.Domain.Enums;
using System.Net;
using System.Text.Json;

namespace RikiPath.Application.Services;

// PR #70: partial (HomeworkGradingService.cs, MentorHomeworkProgressService.cs của teammate). Chấm AI dùng
// IAiEssayGradingClient/IAiOcrClient thật (teammate); IHomeworkAiDraftGenerator giả lập cũ không còn được dùng.
public sealed partial class HomeworkService(
    IUnitOfWork unit,
    IClaimService claims,
    ILessonProgressService lessons,
    IFileStorageService? storage = null,
    IAiEssayGradingClient? grader = null,
    IAiOcrClient? ocr = null,
    IMentorGroupPolicyService? groupPolicies = null,
    ISpeechRecognitionClient? speechRecognition = null,
    IEmailService? emailService = null,
    IEmailTemplateService? emailTemplates = null,
    AppSettings? appSettings = null,
    ISidebarCounterNotifier? sidebarNotifier = null,
    INotificationService? notificationService = null,
    Microsoft.Extensions.Caching.Memory.IMemoryCache? memoryCache = null,
    Microsoft.AspNetCore.DataProtection.IDataProtectionProvider? dataProtection = null,
    Microsoft.Extensions.Logging.ILogger<HomeworkService>? logger = null,
    Microsoft.Extensions.Options.IOptions<AiRuntimeSettings>? aiRuntimeOptions = null)
{
    private static readonly TimeSpan VietnamOffset = TimeSpan.FromHours(7);
    private static readonly string[] SupportedLevels = ["N5", "N4", "N3", "N2", "N1"];

    public async Task<List<HomeworkLearner>> GetLearnersAsync(CancellationToken ct, bool includeAllBookings = false)
    {
        var mentorId = claims.GetUserClaim().Id;
        var enrollments = await unit.StudyCourses.Query()
            .Where(c => c.CohortId != null && (c.PaymentStatus == "Paid" || c.PaymentStatus == "PartiallyRefunded")
                && (c.Status == "Active" || c.Status == "Completed")
                && c.Cohort!.MentorId == mentorId && !c.Learner.IsDeleted)
            .OrderByDescending(c => c.StartsAt ?? c.Cohort!.StartsAt)
            .ThenByDescending(c => c.Id)
            .Select(c => new HomeworkLearner(
                c.LearnerId,
                (c.Learner.FirstName + " " + c.Learner.LastName).Trim(),
                c.CohortId!.Value,
                c.StartsAt ?? c.Cohort!.StartsAt,
                null))
            .ToListAsync(ct);
        return (includeAllBookings ? enrollments : enrollments.DistinctBy(c => c.LearnerId))
            .OrderBy(c => c.LearnerName).ToList();
    }

    public async Task<List<HomeworkCatalogItem>> GetCatalogAsync(string? level, string? search, int page, CancellationToken ct,
        string? skill = null)
    {
        var query = VisibleLessons();
        if (!string.IsNullOrWhiteSpace(level))
        {
            var code = level.Trim().ToUpperInvariant();
            query = query.Where(lesson => lesson.CertificateLevel.Code == code);
        }
        if (!string.IsNullOrWhiteSpace(skill))
        {
            var code = skill.Trim().ToUpperInvariant();
            if (code is not ("VOCABULARY" or "KANJI" or "GRAMMAR" or "READING" or "LISTENING" or "WRITING" or "SPEAKING"))
                return [];
            query = query.Where(lesson => lesson.LanguageSkill.Code == code);
        }
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim().ToLowerInvariant();
            query = query.Where(lesson => lesson.Title.ToLower().Contains(term));
        }

        var pageSize = 20;
        var items = await query.OrderBy(lesson => lesson.CertificateLevel.SortOrder)
            .ThenBy(lesson => lesson.SortOrder).ThenBy(lesson => lesson.Id)
            .Skip((Math.Clamp(page, 1, 10000) - 1) * pageSize).Take(pageSize)
            .Select(lesson => new HomeworkLesson(lesson.Id, lesson.Title, lesson.CertificateLevel.Code,
                lesson.LanguageSkill == null ? string.Empty : lesson.LanguageSkill.Name)).ToListAsync(ct);
        var lessonIds = items.Select(lesson => lesson.Id).ToArray();
        var exercises = await UsableExercises().Where(exercise => exercise.LessonId.HasValue && lessonIds.Contains(exercise.LessonId.Value))
            .OrderBy(exercise => exercise.SortOrder).ThenBy(exercise => exercise.Id)
            .Select(exercise => new
            {
                LessonId = exercise.LessonId!.Value,
                Item = new HomeworkExercise(exercise.Id,
                exercise.Title, exercise.Description, exercise.Questions!.Count(question => !question.IsDeleted), null)
            })
            .ToListAsync(ct);
        var byLesson = exercises.ToLookup(exercise => exercise.LessonId, exercise => exercise.Item);
        return items.Select(lesson => new HomeworkCatalogItem(lesson, byLesson[lesson.Id].ToList())).ToList();
    }

    public async Task<ApiResponse<int>> CreateAsync(CreateHomeworkRequest request, CancellationToken ct)
    {
        if (!request.CohortId.HasValue)
            return ApiResponse<int>.Fail("Vui lòng chọn lớp học nhóm để giao bài tập.", HttpStatusCode.BadRequest, "COHORT_REQUIRED");

        var batch = await CreateCohortAssignmentsAsync(request.CohortId.Value, request, ct);
        return batch.IsSuccess && batch.Result is { Count: > 0 } ids
            ? ApiResponse<int>.Created(ids[0])
            : ApiResponse<int>.Fail(batch.ErrorMessage ?? "Không thể giao bài tập cho lớp nhóm.", (HttpStatusCode)batch.StatusCode, batch.ErrorCode, errors: batch.Errors);
    }

    public async Task<ApiResponse<List<int>>> CreateCohortAssignmentsAsync(int cohortId, CreateHomeworkRequest request, CancellationToken ct,
        HomeworkCreateExtras? extras = null)
    {
        var user = claims.GetUserClaim();
        if (user.Role != Role.Mentor)
            return ApiResponse<List<int>>.Fail("Chỉ Giáo viên mới được giao bài tập.", HttpStatusCode.Forbidden);

        var cohort = await unit.StudyCohorts.Query().AsNoTracking()
            .Include(c => c.GroupPolicy)
            .Include(c => c.Enrollments).ThenInclude(e => e.Sessions)
            .Include(c => c.Sessions).ThenInclude(s => s.Availability).ThenInclude(a => a.GroupPolicy)
            .AsSplitQuery()
            .FirstOrDefaultAsync(c => c.Id == cohortId, ct);
        if (cohort is null)
            return ApiResponse<List<int>>.NotFound("Không tìm thấy lớp nhóm.");
        if (cohort.MentorId != user.Id)
            return ApiResponse<List<int>>.Fail("Bạn chỉ được giao bài tập cho lớp nhóm do mình phụ trách.", HttpStatusCode.Forbidden);
        if (cohort.Status is "Cancelled" or "Draft")
            return ApiResponse<List<int>>.Fail("Lớp học đã bị hủy hoặc chưa mở; không thể giao bài tập.", HttpStatusCode.Conflict);
        if (cohort.Status == "Completed")
            return ApiResponse<List<int>>.Fail(ClassRecordLock.Message, HttpStatusCode.Conflict, ClassRecordLock.ErrorCode);

        var validSessions = cohort.Sessions
            .Where(s => s.Availability is not null
                && s.Availability.IsApproved
                && !s.Availability.IsDeleted
                && s.Availability.RejectedAt == null)
            .OrderBy(s => s.Availability.StartTime)
            .ToList();
        var firstValidSessionStartUtc = BusinessDateHelper.EnsureUtc(
            validSessions.FirstOrDefault()?.Availability.StartTime ?? cohort.StartsAt);
        var activeEnrollments = cohort.Enrollments
            .Where(e => e.PaymentStatus is "Paid" or "PartiallyRefunded" && e.Status == "Active")
            .ToList();
        var confirmedLearnerCount = activeEnrollments.Select(e => e.LearnerId).Distinct().Count();
        if (confirmedLearnerCount < 1)
            return ApiResponse<List<int>>.Fail("Lớp học chưa có học viên đủ điều kiện nhận bài tập.", HttpStatusCode.Conflict);

        var hasDeliveredSession = activeEnrollments
            .SelectMany(e => e.Sessions)
            .Any(s => s.Status is "Present" or "Absent" or "ExcusedAbsent" or "Completed");
        var enrollmentCutoffUtc = cohort.EnrollmentClosesAtUtc.HasValue
            ? BusinessDateHelper.EnsureUtc(cohort.EnrollmentClosesAtUtc.Value)
            : firstValidSessionStartUtc;
        if (!hasDeliveredSession
            && !cohort.EnrollmentClosedAtUtc.HasValue
            && enrollmentCutoffUtc > DateTime.UtcNow
            && firstValidSessionStartUtc > DateTime.UtcNow)
        {
            return ApiResponse<List<int>>.Fail("Lớp học chưa mở; chưa thể giao bài tập.", HttpStatusCode.Conflict);
        }

        List<(int LearnerId, int CourseId)> recipients;
        string scope;
        // Every giao bài gets one group key (also for selected learners) so all recipient rows share attachments and
        // are shown as one assignment.
        Guid? groupKey = Guid.NewGuid();
        if (request.TargetLearnerIds is { Count: > 0 })
        {
            var distinctTargets = request.TargetLearnerIds.Distinct().ToList();
            var byLearner = activeEnrollments.ToDictionary(e => e.LearnerId, e => e.Id);
            if (distinctTargets.Any(id => !byLearner.ContainsKey(id)))
                return ApiResponse<List<int>>.Fail("Chỉ được giao bài cho học viên thuộc lớp nhóm hiện tại.", HttpStatusCode.Forbidden);
            recipients = distinctTargets.Select(id => (id, byLearner[id])).ToList();
            scope = "CohortIndividual";
        }
        else
        {
            recipients = activeEnrollments.Select(e => (e.LearnerId, e.Id)).ToList();
            scope = "CohortCommon";
        }

        // Mentor decides the deadline; it is required for every new giao bài (no silent policy default).
        if (!request.DueAt.HasValue)
            return ApiResponse<List<int>>.Fail("Hãy chọn ngày và giờ hạn nộp.", HttpStatusCode.BadRequest, "HOMEWORK_DUE_REQUIRED");
        var answerGuide = extras?.AnswerGuide?.Trim();
        if (answerGuide?.Length > 10000)
            return ApiResponse<List<int>>.Fail("Đáp án / hướng dẫn chấm tối đa 10.000 ký tự.");

        // Legacy online formats (trắc nghiệm / viết / nói) still validate here for old clients; the current Web only
        // sends content + files. The Mentor's answer guide is stored privately in the same definition JSON.
        var authoredError = ValidateAuthoredDefinition(new HomeworkContentRequest(
                request.Title, request.Instructions, request.DueAt, request.LessonIds, request.PracticeExerciseIds,
                request.AssignmentType, request.JlptLevel, request.Questions),
            out var authoredDefinition);
        if (authoredError is not null)
            return ApiResponse<List<int>>.Fail(authoredError, HttpStatusCode.BadRequest, "HOMEWORK_FORMAT_INVALID");
        if (!string.IsNullOrEmpty(answerGuide))
            authoredDefinition = authoredDefinition is null
                ? new AuthoredDefinition(null, null, [], answerGuide)
                : authoredDefinition with { AnswerGuide = answerGuide };
        var authoredJson = authoredDefinition is null ? null : JsonSerializer.Serialize(authoredDefinition, HomeworkJson);
        var promptUploads = extras?.PromptFiles ?? [];
        var answerUploads = extras?.AnswerFiles ?? [];
        var draftFiles = extras?.DraftFiles ?? [];

        var defaultDeadlineDays = groupPolicies is null
            ? 7
            : (await groupPolicies.GetEffectiveAsync(DateTime.UtcNow, ct))?.HomeworkDeadlineDays ?? 7;
        var validated = await ValidateAssignmentContentAsync(request, DateTime.UtcNow.AddDays(defaultDeadlineDays), ct,
            hasAuthoredQuestions: authoredDefinition is { Questions.Length: > 0 } || promptUploads.Count > 0
                || draftFiles.Any(f => f.Kind == HomeworkAssignmentAttachment.PromptKind));
        if (validated.Error is not null)
            return ApiResponse<List<int>>.Fail(validated.Error.ErrorMessage ?? "Yêu cầu giao bài không hợp lệ.", (HttpStatusCode)validated.Error.StatusCode);

        // Upload each file once before anything is saved: a storage failure leaves no half-created homework.
        var storedFiles = new List<(string Kind, string Reference, string FileName, string ContentType, long Size)>(draftFiles);
        var uploadedInRequest = new List<string>();
        if (promptUploads.Count + answerUploads.Count > 0)
        {
            if (storage is null)
                return ApiResponse<List<int>>.Fail("Kho tài liệu chưa sẵn sàng.", HttpStatusCode.ServiceUnavailable);
            try
            {
                foreach (var (kind, list) in new[]
                         {
                             (HomeworkAssignmentAttachment.PromptKind, promptUploads),
                             (HomeworkAssignmentAttachment.AnswerKeyKind, answerUploads),
                         })
                {
                    foreach (var (file, contentType) in list)
                    {
                        await using var stream = file.OpenReadStream();
                        var stored = await storage.UploadPrivateVerificationAsync(stream, contentType, user.Id, ct);
                        storedFiles.Add((kind, stored.Url, SafeFileName(file.FileName, contentType), contentType, file.Length));
                        uploadedInRequest.Add(stored.Url);
                    }
                }
            }
            catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or ArgumentException
                                           or IOException or OperationCanceledException)
            {
                // Files uploaded before the failing one are not referenced anywhere: remove them (no orphan objects).
                await DiscardUnsavedUploadsAsync(uploadedInRequest);
                if (ex is OperationCanceledException) throw;
                logger?.LogError(ex, "Homework attachment upload failed for cohort {CohortId}.", cohortId);
                if (ex is InvalidOperationException &&
                    (ex.Message.Contains("chưa được cấu hình", StringComparison.OrdinalIgnoreCase) ||
                     ex.Message.Contains("bucket tài liệu riêng tư", StringComparison.OrdinalIgnoreCase)))
                    return ApiResponse<List<int>>.Fail("Kho tài liệu riêng tư chưa được cấu hình. Cần kiểm tra Supabase:VerificationBucket và quyền truy cập.", HttpStatusCode.ServiceUnavailable);
                return ApiResponse<List<int>>.Fail("Chưa lưu được tài liệu đính kèm. Hãy thử lại.", HttpStatusCode.BadGateway);
            }
        }
        var fileKeys = storedFiles.Select(_ => Guid.NewGuid()).ToList();

        var created = new List<HomeworkAssignment>();
        var notifications = new List<Notification>();
        var cleanTitle = request.Title.Trim();
        foreach (var (learnerId, courseId) in recipients)
        {
            var assignment = BuildAssignment(user.Id, learnerId, null, cohortId, courseId, groupKey, scope, request, validated.DueAt, validated.LessonIds, validated.ExerciseIds);
            assignment.AuthoredDefinitionJson = authoredJson;
            for (var index = 0; index < storedFiles.Count; index++)
            {
                var file = storedFiles[index];
                assignment.Attachments.Add(new HomeworkAssignmentAttachment
                {
                    FileKey = fileKeys[index],
                    Kind = file.Kind,
                    StorageReference = file.Reference,
                    FileName = file.FileName,
                    ContentType = file.ContentType,
                    SizeBytes = file.Size,
                    SortOrder = index + 1,
                });
            }
            await unit.HomeworkAssignments.AddAsync(assignment, ct);
            created.Add(assignment);
            // The group key identifies this recipient's assignment before database-generated IDs exist.
            // Keep the notification in the same SaveChanges as the assignments and attachments.
            var dueText = validated.DueAt is { } due
                ? $" · Hạn nộp: {new DateTimeOffset(due).ToOffset(TimeSpan.FromHours(7)):HH:mm dd/MM/yyyy}"
                : string.Empty;
            notifications.Add(await NotifyAsync(learnerId, "Bạn được giao bài tập mới", $"{cleanTitle}{dueText}", cohortId, ct,
                assignmentGroupKey: groupKey));
        }
        if (await ClassRecordLock.IsCompletedAsync(unit, cohortId, ct))
        {
            await DiscardUnsavedUploadsAsync(uploadedInRequest);
            return ApiResponse<List<int>>.Fail(ClassRecordLock.Message, HttpStatusCode.Conflict, ClassRecordLock.ErrorCode);
        }
        try
        {
            // Assignments, attachments and notifications are committed together in one SaveChanges.
            await unit.SaveChangesAsync(ct);
        }
        catch
        {
            // Nothing was persisted, so the uploaded objects are unreferenced; remove them, then surface the error.
            await DiscardUnsavedUploadsAsync(uploadedInRequest);
            throw;
        }
        if (notificationService is not null)
        {
            foreach (var notification in notifications)
                await notificationService.BroadcastPersistedNotificationAsync(notification, ct);
        }
        if (sidebarNotifier is not null && created.Count > 0)
            await sidebarNotifier.NotifyUsersAsync(recipients.Select(r => r.LearnerId), "homework_assigned", ct);
        return ApiResponse<List<int>>.Created(created.Select(a => a.Id).ToList());
    }

    private async Task<(ApiResponse<int>? Error, DateTime? DueAt, List<int> LessonIds, int[] ExerciseIds)> ValidateAssignmentContentAsync(
        CreateHomeworkRequest request, DateTime? fallbackDueAtUtc, CancellationToken ct, bool hasAuthoredQuestions = false)
    {
        if (string.IsNullOrWhiteSpace(request.Title))
            return (ApiResponse<int>.Fail("Hãy nhập tiêu đề bài tập."), null, [], []);
        var dueAt = request.DueAt?.UtcDateTime ?? fallbackDueAtUtc;
        if (dueAt.HasValue && dueAt.Value <= DateTime.UtcNow)
            return (ApiResponse<int>.Fail("Hạn nộp phải ở sau thời điểm giao bài."), null, [], []);

        var lessonIds = (request.LessonIds ?? []).Distinct().ToList();
        var exerciseIds = (request.PracticeExerciseIds ?? []).Distinct().ToArray();
        var selectedExercises = await UsableExercises().Where(exercise => exerciseIds.Contains(exercise.Id))
            .Select(exercise => new { exercise.Id, exercise.LessonId }).ToListAsync(ct);
        if (selectedExercises.Count != exerciseIds.Length)
            return (ApiResponse<int>.Fail("Có bài luyện tập chưa sẵn sàng hoặc không tồn tại."), null, [], []);
        lessonIds = lessonIds.Union(selectedExercises.Where(exercise => exercise.LessonId.HasValue).Select(exercise => exercise.LessonId!.Value)).ToList();
        if (await VisibleLessons().CountAsync(lesson => lessonIds.Contains(lesson.Id), ct) != lessonIds.Count)
            return (ApiResponse<int>.Fail("Có bài học không còn khả dụng."), null, [], []);
        if (lessonIds.Count == 0 && string.IsNullOrWhiteSpace(request.Instructions) && !hasAuthoredQuestions)
            return (ApiResponse<int>.Fail("Hãy nhập nội dung đề bài hoặc đính kèm ít nhất một tài liệu."), null, [], []);

        return (null, dueAt, lessonIds, exerciseIds);
    }

    private static HomeworkAssignment BuildAssignment(
        int mentorId,
        int learnerId,
        int? bookingId,
        int? cohortId,
        int? studyCourseId,
        Guid? cohortGroupKey,
        string scope,
        CreateHomeworkRequest request,
        DateTime? dueAt,
        List<int> lessonIds,
        int[] exerciseIds) => new()
        {
            MentorBookingId = bookingId,
            CohortId = cohortId,
            StudyCourseId = studyCourseId,
            CohortAssignmentGroupKey = cohortGroupKey,
            AssignmentScope = scope,
            LearnerId = learnerId,
            MentorId = mentorId,
            Title = request.Title.Trim(),
            Instructions = request.Instructions?.Trim(),
            DueAt = dueAt,
            HomeworkAssignmentLessons = lessonIds.Select(id => new HomeworkAssignmentLesson { LessonId = id }).ToList(),
            Exercises = exerciseIds.Select(id => new HomeworkAssignmentExercise { PracticeExerciseId = id }).ToList()
        };

    public async Task<List<HomeworkItem>> GetAssignmentsAsync(int? learnerId, CancellationToken ct, int? cohortId = null)
    {
        var user = claims.GetUserClaim();
        var query = AssignmentsFor(user, learnerId);
        if (cohortId.HasValue)
            query = query.Where(item => item.CohortId == cohortId.Value);
        var rows = await query.AsNoTracking().OrderByDescending(item => item.CreatedDate)
            .ThenByDescending(item => item.Id)
            .Include(item => item.Learner).Include(item => item.Mentor).Include(item => item.Cohort)
            .Include(item => item.HomeworkAssignmentLessons).ThenInclude(link => link.Lesson).ThenInclude(lesson => lesson.CertificateLevel)
            .Include(item => item.HomeworkAssignmentLessons).ThenInclude(link => link.Lesson).ThenInclude(lesson => lesson.LanguageSkill)
            .Include(item => item.Exercises).ThenInclude(link => link.PracticeExercise)
            .Include(item => item.Submission).ThenInclude(submission => submission!.GradingResult)
            .Include(item => item.Submission).ThenInclude(submission => submission!.Files)
            .Include(item => item.Attachments)
            .AsSplitQuery().ToListAsync(ct);
        var ids = rows.Select(item => item.Id).ToArray();
        var scores = await unit.PracticeExerciseAttempts.Query()
            .Where(attempt => attempt.HomeworkAssignmentId.HasValue && ids.Contains(attempt.HomeworkAssignmentId.Value) &&
                attempt.IsCompleted && !attempt.IsDeleted)
            .Select(attempt => new { attempt.HomeworkAssignmentId, attempt.PracticeExerciseId, attempt.ScorePercent })
            .ToDictionaryAsync(attempt => (attempt.HomeworkAssignmentId!.Value, attempt.PracticeExerciseId),
                attempt => attempt.ScorePercent, ct);
        var exerciseIds = rows.SelectMany(item => item.Exercises).Select(link => link.PracticeExerciseId).Distinct().ToArray();
        var questionCounts = await unit.PracticeQuestions.Query()
            .Where(question => !question.IsDeleted && exerciseIds.Contains(question.PracticeExerciseId))
            .GroupBy(question => question.PracticeExerciseId)
            .Select(group => new { Id = group.Key, Count = group.Count() })
            .ToDictionaryAsync(group => group.Id, group => group.Count, ct);

        return rows.Select(item => WithAuthoredDefinition(new HomeworkItem(
            item.Id,
            item.LearnerId,
            FullName(item.Learner),
            FullName(item.Mentor),
            item.Title,
            item.Instructions,
            item.CreatedDate,
            item.DueAt,
            item.Status,
            item.HomeworkAssignmentLessons.OrderBy(link => link.Lesson.SortOrder).ThenBy(link => link.LessonId)
                .Select(link => new HomeworkLesson(link.LessonId, link.Lesson.Title, link.Lesson.CertificateLevel?.Code ?? string.Empty,
                    link.Lesson.LanguageSkill?.Name ?? string.Empty)).ToList(),
            item.Exercises.OrderBy(link => link.PracticeExercise.SortOrder).ThenBy(link => link.PracticeExerciseId)
                .Select(link => new HomeworkExercise(link.PracticeExerciseId, link.PracticeExercise.Title,
                    link.PracticeExercise.Description, questionCounts.GetValueOrDefault(link.PracticeExerciseId),
                    scores.GetValueOrDefault((item.Id, link.PracticeExerciseId)))).ToList(),
            item.Submission is { IsDeleted: false } submission ? ToSubmission(submission) : null,
            item.CohortId,
            item.AssignmentScope,
            item.CohortAssignmentGroupKey,
            user.Role is Role.Mentor or Role.Admin && (item.AiDraftFeedback is not null || item.AiDraftGeneratedAtUtc.HasValue || item.AiDraftUnavailableReason is not null)
                ? new HomeworkAiDraftView(item.AiDraftFeedback, item.AiDraftScore, item.AiDraftGeneratedAtUtc, item.AiDraftUnavailableReason)
                : null,
            item.PublishedFeedbackAtUtc.HasValue
                ? new HomeworkPublishedGradeView(item.Passed, item.MentorScore, item.MentorFeedback, item.PublishedFeedbackAtUtc.Value, item.PublishedByMentorId)
                : null,
            item.MentorBookingId,
            StudyCourseId: item.StudyCourseId,
            CohortName: item.Cohort?.Name,
            Attachments: VisibleAttachments(item, user.Role),
            LearnerAvatarUrl: item.Learner?.AvatarUrl,
            ClassCompleted: item.Cohort?.Status == "Completed"), item, user.Role)).ToList();
    }

    public async Task<ApiResponse<LessonDetailResponse>> GetAssignedLessonAsync(int assignmentId, int lessonId, CancellationToken ct)
    {
        if (!await AssignmentsFor(claims.GetUserClaim(), null).AnyAsync(item => item.Id == assignmentId &&
            item.HomeworkAssignmentLessons.Any(link => link.LessonId == lessonId), ct))
            return ApiResponse<LessonDetailResponse>.NotFound("Không tìm thấy bài học được giao.");
        return await lessons.GetLessonDetailAsync(lessonId, ct);
    }

    // PR #70 hợp nhất: một writer duy nhất cho bài nộp (văn bản/liên kết/ảnh-PDF). Ảnh lưu ở PrivateScanReference (teammate);
    // Task 02 giữ quy tắc được sửa bài trước khi chấm (RevisionCount) và xóa nháp AI cũ khi nộp lại.
    public Task<ApiResponse<HomeworkSubmissionDetail>> SubmitAsync(int assignmentId, SubmitHomeworkRequest request, CancellationToken ct)
        => SubmitInternalAsync(assignmentId, request, null, ct);

    // Alias tương thích Task 02 (POST {id}/submit-scan): chuyển về SubmitScanAsync canonical.
    public Task<ApiResponse<HomeworkSubmissionDetail>> SubmitWithScanAsync(
        int assignmentId, string? textContent, IFormFile? scan, CancellationToken ct)
        => scan is null
            ? SubmitInternalAsync(assignmentId, new SubmitHomeworkRequest(textContent, null), null, ct)
            : SubmitScanAsync(assignmentId, scan, ct, textContent);

    private async Task<ApiResponse<HomeworkSubmissionDetail>> SubmitInternalAsync(int assignmentId, SubmitHomeworkRequest request,
        IFormFile? scan, CancellationToken ct, (IFormFile File, string ContentType)? audio = null,
        (List<(IFormFile File, string ContentType)> Added, HashSet<Guid> Keep)? fileSet = null)
    {
        var userId = claims.GetUserClaim().Id;
        var response = ApiResponse<HomeworkSubmissionDetail>.NotFound("Không tìm thấy bài tập được giao.");
        int? notifyMentorId = null;
        var text = request.TextContent?.Trim();
        var link = request.FileUrl?.Trim();
        if (!string.IsNullOrEmpty(link) &&
            (!Uri.TryCreate(link, UriKind.Absolute, out var url) || url.Scheme != Uri.UriSchemeHttps ||
             string.IsNullOrEmpty(url.Host) || !string.IsNullOrEmpty(url.UserInfo)))
            return ApiResponse<HomeworkSubmissionDetail>.Fail("Đường dẫn bài nộp phải là liên kết HTTPS hợp lệ.");

        await unit.ExecuteInTransactionAsync(async token =>
        {
            response = ApiResponse<HomeworkSubmissionDetail>.NotFound("Không tìm thấy bài tập được giao.");
            if (await unit.UserAccounts.GetByIdForUpdateAsync(userId, token) is not { IsDeleted: false })
                return;
            var assignment = await unit.HomeworkAssignments.Query().AsTracking()
                .Include(item => item.Cohort)
                .Include(item => item.Submission).ThenInclude(submission => submission!.GradingResult)
                .Include(item => item.Submission).ThenInclude(submission => submission!.Files)
                .Include(item => item.Exercises).Include(item => item.HomeworkAssignmentLessons)
                .SingleOrDefaultAsync(item => item.Id == assignmentId && item.LearnerId == userId && !item.IsDeleted, token);
            if (assignment is null) return;
            if (await ClassRecordLock.IsCompletedUnderLockAsync(unit, assignment.CohortId, token))
            {
                response = ApiResponse<HomeworkSubmissionDetail>.Fail(ClassRecordLock.Message, HttpStatusCode.Conflict, ClassRecordLock.ErrorCode);
                return;
            }
            if (assignment.Status == "Graded" || assignment.PublishedFeedbackAtUtc.HasValue
                || assignment.Submission?.GradingResult is { IsDeleted: false })
            {
                response = ApiResponse<HomeworkSubmissionDetail>.Fail(
                    "Bài tập đã được chấm và công bố kết quả; không thể chỉnh sửa bài nộp.",
                    HttpStatusCode.Conflict,
                    "HOMEWORK_ALREADY_GRADED");
                return;
            }
            if (assignment.Status is not ("Assigned" or "Submitted"))
            {
                response = ApiResponse<HomeworkSubmissionDetail>.Fail("Bài tập đã đóng.", HttpStatusCode.Conflict, "HOMEWORK_CLOSED");
                return;
            }
            // No late submission: once the due time passes, both first submissions and edits are rejected.
            // An on-time submission stays as submitted and can still be graded by the Mentor after the deadline.
            if (assignment.DueAt is { } dueAt && BusinessDateHelper.EnsureUtc(dueAt) <= DateTime.UtcNow)
            {
                response = ApiResponse<HomeworkSubmissionDetail>.Fail(
                    "Đã hết hạn nộp bài; không thể nộp hoặc chỉnh sửa bài làm.",
                    HttpStatusCode.Conflict,
                    "HOMEWORK_DEADLINE_PASSED");
                return;
            }
            var definition = ReadAuthoredDefinition(assignment.AuthoredDefinitionJson);
            var currentSubmission = assignment.Submission is { IsDeleted: false } live ? live : null;
            // Multi-file mode: files kept from the previous version + newly uploaded ones.
            var keptFiles = fileSet is { } set && currentSubmission is not null
                ? currentSubmission.Files.Where(f => !f.IsDeleted && set.Keep.Contains(f.FileKey)).ToList()
                : new List<HomeworkSubmissionFile>();
            var fileCount = fileSet is { } chosen ? keptFiles.Count + chosen.Added.Count : 0;
            if (fileCount > MaxHomeworkSubmissionFiles)
            {
                response = ApiResponse<HomeworkSubmissionDetail>.Fail($"Mỗi bài nộp tối đa {MaxHomeworkSubmissionFiles} tệp.");
                return;
            }
            if (ValidateAuthoredSubmission(definition, request, scan is not null || fileCount > 0, audio is not null) is { } submissionError)
            {
                response = ApiResponse<HomeworkSubmissionDetail>.Fail(submissionError);
                return;
            }

            var existing = assignment.Submission is { IsDeleted: false } current ? current : null;
            var hasStoredScan = existing is not null && ScanReference(existing) is not null;
            // Attached exercises may be submitted without a separate answer; the Mentor reviews the work.
            // Online answers (trắc nghiệm) and audio recordings are valid payloads on their own.
            if (assignment.Exercises.Count == 0 && string.IsNullOrEmpty(text) && string.IsNullOrEmpty(link) && scan is null && !hasStoredScan
                && request.SelectedOptions is not { Length: > 0 } && audio is null && fileCount == 0)
            {
                response = ApiResponse<HomeworkSubmissionDetail>.Fail("Hãy nhập nội dung, đường dẫn hoặc đính kèm ảnh/PDF bài làm.");
                return;
            }

            // Objects uploaded in this attempt; removed again if the save below fails (no orphan files).
            var uploadedReferences = new List<string>();
            string? privateScanReference = null;
            if (scan is not null)
            {
                await using var image = scan.OpenReadStream();
                var stored = await storage!.UploadPrivateVerificationAsync(image, scan.ContentType, userId, token);
                privateScanReference = stored.Url;
                uploadedReferences.Add(stored.Url);
            }
            // Speaking homework: the recording was validated (signature) by SubmitAudioAsync but was never persisted,
            // so mentors could not listen to it and AI transcription had no source. Store it in the same private bucket.
            string? privateAudioReference = null;
            if (audio is { } recording)
            {
                await using var audioStream = recording.File.OpenReadStream();
                var stored = await storage!.UploadPrivateVerificationAsync(audioStream, recording.ContentType, userId, token);
                privateAudioReference = stored.Url;
                uploadedReferences.Add(stored.Url);
            }
            var addedFiles = new List<HomeworkSubmissionFile>();
            if (fileSet is { } upload)
            {
                var order = keptFiles.Select(f => f.SortOrder).DefaultIfEmpty(0).Max();
                foreach (var (file, contentType) in upload.Added)
                {
                    await using var fileStream = file.OpenReadStream();
                    var stored = await storage!.UploadPrivateVerificationAsync(fileStream, contentType, userId, token);
                    uploadedReferences.Add(stored.Url);
                    addedFiles.Add(new HomeworkSubmissionFile
                    {
                        FileKey = Guid.NewGuid(),
                        StorageReference = stored.Url,
                        FileName = SafeFileName(file.FileName, contentType),
                        ContentType = contentType,
                        SizeBytes = file.Length,
                        SortOrder = ++order,
                    });
                }
            }

            var nowUtc = DateTime.UtcNow;
            if (existing is not null)
            {
                existing.TextContent = string.IsNullOrEmpty(text) ? null : text;
                existing.FileUrl = string.IsNullOrEmpty(link) ? null : link;
                existing.SelectedOptionsJson = request.SelectedOptions is null
                    ? null
                    : JsonSerializer.Serialize(request.SelectedOptions);
                if (privateScanReference is not null) existing.PrivateScanReference = privateScanReference;
                if (privateAudioReference is not null) existing.PrivateAudioReference = privateAudioReference;
                if (fileSet is not null)
                {
                    // Files the learner removed before the deadline are soft-deleted (metadata kept for audit).
                    foreach (var removed in existing.Files.Where(f => !f.IsDeleted && !keptFiles.Contains(f)))
                    {
                        removed.IsDeleted = true;
                        removed.ModifiedDate = nowUtc;
                    }
                    existing.Files.AddRange(addedFiles);
                }
                if (existing.SubmittedAt == default) existing.SubmittedAt = nowUtc;
                existing.LastRevisedAtUtc = nowUtc;
                existing.RevisionCount++;
                // Xóa nháp AI cũ vì học viên đã nộp phiên bản mới.
                assignment.AiDraftFeedback = null;
                assignment.AiDraftScore = null;
                assignment.AiDraftGeneratedAtUtc = null;
                assignment.AiDraftUnavailableReason = null;
                assignment.Status = "Submitted";
                await SaveOrDiscardUploadsAsync(uploadedReferences, token);
                notifyMentorId = assignment.MentorId > 0 ? assignment.MentorId : assignment.Cohort?.MentorId;
                response = ApiResponse<HomeworkSubmissionDetail>.Success(ToSubmission(existing), HttpStatusCode.OK, "Cập nhật bài nộp thành công.");
                return;
            }

            var submission = new HomeworkSubmission
            {
                HomeworkAssignmentId = assignmentId,
                LearnerId = userId,
                LessonId = assignment.HomeworkAssignmentLessons.Select(item => (int?)item.LessonId).Order().FirstOrDefault(),
                TextContent = string.IsNullOrEmpty(text) ? null : text,
                FileUrl = string.IsNullOrEmpty(link) ? null : link,
                SelectedOptionsJson = request.SelectedOptions is null
                    ? null
                    : JsonSerializer.Serialize(request.SelectedOptions),
                PrivateScanReference = privateScanReference,
                PrivateAudioReference = privateAudioReference,
                SubmittedAt = nowUtc,
                RevisionCount = 1,
                Files = addedFiles
            };
            await unit.HomeworkSubmissions.AddAsync(submission, token);
            assignment.Status = "Submitted";
            await SaveOrDiscardUploadsAsync(uploadedReferences, token);
            notifyMentorId = assignment.MentorId > 0 ? assignment.MentorId : assignment.Cohort?.MentorId;
            response = ApiResponse<HomeworkSubmissionDetail>.Created(ToSubmission(submission));
        }, ct);
        if (response.IsSuccess && sidebarNotifier is not null)
        {
            var targets = notifyMentorId.HasValue ? new[] { notifyMentorId.Value, userId } : new[] { userId };
            await sidebarNotifier.NotifyUsersAsync(targets, "homework_submitted", ct);
        }
        return response;
    }

    // Alias tương thích Task 02 (GET {id}/submission-scan) → ReadScanAsync canonical.
    public Task<PrivateVerificationReadResult?> OpenSubmissionScanAsync(int assignmentId, CancellationToken ct)
        => ReadScanAsync(assignmentId, ct);

    // Alias tương thích Task 02 (POST {id}/grade): ánh xạ GradeHomeworkAssignmentRequest về PublishGradeAsync canonical
    // (một writer duy nhất: GradingResult + bản sao trên HomeworkAssignment cho báo cáo Cohort).
    public async Task<ApiResponse<HomeworkPublishedGradeView>> GradeAndPublishAsync(
        int assignmentId, GradeHomeworkAssignmentRequest request, CancellationToken ct)
    {
        var actor = claims.GetUserClaim();
        if (actor.Role != Role.Mentor)
            return ApiResponse<HomeworkPublishedGradeView>.Fail("Chỉ Giáo viên mới được chấm và công bố kết quả bài tập.", HttpStatusCode.Forbidden);
        var target = await AssignmentsFor(actor, null).AsNoTracking().Where(a => a.Id == assignmentId)
            .Select(a => new
            {
                SubmissionId = a.Submission != null && !a.Submission.IsDeleted ? (int?)a.Submission.Id : null,
                a.AiDraftFeedback,
                a.AiDraftScore
            }).SingleOrDefaultAsync(ct);
        if (target is null)
            return await unit.HomeworkAssignments.Query().AnyAsync(a => a.Id == assignmentId && !a.IsDeleted, ct)
                ? ApiResponse<HomeworkPublishedGradeView>.Fail("Bạn chỉ được chấm bài tập do mình giao hoặc của lớp mình đang phụ trách.", HttpStatusCode.Forbidden)
                : ApiResponse<HomeworkPublishedGradeView>.NotFound("Không tìm thấy bài tập.");
        if (target.SubmissionId is not int submissionId)
            return ApiResponse<HomeworkPublishedGradeView>.Fail("Học viên chưa nộp bài.", HttpStatusCode.Conflict);
        var feedback = string.IsNullOrWhiteSpace(request.Feedback) && request.PublishAiDraft ? target.AiDraftFeedback : request.Feedback;
        var score = request.Score ?? (request.PublishAiDraft ? target.AiDraftScore : null);
        if (string.IsNullOrWhiteSpace(feedback))
            return ApiResponse<HomeworkPublishedGradeView>.Fail("Vui lòng nhập nhận xét trước khi công bố cho học viên.");
        if (score is < 0 or > 100)
            return ApiResponse<HomeworkPublishedGradeView>.Fail("Nhập điểm từ 0 đến 100 trước khi công bố.");
        var published = await PublishGradeCoreAsync(assignmentId,
            new PublishHomeworkGradeRequest(submissionId, score.HasValue ? (decimal)score.Value : null, feedback,
                request.Corrections, request.QuestionReviews), request.Passed, ct, request.ExpectedRevision);
        return published.IsSuccess
            ? ApiResponse<HomeworkPublishedGradeView>.Success(new HomeworkPublishedGradeView(request.Passed, published.Result!.Score,
                published.Result.Feedback, published.Result.PublishedAt, actor.Id))
            : ApiResponse<HomeworkPublishedGradeView>.Fail(published.ErrorMessage ?? "Không công bố được kết quả.",
                (HttpStatusCode)published.StatusCode, published.ErrorCode);
    }

    public async Task<ApiResponse<HomeworkPeriodReport>> GetReportAsync(DateOnly from, DateOnly to, int? learnerId, CancellationToken ct)
    {
        if (from >= DateOnly.MaxValue || to >= DateOnly.MaxValue || from < new DateOnly(2000, 1, 1) ||
            from > to || to.DayNumber - from.DayNumber > 365)
            return ApiResponse<HomeworkPeriodReport>.Fail("Chọn khoảng thời gian hợp lệ, tối đa 366 ngày.");

        var user = claims.GetUserClaim();
        var courses = unit.StudyCourses.Query()
            .Where(c => c.CohortId != null && c.PaymentStatus == "Paid" && c.Status != "Cancelled");
        var assignments = AssignmentsFor(user, learnerId);
        if (user.Role == Role.Mentor)
        {
            if (learnerId is null)
                return ApiResponse<HomeworkPeriodReport>.Fail("Vui lòng chọn học viên để xem báo cáo.");
            courses = courses.Where(c => (c.MentorId == user.Id || (c.Cohort != null && c.Cohort.MentorId == user.Id)) &&
                c.LearnerId == learnerId);
            if (!await courses.AnyAsync(ct) && !await assignments.AnyAsync(ct))
                return ApiResponse<HomeworkPeriodReport>.NotFound("Không tìm thấy học viên của bạn.");
        }
        else
        {
            courses = courses.Where(c => c.LearnerId == user.Id);
        }

        var start = new DateTimeOffset(from.ToDateTime(TimeOnly.MinValue), VietnamOffset).UtcDateTime;
        var end = new DateTimeOffset(to.AddDays(1).ToDateTime(TimeOnly.MinValue), VietnamOffset).UtcDateTime;
        var observedUntil = end < DateTime.UtcNow ? end : DateTime.UtcNow;
        var homework = await assignments.Where(item => item.CreatedDate >= start && item.CreatedDate < end)
            .Select(item => item.Submission != null && !item.Submission.IsDeleted &&
                item.Submission.SubmittedAt < end).ToListAsync(ct);
        var meetings = await courses
            .SelectMany(c => c.Sessions.Where(s => s.ScheduledAt >= start && s.ScheduledAt < end
                && s.ScheduledAt.AddMinutes(c.SessionMinutes) <= observedUntil && s.Status != "CancelledByMentor"))
            .Select(s => new
            {
                Tracked = true,
                Attended = s.Status == "Present"
            }).ToListAsync(ct);
        var submitted = homework.Count(value => value);
        var tracked = meetings.Count(meeting => meeting.Tracked);
        var attended = meetings.Count(meeting => meeting.Tracked && meeting.Attended);
        return ApiResponse<HomeworkPeriodReport>.Success(new HomeworkPeriodReport(from, to,
            homework.Count, submitted, Percent(submitted, homework.Count),
            tracked, attended, Percent(attended, tracked), meetings.Count - tracked));
    }

// Admin: read every homework. Mentor: class homework only while they are the class's current Mentor (a replaced
    // Mentor loses grading/edit rights; the original assigner stays recorded in MentorId and the grader in
    // PublishedByMentorId). Grading stays possible after the class is completed. Legacy 1-1 homework: its assigner.
    // Learner: only rows assigned to them.
    private IQueryable<HomeworkAssignment> AssignmentsFor(ClaimDTO user, int? learnerId) =>
        unit.HomeworkAssignments.Query().Where(item => !item.IsDeleted && (user.Role == Role.Admin
            ? (!learnerId.HasValue || item.LearnerId == learnerId)
            : user.Role == Role.Mentor
            ? (item.CohortId != null
                    ? item.Cohort != null && item.Cohort.MentorId == user.Id
                    : item.MentorId == user.Id)
              && (!learnerId.HasValue || item.LearnerId == learnerId)
            : item.LearnerId == user.Id));

    private IQueryable<Lesson> VisibleLessons() => unit.Lessons.Query().Where(lesson => !lesson.IsDeleted &&
        (lesson.LanguageSkillId == null || !lesson.LanguageSkill!.IsDeleted) && !lesson.CertificateLevel.IsDeleted &&
        SupportedLevels.Contains(lesson.CertificateLevel.Code) && lesson.CertificateLevel.CertificateType.Name == "JLPT" &&
        lesson.CertificateLevel.CertificateType.IsActive && !lesson.CertificateLevel.CertificateType.IsDeleted);

    private IQueryable<PracticeExercise> UsableExercises() => unit.PracticeExercises.Query().Where(exercise =>
        !exercise.IsDeleted && exercise.Questions!.Any(question => !question.IsDeleted) &&
        !exercise.Questions!.Any(question => !question.IsDeleted &&
            (question.Options!.Count(option => !option.IsDeleted) < 2 ||
             !question.Options!.Any(option => !option.IsDeleted && option.IsCorrect))));

    // Ảnh mới ở PrivateScanReference (teammate); ảnh lịch sử Task 02 ở ScanStorageUrl vẫn đọc được.
    private static string? ScanReference(HomeworkSubmission submission)
        => !string.IsNullOrWhiteSpace(submission.PrivateScanReference) ? submission.PrivateScanReference
            : !string.IsNullOrWhiteSpace(submission.ScanStorageUrl) ? submission.ScanStorageUrl : null;

    private static HomeworkSubmissionDetail ToSubmission(HomeworkSubmission submission) =>
        new(submission.Id, submission.TextContent, submission.FileUrl, submission.SubmittedAt, submission.RevisionCount,
            submission.LastRevisedAtUtc, ScanReference(submission) is not null, PublishedGrade(submission.GradingResult),
            submission.PrivateAudioReference is not null, ReadSelectedOptions(submission.SelectedOptionsJson),
            submission.Files.Where(f => !f.IsDeleted).OrderBy(f => f.SortOrder).ThenBy(f => f.Id).Select(ToFileView).ToList());

    private static string FullName(UserAccount user) => $"{user.FirstName} {user.LastName}".Trim();
    private static double? Percent(int count, int total) => total == 0 ? null : Math.Round(count * 100d / total, 2);
}
