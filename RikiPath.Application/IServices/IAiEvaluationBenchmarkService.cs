using RikiPath.Application.Responses;

namespace RikiPath.Application.IServices;

public sealed record EvaluateAiBenchmarkRequest(IReadOnlyList<string>? CaseIds = null);

public sealed record AiBenchmarkCaseResultResponse(
    string CaseId,
    string Name,
    string LevelCode,
    double ExpectedMinScore,
    double ExpectedMaxScore,
    double? ActualScore,
    bool ScoreWithinRange,
    double ScoreDeviation,
    List<string> MatchedKeywords,
    List<string> MissingKeywords,
    bool Grounded,
    int HallucinatedCorrectionsFiltered,
    string VerificationStatus,
    string ConfidenceLevel,
    List<string> VerificationWarnings,
    double? CrossCheckScoreDiff,
    long LatencyMs,
    bool Passed,
    string? ErrorMessage);

public sealed record AiBenchmarkReportResponse(
    DateTime EvaluatedAtUtc,
    string ModelUsed,
    bool CrossCheckEnabled,
    string? CrossCheckModel,
    int TotalCases,
    int PassedCases,
    double PassRatePercent,
    double AverageAbsoluteScoreError,
    double GroundingPassRatePercent,
    string SummaryVerdict,
    List<AiBenchmarkCaseResultResponse> Results);

public interface IAiEvaluationBenchmarkService
{
    Task<ApiResponse<AiBenchmarkReportResponse>> RunBenchmarkAsync(
        int adminId,
        EvaluateAiBenchmarkRequest? request,
        CancellationToken cancellationToken);
}
