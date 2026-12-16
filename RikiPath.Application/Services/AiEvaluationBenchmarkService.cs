using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RikiPath.Application.Exceptions;
using RikiPath.Application.IClients;
using RikiPath.Application.IServices;
using RikiPath.Application.Responses;
using RikiPath.Domain;
using RikiPath.Domain.Entities;
using RikiPath.Domain.Enums;

namespace RikiPath.Application.Services;

/// <summary>
/// Chạy bộ mẫu chuẩn (Golden Benchmark Suite) do Admin quản lý để đo lường định lượng độ chính xác
/// của AI (PassRate, MAE, GroundingRate) sau mỗi lần thay đổi model, prompt hoặc rubric.
/// </summary>
public sealed class AiEvaluationBenchmarkService(
    IAiEssayGradingClient aiClient,
    IOptions<AiRuntimeSettings> runtimeOptions,
    IUnitOfWork unitOfWork,
    ILogger<AiEvaluationBenchmarkService> logger) : IAiEvaluationBenchmarkService
{
    private static readonly ConcurrentDictionary<int, byte> ActiveRunsByAdmin = new();
    private static readonly ConcurrentDictionary<int, DateTime> LastCompletedRunByAdminUtc = new();
    private static readonly TimeSpan MinCooldown = TimeSpan.FromSeconds(30);

    public async Task<ApiResponse<AiBenchmarkReportResponse>> RunBenchmarkAsync(
        int adminId,
        EvaluateAiBenchmarkRequest? request,
        CancellationToken cancellationToken)
    {
        if (LastCompletedRunByAdminUtc.TryGetValue(adminId, out var lastRunUtc))
        {
            var elapsed = DateTime.UtcNow - lastRunUtc;
            if (elapsed < MinCooldown)
            {
                var waitSeconds = Math.Max(1, (int)Math.Ceiling((MinCooldown - elapsed).TotalSeconds));
                return ApiResponse<AiBenchmarkReportResponse>.Fail(
                    $"Vui lòng chờ {waitSeconds} giây trước khi chạy lại bộ kiểm định AI để kiểm soát chi phí API.",
                    HttpStatusCode.TooManyRequests,
                    "AI_BENCHMARK_COOLDOWN");
            }
        }

        if (!ActiveRunsByAdmin.TryAdd(adminId, 0))
        {
            return ApiResponse<AiBenchmarkReportResponse>.Fail(
                "Một phiên kiểm định AI đang chạy cho tài khoản này. Vui lòng chờ hoàn tất.",
                HttpStatusCode.TooManyRequests,
                "AI_BENCHMARK_IN_PROGRESS");
        }

        try
        {
            return await ExecuteBenchmarkCoreAsync(adminId, request, cancellationToken);
        }
        finally
        {
            LastCompletedRunByAdminUtc[adminId] = DateTime.UtcNow;
            ActiveRunsByAdmin.TryRemove(adminId, out _);
        }
    }

    private async Task<ApiResponse<AiBenchmarkReportResponse>> ExecuteBenchmarkCoreAsync(
        int adminId,
        EvaluateAiBenchmarkRequest? request,
        CancellationToken cancellationToken)
    {
        var runtime = runtimeOptions.Value ?? new AiRuntimeSettings();
        runtime.Prompts.EnsureDefaults();
        runtime.EvaluationGuardrails.EnsureDefaults();

        var guardrails = runtime.EvaluationGuardrails;
        var allCases = guardrails.BenchmarkCases ?? [];
        var selectedCases = request?.CaseIds is { Count: > 0 }
            ? allCases.Where(c => request.CaseIds.Contains(c.Id, StringComparer.OrdinalIgnoreCase)).ToList()
            : allCases.ToList();

        if (selectedCases.Count == 0)
        {
            return ApiResponse<AiBenchmarkReportResponse>.Fail(
                "Chưa có mẫu chuẩn nào trong bộ kiểm định AI. Vui lòng thêm ít nhất 1 mẫu chuẩn.",
                HttpStatusCode.BadRequest,
                "AI_BENCHMARK_EMPTY");
        }

        var systemPrompt = AiEvaluationVerificationHelper.BuildEffectiveEssaySystemPrompt(runtime.Prompts);
        var modelUsed = runtime.OpenAi.GradingModel;
        var crossCheckModel = string.IsNullOrWhiteSpace(guardrails.CrossCheckModel)
            ? modelUsed
            : guardrails.CrossCheckModel.Trim();

        var results = new List<AiBenchmarkCaseResultResponse>(selectedCases.Count);
        var maxAttempts = Math.Clamp(guardrails.MaxAiRetryAttempts, 1, 5);

        foreach (var item in selectedCases)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var sw = Stopwatch.StartNew();
            var userPrompt = AiEvaluationVerificationHelper.BuildGradingUserPrompt(
                item.SampleText, SubmissionType.Writing, item.LevelCode, item.Topic);

            AiEvaluationVerificationHelper.ParsedGradingVerification? verified = null;
            string? lastError = null;

            for (var attempt = 1; attempt <= maxAttempts; attempt++)
            {
                var currentPrompt = lastError is null
                    ? userPrompt
                    : $"{userPrompt}\n\n[LƯU Ý] Lần trả lời trước bị từ chối vì: {lastError}. Hãy sửa lại.";
                try
                {
                    var raw = AiEvaluationVerificationHelper.StripCodeFence(
                        await aiClient.GenerateGradingJsonAsync(
                            adminId, systemPrompt, currentPrompt, cancellationToken, modelOverride: null, bypassQuota: true, countRequest: false));
                    verified = AiEvaluationVerificationHelper.TryParseAndVerify(
                        raw, SubmissionType.Writing, item.SampleText, runtime.Prompts, guardrails, out lastError);
                    if (verified is not null) break;
                }
                catch (AiServiceException ex)
                {
                    lastError = ex.Message;
                    logger.LogWarning(ex, "AI benchmark call failed on case {CaseId}", item.Id);
                    break;
                }
            }

            if (verified is not null && guardrails.EnableEssayCrossCheck)
            {
                try
                {
                    var raw2 = AiEvaluationVerificationHelper.StripCodeFence(
                        await aiClient.GenerateGradingJsonAsync(
                            adminId, systemPrompt, userPrompt, cancellationToken, modelOverride: crossCheckModel, bypassQuota: true, countRequest: false));
                    var verified2 = AiEvaluationVerificationHelper.TryParseAndVerify(
                        raw2, SubmissionType.Writing, item.SampleText, runtime.Prompts, guardrails, out _);
                    if (verified2 is not null)
                        AiEvaluationVerificationHelper.ApplyCrossCheck(
                            verified.Result, verified2.Result, guardrails,
                            runtime.Prompts.WritingScoringBands, runtime.Prompts.WritingReferenceStandard);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogWarning(ex, "AI benchmark cross-check failed on case {CaseId}", item.Id);
                }
            }

            sw.Stop();

            if (verified is null || !verified.Result.OverallScore.HasValue)
            {
                results.Add(new AiBenchmarkCaseResultResponse(
                    item.Id, item.Name, item.LevelCode,
                    item.ExpectedMinScore, item.ExpectedMaxScore,
                    null, false, 100d,
                    [], item.ExpectedErrorKeywords ?? [],
                    false, 0, "Failed", "Low",
                    lastError is null ? [] : [lastError],
                    null, sw.ElapsedMilliseconds, false,
                    lastError ?? "AI không trả về kết quả chấm hợp lệ."));
                continue;
            }

            var actualScore = verified.Result.OverallScore.Value;
            var deviation = actualScore < item.ExpectedMinScore
                ? Math.Round(item.ExpectedMinScore - actualScore, 1)
                : actualScore > item.ExpectedMaxScore
                    ? Math.Round(actualScore - item.ExpectedMaxScore, 1)
                    : 0d;
            var withinRange = deviation <= guardrails.BenchmarkPassTolerancePoints;

            var searchableFeedback = string.Join(" ",
                (verified.Result.Corrections ?? []).SelectMany(c => new[] { c.Original, c.Suggestion, c.Reason })
                    .Concat(verified.Result.Improvements ?? [])
                    .Concat((verified.Result.Criteria ?? []).Select(c => c.Comment)));
            var normalizedFeedback = AiEvaluationVerificationHelper.NormalizeForGrounding(searchableFeedback);

            var expectedKeywords = (item.ExpectedErrorKeywords ?? [])
                .Where(k => !string.IsNullOrWhiteSpace(k))
                .Select(k => k.Trim())
                .ToList();
            var matched = new List<string>();
            var missing = new List<string>();
            foreach (var kw in expectedKeywords)
            {
                var normKw = AiEvaluationVerificationHelper.NormalizeForGrounding(kw);
                if (!string.IsNullOrEmpty(normKw) && normalizedFeedback.Contains(normKw, StringComparison.Ordinal))
                    matched.Add(kw);
                else
                    missing.Add(kw);
            }

            var grounded = verified.HallucinatedCorrectionsFiltered == 0;
            var keywordsPass = expectedKeywords.Count == 0 || missing.Count == 0;
            var crossCheckPass = !verified.Result.CrossCheckScoreDiff.HasValue
                || verified.Result.CrossCheckScoreDiff.Value <= guardrails.CrossCheckMaxDiffPoints;
            var passed = withinRange && keywordsPass && grounded && crossCheckPass;

            results.Add(new AiBenchmarkCaseResultResponse(
                item.Id,
                item.Name,
                item.LevelCode,
                item.ExpectedMinScore,
                item.ExpectedMaxScore,
                actualScore,
                withinRange,
                deviation,
                matched,
                missing,
                grounded,
                verified.HallucinatedCorrectionsFiltered,
                verified.Result.VerificationStatus ?? "Verified",
                verified.Result.ConfidenceLevel ?? "High",
                verified.Result.VerificationWarnings ?? [],
                verified.Result.CrossCheckScoreDiff,
                sw.ElapsedMilliseconds,
                passed,
                null));
        }

        var total = results.Count;
        var passedCount = results.Count(r => r.Passed);
        var passRate = total > 0 ? Math.Round(passedCount * 100d / total, 1) : 0d;
        var avgError = total > 0 ? Math.Round(results.Average(r => r.ScoreDeviation), 1) : 0d;
        var groundingRate = total > 0 ? Math.Round(results.Count(r => r.Grounded) * 100d / total, 1) : 0d;
        var verdict = passRate >= 80d && groundingRate >= 80d
            ? "Đạt chuẩn"
            : passRate >= 50d
                ? "Cần tinh chỉnh"
                : "Chưa đạt chuẩn";

        var report = new AiBenchmarkReportResponse(
            DateTime.UtcNow,
            modelUsed,
            guardrails.EnableEssayCrossCheck,
            guardrails.EnableEssayCrossCheck ? crossCheckModel : null,
            total,
            passedCount,
            passRate,
            avgError,
            groundingRate,
            verdict,
            results);

        try
        {
            await unitOfWork.AdminAuditLogs.AddAsync(new AdminAuditLog
            {
                ActorUserId = adminId,
                EntityType = "AiBenchmark",
                EntityId = 0,
                Action = "RunBenchmark",
                AfterJson = JsonSerializer.Serialize(new
                {
                    modelUsed,
                    crossCheckEnabled = guardrails.EnableEssayCrossCheck,
                    crossCheckModel = guardrails.EnableEssayCrossCheck ? crossCheckModel : null,
                    totalCases = total,
                    passedCount,
                    passRate,
                    averageScoreDeviation = avgError,
                    groundingRate,
                    verdict,
                    totalLatencyMs = results.Sum(r => r.LatencyMs),
                }),
                Reason = $"Admin chạy bộ kiểm định AI ({total} mẫu chuẩn, kết quả: {verdict}).",
                CreatedAtUtc = DateTime.UtcNow,
            }, cancellationToken);
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Could not persist AdminAuditLog for AI benchmark run by AdminId={AdminId}.", adminId);
        }

        return ApiResponse<AiBenchmarkReportResponse>.Success(report);
    }
}
