using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RikiPath.Application.IServices;
using RikiPath.Application.Requests.CertificateCatalog;
using RikiPath.Application.Responses;
using RikiPath.Application.Responses.CertificateCatalog;

namespace RikiPath.WebApi.Controllers;

[ApiController]
[Authorize(Roles = "Admin")]
[Route("api/admin/language-skills")]
public sealed class AdminLanguageSkillsController(IAdminLanguageSkillService service, IClaimService claims) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType(typeof(ApiResponse<List<LanguageSkillAdminResponse>>), 200)]
    public async Task<IActionResult> GetAll([FromQuery] bool includeArchived = false, CancellationToken ct = default)
        => Respond(await service.GetAllAsync(includeArchived, ct));

    [HttpGet("{id:int}")]
    [ProducesResponseType(typeof(ApiResponse<LanguageSkillAdminResponse>), 200)]
    public async Task<IActionResult> GetById(int id, CancellationToken ct)
        => Respond(await service.GetByIdAsync(id, ct));

    [HttpPost]
    [ProducesResponseType(typeof(ApiResponse<LanguageSkillAdminResponse>), 201)]
    public async Task<IActionResult> Create([FromBody] CreateLanguageSkillRequest request, CancellationToken ct)
        => Respond(await service.CreateAsync(request, claims.GetUserClaim().Id, ct));

    [HttpPut("{id:int}")]
    [ProducesResponseType(typeof(ApiResponse<LanguageSkillAdminResponse>), 200)]
    public async Task<IActionResult> Update(int id, [FromBody] UpdateLanguageSkillRequest request, CancellationToken ct)
        => Respond(await service.UpdateAsync(id, request, claims.GetUserClaim().Id, ct));

    [HttpDelete("{id:int}")]
    [ProducesResponseType(typeof(ApiResponse<LanguageSkillAdminResponse>), 200)]
    public async Task<IActionResult> Archive(int id, CancellationToken ct)
        => Respond(await service.ArchiveAsync(id, claims.GetUserClaim().Id, ct));

    [HttpPost("{id:int}/restore")]
    [ProducesResponseType(typeof(ApiResponse<LanguageSkillAdminResponse>), 200)]
    public async Task<IActionResult> Restore(int id, CancellationToken ct)
        => Respond(await service.RestoreAsync(id, claims.GetUserClaim().Id, ct));

    [HttpDelete("{id:int}/permanent")]
    [ProducesResponseType(typeof(ApiResponse<object>), 200)]
    public async Task<IActionResult> DeletePermanently(int id, CancellationToken ct)
        => Respond(await service.DeletePermanentlyAsync(id, claims.GetUserClaim().Id, ct));

    private ObjectResult Respond<T>(ApiResponse<T> response) => StatusCode(response.StatusCode, response);
}
