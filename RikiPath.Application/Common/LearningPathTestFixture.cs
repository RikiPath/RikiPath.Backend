namespace RikiPath.Application.Common;

/// <summary>
/// Marks learning paths written by the deterministic M4E2E test stub (no AI model involved).
/// Such rows are only valid in a disposable test database; the API flags them so they are never
/// presented to a learner as a real AI recommendation.
/// </summary>
public static class LearningPathTestFixture
{
    public const string SummaryMarker = "[M4E2E TEST STUB — NOT REAL AI OUTPUT]";

    public static bool IsTestFixture(string? summary)
        => summary?.StartsWith(SummaryMarker, StringComparison.Ordinal) == true;
}
