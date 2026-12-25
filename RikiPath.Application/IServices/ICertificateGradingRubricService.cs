using RikiPath.Application.Requests.AdminConfig;
using RikiPath.Application.Responses;
using RikiPath.Application.Responses.AdminConfig;
using RikiPath.Domain;
using RikiPath.Domain.Entities;

namespace RikiPath.Application.IServices;

public interface ICertificateGradingRubricService
{
    Task<ApiResponse<CertificateGradingRubricWorkspaceResponse>> GetWorkspaceAsync(
        CancellationToken cancellationToken = default);

    Task<ApiResponse<CertificateGradingRubricResponse>> CreateAsync(
        SaveCertificateGradingRubricRequest request,
        CancellationToken cancellationToken = default);

    Task<ApiResponse<CertificateGradingRubricResponse>> UpdateAsync(
        int id,
        SaveCertificateGradingRubricRequest request,
        CancellationToken cancellationToken = default);

    Task<ApiResponse<bool>> DeleteAsync(
        int id,
        CancellationToken cancellationToken = default);

    Task<CertificateGradingRubric?> ResolveEffectiveRubricAsync(
        string evaluationScope,
        int? certificateLevelId = null,
        int? certificateTypeId = null,
        CancellationToken cancellationToken = default);

    AiPromptTemplatesSettings ApplyRubricToPrompts(
        AiPromptTemplatesSettings basePrompts,
        CertificateGradingRubric? rubric);
}
