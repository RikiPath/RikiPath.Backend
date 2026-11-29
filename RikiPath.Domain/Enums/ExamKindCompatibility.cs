namespace RikiPath.Domain.Enums;

/// <summary>
/// Giữ mã số và tên của hai loại đề luyện tập cũ cho dữ liệu và các luồng đang sử dụng chúng,
/// trong khi ExamKind chỉ công khai FullMockTest và Placement.
/// </summary>
public static class ExamKindCompatibility
{
    public const int PracticeSetValue = 1;
    public const int MixedPracticeValue = 2;
    public const string PracticeSetName = "PracticeSet";
    public const string MixedPracticeName = "MixedPractice";

    public static ExamKind LegacyPracticeSet => (ExamKind)PracticeSetValue;
    public static ExamKind LegacyMixedPractice => (ExamKind)MixedPracticeValue;

    public static bool IsLegacyPractice(ExamKind kind) =>
        (int)kind is PracticeSetValue or MixedPracticeValue;

    public static bool IsLegacyPractice(string? kind) =>
        string.Equals(kind, PracticeSetName, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(kind, MixedPracticeName, StringComparison.OrdinalIgnoreCase) ||
        kind is "1" or "2";

    public static string ToName(ExamKind kind) => (int)kind switch
    {
        PracticeSetValue => PracticeSetName,
        MixedPracticeValue => MixedPracticeName,
        _ => kind.ToString(),
    };

    public static bool TryParse(string? value, out ExamKind kind)
    {
        if (string.Equals(value, PracticeSetName, StringComparison.OrdinalIgnoreCase))
        {
            kind = LegacyPracticeSet;
            return true;
        }

        if (string.Equals(value, MixedPracticeName, StringComparison.OrdinalIgnoreCase))
        {
            kind = LegacyMixedPractice;
            return true;
        }

        return Enum.TryParse(value, true, out kind) &&
            (kind is ExamKind.FullMockTest or ExamKind.Placement || IsLegacyPractice(kind));
    }
}
