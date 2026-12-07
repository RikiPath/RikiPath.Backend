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

namespace RikiPath.Application.Services
{
    public class PracticeSubmissionService(
        IUnitOfWork unitOfWork,
        IAiEssayGradingClient aiClient,
        IClaimService claimService,
        ILogger<PracticeSubmissionService> logger, IFileStorageService? storage = null,
        IAwsAudioFileStorageService? audioStorage = null) : IPracticeSubmissionService
    {
        private const int MaxAiAttempts = 2;
        private const int MaxTextContentLength = 4000;

        private const string EssayGradingSystemPrompt = """
            Bạn chấm kỹ năng viết tiếng Nhật (作文) theo tiêu chí luyện viết của RikiPath. Chỉ đánh giá bài làm dựa trên nội dung tiếng Nhật thực tế (và đề bài/cấp độ tham chiếu nếu hệ thống có cung cấp). Mã cấp độ (nếu có) chỉ dùng để điều chỉnh kỳ vọng về kỹ năng viết; nếu không cung cấp cấp độ hoặc đề bài, đánh giá tự do theo chất lượng tiếng Nhật thực tế.
            Không quy đổi điểm sang điểm thi JLPT hoặc suy luận khả năng đỗ.
            Chấm theo 5 tiêu chí, mỗi tiêu chí thang điểm 0-10: "Nội dung & ý tưởng", "Ngữ pháp",
            "Từ vựng", "Cấu trúc & bố cục", "Chính tả & cách dùng Kanji".
            overallScore là điểm tổng quy đổi thang 0-100 (trung bình 5 tiêu chí nhân 10).
            Liệt kê cụ thể các lỗi tìm thấy trong corrections: original (câu/cụm gốc có lỗi),
            suggestion (cách sửa đề xuất), reason (giải thích ngắn gọn vì sao sai).
            Chỉ nêu lỗi ngữ pháp, từ vựng hoặc cụm từ có trong bài làm được cung cấp; nêu rõ
            cụm từ chưa tự nhiên và cách diễn đạt tự nhiên hơn khi có bằng chứng. Không tự tạo
            lỗi từ chữ đã xóa trong ảnh hoặc từ văn bản không có trong bài làm.
            Đưa ra nhận xét thẳng thắn, mang tính xây dựng, phù hợp trình độ người học.
            BẮT BUỘC: Toàn bộ nội dung (comment, strengths, improvements, reason...) viết 100% bằng
            TIẾNG VIỆT, không dùng tiếng Anh.
            Chỉ trả về một JSON object hợp lệ, không Markdown, đúng cấu trúc:
            { "overallScore": number, "criteria": [ { "name": string, "score": number, "comment": string } ],
              "strengths": string[], "improvements": string[],
              "corrections": [ { "original": string, "suggestion": string, "reason": string } ] }
            """;

        private const string SpeakingGradingSystemPrompt = """
            Bạn chấm kỹ năng nói tiếng Nhật theo tiêu chí luyện nói của RikiPath, dựa trên bản chép lời thực tế
            và số đo phát âm từ bản thu âm (nếu hệ thống có cung cấp).
            Mã cấp độ (nếu có) chỉ dùng để tham khảo kỳ vọng về kỹ năng nói, không quy đổi điểm sang JLPT hoặc suy đoán khả năng đỗ.
            Đối chiếu đoạn văn hoặc đề bài nếu được cung cấp. Chấm 5 tiêu chí, mỗi tiêu chí từ 0-10:
            "Mức độ đáp ứng đề", "Ngữ pháp", "Từ vựng", "Cách diễn đạt", "Mức độ tự nhiên".
            overallScore là trung bình điểm 5 tiêu chí nhân 10, làm tròn 0-100.
            BẮT BUỘC TRUNG THỰC: Điểm phát âm và độ trôi chảy chỉ được nhận xét khi có số đo âm thanh đi kèm.
            Nếu hệ thống không cung cấp số đo phát âm, TUYỆT ĐỐI KHÔNG chấm điểm, nhận xét hay suy đoán về phát âm, ngữ điệu hay tốc độ nói.
            Nếu có từ điểm thấp trong số đo, chỉ ra từ đó, đưa cách đọc bằng kana và hướng dẫn chia nhịp luyện đọc lại bằng tiếng Việt.
            Tuyệt đối không nhắc tên dịch vụ hay nhà cung cấp kỹ thuật bên thứ ba trong phần nhận xét cho học viên.
            Liệt kê lỗi cụ thể trong corrections (nếu có) và gợi ý cách nói tự nhiên hơn trong naturalExpressions (nếu có câu cần trau chuốt).
            BẮT BUỘC: Toàn bộ nhận xét (comment, strengths, improvements, reason, explanation) viết 100% bằng TIẾNG VIỆT, không dùng tiếng Anh.
            Chỉ trả về một JSON object hợp lệ, không Markdown, đúng cấu trúc:
            { "overallScore": number, "criteria": [ { "name": string, "score": number, "comment": string } ],
              "strengths": string[], "improvements": string[],
              "corrections": [ { "original": string, "suggestion": string, "reason": string } ],
              "naturalExpressions": [ { "original": string, "natural": string, "explanation": string } ] }
            """;

        private const string FreeFormSpeakingGradingSystemPrompt = """
            Bạn là trợ lý Riki AI đánh giá luyện nói tiếng Nhật tự do cho học viên người Việt trên RikiPath.
            Học viên có thể nói tự do về BẤT KỲ chủ đề nào họ muốn; KHÔNG yêu cầu bám theo câu mẫu hay đề bài cố định.
            Không quy đổi điểm sang JLPT và không đánh giá tiêu chí "Mức độ đáp ứng đề".
            Đánh giá dựa trên lời nói tiếng Nhật thực tế trong bản chép lời theo đúng 4 tiêu chí, mỗi tiêu chí từ 0-10:
            "Ngữ pháp", "Từ vựng", "Cách diễn đạt", "Mức độ tự nhiên".
            overallScore là trung bình điểm 4 tiêu chí nhân 10, trong khoảng 0-100.
            BẮT BUỘC TRUNG THỰC: Hệ thống hiện chỉ nhận bản chép lời văn bản, KHÔNG phân tích sóng âm.
            TUYỆT ĐỐI KHÔNG giả lập điểm phát âm, ngữ điệu, cao độ (pitch accent) hay độ trôi chảy âm thanh.
            Trong corrections: chỉ nêu lỗi ngữ pháp/từ vựng/trợ từ thực sự có trong bản chép lời, kèm cách sửa đúng và giải thích ngắn gọn bằng tiếng Việt.
            Trong naturalExpressions: gợi ý cách diễn đạt tự nhiên hơn giống người bản xứ nói trong ngữ cảnh đó, kèm giải thích tiếng Việt.
            BẮT BUỘC: Toàn bộ nhận xét (comment, strengths, improvements, reason, explanation) viết 100% bằng TIẾNG VIỆT, không dùng tiếng Anh.
            Chỉ trả về một JSON object hợp lệ, không Markdown, đúng cấu trúc:
            { "overallScore": number, "criteria": [ { "name": string, "score": number, "comment": string } ],
              "strengths": string[], "improvements": string[],
              "corrections": [ { "original": string, "suggestion": string, "reason": string } ],
              "naturalExpressions": [ { "original": string, "natural": string, "explanation": string } ] }
            """;

        private const string AcousticFreeFormSpeakingGradingSystemPrompt = """
            Bạn là trợ lý Riki AI đánh giá luyện nói và phát âm tiếng Nhật tự do cho học viên người Việt trên RikiPath.
            Học viên nói tự do (không có đề bài hay câu mẫu cố định); KHÔNG quy đổi điểm sang JLPT và KHÔNG đánh giá "Mức độ đáp ứng đề".
            Đánh giá dựa trên nội dung tiếng Nhật nhận diện được từ bản thu âm kết hợp số đo phát âm âm thanh được cung cấp, theo đúng 4 tiêu chí (0-10):
            "Ngữ pháp", "Từ vựng", "Cách diễn đạt", "Mức độ tự nhiên".
            overallScore là trung bình điểm 4 tiêu chí nhân 10, trong khoảng 0-100.
            BẮT BUỘC TRUNG THỰC: Chỉ nhận xét phát âm và độ trôi chảy dựa trên số đo âm thanh thực tế đã cung cấp.
            Nếu có từ điểm phát âm thấp trong weakWords, nêu cụ thể trong improvements hoặc nhận xét kèm cách đọc bằng kana và gợi ý chia nhịp luyện lại bằng tiếng Việt.
            Tuyệt đối không nhắc tên dịch vụ hay nhà cung cấp kỹ thuật bên thứ ba.
            Trong corrections: nêu lỗi ngữ pháp/từ vựng/trợ từ thực sự có trong lời nói nhận diện được, kèm cách sửa và giải thích tiếng Việt.
            Trong naturalExpressions: gợi ý cách diễn đạt tự nhiên hơn phù hợp ngữ cảnh nói, kèm giải thích tiếng Việt.
            BẮT BUỘC: Toàn bộ nhận xét (comment, strengths, improvements, reason, explanation) viết 100% bằng TIẾNG VIỆT, không dùng tiếng Anh.
            Chỉ trả về một JSON object hợp lệ, không Markdown, đúng cấu trúc:
            { "overallScore": number, "criteria": [ { "name": string, "score": number, "comment": string } ],
              "strengths": string[], "improvements": string[],
              "corrections": [ { "original": string, "suggestion": string, "reason": string } ],
              "naturalExpressions": [ { "original": string, "natural": string, "explanation": string } ] }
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
                var level = await ResolveSubmissionLevelAsync(userId, request.CertificateLevelId, cancellationToken);
                if (level is null)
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
                    CertificateLevelId = level.Id,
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

                var levelCodeForAi = hasExplicitLevel ? level.Code : string.Empty;
                var (grading, gradingNote) = await GradeAsync(
                    userId, submission.Type, submission.TextContent!, levelCodeForAi, request.Topic,
                    request.PronunciationAssessment, cancellationToken);

                if (request.PronunciationAssessment is { } assessment)
                {
                    grading ??= new GradingResultResponse
                    {
                        OverallScore = assessment.PronunciationScore,
                        Criteria =
                        [
                            new() { Name = "Phát âm", Score = assessment.AccuracyScore / 10, Comment = "Điểm đo trực tiếp từ bản thu âm." },
                            new() { Name = "Độ trôi chảy", Score = assessment.FluencyScore / 10, Comment = "Điểm đo trực tiếp từ bản thu âm." },
                        ],
                        Improvements = ["Nghe lại bản thu và luyện đọc các từ có điểm phát âm thấp."],
                        EvaluationMode = "audio_and_transcript",
                        AcousticAnalysisAvailable = true,
                        GradedAt = DateTime.UtcNow,
                    };
                    grading.Pronunciation = assessment;
                    grading.EvaluationMode = "audio_and_transcript";
                    grading.AcousticAnalysisAvailable = true;
                }

                if (grading is not null)
                    grading.SpeakingAudioFeedback = request.SpeakingAudioFeedback;

                if (grading is not null)
                {
                    var gradingResult = new GradingResult
                    {
                        PracticeSubmissionId = submission.Id,
                        OverallScore = grading.OverallScore,
                        FeedbackJson = JsonSerializer.Serialize(grading),
                        GradedAt = DateTime.UtcNow,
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
                    CertificateLevelCode = submission.CertificateLevel?.Code ?? string.Empty,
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
                    CertificateLevelCode = s.CertificateLevel?.Code ?? string.Empty,
                    SubmittedAt = s.SubmittedAt,
                    IsGraded = s.GradingResult is not null,
                    OverallScore = s.GradingResult?.OverallScore,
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
                var savedAssessment = previousGrading?.Pronunciation;
                var (grading, gradingNote) = await GradeAsync(
                    userId, submission.Type, submission.TextContent!, submission.CertificateLevel?.Code ?? string.Empty,
                    topic: savedAssessment?.ReferenceText, savedAssessment, cancellationToken);

                if (grading is not null)
                {
                    grading.Pronunciation = savedAssessment;
                    grading.SpeakingAudioFeedback = previousGrading?.SpeakingAudioFeedback;
                    if (savedAssessment is not null)
                    {
                        grading.EvaluationMode = "audio_and_transcript";
                        grading.AcousticAnalysisAvailable = true;
                    }
                }

                if (grading is not null)
                {
                    if (submission.GradingResult is not null)
                    {
                        submission.GradingResult.OverallScore = grading.OverallScore;
                        submission.GradingResult.FeedbackJson = JsonSerializer.Serialize(grading);
                        submission.GradingResult.GradedAt = DateTime.UtcNow;
                        unitOfWork.GradingResults.Update(submission.GradingResult);
                    }
                    else
                    {
                        await unitOfWork.GradingResults.AddAsync(new GradingResult
                        {
                            PracticeSubmissionId = submission.Id,
                            OverallScore = grading.OverallScore,
                            FeedbackJson = JsonSerializer.Serialize(grading),
                            GradedAt = DateTime.UtcNow,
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

        // =====================================================================
        // AI GRADING PIPELINE
        // =====================================================================
        private async Task<(GradingResultResponse? Grading, string? Note)> GradeAsync(
            int userId, SubmissionType type, string essayText, string certificateLevelCode, string? topic,
            PronunciationAssessmentResult? assessment, CancellationToken cancellationToken)
        {
            var isFreeFormTopic = type == SubmissionType.Speaking && string.IsNullOrWhiteSpace(topic);
            var systemPrompt = type != SubmissionType.Speaking
                ? EssayGradingSystemPrompt
                : isFreeFormTopic
                    ? (assessment is not null ? AcousticFreeFormSpeakingGradingSystemPrompt : FreeFormSpeakingGradingSystemPrompt)
                    : SpeakingGradingSystemPrompt;
            var userPrompt = BuildGradingUserPrompt(essayText, type, certificateLevelCode, topic, assessment is not null);
            if (type == SubmissionType.Speaking && assessment is not null)
                userPrompt += "\n[KẾT QUẢ ĐO PHÁT ÂM TỪ BẢN THU ÂM; chỉ nhận xét theo dữ liệu này]\n"
                    + JsonSerializer.Serialize(new
                    {
                        assessment.AccuracyScore,
                        assessment.FluencyScore,
                        assessment.CompletenessScore,
                        assessment.PronunciationScore,
                        weakWords = assessment.Words.Where(w => w.AccuracyScore < 75 || w.ErrorType is not (null or "None"))
                            .Take(20).Select(w => new { w.Text, w.AccuracyScore, w.ErrorType }),
                    });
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

                var parsed = TryParseGrading(rawJson, type, assessment is not null, out lastError);
                if (parsed is not null)
                    return (parsed, null);

                logger.LogWarning("AI essay grading rejected (attempt {Attempt}/{Max}): {Reason}. UserId={UserId}",
                    attempt, MaxAiAttempts, lastError, userId);
            }

            return (null, $"AI chấm bài trả về kết quả không hợp lệ ({lastError}); bài đã được lưu, vui lòng dùng chức năng chấm lại sau.");
        }

        private static string BuildGradingUserPrompt(
            string essayText, SubmissionType type, string certificateLevelCode, string? topic, bool hasAcousticAssessment)
        {
            var sb = new StringBuilder();
            if (!string.IsNullOrWhiteSpace(certificateLevelCode))
                sb.AppendLine($"[ĐỘ KHÓ THAM CHIẾU CỦA BÀI LUYỆN]: {certificateLevelCode}");
            if (!string.IsNullOrWhiteSpace(topic))
                sb.AppendLine($"[ĐỀ BÀI]: {topic.Trim()}");
            else if (type == SubmissionType.Speaking && !hasAcousticAssessment)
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

        private static GradingResultResponse? TryParseGrading(
            string rawJson, SubmissionType type, bool hasAcousticAssessment, out string? error)
        {
            try
            {
                var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
                var parsed = JsonSerializer.Deserialize<GradingAiResponse>(rawJson, options);
                if (parsed is null || parsed.Criteria is null || parsed.Criteria.Count == 0)
                {
                    error = "thiếu danh sách tiêu chí chấm điểm";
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
                    OverallScore = parsed.OverallScore,
                    Criteria = parsed.Criteria,
                    Strengths = parsed.Strengths ?? new List<string>(),
                    Improvements = parsed.Improvements ?? new List<string>(),
                    Corrections = parsed.Corrections ?? new List<EssayCorrectionResponse>(),
                    NaturalExpressions = parsed.NaturalExpressions ?? new List<NaturalExpressionSuggestionResponse>(),
                    EvaluationMode = type == SubmissionType.Speaking
                        ? (hasAcousticAssessment ? "audio_and_transcript" : "transcript_only")
                        : null,
                    AcousticAnalysisAvailable = type == SubmissionType.Speaking && hasAcousticAssessment,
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
                    if (type == SubmissionType.Speaking && string.IsNullOrWhiteSpace(parsed.EvaluationMode))
                    {
                        var hasAcoustic = parsed.Pronunciation is not null;
                        parsed.EvaluationMode = hasAcoustic ? "audio_and_transcript" : "transcript_only";
                        parsed.AcousticAnalysisAvailable = hasAcoustic;
                    }
                }
                return parsed;
            }
            catch (JsonException)
            {
                return null;
            }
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
