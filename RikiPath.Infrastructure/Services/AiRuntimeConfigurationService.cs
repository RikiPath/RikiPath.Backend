using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;
using RikiPath.Application.IServices;
using RikiPath.Application.Requests.AdminConfig;
using RikiPath.Application.Responses;
using RikiPath.Application.Responses.AdminConfig;
using RikiPath.Domain;
using RikiPath.Domain.Entities;

namespace RikiPath.Infrastructure.Services;

public sealed class AiRuntimeConfigurationCache
{
    private AiRuntimeSettings _current;

    public AiRuntimeConfigurationCache(IConfiguration configuration)
    {
        var fallback = new AiRuntimeSettings();
        configuration.GetSection("AppSettings:OpenAI").Bind(fallback.OpenAi);
        configuration.GetSection("OpenAI").Bind(fallback.OpenAi);
        var key = configuration["OPENAI_API_KEY"];
        if (!string.IsNullOrWhiteSpace(key)) fallback.OpenAi.ApiKey = key;
        configuration.GetSection("AppSettings:OpenRouter").Bind(fallback.OpenRouter);
        configuration.GetSection("OpenRouter").Bind(fallback.OpenRouter);
        configuration.GetSection("AppSettings:Gemini").Bind(fallback.Gemini);
        configuration.GetSection("GeminiSettings").Bind(fallback.Gemini);
        configuration.GetSection("AppSettings:Translation").Bind(fallback.Translation);
        configuration.GetSection("Translation").Bind(fallback.Translation);
        configuration.GetSection("AppSettings:Ai").Bind(fallback.Ai);
        configuration.GetSection("Ai").Bind(fallback.Ai);
        Fallback = fallback;
        _current = fallback;
    }

    public AiRuntimeSettings Fallback { get; }
    public AiRuntimeSettings Current => Volatile.Read(ref _current);
    public void Publish(AiRuntimeSettings settings) => Volatile.Write(ref _current, settings);
}

public sealed class AiLiveOptions<T>(AiRuntimeConfigurationCache cache, Func<AiRuntimeSettings, T> select) : IOptions<T>
    where T : class
{
    public T Value => select(cache.Current);
}

