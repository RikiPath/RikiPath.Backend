namespace RikiPath.Application.Responses.CertificateCatalog;

public sealed class CertificateTypeAdminResponse
{
    public int Id { get; init; }
    public string Name { get; init; } = string.Empty;
    public string? Description { get; init; }
    public bool IsActive { get; init; }
    public bool IsArchived { get; init; }
    public int SortOrder { get; init; }
    public int Revision { get; init; }
    public DateTime? CreatedDate { get; init; }
    public DateTime? ModifiedDate { get; init; }
}
