using RikiPath.Domain.Entities;

namespace RikiPath.Application.Common;

/// <summary>
/// Session lifecycle is shown by the class workspace, calendar and meeting room.
/// Keep historical rows for audit, but exclude these notices from delivery and the center.
/// </summary>
public static class NotificationVisibilityPolicy
{
    public static bool IsSuppressed(string? type, string? title)
    {
        var eventType = type?.Trim();
        var heading = title?.Trim();
        return eventType is not null &&
                   (eventType.Equals("SessionStarted", StringComparison.OrdinalIgnoreCase)
                    || eventType.Equals("SessionCompleted", StringComparison.OrdinalIgnoreCase)
                    || eventType.Equals("NextSessionOpened", StringComparison.OrdinalIgnoreCase))
            || heading is not null &&
                   (heading.StartsWith("Buổi học đã bắt đầu", StringComparison.OrdinalIgnoreCase)
                    || heading.StartsWith("Buổi học đã hoàn thành", StringComparison.OrdinalIgnoreCase)
                    || heading.StartsWith("Buổi học tiếp theo đã mở", StringComparison.OrdinalIgnoreCase));
    }

    public static IQueryable<Notification> Visible(IQueryable<Notification> query)
        => query.Where(n => n.Type.Trim().ToLower() != "sessionstarted"
            && n.Type.Trim().ToLower() != "sessioncompleted"
            && n.Type.Trim().ToLower() != "nextsessionopened"
            && !n.Title.Trim().ToLower().StartsWith("buổi học đã bắt đầu")
            && !n.Title.Trim().ToLower().StartsWith("buổi học đã hoàn thành")
            && !n.Title.Trim().ToLower().StartsWith("buổi học tiếp theo đã mở"));
}
