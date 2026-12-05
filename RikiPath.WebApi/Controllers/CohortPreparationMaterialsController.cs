using System.Net;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RikiPath.Application.IServices;
using RikiPath.Application.Requests.StudyCourses;
using RikiPath.Application.Responses;
using RikiPath.Application.Responses.StudyCourses;

namespace RikiPath.WebApi.Controllers;

[ApiController]
[Authorize(Roles = "Admin,Mentor,Learner")]
[Route("api/study-courses/cohorts")]
public sealed class CohortPreparationMaterialsController(ICohortPreparationMaterialService service) : ControllerBase
{
    [HttpPost("preparation-materials/drafts/init")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> InitDraft(InitCohortPreparationUploadRequest request, CancellationToken ct)
    {
        var result = await service.InitDraftUploadAsync(request.FileName, request.SizeBytes, ct);
        return StatusCode(result.StatusCode, result);
    }

    [HttpGet("preparation-materials/drafts/{uploadId}")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> GetDraftSession(string uploadId, CancellationToken ct)
    {
        var result = await service.GetUploadSessionStatusAsync(uploadId, cohortId: null, ct);
        return StatusCode(result.StatusCode, result);
    }

    [HttpPut("preparation-materials/drafts/{uploadId}/chunks/{chunkIndex:int}")]
    [Authorize(Roles = "Admin")]
    [RequestSizeLimit(10L * 1024 * 1024)]
    [RequestFormLimits(MultipartBodyLengthLimit = 10L * 1024 * 1024)]
    public async Task<IActionResult> UploadDraftChunk(string uploadId, int chunkIndex, CancellationToken ct)
    {
        var (stream, length, error) = ExtractChunkStream(Request);
        if (error is not null || stream is null)
            return BadRequest(ApiResponse<object>.Fail(error ?? "Dữ liệu phân đoạn không hợp lệ."));
        var result = await service.UploadDraftChunkAsync(uploadId, chunkIndex, stream, length, ct);
        return StatusCode(result.StatusCode, result);
    }

    [HttpPost("preparation-materials/drafts/{uploadId}/complete")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> CompleteDraft(string uploadId, CancellationToken ct)
    {
        var result = await service.CompleteDraftUploadAsync(uploadId, ct);
        return StatusCode(result.StatusCode, result);
    }

    [HttpDelete("preparation-materials/drafts")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> DiscardDraft([FromQuery] string token, CancellationToken ct)
    {
        var result = await service.DiscardDraftAsync(token, ct);
        return StatusCode(result.StatusCode, result);
    }

    [HttpGet("{cohortId:int}/preparation-materials")]
    public async Task<IActionResult> List(int cohortId, CancellationToken ct)
    {
        var result = await service.ListAsync(cohortId, ct);
        return StatusCode(result.StatusCode, result);
    }

    [HttpPost("{cohortId:int}/preparation-materials/init")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> InitCohortUpload(int cohortId, InitCohortPreparationUploadRequest request, CancellationToken ct)
    {
        var result = await service.InitCohortUploadAsync(cohortId, request.FileName, request.SizeBytes, ct);
        return StatusCode(result.StatusCode, result);
    }

    [HttpGet("{cohortId:int}/preparation-materials/uploads/{uploadId}")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> GetCohortUploadSession(int cohortId, string uploadId, CancellationToken ct)
    {
        var result = await service.GetUploadSessionStatusAsync(uploadId, cohortId, ct);
        return StatusCode(result.StatusCode, result);
    }

    [HttpPut("{cohortId:int}/preparation-materials/uploads/{uploadId}/chunks/{chunkIndex:int}")]
    [Authorize(Roles = "Admin")]
    [RequestSizeLimit(10L * 1024 * 1024)]
    [RequestFormLimits(MultipartBodyLengthLimit = 10L * 1024 * 1024)]
    public async Task<IActionResult> UploadCohortChunk(int cohortId, string uploadId, int chunkIndex, CancellationToken ct)
    {
        var (stream, length, error) = ExtractChunkStream(Request);
        if (error is not null || stream is null)
            return BadRequest(ApiResponse<object>.Fail(error ?? "Dữ liệu phân đoạn không hợp lệ."));
        var result = await service.UploadCohortChunkAsync(cohortId, uploadId, chunkIndex, stream, length, ct);
        return StatusCode(result.StatusCode, result);
    }

    [HttpPost("{cohortId:int}/preparation-materials/uploads/{uploadId}/complete")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> CompleteCohortUpload(
        int cohortId, string uploadId, [FromQuery] Guid? replaceFileKey = null, [FromQuery] bool replaceLegacy = false,
        CancellationToken ct = default)
    {
        var result = await service.CompleteCohortUploadAsync(cohortId, uploadId, replaceFileKey, replaceLegacy, ct);
        return StatusCode(result.StatusCode, result);
    }

    [HttpDelete("{cohortId:int}/preparation-materials/{materialKey}")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> DeleteMaterial(int cohortId, string materialKey, CancellationToken ct)
    {
        var result = await service.DeleteMaterialAsync(cohortId, materialKey, ct);
        return StatusCode(result.StatusCode, result);
    }

    [HttpGet("{cohortId:int}/preparation-materials/{materialKey}/download")]
    public async Task<IActionResult> DownloadMaterial(int cohortId, string materialKey, CancellationToken ct)
    {
        var result = await service.OpenDownloadAsync(cohortId, materialKey, ct);
        if (!result.IsSuccess)
        {
            return StatusCode(result.StatusCode, ApiResponse<object>.Fail(
                result.ErrorMessage ?? "Không thể tải tài liệu.", (HttpStatusCode)result.StatusCode));
        }
        Response.Headers.CacheControl = "no-store, private";
        Response.Headers.XContentTypeOptions = "nosniff";
        return File(result.Result.Content, result.Result.ContentType, result.Result.FileName, enableRangeProcessing: true);
    }

    private static (Stream? Stream, long Length, string? Error) ExtractChunkStream(HttpRequest request)
    {
        if (request.HasFormContentType)
        {
            var file = request.Form.Files.GetFile("chunk") ?? request.Form.Files.FirstOrDefault();
            if (file is null || file.Length <= 0)
                return (null, 0, "Thiếu dữ liệu phân đoạn tải lên.");
            return (file.OpenReadStream(), file.Length, null);
        }

        if (request.ContentLength is null or <= 0)
            return (null, 0, "Thiếu độ dài dữ liệu phân đoạn.");
        return (request.Body, request.ContentLength.Value, null);
    }
}
