using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using RikiPath.Application.IClients;

namespace RikiPath.Infrastructure.Clients;

/// <summary>
/// Deterministic, non-model response used only by the isolated M4E2E environment.
/// Skill counts are read from the aggregate availability prompt and the result is
/// labeled as a test stub so it cannot be mistaken for real model output.
/// </summary>
public sealed class M4E2eAiLearningPathClient : IAiLearningPathClient
{
    private static readonly Regex DayCountPattern = new(
        @"(?:ĐÚNG|Lập đúng)\s+(?<days>\d+)\s+NGÀY",
        RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
    private static readonly Regex AvailableCountsPattern = new(
        @"\[SỐ LƯỢNG BÀI CÒN CÓ THỂ XẾP[^\]]*\]\s*(?<counts>\{[^\r\n]*\})",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public Task<string> GenerateLearningPathJsonAsync(
        int userId,
        string prompt,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var dayMatch = DayCountPattern.Match(prompt);
        if (!dayMatch.Success ||
            !int.TryParse(dayMatch.Groups["days"].Value, NumberStyles.None,
                CultureInfo.InvariantCulture, out var dayCount) ||
            dayCount <= 0)
        {
            throw new InvalidOperationException(
                "M4E2E AI stub requires the server's explicit plan-day count.");
        }

        var countsMatch = AvailableCountsPattern.Match(prompt);
        if (!countsMatch.Success)
            throw new InvalidOperationException("M4E2E AI stub requires aggregate lesson availability by skill.");

        using var countsDocument = JsonDocument.Parse(countsMatch.Groups["counts"].Value);
        var availableCounts = countsDocument.RootElement.EnumerateObject()
            .Where(property => property.Value.ValueKind == JsonValueKind.Number)
            .ToDictionary(property => property.Name, property => property.Value.GetInt32(), StringComparer.OrdinalIgnoreCase);
        var skills = new[] { "vocabulary", "kanji", "grammar", "reading", "listening" };
        var availableSkills = skills.Where(skill => availableCounts.GetValueOrDefault(skill) > 0).ToArray();
        if (availableSkills.Length == 0)
            throw new InvalidOperationException("M4E2E AI stub requires at least one available skill.");

        var schedules = Enumerable.Range(1, dayCount)
            .Select(day => new
            {
                day,
                title = $"Ngày ôn luyện {day}",
                focus = "Lịch mô phỏng để kiểm tra luồng tạo lộ trình.",
                lessonCounts = skills.ToDictionary(
                    skill => skill,
                    skill => skill == availableSkills[(day - 1) % availableSkills.Length] ? 1 : 0),
            });

        var response = new
        {
            summary = $"{RikiPath.Application.Common.LearningPathTestFixture.SummaryMarker} Lộ trình mô phỏng để kiểm tra hệ thống.",
            skillFeedback = skills.Select(skill => new
            { skillCode = skill, comment = "Kết quả mô phỏng, không phải nhận xét AI thật.", recommendation = "Dùng để kiểm tra luồng lộ trình." }),
            focusTopics = new[] { "Ôn luyện theo kỹ năng được đánh giá" },
            dailySchedules = schedules,
        };

        return Task.FromResult(JsonSerializer.Serialize(response));
    }
}
