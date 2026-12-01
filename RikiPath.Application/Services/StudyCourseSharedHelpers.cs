using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using RikiPath.Domain.Entities;

namespace RikiPath.Application.Services;

public sealed partial class StudyCourseService
{
    public const string CohortNotificationEvent = "CohortLearningNotification";
    private static readonly HashSet<string> AllowedEvidenceTypes = ["application/pdf", "image/png", "image/jpeg"];

    internal sealed record CohortOperationCheck(string Code, bool Passed, string Message, int Status);

    private void QueueNotifications(string eventKey, string aggregateType, string aggregateId,
        IEnumerable<(int UserId, string Title, string Message, string Type, string? LinkUrl)> items)
    {
        var list = items.Where(x => x.UserId > 0).DistinctBy(x => x.UserId).ToList();
        if (list.Count == 0) return;
        // Outbox ghi cùng giao dịch; dispatcher gửi sau khi commit và tự thử lại khi gửi lỗi.
        uow.AddMentorOutboxEvent(new MentorOutboxEvent
        {
            EventKey = eventKey,
            AggregateType = aggregateType,
            AggregateId = aggregateId,
            EventType = CohortNotificationEvent,
            EventVersion = 1,
            PayloadJson = JsonSerializer.Serialize(new
            {
                Notifications = list.Select(x => new { x.UserId, x.Title, x.Message, x.Type, x.LinkUrl }),
            }),
            CreatedAtUtc = DateTime.UtcNow,
            AvailableAtUtc = DateTime.UtcNow,
        });
    }

    private async Task<MentorGroupPolicy> CurrentPolicyAsync(CancellationToken ct)
    {
        if (groupPolicies is null)
            return new MentorGroupPolicy { Version = 0 };
        var effective = await groupPolicies.GetEffectiveAsync(DateTime.UtcNow, ct);
        Rule(effective is not null, "GROUP_POLICY_UNAVAILABLE",
            "Hệ thống chưa có chính sách lớp học nhóm đang có hiệu lực. Vui lòng liên hệ Quản trị viên.",
            HttpStatusCode.ServiceUnavailable);
        return effective!;
    }

    private IQueryable<StudyCohort> CohortWithSchedulingDetails => uow.StudyCohorts.Query()
        .Include(x => x.Plan).ThenInclude(x => x.CertificateLevel)
        .Include(x => x.Mentor)
        .Include(x => x.Sessions).ThenInclude(x => x.Availability).ThenInclude(x => x.GroupPolicy)
        .Include(x => x.Enrollments).AsSplitQuery();
}
