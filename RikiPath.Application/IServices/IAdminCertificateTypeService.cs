using RikiPath.Application.Requests.CertificateCatalog;
using RikiPath.Application.Responses;
using RikiPath.Application.Responses.CertificateCatalog;

namespace RikiPath.Application.IServices;

public interface IAdminCertificateTypeService
{
    Task<ApiResponse<List<CertificateTypeAdminResponse>>> GetAllAsync(bool includeArchived, CancellationToken ct);
    Task<ApiResponse<CertificateTypeAdminResponse>> GetByIdAsync(int id, CancellationToken ct);
    Task<ApiResponse<CertificateTypeAdminResponse>> CreateAsync(CreateCertificateTypeRequest request, int adminId, CancellationToken ct);
    Task<ApiResponse<CertificateTypeAdminResponse>> UpdateAsync(int id, UpdateCertificateTypeRequest request, int adminId, CancellationToken ct);
    Task<ApiResponse<CertificateTypeAdminResponse>> ArchiveAsync(int id, int expectedRevision, int adminId, CancellationToken ct);
    Task<ApiResponse<CertificateTypeAdminResponse>> RestoreAsync(int id, int expectedRevision, int adminId, CancellationToken ct);
    Task<ApiResponse<object>> DeletePermanentlyAsync(int id, int adminId, CancellationToken ct);
}
