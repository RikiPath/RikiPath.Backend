using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RikiPath.Application.IServices;
using RikiPath.Application.Requests.AdminConfig;
using RikiPath.Application.Responses;
using RikiPath.Application.Responses.AdminConfig;

namespace RikiPath.WebApi.Controllers
{
    /// <summary>API Quản trị viên cấu hình bài đánh giá năng lực và biểu đồ kỹ năng sau khi làm bài.</summary>
    [ApiController]
    [Authorize(Roles = "Admin")]
    [Route("api/admin/placement-configs")]
    public sealed class AdminPlacementConfigController(
        IPlacementAssessmentConfigService service,
        IClaimService claims) : ControllerBase
    {
        [HttpGet]
        [ProducesResponseType(typeof(ApiResponse<PlacementAssessmentWorkspaceResponse>), StatusCodes.Status200OK)]
        public async Task<IActionResult> GetWorkspace(CancellationToken ct)
            => Respond(await service.GetWorkspaceAsync(ct));

        [HttpGet("{id:int}")]
        [ProducesResponseType(typeof(ApiResponse<PlacementAssessmentConfigResponse>), StatusCodes.Status200OK)]
        public async Task<IActionResult> GetById(int id, CancellationToken ct)
            => Respond(await service.GetByIdAsync(id, ct));

        [HttpPost]
        [ProducesResponseType(typeof(ApiResponse<PlacementAssessmentConfigResponse>), StatusCodes.Status201Created)]
        public async Task<IActionResult> Create([FromBody] SavePlacementAssessmentConfigRequest request, CancellationToken ct)
            => Respond(await service.CreateAsync(request, claims.GetUserClaim().Id, ct));

        [HttpPut("{id:int}")]
        [ProducesResponseType(typeof(ApiResponse<PlacementAssessmentConfigResponse>), StatusCodes.Status200OK)]
        public async Task<IActionResult> Update(int id, [FromBody] SavePlacementAssessmentConfigRequest request, CancellationToken ct)
            => Respond(await service.UpdateAsync(id, request, claims.GetUserClaim().Id, ct));

        [HttpDelete("{id:int}")]
        [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status200OK)]
        public async Task<IActionResult> Delete(int id, CancellationToken ct)
            => Respond(await service.DeleteAsync(id, claims.GetUserClaim().Id, ct));

        private ObjectResult Respond<T>(ApiResponse<T> response) => StatusCode(response.StatusCode, response);
    }
}
