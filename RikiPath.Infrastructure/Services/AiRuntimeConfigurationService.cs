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
        if (fallback.LearningPathCriteria is not { Count: > 0 })
            fallback.LearningPathCriteria = DefaultLearningPathCriteriaSeed.CreateAll();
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
        var sectionSkillCriteriaError = await ValidateSectionSkillCriteriaReferencesAsync(
            request.Settings.LearningPathCriteria, ct);
        if (sectionSkillCriteriaError is not null)
            return ApiResponse<AdminAiConfigurationResponse>.Fail(
                sectionSkillCriteriaError, HttpStatusCode.BadRequest, "AI_CONFIG_INVALID");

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

    /// <summary>
    /// Seeds the built-in JLPT learning-path criteria (PRE_N5 → N5 through N2 → N2) on startup when
    /// no criteria have been configured yet, preserving any existing API keys, models, and secrets.
    /// </summary>
    public async Task EnsureDefaultLearningPathCriteriaSeededAsync(CancellationToken ct)
    {
        var row = await db.AiRuntimeConfigurations.SingleOrDefaultAsync(x => x.Id == 1, ct);
        if (row is not null)
        {
            var (existingSettings, existingSecrets) = Decode(row);
            var existingList = existingSettings.LearningPathCriteria ?? [];
            var existingKeys = existingList
                .Select(c => $"{c.StartingLevelCode?.Trim().ToUpperInvariant()}:{c.GoalLevelCode?.Trim().ToUpperInvariant()}")
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            var seededDefaults = await BuildFilteredDefaultCriteriaAsync(ct);
            var toAdd = seededDefaults
                .Where(c => !existingKeys.Contains($"{c.StartingLevelCode}:{c.GoalLevelCode}"))
                .Take(Math.Max(0, 40 - existingList.Count))
                .ToList();

            if (toAdd.Count == 0)
            {
                cache.Publish(existingSettings);
                return;
            }

            var editable = PublicCopy(existingSettings);
            editable.LearningPathCriteria = [.. existingList, .. toAdd];
            row.SettingsJson = JsonSerializer.Serialize(editable, JsonOptions);
            row.Revision += 1;
            row.UpdatedAtUtc = DateTime.UtcNow;
            await db.SaveChangesAsync(ct);
            cache.Publish(WithSecrets(editable, existingSecrets));
            return;
        }

        var fallback = Clone(cache.Fallback);
        var secrets = new Secrets
        {
            OpenAiApiKey = fallback.OpenAi.ApiKey,
            OpenRouterApiKey = fallback.OpenRouter.ApiKey,
            GeminiApiKeys = fallback.Gemini.ApiKey.ToList()
        };
        var initialEditable = PublicCopy(fallback);
        initialEditable.LearningPathCriteria = await BuildFilteredDefaultCriteriaAsync(ct);
        var newRow = new AiRuntimeConfiguration
        {
            Id = 1,
            SettingsJson = JsonSerializer.Serialize(initialEditable, JsonOptions),
            ProtectedSecretsJson = _protector.Protect(JsonSerializer.Serialize(secrets, JsonOptions)),
            Revision = 1,
            UpdatedAtUtc = DateTime.UtcNow,
        };
        db.AiRuntimeConfigurations.Add(newRow);
        try
        {
            await db.SaveChangesAsync(ct);
            cache.Publish(WithSecrets(initialEditable, secrets));
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Another instance seeded row 1 first; refresh cache from DB.
            db.Entry(newRow).State = EntityState.Detached;
            await RefreshCacheAsync(ct);
        }
    }

    private async Task<List<LearningPathCriteriaSet>> BuildFilteredDefaultCriteriaAsync(CancellationToken ct)
    {
        var defaults = DefaultLearningPathCriteriaSeed.CreateAll();
        var activeSections = await db.CertificateSections.AsNoTracking()
            .Where(section => !section.IsDeleted
                && !section.CertificateLevel.IsDeleted
                && !section.CertificateLevel.CertificateType.IsDeleted
                && section.CertificateLevel.CertificateType.IsActive)
            .Select(section => new
            {
                GoalLevelCode = section.CertificateLevel.Code.ToUpper(),
                SectionCode = section.Code.ToUpper(),
            })
            .ToListAsync(ct);
        var sectionKeys = activeSections
            .Select(section => $"{section.GoalLevelCode}:{section.SectionCode}")
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var activeSkills = (await db.LanguageSkills.AsNoTracking()
                .Where(skill => !skill.IsDeleted && skill.Code != null)
                .Select(skill => skill.Code!)
                .ToListAsync(ct))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var set in defaults)
        {
            var goal = set.GoalLevelCode.Trim().ToUpperInvariant();
            set.SectionSkillCriteria = set.SectionSkillCriteria
                .Where(rule =>
                    sectionKeys.Contains($"{goal}:{rule.CertificateSectionCode.Trim().ToUpperInvariant()}")
                    && activeSkills.Contains(rule.LanguageSkillCode.Trim().ToUpperInvariant()))
                .ToList();
        }
        return defaults;
    }

    private (AiRuntimeSettings Settings, Secrets Secrets) Decode(AiRuntimeConfiguration? row)
    {
        if (row is null)
        {
            var fallback = Clone(cache.Fallback);
            fallback.Prompts ??= AiPromptTemplatesSettings.CreateDefaults();
            fallback.Prompts.EnsureDefaults();
            fallback.EvaluationGuardrails ??= AiEvaluationGuardrailsSettings.CreateDefaults();
            fallback.EvaluationGuardrails.EnsureDefaults();
            return (fallback, new Secrets
            {
                OpenAiApiKey = fallback.OpenAi.ApiKey,
                OpenRouterApiKey = fallback.OpenRouter.ApiKey,
                GeminiApiKeys = fallback.Gemini.ApiKey.ToList()
            });
        }
        var settings = JsonSerializer.Deserialize<AiRuntimeSettings>(row.SettingsJson, JsonOptions)
            ?? throw new InvalidOperationException("Stored AI configuration is invalid.");
        settings.Prompts ??= AiPromptTemplatesSettings.CreateDefaults();
        settings.Prompts.EnsureDefaults();
        settings.EvaluationGuardrails ??= AiEvaluationGuardrailsSettings.CreateDefaults();
        settings.EvaluationGuardrails.EnsureDefaults();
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
        else if (ValidateLearningPathCriteria(settings.LearningPathCriteria) is { } criteriaError)
            error = criteriaError;
        else if (ValidatePromptsAndGuardrails(settings.Prompts, settings.EvaluationGuardrails) is { } promptError)
            error = promptError;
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

    private static string? ValidatePromptsAndGuardrails(
        AiPromptTemplatesSettings? prompts,
        AiEvaluationGuardrailsSettings? guardrails)
    {
        if (prompts is not null)
        {
            var allPrompts = new[]
            {
                prompts.LearningPathSystemPrompt,
                prompts.EssayGradingSystemPrompt,
                prompts.SpeakingTranscriptSystemPrompt,
                prompts.SpeakingAudioSystemPrompt,
                prompts.HomeworkGradingSystemPrompt,
                prompts.MockTestExplanationSystemPrompt,
                prompts.ContentReviewSystemPrompt,
                prompts.OcrHandwritingSystemPrompt,
            };
            if (allPrompts.Any(p => string.IsNullOrWhiteSpace(p) || p.Trim().Length > 12000))
                return "Mỗi System Prompt AI phải có từ 1 đến 12.000 ký tự và không được để trống.";

            if (prompts.WritingReferenceStandard?.Trim().Length > 150)
                return "Tên khung tham chiếu chấm bài viết tối đa 150 ký tự.";
            if (prompts.SpeakingReferenceStandard?.Trim().Length > 150)
                return "Tên khung tham chiếu chấm bài nói tối đa 150 ký tự.";

            if (prompts.EssayScoringCriteria is null || prompts.EssayScoringCriteria.Count is < 1 or > 10)
                return "Cần cấu hình từ 1 đến 10 tiêu chí chấm bài viết.";
            var uniqueCriteria = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var weightSum = 0;
            foreach (var c in prompts.EssayScoringCriteria)
            {
                if (c is null || string.IsNullOrWhiteSpace(c.Name) || c.Name.Trim().Length > 100)
                    return "Tên tiêu chí chấm bài viết phải từ 1 đến 100 ký tự.";
                if ((c.Description?.Trim().Length ?? 0) > 500)
                    return $"Mô tả tiêu chí bài viết \"{c.Name.Trim()}\" tối đa 500 ký tự.";
                if (!uniqueCriteria.Add(c.Name.Trim()))
                    return $"Tiêu chí chấm bài viết bị trùng tên: \"{c.Name.Trim()}\".";
                if (c.MaxScore is <= 0 or > 100)
                    return $"Điểm tối đa của tiêu chí \"{c.Name.Trim()}\" phải lớn hơn 0 và không quá 100.";
                if (c.WeightPercent is < 1 or > 100)
                    return $"Trọng số của tiêu chí \"{c.Name.Trim()}\" phải từ 1% đến 100%.";
                weightSum += c.WeightPercent;
            }
            if (weightSum != 100)
                return $"Tổng trọng số các tiêu chí chấm bài viết phải bằng 100% (hiện tại là {weightSum}%).";

            if (ValidateBands(prompts.WritingScoringBands, "bài viết") is { } writingBandError)
                return writingBandError;

            if (prompts.SpeakingScoringCriteria is null || prompts.SpeakingScoringCriteria.Count is < 1 or > 10)
                return "Cần cấu hình từ 1 đến 10 tiêu chí chấm bài nói.";
            var uniqueSpeakingCriteria = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var speakingWeightSum = 0;
            foreach (var c in prompts.SpeakingScoringCriteria)
            {
                if (c is null || string.IsNullOrWhiteSpace(c.Name) || c.Name.Trim().Length > 100)
                    return "Tên tiêu chí chấm bài nói phải từ 1 đến 100 ký tự.";
                if ((c.Description?.Trim().Length ?? 0) > 500)
                    return $"Mô tả tiêu chí bài nói \"{c.Name.Trim()}\" tối đa 500 ký tự.";
                if (!uniqueSpeakingCriteria.Add(c.Name.Trim()))
                    return $"Tiêu chí chấm bài nói bị trùng tên: \"{c.Name.Trim()}\".";
                if (c.MaxScore is <= 0 or > 100)
                    return $"Điểm tối đa của tiêu chí bài nói \"{c.Name.Trim()}\" phải lớn hơn 0 và không quá 100.";
                if (c.WeightPercent is < 1 or > 100)
                    return $"Trọng số của tiêu chí bài nói \"{c.Name.Trim()}\" phải từ 1% đến 100%.";
                var source = c.EvaluationSource?.Trim();
                if (!string.Equals(source, SpeakingCriterionConfig.SourceTranscript, StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(source, SpeakingCriterionConfig.SourceAudio, StringComparison.OrdinalIgnoreCase))
                    return $"Nguồn chấm của tiêu chí bài nói \"{c.Name.Trim()}\" phải là Transcript hoặc Audio.";
                speakingWeightSum += c.WeightPercent;
            }
            if (speakingWeightSum != 100)
                return $"Tổng trọng số các tiêu chí chấm bài nói phải bằng 100% (hiện tại là {speakingWeightSum}%).";

            if (ValidateBands(prompts.SpeakingScoringBands, "bài nói") is { } speakingBandError)
                return speakingBandError;

            if (prompts.HomeworkLevelRubrics is null || prompts.HomeworkLevelRubrics.Count is < 1 or > 10)
                return "Cần cấu hình ít nhất 1 rubric bài tập theo cấp độ JLPT.";
            if (prompts.HomeworkLevelRubrics.Any(kv => string.IsNullOrWhiteSpace(kv.Key) || string.IsNullOrWhiteSpace(kv.Value) || kv.Value.Length > 2000))
                return "Rubric bài tập theo cấp độ không được để trống và tối đa 2.000 ký tự.";
        }

        if (guardrails is not null)
        {
            if (guardrails.LearningPathPlanDays is < 1 or > 90)
                return "Số ngày tạo lộ trình ôn luyện AI phải từ 1 đến 90 ngày.";
            if (guardrails.MaxAiRetryAttempts is < 1 or > 5)
                return "Số lần AI thử lại phải từ 1 đến 5.";
            if (guardrails.MaxSubmissionTextLength is < 200 or > 20000)
                return "Giới hạn độ dài bài làm chấm AI phải từ 200 đến 20.000 ký tự.";
            if (guardrails.ShortPathMaxOutputTokens is < 500 or > 100000
                || guardrails.SpeakingAudioMaxOutputTokens is < 100 or > 4000
                || guardrails.MockTestExplanationMaxOutputTokens is < 200 or > 8000)
                return "Giới hạn token đầu ra cho các tính năng AI nằm ngoài phạm vi cho phép.";
            if (guardrails.PlanningSkillPassThresholdPercent is < 40d or > 100d)
                return "Ngưỡng đạt kỹ năng để lập lộ trình phải từ 40% đến 100%.";
            if (guardrails.MaxScoreFormulaDeviationPoints is < 0d or > 30d)
                return "Ngưỡng lệch điểm công thức tối đa phải từ 0 đến 30 điểm.";
            if (guardrails.CrossCheckMaxDiffPoints is < 1d or > 50d)
                return "Ngưỡng lệch kiểm chứng chéo 2 lượt phải từ 1 đến 50 điểm.";
            if (guardrails.BenchmarkPassTolerancePoints is < 0d or > 30d)
                return "Sai số cho phép khi kiểm định mẫu chuẩn phải từ 0 đến 30 điểm.";
            if (!string.IsNullOrWhiteSpace(guardrails.CrossCheckModel) && guardrails.CrossCheckModel.Length > 150)
                return "Tên model kiểm chứng chéo tối đa 150 ký tự.";
            if (guardrails.BenchmarkCases is { Count: > 20 })
                return "Bộ mẫu kiểm định AI tối đa 20 bài mẫu.";
            if (guardrails.BenchmarkCases is not null)
            {
                var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var item in guardrails.BenchmarkCases)
                {
                    if (item is null || string.IsNullOrWhiteSpace(item.Id) || string.IsNullOrWhiteSpace(item.Name))
                        return "Mỗi mẫu kiểm định AI phải có mã và tên rõ ràng.";
                    if (!ids.Add(item.Id.Trim()))
                        return $"Mã mẫu kiểm định AI bị trùng: \"{item.Id.Trim()}\".";
                    if (string.IsNullOrWhiteSpace(item.SampleText) || item.SampleText.Length > 4000)
                        return $"Nội dung bài mẫu \"{item.Name}\" không được để trống và tối đa 4.000 ký tự.";
                    if (item.ExpectedMinScore is < 0 or > 100 || item.ExpectedMaxScore is < 0 or > 100
                        || item.ExpectedMinScore > item.ExpectedMaxScore)
                        return $"Khoảng điểm kỳ vọng của mẫu \"{item.Name}\" phải nằm trong 0–100 và min <= max.";
                }
            }
        }

        return null;
    }

    private static string? ValidateBands(IReadOnlyList<GradingBandConfig>? bands, string skillLabel)
    {
        if (bands is null || bands.Count is < 1 or > 15)
            return $"Cần cấu hình từ 1 đến 15 mức band cho {skillLabel}.";

        var uniqueCodes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var ordered = new List<GradingBandConfig>(bands.Count);
        foreach (var b in bands)
        {
            if (b is null || string.IsNullOrWhiteSpace(b.Code) || b.Code.Trim().Length > 40)
                return $"Mã band của {skillLabel} phải từ 1 đến 40 ký tự.";
            if (!uniqueCodes.Add(b.Code.Trim()))
                return $"Mã band của {skillLabel} bị trùng: \"{b.Code.Trim()}\".";
            if (string.IsNullOrWhiteSpace(b.Label) || b.Label.Trim().Length > 100)
                return $"Tên hiển thị band \"{b.Code.Trim()}\" của {skillLabel} phải từ 1 đến 100 ký tự.";
            if ((b.Descriptor?.Trim().Length ?? 0) > 500)
                return $"Mô tả band \"{b.Label.Trim()}\" của {skillLabel} tối đa 500 ký tự.";
            if (b.MinScore is < 0 or > 100 || b.MaxScore is < 0 or > 100 || b.MinScore > b.MaxScore)
                return $"Khoảng điểm band \"{b.Label.Trim()}\" của {skillLabel} phải nằm trong 0–100 và min <= max.";
            ordered.Add(b);
        }

        ordered.Sort((a, b) => a.MinScore.CompareTo(b.MinScore));
        for (var i = 1; i < ordered.Count; i++)
        {
            if (ordered[i].MinScore <= ordered[i - 1].MaxScore)
                return $"Khoảng điểm của band \"{ordered[i - 1].Label.Trim()}\" và \"{ordered[i].Label.Trim()}\" ({skillLabel}) bị chồng lấn.";
        }

        return null;
    }

    private static string? ValidateLearningPathCriteria(IReadOnlyList<LearningPathCriteriaSet>? criteriaSets)
    {
        if (criteriaSets is null || criteriaSets.Count > 40)
            return "Danh sách tiêu chí lộ trình phải có từ 0 đến 40 cặp cấp độ–mục tiêu.";

        static (string Family, int Rank) LevelInfo(string code) => code switch
        {
            "PRE_N5" => ("JLPT", 0),
            "N5" => ("JLPT", 1),
            "N4" => ("JLPT", 2),
            "N3" => ("JLPT", 3),
            "N2" => ("JLPT", 4),
            "10-KYU" => ("KANKEN", 1),
            "9-KYU" => ("KANKEN", 2),
            "8-KYU" => ("KANKEN", 3),
            "7-KYU" => ("KANKEN", 4),
            "6-KYU" => ("KANKEN", 5),
            "5-KYU" => ("KANKEN", 6),
            "LV1-3" => ("JSST", 1),
            "LV4-6" => ("JSST", 2),
            "LV7-8" => ("JSST", 3),
            "LV9-10" => ("JSST", 4),
            _ => ("", -1),
        };

        static bool ValidText(string? value, int maxLength, bool allowLineBreaks = false)
            => value is null || (value.Length <= maxLength && !value.Any(character =>
                char.IsControl(character) && !(allowLineBreaks && (character is '\r' or '\n' or '\t'))));

        static bool ValidTerms(IReadOnlyList<string>? terms)
        {
            if (terms is null || terms.Count > 12) return false;
            var unique = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            return terms.All(term => !string.IsNullOrWhiteSpace(term) && term.Length <= 120
                && !term.Any(char.IsControl) && unique.Add(term.Trim()));
        }

        static bool ValidGoalCriteria(IReadOnlyList<string>? goalCriteria)
        {
            if (goalCriteria is null || goalCriteria.Count is < 1 or > 12) return false;
            var unique = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            return goalCriteria.All(criterion => !string.IsNullOrWhiteSpace(criterion)
                && criterion.Trim().Length is >= 8 and <= 250
                && !criterion.Any(char.IsControl)
                && unique.Add(criterion.Trim()));
        }

        static bool ValidSectionSkillCriteria(IReadOnlyList<LearningPathSectionSkillCriteria>? rules)
        {
            if (rules is null || rules.Count > 60) return false;
            var unique = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var rule in rules)
            {
                if (rule is null) return false;
                var sectionCode = rule.CertificateSectionCode?.Trim() ?? string.Empty;
                var skillCode = rule.LanguageSkillCode?.Trim() ?? string.Empty;
                if (sectionCode.Length is < 1 or > 50 || skillCode.Length is < 1 or > 30
                    || sectionCode.Any(char.IsControl) || skillCode.Any(char.IsControl)
                    || !unique.Add($"{sectionCode}:{skillCode}"))
                    return false;
                if (rule.TargetPlacementScorePercent is < 1 or > 100)
                    return false;
                if (rule.GoalCriteria is null || rule.GoalCriteria.Count > 8)
                    return false;
                var criterionSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                if (rule.GoalCriteria.Any(criterion => string.IsNullOrWhiteSpace(criterion)
                    || criterion.Trim().Length is < 8 or > 250
                    || criterion.Any(char.IsControl)
                    || !criterionSet.Add(criterion.Trim())))
                    return false;
                if (!rule.TargetPlacementScorePercent.HasValue && rule.GoalCriteria.Count == 0)
                    return false;
            }
            return true;
        }

        var pairs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var criteria in criteriaSets)
        {
            if (criteria is null) return "Mỗi tiêu chí cần có cấp độ bắt đầu và cấp độ mục tiêu.";
            var starting = criteria.StartingLevelCode?.Trim().ToUpperInvariant() ?? string.Empty;
            var goal = criteria.GoalLevelCode?.Trim().ToUpperInvariant() ?? string.Empty;
            var startInfo = LevelInfo(starting);
            var goalInfo = LevelInfo(goal);
            var isFoundationStart = starting == "PRE_N5";
            if (string.IsNullOrEmpty(startInfo.Family) || string.IsNullOrEmpty(goalInfo.Family)
                || startInfo.Family != goalInfo.Family
                || goalInfo.Rank <= 0
                || (isFoundationStart && goal != "N5")
                || (!isFoundationStart && startInfo.Rank > goalInfo.Rank))
                return "Cấp độ bắt đầu và mục tiêu phải thuộc cùng chứng chỉ (JLPT N5–N2 / PRE_N5, Kanken 10-kyu–5-kyu hoặc JSST LV1-3–LV9-10) và mục tiêu không thấp hơn cấp độ bắt đầu.";
            if (!pairs.Add($"{starting}:{goal}"))
                return $"Cặp {starting} → {goal} chỉ được cấu hình một bộ tiêu chí.";

            var totalSkillWeight = (long)criteria.VocabularyWeightPercent + criteria.KanjiWeightPercent + criteria.GrammarWeightPercent
                + criteria.ReadingWeightPercent + criteria.ListeningWeightPercent
                + criteria.WritingWeightPercent + criteria.SpeakingWeightPercent;
            if (criteria.AdminSkillWeightInfluencePercent is < 0 or > 50)
                return $"Mức ảnh hưởng tỷ trọng Admin của cặp {starting} → {goal} phải nằm trong 0–50%.";
            if (!ValidGoalCriteria(criteria.GoalCriteria))
                return $"Cặp {starting} → {goal} cần có từ 1 đến 12 tiêu chí mục tiêu rõ ràng, mỗi tiêu chí dài 8–250 ký tự và không trùng nhau.";
            if (!ValidSectionSkillCriteria(criteria.SectionSkillCriteria))
                return $"Tiêu chí phần thi/kỹ năng của cặp {starting} → {goal} không hợp lệ. Kiểm tra mã section, mã kỹ năng, ngưỡng Placement 1–100% và tiêu chí riêng.";
            if (criteria.VocabularyWeightPercent is < 0 or > 100
                || criteria.KanjiWeightPercent is < 0 or > 100
                || criteria.GrammarWeightPercent is < 0 or > 100
                || criteria.ReadingWeightPercent is < 0 or > 100
                || criteria.ListeningWeightPercent is < 0 or > 100
                || criteria.WritingWeightPercent is < 0 or > 100
                || criteria.SpeakingWeightPercent is < 0 or > 100
                || totalSkillWeight != 100)
                return $"Tỷ trọng kỹ năng của cặp {starting} → {goal} phải nằm trong 0–100% và tổng bằng 100%.";
            if (!ValidText(criteria.GoalDescription, 500)
                || !ValidText(criteria.AdditionalInstructions, 1500, allowLineBreaks: true)
                || !ValidTerms(criteria.FocusTopics)
                || !ValidTerms(criteria.AvoidTopics))
                return $"Mô tả/chủ đề/hướng dẫn bổ sung của cặp {starting} → {goal} vượt giới hạn hoặc không hợp lệ.";
        }

        return null;
    }

    private async Task<string?> ValidateSectionSkillCriteriaReferencesAsync(
        IReadOnlyList<LearningPathCriteriaSet>? criteriaSets,
        CancellationToken cancellationToken)
    {
        var rules = criteriaSets?.Where(set => set is not null)
            .SelectMany(set => (set.SectionSkillCriteria ?? []).Select(rule => new
            {
                GoalLevelCode = set.GoalLevelCode.Trim().ToUpperInvariant(),
                SectionCode = rule.CertificateSectionCode.Trim().ToUpperInvariant(),
                SkillCode = rule.LanguageSkillCode.Trim().ToUpperInvariant(),
            }))
            .ToList() ?? [];
        if (rules.Count == 0) return null;

        var goalLevelCodes = rules.Select(rule => rule.GoalLevelCode).Distinct().ToArray();
        var sectionCodes = rules.Select(rule => rule.SectionCode).Distinct().ToArray();
        var skillCodes = rules.Select(rule => rule.SkillCode).Distinct().ToArray();
        var sections = await db.CertificateSections.AsNoTracking()
            .Where(section => !section.IsDeleted
                && sectionCodes.Contains(section.Code.ToUpper())
                && !section.CertificateLevel.IsDeleted
                && goalLevelCodes.Contains(section.CertificateLevel.Code.ToUpper())
                && !section.CertificateLevel.CertificateType.IsDeleted
                && section.CertificateLevel.CertificateType.IsActive)
            .Select(section => new
            {
                GoalLevelCode = section.CertificateLevel.Code.ToUpper(),
                SectionCode = section.Code.ToUpper(),
            })
            .ToListAsync(cancellationToken);
        var sectionKeys = sections.Select(section => $"{section.GoalLevelCode}:{section.SectionCode}")
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var skills = (await db.LanguageSkills.AsNoTracking()
                .Where(skill => !skill.IsDeleted && skill.Code != null && skillCodes.Contains(skill.Code.ToUpper()))
                .Select(skill => skill.Code!)
                .ToListAsync(cancellationToken))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var rule in rules)
        {
            if (!sectionKeys.Contains($"{rule.GoalLevelCode}:{rule.SectionCode}"))
                return $"Mã phần thi {rule.SectionCode} không tồn tại/đang lưu trữ hoặc không thuộc cấp độ {rule.GoalLevelCode}.";
            if (!skills.Contains(rule.SkillCode))
                return $"Mã kỹ năng {rule.SkillCode} không tồn tại hoặc đang lưu trữ.";
        }
        return null;
    }

    private static bool ValidUrl(string? value, string host, string path, bool prefix = false)
        => Uri.TryCreate(value, UriKind.Absolute, out var uri)
           && uri.Scheme == Uri.UriSchemeHttps && uri.Host.Equals(host, StringComparison.OrdinalIgnoreCase)
           && uri.Port == 443 && string.IsNullOrEmpty(uri.UserInfo)
           && string.IsNullOrEmpty(uri.Query) && string.IsNullOrEmpty(uri.Fragment)
           && (prefix ? uri.AbsolutePath.StartsWith(path, StringComparison.Ordinal)
               : uri.AbsolutePath.TrimEnd('/').Equals(path.TrimEnd('/'), StringComparison.Ordinal));
}

public sealed class AiRuntimeConfigurationStartupLoader(
    IServiceScopeFactory scopes, ILogger<AiRuntimeConfigurationStartupLoader> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            using var scope = scopes.CreateScope();
            await scope.ServiceProvider.GetRequiredService<AiRuntimeConfigurationService>()
                .EnsureDefaultLearningPathCriteriaSeededAsync(stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Normal shutdown during startup.
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not load AI runtime configuration at startup; keeping fallback settings");
        }
    }
}
