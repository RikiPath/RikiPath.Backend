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
    IPracticeSubmissionService practice,
    ISpeakingAudioFeedbackClient audioFeedbackClient, IClaimService claims,
    ILogger<SpeechController> logger) : ControllerBase
{
    private static readonly System.Text.RegularExpressions.Regex JapaneseScriptRegex =
        new(@"[\u3040-\u30FF\u3400-\u9FFF]", System.Text.RegularExpressions.RegexOptions.Compiled);

    private ObjectResult SpeechError(int statusCode, string message)
        => StatusCode(statusCode, new { message, errorMessage = message });

    /// <summary>Issues a temporary token for compatible streaming clients.</summary>
    [HttpGet("get-token")]
    public async Task<IActionResult> GetToken(CancellationToken cancellationToken)
    {
        var result = await speechService.GetTokenAsync(cancellationToken);
        return StatusCode((int)result.StatusCode, result);
    }

    /// <summary>Cleans and transcribes recorded Japanese speech from audio without deducting grading credits.</summary>
    [HttpPost("transcribe")]
    [Authorize(Roles = "Learner,Mentor")]
    [Microsoft.AspNetCore.RateLimiting.EnableRateLimiting("speech-session")]
    [RequestSizeLimit(27 * 1024 * 1024)]
    public async Task<IActionResult> Transcribe(IFormFile? audioFile, CancellationToken cancellationToken)
    {
        if (audioFile is null || audioFile.Length == 0)
            return SpeechError(400, "Vui lòng gửi bản ghi âm.");

        try
        {
            if (claims.GetUserClaim().Role == Role.Learner)
            {
                var access = await subscriptions.EvaluateFeatureAsync(FeatureCodes.AiSpeaking, cancellationToken);
                if (!access.Allowed)
                {
                    return StatusCode((int)access.StatusCode, new
                    {
                        errorCode = access.ErrorCode ?? "AI_CREDIT_REQUIRED",
                        errorMessage = access.Message,
                    });
                }
            }

            var cleaned = await SpeakingAudioNoiseReducer.CleanWavAsync(audioFile, cancellationToken);
            var recordingFile = cleaned is null ? audioFile : new BufferedSpeakingAudioFile(cleaned);
            var audio = await speechService.ConvertAndSaveAudioAsync(recordingFile, cancellationToken);
            var transcript = (audio.Transcript ?? string.Empty).Trim();
            var recognized = !string.IsNullOrWhiteSpace(transcript) && JapaneseScriptRegex.IsMatch(transcript);

            return Ok(new
            {
                text = recognized ? transcript : string.Empty,
                recognized,
                audioUrl = audio.AudioUrl,
            });
        }
        catch (ArgumentException ex) { return SpeechError(400, ex.Message); }
        catch (AiQuotaExceededException ex) { return SpeechError(429, ex.Message); }
        catch (AiServiceException ex) { return SpeechError(502, ex.Message); }
        catch (InvalidOperationException ex)
        {
            if (ex.Message.Contains("chưa nhận dạng", StringComparison.OrdinalIgnoreCase))
            {
                logger.LogInformation(ex, "Speech audio transcription returned no recognizable Japanese speech.");
                return Ok(new { text = string.Empty, recognized = false, audioUrl = string.Empty });
            }
            logger.LogWarning(ex, "Speech audio transcription service unavailable.");
            return SpeechError(503, "Dịch vụ xử lý âm thanh tạm thời chưa sẵn sàng. Vui lòng thử lại sau.");
        }
        catch (Amazon.Runtime.AmazonServiceException ex)
        {
            logger.LogWarning(ex, "Speech audio storage or transcription provider failed.");
            return SpeechError(502, "Không thể xử lý hoặc nhận dạng bản thu âm lúc này. Vui lòng thử lại sau.");
        }
        catch (HttpRequestException) { return SpeechError(502, "Không thể kết nối dịch vụ nhận dạng âm thanh."); }
    }

    /// <summary>Returns the noise-reduced WAV used for speaking replay before grading.</summary>
    [HttpPost("clean")]
    [Authorize(Roles = "Learner,Mentor")]
    [Microsoft.AspNetCore.RateLimiting.EnableRateLimiting("speech-session")]
    [RequestSizeLimit(2 * 1024 * 1024)]
    public async Task<IActionResult> Clean(IFormFile? audioFile, CancellationToken cancellationToken)
    {
        if (audioFile is null)
            return SpeechError(400, "Vui lòng gửi bản ghi âm.");
        var cleaned = await SpeakingAudioNoiseReducer.CleanWavAsync(audioFile, cancellationToken);
        if (cleaned is null)
            return SpeechError(400, "Bản ghi phải là WAV PCM mono 16 kHz, tối đa 30 giây.");
        return File(cleaned, "audio/wav");
    }

    [HttpPost("grade")]
    [Authorize(Roles = "Learner,Mentor")]
    [RequestSizeLimit(27 * 1024 * 1024)]
    public async Task<IActionResult> Grade(IFormFile? audioFile,
        [FromForm] string? topic = null, [FromForm] string? referenceText = null, CancellationToken cancellationToken = default)
    {
        if (audioFile is null || audioFile.Length == 0)
            return SpeechError(400, "Vui lòng ghi âm trước khi gửi đánh giá AI.");
        if (topic?.Trim().Length > 500)
            return SpeechError(400, "Đề bài/chủ đề không được vượt quá 500 ký tự.");

        var normalizedReference = string.IsNullOrWhiteSpace(referenceText) ? null : referenceText.Trim();
        if (normalizedReference?.Length > 500)
            normalizedReference = normalizedReference[..500];

        try
        {
            // Use the same cleaned signal for transcription, audio feedback, and stored replay.
            var cleaned = await SpeakingAudioNoiseReducer.CleanWavAsync(audioFile, cancellationToken);
            var recordingFile = cleaned is null ? audioFile : new BufferedSpeakingAudioFile(cleaned);
            var result = await subscriptions.UseAiAsync("speaking", async () =>
            {
                var audio = await speechService.ConvertAndSaveAudioAsync(recordingFile, cancellationToken);
                if (string.IsNullOrWhiteSpace(audio.Transcript) || !JapaneseScriptRegex.IsMatch(audio.Transcript))
                {
                    return ApiResponse<RikiPath.Application.Responses.Practice.SubmitPracticeResponse>.Fail(
                        "Chưa nhận diện được nội dung giọng nói tiếng Nhật trong bản thu âm. Vui lòng ghi âm lại và nói rõ hơn.",
                        System.Net.HttpStatusCode.BadRequest);
                }

                SpeakingAudioFeedback? audioFeedback = null;
                try
                {
                    await using var recordingForAi = recordingFile.OpenReadStream();
                    audioFeedback = await audioFeedbackClient.AnalyzeAsync(claims.GetUserClaim().Id,
                        recordingForAi, normalizedReference, audio.Transcript, cancellationToken);
                }
                catch (Exception ex) when (ex is AiQuotaExceededException or AiServiceException
                    or HttpRequestException or ArgumentException)
                {
                    logger.LogWarning(ex, "Pronunciation feedback unavailable; transcript feedback will still be saved.");
                }

                return await practice.SubmitAsync(new SubmitPracticeRequest
                {
                    Type = SubmissionType.Speaking,
                    TextContent = audio.Transcript,
                    AudioUrl = audio.AudioUrl,
                    Topic = topic,
                    ReferenceText = normalizedReference,
                    SpeakingAudioFeedback = audioFeedback,
                }, cancellationToken);
            }, cancellationToken, value => value?.Grading is not null);
            return StatusCode(result.StatusCode, result);
        }
        catch (ArgumentException ex) { return SpeechError(400, ex.Message); }
        catch (InvalidDataException) { return SpeechError(422, "Hệ thống chưa nhận dạng được lời nói tiếng Nhật trong bản thu âm. Vui lòng thu âm lại."); }
        catch (AiQuotaExceededException ex) { return SpeechError(429, ex.Message); }
        catch (AiServiceException ex) { return SpeechError(502, ex.Message); }
        catch (InvalidOperationException ex)
        {
            logger.LogWarning(ex, "Speech grading service unavailable.");
            return SpeechError(503, "Dịch vụ xử lý âm thanh tạm thời chưa sẵn sàng. Vui lòng thử lại sau.");
        }
        catch (Amazon.Runtime.AmazonServiceException ex)
        {
            logger.LogWarning(ex, "Speech audio storage or transcription provider failed.");
            return SpeechError(502, "Không thể xử lý hoặc nhận dạng bản thu âm lúc này. Vui lòng thử lại sau.");
        }
        catch (HttpRequestException) { return SpeechError(502, "Không thể kết nối dịch vụ chấm bài."); }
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
