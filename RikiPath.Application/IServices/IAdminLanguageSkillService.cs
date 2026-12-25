using RikiPath.Application.Requests.CertificateCatalog;
using RikiPath.Application.Responses;
using RikiPath.Application.Responses.CertificateCatalog;

namespace RikiPath.Application.IServices;

public interface IAdminLanguageSkillService
{
    Task<ApiResponse<List<LanguageSkillAdminResponse>>> GetAllAsync(bool includeArchived, CancellationToken ct);
    Task<ApiResponse<LanguageSkillAdminResponse>> GetByIdAsync(int id, CancellationToken ct);
    Task<ApiResponse<LanguageSkillAdminResponse>> CreateAsync(CreateLanguageSkillRequest request, int adminId, CancellationToken ct);
    Task<ApiResponse<LanguageSkillAdminResponse>> UpdateAsync(int id, UpdateLanguageSkillRequest request, int adminId, CancellationToken ct);
    Task<ApiResponse<LanguageSkillAdminResponse>> ArchiveAsync(int id, int adminId, CancellationToken ct);
    Task<ApiResponse<LanguageSkillAdminResponse>> RestoreAsync(int id, int adminId, CancellationToken ct);
    Task<ApiResponse<object>> DeletePermanentlyAsync(int id, int adminId, CancellationToken ct);
}
