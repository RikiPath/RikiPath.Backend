using System.Text.Json.Serialization;

namespace RikiPath.Domain;

public sealed class AiRuntimeSettings
{
    [JsonPropertyName("OpenAI")]
    public OpenAiSettings OpenAi { get; set; } = new();
    public OpenRouterSettings OpenRouter { get; set; } = new();
    public GeminiSettings Gemini { get; set; } = new();
    public TranslationSettings Translation { get; set; } = new();
    public AiSettings Ai { get; set; } = new();
    public List<LearningPathCriteriaSet> LearningPathCriteria { get; set; } = [];
    public AiPromptTemplatesSettings Prompts { get; set; } = AiPromptTemplatesSettings.CreateDefaults();
    public AiEvaluationGuardrailsSettings EvaluationGuardrails { get; set; } = AiEvaluationGuardrailsSettings.CreateDefaults();
}
