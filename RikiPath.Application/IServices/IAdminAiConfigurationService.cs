using RikiPath.Application.Requests.AdminConfig;
using RikiPath.Application.Responses;
using RikiPath.Application.Responses.AdminConfig;

namespace RikiPath.Application.IServices;

public interface IAdminAiConfigurationService
{
    Task<ApiResponse<AdminAiConfigurationResponse>> GetAsync(CancellationToken ct);
    Task<ApiResponse<AdminAiConfigurationResponse>> UpdateAsync(AdminAiConfigurationRequest request, int adminId, CancellationToken ct);
}
