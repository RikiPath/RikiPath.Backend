using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using RikiPath.Application.Exceptions;
using RikiPath.Application.IClients;
using RikiPath.Application.IServices;
using RikiPath.Application.Requests.Practice;
using RikiPath.Application.Responses;
using RikiPath.Application.Responses.Practice;
using RikiPath.Domain.Entities;
using RikiPath.Domain.Enums;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace RikiPath.Application.Services
{
    public class PracticeSubmissionService(
        IUnitOfWork unitOfWork,
        IAiEssayGradingClient aiClient,
        IClaimService claimService,
        ILogger<PracticeSubmissionService> logger, ISpeakingAudioFeedbackClient speakingAudioClient,
        IFileStorageService? storage = null,
        IAwsAudioFileStorageService? audioStorage = null) : IPracticeSubmissionService
    {
        private const int MaxAiAttempts = 2;
        private const int MaxTextContentLength = 4000;
        private const string LegacyKanjiEssayCriterionName = "Chính tả & cách dùng Kanji";

        private static readonly string[] RequiredEssayScoreCriteria =
        [
            "Nội dung & ý tưởng",
            "Ngữ pháp",
            "Từ vựng",
            "Cấu trúc & bố cục",
        ];

        private const string EssayGradingSystemPrompt = """
            Bạn chấm kỹ năng viết tiếng Nhật (作文) theo tiêu chí luyện viết của RikiPath. Chỉ đánh giá bài làm dựa trên nội dung tiếng Nhật thực tế (và đề bài/cấp độ tham chiếu nếu hệ thống có cung cấp). Mã cấp độ (nếu có) chỉ dùng để điều chỉnh kỳ vọng về kỹ năng viết; nếu không cung cấp cấp độ hoặc đề bài, đánh giá tự do theo chất lượng tiếng Nhật thực tế.
            Không quy đổi điểm sang điểm thi JLPT hoặc suy luận khả năng đỗ.
            BẮT BUỘC chấm đủ đúng 4 tiêu chí, mỗi tiêu chí thang điểm 0-10 và dùng đúng tên sau:
            "Nội dung & ý tưởng", "Ngữ pháp", "Từ vựng", "Cấu trúc & bố cục".
            overallScore là điểm tổng quy đổi thang 0-100 (trung bình 4 tiêu chí nhân 10).
            Không tạo tiêu chí, thang điểm hoặc điểm số riêng cho cách dùng Kanji.
            Chỉ đưa lỗi Kanji vào corrections khi có bằng chứng cụ thể: chọn sai Kanji theo nghĩa/cách đọc/ngữ cảnh,
            viết sai từ ghép hoặc okurigana, hoặc dùng Kanji/kana không phù hợp rõ ràng. Với mỗi lỗi, trích nguyên văn,
            đề xuất cách sửa và giải thích ngắn gọn. Nếu không có lỗi rõ ràng thì không tạo correction Kanji.
            Không ép người học dùng Kanji vượt quá cấp độ; không đánh lỗi cách viết kana hợp lệ chỉ vì có thể viết bằng Kanji.
            BẮT BUỘC luôn nhận xét định tính về cách dùng Kanji, không chấm điểm:
            - Nếu dùng Kanji phù hợp và không phát hiện lỗi, thêm đúng một ý bắt đầu bằng "Cách dùng Kanji:" vào strengths,
              nêu ngắn gọn điều người học đã làm tốt.
            - Nếu có lỗi Kanji, thêm đúng một ý bắt đầu bằng "Cách dùng Kanji:" vào improvements để nhận xét phần cần cải thiện;
              từng lỗi cụ thể vẫn phải có trong corrections cùng cách sửa và lý do.
            - Nếu bài không có đủ ví dụ Kanji để kết luận, nói rõ điều đó trong ý nhận xét ở improvements thay vì tự đoán.
            Không tạo tiêu chí Kanji có điểm. Toàn bộ kết quả phải có đúng một nhận xét "Cách dùng Kanji:" trong strengths hoặc improvements.
            Bài gửi lên là văn bản đã soạn hoặc văn bản OCR nhận dạng từ ảnh. Chỉ đánh giá cách dùng ký tự trong văn bản;
            không chấm thứ tự nét, hình dáng chữ viết tay hoặc chất lượng nhận dạng ảnh.
            Liệt kê cụ thể các lỗi tìm thấy trong corrections: original (câu/cụm gốc có lỗi),
            suggestion (cách sửa đề xuất), reason (giải thích ngắn gọn vì sao sai).
            corrections chỉ gồm lỗi ngữ pháp, từ vựng hoặc lỗi chính tả/Kanji có bằng chứng. Với lỗi Kanji, không chấm điểm;
            chỉ trích nguyên văn cụm sai, đề xuất cách sửa,
            giải thích ngắn vì sao sai. Nêu cách diễn đạt chưa tự nhiên khi có bằng chứng. Không tự tạo lỗi từ chữ đã xóa
            trong ảnh hoặc từ văn bản không có trong bài làm.
            Đưa ra nhận xét thẳng thắn, mang tính xây dựng, phù hợp trình độ người học.
            BẮT BUỘC: Toàn bộ nội dung (comment, strengths, improvements, reason...) viết 100% bằng
            TIẾNG VIỆT, không dùng tiếng Anh.
            Chỉ trả về một JSON object hợp lệ, không Markdown, đúng cấu trúc:
            { "overallScore": number, "criteria": [ { "name": string, "score": number, "comment": string } ],
              "strengths": string[], "improvements": string[],
              "corrections": [ { "original": string, "suggestion": string, "reason": string } ] }
            """;

        private const string SpeakingFeedbackSystemPrompt = """
            Bạn là trợ lý Riki AI nhận xét luyện nói tiếng Nhật cho học viên người Việt.
            Chỉ dựa vào bản chép lời để nhận xét ngữ pháp và từ vựng. Nếu có chủ đề hoặc câu mẫu, dùng làm ngữ cảnh; nếu không, học viên được nói tự do.
            Chỉ nêu lỗi ngữ pháp, trợ từ hoặc từ vựng thực sự có trong bản chép lời. Với mỗi lỗi, trích cụm gốc, đưa cách sửa và giải thích ngắn bằng tiếng Việt.
            Nêu điểm làm tốt và điều nên luyện thêm về ngữ pháp hoặc từ vựng. Không đánh giá phát âm, ngữ điệu hoặc độ trôi chảy từ văn bản; phần đó được xử lý riêng từ bản ghi âm.
            Không chấm điểm, không đưa thang điểm, không xếp hạng JLPT hoặc suy đoán khả năng đỗ. Không nhắc nhà cung cấp dịch vụ kỹ thuật.
            Toàn bộ nhận xét viết bằng tiếng Việt, không dùng tiếng Anh.
            Chỉ trả về JSON object, không Markdown, đúng cấu trúc:
            { "strengths": string[], "improvements": string[],
              "corrections": [ { "original": string, "suggestion": string, "reason": string } ] }
            """;

        public async Task<ApiResponse<SubmitPracticeResponse>> SubmitAsync(
            SubmitPracticeRequest request, CancellationToken cancellationToken)
        {
            var validationError = ValidateSubmitRequest(request);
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
                if (request.Type != SubmissionType.Speaking)
                    level = await ResolveSubmissionLevelAsync(userId, request.CertificateLevelId, cancellationToken);
                if (request.Type != SubmissionType.Speaking && level is null)
                    return ApiResponse<SubmitPracticeResponse>.Fail(
                        hasExplicitLevel ? "Cấp độ JLPT không hợp lệ." : "Hệ thống chưa có cấp độ JLPT khả dụng.",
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

                var levelCodeForAi = request.Type != SubmissionType.Speaking && hasExplicitLevel
                    ? level!.Code : string.Empty;
                var (grading, gradingNote) = await GradeAsync(
                    userId, submission.Type, submission.TextContent!, levelCodeForAi, submission.Topic,
                    cancellationToken);

                if (submission.Type == SubmissionType.Speaking)
                {
                    var audioFeedback = request.SpeakingAudioFeedback
                        ?? await AnalyzeStoredSpeakingAsync(userId, submission, cancellationToken);
                    if (grading is null && audioFeedback is not null)
                        grading = new GradingResultResponse { Criteria = null, GradedAt = DateTime.UtcNow };
                    if (grading is not null)
                    {
                        grading.SpeakingAudioFeedback = audioFeedback;
                        grading.EvaluationMode = audioFeedback is null ? "transcript_only" : "audio_and_transcript";
                        grading.AcousticAnalysisAvailable = audioFeedback is not null;
                    }
                    if (grading is not null && audioFeedback is null && gradingNote is null)
                        gradingNote = string.IsNullOrWhiteSpace(submission.AudioUrl)
                            ? "Không có bản ghi âm để nhận xét phát âm; hiện chỉ có nhận xét ngữ pháp và từ vựng."
                            : "Chưa phân tích được phát âm từ bản ghi âm; hiện chỉ có nhận xét ngữ pháp và từ vựng.";
                }

                if (grading is not null)
                {
                    var gradedAt = DateTime.UtcNow;
                    grading.GradedAt = gradedAt;
                    var gradingResult = new GradingResult
                    {
                        PracticeSubmissionId = submission.Id,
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

                var history = submissions.Select(s => new PracticeSubmissionSummaryResponse
                {
                    Id = s.Id,
                    Type = s.Type,
                    CertificateLevelCode = s.Type == SubmissionType.Speaking
                        ? string.Empty : s.CertificateLevel?.Code ?? string.Empty,
                    SubmittedAt = s.SubmittedAt,
                    IsGraded = s.GradingResult is not null,
                    OverallScore = GetSummaryOverallScore(s.GradingResult, s.Type),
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
                var (grading, gradingNote) = await GradeAsync(
                    userId, submission.Type, submission.TextContent!,
                    submission.Type == SubmissionType.Speaking ? string.Empty : submission.CertificateLevel?.Code ?? string.Empty,
                    submission.Topic, cancellationToken);

                if (submission.Type == SubmissionType.Speaking)
                {
                    var freshAudioFeedback = await AnalyzeStoredSpeakingAsync(userId, submission, cancellationToken);
                    var audioFeedback = freshAudioFeedback ?? previousGrading?.SpeakingAudioFeedback;
                    if (grading is null && freshAudioFeedback is not null)
                        grading = previousGrading ?? new GradingResultResponse { Criteria = null, GradedAt = DateTime.UtcNow };
                    if (grading is not null)
                    {
                        grading.SpeakingAudioFeedback = audioFeedback;
                        grading.EvaluationMode = audioFeedback is null ? "transcript_only" : "audio_and_transcript";
                        grading.AcousticAnalysisAvailable = audioFeedback is not null;
                    }
                    if (grading is not null && audioFeedback is null && gradingNote is null)
                        gradingNote = string.IsNullOrWhiteSpace(submission.AudioUrl)
                            ? "Không có bản ghi âm để nhận xét phát âm; hiện chỉ có nhận xét ngữ pháp và từ vựng."
                            : "Chưa phân tích được phát âm từ bản ghi âm; hiện chỉ có nhận xét ngữ pháp và từ vựng.";
                }

                if (grading is not null)
                {
                    var gradedAt = DateTime.UtcNow;
                    grading.GradedAt = gradedAt;
                    if (submission.GradingResult is not null)
                    {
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
                return await unitOfWork.CertificateLevels.GetActiveJlptLevelByIdAsync(requestedCertificateLevelId, cancellationToken);

            var targetLevelId = await unitOfWork.UserAccounts.Query()
                .AsNoTracking()
                .Where(u => u.Id == userId)
                .Select(u => u.TargetCertificateLevelId)
                .FirstOrDefaultAsync(cancellationToken);

            if (targetLevelId.HasValue && targetLevelId.Value > 0)
            {
                var targetLevel = await unitOfWork.CertificateLevels.GetActiveJlptLevelByIdAsync(targetLevelId.Value, cancellationToken);
                if (targetLevel is not null)
                    return targetLevel;
            }

            var visibleLevels = await unitOfWork.CertificateLevels.GetLearnerVisibleJlptLevelsAsync(cancellationToken);
            return visibleLevels.FirstOrDefault();
        }

        private async Task<SpeakingAudioFeedback?> AnalyzeStoredSpeakingAsync(
            int userId, PracticeSubmission submission, CancellationToken cancellationToken)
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
                    submission.TextContent!, cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning("Pronunciation feedback unavailable for submission {SubmissionId}: {ErrorType}.",
                    submission.Id, ex.GetType().Name);
                return null;
            }
        }

        // =====================================================================
        // AI GRADING PIPELINE
        // =====================================================================
        private async Task<(GradingResultResponse? Grading, string? Note)> GradeAsync(
            int userId, SubmissionType type, string essayText, string certificateLevelCode, string? topic,
            CancellationToken cancellationToken)
        {
            var systemPrompt = type == SubmissionType.Speaking ? SpeakingFeedbackSystemPrompt : EssayGradingSystemPrompt;
            var userPrompt = BuildGradingUserPrompt(essayText, type, certificateLevelCode, topic);
            string? lastError = null;

            for (var attempt = 1; attempt <= MaxAiAttempts; attempt++)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var currentPrompt = lastError is null
                    ? userPrompt
                    : $"{userPrompt}\n\n[LƯU Ý] Lần trả lời trước bị từ chối vì: {lastError}. Hãy sửa lại.";

                string rawJson;
                try
                {
                    rawJson = StripCodeFence(await aiClient.GenerateGradingJsonAsync(
                        userId, systemPrompt, currentPrompt, cancellationToken));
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

                var parsed = TryParseGrading(rawJson, type, out lastError);
                if (parsed is not null)
                    return (parsed, null);

                logger.LogWarning("AI essay grading rejected (attempt {Attempt}/{Max}): {Reason}. UserId={UserId}",
                    attempt, MaxAiAttempts, lastError, userId);
            }

            return (null, $"AI chấm bài trả về kết quả không hợp lệ ({lastError}); bài đã được lưu, vui lòng dùng chức năng chấm lại sau.");
        }

        private static string BuildGradingUserPrompt(
            string essayText, SubmissionType type, string certificateLevelCode, string? topic)
        {
            var sb = new StringBuilder();
            if (!string.IsNullOrWhiteSpace(certificateLevelCode))
                sb.AppendLine($"[ĐỘ KHÓ THAM CHIẾU CỦA BÀI LUYỆN]: {certificateLevelCode}");
            if (!string.IsNullOrWhiteSpace(topic))
                sb.AppendLine($"[ĐỀ BÀI]: {topic.Trim()}");
            else if (type == SubmissionType.Speaking)
                sb.AppendLine("[CHẾ ĐỘ]: Luyện nói tự do (học viên tự chọn chủ đề)");
            sb.AppendLine("\n[BÀI LÀM CỦA HỌC VIÊN]");
            sb.AppendLine(essayText);
            return sb.ToString();
        }

        private static bool SupportsAiGrading(PracticeSubmission submission) =>
            submission.Type is SubmissionType.Writing or SubmissionType.Speaking
            && !string.IsNullOrWhiteSpace(submission.TextContent);

        private static string? ValidateSubmitRequest(SubmitPracticeRequest request)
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
                    if (request.TextContent.Trim().Length > MaxTextContentLength)
                        return $"Bài luận không được vượt quá {MaxTextContentLength} ký tự.";
                    break;
                case SubmissionType.Kanji:
                    if (string.IsNullOrWhiteSpace(request.ImageUrl))
                        return "Bài Kanji cần có ảnh (ImageUrl).";
                    break;
                case SubmissionType.Speaking:
                    if (string.IsNullOrWhiteSpace(request.AudioUrl) && string.IsNullOrWhiteSpace(request.TextContent))
                        return "Bài nói cần có bản ghi âm hoặc bản chép lời.";
                    if (request.TextContent?.Trim().Length > MaxTextContentLength)
                        return $"Bản chép lời không được vượt quá {MaxTextContentLength} ký tự.";
                    break;
            }
            return null;
        }

        private sealed record GradingAiResponse(
            double OverallScore,
            List<GradingCriterionResponse>? Criteria,
            List<string>? Strengths,
            List<string>? Improvements,
            List<EssayCorrectionResponse>? Corrections,
            List<NaturalExpressionSuggestionResponse>? NaturalExpressions);

        private sealed record SpeakingAiResponse(
            List<string>? Strengths,
            List<string>? Improvements,
            List<EssayCorrectionResponse>? Corrections);

        private static readonly string[] EnglishTellSigns =
        {
            " the ", " and ", " you ", " your ", " is ", " are ", " with ", " this ", " that ",
            " for ", " have ", " has ", " will ", " should ", " grammar ", " vocabulary ",
        };

        private static bool LooksEnglish(string? text)
        {
            if (string.IsNullOrWhiteSpace(text)) return false;
            var padded = " " + text.ToLowerInvariant() + " ";
            return EnglishTellSigns.Count(sign => padded.Contains(sign)) >= 2;
        }

        private static bool ContainsSpeakingScoreOrLevel(string? text) =>
            !string.IsNullOrWhiteSpace(text) && Regex.IsMatch(text,
                @"\b\d+(?:[.,]\d+)?\s*(?:/\s*(?:10|100)\b|điểm\b)|\bN[1-5]\b",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));

        private static GradingResultResponse? TryParseGrading(
            string rawJson, SubmissionType type, out string? error)
        {
            try
            {
                var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
                if (type == SubmissionType.Speaking)
                {
                    var feedback = JsonSerializer.Deserialize<SpeakingAiResponse>(rawJson, options);
                    if (feedback?.Strengths is null || feedback.Improvements is null || feedback.Corrections is null)
                    {
                        error = "thiếu nhận xét ngữ pháp hoặc từ vựng";
                        return null;
                    }
                    var feedbackTexts = feedback.Strengths.Concat(feedback.Improvements)
                        .Concat(feedback.Corrections.Select(c => c.Reason));
                    if (feedbackTexts.Any(LooksEnglish))
                    {
                        error = "nhận xét lẫn tiếng Anh, phải viết hoàn toàn bằng tiếng Việt";
                        return null;
                    }
                    if (feedbackTexts.Any(ContainsSpeakingScoreOrLevel))
                    {
                        error = "nhận xét bài nói không được có điểm hoặc cấp độ JLPT";
                        return null;
                    }
                    error = null;
                    return new GradingResultResponse
                    {
                        Criteria = null,
                        Strengths = feedback.Strengths,
                        Improvements = feedback.Improvements,
                        Corrections = feedback.Corrections,
                        EvaluationMode = "transcript_only",
                        GradedAt = DateTime.UtcNow,
                    };
                }
                var parsed = JsonSerializer.Deserialize<GradingAiResponse>(rawJson, options);
                if (parsed is null || parsed.Criteria is null || parsed.Criteria.Count == 0)
                {
                    error = "thiếu danh sách tiêu chí chấm điểm";
                    return null;
                }
                if (parsed.Criteria.Count != RequiredEssayScoreCriteria.Length
                    || parsed.Criteria.Any(criterion => criterion is null || string.IsNullOrWhiteSpace(criterion.Name))
                    || RequiredEssayScoreCriteria.Any(requiredName => parsed.Criteria.Count(criterion =>
                        string.Equals(criterion.Name.Trim(), requiredName, StringComparison.OrdinalIgnoreCase)) != 1))
                {
                    error = "phải trả đúng 4 tiêu chí có điểm; cách dùng Kanji không có điểm riêng và phải được nhận xét định tính trong strengths hoặc improvements";
                    return null;
                }
                if (parsed.OverallScore is < 0 or > 100)
                {
                    error = "overallScore phải trong khoảng 0-100";
                    return null;
                }
                if (parsed.Criteria.Any(c => c.Score is < 0 or > 10))
                {
                    error = "điểm từng tiêu chí phải trong khoảng 0-10";
                    return null;
                }
                var kanjiAssessmentCount = (parsed.Strengths ?? new List<string>())
                    .Concat(parsed.Improvements ?? new List<string>())
                    .Count(text => text?.TrimStart().StartsWith("Cách dùng Kanji:", StringComparison.OrdinalIgnoreCase) == true);
                if (kanjiAssessmentCount != 1)
                {
                    error = "phải có đúng một nhận xét định tính bắt đầu bằng 'Cách dùng Kanji:' trong strengths hoặc improvements, không chấm điểm";
                    return null;
                }
                var allTexts = parsed.Criteria.Select(c => c.Comment)
                    .Concat(parsed.Strengths ?? new List<string>())
                    .Concat(parsed.Improvements ?? new List<string>())
                    .Concat((parsed.Corrections ?? new List<EssayCorrectionResponse>()).Select(c => c.Reason))
                    .Concat((parsed.NaturalExpressions ?? new List<NaturalExpressionSuggestionResponse>()).Select(n => n.Explanation));
                if (allTexts.Any(LooksEnglish))
                {
                    error = "nhận xét lẫn tiếng Anh, phải viết hoàn toàn bằng tiếng Việt";
                    return null;
                }

                error = null;
                return new GradingResultResponse
                {
                    OverallScore = parsed.Criteria.Average(criterion => criterion.Score) * 10,
                    Criteria = parsed.Criteria,
                    Strengths = parsed.Strengths ?? new List<string>(),
                    Improvements = parsed.Improvements ?? new List<string>(),
                    Corrections = parsed.Corrections ?? new List<EssayCorrectionResponse>(),
                    NaturalExpressions = parsed.NaturalExpressions ?? new List<NaturalExpressionSuggestionResponse>(),
                    GradedAt = DateTime.UtcNow,
                };
            }
            catch (JsonException)
            {
                error = "JSON sai định dạng (có thể bị ngắt giữa chừng)";
                return null;
            }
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
                            .Where(criterion => criterion is not null && !string.Equals(
                                criterion.Name?.Trim(), LegacyKanjiEssayCriterionName, StringComparison.OrdinalIgnoreCase))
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
                        parsed.OverallScore = null;
                        parsed.Criteria = null;
                        parsed.NaturalExpressions = [];
                        parsed.Strengths = (parsed.Strengths ?? []).Where(s => !ContainsSpeakingScoreOrLevel(s)).ToList();
                        parsed.Improvements = (parsed.Improvements ?? []).Where(s => !ContainsSpeakingScoreOrLevel(s)).ToList();
                        parsed.Corrections = (parsed.Corrections ?? [])
                            .Where(c => !ContainsSpeakingScoreOrLevel(c.Reason)).ToList();
                        if (parsed.SpeakingAudioFeedback is { } audioFeedback &&
                            (ContainsSpeakingScoreOrLevel(audioFeedback.PronunciationAdvice) ||
                             ContainsSpeakingScoreOrLevel(audioFeedback.IntonationAdvice)))
                            parsed.SpeakingAudioFeedback = null;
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
            if (type == SubmissionType.Speaking)
                return null;
            if (result is null)
                return null;
            if (type != SubmissionType.Writing)
                return result.OverallScore;
            if (string.IsNullOrWhiteSpace(result.FeedbackJson)
                || !result.FeedbackJson.Contains(LegacyKanjiEssayCriterionName, StringComparison.OrdinalIgnoreCase))
                return result.OverallScore;

            var grading = DeserializeGrading(result, type);
            return grading is null ? result.OverallScore : grading.OverallScore;
        }

        private static string StripCodeFence(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
            var s = raw.Trim();
            if (!s.StartsWith("```")) return s;

            var firstNewLine = s.IndexOf('\n');
            var lastFence = s.LastIndexOf("```", StringComparison.Ordinal);
            if (firstNewLine >= 0 && lastFence > firstNewLine)
                return s[(firstNewLine + 1)..lastFence].Trim();
            if (firstNewLine >= 0)
                return s[(firstNewLine + 1)..].Trim();
            return s;
        }
    }
}
