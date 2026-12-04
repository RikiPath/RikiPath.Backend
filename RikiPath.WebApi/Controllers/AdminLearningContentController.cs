using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RikiPath.Application.Services;
using RikiPath.Domain.Enums;

namespace RikiPath.WebApi.Controllers;

[ApiController]
[Authorize(Roles = "Admin")]
[Route("api/admin/learning-content")]
public sealed class AdminLearningContentController(AdminLearningContentService service) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List(
        [FromQuery] string entityType = "Lesson", [FromQuery] string? search = null,
        [FromQuery] int? certificateLevelId = null, [FromQuery] ContentStatus? status = null,
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        CancellationToken ct = default)
    {
        var response = await service.ListAsync(entityType, search, certificateLevelId, status, page, pageSize, ct);
        return StatusCode(response.StatusCode, response);
    }

    [HttpGet("{entityType}/{id:int}")]
    public async Task<IActionResult> Detail(string entityType, int id, CancellationToken ct)
    {
        var response = await service.GetDetailAsync(entityType, id, ct);
        return StatusCode(response.StatusCode, response);
    }
}
