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
    public async Task<IActionResult> List(CancellationToken ct)
    {
        var result = await service.ListLevelsAsync(ct);
        return StatusCode((int)result.StatusCode, result);
    }

    [HttpGet("{level}")]
    public async Task<IActionResult> Get(string level, CancellationToken ct)
    {
        var result = await service.GetLevelAsync(level, ct);
        return StatusCode((int)result.StatusCode, result);
    }

    [HttpPut("{level}")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(27 * 1024 * 1024)]
    public async Task<IActionResult> Upload(string level, IFormFile? file, CancellationToken ct)
    {
        if (file is null || !Path.GetExtension(file.FileName).Equals(".zip", StringComparison.OrdinalIgnoreCase)
            || file.Length is <= 0 or > RikiPath.Application.Services.CohortPreparationZipService.MaxZipBytes)
            return BadRequest(ApiResponse<object>.Fail("Chọn tệp ZIP hợp lệ, dung lượng tối đa 25 MB."));
        await using var input = file.OpenReadStream();
        await using var buffer = new MemoryStream();
        await input.CopyToAsync(buffer, ct);
        buffer.Position = 0;
        var result = await service.UploadLevelAsync(level, buffer, ct);
        return StatusCode((int)result.StatusCode, result);
    }
}
