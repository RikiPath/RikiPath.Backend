using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using RikiPath.Application;
using RikiPath.Application.IServices;
using RikiPath.Application.Services;
using RikiPath.Domain;

namespace RikiPath.WebApi.Controllers;

[ApiController]
[Route("api/qa/payment-simulator")]
[Authorize(Roles = "Learner")]
public sealed class QaPaymentSimulatorController(
    IUnitOfWork unitOfWork,
    IClaimService claims,
    AppSettings settings,
    IConfiguration configuration,
    IHostEnvironment environment,
    ILogger<QaPaymentSimulatorController> logger) : ControllerBase
{
    [HttpPost("study-purchases/{id:int}/simulate-success")]
    public async Task<IActionResult> SimulateStudyPurchaseSuccess(int id, CancellationToken ct)
    {
        var result = await QaStudyPaymentSimulationService.SimulatePaidAsync(
            unitOfWork, claims, settings, configuration, environment, id, logger, ct);
        return StatusCode(result.StatusCode, result);
    }
}
