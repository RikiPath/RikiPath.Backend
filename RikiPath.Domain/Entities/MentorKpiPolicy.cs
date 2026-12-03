namespace RikiPath.Domain.Entities;

/// <summary>
/// Chính sách chấm công &amp; KPI Giáo viên (độc lập với Chính sách lớp học). Mỗi phiên bản đã ban hành là bất biến và
/// có hiệu lực từ ngày đầu của một tháng dương lịch; tháng báo cáo dùng phiên bản mới nhất có hiệu lực tại tháng đó.
/// Không chứa lương, thưởng, phạt hay trọng số KPI.
/// </summary>
public sealed class MentorKpiPolicy
{
    // Baseline cho phiên bản khởi tạo — nơi duy nhất chứa giá trị mặc định.
    public const decimal DefaultMinimumPresencePercent = 80m;
    public const decimal DefaultTeachingCompletionTargetPercent = 90m;
    public const int DefaultHomeworkMinimumCount = 1;
    public const int DefaultHomeworkPerSessionCount = 2;
    public const decimal DefaultGradingCompletionTargetPercent = 90m;
    public const int DefaultResponseSlaHours = 24;
    public const decimal DefaultOnTimeResponseTargetPercent = 90m;
    public const decimal DefaultAverageRatingTarget = 4m;
    public const decimal DefaultPositiveReviewTargetPercent = 80m;

    /// <summary>Đánh giá tích cực = 4–5 sao (định nghĩa nghiệp vụ thống nhất, không phải tham số cấu hình).</summary>
    public const int PositiveRatingMinimum = 4;

    public int Id { get; set; }
    public int Version { get; set; }

    /// <summary>Ngày đầu tháng (giờ nghiệp vụ Việt Nam) bắt đầu có hiệu lực.</summary>
    public DateOnly EffectiveFromMonth { get; set; }

    // A — Chấm công giảng dạy
    public decimal MinimumPresencePercent { get; set; } = DefaultMinimumPresencePercent;
    public decimal TeachingCompletionTargetPercent { get; set; } = DefaultTeachingCompletionTargetPercent;

    // B — Giao bài & chấm bài
    public int HomeworkMinimumCount { get; set; } = DefaultHomeworkMinimumCount;
    public int HomeworkPerSessionCount { get; set; } = DefaultHomeworkPerSessionCount;
    public decimal GradingCompletionTargetPercent { get; set; } = DefaultGradingCompletionTargetPercent;

    // C — Tốc độ phản hồi
    public int ResponseSlaHours { get; set; } = DefaultResponseSlaHours;
    public decimal OnTimeResponseTargetPercent { get; set; } = DefaultOnTimeResponseTargetPercent;

    // D — Đánh giá học viên
    public decimal AverageRatingTarget { get; set; } = DefaultAverageRatingTarget;
    public decimal PositiveReviewTargetPercent { get; set; } = DefaultPositiveReviewTargetPercent;

    public string? Note { get; set; }
    public int? CreatedByAdminId { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public bool IsDeleted { get; set; }
    public DateTime? DeletedAtUtc { get; set; }
    public int? DeletedByAdminId { get; set; }

    [System.Text.Json.Serialization.JsonIgnore]
    public UserAccount? CreatedByAdmin { get; set; }
}

/// <summary>
/// Lịch sử đối soát chấm công của Quản trị viên cho một buổi học của lớp. Không sửa dữ liệu gốc (buổi học, điểm danh,
/// Meeting Room); bản ghi mới nhất của buổi là kết quả đối soát đang áp dụng.
/// </summary>
public sealed class MentorTimesheetAdjustment
{
    public const string StatusTaught = "Taught";
    public const string StatusAbsent = "Absent";

    public long Id { get; set; }
    public int CohortSessionId { get; set; }
    public StudyCohortSession CohortSession { get; set; } = null!;
    public int MentorId { get; set; }
    public string PreviousStatus { get; set; } = string.Empty;
    public string NewStatus { get; set; } = string.Empty;
    public int PreviousConfirmedMinutes { get; set; }
    public int NewConfirmedMinutes { get; set; }
    public string Reason { get; set; } = string.Empty;
    public string? Evidence { get; set; }
    public int AdminId { get; set; }
    public DateTime CreatedAtUtc { get; set; }
}
