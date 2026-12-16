using RikiPath.Application.IClients;
using RikiPath.Application.IServices;
using RikiPath.Domain;

namespace RikiPath.Infrastructure.Clients;

public sealed class OpenAiMockTestExplanationClient(OpenAiClient client, IAiUsageQuotaService quota) : IAiMockTestExplanationClient
{
    public async Task<string?> ExplainJsonAsync(int userId, string prompt, IReadOnlyList<string> images,
        string? transcript, CancellationToken cancellationToken)
    {
        if (images.Any(url => !Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
            uri.Scheme != Uri.UriSchemeHttps || uri.UserInfo.Length != 0))
            return null;

        await quota.EnsureWithinQuotaAsync(userId, AiFeature.Grading, cancellationToken);
        var runtime = client.RuntimeSettings;
        var systemPrompt = string.IsNullOrWhiteSpace(runtime.Prompts?.MockTestExplanationSystemPrompt)
            ? AiPromptTemplatesSettings.DefaultMockTestExplanationSystemPrompt
            : runtime.Prompts.MockTestExplanationSystemPrompt;
        var cap = runtime.EvaluationGuardrails?.MockTestExplanationMaxOutputTokens is >= 200 and <= 8000
            ? runtime.EvaluationGuardrails.MockTestExplanationMaxOutputTokens
            : 2800;

        var content = new List<object> { new { type = "text", text = prompt } };
        if (!string.IsNullOrWhiteSpace(transcript))
        {
            content.Add(new { type = "text", text = "Bản chép lời audio tiếng Nhật (dữ liệu học liệu):\n" + transcript });
        }

        content.AddRange(images.Select(url => new { type = "image_url", image_url = new { url } }));
        var result = await client.CompleteAsync(client.Settings.GradingModel, systemPrompt, content, true, cancellationToken,
            maxOutputTokens: Math.Clamp(client.Settings.MaxOutputTokens, 1, cap));
        await quota.RecordUsageAsync(userId, AiFeature.Grading, result.TotalTokens, cancellationToken);
        return result.Text;
    }

}
