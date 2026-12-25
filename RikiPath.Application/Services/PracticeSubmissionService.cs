using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RikiPath.Application.Exceptions;
using RikiPath.Application.IClients;
using RikiPath.Application.IServices;
using RikiPath.Application.Requests.Practice;
using RikiPath.Application.Responses;
using RikiPath.Application.Responses.Practice;
using RikiPath.Domain;
using RikiPath.Domain.Entities;
using RikiPath.Domain.Enums;
using System.Net;
using System.Text.Json;

namespace RikiPath.Application.Services
{
    public class PracticeSubmissionService(
        IUnitOfWork unitOfWork,
        IAiEssayGradingClient aiClient,
        IClaimService claimService,
        ILogger<PracticeSubmissionService> logger, ISpeakingAudioFeedbackClient speakingAudioClient,
        IFileStorageService? storage = null,
        IAwsAudioFileStorageService? audioStorage = null,
        IOptions<AiRuntimeSettings>? aiRuntimeOptions = null,
        ICertificateGradingRubricService? rubricService = null) : IPracticeSubmissionService
    {
        private AiRuntimeSettings CurrentAiSettings()
        {
            var settings = aiRuntimeOptions?.Value ?? new AiRuntimeSettings();
            settings.Prompts.EnsureDefaults();
            settings.EvaluationGuardrails.EnsureDefaults();
            return settings;
        }

        public async Task<ApiResponse<SubmitPracticeResponse>> SubmitAsync(
            SubmitPracticeRequest request, CancellationToken cancellationToken)
        {
            var maxTextLength = CurrentAiSettings().EvaluationGuardrails.MaxSubmissionTextLength;
            var validationError = ValidateSubmitRequest(request, maxTextLength);
            if (validationError is not null)
                return ApiResponse<SubmitPracticeResponse>.Fail(validationError);

            try
            {
                var userId = claimService.GetUserClaim().Id;
                if (request.AudioUrl?.StartsWith("s3://", StringComparison.Ordinal) == true &&
                    audioStorage?.IsRecordingOwnedBy(request.AudioUrl, userId) != true)
                    return ApiResponse<SubmitPracticeResponse>.Fail("Bản ghi âm không thuộc tài khoản của bạn.",
                        HttpStatusCode.Forbidden);

                var hasExplicitLevel = request.CertificateLevelId > 0;
                CertificateLevel? level = null;
                if (request.Type != SubmissionType.Speaking || hasExplicitLevel)
                    level = await ResolveSubmissionLevelAsync(userId, request.CertificateLevelId, cancellationToken);
                if (request.Type != SubmissionType.Speaking && level is null)
                    return ApiResponse<SubmitPracticeResponse>.Fail(
                        hasExplicitLevel ? "Cấp độ chứng chỉ không hợp lệ." : "Hệ thống chưa có cấp độ chứng chỉ khả dụng.",
                        HttpStatusCode.BadRequest);

                var submission = new PracticeSubmission
                {
                    UserId = userId,
                    Type = request.Type,
                    TextContent = request.TextContent?.Trim(),
                    ImageUrl = request.ImageUrl,
                    AudioUrl = request.AudioUrl,
                    Topic = request.Topic?.Trim(),
                    ReferenceText = request.Type == SubmissionType.Speaking ? request.ReferenceText : null,
                    CertificateLevelId = level?.Id,
                    SubmittedAt = DateTime.UtcNow,
                };

                await unitOfWork.PracticeSubmissions.AddAsync(submission, cancellationToken);
                await unitOfWork.SaveChangesAsync(cancellationToken);

                if (!request.GradeWithAi || !SupportsAiGrading(submission))
                {
                    return ApiResponse<SubmitPracticeResponse>.Success(new SubmitPracticeResponse
                    {
                        SubmissionId = submission.Id,
                        Type = submission.Type,
                        SubmittedAt = submission.SubmittedAt,
                        Grading = null,
                        GradingNote = request.GradeWithAi
                            ? $"Loại bài {submission.Type} chưa có nội dung hỗ trợ chấm tự động."
                            : null,
                    });
                }

                var levelCodeForAi = hasExplicitLevel && level is not null
                    ? (level.CertificateType is not null ? $"{level.CertificateType.Name} {level.Code}" : level.Code)
                    : string.Empty;
                var (effectivePrompts, activeRubric) = await ResolveEffectivePromptsAsync(
                    submission.Type, level?.Id, level?.CertificateTypeId, cancellationToken);
                var (grading, gradingNote) = await GradeAsync(
                    userId, submission.Type, submission.TextContent!, levelCodeForAi, submission.Topic,
                    effectivePrompts, cancellationToken);

                if (submission.Type == SubmissionType.Speaking)
                {
                    var audioFeedback = request.SpeakingAudioFeedback
                        ?? await AnalyzeStoredSpeakingAsync(userId, submission, effectivePrompts, cancellationToken);
                    if (grading is null && audioFeedback is not null)
                        grading = new GradingResultResponse { Criteria = [], GradedAt = DateTime.UtcNow };
                    if (grading is not null)
                    {
                        AiEvaluationVerificationHelper.FinalizeSpeakingGrading(
                            grading, audioFeedback, effectivePrompts);
                    }
                    if (grading is not null && audioFeedback is null && gradingNote is null)
                        gradingNote = string.IsNullOrWhiteSpace(submission.AudioUrl)
                            ? "Không có bản ghi âm để đánh giá tiêu chí phát âm; điểm tổng và band tạm tính theo phần bản chép lời."
                            : "Chưa phân tích được bản ghi âm; điểm tổng và band tạm tính theo phần bản chép lời.";
                }

                if (grading is not null)
                {
                    var gradedAt = DateTime.UtcNow;
                    grading.GradedAt = gradedAt;
                    var gradingResult = new GradingResult
                    {
                        PracticeSubmissionId = submission.Id,
                        RubricId = activeRubric?.Id,
                        OverallScore = grading.OverallScore,
                        FeedbackJson = JsonSerializer.Serialize(grading),
                        GradedAt = gradedAt,
                    };
                    await unitOfWork.GradingResults.AddAsync(gradingResult, cancellationToken);
                    await unitOfWork.SaveChangesAsync(cancellationToken);
                }

                return ApiResponse<SubmitPracticeResponse>.Success(new SubmitPracticeResponse
                {
                    SubmissionId = submission.Id,
                    Type = submission.Type,
                    SubmittedAt = submission.SubmittedAt,
                    Transcript = submission.Type == SubmissionType.Speaking ? submission.TextContent : null,
                    Grading = grading,
                    GradingNote = gradingNote,
                });
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                logger.LogError(ex, "Failed to submit practice.");
                return ApiResponse<SubmitPracticeResponse>.Fail(
                    "Không thể nộp bài lúc này, vui lòng thử lại.", HttpStatusCode.InternalServerError);
            }
        }

        public async Task<ApiResponse<PracticeSubmissionDetailResponse>> GetByIdAsync(
            int submissionId, CancellationToken cancellationToken)
        {
            try
            {
                var userId = claimService.GetUserClaim().Id;
                var submission = await unitOfWork.PracticeSubmissions.Query()
                    .Include(s => s.CertificateLevel)
                    .Include(s => s.GradingResult)
                    .FirstOrDefaultAsync(s => s.Id == submissionId, cancellationToken);

                if (submission is null)
                    return ApiResponse<PracticeSubmissionDetailResponse>.NotFound("Không tìm thấy bài nộp.");
                if (submission.UserId != userId)
                    return ApiResponse<PracticeSubmissionDetailResponse>.Fail(
                        "Bạn không có quyền xem bài nộp này.", HttpStatusCode.Forbidden);

                var audioUrl = submission.AudioUrl;
                if (audioUrl?.StartsWith("s3://", StringComparison.Ordinal) == true)
                    audioUrl = storage is not null && audioStorage?.IsRecordingOwnedBy(audioUrl, userId) == true
                        ? await storage.CreateSignedReadUrlAsync(audioUrl, cancellationToken) : null;

                return ApiResponse<PracticeSubmissionDetailResponse>.Success(new PracticeSubmissionDetailResponse
                {
                    Id = submission.Id,
                    Type = submission.Type,
                    TextContent = submission.TextContent,
                    ImageUrl = submission.ImageUrl,
                    AudioUrl = audioUrl,
                    Topic = submission.Topic,
                    ReferenceText = submission.ReferenceText,
                    CertificateLevelCode = submission.Type == SubmissionType.Speaking
                        ? string.Empty : submission.CertificateLevel?.Code ?? string.Empty,
                    SubmittedAt = submission.SubmittedAt,
                    Grading = DeserializeGrading(submission.GradingResult, submission.Type),
                });
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                logger.LogError(ex, "Failed to load practice submission. SubmissionId={Id}", submissionId);
                return ApiResponse<PracticeSubmissionDetailResponse>.Fail(
                    "Không thể tải bài nộp.", HttpStatusCode.InternalServerError);
            }
        }

        public async Task<ApiResponse<List<PracticeSubmissionSummaryResponse>>> GetMyHistoryAsync(
            CancellationToken cancellationToken)
        {
            try
            {
                var userId = claimService.GetUserClaim().Id;
                var submissions = await unitOfWork.PracticeSubmissions.Query()
                    .Where(s => s.UserId == userId)
                    .Include(s => s.CertificateLevel)
                    .Include(s => s.GradingResult)
                    .OrderByDescending(s => s.SubmittedAt)
                    .ToListAsync(cancellationToken);

                var history = submissions.Select(s =>
                {
                    var parsed = DeserializeGrading(s.GradingResult, s.Type);
                    return new PracticeSubmissionSummaryResponse
                    {
                        Id = s.Id,
                        Type = s.Type,
                        CertificateLevelCode = s.Type == SubmissionType.Speaking
                            ? string.Empty : s.CertificateLevel?.Code ?? string.Empty,
                        SubmittedAt = s.SubmittedAt,
                        IsGraded = s.GradingResult is not null,
                        OverallScore = parsed?.OverallScore ?? GetSummaryOverallScore(s.GradingResult, s.Type),
                        AwardedBandCode = parsed?.AwardedBand?.Code,
                        AwardedBandLabel = parsed?.AwardedBand?.Label,
                    };
                }).ToList();

                return ApiResponse<List<PracticeSubmissionSummaryResponse>>.Success(history);
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                logger.LogError(ex, "Failed to load practice submission history.");
                return ApiResponse<List<PracticeSubmissionSummaryResponse>>.Fail(
                    "Không thể tải lịch sử nộp bài.", HttpStatusCode.InternalServerError);
            }
        }

        public async Task<ApiResponse<SubmitPracticeResponse>> RegradeAsync(
            int submissionId, CancellationToken cancellationToken)
        {
            try
            {
                var userId = claimService.GetUserClaim().Id;
                var submission = await unitOfWork.PracticeSubmissions.Query()
                    .Include(s => s.CertificateLevel)
                    .Include(s => s.GradingResult)
                    .FirstOrDefaultAsync(s => s.Id == submissionId, cancellationToken);

                if (submission is null)
                    return ApiResponse<SubmitPracticeResponse>.NotFound("Không tìm thấy bài nộp.");
                if (submission.UserId != userId)
                    return ApiResponse<SubmitPracticeResponse>.Fail(
                        "Bạn không có quyền chấm lại bài này.", HttpStatusCode.Forbidden);
                if (!SupportsAiGrading(submission))
                    return ApiResponse<SubmitPracticeResponse>.Fail(
                        $"Loại bài {submission.Type} chưa hỗ trợ chấm tự động.", HttpStatusCode.BadRequest);

                var previousGrading = DeserializeGrading(submission.GradingResult, submission.Type);
                var (regradePrompts, regradeRubric) = await ResolveEffectivePromptsAsync(
                    submission.Type, submission.CertificateLevelId, submission.CertificateLevel?.CertificateTypeId, cancellationToken);
                var (grading, gradingNote) = await GradeAsync(
                    userId, submission.Type, submission.TextContent!,
                    submission.CertificateLevel?.Code ?? string.Empty,
                    submission.Topic, regradePrompts, cancellationToken);

                if (submission.Type == SubmissionType.Speaking)
                {
                    var freshAudioFeedback = await AnalyzeStoredSpeakingAsync(userId, submission, regradePrompts, cancellationToken);
                    var audioFeedback = freshAudioFeedback ?? previousGrading?.SpeakingAudioFeedback;
                    if (grading is null && freshAudioFeedback is not null)
                        grading = previousGrading ?? new GradingResultResponse { Criteria = [], GradedAt = DateTime.UtcNow };
                    if (grading is not null)
                    {
                        AiEvaluationVerificationHelper.FinalizeSpeakingGrading(
                            grading, audioFeedback, regradePrompts);
                    }
                    if (grading is not null && audioFeedback is null && gradingNote is null)
                        gradingNote = string.IsNullOrWhiteSpace(submission.AudioUrl)
                            ? "Không có bản ghi âm để đánh giá tiêu chí phát âm; điểm tổng và band tạm tính theo phần bản chép lời."
                            : "Chưa phân tích được bản ghi âm; điểm tổng và band tạm tính theo phần bản chép lời.";
                }

                if (grading is not null)
                {
                    var gradedAt = DateTime.UtcNow;
                    grading.GradedAt = gradedAt;
                    if (submission.GradingResult is not null)
                    {
                        submission.GradingResult.RubricId = regradeRubric?.Id ?? submission.GradingResult.RubricId;
                        submission.GradingResult.OverallScore = grading.OverallScore;
                        submission.GradingResult.FeedbackJson = JsonSerializer.Serialize(grading);
                        submission.GradingResult.GradedAt = gradedAt;
                        unitOfWork.GradingResults.Update(submission.GradingResult);
                    }
                    else
                    {
                        await unitOfWork.GradingResults.AddAsync(new GradingResult
                        {
                            PracticeSubmissionId = submission.Id,
                            RubricId = regradeRubric?.Id,
                            OverallScore = grading.OverallScore,
                            FeedbackJson = JsonSerializer.Serialize(grading),
                            GradedAt = gradedAt,
                        }, cancellationToken);
                    }
                    await unitOfWork.SaveChangesAsync(cancellationToken);
                }

                return ApiResponse<SubmitPracticeResponse>.Success(new SubmitPracticeResponse
                {
                    SubmissionId = submission.Id,
                    Type = submission.Type,
                    SubmittedAt = submission.SubmittedAt,
                    Transcript = submission.Type == SubmissionType.Speaking ? submission.TextContent : null,
                    Grading = grading,
                    GradingNote = gradingNote,
                });
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                logger.LogError(ex, "Failed to regrade practice submission. SubmissionId={Id}", submissionId);
                return ApiResponse<SubmitPracticeResponse>.Fail(
                    "Không thể chấm lại lúc này, vui lòng thử lại.", HttpStatusCode.InternalServerError);
            }
        }

        private async Task<CertificateLevel?> ResolveSubmissionLevelAsync(
            int userId, int requestedCertificateLevelId, CancellationToken cancellationToken)
        {
            if (requestedCertificateLevelId > 0)
            {
                return await unitOfWork.CertificateLevels.Query()
                    .AsNoTracking()
                    .Include(l => l.CertificateType)
                    .FirstOrDefaultAsync(l => l.Id == requestedCertificateLevelId
                        && !l.IsDeleted
                        && !l.CertificateType.IsDeleted
                        && l.CertificateType.IsActive, cancellationToken);
            }

            var targetLevelId = await unitOfWork.UserAccounts.Query()
                .AsNoTracking()
                .Where(u => u.Id == userId)
                .Select(u => u.TargetCertificateLevelId)
                .FirstOrDefaultAsync(cancellationToken);

            if (targetLevelId.HasValue && targetLevelId.Value > 0)
            {
                var targetLevel = await unitOfWork.CertificateLevels.Query()
                    .AsNoTracking()
                    .Include(l => l.CertificateType)
                    .FirstOrDefaultAsync(l => l.Id == targetLevelId.Value
                        && !l.IsDeleted
                        && !l.CertificateType.IsDeleted
                        && l.CertificateType.IsActive, cancellationToken);
                if (targetLevel is not null)
                    return targetLevel;
            }

            var visibleLevels = await unitOfWork.CertificateLevels.GetLearnerVisibleJlptLevelsAsync(cancellationToken);
            return visibleLevels.FirstOrDefault();
        }

        private async Task<(AiPromptTemplatesSettings Prompts, CertificateGradingRubric? Rubric)> ResolveEffectivePromptsAsync(
            SubmissionType type, int? certificateLevelId, int? certificateTypeId, CancellationToken cancellationToken)
        {
            var basePrompts = CurrentAiSettings().Prompts;
            if (rubricService is null)
                return (basePrompts, null);

            var scope = type == SubmissionType.Speaking
                ? CertificateGradingRubric.ScopePracticeSpeaking
                : CertificateGradingRubric.ScopePracticeWriting;
            var rubric = await rubricService.ResolveEffectiveRubricAsync(
                scope, certificateLevelId, certificateTypeId, cancellationToken);
            var effectivePrompts = rubric is not null
                ? rubricService.ApplyRubricToPrompts(basePrompts, rubric)
                : basePrompts;
            return (effectivePrompts, rubric);
        }

        private async Task<SpeakingAudioFeedback?> AnalyzeStoredSpeakingAsync(
            int userId, PracticeSubmission submission, AiPromptTemplatesSettings prompts, CancellationToken cancellationToken)
        {
            if (storage is null ||
                string.IsNullOrWhiteSpace(submission.AudioUrl) ||
                audioStorage?.IsRecordingOwnedBy(submission.AudioUrl, userId) != true)
                return null;

            try
            {
                var recording = await storage.OpenPrivateVerificationAsync(submission.AudioUrl, cancellationToken);
                await using var stream = recording.Content;
                return await speakingAudioClient.AnalyzeAsync(userId, stream, submission.ReferenceText,
                    submission.TextContent!, prompts, cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning("Pronunciation feedback unavailable for submission {SubmissionId}: {ErrorType}.",
                    submission.Id, ex.GetType().Name);
                return null;
            }
        }

        // =====================================================================
        // AI GRADING & VERIFICATION PIPELINE (Admin-governed prompts, rubrics & guardrails)
        // =====================================================================
        private async Task<(GradingResultResponse? Grading, string? Note)> GradeAsync(
            int userId, SubmissionType type, string essayText, string certificateLevelCode, string? topic,
            AiPromptTemplatesSettings prompts, CancellationToken cancellationToken)
        {
            var runtime = CurrentAiSettings();
            var guardrails = runtime.EvaluationGuardrails;
            var maxAttempts = Math.Clamp(guardrails.MaxAiRetryAttempts, 1, 5);

            var systemPrompt = type == SubmissionType.Speaking
                ? AiEvaluationVerificationHelper.BuildEffectiveSpeakingTranscriptSystemPrompt(prompts)
                : AiEvaluationVerificationHelper.BuildEffectiveEssaySystemPrompt(prompts);
            var userPrompt = AiEvaluationVerificationHelper.BuildGradingUserPrompt(essayText, type, certificateLevelCode, topic);
            string? lastError = null;

            for (var attempt = 1; attempt <= maxAttempts; attempt++)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var currentPrompt = lastError is null
                    ? userPrompt
                    : $"{userPrompt}\n\n[LƯU Ý] Lần trả lời trước bị từ chối vì: {lastError}. Hãy sửa lại.";

                string rawJson;
                try
                {
                    // Chỉ kiểm tra & trừ 1 RequestCount ở lần gọi đầu tiên; các lần retry do AI trả JSON lỗi
                    // không trừ oan lượt của học viên nhưng vẫn ghi nhận đầy đủ token tiêu thụ.
                    var isRetryAttempt = attempt > 1;
                    rawJson = AiEvaluationVerificationHelper.StripCodeFence(await aiClient.GenerateGradingJsonAsync(
                        userId, systemPrompt, currentPrompt, cancellationToken,
                        modelOverride: null, bypassQuota: isRetryAttempt, countRequest: !isRetryAttempt));
                }
                catch (AiQuotaExceededException)
                {
                    return (null, "AI tạm thời hết hạn mức chấm bài; bài đã được lưu, vui lòng dùng chức năng chấm lại sau.");
                }
                catch (AiServiceException ex)
                {
                    logger.LogError(ex, "AI essay grading service failed. UserId={UserId}", userId);
                    return (null, "Dịch vụ AI hiện không phản hồi; bài đã được lưu, vui lòng dùng chức năng chấm lại sau.");
                }

                var verified = AiEvaluationVerificationHelper.TryParseAndVerify(
                    rawJson, type, essayText, prompts, guardrails, out lastError);
                if (verified is not null)
                {
                    if (type == SubmissionType.Writing && guardrails.EnableEssayCrossCheck)
                    {
                        try
                        {
                            var crossCheckModel = string.IsNullOrWhiteSpace(guardrails.CrossCheckModel)
                                ? null
                                : guardrails.CrossCheckModel.Trim();
                            var raw2 = AiEvaluationVerificationHelper.StripCodeFence(
                                await aiClient.GenerateGradingJsonAsync(
                                    userId, systemPrompt, userPrompt, cancellationToken,
                                    modelOverride: crossCheckModel, bypassQuota: true, countRequest: false));
                            var verified2 = AiEvaluationVerificationHelper.TryParseAndVerify(
                                raw2, type, essayText, prompts, guardrails, out _);
                            if (verified2 is not null)
                                AiEvaluationVerificationHelper.ApplyCrossCheck(
                                    verified.Result, verified2.Result, guardrails,
                                    prompts.WritingScoringBands, prompts.WritingReferenceStandard);
                        }
                        catch (Exception ex) when (ex is not OperationCanceledException)
                        {
                            logger.LogWarning(ex, "AI essay cross-check pass skipped. UserId={UserId}", userId);
                        }
                    }
                    return (verified.Result, null);
                }

                logger.LogWarning("AI essay grading rejected (attempt {Attempt}/{Max}): {Reason}. UserId={UserId}",
                    attempt, maxAttempts, lastError, userId);
            }

            return (null, $"AI chấm bài trả về kết quả không hợp lệ ({lastError}); bài đã được lưu, vui lòng dùng chức năng chấm lại sau.");
        }

        private static bool SupportsAiGrading(PracticeSubmission submission) =>
            submission.Type is SubmissionType.Writing or SubmissionType.Speaking
            && !string.IsNullOrWhiteSpace(submission.TextContent);

        private static string? ValidateSubmitRequest(SubmitPracticeRequest request, int maxTextLength)
        {
            if (request.Topic?.Trim().Length > 500)
                return "Đề bài/chủ đề không được vượt quá 500 ký tự.";
            if (request.Type is not (SubmissionType.Speaking or SubmissionType.Writing) && request.CertificateLevelId <= 0)
                return "Vui lòng chọn cấp độ JLPT.";

            switch (request.Type)
            {
                case SubmissionType.Writing:
                    if (string.IsNullOrWhiteSpace(request.TextContent))
                        return "Bài luận (Writing) cần có nội dung TextContent.";
                    if (request.TextContent.Trim().Length > maxTextLength)
                        return $"Bài luận không được vượt quá {maxTextLength} ký tự.";
                    break;
                case SubmissionType.Kanji:
                    if (string.IsNullOrWhiteSpace(request.ImageUrl))
                        return "Bài Kanji cần có ảnh (ImageUrl).";
                    break;
                case SubmissionType.Speaking:
                    if (string.IsNullOrWhiteSpace(request.AudioUrl) && string.IsNullOrWhiteSpace(request.TextContent))
                        return "Bài nói cần có bản ghi âm hoặc bản chép lời.";
                    if (request.TextContent?.Trim().Length > maxTextLength)
                        return $"Bản chép lời không được vượt quá {maxTextLength} ký tự.";
                    break;
            }
            return null;
        }

        private static GradingResultResponse? DeserializeGrading(GradingResult? result, SubmissionType type)
        {
            if (result is null || string.IsNullOrWhiteSpace(result.FeedbackJson))
                return null;
            try
            {
                var parsed = JsonSerializer.Deserialize<GradingResultResponse>(
                    result.FeedbackJson, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                if (parsed is not null)
                {
                    parsed.GradedAt = result.GradedAt;
                    if (type == SubmissionType.Writing && parsed.Criteria is { } essayCriteria)
                    {
                        var scoredCriteria = essayCriteria
                            .Where(criterion => criterion is not null && !AiEvaluationVerificationHelper.IsLegacyKanjiCriterion(criterion.Name))
                            .ToList();
                        if (scoredCriteria.Count != essayCriteria.Count)
                        {
                            parsed.Criteria = scoredCriteria;
                            parsed.OverallScore = scoredCriteria.Count == 0
                                ? null
                                : scoredCriteria.Average(criterion => criterion.Score) * 10;
                        }
                    }
                    else if (type == SubmissionType.Speaking)
                    {
                        parsed.EvaluationMode = parsed.SpeakingAudioFeedback is null ? "transcript_only" : "audio_and_transcript";
                        parsed.AcousticAnalysisAvailable = parsed.SpeakingAudioFeedback is not null;
                    }
                }
                return parsed;
            }
            catch (JsonException)
            {
                return null;
            }
        }

        private static double? GetSummaryOverallScore(GradingResult? result, SubmissionType type)
        {
            if (result is null)
                return null;
            if (type != SubmissionType.Writing)
                return result.OverallScore;
            if (string.IsNullOrWhiteSpace(result.FeedbackJson)
                || !result.FeedbackJson.Contains("Chính tả & cách dùng Kanji", StringComparison.OrdinalIgnoreCase))
                return result.OverallScore;

            var grading = DeserializeGrading(result, type);
            return grading is null ? result.OverallScore : grading.OverallScore;
        }
    }
}
