using System.Net;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using RikiPath.Application.IServices;
using RikiPath.Application.Responses;
using RikiPath.Application.Responses.MentorMeetings;
using RikiPath.Application.Services;

namespace RikiPath.WebApi.Controllers;

public sealed class UploadSessionRecordingRequest
{
    [FromForm(Name = "file")]
    public IFormFile? File { get; init; }

    [FromForm(Name = "durationSeconds")]
    public int DurationSeconds { get; init; }
}

[ApiController]
[Authorize(Roles = "Admin,Mentor,Learner")]
[Route("api/sessions/{sessionId:int}/recording")]
public sealed class SessionRecordingController(
    IClassSessionRecordingService service,
    ILogger<SessionRecordingController> logger) : ControllerBase
{
    private const long MaxRequestBytes = SessionRecordingFilePolicy.MaxBytes + 10L * 1024 * 1024;
    private static readonly byte[] WebMHeader = [0x1A, 0x45, 0xDF, 0xA3];

    [HttpPost]
    [Authorize(Roles = "Mentor")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(MaxRequestBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = MaxRequestBytes)]
    [ProducesResponseType(typeof(ApiResponse<SessionRecordingResponse>), StatusCodes.Status201Created)]
    public async Task<IActionResult> Upload(
        int sessionId,
        [FromForm] UploadSessionRecordingRequest request,
        CancellationToken ct)
    {
        var file = request.File;
        var durationSeconds = request.DurationSeconds;

        if (file is null || file.Length <= 0)
            return BadRequest(ApiResponse<SessionRecordingResponse>.Fail("Vui lòng chọn bản ghi hợp lệ."));
        if (file.Length > SessionRecordingFilePolicy.MaxBytes)
            return BadRequest(ApiResponse<SessionRecordingResponse>.Fail("Bản ghi phải có dung lượng tối đa 200 MB."));
        var mediaType = file.ContentType?.Split(';', 2)[0].Trim();
        if (!string.Equals(Path.GetExtension(file.FileName), ".webm", StringComparison.OrdinalIgnoreCase)
            || !string.Equals(mediaType, "video/webm", StringComparison.OrdinalIgnoreCase))
            return BadRequest(ApiResponse<SessionRecordingResponse>.Fail("Chỉ chấp nhận tệp WebM có Content-Type video/webm."));

        await using var recording = file.OpenReadStream();
        if (!recording.CanSeek)
            return BadRequest(ApiResponse<SessionRecordingResponse>.Fail("Không thể đọc nội dung bản ghi."));
        var header = new byte[WebMHeader.Length];
        var headerLength = await recording.ReadAsync(header.AsMemory(), ct);
        if (headerLength != WebMHeader.Length || !header.AsSpan().SequenceEqual(WebMHeader))
            return BadRequest(ApiResponse<SessionRecordingResponse>.Fail("Nội dung tệp không đúng định dạng WebM."));
        recording.Position = 0;

        try
        {
            var result = await service.UploadAsync(sessionId, recording, file.Length, durationSeconds, ct);
            return StatusCode(result.StatusCode, result);
        }
        catch (InvalidOperationException ex)
        {
            logger.LogError("AWS storage is unavailable for class session recording upload: {Reason}", ex.Message);
            return StorageUnavailable();
        }
        catch (Amazon.Runtime.AmazonServiceException ex)
        {
            LogAwsFailure(ex, "upload");
            return StorageUnavailable();
        }
    }

    [HttpGet]
    [ProducesResponseType(typeof(ApiResponse<SessionRecordingResponse>), StatusCodes.Status200OK)]
    public Task<IActionResult> Get(int sessionId, CancellationToken ct)
        => GetRecording(sessionId, download: false, ct);

    [HttpGet("download")]
    [ProducesResponseType(typeof(ApiResponse<SessionRecordingResponse>), StatusCodes.Status200OK)]
    public Task<IActionResult> Download(int sessionId, CancellationToken ct)
        => GetRecording(sessionId, download: true, ct);

    private async Task<IActionResult> GetRecording(int sessionId, bool download, CancellationToken ct)
    {
        try
        {
            var result = await service.GetAsync(sessionId, ct, download);
            return StatusCode(result.StatusCode, result);
        }
        catch (InvalidOperationException ex)
        {
            logger.LogError("AWS storage is unavailable for class session recording {Operation}: {Reason}",
                download ? "download" : "playback", ex.Message);
            return StorageUnavailable();
        }
        catch (Amazon.Runtime.AmazonServiceException ex)
        {
            LogAwsFailure(ex, download ? "download" : "playback");
            return StorageUnavailable();
        }
    }

    private void LogAwsFailure(Amazon.Runtime.AmazonServiceException ex, string operation)
        => logger.LogWarning(
            "AWS class session recording {Operation} failed. ErrorCode={ErrorCode} Status={Status} RequestId={RequestId}",
            operation, ex.ErrorCode, (int)ex.StatusCode, ex.RequestId);

    private IActionResult StorageUnavailable()
        => StatusCode(StatusCodes.Status503ServiceUnavailable,
            ApiResponse<SessionRecordingResponse>.Fail(
                "Dịch vụ lưu trữ bản ghi hiện không khả dụng.",
                HttpStatusCode.ServiceUnavailable,
                "SESSION_RECORDING_STORAGE_UNAVAILABLE",
                retryable: true));
}
