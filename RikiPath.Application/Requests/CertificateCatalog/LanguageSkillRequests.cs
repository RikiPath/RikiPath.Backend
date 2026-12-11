namespace RikiPath.Application.Requests.CertificateCatalog;

public class CreateLanguageSkillRequest
{
    public string Name { get; set; } = string.Empty;
    public string? Code { get; set; }
    public string? Description { get; set; }
}

public sealed class UpdateLanguageSkillRequest : CreateLanguageSkillRequest { }
