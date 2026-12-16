using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using RikiPath.Application.IServices;
using RikiPath.Application.IClients;
using RikiPath.Domain;
using RikiPath.Infrastructure.Clients;
using RikiPath.Infrastructure.Services;

namespace RikiPath.Infrastructure;

public static class OpenAiRegistration
{
    public static IServiceCollection AddOpenAiFeatures(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddSingleton<AiRuntimeConfigurationCache>();
        services.AddSingleton<IOptions<OpenAiSettings>>(sp => new AiLiveOptions<OpenAiSettings>(
            sp.GetRequiredService<AiRuntimeConfigurationCache>(), x => x.OpenAi));
        services.AddSingleton<IOptions<OpenRouterSettings>>(sp => new AiLiveOptions<OpenRouterSettings>(
            sp.GetRequiredService<AiRuntimeConfigurationCache>(), x => x.OpenRouter));
        services.AddSingleton<IOptions<GeminiSettings>>(sp => new AiLiveOptions<GeminiSettings>(
            sp.GetRequiredService<AiRuntimeConfigurationCache>(), x => x.Gemini));
        services.AddSingleton<IOptions<TranslationSettings>>(sp => new AiLiveOptions<TranslationSettings>(
            sp.GetRequiredService<AiRuntimeConfigurationCache>(), x => x.Translation));
        services.AddSingleton<IOptions<AiSettings>>(sp => new AiLiveOptions<AiSettings>(
            sp.GetRequiredService<AiRuntimeConfigurationCache>(), x => x.Ai));
        services.AddSingleton<IOptions<AiRuntimeSettings>>(sp => new AiLiveOptions<AiRuntimeSettings>(
            sp.GetRequiredService<AiRuntimeConfigurationCache>(), x => x));
        services.AddSingleton<IOptions<AiPromptTemplatesSettings>>(sp => new AiLiveOptions<AiPromptTemplatesSettings>(
            sp.GetRequiredService<AiRuntimeConfigurationCache>(), x => x.Prompts));
        services.AddSingleton<IOptions<AiEvaluationGuardrailsSettings>>(sp => new AiLiveOptions<AiEvaluationGuardrailsSettings>(
            sp.GetRequiredService<AiRuntimeConfigurationCache>(), x => x.EvaluationGuardrails));
        services.AddScoped<AiRuntimeConfigurationService>();
        services.AddScoped<IAdminAiConfigurationService>(sp => sp.GetRequiredService<AiRuntimeConfigurationService>());
        services.AddScoped<IAiEvaluationBenchmarkService, RikiPath.Application.Services.AiEvaluationBenchmarkService>();
        services.AddSingleton<ILearningPathCriteriaProvider, AiRuntimeLearningPathCriteriaProvider>();
        services.AddHostedService<AiRuntimeConfigurationStartupLoader>();
        services.AddHttpClient("translation-provider", http => http.Timeout = Timeout.InfiniteTimeSpan);
        services.AddHttpClient<OpenAiClient>(http => http.Timeout = Timeout.InfiniteTimeSpan);
        services.AddScoped<IAiLearningPathClient, OpenAiLearningPathClient>();
        services.AddScoped<IAiGradingClient, OpenAiGradingClient>();
        services.AddScoped<ISpeakingAudioFeedbackClient, OpenAiSpeakingAudioFeedbackClient>();
        services.AddScoped<IAiMockTestExplanationClient, OpenAiMockTestExplanationClient>();
        services.AddScoped<IAiContentAuthoringClient, OpenAiContentAuthoringClient>();
        services.AddScoped<IAiEssayGradingClient, OpenAiEssayGradingClient>();
        services.AddScoped<IAiContentReviewClient, OpenAiContentReviewClient>();
        services.AddScoped<IAiOcrClient, OpenAiOcrClient>();
        services.AddScoped<IAiTranslationClient, OpenAiTranslationClient>();
        services.AddScoped<ISpeechRecognitionClient, AwsAudioTranscriptionClient>();
        return services;
    }
}
