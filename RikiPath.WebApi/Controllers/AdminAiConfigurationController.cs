using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RikiPath.Application.IServices;
using RikiPath.Application.Requests.AdminConfig;
using RikiPath.Application.Responses;
using RikiPath.Application.Responses.AdminConfig;
using RikiPath.Domain;

namespace RikiPath.WebApi.Controllers;

[ApiController]
[Authorize(Roles = "Admin")]
[Route("api/admin/ai-configuration")]
public sealed class AdminAiConfigurationController(
    IAdminAiConfigurationService service,
    IAiEvaluationBenchmarkService benchmarkService,
    IClaimService claims) : ControllerBase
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

    /// <summary>Trả về bộ Prompt, Rubric và Guardrails mặc định chuẩn để Admin khôi phục khi cần.</summary>
    [HttpGet("defaults")]
    public IActionResult GetDefaults()
    {
        return Ok(ApiResponse<object>.Success(new
        {
            Prompts = AiPromptTemplatesSettings.CreateDefaults(),
            EvaluationGuardrails = AiEvaluationGuardrailsSettings.CreateDefaults(),
        }));
    }

    /// <summary>Chạy bộ mẫu chuẩn (Golden Benchmark Suite) để đo độ chính xác thực tế của cấu hình AI hiện tại.</summary>
    [HttpPost("evaluate-benchmark")]
    [ProducesResponseType(typeof(ApiResponse<AiBenchmarkReportResponse>), 200)]
    public async Task<IActionResult> EvaluateBenchmark([FromBody] EvaluateAiBenchmarkRequest? request, CancellationToken ct)
    {
        var result = await benchmarkService.RunBenchmarkAsync(claims.GetUserClaim().Id, request, ct);
        return StatusCode((int)result.StatusCode, result);
    }
}
