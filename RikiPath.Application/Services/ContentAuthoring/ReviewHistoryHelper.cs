using System.Text.Json;
using RikiPath.Application.DTOs.ContentAuthoring;
using RikiPath.Domain.Entities;
using RikiPath.Domain.Enums;

namespace RikiPath.Application.Services.ContentAuthoring;

internal static class ReviewHistoryHelper
{
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true
    };

    internal static List<ReviewHistoryEntryDto> Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        try { return JsonSerializer.Deserialize<List<ReviewHistoryEntryDto>>(json, JsonOpts) ?? []; }
        catch (JsonException) { return []; }
    }

    internal static void Append(
        ContentApprovalRequest request,
        string action,
        ContentApprovalStatus? fromStatus,
        ContentApprovalStatus toStatus,
        int actorUserId,
        string actorName,
        DateTime atUtc,
        string? note = null)
    {
        var entries = Parse(request.ReviewHistoryJson);
        entries.Add(new ReviewHistoryEntryDto
        {
            Action = action,
            FromStatus = fromStatus?.ToString(),
            ToStatus = toStatus.ToString(),
            ActorUserId = actorUserId,
            ActorName = string.IsNullOrWhiteSpace(actorName) ? $"User #{actorUserId}" : actorName.Trim(),
            AtUtc = atUtc,
            Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim(),
        });
        request.ReviewHistoryJson = JsonSerializer.Serialize(entries, JsonOpts);
    }

    /// <summary>
    /// Ensures a legacy review decision already stored on the request row is captured in
    /// ReviewHistoryJson before an author revision clears current ReviewNote/ReviewedAt columns.
    /// </summary>
    internal static void EnsurePreviousDecisionRecorded(ContentApprovalRequest request)
    {
        if (request.Status is not (ContentApprovalStatus.Rejected or ContentApprovalStatus.ChangesRequested or ContentApprovalStatus.Approved or ContentApprovalStatus.Unpublished))
            return;
        if (string.IsNullOrWhiteSpace(request.ReviewNote) && !request.ReviewedAt.HasValue)
            return;

        var entries = Parse(request.ReviewHistoryJson);
        var atUtc = request.ReviewedAt ?? request.ModifiedDate ?? request.SubmittedAt;
        var expectedAction = request.Status switch
        {
            ContentApprovalStatus.Approved => "Approved",
            ContentApprovalStatus.ChangesRequested => "ChangesRequested",
            ContentApprovalStatus.Unpublished => "Unpublished",
            _ => "Rejected",
        };
        var alreadyCaptured = entries.Any(e =>
            string.Equals(e.Action, expectedAction, StringComparison.OrdinalIgnoreCase) &&
            Math.Abs((e.AtUtc - atUtc).TotalSeconds) < 2);
        if (alreadyCaptured) return;

        entries.Add(new ReviewHistoryEntryDto
        {
            Action = expectedAction,
            FromStatus = ContentApprovalStatus.PendingReview.ToString(),
            ToStatus = request.Status.ToString(),
            ActorUserId = 0,
            ActorName = string.IsNullOrWhiteSpace(request.ReviewedByName) ? "Admin" : request.ReviewedByName.Trim(),
            AtUtc = atUtc,
            Note = string.IsNullOrWhiteSpace(request.ReviewNote) ? null : request.ReviewNote.Trim(),
        });
        request.ReviewHistoryJson = JsonSerializer.Serialize(entries, JsonOpts);
    }
}
