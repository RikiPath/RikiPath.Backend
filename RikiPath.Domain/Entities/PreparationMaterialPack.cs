namespace RikiPath.Domain.Entities;

/// <summary>Bộ tài liệu ZIP do Admin tạo và quản lý, liên kết trực tiếp với lớp học (StudyCohort).</summary>
public sealed class PreparationMaterialPack
{
    public int Id { get; set; }
    public string Title { get; set; } = string.Empty;
    public string? Description { get; set; }
    /// <summary>Mã cấp độ (VD: N5, N4, N3, N2) hoặc "ALL" cho tài liệu dùng chung.</summary>
    public string Level { get; set; } = "ALL";
    /// <summary>Trọng tâm kỹ năng (JLPT, Speaking, Writing, SpeakingWriting hoặc tên chủ đề tùy chỉnh).</summary>
    public string SkillFocus { get; set; } = CohortSkillFocuses.Jlpt;
    public Guid FileKey { get; set; } = Guid.NewGuid();
    public string ObjectPath { get; set; } = string.Empty;
    public string FileName { get; set; } = string.Empty;
    public long SizeBytes { get; set; }
    public bool IsDefaultForTrack { get; set; }
    public List<StudyCohort> Cohorts { get; set; } = [];
}
