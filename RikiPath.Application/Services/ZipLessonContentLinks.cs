using System.Text.Json;
using RikiPath.Domain.Enums;

namespace RikiPath.Application.Services;

internal static class ZipLessonContentLinks
{
    public static bool IsBankContent(ImportEntityType type) =>
        type is ImportEntityType.Vocabulary or ImportEntityType.Kanji or ImportEntityType.Grammar;

    public static bool IsLinkOnly(ImportEntityType type, IReadOnlyDictionary<string, string>? changes,
        string? payloadJson, int? targetId)
    {
        if (!IsBankContent(type) || targetId is not > 0 || changes is not { Count: 1 } ||
            !changes.ContainsKey("lessonTitle") || string.IsNullOrWhiteSpace(payloadJson)) return false;

        try
        {
            using var document = JsonDocument.Parse(payloadJson);
            return document.RootElement.TryGetProperty("LessonTitle", out var lessonTitle) &&
                lessonTitle.ValueKind == JsonValueKind.String &&
                !string.IsNullOrWhiteSpace(lessonTitle.GetString());
        }
        catch (JsonException) { return false; }
    }

    public static bool IsLinkOnly(ImportEntityType type, string? diffSummaryJson,
        string? payloadJson, int? targetId)
    {
        if (string.IsNullOrWhiteSpace(diffSummaryJson)) return false;
        try
        {
            var changes = JsonSerializer.Deserialize<Dictionary<string, string>>(diffSummaryJson);
            return IsLinkOnly(type, changes, payloadJson, targetId);
        }
        catch (JsonException) { return false; }
    }
}
