namespace RikiPath.Application.Requests.CertificateCatalog;

public class CreateCertificateTypeRequest
{
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public bool IsActive { get; set; } = true;
    public int SortOrder { get; set; } = 1;
}

public sealed class UpdateCertificateTypeRequest : CreateCertificateTypeRequest
{
    public int ExpectedRevision { get; set; }
}
