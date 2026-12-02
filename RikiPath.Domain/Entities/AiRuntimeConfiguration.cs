namespace RikiPath.Domain.Entities;

/// <summary>Single active AI configuration. Secrets are protected before persistence.</summary>
public sealed class AiRuntimeConfiguration
{
    public int Id { get; set; } = 1;
    public string SettingsJson { get; set; } = "{}";
    public string ProtectedSecretsJson { get; set; } = string.Empty;
    public int Revision { get; set; } = 1;
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
    public int UpdatedByAdminId { get; set; }
}
