using Microsoft.AspNetCore.Authorization;
using RikiPath.Application.Services;
using RikiPath.Application.Responses;
using Microsoft.AspNetCore.Mvc;
using RikiPath.Application.Exceptions;
using RikiPath.Application.IServices;
using RikiPath.Application.IClients;
using RikiPath.Application.Requests.Practice;
using RikiPath.Domain.Enums;
using RikiPath.WebApi.Infrastructure;

namespace RikiPath.WebApi.Controllers;

[Route("api/[controller]")]
[ApiController]
[Authorize]
public class SpeechController(ISpeechToTextService speechService, SubscriptionAccessService subscriptions,
    IPracticeSubmissionService practice, IAzurePronunciationAssessmentClient azurePronunciation,
    ISpeakingAudioFeedbackClient audioFeedbackClient, IClaimService claims,
    ILogger<SpeechController> logger) : ControllerBase
{
    /// <summary>Issues a temporary Azure token for compatible streaming clients.</summary>
    [HttpGet("get-token")]
    public async Task<IActionResult> GetToken(CancellationToken cancellationToken)
    {
        var result = await speechService.GetTokenAsync(cancellationToken);
        return StatusCode((int)result.StatusCode, result);
    }

    /// <summary>Save audio to S3 and transcribe Japanese with the dedicated AwsAudio configuration.</summary>
    [HttpPost("transcribe")]
    [Authorize(Roles = "Learner,Mentor")]
    [RequestSizeLimit(27 * 1024 * 1024)]
    public async Task<IActionResult> Transcribe(IFormFile audioFile, CancellationToken cancellationToken)
    {
        try
        {
            var result = await subscriptions.UseAiAsync("speaking", async () =>
            {
                var audio = await speechService.ConvertAndSaveAudioAsync(audioFile, cancellationToken);
                return ApiResponse<RikiPath.Application.Responses.SpeechToText.RecordedSpeechResult>.Success(audio);
            }, cancellationToken);
            return result.IsSuccess ? Ok(new { text = result.Result?.Transcript, audioUrl = result.Result?.AudioUrl })
                : StatusCode(result.StatusCode, result);
        }
        catch (ArgumentException ex) { return BadRequest(new { message = ex.Message }); }
        catch (AiQuotaExceededException ex) { return StatusCode(429, new { message = ex.Message }); }
        catch (AiServiceException ex) { return StatusCode(502, new { message = ex.Message }); }
        catch (InvalidOperationException) { return StatusCode(503, new { message = "Dịch vụ audio AWS chưa sẵn sàng. Kiểm tra cấu hình AwsAudio." }); }
        catch (Amazon.Runtime.AmazonServiceException) { return StatusCode(502, new { message = "Không thể lưu hoặc nhận dạng audio trên AWS. Kiểm tra quyền S3 và Transcribe." }); }
        catch (HttpRequestException) { return StatusCode(502, new { message = "Không thể kết nối dịch vụ nhận dạng audio." }); }
    }

    /// <summary>Returns the noise-reduced WAV used for speaking replay before grading.</summary>
    [HttpPost("clean")]
    [Authorize(Roles = "Learner,Mentor")]
    [Microsoft.AspNetCore.RateLimiting.EnableRateLimiting("speech-session")]
    [RequestSizeLimit(2 * 1024 * 1024)]
    public async Task<IActionResult> Clean(IFormFile? audioFile, CancellationToken cancellationToken)
    {
        if (audioFile is null)
            return BadRequest(new { message = "Vui lòng gửi bản ghi âm." });
        var cleaned = await SpeakingAudioNoiseReducer.CleanWavAsync(audioFile, cancellationToken);
        if (cleaned is null)
            return BadRequest(new { message = "Bản ghi phải là WAV PCM mono 16 kHz, tối đa 30 giây." });
        return File(cleaned, "audio/wav");
    }

    [HttpPost("grade")]
    [Authorize(Roles = "Learner,Mentor")]
    [RequestSizeLimit(27 * 1024 * 1024)]
    public async Task<IActionResult> Grade(IFormFile audioFile, [FromForm] int certificateLevelId,
        [FromForm] string? topic, [FromForm] string? referenceText, CancellationToken cancellationToken)
    {
        if (certificateLevelId <= 0)
            return BadRequest(new { message = "Vui lòng chọn cấp độ JLPT." });
        if (referenceText?.Length > 500)
            return BadRequest(new { message = "Câu mẫu tối đa 500 ký tự." });

        try
        {
            // Use the same cleaned signal for Azure, AI feedback and the stored replay.
            var cleaned = await SpeakingAudioNoiseReducer.CleanWavAsync(audioFile, cancellationToken);
            var recordingFile = cleaned is null ? audioFile : new BufferedSpeakingAudioFile(cleaned);
            var result = await subscriptions.UseAiAsync("speaking", async () =>
            {
                PronunciationAssessmentResult? assessment = null;
                SpeakingAudioFeedback? audioFeedback = null;
                if (!string.IsNullOrWhiteSpace(referenceText))
                {
                    await using var recording = recordingFile.OpenReadStream();
                    assessment = await azurePronunciation.AssessAsync(recording, referenceText, cancellationToken);
                    try
                    {
                        await using var recordingForAi = recordingFile.OpenReadStream();
                        audioFeedback = await audioFeedbackClient.AnalyzeAsync(claims.GetUserClaim().Id,
                            recordingForAi, referenceText, assessment.Transcript, assessment, cancellationToken);
                    }
                    catch (Exception ex) when (ex is AiQuotaExceededException or AiServiceException or HttpRequestException)
                    {
                        logger.LogWarning(ex, "Audio coaching unavailable; Azure assessment will still be saved.");
                    }
                }
                var audio = assessment is null
                    ? await speechService.ConvertAndSaveAudioAsync(recordingFile, cancellationToken)
                    : new RikiPath.Application.Responses.SpeechToText.RecordedSpeechResult(
                        assessment.Transcript, await speechService.SaveAudioAsync(recordingFile, cancellationToken));
                return await practice.SubmitAsync(new SubmitPracticeRequest
                {
                    Type = SubmissionType.Speaking,
                    CertificateLevelId = certificateLevelId,
                    TextContent = audio.Transcript,
                    AudioUrl = audio.AudioUrl,
                    Topic = referenceText ?? topic,
                    PronunciationAssessment = assessment,
                    SpeakingAudioFeedback = audioFeedback,
                }, cancellationToken);
            }, cancellationToken, value => value?.Grading is not null);
            return StatusCode(result.StatusCode, result);
        }
        catch (ArgumentException ex) { return BadRequest(new { message = ex.Message }); }
        catch (InvalidDataException) { return UnprocessableEntity(new { message = "Azure Speech không nhận dạng được câu đọc. Vui lòng thu âm lại." }); }
        catch (AiQuotaExceededException ex) { return StatusCode(429, new { message = ex.Message }); }
        catch (AiServiceException ex) { return StatusCode(502, new { message = ex.Message }); }
        catch (InvalidOperationException) { return StatusCode(503, new { message = "Azure Speech hoặc dịch vụ lưu audio chưa sẵn sàng." }); }
        catch (Amazon.Runtime.AmazonServiceException) { return StatusCode(502, new { message = "Không thể lưu hoặc nhận dạng audio trên AWS. Kiểm tra quyền S3 và Transcribe." }); }
        catch (HttpRequestException) { return StatusCode(502, new { message = "Không thể kết nối dịch vụ chấm bài." }); }
    }

    /// <summary>Creates a short-lived Japanese PCM streaming session for Amazon Transcribe.</summary>
    [Authorize(Roles = "Learner")]
    [HttpPost("streaming-session")]
    [Microsoft.AspNetCore.RateLimiting.EnableRateLimiting("speech-session")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> CreateStreamingSession(CancellationToken cancellationToken)
    {
        var access = await subscriptions.EvaluateFeatureAsync(FeatureCodes.AiSpeaking, cancellationToken);
        if (!access.Allowed)
            return StatusCode((int)access.StatusCode, new { errorCode = access.ErrorCode ?? "AI_CREDIT_REQUIRED", errorMessage = access.Message });
        var result = await speechService.CreateStreamingSessionAsync(cancellationToken);
        return StatusCode(result.StatusCode, result);
    }

}
