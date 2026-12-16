namespace RikiPath.Domain;

/// <summary>
/// Chuẩn hóa các trạng thái vận hành của <see cref="Entities.StudyCohort"/>.
/// Khi chốt tuyển sinh và mở buổi đầu tiên, lớp chuyển từ <see cref="Published"/> sang <see cref="Teaching"/>;
/// cả hai trạng thái đều là lớp đang hoạt động thực tế.
/// </summary>
public static class StudyCohortStatuses
{
    public const string Draft = "Draft";
    public const string Published = "Published";
    public const string Teaching = "Teaching";
    public const string Completed = "Completed";
    public const string Cancelled = "Cancelled";

    /// <summary>Lớp đang hoạt động thực tế (đang tuyển sinh hoặc đang giảng dạy).</summary>
    public static bool IsActiveOperational(string? status) =>
        string.Equals(status, Published, StringComparison.OrdinalIgnoreCase)
        || string.Equals(status, Teaching, StringComparison.OrdinalIgnoreCase);

    /// <summary>Lớp chưa đóng, còn cho phép phân công hoặc thay đổi Giáo viên (Draft, Published, Teaching).</summary>
    public static bool IsOpenForAssignment(string? status) =>
        string.Equals(status, Draft, StringComparison.OrdinalIgnoreCase)
        || IsActiveOperational(status);
}
