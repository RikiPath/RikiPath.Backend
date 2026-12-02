using RikiPath.Application.Responses;
using RikiPath.Application.Responses.Sidebar;
using RikiPath.Domain.Enums;

namespace RikiPath.Application.IServices;

public interface ISidebarCounterService
{
    Task<ApiResponse<SidebarCountersResponse>> GetMyCountersAsync(CancellationToken cancellationToken = default);
    Task<ApiResponse<SidebarCountersResponse>> GetForUserAsync(int userId, Role role, CancellationToken cancellationToken = default);
}
