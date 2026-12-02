using RikiPath.Domain;

namespace RikiPath.Application.Requests.AdminConfig;

public sealed record AdminAiConfigurationRequest(
    AiRuntimeSettings Settings,
    int ExpectedRevision,
    string? OpenAiApiKey = null,
    bool ClearOpenAiApiKey = false,
    string? OpenRouterApiKey = null,
    bool ClearOpenRouterApiKey = false,
    IReadOnlyList<string>? GeminiApiKeys = null,
    bool ClearGeminiApiKeys = false,
    string? Reason = null);
