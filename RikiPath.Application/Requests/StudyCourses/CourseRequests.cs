namespace RikiPath.Application.Requests.StudyCourses;

public sealed record SaveCoursePlan(string Name, int CertificateLevelId, int DurationMonths, int SessionsPerWeek,
    int? SessionMinutes, int? TotalSessions, int? RetakeClaimDays, decimal Price, bool IsPublished, int Revision = 1,
    string SessionType = "Individual", int Capacity = 1, DateTime? TargetExamDate = null);
public sealed record PurchaseCourse(Guid IdempotencyKey, int CohortId, string? EntitlementReference = null);
public sealed record EnrollCohortRequest(Guid IdempotencyKey, string? EntitlementReference = null);
public sealed record CancelCohortEnrollmentRequest(string? Reason = null);
public sealed record ActivateCourse(int MentorId, DateTime StartsAt);
public sealed record ScheduleCourseSession(int Number, DateTime ScheduledAt, string? MeetingUrl);
public sealed record ConfirmCourseAttendance(string Status, string Note);
// Điểm danh theo buổi học của lớp: Mentor chỉ chọn Có mặt/Vắng mặt; "Chưa điểm danh" là trạng thái hệ thống.
public sealed record ClassAttendanceItem(int CourseId, string Status);
public sealed record SaveClassAttendance(IReadOnlyList<ClassAttendanceItem> Items);
public sealed record AssignCourseHomework(string Title, string Instructions, bool Required, DateTime DueAt);
public sealed record SubmitCourseHomework(string Content);
public sealed record GradeCourseHomework(bool Passed, string Feedback);
public sealed record ReviewCourseRetake(bool Approve, bool OfficialFailureVerified, string Response,
    bool OnTimeHomeworkEvidenceVerified = false, int? CohortId = null);
/// <summary>Mentor retake plan: structured fields (preferred) or the legacy free-text <see cref="SupportPlan"/>.</summary>
public sealed record SaveRetakeSupportPlan(
    string? SupportPlan = null,
    string? Goal = null,
    IReadOnlyList<string>? FocusSkills = null,
    string? Content = null,
    string? Materials = null,
    string? Timeline = null,
    string? Guidance = null);
public sealed record GrantCohortEntitlementRequest(int LearnerId, string SourceType = "AdminManualGrant",
    string? EntitlementReference = null, string? Note = null, DateTime? ExpiresAtUtc = null);
public sealed record RevokeCohortEntitlementRequest(string Reason);
public sealed record SaveStudyCohort(string Name, int MentorId, int Capacity,
    List<int> AvailabilityIds, bool Publish, int Revision = 1, int? SourceProposalId = null);
public sealed record AdminCohortSessionTime(DateTime StartsAtUtc, DateTime EndsAtUtc);
public sealed record InitCohortPreparationUploadRequest(string FileName, long SizeBytes);
public sealed record CreateAdminCohortRequest(string Name, string Level, int MentorId, int Capacity, decimal Price,
    int CourseDurationWeeks, IReadOnlyList<AdminCohortSessionTime> Sessions, Guid IdempotencyKey,
    DateTime? EnrollmentClosesAtUtc = null, IReadOnlyList<string>? PreparationDraftTokens = null,
    string? SkillFocus = null, int? PreparationMaterialPackId = null);
public sealed record AdminCohortMentorCandidatesRequest(string Level, IReadOnlyList<AdminCohortSessionTime> Sessions, int? CohortId = null);
public sealed record InviteCohortMentorRequest(int MentorId, string Reason, Guid IdempotencyKey,
    int ExpectedCohortRevision, int? FromSessionNumber = null);
public sealed record DeclineCohortInvitationRequest(string Reason);
public sealed record RequestCohortMentorChangeRequest(string Reason);
// Xem trước xung đột lịch dạy khi Admin chọn khung giờ cho lớp (chỉ tham khảo; lưu lớp vẫn kiểm tra lại).
public sealed record CohortSchedulePreviewRequest(int MentorId, List<int> AvailabilityIds, int? CohortId = null);
// Bộ lọc tìm lớp nhóm: Mentor, cấp độ JLPT, tần suất học (số buổi/tuần hoặc intensity cũ), thứ (0=Chủ nhật..6, giờ Việt Nam)
// và khung giờ bắt đầu buổi học (giờ Việt Nam).
public sealed record CohortDiscoveryFilter(int? MentorId = null, string? Level = null, string? Intensity = null,
    int? Weekday = null, TimeOnly? FromTime = null, TimeOnly? ToTime = null, int? SessionsPerWeek = null,
    string? SkillFocus = null);
public sealed record BookCourseSlot(int AvailabilityId);
public sealed record SaveCourseCertificate(
    string Name,
    string? Description,
    int? SortOrder,
    bool IsActive,
    bool AllowShift = false,
    int? ExpectedRevision = null,
    string? ExpectedOrderToken = null);

public sealed record SaveCourseLevel(
    int CertificateTypeId,
    string Code,
    string? Description,
    int? SortOrder,
    bool IsActive,
    bool AllowShift = false,
    int? ExpectedRevision = null,
    string? ExpectedOrderToken = null);

public sealed record ReorderCourseCatalogRequest(
    int TargetSortOrder,
    int? ExpectedRevision = null,
    string? ExpectedOrderToken = null);

public sealed record ReviewJlptExam(DateOnly ExamDate, string Location, bool Approve, string Note);

public sealed record RequestCourseChange(int SessionId, string Kind, string Reason);
/// <summary>Mentor chính/Admin yêu cầu dời toàn bộ lớp trống (Kind = "ShiftWeeks", ShiftWeeks 1..8) hoặc hủy lớp trống (Kind = "CancelEmptyCohort").</summary>
public sealed record CreateCohortScheduleRequest(string Kind, int? ShiftWeeks, string Reason, Guid IdempotencyKey);
public sealed record ApproveCohortScheduleRequest(string? Note = null, int? ExpectedRevision = null);
public sealed record RejectCohortScheduleRequest(string Reason, int? ExpectedRevision = null);
public sealed record ReplaceCohortMentorRequest(int MentorId, string Reason, Guid IdempotencyKey, int ExpectedCohortRevision, int? FromSessionNumber = null);
public sealed record CreateCohortMentorReviewRequest(int MentorId, int Rating, string? Comment = null);
public sealed record UpdateCohortMentorReviewRequest(int Rating, string? Comment = null);
public sealed record RespondCohortComplaintRequest(string Response, int? ExpectedRevision = null);
public sealed record DecideCohortComplaintRequest(string Status, string Decision, int? ExpectedRevision = null);
public sealed record ReviewCourseChange(bool Approve, string Response, int? NewAvailabilityId = null, bool RestoreSessionCredit = false, bool EntireClassConfirmed = false);
/// <summary>Mentor gửi yêu cầu xin dạy thay cho một buổi học cụ thể của lớp.</summary>
public sealed record RequestSessionSubstituteRequest(string Reason);
/// <summary>Admin phân công một Mentor đang trống lịch vào dạy thay cho một buổi học cụ thể.</summary>
public sealed record AssignSessionSubstituteRequest(int SubstituteMentorId, string? Note = null);
/// <summary>Admin từ chối yêu cầu xin dạy thay của một buổi học cụ thể.</summary>
public sealed record RejectSessionSubstituteRequest(string Reason);
