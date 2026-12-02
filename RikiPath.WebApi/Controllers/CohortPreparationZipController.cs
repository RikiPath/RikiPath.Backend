using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RikiPath.Application.IServices;
using RikiPath.Application.Responses;
using RikiPath.Application.Responses.StudyCourses;

namespace RikiPath.WebApi.Controllers;

[ApiController]
[Authorize(Roles = "Admin,Mentor,Learner")]
[Route("api/study-courses/cohorts/{cohortId:int}/preparation-zip")]
public sealed class CohortPreparationZipController(ICohortPreparationZipService service) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType(typeof(ApiResponse<CohortPreparationZipResponse>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Get(int cohortId, CancellationToken ct)
    {
        var result = await service.GetAsync(cohortId, ct);
        return StatusCode(result.StatusCode, result);
    }

    [HttpPut]
    [Authorize(Roles = "Admin")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(27 * 1024 * 1024)]
    [ProducesResponseType(typeof(ApiResponse<CohortPreparationZipResponse>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Upload(int cohortId, IFormFile? file, CancellationToken ct)
    {
        if (file is null || !Path.GetExtension(file.FileName).Equals(".zip", StringComparison.OrdinalIgnoreCase)
            || file.Length is <= 0 or > RikiPath.Application.Services.CohortPreparationZipService.MaxZipBytes)
            return BadRequest(ApiResponse<object>.Fail("Chọn tệp ZIP hợp lệ, dung lượng tối đa 25 MB."));
        await using var input = file.OpenReadStream();
        await using var buffer = new MemoryStream();
        await input.CopyToAsync(buffer, ct);
        buffer.Position = 0;
        var result = await service.UploadAsync(cohortId, buffer, ct);
        return StatusCode(result.StatusCode, result);
    }
}
