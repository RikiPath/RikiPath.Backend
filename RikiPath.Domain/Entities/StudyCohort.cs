namespace RikiPath.Domain.Entities;

public static class CohortSkillFocuses
{
    public const string Jlpt = "JLPT";
    // Giữ nguyên giá trị lưu trong ràng buộc DB CK_StudyCohort_SkillFocus ('JLPT', 'Speaking', 'Writing', 'SpeakingWriting')
    // để không cần migration phá vỡ DB hiện tại, đồng thời hỗ trợ chuẩn hóa Kanken <-> Writing và JSST <-> Speaking.
    public const string Speaking = "Speaking";
    public const string Writing = "Writing";
    public const string SpeakingWriting = "SpeakingWriting";
    public const string Jsst = Speaking;
    public const string Kanken = Writing;

    public static string? Normalize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return Jlpt;
        return value.Trim().ToUpperInvariant() switch
        {
            "JLPT" or "GENERAL" => Jlpt,
            "JSST" or "SPEAKING" => Speaking,
            "KANKEN" or "WRITING" => Writing,
            "KANKENJSST" or "KANKEN_JSST" or "KANKEN&JSST" or "JSST_KANKEN"
                or "SPEAKINGWRITING" or "SPEAKING_WRITING" or "SPEAKING&WRITING" => SpeakingWriting,
            _ => null,
        };
    }

    public static IReadOnlyList<string> MatchAliases(string? value)
    {
        var normalized = Normalize(value);
        return normalized switch
        {
            Writing => ["writing", "kanken"],
            Speaking => ["speaking", "jsst"],
            SpeakingWriting => ["speakingwriting", "kankenjsst", "kanken_jsst", "speaking_writing"],
            Jlpt => ["jlpt", "general"],
            _ => string.IsNullOrWhiteSpace(value) ? [] : [value.Trim().ToLowerInvariant()],
        };
    }
}

// The timetable belongs to the class; StudyCourse remains each learner's paid enrollment.
public sealed class StudyCohort
{
    public int Id { get; set; }
    // Learners discover and enroll in the class itself; its level is display and matching data.
    public string Level { get; set; } = "";
    public string SkillFocus { get; set; } = CohortSkillFocuses.Jlpt;
    public string Name { get; set; } = "";
    public int MentorId { get; set; }
    public UserAccount Mentor { get; set; } = null!;
    public DateTime StartsAt { get; set; }
    public DateTime EndsAt { get; set; }
    public int Capacity { get; set; }
    public int? CapacitySnapshot { get; set; }
    public int? GroupPolicyId { get; set; }
    public MentorGroupPolicy? GroupPolicy { get; set; }
    public int? PolicyVersionSnapshot { get; set; }
    public int? SourceProposalId { get; set; }
    public MentorTeachingProposal? SourceProposal { get; set; }
    public int? PreparationMaterialPackId { get; set; }
    public PreparationMaterialPack? PreparationMaterialPack { get; set; }
    // Price snapshot chốt tại thời điểm phê duyệt/công bố lớp — không bị thay đổi khi bảng giá mới được ban hành.
    public decimal? TuitionPerSessionSnapshot { get; set; }
    public decimal? TotalTuitionSnapshot { get; set; }
    public int? TuitionPolicyVersionSnapshot { get; set; }
    public DateTime? TuitionSnapshotAtUtc { get; set; }
    public int CourseDurationWeeks { get; set; } = 1;
    public DateTime? EnrollmentOpensAtUtc { get; set; }
    public DateTime? EnrollmentClosesAtUtc { get; set; }
    public DateTime? EnrollmentClosedAtUtc { get; set; }
    public string? CancellationReason { get; set; }
    public DateTime? CancelledAtUtc { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public string Status { get; set; } = "Draft";
    public int Revision { get; set; } = 1;
    public List<StudyCohortSession> Sessions { get; set; } = [];
    public List<StudyCourse> Enrollments { get; set; } = [];
    public List<StudyCohortPreparationMaterial> PreparationMaterials { get; set; } = [];
}

public sealed class StudyCohortSession
{
    // Null means historical lifecycle is unknown; do not invent actual timestamps.
    public string? Status { get; set; } = "Scheduled";
    public DateTime? ActualStartedAtUtc { get; set; }
    public DateTime? ActualEndedAtUtc { get; set; }
    public string? RecordingKey { get; set; }
    public int? RecordingDurationSeconds { get; set; }
    public DateTime? RecordedAtUtc { get; set; }
    public bool HasRecording { get; set; }
    public string? MissingRecordingReason { get; set; }
    public int Id { get; set; }
    public int CohortId { get; set; }
    public StudyCohort Cohort { get; set; } = null!;
    public int Number { get; set; }
    public int AvailabilityId { get; set; }
    public MentorAvailability Availability { get; set; } = null!;
}
