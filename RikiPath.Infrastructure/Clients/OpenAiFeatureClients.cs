using RikiPath.Application.IClients;
using RikiPath.Application.IServices;
using RikiPath.Domain;

namespace RikiPath.Infrastructure.Clients;

public sealed class OpenAiLearningPathClient(OpenAiClient client, IAiUsageQuotaService quota) : IAiLearningPathClient
{
    public async Task<string> GenerateLearningPathJsonAsync(int userId, string prompt, CancellationToken cancellationToken)
    {
        await quota.EnsureWithinQuotaAsync(userId, AiFeature.LearningPath, cancellationToken);
        var runtime = client.RuntimeSettings;
        var systemPrompt = string.IsNullOrWhiteSpace(runtime.Prompts?.LearningPathSystemPrompt)
            ? AiPromptTemplatesSettings.DefaultLearningPathSystemPrompt
            : runtime.Prompts.LearningPathSystemPrompt;
        var shortPathCap = runtime.EvaluationGuardrails?.ShortPathMaxOutputTokens is >= 500 and <= 100000
            ? runtime.EvaluationGuardrails.ShortPathMaxOutputTokens
            : 6000;
        var result = await client.CompleteAsync(client.Settings.LearningPathModel,
            systemPrompt, prompt, true, cancellationToken,
            reasoningEffort: SupportsReasoning(client.Settings.LearningPathModel) ? client.Settings.LearningPathReasoningEffort : null,
            maxOutputTokens: Math.Min(client.Settings.LearningPathMaxOutputTokens, shortPathCap));
        await quota.RecordUsageAsync(userId, AiFeature.LearningPath, result.TotalTokens, cancellationToken);
        return result.Text;
    }

    private static bool SupportsReasoning(string model) => model.StartsWith("gpt-5", StringComparison.OrdinalIgnoreCase)
        || model.StartsWith("gpt-6", StringComparison.OrdinalIgnoreCase) || model.StartsWith("o3", StringComparison.OrdinalIgnoreCase)
        || model.StartsWith("o4", StringComparison.OrdinalIgnoreCase);
}

public sealed class OpenAiGradingClient(OpenAiClient client, IAiUsageQuotaService quota) : IAiGradingClient
{
    public async Task<string> GradeSubmissionJsonAsync(int userId, string promptText, CancellationToken cancellationToken)
    {
        await quota.EnsureWithinQuotaAsync(userId, AiFeature.Grading, cancellationToken);
        var systemPrompt = string.IsNullOrWhiteSpace(client.RuntimeSettings.Prompts?.EssayGradingSystemPrompt)
            ? AiPromptTemplatesSettings.DefaultEssayGradingSystemPrompt
            : client.RuntimeSettings.Prompts.EssayGradingSystemPrompt;
        var result = await client.CompleteAsync(client.Settings.GradingModel,
            systemPrompt + "\nChỉ trả JSON object hợp lệ đúng schema được yêu cầu.",
            promptText, true, cancellationToken);
        await quota.RecordUsageAsync(userId, AiFeature.Grading, result.TotalTokens, cancellationToken);
        return result.Text;
    }
}

public sealed class OpenAiContentAuthoringClient(OpenAiClient client) : IAiContentAuthoringClient
{
    public async Task<string> GenerateContentJsonAsync(int userId, string systemPrompt, string userPrompt, CancellationToken cancellationToken)
        => (await client.CompleteAsync(client.Settings.ContentModel, systemPrompt + "\nChỉ trả JSON object hợp lệ.", userPrompt, true, cancellationToken)).Text;
}

public sealed class OpenAiEssayGradingClient(OpenAiClient client, IAiUsageQuotaService quota) : IAiEssayGradingClient
{
    public async Task<string> GenerateGradingJsonAsync(int userId, string systemPrompt, string userPrompt, CancellationToken cancellationToken)
        => await GenerateGradingJsonAsync(userId, systemPrompt, userPrompt, cancellationToken, null, bypassQuota: false);

    public async Task<string> GenerateGradingJsonAsync(int userId, string systemPrompt, string userPrompt,
        CancellationToken cancellationToken, int maxOutputTokens)
    {
        await quota.EnsureWithinQuotaAsync(userId, AiFeature.Grading, cancellationToken);
        var result = await client.CompleteAsync(client.Settings.GradingModel,
            systemPrompt + "\nChỉ trả JSON object hợp lệ.", userPrompt, true,
            cancellationToken, maxOutputTokens: Math.Clamp(maxOutputTokens, 1, 8000));
        await quota.RecordUsageAsync(userId, AiFeature.Grading, result.TotalTokens, cancellationToken);
        return result.Text;
    }

    public async Task<string> GenerateGradingJsonAsync(
        int userId,
        string systemPrompt,
        string userPrompt,
        CancellationToken cancellationToken,
        string? modelOverride,
        bool bypassQuota = false,
        bool countRequest = true)
    {
        if (!bypassQuota)
            await quota.EnsureWithinQuotaAsync(userId, AiFeature.Grading, cancellationToken);

        var targetModel = string.IsNullOrWhiteSpace(modelOverride)
            ? client.Settings.GradingModel
            : modelOverride.Trim();
        var result = await client.CompleteAsync(targetModel,
            systemPrompt + "\nChỉ trả JSON object hợp lệ.", userPrompt, true, cancellationToken);

        // Luôn ghi nhận token tiêu thụ thực tế (kể cả retry/cross-check/benchmark); chỉ tăng RequestCount khi countRequest = true.
        await quota.RecordUsageAsync(userId, AiFeature.Grading, result.TotalTokens, cancellationToken,
            countRequest: !bypassQuota && countRequest);

        return result.Text;
    }
}

public sealed class OpenAiContentReviewClient(OpenAiClient client) : IAiContentReviewClient
{
    public async Task<string> ReviewContentJsonAsync(int userId, string prompt, CancellationToken cancellationToken)
    {
        var systemPrompt = string.IsNullOrWhiteSpace(client.RuntimeSettings.Prompts?.ContentReviewSystemPrompt)
            ? AiPromptTemplatesSettings.DefaultContentReviewSystemPrompt
            : client.RuntimeSettings.Prompts.ContentReviewSystemPrompt;
        return (await client.CompleteAsync(client.Settings.ReviewModel, systemPrompt, prompt, true, cancellationToken)).Text;
    }
}

// Retain the existing application interface so essay upload callers stay compatible.
public sealed class OpenAiOcrClient(OpenAiClient client) : IAiOcrClient
{
    public async Task<string?> ScanHandwritingAsync(string prompt, string base64Image, string mimeType, CancellationToken cancellationToken = default)
    {
        if (mimeType is not ("image/png" or "image/jpeg" or "image/webp" or "image/gif"))
            throw new ArgumentException("Ảnh OCR phải là PNG, JPEG, WEBP hoặc GIF.", nameof(mimeType));
        var systemPrompt = string.IsNullOrWhiteSpace(client.RuntimeSettings.Prompts?.OcrHandwritingSystemPrompt)
            ? AiPromptTemplatesSettings.DefaultOcrHandwritingSystemPrompt
            : client.RuntimeSettings.Prompts.OcrHandwritingSystemPrompt;
        return (await client.CompleteAsync(client.Settings.OcrModel,
            systemPrompt,
            new object[]
            {
                new { type = "text", text = prompt },
                new { type = "image_url", image_url = new { url = $"data:{mimeType};base64,{base64Image}" } }
            }, false, cancellationToken)).Text;
    }
}
