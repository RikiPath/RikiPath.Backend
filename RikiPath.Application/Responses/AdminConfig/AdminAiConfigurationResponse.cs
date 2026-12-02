using RikiPath.Domain;

namespace RikiPath.Application.Responses.AdminConfig;

public sealed record AdminAiConfigurationResponse(
    AiRuntimeSettings Settings,
    bool OpenAiKeyConfigured,
    bool OpenRouterKeyConfigured,
    int GeminiKeyCount,
    int Revision,
    DateTime? UpdatedAtUtc,
    int? UpdatedByAdminId,
    string Source);
