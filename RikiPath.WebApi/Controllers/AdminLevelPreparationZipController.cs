using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RikiPath.Application.IServices;
using RikiPath.Application.Responses;

namespace RikiPath.WebApi.Controllers;

[ApiController]
[Authorize(Roles = "Admin")]
[Route("api/admin/level-preparation-zips")]
public sealed class AdminLevelPreparationZipController(ICohortPreparationZipService service) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List([FromQuery] string? skillFocus = null, CancellationToken ct = default)
    {
        var result = await service.ListLevelsAsync(skillFocus, ct);
        return StatusCode((int)result.StatusCode, result);
    }

    [HttpGet("{level}")]
    public async Task<IActionResult> Get(string level, [FromQuery] string? skillFocus = null, CancellationToken ct = default)
    {
        var result = await service.GetLevelAsync(level, skillFocus, ct);
        return StatusCode((int)result.StatusCode, result);
    }

    [HttpPut("{level}")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(27 * 1024 * 1024)]
    public async Task<IActionResult> Upload(string level, IFormFile? file, [FromQuery] string? skillFocus = null, CancellationToken ct = default)
    {
        if (file is null || !Path.GetExtension(file.FileName).Equals(".zip", StringComparison.OrdinalIgnoreCase)
            || file.Length is <= 0 or > RikiPath.Application.Services.CohortPreparationZipService.MaxZipBytes)
            return BadRequest(ApiResponse<object>.Fail("Chọn tệp ZIP hợp lệ, dung lượng tối đa 25 MB."));
        await using var input = file.OpenReadStream();
        await using var buffer = new MemoryStream();
        await input.CopyToAsync(buffer, ct);
        buffer.Position = 0;
        var result = await service.UploadLevelAsync(level, buffer, skillFocus, ct);
        return StatusCode((int)result.StatusCode, result);
    }

    [HttpGet("packs")]
    public async Task<IActionResult> ListPacks(
        [FromQuery] string? level = null,
        [FromQuery] string? skillFocus = null,
        [FromQuery] string? search = null,
        CancellationToken ct = default)
    {
        var result = await service.ListPacksAsync(level, skillFocus, search, ct);
        return StatusCode((int)result.StatusCode, result);
    }

    [HttpPost("packs")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(27 * 1024 * 1024)]
    public async Task<IActionResult> CreatePack(
        [FromForm] string title,
        [FromForm] string? description,
        [FromForm] string? level,
        [FromForm] string? skillFocus,
        [FromForm] bool isDefaultForTrack,
        IFormFile? file,
        CancellationToken ct = default)
    {
        if (file is null || !Path.GetExtension(file.FileName).Equals(".zip", StringComparison.OrdinalIgnoreCase)
            || file.Length is <= 0 or > RikiPath.Application.Services.CohortPreparationZipService.MaxZipBytes)
            return BadRequest(ApiResponse<object>.Fail("Chọn tệp ZIP hợp lệ, dung lượng tối đa 25 MB."));
        await using var input = file.OpenReadStream();
        await using var buffer = new MemoryStream();
        await input.CopyToAsync(buffer, ct);
        buffer.Position = 0;
        var result = await service.CreatePackAsync(
            title, description, level, skillFocus, isDefaultForTrack, file.FileName, buffer, ct);
        return StatusCode((int)result.StatusCode, result);
    }

    [HttpPut("packs/{packId:int}")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(27 * 1024 * 1024)]
    public async Task<IActionResult> UpdatePack(
        int packId,
        [FromForm] string title,
        [FromForm] string? description,
        [FromForm] string? level,
        [FromForm] string? skillFocus,
        [FromForm] bool isDefaultForTrack,
        IFormFile? file,
        CancellationToken ct = default)
    {
        MemoryStream? buffer = null;
        try
        {
            if (file is not null)
            {
                if (!Path.GetExtension(file.FileName).Equals(".zip", StringComparison.OrdinalIgnoreCase)
                    || file.Length is <= 0 or > RikiPath.Application.Services.CohortPreparationZipService.MaxZipBytes)
                    return BadRequest(ApiResponse<object>.Fail("Chọn tệp ZIP hợp lệ, dung lượng tối đa 25 MB."));
                await using var input = file.OpenReadStream();
                buffer = new MemoryStream();
                await input.CopyToAsync(buffer, ct);
                buffer.Position = 0;
            }
            var result = await service.UpdatePackAsync(
                packId, title, description, level, skillFocus, isDefaultForTrack, file?.FileName, buffer, ct);
            return StatusCode((int)result.StatusCode, result);
        }
        finally
        {
            if (buffer is not null) await buffer.DisposeAsync();
        }
    }

    [HttpGet("packs/{packId:int}/download")]
    public async Task<IActionResult> DownloadPack(int packId, CancellationToken ct = default)
    {
        var result = await service.DownloadPackAsync(packId, ct);
        return StatusCode((int)result.StatusCode, result);
    }

    [HttpDelete("packs/{packId:int}")]
    public async Task<IActionResult> DeletePack(int packId, CancellationToken ct = default)
    {
        var result = await service.DeletePackAsync(packId, ct);
        return StatusCode((int)result.StatusCode, result);
    }
}
