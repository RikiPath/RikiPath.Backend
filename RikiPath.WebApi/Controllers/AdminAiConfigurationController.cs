using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RikiPath.Application.IServices;
using RikiPath.Application.Requests.AdminConfig;
using RikiPath.Application.Responses;
using RikiPath.Application.Responses.AdminConfig;

namespace RikiPath.WebApi.Controllers;

[ApiController]
[Authorize(Roles = "Admin")]
[Route("api/admin/ai-configuration")]
public sealed class AdminAiConfigurationController(
    IAdminAiConfigurationService service, IClaimService claims) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType(typeof(ApiResponse<AdminAiConfigurationResponse>), 200)]
    public async Task<IActionResult> Get(CancellationToken ct)
    {
        var result = await service.GetAsync(ct);
        return StatusCode((int)result.StatusCode, result);
    }

    [HttpPut]
    [ProducesResponseType(typeof(ApiResponse<AdminAiConfigurationResponse>), 200)]
    public async Task<IActionResult> Update([FromBody] AdminAiConfigurationRequest request, CancellationToken ct)
    {
        var result = await service.UpdateAsync(request, claims.GetUserClaim().Id, ct);
        return StatusCode((int)result.StatusCode, result);
    }
}
