using RikiPath.Application.Responses;
using RikiPath.Application.Responses.Content;

namespace RikiPath.Application.IServices
{
    public interface ICurriculumPackageImportService
    {
        Task<ApiResponse<CurriculumPackageInventoryResponse>> GetInventoryAsync(CancellationToken cancellationToken);

        Task<ApiResponse<CurriculumPackagePreviewResponse>> PreviewAsync(
            CurriculumPackagePreviewRequest request,
            CancellationToken cancellationToken);

        Task<ApiResponse<CurriculumPackageConfirmResponse>> ConfirmAsync(
            CurriculumPackageConfirmRequest request,
            int actorUserId,
            CancellationToken cancellationToken);
    }
}
