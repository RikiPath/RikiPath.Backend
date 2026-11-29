using RikiPath.Domain.Enums;

namespace RikiPath.Application.Services;

internal static class ContentBankKey
{
    internal static string From(ImportEntityType type, string rowKey, string payloadJson)
    {
        if (type != ImportEntityType.PracticeExercise) return rowKey;
        var levelId = ManualContentService.ReadListInfo(payloadJson)?.CertificateLevelId;
        return levelId.HasValue ? $"{rowKey[..Math.Min(rowKey.Length, 470)]} / level:{levelId.Value}" : rowKey;
    }
}
