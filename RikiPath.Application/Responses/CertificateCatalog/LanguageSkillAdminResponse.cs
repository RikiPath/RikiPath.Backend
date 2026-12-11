namespace RikiPath.Application.Responses.CertificateCatalog;

public sealed class LanguageSkillAdminResponse
{
    public int Id { get; init; }
    public string Name { get; init; } = string.Empty;
    public string? Code { get; init; }
    public string? Description { get; init; }
    public bool IsArchived { get; init; }
    public DateTime? CreatedDate { get; init; }
    public DateTime? ModifiedDate { get; init; }
}
