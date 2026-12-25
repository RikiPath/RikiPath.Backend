using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RikiPath.Application.IServices;
using RikiPath.Application.Requests.AdminConfig;
using RikiPath.Application.Responses;
using RikiPath.Application.Responses.AdminConfig;

namespace RikiPath.WebApi.Controllers;

[Route("api/admin/certificate-grading-rubrics")]
[ApiController]
[Authorize(Roles = "Admin")]
public sealed class AdminCertificateGradingRubricsController(
    ICertificateGradingRubricService service) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<ApiResponse<CertificateGradingRubricWorkspaceResponse>>> GetWorkspace(
        CancellationToken cancellationToken)
    {
        var result = await service.GetWorkspaceAsync(cancellationToken);
        return StatusCode((int)result.StatusCode, result);
    }

    [HttpPost]
    public async Task<ActionResult<ApiResponse<CertificateGradingRubricResponse>>> Create(
        [FromBody] SaveCertificateGradingRubricRequest request,
        CancellationToken cancellationToken)
    {
        var result = await service.CreateAsync(request, cancellationToken);
        return StatusCode((int)result.StatusCode, result);
    }

    [HttpPut("{id:int}")]
    public async Task<ActionResult<ApiResponse<CertificateGradingRubricResponse>>> Update(
        int id,
        [FromBody] SaveCertificateGradingRubricRequest request,
        CancellationToken cancellationToken)
    {
        var result = await service.UpdateAsync(id, request, cancellationToken);
        return StatusCode((int)result.StatusCode, result);
    }

    [HttpDelete("{id:int}")]
    public async Task<ActionResult<ApiResponse<bool>>> Delete(
        int id,
        CancellationToken cancellationToken)
    {
        var result = await service.DeleteAsync(id, cancellationToken);
        return StatusCode((int)result.StatusCode, result);
    }
}
