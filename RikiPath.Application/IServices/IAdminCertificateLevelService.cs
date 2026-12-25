using RikiPath.Application.Requests.CertificateCatalog;
using RikiPath.Application.Responses;
using RikiPath.Application.Responses.CertificateCatalog;

namespace RikiPath.Application.IServices;

public interface IAdminCertificateLevelService
{
    Task<ApiResponse<List<CertificateLevelAdminResponse>>> GetAllAsync(int? certificateTypeId, bool includeArchived, CancellationToken ct);
    Task<ApiResponse<CertificateLevelAdminResponse>> GetByIdAsync(int id, CancellationToken ct);
    Task<ApiResponse<CertificateLevelAdminResponse>> CreateAsync(CreateCertificateLevelRequest request, int adminId, CancellationToken ct);
    Task<ApiResponse<CertificateLevelAdminResponse>> UpdateAsync(int id, UpdateCertificateLevelRequest request, int adminId, CancellationToken ct);
    Task<ApiResponse<CertificateLevelAdminResponse>> ArchiveAsync(int id, int expectedRevision, int adminId, CancellationToken ct);
    Task<ApiResponse<CertificateLevelAdminResponse>> RestoreAsync(int id, int expectedRevision, int adminId, CancellationToken ct);
    Task<ApiResponse<object>> DeletePermanentlyAsync(int id, int adminId, CancellationToken ct);
}