public sealed class AiRuntimeConfigurationService(
    AppDbContext db,
    IDataProtectionProvider protection,
    AiRuntimeConfigurationCache cache) : IAdminAiConfigurationService
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly IDataProtector _protector = protection.CreateProtector("RikiPath.AiRuntimeConfiguration.Secrets.v1");

    private sealed class Secrets
    {
        public string OpenAiApiKey { get; set; } = string.Empty;
        public string OpenRouterApiKey { get; set; } = string.Empty;
        public List<string> GeminiApiKeys { get; set; } = [];
    }

    public async Task<ApiResponse<AdminAiConfigurationResponse>> GetAsync(CancellationToken ct)
    {
        var row = await db.AiRuntimeConfigurations.AsNoTracking().SingleOrDefaultAsync(x => x.Id == 1, ct);
        var (settings, secrets) = Decode(row);
        return ApiResponse<AdminAiConfigurationResponse>.Success(ToResponse(row, settings, secrets));
    }

    public async Task<ApiResponse<AdminAiConfigurationResponse>> UpdateAsync(
        AdminAiConfigurationRequest request, int adminId, CancellationToken ct)
    {
        if (request?.Settings is null)
            return ApiResponse<AdminAiConfigurationResponse>.Fail(
                "Cấu hình AI không hợp lệ.", HttpStatusCode.BadRequest, "AI_CONFIG_INVALID");
        if (!Valid(request.Settings, request, out var validationError))
            return ApiResponse<AdminAiConfigurationResponse>.Fail(
                validationError!, HttpStatusCode.BadRequest, "AI_CONFIG_INVALID");

        var row = await db.AiRuntimeConfigurations.SingleOrDefaultAsync(x => x.Id == 1, ct);
        var currentRevision = row?.Revision ?? 0;
        if (request.ExpectedRevision != currentRevision)
            return ApiResponse<AdminAiConfigurationResponse>.Fail(
                "Cấu hình AI đã được cập nhật. Vui lòng tải lại.", HttpStatusCode.Conflict, "AI_CONFIG_REVISION_CONFLICT");

        var (previousSettings, secrets) = Decode(row);
        if (request.ClearOpenAiApiKey) secrets.OpenAiApiKey = string.Empty;
        else if (!string.IsNullOrWhiteSpace(request.OpenAiApiKey)) secrets.OpenAiApiKey = request.OpenAiApiKey.Trim();
        else if (!string.IsNullOrWhiteSpace(request.Settings.OpenAi.ApiKey))
            secrets.OpenAiApiKey = request.Settings.OpenAi.ApiKey.Trim();
        if (request.ClearOpenRouterApiKey) secrets.OpenRouterApiKey = string.Empty;
        else if (!string.IsNullOrWhiteSpace(request.OpenRouterApiKey)) secrets.OpenRouterApiKey = request.OpenRouterApiKey.Trim();
        if (request.ClearGeminiApiKeys) secrets.GeminiApiKeys = [];
        else if (request.GeminiApiKeys is not null)
            secrets.GeminiApiKeys = request.GeminiApiKeys.Select(x => x.Trim()).ToList();

        var editable = Clone(request.Settings);
        editable.OpenAi.ApiKey = string.Empty;
        editable.OpenRouter.ApiKey = string.Empty;
        editable.Gemini.ApiKey = [];
        var now = DateTime.UtcNow;
        var previousSecrets = row is null ? null : DecodeSecrets(row);
        var before = row is null ? null : JsonSerializer.Serialize(new
        {
            Settings = PublicCopy(previousSettings),
            OpenAiKeyConfigured = !string.IsNullOrEmpty(previousSecrets!.OpenAiApiKey),
            OpenRouterKeyConfigured = !string.IsNullOrEmpty(previousSecrets.OpenRouterApiKey),
            GeminiKeyCount = previousSecrets.GeminiApiKeys.Count
        }, JsonOptions);
        row ??= new AiRuntimeConfiguration { Id = 1 };
        row.SettingsJson = JsonSerializer.Serialize(editable, JsonOptions);
        row.ProtectedSecretsJson = _protector.Protect(JsonSerializer.Serialize(secrets, JsonOptions));
        row.Revision = currentRevision + 1;
        row.UpdatedAtUtc = now;
        row.UpdatedByAdminId = adminId;
        if (currentRevision == 0) db.AiRuntimeConfigurations.Add(row);
        db.AdminAuditLogs.Add(new AdminAuditLog
        {
            ActorUserId = adminId,
            EntityType = "AiRuntimeConfiguration",
            EntityId = 1,
            Action = currentRevision == 0 ? "Created" : "Updated",
            BeforeJson = before,
            AfterJson = JsonSerializer.Serialize(new
            {
                Settings = editable,
                OpenAiKeyConfigured = !string.IsNullOrEmpty(secrets.OpenAiApiKey),
                OpenRouterKeyConfigured = !string.IsNullOrEmpty(secrets.OpenRouterApiKey),
                GeminiKeyCount = secrets.GeminiApiKeys.Count
            }, JsonOptions),
            Reason = null,
            CreatedAtUtc = now
        });
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex is DbUpdateConcurrencyException
            || ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return ApiResponse<AdminAiConfigurationResponse>.Fail(
                "Cấu hình AI đã được cập nhật. Vui lòng tải lại.", HttpStatusCode.Conflict, "AI_CONFIG_REVISION_CONFLICT");
        }

        cache.Publish(WithSecrets(editable, secrets));
        return ApiResponse<AdminAiConfigurationResponse>.Success(ToResponse(row, editable, secrets));
    }

    public async Task RefreshCacheAsync(CancellationToken ct)
    {
        var row = await db.AiRuntimeConfigurations.AsNoTracking().SingleOrDefaultAsync(x => x.Id == 1, ct);
        var (settings, _) = Decode(row);
        cache.Publish(settings);
    }

    private (AiRuntimeSettings Settings, Secrets Secrets) Decode(AiRuntimeConfiguration? row)
    {
        if (row is null)
        {
            var fallback = Clone(cache.Fallback);
            return (fallback, new Secrets
            {
                OpenAiApiKey = fallback.OpenAi.ApiKey,
                OpenRouterApiKey = fallback.OpenRouter.ApiKey,
                GeminiApiKeys = fallback.Gemini.ApiKey.ToList()
            });
        }
        var settings = JsonSerializer.Deserialize<AiRuntimeSettings>(row.SettingsJson, JsonOptions)
            ?? throw new InvalidOperationException("Stored AI configuration is invalid.");
        var secrets = DecodeSecrets(row);
        return (WithSecrets(settings, secrets), secrets);
    }

    private Secrets DecodeSecrets(AiRuntimeConfiguration row)
        => JsonSerializer.Deserialize<Secrets>(_protector.Unprotect(row.ProtectedSecretsJson), JsonOptions)
           ?? throw new InvalidOperationException("Stored AI secrets are invalid.");

    private static AiRuntimeSettings WithSecrets(AiRuntimeSettings settings, Secrets secrets)
    {
        settings.OpenAi.ApiKey = secrets.OpenAiApiKey;
        settings.OpenRouter.ApiKey = secrets.OpenRouterApiKey;
        settings.Gemini.ApiKey = secrets.GeminiApiKeys.ToList();
        return settings;
    }

    private static AiRuntimeSettings Clone(AiRuntimeSettings settings)
        => JsonSerializer.Deserialize<AiRuntimeSettings>(JsonSerializer.Serialize(settings, JsonOptions), JsonOptions)!;

    private static AiRuntimeSettings PublicCopy(AiRuntimeSettings settings)
    {
        var copy = Clone(settings);
        copy.OpenAi.ApiKey = string.Empty;
        copy.OpenRouter.ApiKey = string.Empty;
        copy.Gemini.ApiKey = [];
        return copy;
    }

    private static AdminAiConfigurationResponse ToResponse(
        AiRuntimeConfiguration? row, AiRuntimeSettings settings, Secrets secrets)
        => new(PublicCopy(settings),
            !string.IsNullOrWhiteSpace(secrets.OpenAiApiKey),
            !string.IsNullOrWhiteSpace(secrets.OpenRouterApiKey),
            secrets.GeminiApiKeys.Count,
            row?.Revision ?? 0, row?.UpdatedAtUtc, row?.UpdatedByAdminId,
            row is null ? "appsettings" : "database");

    private static bool Valid(AiRuntimeSettings settings, AdminAiConfigurationRequest request, out string? error)
    {
        error = null;
        if (settings.OpenAi is null || settings.OpenRouter is null || settings.Gemini is null
            || settings.Translation is null || settings.Ai?.RateLimit is null)
            error = "Thiếu nhóm cấu hình AI.";
        else if (!ValidUrl(settings.OpenAi.BaseUrl, "api.openai.com", "/v1/")
                 || !ValidUrl(settings.OpenRouter.BaseUrl, "openrouter.ai", "/api/v1")
                 || !ValidUrl(settings.Gemini.BaseUrl, "generativelanguage.googleapis.com", "/v1beta/models/", prefix: true))
            error = "URL provider AI phải là endpoint HTTPS chính thức.";
        else if (new[] { settings.OpenAi.LearningPathModel, settings.OpenAi.ContentModel,
                     settings.OpenAi.ReviewModel, settings.OpenAi.GradingModel, settings.OpenAi.SpeakingAudioModel, settings.OpenAi.OcrModel,
                     settings.OpenAi.TranscriptionModel, settings.OpenRouter.Model }
                 .Any(x => string.IsNullOrWhiteSpace(x) || x.Length > 150 || x.Any(char.IsControl)))
            error = "Tên model AI phải có từ 1 đến 150 ký tự.";
        else if (settings.OpenAi.TimeoutSeconds is < 1 or > 600
                 || settings.OpenAi.MaxOutputTokens is < 1 or > 100000
                 || settings.OpenAi.LearningPathMaxOutputTokens is < 1 or > 100000
                 || settings.OpenRouter.TimeoutSeconds is < 1 or > 120
                 || settings.OpenRouter.MaxOutputTokens is < 1 or > 100000
                 || settings.Gemini.TimeoutSeconds is < 1 or > 120)
            error = "Timeout hoặc giới hạn token AI nằm ngoài phạm vi cho phép.";
        else if (settings.Translation.MaxTextLength is < 1 or > 10000
                 || settings.Translation.DailyRequestsPerUser is < 1 or > 10000
                 || settings.Translation.DailyTokensPerUser is < 1 or > 10000000
                 || settings.Translation.CacheHours is < 1 or > 168
                 || settings.Translation.ProviderTimeoutSeconds is < 1 or > 120
                 || settings.Ai.RateLimit.MaxRequestsPerUserPerDay is < 1 or > 10000
                 || settings.Ai.RateLimit.MaxTokensPerUserPerDay is < 1 or > 10000000)
            error = "Hạn mức AI hoặc dịch thuật nằm ngoài phạm vi cho phép.";
        else if (settings.Ai.RateLimit.UnlimitedUserEmails is null
                 || settings.Ai.RateLimit.UnlimitedUserEmails.Count > 50
                 || settings.Ai.RateLimit.UnlimitedUserEmails.Any(x => string.IsNullOrWhiteSpace(x) || x.Length > 254 || !x.Contains('@')))
            error = "Danh sách tài khoản không giới hạn AI không hợp lệ.";
        else if ((request.OpenAiApiKey?.Length ?? 0) > 4096
                 || (settings.OpenAi.ApiKey?.Length ?? 0) > 4096
                 || (request.OpenRouterApiKey?.Length ?? 0) > 4096
                 || request.GeminiApiKeys is { Count: > 2 }
                 || request.GeminiApiKeys?.Any(x => string.IsNullOrWhiteSpace(x) || x.Length > 4096) == true
                 || (request.Reason?.Length ?? 0) > 500)
            error = "API key hoặc lý do cập nhật vượt giới hạn.";
        else if ((request.ClearOpenAiApiKey && (!string.IsNullOrWhiteSpace(request.OpenAiApiKey)
                 || !string.IsNullOrWhiteSpace(settings.OpenAi.ApiKey)))
                 || (request.ClearOpenRouterApiKey && !string.IsNullOrWhiteSpace(request.OpenRouterApiKey))
                 || (request.ClearGeminiApiKeys && request.GeminiApiKeys is not null))
            error = "Không thể vừa thay vừa xóa cùng một API key.";
        else if (!string.IsNullOrWhiteSpace(request.OpenAiApiKey)
                 && !string.IsNullOrWhiteSpace(settings.OpenAi.ApiKey)
                 && !string.Equals(request.OpenAiApiKey.Trim(), settings.OpenAi.ApiKey.Trim(), StringComparison.Ordinal))
            error = "Chỉ gửi ApiKey một lần trong cấu hình OpenAI.";
        return error is null;
    }

    private static bool ValidUrl(string? value, string host, string path, bool prefix = false)
        => Uri.TryCreate(value, UriKind.Absolute, out var uri)
           && uri.Scheme == Uri.UriSchemeHttps && uri.Host.Equals(host, StringComparison.OrdinalIgnoreCase)
           && uri.Port == 443 && string.IsNullOrEmpty(uri.UserInfo)
           && string.IsNullOrEmpty(uri.Query) && string.IsNullOrEmpty(uri.Fragment)
           && (prefix ? uri.AbsolutePath.StartsWith(path, StringComparison.Ordinal)
               : uri.AbsolutePath.TrimEnd('/').Equals(path.TrimEnd('/'), StringComparison.Ordinal));
}

public sealed class AiRuntimeConfigurationRefreshWorker(
    IServiceScopeFactory scopes, ILogger<AiRuntimeConfigurationRefreshWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = scopes.CreateScope();
                await scope.ServiceProvider.GetRequiredService<AiRuntimeConfigurationService>()
                    .RefreshCacheAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Could not refresh AI runtime configuration; keeping last known settings");
            }
            await Task.Delay(TimeSpan.FromSeconds(15), stoppingToken);
        }
    }
}
