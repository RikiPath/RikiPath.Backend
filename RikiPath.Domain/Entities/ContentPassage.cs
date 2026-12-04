using System.Text.Json.Serialization;

namespace RikiPath.Domain.Entities
{
    /// <summary>Đoạn đọc (Reading Passage) hoặc nhóm nghe hiểu (Listening Stimulus Group) dùng chung cho nhiều câu hỏi.</summary>
    public class ContentPassage : Base
    {
        public int Id { get; set; }
        public Guid PassageIdentity { get; set; } = Guid.NewGuid();
        public string PassageCode { get; set; } = string.Empty;

        public string Title { get; set; } = string.Empty;
        public string? PassageText { get; set; }
        public string? Instructions { get; set; }
        public string? ListeningSection { get; set; }

        public string? AudioUrl { get; set; }
        [JsonIgnore]
        public string? AudioTranscript { get; set; }
        public string? ImageUrl { get; set; }
        public int SortOrder { get; set; }
        public string? PlaybackPolicyJson { get; set; }

        public string? SourceReference { get; set; }
        public string? AiProvenanceJson { get; set; }
        public string ContentFingerprint { get; set; } = string.Empty;

        // Nhóm đoạn đọc/nghe thuộc một section của mock test.
        // Nullable để các passage dùng ngoài mock test (nội dung học, AI, import cũ)
        // vẫn giữ nguyên hành vi hiện tại.
        public int? MockTestSectionId { get; set; }
        public MockTestSection? MockTestSection { get; set; }

        public int? PracticeExerciseId { get; set; }
        public PracticeExercise? PracticeExercise { get; set; }

        public int Version { get; set; } = 1;
        public int? ParentPassageId { get; set; }
        public bool IsArchivedVersion { get; set; }

        public List<MockQuestion>? Questions { get; set; }
        public List<PracticeQuestion>? PracticeQuestions { get; set; }
    }
}
