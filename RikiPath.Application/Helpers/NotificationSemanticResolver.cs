using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using RikiPath.Application.Common;
using RikiPath.Application.Responses.Notifications;
using RikiPath.Domain.Entities;
using RikiPath.Domain.Enums;

namespace RikiPath.Application.Helpers;

/// <summary>
/// Centralizes semantic color classification (7 categories) and live business actionability
/// resolution against authoritative database state, completely independent of Notification.IsRead.
/// </summary>
public static partial class NotificationSemanticResolver
{
    public const string CategorySuccess = "success";
    public const string CategoryWarning = "warning";
    public const string CategoryChanges = "changes";
    public const string CategorySakura = "sakura";
    public const string CategoryInfo = "info";
    public const string CategoryDanger = "danger";
    public const string CategoryNeutral = "neutral";

    public const string ActionPending = "pending";
    public const string ActionResolved = "resolved";
    public const string ActionUnavailable = "unavailable";

    public sealed record SemanticResolution(
        string SemanticCategory,
        bool ActionRequired,
        string? ActionStatus,
        string? EntityType = null,
        int? EntityId = null,
        string? EntityStatus = null,
        string? EntityStatusLabel = null,
        bool? EntityExists = null,
        string? ResolvedTitle = null);

    private sealed class LiveEntitySnapshot
    {
        public Role? RecipientRole { get; set; }
        public Dictionary<int, bool> FeedbackPending { get; } = [];
        public Dictionary<int, string> ProposalStatuses { get; } = [];
        public HashSet<int> LinkedCohortProposalIds { get; } = [];
        public Dictionary<int, string> CohortStatuses { get; } = [];
        public Dictionary<int, (string Status, string PaymentStatus)> CourseStates { get; } = [];
        public Dictionary<int, MentorVerificationStatus> MentorVerifications { get; } = [];
        public Dictionary<int, (string Status, bool MentorResponded, bool IsPaymentCategory)> ComplaintStates { get; } = [];
        public Dictionary<int, string> TransferStatuses { get; } = [];
        public Dictionary<int, (string Status, string Kind)> CohortScheduleStatuses { get; } = [];
        public Dictionary<int, string> CohortMentorInvitationStatuses { get; } = [];
        public Dictionary<int, int> PendingCourseScheduleRequestsByCourse { get; } = [];
        public int PendingPaymentReviewsCount { get; set; }
        public int PendingContentApprovalsCount { get; set; }
        public int AuthorPendingReworkCount { get; set; }
        public int PendingSlotChangesCount { get; set; }
        public int DueSrsCardsCount { get; set; }
        public Dictionary<int, int> PendingLearnerHomeworkByCohort { get; } = [];
        public int PendingLearnerHomeworkTotal { get; set; }
        public Dictionary<int, (string Status, DateTime? DueAt)> LearnerHomeworkById { get; } = [];
        public Dictionary<Guid, (int Id, string Status, DateTime? DueAt)> LearnerHomeworkByGroupKey { get; } = [];
        public Dictionary<int, int> PendingMentorGradingByCohort { get; } = [];
        public int PendingMentorGradingTotal { get; set; }
    }

    public static readonly string[] ActionableCandidateTypes =
    [
        "MentorSchedule",
        "MentorVerification",
        "MentorVerificationResult",
        "CohortComplaint",
        "CohortComplaintInformationRequested",
        "CohortComplaintMentorRequested",
        "LearningFeedbackPending",
        "CohortTransfer",
        "CohortScheduleRequest",
        "CohortMentorInvitation",
        "CohortMentorChange",
        "CohortPaymentReconciliation",
        "CourseScheduleRequest",
        "PaymentReview",
        "CONTENT_APPROVAL_PENDING",
        "CONTENT_REJECTED_PARTIAL",
        "SrsReminder",
        "Homework",
        "MentorDispute",
    ];

    /// <summary>
    /// Fast type-level filter candidate check so ActionableCount can narrow SQL rows before batch enrichment.
    /// Returns true for notification types that can represent pending work items.
    /// </summary>
    public static bool CanTypeBeActionable(string? type)
    {
        if (string.IsNullOrWhiteSpace(type)) return false;
        var t = type.Trim();
        return ActionableCandidateTypes.Contains(t, StringComparer.OrdinalIgnoreCase);
    }

    public static SemanticResolution ClassifySingle(Notification notification)
    {
        var type = (notification.Type ?? string.Empty).Trim();
        var title = NotificationDisplayNormalizer.Normalize(notification.Title);
        var message = NotificationDisplayNormalizer.Normalize(notification.Message);
        var link = (notification.LinkUrl ?? string.Empty).Trim();
        var key = (notification.IdempotencyKey ?? string.Empty).Trim();

        return ResolveCore(type, title, message, link, key, snapshot: null);
    }

    public static async Task<List<NotificationResponse>> EnrichAsync(
        IUnitOfWork unitOfWork,
        int userId,
        IReadOnlyList<Notification> notifications,
        CancellationToken ct = default)
    {
        if (notifications.Count == 0)
            return [];

        var snapshot = await LoadLiveSnapshotAsync(unitOfWork, userId, notifications, ct);
        var results = new List<NotificationResponse>(notifications.Count);

        foreach (var n in notifications)
        {
            var title = NotificationDisplayNormalizer.Normalize(n.Title);
            var message = NotificationDisplayNormalizer.Normalize(n.Message);
            var resolved = ResolveCore(
                (n.Type ?? string.Empty).Trim(),
                title,
                message,
                (n.LinkUrl ?? string.Empty).Trim(),
                (n.IdempotencyKey ?? string.Empty).Trim(),
                snapshot);

            results.Add(new NotificationResponse
            {
                Id = n.Id,
                Title = resolved.ResolvedTitle ?? title,
                Message = message,
                Type = n.Type ?? string.Empty,
                LinkUrl = n.LinkUrl,
                IsRead = n.IsRead,
                CreatedAt = n.CreatedDate ?? DateTime.UtcNow,
                SemanticCategory = resolved.SemanticCategory,
                ActionRequired = resolved.ActionRequired,
                ActionStatus = resolved.ActionStatus,
                EntityType = resolved.EntityType,
                EntityId = resolved.EntityId,
                EntityStatus = resolved.EntityStatus,
                EntityStatusLabel = resolved.EntityStatusLabel,
                EntityExists = resolved.EntityExists,
            });
        }

        return results;
    }

    public static async Task<NotificationResponse> EnrichOneAsync(
        IUnitOfWork unitOfWork,
        Notification notification,
        CancellationToken ct = default)
    {
        var list = await EnrichAsync(unitOfWork, notification.UserId, [notification], ct);
        return list[0];
    }

