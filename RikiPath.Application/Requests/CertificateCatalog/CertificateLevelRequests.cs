namespace RikiPath.Application.Requests.CertificateCatalog;

public class CreateCertificateLevelRequest
{
    public int CertificateTypeId { get; set; }
    public string Code { get; set; } = string.Empty;
    public string? Description { get; set; }
    public int SortOrder { get; set; } = 1;
}

public sealed class UpdateCertificateLevelRequest : CreateCertificateLevelRequest
{
    public int ExpectedRevision { get; set; }
}
