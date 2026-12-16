using System.Net;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using RikiPath.Application.EmailTemplates;
using RikiPath.Application.Exceptions;
using RikiPath.Application.Helpers;
using RikiPath.Application.IServices;
using RikiPath.Application.Requests.Homework;
using RikiPath.Application.Responses;
using RikiPath.Application.Responses.Homework;
using RikiPath.Domain.Entities;
using RikiPath.Domain.Enums;

namespace RikiPath.Application.Services;

public sealed partial class HomeworkService
{
    private static readonly JsonSerializerOptions HomeworkJson = new(JsonSerializerDefaults.Web);
    private static readonly JsonSerializerOptions HomeworkAiJson = new(JsonSerializerDefaults.Web)
    { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private const int ScanLimit = 10 * 1024 * 1024;
    private const int CorrectionLimit = 20;
    private const int QuestionReviewLimit = 20;
    private const int QuizCorrectionLimit = 12;
    private const int MaxMentorPromptLength = 1200;
    private const int MaxGradingBatchSize = 4;
    private const int MaxGradingInputBytes = 18000;
    private const int MaxGradingOutputTokens = 8000;
    private sealed record HomeworkFeedback(string Feedback, IReadOnlyList<HomeworkCorrection>? Corrections = null,
        IReadOnlyList<HomeworkQuestionReview>? QuestionReviews = null);
    private sealed record HomeworkAiCorrection(int? QuestionId, string Category, string Original, string Reason,
        string Correction, string? Location);
    private sealed record HomeworkAiDraft(decimal? Score, string? Feedback, HomeworkAiCorrection[]? Corrections,
        string[]? Warnings = null, HomeworkQuestionReview[]? QuestionReviews = null);
    private sealed record QuizError(int QuestionId, string Exercise, string Level, string Question, string? Original,
        List<string> CorrectOptions, string? Explanation);
    private sealed record QuizScore(double Score, string Level);

    private IReadOnlyDictionary<string, string> EffectiveHomeworkRubrics()
    {
        var configured = aiRuntimeOptions?.Value?.Prompts?.HomeworkLevelRubrics;
        return configured is { Count: > 0 }
            ? configured
            : RikiPath.Domain.AiPromptTemplatesSettings.CreateDefaultHomeworkRubrics();
    }

    private string EffectiveHomeworkGradingPrompt()
    {
        var configured = aiRuntimeOptions?.Value?.Prompts?.HomeworkGradingSystemPrompt;
        return string.IsNullOrWhiteSpace(configured)
            ? RikiPath.Domain.AiPromptTemplatesSettings.DefaultHomeworkGradingSystemPrompt
            : configured;
    }

    private static HomeworkGrade? PublishedGrade(GradingResult? grade)
    {
        if (grade is not { IsDeleted: false }) return null;
        if (!grade.OverallScore.HasValue && string.IsNullOrWhiteSpace(grade.FeedbackJson)) return null;
        var feedback = grade.FeedbackJson;
        IReadOnlyList<HomeworkCorrection>? corrections = null;
        IReadOnlyList<HomeworkQuestionReview>? questionReviews = null;
        try
        {
            var saved = JsonSerializer.Deserialize<HomeworkFeedback>(feedback, HomeworkJson);
            feedback = saved?.Feedback ?? feedback;
            corrections = saved?.Corrections;
            questionReviews = saved?.QuestionReviews;
        }
        catch (JsonException) { /* Keep previously stored feedback readable. */ }
        return new(grade.OverallScore, feedback, BusinessDateHelper.EnsureUtc(grade.GradedAt), corrections ?? [],
            questionReviews ?? []);
    }

    // Integration: teammate chỉ nhận JPG/PNG; Task 02 đã hỗ trợ PDF (bài viết dạng tài liệu) nên PDF được giữ, kiểm tra chữ ký "%PDF".
    public async Task<ApiResponse<HomeworkSubmissionDetail>> SubmitScanAsync(int id, IFormFile? file, CancellationToken ct,
        string? textContent = null)
    {
        if (storage is null)
            return ApiResponse<HomeworkSubmissionDetail>.Fail("Kho ảnh bài tập chưa sẵn sàng.", HttpStatusCode.ServiceUnavailable);
        if (file is not { Length: >= 8 and <= ScanLimit } || file.ContentType is not ("image/jpeg" or "image/png" or "application/pdf"))
            return ApiResponse<HomeworkSubmissionDetail>.Fail("Chọn ảnh JPG/PNG hoặc tệp PDF tối đa 10 MB.");
        await using (var stream = file.OpenReadStream())
        {
            var signature = new byte[8];
            await stream.ReadExactlyAsync(signature, ct);
            var valid = file.ContentType switch
            {
                "image/jpeg" => signature.AsSpan(0, 3).SequenceEqual(new byte[] { 255, 216, 255 }),
                "image/png" => signature.AsSpan().SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }),
                _ => signature.AsSpan(0, 4).SequenceEqual(new byte[] { 37, 80, 68, 70 }),
            };
            if (!valid) return ApiResponse<HomeworkSubmissionDetail>.Fail("Tệp tải lên không đúng định dạng đã chọn.");
        }
        try { return await SubmitInternalAsync(id, new(textContent, null), file, ct); }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException)
        {
            return ApiResponse<HomeworkSubmissionDetail>.Fail("Chưa lưu được ảnh bài nộp. Hãy thử lại.", HttpStatusCode.BadGateway);
        }
    }

    public async Task<PrivateVerificationReadResult?> ReadScanAsync(int id, CancellationToken ct)
    {
        var reference = await AssignmentsFor(claims.GetUserClaim(), null).AsNoTracking()
            .Where(a => a.Id == id && a.Submission != null && !a.Submission.IsDeleted)
            .Select(a => a.Submission!.PrivateScanReference ?? a.Submission.ScanStorageUrl).SingleOrDefaultAsync(ct);
        return reference is null || storage is null ? null : await storage.OpenPrivateVerificationAsync(reference, ct);
    }

    public async Task<ApiResponse<List<HomeworkAiBatchItem>>> CreateDraftsAsync(HomeworkAiBatchDraftRequest request, CancellationToken ct)
    {
        var actor = claims.GetUserClaim();
        if (actor.Role != Role.Mentor)
            return ApiResponse<List<HomeworkAiBatchItem>>.Fail("Chỉ Giáo viên mới được tạo gợi ý chấm bài.", HttpStatusCode.Forbidden);
        var ids = request.AssignmentIds;
        if (ids is not { Length: >= 1 and <= MaxGradingBatchSize } || ids.Any(id => id <= 0) || ids.Distinct().Count() != ids.Length)
            return ApiResponse<List<HomeworkAiBatchItem>>.Fail("Chọn từ 1 đến 4 bài tập khác nhau.");
        // The Mentor's extra instruction is optional: "AI hỗ trợ chấm" works with one click.
        if (request.MentorPrompt?.Trim().Length > MaxMentorPromptLength)
            return ApiResponse<List<HomeworkAiBatchItem>>.Fail("Yêu cầu chấm tối đa 1.200 ký tự.");
        var activeRubrics = EffectiveHomeworkRubrics();
        if (!string.IsNullOrWhiteSpace(request.JlptLevel) && !activeRubrics.ContainsKey(request.JlptLevel.Trim().ToUpperInvariant()))
            return ApiResponse<List<HomeworkAiBatchItem>>.Fail("Chỉ hỗ trợ chấm theo cấp JLPT N5, N4, N3 hoặc N2.");

        var authorized = await AssignmentsFor(actor, null).AsNoTracking()
            .Where(a => ids.Contains(a.Id) && a.Submission != null && !a.Submission.IsDeleted)
            .Select(a => new { a.LearnerId, a.CohortId }).ToListAsync(ct);
        if (authorized.Count != ids.Length)
            return ApiResponse<List<HomeworkAiBatchItem>>.NotFound("Có bài nộp không thuộc quyền chấm của bạn hoặc chưa được nộp.");
        if (authorized.Select(a => a.LearnerId).Distinct().Count() != 1)
            return ApiResponse<List<HomeworkAiBatchItem>>.Fail("Mỗi lần AI chỉ chấm bài của một học viên.");
        foreach (var cohortId in authorized.Select(a => a.CohortId).Distinct())
        {
            if (await ClassRecordLock.IsCompletedAsync(unit, cohortId, ct))
                return ApiResponse<List<HomeworkAiBatchItem>>.Fail(ClassRecordLock.Message, HttpStatusCode.Conflict, ClassRecordLock.ErrorCode);
        }

        var results = new List<HomeworkAiBatchItem>(ids.Length);
        foreach (var id in ids)
        {
            var item = await CreateDraftAsync(id, ct, request.JlptLevel, request.MentorPrompt, request.IncludeScore);
            results.Add(new HomeworkAiBatchItem(id, item.Result, item.ErrorMessage));
        }
        return ApiResponse<List<HomeworkAiBatchItem>>.Success(results);
    }

    public async Task<ApiResponse<HomeworkAiGradeDraft>> CreateDraftAsync(int id, CancellationToken ct,
        string? jlptLevel = null, string? mentorPrompt = null, bool includeScore = true)
    {
        var actor = claims.GetUserClaim();
        if (actor.Role != Role.Mentor)
            return ApiResponse<HomeworkAiGradeDraft>.Fail("Chỉ Giáo viên mới được tạo gợi ý chấm bài.", HttpStatusCode.Forbidden);
        var assignment = await AssignmentsFor(actor, null).AsTracking()
            .Include(a => a.Submission).ThenInclude(hs => hs!.Files)
            .Include(a => a.Attachments)
            .SingleOrDefaultAsync(a => a.Id == id, ct);
        if (assignment?.Submission is not { IsDeleted: false } submission)
            return ApiResponse<HomeworkAiGradeDraft>.NotFound("Chưa tìm thấy bài nộp của học viên.");
        if (await ClassRecordLock.IsCompletedAsync(unit, assignment.CohortId, ct))
            return ApiResponse<HomeworkAiGradeDraft>.Fail(ClassRecordLock.Message, HttpStatusCode.Conflict, ClassRecordLock.ErrorCode);
        if (grader is null)
            return await DraftUnavailableAsync(assignment, "Tính năng chấm bài AI chưa sẵn sàng. Giáo viên có thể chấm trực tiếp.", HttpStatusCode.ServiceUnavailable, ct);

        // One AI run per submission at a time (double click / two tabs): avoid spending quota twice.
        var inflightKey = $"hw-ai-inflight:{assignment.Id}";
        if (memoryCache?.TryGetValue(inflightKey, out _) == true)
            return ApiResponse<HomeworkAiGradeDraft>.Fail("AI đang phân tích bài làm này. Vui lòng chờ trong giây lát.",
                HttpStatusCode.Conflict, "HOMEWORK_AI_DRAFT_RUNNING");
        memoryCache?.Set(inflightKey, true, TimeSpan.FromMinutes(3));
        try
        {
            var definition = ReadAuthoredDefinition(assignment.AuthoredDefinitionJson);
            var warnings = new List<string>();

            // 1) Đề bài: Mentor text + prompt files (cached per file, reused for every learner of the giao bài).
            var promptParts = new List<string>();
            var promptIndex = 0;
            foreach (var file in assignment.Attachments.Where(a => !a.IsDeleted && a.Kind == HomeworkAssignmentAttachment.PromptKind)
                         .OrderBy(a => a.SortOrder).ThenBy(a => a.Id))
            {
                promptIndex++;
                if (await ExtractHomeworkFileTextAsync(file.StorageReference, file.ContentType, $"Tài liệu đề bài {promptIndex}", warnings, ct) is { } part)
                    promptParts.Add($"[Tài liệu đề bài {promptIndex}]\n{part}");
            }
            // 2) Đáp án / hướng dẫn chấm (Mentor-only): typed guide + answer-key files.
            var answerParts = new List<string>();
            if (!string.IsNullOrWhiteSpace(definition?.AnswerGuide)) answerParts.Add(definition.AnswerGuide.Trim());
            var answerIndex = 0;
            foreach (var file in assignment.Attachments.Where(a => !a.IsDeleted && a.Kind == HomeworkAssignmentAttachment.AnswerKeyKind)
                         .OrderBy(a => a.SortOrder).ThenBy(a => a.Id))
            {
                answerIndex++;
                if (await ExtractHomeworkFileTextAsync(file.StorageReference, file.ContentType, $"Tài liệu đáp án {answerIndex}", warnings, ct) is { } part)
                    answerParts.Add($"[Tài liệu đáp án {answerIndex}]\n{part}");
            }
            // 3) Bài làm: typed text first, then every submitted file in order (legacy single scan included).
            var learnerParts = new List<string>();
            if (!string.IsNullOrWhiteSpace(submission.TextContent)) learnerParts.Add(submission.TextContent.Trim());
            var recognizedParts = new List<string>();
            if (ScanReference(submission) is { } legacyScan
                && await ExtractHomeworkFileTextAsync(legacyScan, null, "Tệp bài làm", warnings, ct) is { } legacyText)
                recognizedParts.Add($"[Tệp bài làm]\n{legacyText}");
            var fileIndex = 0;
            foreach (var file in submission.Files.Where(f => !f.IsDeleted).OrderBy(f => f.SortOrder).ThenBy(f => f.Id))
            {
                fileIndex++;
                if (await ExtractHomeworkFileTextAsync(file.StorageReference, file.ContentType, $"Tệp bài làm {fileIndex}", warnings, ct) is { } part)
                    recognizedParts.Add($"[Tệp bài làm {fileIndex}]\n{part}");
            }
            learnerParts.AddRange(recognizedParts);
            var text = learnerParts.Count > 0 ? string.Join("\n\n", learnerParts) : null;
            string? transcription = recognizedParts.Count > 0 ? string.Join("\n\n", recognizedParts) : null;

            // Legacy speaking homework: the recording is transcribed only on this explicit request.
            if (definition?.Type == SpeakingHomework && string.IsNullOrWhiteSpace(text) &&
                !string.IsNullOrWhiteSpace(submission.PrivateAudioReference))
            {
                if (speechRecognition is null)
                    return await DraftUnavailableAsync(assignment, "Dịch vụ chuyển giọng nói thành văn bản chưa sẵn sàng. Giáo viên có thể chấm trực tiếp.",
                        HttpStatusCode.ServiceUnavailable, ct);
                string? transcribedText;
                try
                {
                    transcribedText = (await speechRecognition.TranscribeFromUrlAsync(submission.PrivateAudioReference, ct))
                        .TranscribedText?.Trim();
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception)
                {
                    return await DraftUnavailableAsync(assignment,
                        "Chưa chuyển đổi được bản thu âm tiếng Nhật. Giáo viên có thể nghe bản thu và chấm trực tiếp.",
                        HttpStatusCode.BadGateway, ct);
                }
                transcription = transcribedText;
                text = transcribedText;
            }

            var quizErrors = BuildQuizErrors(assignment.Title, definition, submission.SelectedOptionsJson);
            var quizScore = definition?.Type == MultipleChoiceHomework && definition.QuestionList.Length > 0
                ? new QuizScore(Math.Round((definition.QuestionList.Length - quizErrors.Count) * 100d / definition.QuestionList.Length, 2), definition.Level ?? "N5")
                : null;

            // Nothing readable → no AI call, no invented score. The Mentor grades from the original files.
            if (definition?.Type != MultipleChoiceHomework && string.IsNullOrWhiteSpace(text))
            {
                var reason = warnings.Count > 0
                    ? $"AI chưa đọc được bài làm ({string.Join("; ", warnings.Take(3))}). Giáo viên xem tệp gốc và chấm trực tiếp."
                    : "Chưa có nội dung đọc được để AI chấm. Giáo viên có thể xem bài nộp và chấm trực tiếp.";
                return await DraftUnavailableAsync(assignment, reason, HttpStatusCode.UnprocessableEntity, ct);
            }
            if (definition?.Type == MultipleChoiceHomework && quizScore is null)
                return await DraftUnavailableAsync(assignment, "Đề trắc nghiệm chưa có đáp án chuẩn để chấm.", HttpStatusCode.UnprocessableEntity, ct);

            var learnerText = text is not null && Encoding.UTF8.GetByteCount(text) > MaxGradingInputBytes
                ? Clip(text, MaxGradingInputBytes / 3, "Bài làm", warnings)
                : text;
            var pdfQuestionNumbers = submission.Files.Where(f => !f.IsDeleted
                    && (f.ContentType.Contains("pdf", StringComparison.OrdinalIgnoreCase)
                        || f.FileName.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase))).Any()
                ? Regex.Matches(text ?? string.Empty, @"(?:Câu|問)\s*(\d{1,2})\b", RegexOptions.IgnoreCase)
                    .Select(match => match.Groups[1].Value).Distinct(StringComparer.Ordinal).Take(QuestionReviewLimit).ToArray()
                : [];

            var levels = new List<string>();
            if (!string.IsNullOrWhiteSpace(jlptLevel)) levels.Add(jlptLevel.Trim().ToUpperInvariant());
            else if (definition?.Level is { } definedLevel) levels.Add(definedLevel);
            else levels.Add("N5");

            // Only grading material is sent: no learner name, email or file names.
            var payload = new
            {
                assignment.Title,
                assignment.Instructions,
                PromptMaterials = promptParts.Count > 0 ? Clip(string.Join("\n\n", promptParts), 12000, "Tài liệu đề bài", warnings) : null,
                AnswerGuide = answerParts.Count > 0 ? Clip(string.Join("\n\n", answerParts), 8000, "Đáp án", warnings) : null,
                Text = learnerText,
                ExtractionWarnings = warnings.Count > 0 ? warnings.Take(20).ToList() : null,
                WritingLevels = levels,
                Rubrics = levels.Where(EffectiveHomeworkRubrics().ContainsKey).Distinct().ToDictionary(l => l, l => EffectiveHomeworkRubrics()[l]),
                IncludeScore = includeScore,
                ScoringModeInstruction = includeScore
                    ? "Giáo viên chọn CHẤM ĐIỂM kèm đánh giá, nhận xét bài làm và giải thích các câu hỏi. Trả về score (0-100 nếu đủ căn cứ, hoặc null nếu thiếu căn cứ) cùng đầy đủ feedback, corrections và questionReviews (nếu bài có câu hỏi)."
                    : "Giáo viên chọn CHỈ đánh giá, nhận xét bài làm và giải thích các câu hỏi, KHÔNG chấm điểm số. Bắt buộc trả về score = null; vẫn viết đầy đủ feedback (đánh giá, nhận xét chi tiết bài làm), corrections (nếu có lỗi) và questionReviews (giải thích từng câu hỏi nếu bài có câu hỏi).",
                MentorPrompt = string.IsNullOrWhiteSpace(mentorPrompt) ? null : mentorPrompt.Trim(),
                QuizScore = quizScore,
                QuizErrors = quizErrors,
                AuthoredQuestions = definition?.Type == MultipleChoiceHomework
                    ? definition.QuestionList.Select((question, index) => new
                    {
                        QuestionId = index + 1,
                        question.Question,
                        question.Options,
                        CorrectOptionIndex = question.CorrectOptionIndex,
                        question.Explanation,
                        SelectedOptionIndex = ReadSelectedOptions(submission.SelectedOptionsJson)?
                            .ElementAtOrDefault(index)
                    })
                    : null
            };

            var raw = await grader.GenerateGradingJsonAsync(actor.Id,
                EffectiveHomeworkGradingPrompt(),
                JsonSerializer.Serialize(payload, HomeworkAiJson), ct,
                MaxGradingOutputTokens);
            var result = string.IsNullOrWhiteSpace(raw) ? null : JsonSerializer.Deserialize<HomeworkAiDraft>(raw, HomeworkJson);
            if (result is null || result.Score is < 0 or > 100 || result.Feedback?.Trim().Length is not (> 0 and <= 2000))
                return await DraftUnavailableAsync(assignment, "AI chưa tạo được nhận xét hợp lệ. Giáo viên có thể chấm trực tiếp.", HttpStatusCode.BadGateway, ct);

            // Objective multiple-choice is scored by the server answer key only when the Mentor chose to include a score.
            decimal? score = !includeScore
                ? null
                : quizScore is not null ? (decimal)quizScore.Score
                : result.Score is decimal suggested ? Math.Round(suggested, 2) : null;
            var corrections = (result.Corrections ?? [])
                .Where(c => !string.IsNullOrWhiteSpace(c.Category) && !string.IsNullOrWhiteSpace(c.Original)
                    && !string.IsNullOrWhiteSpace(c.Reason) && !string.IsNullOrWhiteSpace(c.Correction))
                .Take(CorrectionLimit)
                .Select(c => new HomeworkCorrection(
                    c.Category.Trim(),
                    c.Original.Trim(),
                    c.Reason.Trim(),
                    c.Correction.Trim(),
                    string.IsNullOrWhiteSpace(c.Location) ? null : c.Location.Trim()))
                .ToList();
            var aiReviews = (result.QuestionReviews ?? []).Take(QuestionReviewLimit).ToArray();
            var validReviews = aiReviews.Where(review => TryNormalizeQuestionReviews([review], out _))
                .GroupBy(review => review.QuestionNumber.Trim(), StringComparer.OrdinalIgnoreCase)
                .Select(group => group.First()).ToArray();
            TryNormalizeQuestionReviews(validReviews, out var questionReviews);
            if (pdfQuestionNumbers.Length > 0)
                questionReviews = questionReviews.Select(review => review with
                {
                    Verdict = "Unverifiable",
                    LearnerAnswer = null,
                    Explanation = "AI giải thích từng lựa chọn; Giáo viên đối chiếu dấu chọn trong PDF gốc."
                }).ToArray();
            if (pdfQuestionNumbers.Length > 0 && questionReviews.Count == 0)
                return await DraftUnavailableAsync(assignment,
                    "AI chưa tạo được lời giải từng câu từ PDF. Giáo viên hãy kiểm tra tệp và thử lại.",
                    HttpStatusCode.BadGateway, ct);
            if (pdfQuestionNumbers.Length > 0)
                score = null;
            var missingPdfQuestions = pdfQuestionNumbers
                .Where(number => !questionReviews.Any(review => review.QuestionNumber == number
                    && review.Options is { Count: >= 2 })).ToArray();
            var allWarnings = warnings
                .Concat((result.Warnings ?? []).Where(w => !string.IsNullOrWhiteSpace(w)).Select(w => w.Trim()).Take(10))
                .Concat(result.QuestionReviews is { Length: > QuestionReviewLimit }
                    ? ["AI chỉ nhận xét 20 câu đầu; Giáo viên cần kiểm tra các câu còn lại trong PDF."] : [])
                .Concat(validReviews.Length != aiReviews.Length
                    ? ["Một số nhận xét theo câu không hợp lệ đã được bỏ qua; Giáo viên cần kiểm tra PDF."] : [])
                .Concat(missingPdfQuestions.Length > 0
                    ? [$"AI chưa giải thích đủ các lựa chọn ở câu {string.Join(", ", missingPdfQuestions)}; Giáo viên cần kiểm tra PDF."] : [])
                .Concat(pdfQuestionNumbers.Length > 0
                    ? [includeScore
                        ? "AI chỉ giải thích từng câu; Giáo viên đối chiếu bản PDF và tự nhập điểm."
                        : "AI đã giải thích từng câu; Giáo viên đối chiếu bản PDF và hoàn thiện nhận xét."] : [])
                .Distinct(StringComparer.Ordinal)
                .Take(20)
                .ToList();

            // Mentor-only draft; never returned to learners and never published automatically.
            assignment.AiDraftFeedback = result.Feedback.Trim();
            assignment.AiDraftScore = score is decimal stored ? (double)stored : null;
            assignment.AiDraftGeneratedAtUtc = DateTime.UtcNow;
            assignment.AiDraftUnavailableReason = null;
            await unit.SaveChangesAsync(ct);

            return ApiResponse<HomeworkAiGradeDraft>.Success(new HomeworkAiGradeDraft(
                submission.Id,
                score,
                assignment.AiDraftFeedback,
                transcription,
                corrections,
                quizErrors.Any(error => result.Corrections?.Any(c => c.QuestionId == error.QuestionId) != true),
                levels,
                allWarnings,
                questionReviews,
                submission.RevisionCount));
        }
        catch (Exception ex) when (!ct.IsCancellationRequested && (ex is AiServiceException or AiQuotaExceededException or JsonException
            or HttpRequestException or InvalidOperationException or TaskCanceledException or FileNotFoundException))
        {
            return await DraftUnavailableAsync(assignment, "Chưa tạo được gợi ý chấm bằng AI. Hãy thử lại hoặc chấm trực tiếp.", HttpStatusCode.BadGateway, ct);
        }
        finally
        {
            memoryCache?.Remove(inflightKey);
        }
    }

    private static List<QuizError> BuildQuizErrors(string assignmentTitle, AuthoredDefinition? definition, string? selectedJson)
    {
        if (definition?.Type != MultipleChoiceHomework || definition.QuestionList.Length == 0)
            return [];

        var selected = ReadSelectedOptions(selectedJson) ?? [];
        var errors = new List<QuizError>();
        for (var index = 0; index < definition.QuestionList.Length; index++)
        {
            var question = definition.QuestionList[index];
            var selectedIndex = index < selected.Length ? selected[index] : -1;
            if (selectedIndex == question.CorrectOptionIndex) continue;
            var original = selectedIndex >= 0 && selectedIndex < question.Options.Length
                ? question.Options[selectedIndex]
                : "Bỏ trống";
            var correct = question.CorrectOptionIndex is int correctIndex && correctIndex >= 0 && correctIndex < question.Options.Length
                ? new List<string> { $"{(char)('A' + correctIndex)}. {question.Options[correctIndex]}" }
                : new List<string>();
            errors.Add(new QuizError(index + 1, assignmentTitle, definition.Level ?? "N5", question.Question,
                original, correct, question.Explanation));
        }
        return errors;
    }

    // Lỗi AI/OCR chỉ ghi lý do vào bài tập; bài nộp của học viên không bị thay đổi.
    private async Task<ApiResponse<HomeworkAiGradeDraft>> DraftUnavailableAsync(HomeworkAssignment assignment, string reason, HttpStatusCode status,
        CancellationToken ct)
    {
        assignment.AiDraftUnavailableReason = reason.Length > 500 ? reason[..500] : reason;
        await unit.SaveChangesAsync(ct);
        return ApiResponse<HomeworkAiGradeDraft>.Fail(reason, status, "HOMEWORK_AI_DRAFT_UNAVAILABLE", retryable: true);
    }

    public Task<ApiResponse<HomeworkGrade>> PublishGradeAsync(int id, PublishHomeworkGradeRequest request, CancellationToken ct)
        => PublishGradeCoreAsync(id, request, null, ct, request.ExpectedRevision);

    private async Task<ApiResponse<HomeworkGrade>> PublishGradeCoreAsync(int id, PublishHomeworkGradeRequest request, bool? passed,
        CancellationToken ct, int? expectedRevision = null)
    {
        var actor = claims.GetUserClaim();
        if (actor.Role != Role.Mentor) return ApiResponse<HomeworkGrade>.Fail("Chỉ Giáo viên mới được gửi kết quả chấm bài.", HttpStatusCode.Forbidden);
        var feedback = request.Feedback?.Trim();
        if (feedback?.Length is not (> 0 and <= 2000) || (request.Score.HasValue && request.Score.Value is < 0 or > 100))
            return ApiResponse<HomeworkGrade>.Fail("Nhập nhận xét tối đa 2000 ký tự và điểm (nếu có) từ 0 đến 100.");
        if (!TryNormalizeCorrections(request.Corrections, out var corrections))
            return ApiResponse<HomeworkGrade>.Fail("Mỗi lỗi cần có loại lỗi, nội dung sai, lý do và cách làm đúng. Có thể gửi tối đa 20 mục.");
        if (!TryNormalizeQuestionReviews(request.QuestionReviews, out var questionReviews))
            return ApiResponse<HomeworkGrade>.Fail("Nhận xét theo câu cần số câu, trạng thái và lời giải thích hợp lệ; tối đa 20 câu.");
        var serializedFeedback = JsonSerializer.Serialize(new HomeworkFeedback(feedback, corrections, questionReviews), HomeworkJson);

        var query = AssignmentsFor(actor, null).Where(a => a.Id == id);
        var learnerId = await query.Select(a => (int?)a.LearnerId).SingleOrDefaultAsync(ct);
        var response = ApiResponse<HomeworkGrade>.NotFound("Không tìm thấy bài tập của Giáo viên.");
        if (!learnerId.HasValue) return response;
        (int LearnerId, string Title, int? CohortId, double? Score, string Feedback, bool? Passed)? emailPayload = null;
        Notification? persistedNotification = null;
        await unit.ExecuteInTransactionAsync(async token =>
        {
            await unit.UserAccounts.GetByIdForUpdateAsync(learnerId.Value, token);
            var assignment = await query.AsTracking().Include(a => a.Submission).ThenInclude(s => s!.GradingResult).SingleOrDefaultAsync(token);
            if (assignment is not null && await ClassRecordLock.IsCompletedUnderLockAsync(unit, assignment.CohortId, token))
            {
                response = ApiResponse<HomeworkGrade>.Fail(ClassRecordLock.Message, HttpStatusCode.Conflict, ClassRecordLock.ErrorCode);
                return;
            }
            if (assignment?.Submission is not { IsDeleted: false } submission) return;
            if (submission.Id != request.SubmissionId)
            {
                response = ApiResponse<HomeworkGrade>.Fail("Bài nộp đã thay đổi. Hãy tải lại trước khi chấm.", HttpStatusCode.Conflict,
                    "HOMEWORK_SUBMISSION_CHANGED");
                return;
            }
            // The learner may edit before the deadline while the Mentor is grading: never publish against a stale version.
            if (expectedRevision is int revision && submission.RevisionCount != revision)
            {
                response = ApiResponse<HomeworkGrade>.Fail("Học viên vừa cập nhật bài làm. Hãy xem lại bài làm mới trước khi công bố.",
                    HttpStatusCode.Conflict, "HOMEWORK_SUBMISSION_CHANGED");
                return;
            }
            double? score = request.Score.HasValue ? (double)Math.Round(request.Score.Value, 2) : null;
            var previous = PublishedGrade(submission.GradingResult);
            if (previous is not null && previous.Score == score && submission.GradingResult?.FeedbackJson == serializedFeedback
                && (!passed.HasValue || assignment.Passed == passed))
            {
                response = ApiResponse<HomeworkGrade>.Success(previous);
                return;
            }

            var grade = submission.GradingResult;
            if (grade is null)
            {
                grade = new GradingResult { HomeworkSubmissionId = submission.Id, FeedbackJson = string.Empty };
                await unit.GradingResults.AddAsync(grade, token);
            }
            grade.OverallScore = score;
            grade.FeedbackJson = serializedFeedback;
            // PostgreSQL lưu tới micro giây; cắt trước để phản hồi lần đầu và lần gửi lại (idempotent) trùng nhau.
            var nowUtc = DateTime.UtcNow;
            grade.GradedAt = nowUtc.AddTicks(-(nowUtc.Ticks % 10));
            grade.IsDeleted = false;
            assignment.Status = "Graded";
            // Bản sao trên HomeworkAssignment để báo cáo/tiến độ Cohort (Task 02/05) đọc cùng một kết quả đã công bố.
            assignment.MentorScore = score;
            assignment.MentorFeedback = feedback;
            assignment.Passed = passed ?? assignment.Passed;
            // First publication time (KPI response SLA); later edits only move GradingResult.GradedAt.
            assignment.PublishedFeedbackAtUtc ??= grade.GradedAt;
            assignment.PublishedByMentorId = actor.Id;
            persistedNotification = await NotifyAsync(assignment.LearnerId, "Đã có kết quả bài tập", assignment.Title, assignment.CohortId, token,
                assignmentId: assignment.Id);
            await unit.SaveChangesAsync(token);
            emailPayload = (assignment.LearnerId, assignment.Title, assignment.CohortId, score, feedback, assignment.Passed);
            response = ApiResponse<HomeworkGrade>.Success(PublishedGrade(grade)!);
        }, ct);

        if (persistedNotification is not null && notificationService is not null)
        {
            await notificationService.BroadcastPersistedNotificationAsync(persistedNotification, ct);
        }

        if (emailPayload is { } graded)
        {
            await SendHomeworkGradedEmailBestEffortAsync(graded.LearnerId, graded.Title, graded.CohortId, graded.Score, graded.Feedback, graded.Passed, ct);
            if (sidebarNotifier is not null)
                await sidebarNotifier.NotifyUsersAsync([graded.LearnerId, actor.Id], "homework_graded", ct);
        }

        return response;
    }

    private async Task SendHomeworkGradedEmailBestEffortAsync(
        int learnerId,
        string assignmentTitle,
        int? cohortId,
        double? score,
        string feedback,
        bool? passed,
        CancellationToken ct)
    {
        if (emailService is null)
            return;

        try
        {
            var learner = await unit.UserAccounts.GetByIdAsync(learnerId, ct);
            if (learner is null || !NotificationPreferenceHelper.ShouldDeliverEmail(learner, "Homework"))
                return;

            var templates = emailTemplates ?? new EmailTemplateService(appSettings);
            var learnerName = UserNameHelper.FormatFullName(learner.FirstName, learner.LastName);
            var previewFeedback = feedback.Length > 260 ? $"{feedback[..257]}..." : feedback;
            var linkUrl = cohortId.HasValue ? $"/homework/?cohortId={cohortId.Value}" : "/homework/";
            var statusLabel = passed switch
            {
                true => "Đạt yêu cầu",
                false => "Cần ôn luyện thêm",
                _ => score.HasValue ? "Đã chấm" : "Đã nhận xét"
            };
            var tone = passed == false ? SakuraEmailTone.Warning : SakuraEmailTone.Success;

            var rendered = templates.BuildStudyNotification(new StudyNotificationEmailData(
                learnerName,
                $"Kết quả bài tập: {assignmentTitle} · RikiPath",
                "Thông báo học tập",
                score.HasValue ? "Bài tập về nhà của bạn đã được chấm" : "Giáo viên đã nhận xét bài tập về nhà của bạn",
                score.HasValue
                    ? "Giáo viên vừa hoàn tất chấm điểm và gửi nhận xét chi tiết cho bài nộp của bạn trên RikiPath."
                    : "Giáo viên vừa hoàn tất đánh giá, nhận xét chi tiết và giải thích bài làm của bạn trên RikiPath.",
                score.HasValue ? "Điểm đánh giá" : "Hình thức đánh giá",
                score.HasValue ? $"{score.Value / 10:0.##} / 10" : "Nhận xét chi tiết (không chấm điểm)",
                [
                    new("Bài tập", assignmentTitle),
                    new("Kết quả", statusLabel),
                    new("Thời gian công bố", EmailTemplateService.FormatVietnamDateTime(DateTime.UtcNow)),
                ],
                tone,
                "Nhận xét từ Giáo viên",
                previewFeedback,
                "Xem bài chấm chi tiết",
                linkUrl));

            await emailService.SendEmailAsync(learner.Email!, rendered, ct);
        }
        catch
        {
            // Email notification is best-effort and must never fail grading.
        }
    }

    private static bool TryNormalizeCorrections(IReadOnlyList<HomeworkCorrection>? input, out IReadOnlyList<HomeworkCorrection> normalized)
    {
        if (input is null or { Count: 0 })
        {
            normalized = [];
            return true;
        }
        if (input.Count > CorrectionLimit)
        {
            normalized = [];
            return false;
        }
        var list = new List<HomeworkCorrection>(input.Count);
        foreach (var item in input)
        {
            if (item is null
                || item.Category?.Trim() is not { Length: > 0 and <= 80 } category
                || item.Original?.Trim() is not { Length: > 0 and <= 800 } original
                || item.Reason?.Trim() is not { Length: > 0 and <= 1200 } reason
                || item.Correction?.Trim() is not { Length: > 0 and <= 800 } correction
                || item.Location?.Trim().Length > 300)
            {
                normalized = [];
                return false;
            }
            list.Add(new HomeworkCorrection(
                category,
                original,
                reason,
                correction,
                string.IsNullOrWhiteSpace(item.Location) ? null : item.Location.Trim()));
        }
        normalized = list;
        return true;
    }

    private static bool TryNormalizeQuestionReviews(IReadOnlyList<HomeworkQuestionReview>? input,
        out IReadOnlyList<HomeworkQuestionReview> normalized)
    {
        normalized = [];
        if (input is null or { Count: 0 }) return true;
        if (input.Count > QuestionReviewLimit) return false;
        var list = new List<HomeworkQuestionReview>(input.Count);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in input)
        {
            if (item is null
                || item.QuestionNumber?.Trim() is not { Length: > 0 and <= 40 } number
                || item.Verdict?.Trim() is not { } rawVerdict
                || item.Explanation?.Trim() is not { Length: > 0 and <= 600 } explanation
                || item.LearnerAnswer?.Trim().Length > 500
                || item.ExpectedAnswer?.Trim().Length > 500
                || item.Location?.Trim().Length > 300
                || item.QuestionText?.Trim().Length > 800
                || !seen.Add(number)) return false;

            var verdict = rawVerdict.ToLowerInvariant() switch
            {
                "correct" => "Correct",
                "incorrect" => "Incorrect",
                "unverifiable" => "Unverifiable",
                _ => null
            };
            if (verdict is null
                || (verdict != "Unverifiable" && string.IsNullOrWhiteSpace(item.LearnerAnswer))
                || (verdict == "Incorrect" && string.IsNullOrWhiteSpace(item.ExpectedAnswer))) return false;

            IReadOnlyList<HomeworkOptionReview>? options = null;
            if (item.Options is { Count: > 0 } rawOptions)
            {
                if (rawOptions.Count is < 2 or > 6) return false;
                var optionList = new List<HomeworkOptionReview>(rawOptions.Count);
                var labels = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var option in rawOptions)
                {
                    if (option is null
                        || option.Label?.Trim() is not { Length: > 0 and <= 10 } label
                        || option.Text?.Trim() is not { Length: > 0 and <= 500 } optionText
                        || option.Explanation?.Trim() is not { Length: > 0 and <= 600 } optionExplanation
                        || !labels.Add(label)) return false;
                    optionList.Add(new HomeworkOptionReview(label, optionText, option.IsCorrect, optionExplanation));
                }
                if (optionList.Count(option => option.IsCorrect) > 1) return false;
                options = optionList;
            }

            list.Add(new HomeworkQuestionReview(number, verdict,
                string.IsNullOrWhiteSpace(item.LearnerAnswer) ? null : item.LearnerAnswer.Trim(),
                string.IsNullOrWhiteSpace(item.ExpectedAnswer) ? null : item.ExpectedAnswer.Trim(),
                explanation,
                string.IsNullOrWhiteSpace(item.Location) ? null : item.Location.Trim(),
                string.IsNullOrWhiteSpace(item.QuestionText) ? null : item.QuestionText.Trim(), options));
        }
        normalized = list;
        return true;
    }

    private async Task<Notification> NotifyAsync(int learnerId, string title, string message, int? cohortId, CancellationToken ct,
        Guid? assignmentGroupKey = null, int? assignmentId = null)
    {
        var link = cohortId.HasValue ? $"/homework/?cohortId={cohortId}" : "/homework/";
        if (assignmentGroupKey.HasValue)
            link += $"{(link.Contains('?') ? '&' : '?')}assignmentGroupKey={assignmentGroupKey.Value:D}";
        if (assignmentId.HasValue)
            link += $"{(link.Contains('?') ? '&' : '?')}assignmentId={assignmentId.Value}";
        var notification = new Notification
        {
            UserId = learnerId,
            Title = title,
            Message = message,
            Type = "Homework",
            IsRead = false,
            CreatedDate = DateTime.UtcNow,
            LinkUrl = link,
        };
        await unit.Notifications.AddAsync(notification, ct);
        return notification;
    }
}
