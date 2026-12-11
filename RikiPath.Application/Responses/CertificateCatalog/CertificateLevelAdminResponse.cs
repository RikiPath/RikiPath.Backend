namespace RikiPath.Application.Responses.CertificateCatalog;

public sealed class CertificateLevelAdminResponse
{
    public int Id { get; init; }
    public int CertificateTypeId { get; init; }
    public string CertificateTypeName { get; init; } = string.Empty;
    public string Code { get; init; } = string.Empty;
    public string? Description { get; init; }
    public bool IsArchived { get; init; }
    public int SortOrder { get; init; }
    public int Revision { get; init; }
    public DateTime? CreatedDate { get; init; }
    public DateTime? ModifiedDate { get; init; }
}
