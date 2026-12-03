using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using RikiPath.Application.IServices;
using RikiPath.Application.Responses;
using RikiPath.Application.Responses.ClassQuizzes;
using RikiPath.Application.Services.ContentAuthoring;
using RikiPath.Domain.Entities;
using RikiPath.Domain.Enums;
using static RikiPath.Application.Services.PracticeTestService;

namespace RikiPath.Application.Services;

/// <summary>
/// In-class skill quizzes. Questions come from the approved, non-protected question bank of the class level
/// (never the Placement / end-of-course bank) or are authored by the Mentor for this class only (never added to
/// the shared bank). A quiz is frozen at publication; attempts, autosave and scoring run on the assessment engine.
/// Results are 0–100% per skill and stay separate from Homework (0–10) and from the end-of-course assessment.
/// </summary>
public sealed class ClassQuizService(
    IUnitOfWork uow,
    IClaimService claims,
    IPracticeTestService engine,
    INotificationService? notifications = null) : IClassQuizService
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private const int CustomQuestionIdBase = 1_900_000_000;
    private static readonly string[] SkillOrder = ["vocabulary", "grammar", "reading", "listening"];

    // ---------------------------------------------------------------- Mentor: bank

    public async Task<ApiResponse<QuizBankDto>> GetBankAsync(int cohortId, CancellationToken cancellationToken = default)
    {
        var cohort = await LoadMentorCohortAsync(cohortId, cancellationToken);
        if (cohort is null) return ApiResponse<QuizBankDto>.Fail("Bạn chỉ được giao bài kiểm tra cho lớp do mình phụ trách.", HttpStatusCode.Forbidden);
        var level = await ResolveCohortLevelAsync(cohort, cancellationToken);
        if (level is null) return ApiResponse<QuizBankDto>.Fail("Cấp độ lớp học không hợp lệ.", HttpStatusCode.Conflict);
        var bank = await LoadBankQuestionsAsync(level.Value.Id, null, cancellationToken);
        return ApiResponse<QuizBankDto>.Success(new QuizBankDto(level.Value.Code, bank.Select(q => ToBankDto(q, level.Value.Code)).ToList()));
    }

    // ---------------------------------------------------------------- Mentor: create & publish

    public async Task<ApiResponse<MentorQuizDetailDto>> CreateAsync(int cohortId, CreateClassQuizRequest request, CancellationToken cancellationToken = default)
    {
        var actor = claims.GetUserClaim();
        if (actor.Role != Role.Mentor)
            return ApiResponse<MentorQuizDetailDto>.Fail("Chỉ Giáo viên phụ trách lớp mới giao được bài kiểm tra.", HttpStatusCode.Forbidden);
        var cohort = await LoadMentorCohortAsync(cohortId, cancellationToken);
        if (cohort is null)
            return ApiResponse<MentorQuizDetailDto>.Fail("Bạn chỉ được giao bài kiểm tra cho lớp do mình phụ trách.", HttpStatusCode.Forbidden);
        if (cohort.Status == "Completed")
            return ApiResponse<MentorQuizDetailDto>.Fail(ClassRecordLock.Message, HttpStatusCode.Conflict, ClassRecordLock.ErrorCode);
        if (cohort.Status is "Cancelled" or "Draft")
            return ApiResponse<MentorQuizDetailDto>.Fail("Lớp học không còn mở để giao bài kiểm tra.", HttpStatusCode.Conflict);

        var now = DateTime.UtcNow;
        var title = (request.Title ?? string.Empty).Trim();
        if (title.Length is 0 or > 200) return Invalid("Nhập tên bài kiểm tra (tối đa 200 ký tự).");
        if (request.TimeLimitMinutes is < 1 or > 240) return Invalid("Thời gian làm bài từ 1 đến 240 phút.");
        var dueUtc = BusinessDateHelper.EnsureUtc(request.DueAtUtc);
        if (dueUtc <= now.AddMinutes(5)) return Invalid("Hạn làm bài phải sau thời điểm hiện tại ít nhất 5 phút.");
        if (request.Items is not { Count: > 0 }) return Invalid("Bài kiểm tra cần ít nhất 1 câu hỏi.");
        if (request.Items.Count > 200) return Invalid("Bài kiểm tra tối đa 200 câu hỏi.");

        var roster = cohort.Enrollments
            .Where(e => e.PaymentStatus is "Paid" or "PartiallyRefunded" && e.Status is "Ready" or "Active")
            .GroupBy(e => e.LearnerId)
            .Select(g => g.OrderByDescending(e => e.Id).First())
            .ToList();
        var recipients = request.LearnerIds is { Count: > 0 }
            ? roster.Where(e => request.LearnerIds.Contains(e.LearnerId)).ToList()
            : roster;
        if (recipients.Count == 0) return Invalid("Chưa có học viên hợp lệ để nhận bài kiểm tra.");
        if (request.LearnerIds is { Count: > 0 } && recipients.Count != request.LearnerIds.Distinct().Count())
            return Invalid("Có học viên không thuộc lớp học này.");

        var bankIds = request.Items.Where(i => i.BankQuestionId.HasValue).Select(i => i.BankQuestionId!.Value).ToList();
        if (bankIds.Count != bankIds.Distinct().Count()) return Invalid("Đề có câu hỏi bị trùng.");
        var level = await ResolveCohortLevelAsync(cohort, cancellationToken);
        if (level is null) return Invalid("Cấp độ lớp học không hợp lệ.");
        var levelId = level.Value.Id;
        var levelCode = level.Value.Code;
        var bank = (await LoadBankQuestionsAsync(levelId, bankIds, cancellationToken)).ToDictionary(q => q.Question.Id);
        var questions = new List<PlacementSnapshotQuestionItem>();
        var customIndex = 0;
        foreach (var item in request.Items)
        {
            if (item.BankQuestionId is int bankId)
            {
                if (!bank.TryGetValue(bankId, out var candidate))
                    return Invalid("Câu hỏi không thuộc kho câu hỏi được phép của cấp độ lớp.");
                questions.Add(FromBank(candidate, levelId, levelCode));
                continue;
            }

            customIndex++;
            var skill = (item.SkillCode ?? string.Empty).Trim().ToLowerInvariant();
            if (!SkillOrder.Contains(skill)) return Invalid($"Câu tự soạn {customIndex}: chọn kỹ năng.");
            var content = (item.Content ?? string.Empty).Trim();
            if (content.Length == 0) return Invalid($"Câu tự soạn {customIndex}: nhập nội dung câu hỏi.");
            var options = (item.Options ?? []).Select(o => (o ?? string.Empty).Trim()).ToList();
            if (options.Count is < 2 or > 6 || options.Any(o => o.Length == 0))
                return Invalid($"Câu tự soạn {customIndex}: cần 2–6 phương án và không để trống phương án.");
            if (options.Distinct(StringComparer.OrdinalIgnoreCase).Count() != options.Count)
                return Invalid($"Câu tự soạn {customIndex}: các phương án không được trùng nhau.");
            if (item.CorrectOptionIndex is not int correct || correct < 0 || correct >= options.Count)
                return Invalid($"Câu tự soạn {customIndex}: chọn đáp án đúng.");
            var audio = (item.AudioUrl ?? string.Empty).Trim();
            if (skill == "listening" && !IsValidMediaUrl(audio))
                return Invalid($"Câu tự soạn {customIndex}: câu Nghe hiểu cần audio hợp lệ.");
            var passage = (item.PassageText ?? string.Empty).Trim();
            var qid = CustomQuestionIdBase + customIndex;
            questions.Add(new PlacementSnapshotQuestionItem
            {
                QuestionId = qid,
                MockTestId = 0,
                MockTestSectionId = 0,
                SectionTitle = SkillLabel(skill),
                SectionOrder = Array.IndexOf(SkillOrder, skill) + 1,
                LanguageSkillName = SkillEnglish(skill),
                JlptLevelId = levelId,
                JlptLevelName = levelCode,
                Content = content,
                AudioUrl = string.IsNullOrWhiteSpace(audio) ? null : audio,
                ImageUrl = IsValidMediaUrl(item.ImageUrl) ? item.ImageUrl!.Trim() : null,
                PassageText = passage.Length > 0 ? passage : null,
                CorrectOptionId = CustomOptionId(customIndex, correct),
                Explanation = string.IsNullOrWhiteSpace(item.Explanation) ? null : item.Explanation.Trim(),
                Options = options.Select((text, i) => new PlacementSnapshotOptionItem
                {
                    OptionId = CustomOptionId(customIndex, i),
                    Content = text,
                    Order = i + 1,
                    IsCorrect = i == correct,
                }).ToList(),
            });
        }

        // Canonical skill order; reading questions stay grouped with their passage.
        questions = questions
            .Select((q, i) => (q, i))
            .OrderBy(x => SkillRank(x.q.LanguageSkillName))
            .ThenBy(x => x.q.PassageId ?? int.MaxValue)
            .ThenBy(x => x.i)
            .Select(x => x.q)
            .ToList();
        for (var i = 0; i < questions.Count; i++) questions[i].Order = i + 1;

        var skillCounts = SkillCounts(questions);
        var countsKey = StructureKeyOf(skillCounts);
        var seriesToken = Guid.NewGuid().ToString("N")[..16];
        if (request.ComparableWithQuizId is int previousId)
        {
            var previous = await uow.ClassQuizzes.Query().AsNoTracking()
                .FirstOrDefaultAsync(q => q.Id == previousId && q.CohortId == cohort.Id && !q.IsDeleted, cancellationToken);
            if (previous is null) return Invalid("Bài kiểm tra dùng để so sánh không thuộc lớp này.");
            var parts = previous.StructureKey.Split('|', 2);
            if (parts.Length != 2 || parts[1] != countsKey || !parts[0].StartsWith("s:", StringComparison.Ordinal))
                return Invalid("Chỉ so sánh được với bài kiểm tra có cùng số câu theo từng kỹ năng.");
            seriesToken = parts[0][2..];
        }
        var version = new PlacementAttemptSnapshotDocument
        {
            SchemaVersion = 2,
            AssessmentTargetLevelId = levelId,
            TimeLimitMinutes = request.TimeLimitMinutes,
            CatalogLevels = [new PlacementSnapshotLevelCatalogItem { JlptLevelId = levelId, JlptLevelName = levelCode, Rank = JlptCurriculum.Rank(levelCode) }],
            Questions = questions,
            Purpose = ClassQuizPurpose,
            CohortId = cohort.Id,
        };

        var quiz = new ClassQuiz
        {
            CohortId = cohort.Id,
            MentorId = actor.Id,
            CertificateLevelId = levelId,
            Title = title,
            TimeLimitMinutes = request.TimeLimitMinutes,
            DueAtUtc = dueUtc,
            SkillCodes = string.Join(",", skillCounts.Select(s => s.SkillCode)),
            QuestionCount = questions.Count,
            QuestionSnapshotJson = JsonSerializer.Serialize(version, JsonOptions),
            StructureKey = $"s:{seriesToken}|{countsKey}",
            Status = "Published",
            PublishedAtUtc = now,
            CreatedAtUtc = now,
            Assignments = recipients.Select(e => new ClassQuizAssignment
            {
                LearnerId = e.LearnerId,
                EnrollmentId = e.Id,
                AssignedAtUtc = now,
            }).ToList(),
        };

        var sent = new List<Notification>();
        var locked = false;
        await uow.ExecuteInTransactionAsync(async token =>
        {
            if (await ClassRecordLock.IsCompletedUnderLockAsync(uow, cohort.Id, token))
            {
                locked = true;
                return;
            }
            await uow.ClassQuizzes.AddAsync(quiz, token);
            await uow.SaveChangesAsync(token);
            foreach (var a in quiz.Assignments)
            {
                var key = $"class-quiz:{quiz.Id}:{a.LearnerId}";
                if (await uow.Notifications.AnyAsync(n => n.IdempotencyKey == key, token)) continue;
                var notification = new Notification
                {
                    UserId = a.LearnerId,
                    Title = "Bài kiểm tra mới",
                    Message = quiz.Title,
                    Type = "ClassQuiz",
                    IsRead = false,
                    CreatedDate = now,
                    LinkUrl = $"/my-courses/{a.EnrollmentId}/?section=homework&hwTab=quiz&quizAssignmentId={a.Id}",
                    IdempotencyKey = key,
                };
                await uow.Notifications.AddAsync(notification, token);
                sent.Add(notification);
            }
            await uow.SaveChangesAsync(token);
        }, cancellationToken);

        if (locked)
            return ApiResponse<MentorQuizDetailDto>.Fail(ClassRecordLock.Message, HttpStatusCode.Conflict, ClassRecordLock.ErrorCode);

        if (notifications is not null)
        {
            foreach (var n in sent)
            {
                try { await notifications.BroadcastPersistedNotificationAsync(n, cancellationToken); }
                catch (Exception) when (!cancellationToken.IsCancellationRequested) { /* realtime is best-effort; the row is persisted */ }
            }
        }

        return await GetMentorQuizDetailAsync(quiz.Id, cancellationToken) is { IsSuccess: true } created
            ? ApiResponse<MentorQuizDetailDto>.Created(created.Result!)
            : ApiResponse<MentorQuizDetailDto>.Fail("Đã giao bài kiểm tra nhưng chưa tải lại được chi tiết.", HttpStatusCode.InternalServerError);
    }

    // ---------------------------------------------------------------- Mentor: list & detail

    public async Task<ApiResponse<List<MentorQuizListItemDto>>> GetMentorQuizzesAsync(int? cohortId, CancellationToken cancellationToken = default)
    {
        var actor = claims.GetUserClaim();
        if (actor.Role is not (Role.Mentor or Role.Admin))
            return ApiResponse<List<MentorQuizListItemDto>>.Fail("Bạn không có quyền xem bài kiểm tra.", HttpStatusCode.Forbidden);
        var query = uow.ClassQuizzes.Query().AsNoTracking().Where(q => !q.IsDeleted);
        if (actor.Role == Role.Mentor) query = query.Where(q => q.Cohort.MentorId == actor.Id);
        if (cohortId.HasValue) query = query.Where(q => q.CohortId == cohortId.Value);
        var quizzes = await query.Include(q => q.Cohort).Include(q => q.CertificateLevel).Include(q => q.Assignments)
            .OrderByDescending(q => q.PublishedAtUtc).ToListAsync(cancellationToken);
        await FinalizeExpiredAsync(quizzes.SelectMany(q => q.Assignments), cancellationToken);
        var attempts = await LoadAttemptsAsync(quizzes.SelectMany(q => q.Assignments), cancellationToken);
        var completed = await uow.ClassQuizAssignments.Query().AsNoTracking()
            .Where(a => quizzes.Select(q => q.Id).Contains(a.QuizId) && a.CompletedAtUtc != null)
            .Select(a => a.Id).ToListAsync(cancellationToken);
        return ApiResponse<List<MentorQuizListItemDto>>.Success(quizzes.Select(q => ToListItem(q, attempts, completed.ToHashSet())).ToList());
    }

    public async Task<ApiResponse<MentorQuizDetailDto>> GetMentorQuizDetailAsync(int quizId, CancellationToken cancellationToken = default)
    {
        var actor = claims.GetUserClaim();
        var quiz = await uow.ClassQuizzes.Query().AsNoTracking()
            .Include(q => q.Cohort).Include(q => q.CertificateLevel)
            .Include(q => q.Assignments).ThenInclude(a => a.Learner)
            .FirstOrDefaultAsync(q => q.Id == quizId && !q.IsDeleted, cancellationToken);
        if (quiz is null || (actor.Role == Role.Mentor && quiz.Cohort.MentorId != actor.Id) || actor.Role is not (Role.Mentor or Role.Admin))
            return ApiResponse<MentorQuizDetailDto>.NotFound("Không tìm thấy bài kiểm tra.");
        await FinalizeExpiredAsync(quiz.Assignments, cancellationToken);
        var assignments = await uow.ClassQuizAssignments.Query().AsNoTracking().Include(a => a.Learner)
            .Where(a => a.QuizId == quiz.Id).ToListAsync(cancellationToken);
        quiz.Assignments = assignments;
        var attempts = await LoadAttemptsAsync(assignments, cancellationToken);
        var now = DateTime.UtcNow;
        var learners = assignments
            .Select(a => LearnerRow(quiz, a, attempts.GetValueOrDefault(a.AttemptId ?? 0), now))
            .OrderBy(r => r.LearnerName)
            .ToList();
        var version = Version(quiz);
        // The Mentor sees the full version incl. answer key.
        var questions = version.Questions.Select(q => ToQuestionDto(q, quiz.CertificateLevel.Code, includeAnswer: true, includeSelection: false)).ToList();
        return ApiResponse<MentorQuizDetailDto>.Success(new MentorQuizDetailDto(
            ToListItem(quiz, attempts, assignments.Where(a => a.CompletedAtUtc != null).Select(a => a.Id).ToHashSet()),
            learners,
            questions));
    }

    public async Task<ApiResponse<QuizResultDto>> GetMentorLearnerResultAsync(int assignmentId, CancellationToken cancellationToken = default)
    {
        var actor = claims.GetUserClaim();
        var assignment = await LoadAssignmentAsync(assignmentId, cancellationToken);
        if (assignment is null || actor.Role is not (Role.Mentor or Role.Admin)
            || (actor.Role == Role.Mentor && assignment.Quiz.Cohort.MentorId != actor.Id))
            return ApiResponse<QuizResultDto>.NotFound("Không tìm thấy bài làm.");
        return await BuildResultAsync(assignment, releaseAnswers: true, cancellationToken);
    }

    // ---------------------------------------------------------------- Learner

    public async Task<ApiResponse<List<LearnerQuizCardDto>>> GetLearnerQuizzesAsync(int? cohortId, CancellationToken cancellationToken = default)
    {
        var actor = claims.GetUserClaim();
        if (actor.Role != Role.Learner)
            return ApiResponse<List<LearnerQuizCardDto>>.Fail("Chỉ học viên mới xem được bài kiểm tra của mình.", HttpStatusCode.Forbidden);
        var query = uow.ClassQuizAssignments.Query().AsNoTracking()
            .Where(a => a.LearnerId == actor.Id && !a.Quiz.IsDeleted && a.Quiz.Status == "Published");
        if (cohortId.HasValue) query = query.Where(a => a.Quiz.CohortId == cohortId.Value);
        var assignments = await query.Include(a => a.Quiz).ThenInclude(q => q.Cohort)
            .Include(a => a.Quiz).ThenInclude(q => q.CertificateLevel)
            .ToListAsync(cancellationToken);
        await FinalizeExpiredAsync(assignments, cancellationToken);
        var refreshed = await uow.ClassQuizAssignments.Query().AsNoTracking()
            .Where(a => assignments.Select(x => x.Id).Contains(a.Id))
            .Select(a => new { a.Id, a.CompletedAtUtc, a.AttemptId }).ToListAsync(cancellationToken);
        foreach (var a in assignments)
        {
            var r = refreshed.First(x => x.Id == a.Id);
            a.CompletedAtUtc = r.CompletedAtUtc;
            a.AttemptId = r.AttemptId;
        }
        var attempts = await LoadAttemptsAsync(assignments, cancellationToken);
        var now = DateTime.UtcNow;
        return ApiResponse<List<LearnerQuizCardDto>>.Success(assignments
            .Select(a => Card(a, attempts.GetValueOrDefault(a.AttemptId ?? 0), now))
            .OrderBy(c => c.Status == "Completed" || c.Status == "Overdue" ? 1 : 0)
            .ThenBy(c => c.DueAtUtc)
            .ToList());
    }

    public async Task<ApiResponse<QuizResultDto>> GetLearnerResultAsync(int assignmentId, CancellationToken cancellationToken = default)
    {
        var actor = claims.GetUserClaim();
        var assignment = await LoadAssignmentAsync(assignmentId, cancellationToken);
        if (assignment is null || actor.Role != Role.Learner || assignment.LearnerId != actor.Id)
            return ApiResponse<QuizResultDto>.NotFound("Không tìm thấy bài kiểm tra của bạn.");
        // Answer keys stay hidden until every recipient has finished or the deadline has passed.
        var allDone = await uow.ClassQuizAssignments.Query().AsNoTracking()
            .Where(a => a.QuizId == assignment.QuizId).AllAsync(a => a.CompletedAtUtc != null, cancellationToken);
        var release = allDone || DateTime.UtcNow >= BusinessDateHelper.EnsureUtc(assignment.Quiz.DueAtUtc);
        return await BuildResultAsync(assignment, release, cancellationToken);
    }

    // ---------------------------------------------------------------- helpers

    private async Task<ApiResponse<QuizResultDto>> BuildResultAsync(ClassQuizAssignment assignment, bool releaseAnswers, CancellationToken ct)
    {
        await FinalizeExpiredAsync([assignment], ct);
        var current = await uow.ClassQuizAssignments.Query().AsNoTracking().Include(a => a.Attempt)
            .FirstAsync(a => a.Id == assignment.Id, ct);
        if (current.Attempt is not { IsCompleted: true } attempt || !TryDeserializeSnapshot(attempt.QuestionSnapshotJson, out var snapshot))
            return ApiResponse<QuizResultDto>.Fail("Bài kiểm tra chưa được nộp.", HttpStatusCode.Conflict);
        assignment.CompletedAtUtc = current.CompletedAtUtc;
        assignment.AttemptId = current.AttemptId;
        var skills = SkillResults(snapshot);
        var correct = skills.Sum(s => s.CorrectCount);
        var total = skills.Sum(s => s.TotalCount);
        var card = Card(assignment, attempt, DateTime.UtcNow);
        var questions = snapshot.Questions
            .OrderBy(q => q.Order)
            .Select(q => ToQuestionDto(q, assignment.Quiz.CertificateLevel.Code, includeAnswer: releaseAnswers, includeSelection: true))
            .ToList();
        return ApiResponse<QuizResultDto>.Success(new QuizResultDto(
            card, correct, total, CourseCompetencyPolicy.Percent(correct, total),
            snapshot.CompletedResult?.DurationSeconds ?? 0,
            skills, releaseAnswers, releaseAnswers ? null : BusinessDateHelper.EnsureUtc(assignment.Quiz.DueAtUtc),
            questions));
    }

    private async Task<StudyCohort?> LoadMentorCohortAsync(int cohortId, CancellationToken ct)
    {
        var actor = claims.GetUserClaim();
        var cohort = await uow.StudyCohorts.Query().AsNoTracking()
            .Include(c => c.Enrollments)
            .FirstOrDefaultAsync(c => c.Id == cohortId, ct);
        if (cohort is null) return null;
        if (actor.Role == Role.Mentor && cohort.MentorId != actor.Id) return null;
        return actor.Role is Role.Mentor or Role.Admin ? cohort : null;
    }

    private async Task<(int Id, string Code)?> ResolveCohortLevelAsync(StudyCohort cohort, CancellationToken ct)
    {
        var code = (cohort.Level ?? string.Empty).Trim().ToUpperInvariant();
        if (code.Length == 0) return null;
        var level = await uow.CertificateLevels.Query().AsNoTracking()
            .FirstOrDefaultAsync(l => !l.IsDeleted && l.Code == code, ct);
        return level is null ? null : (level.Id, level.Code.Trim().ToUpperInvariant());
    }

    private async Task<ClassQuizAssignment?> LoadAssignmentAsync(int assignmentId, CancellationToken ct)
        => await uow.ClassQuizAssignments.Query().AsNoTracking()
            .Include(a => a.Quiz).ThenInclude(q => q.Cohort)
            .Include(a => a.Quiz).ThenInclude(q => q.CertificateLevel)
            .FirstOrDefaultAsync(a => a.Id == assignmentId && !a.Quiz.IsDeleted, ct);

    private sealed record BankQuestion(MockQuestion Question, string SkillCode, string TestTitle);

    /// <summary>Approved, auto-gradable single-choice questions of the level, excluding the protected assessment bank.</summary>
    private async Task<List<BankQuestion>> LoadBankQuestionsAsync(int levelId, IReadOnlyCollection<int>? onlyIds, CancellationToken ct)
    {
        var approved = MockContentReviewState.ApprovedQuestionIds(uow);
        var query = uow.QuestionBankItems.Query().AsNoTracking()
            .Where(q => approved.Contains(q.Id)
                && q.MockTestSection != null
                && q.MockTestSection.MockTest.CertificateLevelId == levelId
                && q.MockTestSection.MockTest.ExamKind != ExamKind.Placement
                && !q.MockTestSection.MockTest.IsArchivedVersion);
        if (onlyIds is not null) query = query.Where(q => onlyIds.Contains(q.Id));
        var rows = await query
            .Include(q => q.Options)
            .Include(q => q.Passage)
            .Include(q => q.MockTestSection!).ThenInclude(s => s.LanguageSkill)
            .Include(q => q.MockTestSection!).ThenInclude(s => s.MockTest)
            .AsSplitQuery()
            .ToListAsync(ct);
        var result = new List<BankQuestion>();
        foreach (var q in rows)
        {
            if (SentenceOrdering.IsType(q.QuestionType) || !HasUsablePrompt(q)) continue;
            var skill = JlptSkillAssessmentPolicy.Classify(q.MockTestSection!.LanguageSkill?.Name);
            if (skill is null) continue;
            var options = (q.Options ?? []).Where(o => !o.IsDeleted && (!string.IsNullOrWhiteSpace(o.OptionText) || !string.IsNullOrWhiteSpace(o.ImageUrl))).ToList();
            if (options.Count < 2 || options.Count(o => o.IsCorrect) != 1) continue;
            if (skill == JlptStudySkill.Listening && string.IsNullOrWhiteSpace(ResolveQuestionAudioUrl(q))) continue;
            if (q.PassageId.HasValue && (q.Passage is null || q.Passage.IsDeleted)) continue;
            result.Add(new BankQuestion(q, skill.Value.ToString().ToLowerInvariant(), q.MockTestSection.MockTest.Title ?? string.Empty));
        }
        return result
            .OrderBy(b => Array.IndexOf(SkillOrder, b.SkillCode))
            .ThenBy(b => b.Question.PassageId ?? int.MaxValue)
            .ThenBy(b => b.Question.Id)
            .ToList();
    }

    private static PlacementSnapshotQuestionItem FromBank(BankQuestion b, int levelId, string levelCode)
    {
        var q = b.Question;
        var options = (q.Options ?? []).Where(o => !o.IsDeleted && (!string.IsNullOrWhiteSpace(o.OptionText) || !string.IsNullOrWhiteSpace(o.ImageUrl)))
            .OrderBy(o => o.SortOrder).ThenBy(o => o.Id).ToList();
        return new PlacementSnapshotQuestionItem
        {
            QuestionId = q.Id,
            MockTestId = q.MockTestSection!.MockTestId,
            MockTestSectionId = q.MockTestSection.Id,
            SectionTitle = q.MockTestSection.Title ?? SkillLabel(b.SkillCode),
            SectionOrder = Array.IndexOf(SkillOrder, b.SkillCode) + 1,
            LanguageSkillName = q.MockTestSection.LanguageSkill?.Name ?? SkillEnglish(b.SkillCode),
            JlptLevelId = levelId,
            JlptLevelName = levelCode,
            Content = q.QuestionText ?? string.Empty,
            AudioUrl = ResolveQuestionAudioUrl(q),
            ImageUrl = q.ImageUrl,
            PassageId = q.PassageId,
            PassageTitle = q.Passage?.Title,
            PassageText = q.Passage?.PassageText,
            PassageInstructions = q.Passage?.Instructions,
            PassageImageUrl = q.Passage?.ImageUrl,
            CorrectOptionId = options.First(o => o.IsCorrect).Id,
            Explanation = q.Explanation,
            Topic = q.Topic,
            Options = options.Select(o => new PlacementSnapshotOptionItem
            {
                OptionId = o.Id,
                Content = o.OptionText ?? string.Empty,
                ImageUrl = o.ImageUrl,
                Order = o.SortOrder,
                IsCorrect = o.IsCorrect,
            }).ToList(),
        };
    }

    private static QuizQuestionDto ToBankDto(BankQuestion b, string levelCode)
    {
        var item = FromBank(b, 0, levelCode);
        var dto = ToQuestionDto(item, levelCode, includeAnswer: true, includeSelection: false);
        return dto with { Difficulty = b.Question.Difficulty, Source = b.TestTitle };
    }

    private static QuizQuestionDto ToQuestionDto(PlacementSnapshotQuestionItem q, string levelCode, bool includeAnswer, bool includeSelection)
        => new(
            q.QuestionId,
            SkillCodeOf(q.LanguageSkillName),
            levelCode.Trim().ToUpperInvariant(),
            q.Content,
            q.ImageUrl,
            q.AudioUrl,
            q.PassageId,
            q.PassageTitle,
            q.PassageText,
            q.Topic,
            null,
            null,
            q.MockTestSectionId <= 0,
            q.Options.OrderBy(o => o.Order).Select(o => new QuizOptionDto(o.OptionId, o.Content, o.ImageUrl, includeAnswer ? o.IsCorrect : null)).ToList(),
            includeAnswer ? q.CorrectOptionId : null,
            includeSelection ? q.SelectedOptionId : null,
            includeSelection && includeAnswer ? q.IsCorrect : null,
            includeAnswer ? q.Explanation : null);

    private async Task FinalizeExpiredAsync(IEnumerable<ClassQuizAssignment> assignments, CancellationToken ct)
    {
        var ids = assignments.Where(a => a.AttemptId.HasValue && a.CompletedAtUtc is null).Select(a => a.AttemptId!.Value).Distinct().ToList();
        if (ids.Count > 0) await engine.FinalizeExpiredClassQuizAttemptsAsync(ids, ct);
    }

    private async Task<Dictionary<int, MockTestAttempt>> LoadAttemptsAsync(IEnumerable<ClassQuizAssignment> assignments, CancellationToken ct)
    {
        var ids = assignments.Where(a => a.AttemptId.HasValue).Select(a => a.AttemptId!.Value).Distinct().ToList();
        if (ids.Count == 0) return [];
        // Re-read after finalisation so assignment completion and scores are current.
        return await uow.MockTestAttempts.Query().AsNoTracking().Where(a => ids.Contains(a.Id)).ToDictionaryAsync(a => a.Id, ct);
    }

    private static MentorQuizListItemDto ToListItem(ClassQuiz quiz, IReadOnlyDictionary<int, MockTestAttempt> attempts, IReadOnlySet<int> completedAssignmentIds)
    {
        var scores = quiz.Assignments
            .Where(a => a.AttemptId.HasValue && attempts.TryGetValue(a.AttemptId.Value, out var at) && at.IsCompleted)
            .Select(a => OverallPercent(attempts[a.AttemptId!.Value]))
            .Where(p => p.HasValue)
            .Select(p => p!.Value)
            .ToList();
        var version = Version(quiz);
        return new MentorQuizListItemDto(
            quiz.Id, quiz.CohortId, quiz.Cohort?.Name ?? string.Empty, quiz.Title,
            quiz.CertificateLevel?.Code ?? string.Empty,
            SkillCounts(version.Questions), quiz.QuestionCount, quiz.TimeLimitMinutes,
            BusinessDateHelper.EnsureUtc(quiz.DueAtUtc), BusinessDateHelper.EnsureUtc(quiz.PublishedAtUtc),
            quiz.Assignments.Count,
            quiz.Assignments.Count(a => completedAssignmentIds.Contains(a.Id) || a.CompletedAtUtc != null),
            scores.Count > 0 ? Math.Round(scores.Average(), 1) : null,
            DateTime.UtcNow >= BusinessDateHelper.EnsureUtc(quiz.DueAtUtc) || quiz.Cohort?.Status == "Completed" ? "Closed" : "Open",
            quiz.Cohort?.Status == "Completed",
            quiz.StructureKey);
    }

    private static QuizLearnerRowDto LearnerRow(ClassQuiz quiz, ClassQuizAssignment a, MockTestAttempt? attempt, DateTime now)
    {
        var status = StatusOf(quiz, a, attempt, now);
        List<QuizSkillResultDto> skills = [];
        int? correct = null, total = null;
        double? score = null;
        if (attempt is { IsCompleted: true } && TryDeserializeSnapshot(attempt.QuestionSnapshotJson, out var snap))
        {
            skills = SkillResults(snap);
            correct = skills.Sum(s => s.CorrectCount);
            total = skills.Sum(s => s.TotalCount);
            score = CourseCompetencyPolicy.Percent(correct.Value, total.Value);
        }
        return new QuizLearnerRowDto(
            a.Id, a.LearnerId, $"{a.Learner?.FirstName} {a.Learner?.LastName}".Trim(), a.Learner?.AvatarUrl, a.EnrollmentId,
            status,
            attempt is not null ? BusinessDateHelper.EnsureUtc(attempt.StartedAt) : null,
            a.CompletedAtUtc.HasValue ? BusinessDateHelper.EnsureUtc(a.CompletedAtUtc.Value) : null,
            score, correct, total, skills);
    }

    private static LearnerQuizCardDto Card(ClassQuizAssignment a, MockTestAttempt? attempt, DateTime now)
    {
        var version = Version(a.Quiz);
        return new LearnerQuizCardDto(
            a.Id, a.QuizId, a.Quiz.CohortId, a.EnrollmentId, a.Quiz.Cohort?.Name ?? string.Empty, a.Quiz.Title,
            a.Quiz.CertificateLevel?.Code ?? string.Empty,
            SkillCounts(version.Questions), a.Quiz.QuestionCount, a.Quiz.TimeLimitMinutes,
            BusinessDateHelper.EnsureUtc(a.Quiz.DueAtUtc),
            StatusOf(a.Quiz, a, attempt, now),
            a.AttemptId,
            a.CompletedAtUtc.HasValue ? BusinessDateHelper.EnsureUtc(a.CompletedAtUtc.Value) : null,
            attempt is { IsCompleted: true } ? OverallPercent(attempt) : null,
            a.Quiz.Cohort?.Status == "Completed");
    }

    /// <summary>NotStarted | InProgress | Completed | Overdue (deadline passed without a submitted attempt).</summary>
    private static string StatusOf(ClassQuiz quiz, ClassQuizAssignment a, MockTestAttempt? attempt, DateTime now)
    {
        if (a.CompletedAtUtc.HasValue || attempt is { IsCompleted: true }) return "Completed";
        if (attempt is not null && attempt.ExpiresAt is { } exp && BusinessDateHelper.EnsureUtc(exp) > now) return "InProgress";
        // A completed class closes every quiz that was not finished (no new attempt is possible).
        return now >= BusinessDateHelper.EnsureUtc(quiz.DueAtUtc) || quiz.Cohort?.Status == "Completed" ? "Overdue" : "NotStarted";
    }

    internal static List<QuizSkillResultDto> SkillResults(PlacementAttemptSnapshotDocument snapshot)
        => CourseCompetencyPolicy.ScopedSkills(snapshot, null)
            .OrderBy(kv => Array.IndexOf(SkillOrder, kv.Key))
            .Select(kv => new QuizSkillResultDto(kv.Key, kv.Value.Correct, kv.Value.Total, CourseCompetencyPolicy.Percent(kv.Value.Correct, kv.Value.Total)))
            .ToList();

    private static double? OverallPercent(MockTestAttempt attempt)
    {
        if (!TryDeserializeSnapshot(attempt.QuestionSnapshotJson, out var snap)) return attempt.TotalScore;
        var skills = SkillResults(snap);
        var total = skills.Sum(s => s.TotalCount);
        return total > 0 ? CourseCompetencyPolicy.Percent(skills.Sum(s => s.CorrectCount), total) : null;
    }

    private static PlacementAttemptSnapshotDocument Version(ClassQuiz quiz)
        => TryDeserializeSnapshot(quiz.QuestionSnapshotJson, out var doc) ? doc : new PlacementAttemptSnapshotDocument();

    internal static List<QuizSkillCountDto> SkillCounts(IEnumerable<PlacementSnapshotQuestionItem> questions)
        => questions
            .GroupBy(q => SkillCodeOf(q.LanguageSkillName))
            .Where(g => SkillOrder.Contains(g.Key))
            .OrderBy(g => Array.IndexOf(SkillOrder, g.Key))
            .Select(g => new QuizSkillCountDto(g.Key, g.Count()))
            .ToList();

    internal static string StructureKeyOf(IEnumerable<QuizSkillCountDto> counts)
        => string.Join(",", counts.OrderBy(c => c.SkillCode, StringComparer.Ordinal).Select(c => $"{c.SkillCode}:{c.QuestionCount}"));

    private static string SkillCodeOf(string? name)
        => JlptSkillAssessmentPolicy.Classify(name)?.ToString().ToLowerInvariant() ?? (name ?? string.Empty).Trim().ToLowerInvariant();

    private static int SkillRank(string? name) => Array.IndexOf(SkillOrder, SkillCodeOf(name)) is var i && i >= 0 ? i : 99;

    private static string SkillEnglish(string code) => code switch
    {
        "vocabulary" => "Vocabulary",
        "grammar" => "Grammar",
        "reading" => "Reading",
        _ => "Listening",
    };

    private static string SkillLabel(string code) => code switch
    {
        "vocabulary" => "Từ vựng",
        "grammar" => "Ngữ pháp",
        "reading" => "Đọc hiểu",
        _ => "Nghe hiểu",
    };

    /// <summary>Synthetic option ids for Mentor-authored questions, far outside the bank's identity range.</summary>
    private static int CustomOptionId(int customIndex, int optionIndex) => 1_800_000_000 + customIndex * 10 + optionIndex + 1;

    private static bool IsValidMediaUrl(string? url)
        => !string.IsNullOrWhiteSpace(url)
            && (Uri.TryCreate(url.Trim(), UriKind.Absolute, out var u) ? u.Scheme is "http" or "https" : url.Trim().StartsWith('/'));

    private static ApiResponse<MentorQuizDetailDto> Invalid(string message) => ApiResponse<MentorQuizDetailDto>.Fail(message);
}