    /// <summary>
    /// Filters enriched notifications down to currently pending actionable work items, deduplicating
    /// repeated historical notifications that point to the same underlying business entity or queue
    /// (keeping the newest notification first).
    /// </summary>
    public static List<NotificationResponse> FilterActiveActionable(IReadOnlyList<NotificationResponse> enriched)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var active = new List<NotificationResponse>();
        foreach (var item in enriched)
        {
            if (!item.ActionRequired)
                continue;

            var dedupeKey = !string.IsNullOrWhiteSpace(item.EntityType)
                ? $"{item.EntityType}:{(item.EntityId.HasValue ? item.EntityId.Value.ToString(CultureInfo.InvariantCulture) : "global")}"
                : $"notif:{item.Id}";

            if (seen.Add(dedupeKey))
                active.Add(item);
        }
        return active;
    }

    private static SemanticResolution ResolveCore(
        string type,
        string title,
        string message,
        string link,
        string idempotencyKey,
        LiveEntitySnapshot? snapshot)
    {
        var titleLower = title.ToLowerInvariant();
        var msgLower = message.ToLowerInvariant();
        var linkLower = link.ToLowerInvariant();
        var typeLower = type.ToLowerInvariant();
        var recipientRole = snapshot?.RecipientRole;

        // 1. SRS Reminder -> tracks live due SRS cards; completed reminders switch to green success (never amber).
        if (string.Equals(type, "SrsReminder", StringComparison.OrdinalIgnoreCase)
            || linkLower.StartsWith("/daily-srs", StringComparison.Ordinal))
        {
            var isPending = snapshot is null || snapshot.DueSrsCardsCount > 0;
            return new SemanticResolution(
                isPending ? CategoryWarning : CategorySuccess,
                isPending,
                isPending ? ActionPending : ActionResolved,
                EntityType: "SrsQueue",
                EntityStatus: isPending ? "Due" : "Completed",
                EntityStatusLabel: isPending ? "Đến hạn ôn tập" : "Đã hoàn thành",
                EntityExists: true);
        }

        // 2. Upcoming class / teaching schedule reminders -> Hồng Sakura (informational).
        if (typeLower is "sessionreminder" or "classreminder" or "teachingreminder" or "schedulereminder" or "coursesessionreminder"
            || idempotencyKey.Contains("session-reminder", StringComparison.OrdinalIgnoreCase)
            || titleLower.Contains("buổi học sắp diễn ra", StringComparison.Ordinal)
            || titleLower.Contains("lịch dạy sắp diễn ra", StringComparison.Ordinal)
            || titleLower.Contains("sắp bắt đầu buổi học", StringComparison.Ordinal))
        {
            return new SemanticResolution(CategorySakura, false, null);
        }

        // 3. Mentor teaching proposals & availability slot changes ("MentorSchedule")
        if (string.Equals(type, "MentorSchedule", StringComparison.OrdinalIgnoreCase))
        {
            var proposalId = ExtractQueryInt(link, "proposalId");
            if (linkLower.StartsWith("/admin/mentor-schedules", StringComparison.Ordinal)
                || (recipientRole == Role.Admin && proposalId.HasValue))
            {
                if (proposalId.HasValue && snapshot is not null)
                {
                    if (!snapshot.ProposalStatuses.TryGetValue(proposalId.Value, out var status))
                    {
                        return new SemanticResolution(
                            CategoryNeutral,
                            false,
                            ActionUnavailable,
                            EntityType: "TeachingProposal",
                            EntityId: proposalId.Value,
                            EntityStatus: "NotFound",
                            EntityStatusLabel: "Không còn khả dụng",
                            EntityExists: false);
                    }

                    return ResolveAdminProposalStatus(proposalId.Value, status);
                }

                // Fallback when no snapshot or missing proposalId: pending-review wording indicates actionable proposal.
                var looksPending = titleLower.Contains("chờ duyệt", StringComparison.Ordinal);
                return new SemanticResolution(
                    looksPending ? CategoryWarning : CategoryNeutral,
                    looksPending,
                    looksPending ? ActionPending : ActionResolved,
                    EntityType: "TeachingProposal",
                    EntityId: proposalId,
                    EntityStatus: looksPending ? MentorTeachingProposalStatus.PendingReview : "Resolved",
                    EntityStatusLabel: looksPending ? "Chờ duyệt" : "Đã xử lý",
                    EntityExists: true);
            }

            if (linkLower.StartsWith("/admin/mentor-requests", StringComparison.Ordinal))
            {
                var isPending = snapshot is null || snapshot.PendingSlotChangesCount > 0;
                return new SemanticResolution(
                    isPending ? CategoryWarning : CategoryNeutral,
                    isPending,
                    isPending ? ActionPending : ActionResolved,
                    EntityType: "SlotChangeRequest",
                    EntityStatus: isPending ? "Pending" : "Resolved",
                    EntityStatusLabel: isPending ? "Chờ duyệt" : "Đã xử lý",
                    EntityExists: true);
            }

            if (linkLower.StartsWith("/mentor-proposal-history", StringComparison.Ordinal)
                || linkLower.StartsWith("/mentor-shift-schedule", StringComparison.Ordinal)
                || (recipientRole == Role.Mentor && proposalId.HasValue))
            {
                if (titleLower.Contains("phê duyệt", StringComparison.Ordinal) || titleLower.Contains("được duyệt", StringComparison.Ordinal))
                {
                    if (proposalId.HasValue && snapshot is not null)
                    {
                        if (!snapshot.ProposalStatuses.TryGetValue(proposalId.Value, out var status))
                        {
                            return new SemanticResolution(
                                CategoryNeutral,
                                false,
                                ActionUnavailable,
                                EntityType: "TeachingProposal",
                                EntityId: proposalId.Value,
                                EntityStatus: "NotFound",
                                EntityStatusLabel: "Không còn khả dụng",
                                EntityExists: false);
                        }

                        return ResolveMentorApprovedProposalStatus(
                            proposalId.Value,
                            status,
                            snapshot.LinkedCohortProposalIds.Contains(proposalId.Value));
                    }

                    return new SemanticResolution(
                        CategorySuccess,
                        true,
                        ActionPending,
                        EntityType: proposalId.HasValue ? "TeachingProposal" : null,
                        EntityId: proposalId,
                        EntityStatus: MentorTeachingProposalStatus.Approved,
                        EntityStatusLabel: "Đã duyệt",
                        EntityExists: proposalId.HasValue ? true : null);
                }

                if (titleLower.Contains("chưa được chấp thuận", StringComparison.Ordinal) || titleLower.Contains("từ chối", StringComparison.Ordinal))
                {
                    return new SemanticResolution(
                        CategoryDanger,
                        false,
                        null,
                        EntityType: proposalId.HasValue ? "TeachingProposal" : null,
                        EntityId: proposalId,
                        EntityExists: proposalId.HasValue && snapshot is not null ? snapshot.ProposalStatuses.ContainsKey(proposalId.Value) : null);
                }

                if (titleLower.Contains("cần bổ sung", StringComparison.Ordinal) || titleLower.Contains("chỉnh sửa", StringComparison.Ordinal))
                {
                    if (proposalId.HasValue && snapshot is not null)
                    {
                        if (!snapshot.ProposalStatuses.TryGetValue(proposalId.Value, out var status))
                        {
                            return new SemanticResolution(
                                CategoryNeutral,
                                false,
                                ActionUnavailable,
                                EntityType: "TeachingProposal",
                                EntityId: proposalId.Value,
                                EntityStatus: "NotFound",
                                EntityStatusLabel: "Không còn khả dụng",
                                EntityExists: false);
                        }

                        return ResolveMentorChangesRequestedStatus(proposalId.Value, status);
                    }

                    return new SemanticResolution(
                        CategoryChanges,
                        true,
                        ActionPending,
                        EntityType: "TeachingProposal",
                        EntityId: proposalId,
                        EntityStatus: MentorTeachingProposalStatus.ChangesRequested,
                        EntityStatusLabel: "Cần bổ sung",
                        EntityExists: true);
                }
            }

            // Mentor shift / slot resolution
            if (titleLower.Contains("từ chối", StringComparison.Ordinal) || msgLower.Contains("từ chối", StringComparison.Ordinal))
                return new SemanticResolution(CategoryDanger, false, null);
            if (titleLower.Contains("phê duyệt", StringComparison.Ordinal) || titleLower.Contains("chấp thuận", StringComparison.Ordinal))
                return new SemanticResolution(CategorySuccess, false, null);
            return new SemanticResolution(CategoryInfo, false, null);
        }

        // Immutable event meaning, independent of the class's subsequent state.
        if (string.Equals(type, "SessionStarted", StringComparison.OrdinalIgnoreCase))
            return new SemanticResolution(CategoryWarning, false, null);
        if (string.Equals(type, "SessionCompleted", StringComparison.OrdinalIgnoreCase)
            || string.Equals(type, "CohortCompleted", StringComparison.OrdinalIgnoreCase))
            return new SemanticResolution(CategorySuccess, false, null);

        // 4. Cohort lifecycle updates ("CohortOpened" & "CohortLifecycle")
        if (string.Equals(type, "CohortOpened", StringComparison.OrdinalIgnoreCase)
            || titleLower.Contains("lớp học của bạn đã mở", StringComparison.Ordinal)
            || titleLower.Contains("lớp của bạn đã sẵn sàng", StringComparison.Ordinal))
        {
            return new SemanticResolution(CategorySakura, false, null);
        }

        if (string.Equals(type, "CohortLifecycle", StringComparison.OrdinalIgnoreCase))
        {
            if (titleLower.Contains("mở tuyển sinh", StringComparison.Ordinal))
            {
                var isAdminFyi = recipientRole == Role.Admin || linkLower.StartsWith("/admin/", StringComparison.Ordinal);
                return new SemanticResolution(isAdminFyi ? CategoryInfo : CategorySuccess, false, null);
            }

            if (titleLower.Contains("hoàn thành", StringComparison.Ordinal)
                || titleLower.Contains("hoàn tất", StringComparison.Ordinal))
            {
                return new SemanticResolution(CategorySuccess, false, null);
            }

            if (titleLower.Contains("hủy", StringComparison.Ordinal)
                || titleLower.Contains("thất bại", StringComparison.Ordinal))
            {
                return new SemanticResolution(CategoryDanger, false, null);
            }

            if (titleLower.Contains("sắp diễn ra", StringComparison.Ordinal))
                return new SemanticResolution(CategorySakura, false, null);

            return new SemanticResolution(CategoryInfo, false, null);
        }

        // 5. Enrollments & Refunds
        if (typeLower is "courseenrollment" or "cohortenrollment" or "enrollment" or "paymentsuccess" or "paymentrefund")
        {
            return new SemanticResolution(CategorySuccess, false, null);
        }

        // 6. Late / Disputed PaymentReview
        if (string.Equals(type, "PaymentReview", StringComparison.OrdinalIgnoreCase))
        {
            if (titleLower.Contains("từ chối", StringComparison.Ordinal) || titleLower.Contains("thất bại", StringComparison.Ordinal))
                return new SemanticResolution(CategoryDanger, false, null);
            if (titleLower.Contains("hoàn tất", StringComparison.Ordinal) || titleLower.Contains("xác nhận thanh toán", StringComparison.Ordinal))
                return new SemanticResolution(CategorySuccess, false, null);

            if (linkLower.StartsWith("/admin/payments", StringComparison.Ordinal)
                && recipientRole != Role.Learner)
            {
                var courseId = ExtractQueryInt(link, "id") ?? ExtractQueryInt(link, "courseId");
                if (courseId.HasValue && snapshot is not null)
                {
                    if (!snapshot.CourseStates.TryGetValue(courseId.Value, out var state))
                    {
                        return new SemanticResolution(
                            CategoryNeutral,
                            false,
                            ActionUnavailable,
                            EntityType: "PaymentReview",
                            EntityId: courseId.Value,
                            EntityStatus: "NotFound",
                            EntityStatusLabel: "Không còn khả dụng",
                            EntityExists: false);
                    }

                    if (string.Equals(state.Status, "PaymentReview", StringComparison.OrdinalIgnoreCase))
                    {
                        return new SemanticResolution(
                            CategoryWarning,
                            true,
                            ActionPending,
                            EntityType: "PaymentReview",
                            EntityId: courseId.Value,
                            EntityStatus: state.Status,
                            EntityStatusLabel: "Chờ đối soát",
                            EntityExists: true);
                    }

                    return new SemanticResolution(
                        CategoryNeutral,
                        false,
                        ActionResolved,
                        EntityType: "PaymentReview",
                        EntityId: courseId.Value,
                        EntityStatus: state.Status,
                        EntityStatusLabel: "Đã xử lý",
                        EntityExists: true);
                }

                var pendingGlobal = snapshot is null || snapshot.PendingPaymentReviewsCount > 0;
                return new SemanticResolution(
                    pendingGlobal ? CategoryWarning : CategoryNeutral,
                    pendingGlobal,
                    pendingGlobal ? ActionPending : ActionResolved,
                    EntityType: "PaymentReview",
                    EntityId: courseId,
                    EntityStatus: pendingGlobal ? "PaymentReview" : "Resolved",
                    EntityStatusLabel: pendingGlobal ? "Chờ đối soát" : "Đã xử lý",
                    EntityExists: true);
            }

            // Learner copy informing them Admin is reviewing
            return new SemanticResolution(CategoryInfo, false, null);
        }

        // 7. Mentor verification (Admin queue vs Mentor result)
        if (string.Equals(type, "MentorVerification", StringComparison.OrdinalIgnoreCase))
        {
            if (titleLower.Contains("đã được xét duyệt", StringComparison.Ordinal))
                return new SemanticResolution(CategoryInfo, false, null);

            var mentorId = ExtractQueryInt(link, "mentorId");
            if (mentorId.HasValue && snapshot is not null)
            {
                if (!snapshot.MentorVerifications.TryGetValue(mentorId.Value, out var vStatus))
                {
                    return new SemanticResolution(
                        CategoryNeutral,
                        false,
                        ActionUnavailable,
                        EntityType: "MentorVerification",
                        EntityId: mentorId.Value,
                        EntityStatus: "NotFound",
                        EntityStatusLabel: "Không còn khả dụng",
                        EntityExists: false);
                }

                if (vStatus == MentorVerificationStatus.Pending)
                {
                    return new SemanticResolution(
                        CategoryWarning, true, ActionPending,
                        "MentorVerification", mentorId.Value, vStatus.ToString(), "Chờ duyệt", true);
                }

                return new SemanticResolution(
                    CategoryNeutral, false, ActionResolved,
                    "MentorVerification", mentorId.Value, vStatus.ToString(), "Đã xử lý", true);
            }

            var looksPending = titleLower.Contains("chờ duyệt", StringComparison.Ordinal) || titleLower.Contains("xét duyệt", StringComparison.Ordinal);
            return new SemanticResolution(
                looksPending ? CategoryWarning : CategoryNeutral,
                looksPending,
                looksPending ? ActionPending : null,
                EntityType: "MentorVerification",
                EntityId: mentorId,
                EntityStatusLabel: looksPending ? "Chờ duyệt" : null);
        }

        if (string.Equals(type, "MentorVerificationResult", StringComparison.OrdinalIgnoreCase))
        {
            if (msgLower.Contains("đã được phê duyệt", StringComparison.Ordinal) || titleLower.Contains("phê duyệt", StringComparison.Ordinal))
                return new SemanticResolution(CategorySuccess, false, null);
            if (msgLower.Contains("chưa được chấp thuận", StringComparison.Ordinal) || msgLower.Contains("từ chối", StringComparison.Ordinal))
                return new SemanticResolution(CategoryDanger, false, null);
            if (msgLower.Contains("bổ sung", StringComparison.Ordinal) || titleLower.Contains("bổ sung", StringComparison.Ordinal))
            {
                if (snapshot is not null && snapshot.MentorVerifications.Count > 0)
                {
                    var current = snapshot.MentorVerifications.Values.First();
                    if (current == MentorVerificationStatus.ChangesRequested)
                    {
                        return new SemanticResolution(
                            CategoryChanges, true, ActionPending,
                            "MentorVerification", null, current.ToString(), "Cần bổ sung", true);
                    }

                    return new SemanticResolution(
                        CategoryNeutral, false, ActionResolved,
                        "MentorVerification", null, current.ToString(), "Đã xử lý", true);
                }

                return new SemanticResolution(CategoryChanges, true, ActionPending, "MentorVerification", null, "ChangesRequested", "Cần bổ sung", true);
            }
            return new SemanticResolution(CategoryInfo, false, null);
        }

        if (string.Equals(type, "LearningFeedbackPending", StringComparison.OrdinalIgnoreCase))
        {
            var id = ExtractQueryInt(link, "feedbackId");
            if (snapshot is null || !id.HasValue) return new SemanticResolution(CategoryInfo, false, null);
            var found = snapshot.FeedbackPending.TryGetValue(id.Value, out var pending);
            return new SemanticResolution(pending ? CategoryWarning : CategoryNeutral, found && pending,
                !found ? ActionUnavailable : pending ? ActionPending : ActionResolved,
                "LearningFeedback", id, found ? pending ? "AwaitingResponse" : "Responded" : "Unavailable", null, found);
        }
        // 8. Cohort Complaints & Decisions
        if (string.Equals(type, "CohortComplaint", StringComparison.OrdinalIgnoreCase)
            || string.Equals(type, "CohortComplaintInformationRequested", StringComparison.OrdinalIgnoreCase)
            || string.Equals(type, "CohortComplaintMentorRequested", StringComparison.OrdinalIgnoreCase))
        {
            var complaintId = ExtractQueryInt(link, "complaintId");
            var isAdminQueue = linkLower.StartsWith("/admin/", StringComparison.Ordinal) || recipientRole == Role.Admin;
            if (!isAdminQueue)
            {
                var isMentorRecipient = recipientRole == Role.Mentor
                    || linkLower.StartsWith("/mentor-", StringComparison.Ordinal)
                    || linkLower.StartsWith("/mentor/", StringComparison.Ordinal);
                if (isMentorRecipient && type == "CohortComplaintMentorRequested" && complaintId.HasValue && snapshot is not null)
                {
                    if (!snapshot.ComplaintStates.TryGetValue(complaintId.Value, out var state))
                    {
                        return new SemanticResolution(
                            CategoryNeutral, false, ActionUnavailable,
                            "Complaint", complaintId.Value, "NotFound", "Không còn khả dụng", false);
                    }

                    var awaitingMentor = !state.IsPaymentCategory
                        && !state.MentorResponded
                        && (string.Equals(state.Status, CohortComplaint.Open, StringComparison.Ordinal)
                            || string.Equals(state.Status, CohortComplaint.UnderReview, StringComparison.Ordinal)
                            || string.Equals(state.Status, CohortComplaint.NeedsInformation, StringComparison.Ordinal));
                    return awaitingMentor
                        ? new SemanticResolution(
                            CategoryWarning, true, ActionPending,
                            "Complaint", complaintId.Value, state.Status, "Chờ phản hồi", true)
                        : new SemanticResolution(
                            CategoryNeutral, false, ActionResolved,
                            "Complaint", complaintId.Value, state.Status, "Đã xử lý", true);
                }

                if (recipientRole == Role.Learner && type == "CohortComplaintInformationRequested" && complaintId.HasValue && snapshot is not null
                    && snapshot.ComplaintStates.TryGetValue(complaintId.Value, out var learnerState))
                    return new SemanticResolution(learnerState.Status == CohortComplaint.NeedsInformation ? CategoryWarning : CategoryInfo,
                        learnerState.Status == CohortComplaint.NeedsInformation,
                        learnerState.Status == CohortComplaint.NeedsInformation ? ActionPending : ActionResolved,
                        "Complaint", complaintId, learnerState.Status, null, true);
                return new SemanticResolution(CategoryInfo, false, null, "Complaint", complaintId);
            }

            if (complaintId.HasValue && snapshot is not null)
            {
                if (!snapshot.ComplaintStates.TryGetValue(complaintId.Value, out var state))
                {
                    return new SemanticResolution(
                        CategoryNeutral, false, ActionUnavailable,
                        "Complaint", complaintId.Value, "NotFound", "Không còn khả dụng", false);
                }

                return state.Status switch
                {
                    CohortComplaint.Open => new SemanticResolution(
                        CategoryWarning, true, ActionPending,
                        "Complaint", complaintId.Value, state.Status, "Chờ xử lý", true),
                    CohortComplaint.UnderReview => new SemanticResolution(
                        CategoryWarning, true, ActionPending,
                        "Complaint", complaintId.Value, state.Status, "Đang xem xét", true),
                    _ => new SemanticResolution(
                        CategoryNeutral, false, ActionResolved,
                        "Complaint", complaintId.Value, state.Status, "Đã xử lý", true),
                };
            }

            return new SemanticResolution(CategoryWarning, true, ActionPending, "Complaint", complaintId, CohortComplaint.Open, "Chờ xử lý", true);
        }

        if (string.Equals(type, "CohortComplaintDecision", StringComparison.OrdinalIgnoreCase))
        {
            if (titleLower.Contains("bác bỏ", StringComparison.Ordinal) || titleLower.Contains("từ chối", StringComparison.Ordinal))
                return new SemanticResolution(CategoryDanger, false, null);
            if (titleLower.Contains("hoàn học phí", StringComparison.Ordinal) || titleLower.Contains("chấp nhận", StringComparison.Ordinal))
                return new SemanticResolution(CategorySuccess, false, null);
            return new SemanticResolution(CategoryInfo, false, null);
        }

        // 9. Cohort Transfer & Roster
        if (string.Equals(type, "CohortTransfer", StringComparison.OrdinalIgnoreCase))
        {
            var transferId = ExtractQueryInt(link, "transferRequestId");
            if (linkLower.StartsWith("/admin/", StringComparison.Ordinal) && transferId.HasValue)
            {
                if (snapshot is not null)
                {
                    if (!snapshot.TransferStatuses.TryGetValue(transferId.Value, out var status))
                    {
                        return new SemanticResolution(
                            CategoryNeutral, false, ActionUnavailable,
                            "CohortTransfer", transferId.Value, "NotFound", "Không còn khả dụng", false);
                    }

                    return string.Equals(status, CohortTransferRequest.Pending, StringComparison.Ordinal)
                        ? new SemanticResolution(
                            CategoryWarning, true, ActionPending,
                            "CohortTransfer", transferId.Value, status, "Chờ duyệt", true)
                        : new SemanticResolution(
                            CategoryNeutral, false, ActionResolved,
                            "CohortTransfer", transferId.Value, status, "Đã xử lý", true);
                }

                return new SemanticResolution(CategoryWarning, true, ActionPending, "CohortTransfer", transferId.Value, CohortTransferRequest.Pending, "Chờ duyệt", true);
            }
            if (titleLower.Contains("từ chối", StringComparison.Ordinal) || msgLower.Contains("chưa được chấp thuận", StringComparison.Ordinal))
                return new SemanticResolution(CategoryDanger, false, null);
            if (titleLower.Contains("được chuyển", StringComparison.Ordinal) || titleLower.Contains("phê duyệt", StringComparison.Ordinal) || titleLower.Contains("thành công", StringComparison.Ordinal))
                return new SemanticResolution(CategorySuccess, false, null);
            return new SemanticResolution(CategoryInfo, false, null);
        }

        if (string.Equals(type, "CohortRoster", StringComparison.OrdinalIgnoreCase)
            || string.Equals(type, "CohortMentorReplaced", StringComparison.OrdinalIgnoreCase))
        {
            return new SemanticResolution(CategoryInfo, false, null);
        }

        if (string.Equals(type, "CohortMentorInvitation", StringComparison.OrdinalIgnoreCase)
            || string.Equals(type, "CohortMentorChange", StringComparison.OrdinalIgnoreCase))
        {
            var invitationId = ExtractQueryInt(link, "invitationId");
            var status = invitationId.HasValue && snapshot is not null
                ? snapshot.CohortMentorInvitationStatuses.GetValueOrDefault(invitationId.Value)
                : null;
            var actionable = recipientRole == Role.Mentor
                ? snapshot is null ? status is null or StudyCohortMentorInvitation.Pending : status == StudyCohortMentorInvitation.Pending
                : status is StudyCohortMentorInvitation.Declined or StudyCohortMentorInvitation.ChangeRequested
                    || (snapshot is null && (string.Equals(type, "CohortMentorChange", StringComparison.OrdinalIgnoreCase)
                        || titleLower.Contains("từ chối", StringComparison.Ordinal)));
            if (status is StudyCohortMentorInvitation.Accepted or StudyCohortMentorInvitation.Replaced
                or StudyCohortMentorInvitation.Cancelled)
                actionable = false;
            var exists = status is not null || snapshot is null;
            return new SemanticResolution(actionable ? CategoryWarning : CategoryInfo, actionable,
                actionable ? ActionPending : ActionResolved, "CohortMentorInvitation", invitationId,
                status, actionable ? "Chờ xử lý" : "Đã xử lý", exists);
        }

        // 10. Cohort Schedule Request & Payment Reconciliation
        if (string.Equals(type, "CohortScheduleRequest", StringComparison.OrdinalIgnoreCase))
        {
            if (titleLower.Contains("từ chối", StringComparison.Ordinal))
                return new SemanticResolution(CategoryDanger, false, null);
            if (titleLower.Contains("đã hủy", StringComparison.Ordinal) || titleLower.Contains("đã được hủy", StringComparison.Ordinal) || msgLower.Contains("bị hủy", StringComparison.Ordinal))
                return new SemanticResolution(recipientRole == Role.Admin ? CategoryInfo : CategoryDanger, false, null);
            if (titleLower.Contains("đã dời lịch", StringComparison.Ordinal))
                return new SemanticResolution(CategoryInfo, false, null);

            var reqId = ExtractQueryInt(link, "cohortScheduleRequestId");
            if (linkLower.StartsWith("/admin/", StringComparison.Ordinal) && reqId.HasValue)
            {
                if (snapshot is not null)
                {
                    if (!snapshot.CohortScheduleStatuses.TryGetValue(reqId.Value, out var reqState))
                    {
                        return new SemanticResolution(
                            CategoryNeutral, false, ActionUnavailable,
                            "CohortScheduleRequest", reqId.Value, "NotFound", "Không còn khả dụng", false);
                    }

                    return string.Equals(reqState.Status, CohortScheduleRequest.Pending, StringComparison.Ordinal)
                        ? new SemanticResolution(
                            CategoryWarning, true, ActionPending,
                            "CohortScheduleRequest", reqId.Value, reqState.Status, "Chờ duyệt", true)
                        : new SemanticResolution(
                            CategoryNeutral, false, ActionResolved,
                            "CohortScheduleRequest", reqId.Value, reqState.Status, "Đã xử lý", true);
                }

                return new SemanticResolution(CategoryWarning, true, ActionPending, "CohortScheduleRequest", reqId.Value, CohortScheduleRequest.Pending, "Chờ duyệt", true);
            }
            return new SemanticResolution(CategoryInfo, false, null);
        }

        if (string.Equals(type, "CohortPaymentReconciliation", StringComparison.OrdinalIgnoreCase))
        {
            var courseId = ExtractQueryInt(link, "id") ?? ExtractQueryInt(link, "courseId");
            if (courseId.HasValue && snapshot is not null)
            {
                if (!snapshot.CourseStates.TryGetValue(courseId.Value, out var state))
                {
                    return new SemanticResolution(
                        CategoryNeutral, false, ActionUnavailable,
                        "PaymentReview", courseId.Value, "NotFound", "Không còn khả dụng", false);
                }

                var isPending = string.Equals(state.Status, "PaymentReview", StringComparison.OrdinalIgnoreCase);
                return new SemanticResolution(
                    isPending ? CategoryChanges : CategoryNeutral,
                    isPending,
                    isPending ? ActionPending : ActionResolved,
                    "PaymentReview",
                    courseId.Value,
                    state.Status,
                    isPending ? "Cần đối soát" : "Đã xử lý",
                    true);
            }

            var pendingAny = snapshot is null || snapshot.PendingPaymentReviewsCount > 0;
            return new SemanticResolution(
                pendingAny ? CategoryChanges : CategoryNeutral,
                pendingAny,
                pendingAny ? ActionPending : ActionResolved,
                "PaymentReview",
                courseId,
                pendingAny ? "PaymentReview" : "Resolved",
                pendingAny ? "Cần đối soát" : "Đã xử lý",
                true);
        }

        if (string.Equals(type, "CourseScheduleRequest", StringComparison.OrdinalIgnoreCase))
        {
            if (linkLower.StartsWith("/admin/", StringComparison.Ordinal))
            {
                var courseId = ExtractQueryInt(link, "courseId") ?? ExtractTrailingInt(link);
                var isPending = snapshot is null || (courseId.HasValue
                    ? snapshot.PendingCourseScheduleRequestsByCourse.TryGetValue(courseId.Value, out var cnt) && cnt > 0
                    : snapshot.PendingCourseScheduleRequestsByCourse.Values.Sum() > 0);
                return new SemanticResolution(
                    isPending ? CategoryWarning : CategoryNeutral,
                    isPending,
                    isPending ? ActionPending : ActionResolved,
                    "CourseScheduleRequest",
                    courseId,
                    isPending ? "Pending" : "Resolved",
                    isPending ? "Chờ duyệt" : "Đã xử lý",
                    true);
            }
            if (titleLower.Contains("từ chối", StringComparison.Ordinal) || titleLower.Contains("hủy", StringComparison.Ordinal))
                return new SemanticResolution(CategoryDanger, false, null);
            return new SemanticResolution(CategoryInfo, false, null);
        }

        // 11. Content Approval Workflow
        if (string.Equals(type, "CONTENT_APPROVAL_PENDING", StringComparison.OrdinalIgnoreCase))
        {
            var isPending = snapshot is null || snapshot.PendingContentApprovalsCount > 0;
            return new SemanticResolution(
                isPending ? CategoryWarning : CategoryNeutral,
                isPending,
                isPending ? ActionPending : ActionResolved,
                EntityType: "ContentApproval",
                EntityStatus: isPending ? "PendingReview" : "Resolved",
                EntityStatusLabel: isPending ? "Chờ kiểm duyệt" : "Đã xử lý",
                EntityExists: true);
        }

        if (string.Equals(type, "CONTENT_APPROVED_ALL", StringComparison.OrdinalIgnoreCase))
        {
            return new SemanticResolution(CategorySuccess, false, null);
        }

        if (string.Equals(type, "CONTENT_REJECTED_PARTIAL", StringComparison.OrdinalIgnoreCase)
            || typeLower.Contains("content_rejected", StringComparison.Ordinal))
        {
            var isFullReject = msgLower.Contains("đã duyệt 0/", StringComparison.Ordinal);
            var hasPendingRework = snapshot is null || snapshot.AuthorPendingReworkCount > 0;
            if (!hasPendingRework)
            {
                return new SemanticResolution(
                    CategoryNeutral,
                    false,
                    ActionResolved,
                    EntityType: "ContentAuthorRework",
                    EntityStatus: "Resolved",
                    EntityStatusLabel: "Đã xử lý",
                    EntityExists: true);
            }

            return new SemanticResolution(
                isFullReject ? CategoryDanger : CategoryChanges,
                true,
                ActionPending,
                EntityType: "ContentAuthorRework",
                EntityStatus: isFullReject ? "Rejected" : "ChangesRequested",
                EntityStatusLabel: isFullReject ? "Bị từ chối" : "Cần chỉnh sửa",
                EntityExists: true);
        }

        // 12. Homework notifications (verify against live HomeworkAssignments instead of static keywords)
        if (string.Equals(type, "Homework", StringComparison.OrdinalIgnoreCase))
        {
            var cohortId = ExtractQueryInt(link, "cohortId");
            var assignmentId = ExtractQueryInt(link, "assignmentId");
            var assignmentGroupKey = ExtractQueryGuid(link, "assignmentGroupKey");
            if (snapshot is not null && (assignmentId.HasValue || assignmentGroupKey.HasValue))
            {
                var resolvedId = 0;
                var status = string.Empty;
                DateTime? dueAt = null;
                if (assignmentId.HasValue && snapshot.LearnerHomeworkById.TryGetValue(assignmentId.Value, out var byId))
                {
                    resolvedId = assignmentId.Value;
                    status = byId.Status;
                    dueAt = byId.DueAt;
                }
                else if (assignmentGroupKey.HasValue && snapshot.LearnerHomeworkByGroupKey.TryGetValue(assignmentGroupKey.Value, out var byGroup))
                {
                    resolvedId = byGroup.Id;
                    status = byGroup.Status;
                    dueAt = byGroup.DueAt;
                }
                if (resolvedId <= 0)
                    return new SemanticResolution(CategoryNeutral, false, ActionUnavailable, "Homework", assignmentId, EntityExists: false);

                var isOverdue = status == "Assigned" && dueAt.HasValue && dueAt.Value <= DateTime.UtcNow;
                var pending = status == "Assigned" && !isOverdue;
                var isAssignmentNotice = titleLower.Contains("bài tập mới", StringComparison.Ordinal);
                var isReminder = titleLower.Contains("đến hạn", StringComparison.Ordinal)
                    || titleLower.Contains("nhắc nộp", StringComparison.Ordinal)
                    || titleLower.Contains("chưa nộp", StringComparison.Ordinal);
                if (isAssignmentNotice || isReminder)
                    return new SemanticResolution(pending ? (isAssignmentNotice ? CategorySakura : CategoryWarning) : CategoryNeutral,
                        pending, pending ? ActionPending : ActionResolved, "Homework", resolvedId,
                        isOverdue ? "Overdue" : pending ? "Assigned" : status,
                        pending ? "Cần nộp bài" : isOverdue ? "Quá hạn" : "Đã xử lý", true);
                return new SemanticResolution(CategorySuccess, false, ActionResolved, "Homework", resolvedId,
                    status, "Đã có kết quả", true);
            }
            if (titleLower.Contains("chờ chấm", StringComparison.Ordinal))
            {
                var isPending = snapshot is null || (cohortId.HasValue
                    ? snapshot.PendingMentorGradingByCohort.TryGetValue(cohortId.Value, out var cnt) && cnt > 0
                    : snapshot.PendingMentorGradingTotal > 0);
                return new SemanticResolution(
                    isPending ? CategoryWarning : CategoryNeutral,
                    isPending,
                    isPending ? ActionPending : ActionResolved,
                    "Homework",
                    cohortId,
                    isPending ? "Submitted" : "Graded",
                    isPending ? "Chờ chấm điểm" : "Đã xử lý",
                    true);
            }

            if (titleLower.Contains("bài tập mới", StringComparison.Ordinal)
                || titleLower.Contains("đến hạn", StringComparison.Ordinal)
                || titleLower.Contains("nhắc nộp", StringComparison.Ordinal)
                || titleLower.Contains("chưa nộp", StringComparison.Ordinal))
            {
                var isPending = snapshot is null || (cohortId.HasValue
                    ? snapshot.PendingLearnerHomeworkByCohort.TryGetValue(cohortId.Value, out var cnt) && cnt > 0
                    : snapshot.PendingLearnerHomeworkTotal > 0);
                return new SemanticResolution(
                    isPending ? CategorySakura : CategoryNeutral,
                    isPending,
                    isPending ? ActionPending : ActionResolved,
                    "Homework",
                    cohortId,
                    isPending ? "Assigned" : "Completed",
                    isPending ? "Cần nộp bài" : "Đã hoàn thành",
                    true);
            }

            return new SemanticResolution(CategorySuccess, false, null);
        }

        // 13. 1-on-1 Mentor Booking & Disputes
        if (string.Equals(type, "MentorBooking", StringComparison.OrdinalIgnoreCase))
        {
            if (titleLower.Contains("hủy", StringComparison.Ordinal))
                return new SemanticResolution(CategoryDanger, false, null);
            if (titleLower.Contains("đổi", StringComparison.Ordinal) || titleLower.Contains("mở lại", StringComparison.Ordinal))
                return new SemanticResolution(CategoryInfo, false, null);
            if (titleLower.Contains("lịch tư vấn mới", StringComparison.Ordinal))
                return new SemanticResolution(CategorySakura, false, null);
            return new SemanticResolution(CategorySuccess, false, null);
        }

        if (string.Equals(type, "MentorDispute", StringComparison.OrdinalIgnoreCase))
        {
            if (titleLower.Contains("kết quả", StringComparison.Ordinal))
                return new SemanticResolution(CategoryInfo, false, null);
            return new SemanticResolution(CategoryInfo, false, null);
        }

        // 14. Learning Moments & Streak (informational / motivational, never enters Cần xử lý)
        if (typeLower.Contains("streakreminder", StringComparison.Ordinal))
            return new SemanticResolution(CategoryWarning, false, null);

        if (typeLower.Contains("streak", StringComparison.Ordinal) || typeLower.Contains("learningmoment", StringComparison.Ordinal))
            return new SemanticResolution(CategorySuccess, false, null);

        // 15. Security / Mandatory / General System Neutral fallback
        if (typeLower.Contains("security", StringComparison.Ordinal)
            || titleLower.Contains("bảo mật", StringComparison.Ordinal)
            || titleLower.Contains("cảnh báo nghiêm trọng", StringComparison.Ordinal))
        {
            return new SemanticResolution(CategoryDanger, false, null);
        }

        if (typeLower is "systemneutral" or "general" or "system")
            return new SemanticResolution(CategoryNeutral, false, null);

        return new SemanticResolution(CategoryInfo, false, null);
    }

    private static SemanticResolution ResolveAdminProposalStatus(int proposalId, string status)
    {
        if (string.Equals(status, MentorTeachingProposalStatus.PendingReview, StringComparison.Ordinal))
        {
            return new SemanticResolution(
                CategoryWarning,
                true,
                ActionPending,
                EntityType: "TeachingProposal",
                EntityId: proposalId,
                EntityStatus: status,
                EntityStatusLabel: "Chờ duyệt",
                EntityExists: true);
        }

        // Preserve Admin's historical approval-request text intact; mark the Admin task neutral/resolved.
        return new SemanticResolution(
            CategoryNeutral,
            false,
            ActionResolved,
            EntityType: "TeachingProposal",
            EntityId: proposalId,
            EntityStatus: status,
            EntityStatusLabel: "Đã xử lý",
            EntityExists: true);
    }

    private static SemanticResolution ResolveMentorApprovedProposalStatus(
        int proposalId,
        string status,
        bool hasLinkedCohort)
    {
        if (string.Equals(status, MentorTeachingProposalStatus.Approved, StringComparison.Ordinal) && !hasLinkedCohort)
        {
            return new SemanticResolution(
                CategorySuccess,
                true,
                ActionPending,
                EntityType: "TeachingProposal",
                EntityId: proposalId,
                EntityStatus: status,
                EntityStatusLabel: "Đã duyệt",
                EntityExists: true);
        }

        return new SemanticResolution(
            CategoryNeutral,
            false,
            ActionResolved,
            EntityType: "TeachingProposal",
            EntityId: proposalId,
            EntityStatus: status,
            EntityStatusLabel: "Đã xử lý",
            EntityExists: true);
    }

    private static SemanticResolution ResolveMentorChangesRequestedStatus(int proposalId, string status)
    {
        if (string.Equals(status, MentorTeachingProposalStatus.ChangesRequested, StringComparison.Ordinal))
        {
            return new SemanticResolution(
                CategoryChanges,
                true,
                ActionPending,
                EntityType: "TeachingProposal",
                EntityId: proposalId,
                EntityStatus: status,
                EntityStatusLabel: "Cần bổ sung",
                EntityExists: true);
        }

        return new SemanticResolution(
            CategoryNeutral,
            false,
            ActionResolved,
            EntityType: "TeachingProposal",
            EntityId: proposalId,
            EntityStatus: status,
            EntityStatusLabel: "Đã xử lý",
            EntityExists: true);
    }

    private static async Task<LiveEntitySnapshot> LoadLiveSnapshotAsync(
        IUnitOfWork unitOfWork,
        int userId,
        IReadOnlyList<Notification> notifications,
        CancellationToken ct)
    {
        var snapshot = new LiveEntitySnapshot();

        if (userId > 0)
        {
            snapshot.RecipientRole = await unitOfWork.UserAccounts.Query().AsNoTracking()
                .Where(u => u.Id == userId)
                .Select(u => (Role?)u.Role)
                .FirstOrDefaultAsync(ct);
        }

        var proposalIds = new HashSet<int>();
        var courseIds = new HashSet<int>();
        var mentorIds = new HashSet<int>();
        var complaintIds = new HashSet<int>();
        var feedbackIds = new HashSet<int>();
        var transferIds = new HashSet<int>();
        var cohortScheduleIds = new HashSet<int>();
        var cohortMentorInvitationIds = new HashSet<int>();
        var homeworkAssignmentIds = new HashSet<int>();
        var homeworkGroupKeys = new HashSet<Guid>();

        bool checkPendingContent = false;
        bool checkAuthorRework = false;
        bool checkPendingSlots = false;
        bool checkPendingPayments = false;
        bool checkDueSrs = false;
        bool checkAnyCourseScheduleReq = false;
        bool checkMentorChangesReqProfile = false;
        bool checkLearnerHomework = false;
        bool checkMentorGrading = false;

        foreach (var n in notifications)
        {
            var link = n.LinkUrl ?? string.Empty;
            var linkLower = link.ToLowerInvariant();
            var type = n.Type ?? string.Empty;
            var titleLower = (n.Title ?? string.Empty).ToLowerInvariant();

            TryAdd(proposalIds, ExtractQueryInt(link, "proposalId"));
            TryAdd(complaintIds, ExtractQueryInt(link, "complaintId"));
            if (type == "LearningFeedbackPending") TryAdd(feedbackIds, ExtractQueryInt(link, "feedbackId"));
            TryAdd(transferIds, ExtractQueryInt(link, "transferRequestId"));
            TryAdd(cohortScheduleIds, ExtractQueryInt(link, "cohortScheduleRequestId"));
            if (string.Equals(type, "CohortMentorInvitation", StringComparison.OrdinalIgnoreCase)
                || string.Equals(type, "CohortMentorChange", StringComparison.OrdinalIgnoreCase))
                TryAdd(cohortMentorInvitationIds, ExtractQueryInt(link, "invitationId"));
            TryAdd(mentorIds, ExtractQueryInt(link, "mentorId"));

            if (linkLower.StartsWith("/admin/payments", StringComparison.Ordinal)
                || string.Equals(type, "CohortPaymentReconciliation", StringComparison.OrdinalIgnoreCase))
            {
                var cid = ExtractQueryInt(link, "id") ?? ExtractQueryInt(link, "courseId");
                if (!TryAdd(courseIds, cid))
                    checkPendingPayments = true;
            }

            if (string.Equals(type, "CourseScheduleRequest", StringComparison.OrdinalIgnoreCase)
                && linkLower.StartsWith("/admin/", StringComparison.Ordinal))
            {
                var cid = ExtractQueryInt(link, "courseId") ?? ExtractTrailingInt(link);
                if (!TryAdd(courseIds, cid))
                    checkAnyCourseScheduleReq = true;
            }

            if (string.Equals(type, "CONTENT_APPROVAL_PENDING", StringComparison.OrdinalIgnoreCase))
                checkPendingContent = true;

            if ((string.Equals(type, "CONTENT_REJECTED_PARTIAL", StringComparison.OrdinalIgnoreCase)
                    || type.Contains("content_rejected", StringComparison.OrdinalIgnoreCase))
                && userId > 0)
            {
                checkAuthorRework = true;
            }

            if (string.Equals(type, "MentorSchedule", StringComparison.OrdinalIgnoreCase)
                && linkLower.StartsWith("/admin/mentor-requests", StringComparison.Ordinal))
            {
                checkPendingSlots = true;
            }

            if (string.Equals(type, "MentorVerificationResult", StringComparison.OrdinalIgnoreCase)
                && userId > 0)
            {
                checkMentorChangesReqProfile = true;
                mentorIds.Add(userId);
            }

            if ((string.Equals(type, "SrsReminder", StringComparison.OrdinalIgnoreCase)
                    || linkLower.StartsWith("/daily-srs", StringComparison.Ordinal))
                && userId > 0)
            {
                checkDueSrs = true;
            }

            if (string.Equals(type, "Homework", StringComparison.OrdinalIgnoreCase) && userId > 0)
            {
                TryAdd(homeworkAssignmentIds, ExtractQueryInt(link, "assignmentId"));
                if (ExtractQueryGuid(link, "assignmentGroupKey") is { } groupKey)
                    homeworkGroupKeys.Add(groupKey);
                if (titleLower.Contains("chờ chấm", StringComparison.Ordinal))
                    checkMentorGrading = true;
                else if (titleLower.Contains("bài tập mới", StringComparison.Ordinal)
                    || titleLower.Contains("đến hạn", StringComparison.Ordinal)
                    || titleLower.Contains("nhắc nộp", StringComparison.Ordinal)
                    || titleLower.Contains("chưa nộp", StringComparison.Ordinal))
                    checkLearnerHomework |= !ExtractQueryInt(link, "assignmentId").HasValue
                        && !ExtractQueryGuid(link, "assignmentGroupKey").HasValue;
            }
        }

        if (userId > 0 && (homeworkAssignmentIds.Count > 0 || homeworkGroupKeys.Count > 0))
        {
            var rows = await unitOfWork.HomeworkAssignments.Query().AsNoTracking()
                .Where(h => !h.IsDeleted && h.LearnerId == userId
                    && (homeworkAssignmentIds.Contains(h.Id)
                        || (h.CohortAssignmentGroupKey.HasValue && homeworkGroupKeys.Contains(h.CohortAssignmentGroupKey.Value))))
                .Select(h => new { h.Id, h.CohortAssignmentGroupKey, h.Status, h.DueAt })
                .ToListAsync(ct);
            foreach (var row in rows)
            {
                snapshot.LearnerHomeworkById[row.Id] = (row.Status, row.DueAt);
                if (row.CohortAssignmentGroupKey.HasValue)
                    snapshot.LearnerHomeworkByGroupKey[row.CohortAssignmentGroupKey.Value] = (row.Id, row.Status, row.DueAt);
            }
        }

        if (proposalIds.Count > 0)
        {
            var rows = await unitOfWork.MentorTeachingProposals.Query().AsNoTracking()
                .Where(p => proposalIds.Contains(p.Id))
                .Select(p => new { p.Id, p.Status })
                .ToListAsync(ct);
            foreach (var r in rows)
                snapshot.ProposalStatuses[r.Id] = r.Status;

            var linkedProposalIds = await unitOfWork.StudyCohorts.Query().AsNoTracking()
                .Where(c => c.SourceProposalId != null && proposalIds.Contains(c.SourceProposalId.Value))
                .Select(c => c.SourceProposalId!.Value)
                .Distinct()
                .ToListAsync(ct);
            foreach (var pid in linkedProposalIds)
                snapshot.LinkedCohortProposalIds.Add(pid);
        }

        if (courseIds.Count > 0)
        {
            var rows = await unitOfWork.StudyCourses.Query().AsNoTracking()
                .Where(c => courseIds.Contains(c.Id))
                .Select(c => new { c.Id, c.Status, c.PaymentStatus })
                .ToListAsync(ct);
            foreach (var r in rows)
                snapshot.CourseStates[r.Id] = (r.Status, r.PaymentStatus);

            var reqCounts = await unitOfWork.CourseScheduleRequests.Query().AsNoTracking()
                .Where(r => courseIds.Contains(r.CourseId) && r.Status == "Pending")
                .GroupBy(r => r.CourseId)
                .Select(g => new { CourseId = g.Key, Count = g.Count() })
                .ToListAsync(ct);
            foreach (var r in reqCounts)
                snapshot.PendingCourseScheduleRequestsByCourse[r.CourseId] = r.Count;
        }
        else if (checkAnyCourseScheduleReq)
        {
            snapshot.PendingCourseScheduleRequestsByCourse[0] = await unitOfWork.CourseScheduleRequests
                .Query().AsNoTracking()
                .CountAsync(r => r.Status == "Pending", ct);
        }

        if (checkPendingPayments)
        {
            snapshot.PendingPaymentReviewsCount = await unitOfWork.StudyCourses.Query().AsNoTracking()
                .CountAsync(c => c.Status == "PaymentReview", ct);
        }

        if (mentorIds.Count > 0 || checkMentorChangesReqProfile)
        {
            var rows = await unitOfWork.MentorProfiles.Query().AsNoTracking()
                .Where(m => mentorIds.Contains(m.MentorId))
                .Select(m => new { m.MentorId, m.VerificationStatus })
                .ToListAsync(ct);
            foreach (var r in rows)
                snapshot.MentorVerifications[r.MentorId] = r.VerificationStatus;
        }

        if (feedbackIds.Count > 0 && snapshot.RecipientRole == Role.Mentor)
        {
            var rows = await unitOfWork.CohortLearningFeedback.Query().AsNoTracking()
                .Where(f => feedbackIds.Contains(f.Id) && f.Course.Cohort != null && f.Course.Cohort.MentorId == userId)
                .Select(f => new { f.Id, Pending = f.Response == null }).ToListAsync(ct);
            foreach (var row in rows) snapshot.FeedbackPending[row.Id] = row.Pending;
        }
        if (complaintIds.Count > 0)
        {
            var rows = await unitOfWork.CohortComplaints.Query().AsNoTracking()
                .Where(c => complaintIds.Contains(c.Id) && (snapshot.RecipientRole == Role.Admin
                    || (snapshot.RecipientRole == Role.Learner && c.LearnerId == userId)
                    || (snapshot.RecipientRole == Role.Mentor && c.MentorId == userId && c.MentorAccessGrantedAtUtc != null
                        && c.Category != CohortComplaint.CategoryPaymentEnrollment && !c.RefundReviewRequested)))
                .Select(c => new
                {
                    c.Id,
                    c.Status,
                    MentorResponded = c.MentorRespondedAtUtc != null || c.MentorAccessGrantedAtUtc == null,
                    IsPaymentCategory = c.Category == CohortComplaint.CategoryPaymentEnrollment,
                })
                .ToListAsync(ct);
            foreach (var r in rows)
                snapshot.ComplaintStates[r.Id] = (r.Status, r.MentorResponded, r.IsPaymentCategory);
        }

        if (transferIds.Count > 0)
        {
            var rows = await unitOfWork.CohortTransferRequests.Query().AsNoTracking()
                .Where(t => transferIds.Contains(t.Id))
                .Select(t => new { t.Id, t.Status })
                .ToListAsync(ct);
            foreach (var r in rows)
                snapshot.TransferStatuses[r.Id] = r.Status;
        }

        if (cohortScheduleIds.Count > 0)
        {
            var rows = await unitOfWork.CohortScheduleRequests.Query().AsNoTracking()
                .Where(r => cohortScheduleIds.Contains(r.Id))
                .Select(r => new { r.Id, r.Status, r.Kind })
                .ToListAsync(ct);
            foreach (var r in rows)
                snapshot.CohortScheduleStatuses[r.Id] = (r.Status, r.Kind);
        }

        if (cohortMentorInvitationIds.Count > 0)
        {
            var rows = await unitOfWork.StudyCohortMentorInvitations.Query().AsNoTracking()
                .Where(x => cohortMentorInvitationIds.Contains(x.Id)
                    && (snapshot.RecipientRole == Role.Admin || x.MentorId == userId))
                .Select(x => new { x.Id, x.Status }).ToListAsync(ct);
            foreach (var row in rows)
                snapshot.CohortMentorInvitationStatuses[row.Id] = row.Status;
        }

        if (checkPendingContent)
        {
            var pendingReq = await unitOfWork.ContentApprovalRequests.Query().AsNoTracking()
                .CountAsync(c => !c.IsDeleted && c.Status == ContentApprovalStatus.PendingReview, ct);
            var pendingTemplates = await unitOfWork.SrsCardTemplates.Query().AsNoTracking()
                .CountAsync(t => !t.IsDeleted && t.Status == ContentStatus.PendingReview, ct);
            snapshot.PendingContentApprovalsCount = pendingReq + pendingTemplates;
        }

        if (checkAuthorRework && userId > 0)
        {
            var pendingReworkRequests = await unitOfWork.ContentApprovalRequests.Query().AsNoTracking()
                .CountAsync(r => !r.IsDeleted
                    && r.SubmittedByUserId == userId
                    && (r.Status == ContentApprovalStatus.Rejected || r.Status == ContentApprovalStatus.ChangesRequested), ct);
            var pendingReworkTemplates = await unitOfWork.SrsCardTemplates.Query().AsNoTracking()
                .CountAsync(t => !t.IsDeleted
                    && t.SubmittedByUserId == userId
                    && (t.Status == ContentStatus.Rejected || t.Status == ContentStatus.ChangesRequested), ct);
            snapshot.AuthorPendingReworkCount = pendingReworkRequests + pendingReworkTemplates;
        }

        if (checkPendingSlots)
        {
            snapshot.PendingSlotChangesCount = await unitOfWork.MentorAvailabilities.Query().AsNoTracking()
                .CountAsync(a => !a.IsDeleted && a.ChangeRequestedAt != null, ct);
        }

        if (checkDueSrs && userId > 0)
        {
            var nowUtc = DateTime.UtcNow;
            snapshot.DueSrsCardsCount = await unitOfWork.ReviewCards.Query().AsNoTracking()
                .CountAsync(c => !c.IsDeleted
                    && c.UserId == userId
                    && c.Status == SrsCardStatus.Active
                    && c.NextReviewDate <= nowUtc, ct);
        }

        if (checkLearnerHomework && userId > 0)
        {
            var nowUtc = DateTime.UtcNow;
            var rows = await unitOfWork.HomeworkAssignments.Query().AsNoTracking()
                .Where(h => !h.IsDeleted && h.LearnerId == userId && h.Status == "Assigned"
                    && (!h.DueAt.HasValue || h.DueAt.Value > nowUtc))
                .GroupBy(h => h.CohortId ?? 0)
                .Select(g => new { CohortId = g.Key, Count = g.Count() })
                .ToListAsync(ct);
            foreach (var r in rows)
            {
                if (r.CohortId > 0) snapshot.PendingLearnerHomeworkByCohort[r.CohortId] = r.Count;
                snapshot.PendingLearnerHomeworkTotal += r.Count;
            }
        }

        if (checkMentorGrading && userId > 0)
        {
            var rows = await unitOfWork.HomeworkAssignments.Query().AsNoTracking()
                .Where(h => !h.IsDeleted && h.MentorId == userId && h.Status == "Submitted")
                .GroupBy(h => h.CohortId ?? 0)
                .Select(g => new { CohortId = g.Key, Count = g.Count() })
                .ToListAsync(ct);
            foreach (var r in rows)
            {
                if (r.CohortId > 0) snapshot.PendingMentorGradingByCohort[r.CohortId] = r.Count;
                snapshot.PendingMentorGradingTotal += r.Count;
            }
        }

        return snapshot;
    }

    private static bool TryAdd(HashSet<int> set, int? value)
    {
        if (value is > 0)
        {
            set.Add(value.Value);
            return true;
        }
        return false;
    }

    private static int? ExtractQueryInt(string? url, string paramName)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        var qIndex = url.IndexOf('?', StringComparison.Ordinal);
        if (qIndex < 0 || qIndex >= url.Length - 1) return null;

        var query = url[(qIndex + 1)..];
        foreach (var pair in query.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var eqIndex = pair.IndexOf('=', StringComparison.Ordinal);
            if (eqIndex <= 0) continue;
            var key = pair[..eqIndex];
            if (!string.Equals(key, paramName, StringComparison.OrdinalIgnoreCase)) continue;
            var rawVal = Uri.UnescapeDataString(pair[(eqIndex + 1)..]);
            if (int.TryParse(rawVal, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) && parsed > 0)
                return parsed;
        }

        return null;
    }

    private static Guid? ExtractQueryGuid(string? url, string paramName)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        var qIndex = url.IndexOf('?', StringComparison.Ordinal);
        if (qIndex < 0 || qIndex >= url.Length - 1) return null;
        foreach (var pair in url[(qIndex + 1)..].Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var eqIndex = pair.IndexOf('=', StringComparison.Ordinal);
            if (eqIndex <= 0 || !string.Equals(pair[..eqIndex], paramName, StringComparison.OrdinalIgnoreCase)) continue;
            return Guid.TryParse(Uri.UnescapeDataString(pair[(eqIndex + 1)..]), out var value) ? value : null;
        }
        return null;
    }

    private static int? ExtractTrailingInt(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        var pathOnly = url.Split('?', 2)[0].TrimEnd('/');
        var match = TrailingIntRegex().Match(pathOnly);
        return match.Success && int.TryParse(match.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : null;
    }

    [GeneratedRegex(@"/(\d+)$", RegexOptions.CultureInvariant)]
    private static partial Regex TrailingIntRegex();
}
