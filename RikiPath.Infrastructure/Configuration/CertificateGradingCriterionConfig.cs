using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using RikiPath.Domain.Entities;

namespace RikiPath.Infrastructure.Configuration;

public sealed class CertificateGradingCriterionConfig : IEntityTypeConfiguration<CertificateGradingCriterion>
{
    private static readonly DateTime SeedDate = new(2026, 12, 25, 0, 0, 0, DateTimeKind.Utc);

    public void Configure(EntityTypeBuilder<CertificateGradingCriterion> builder)
    {
        builder.ToTable("CertificateGradingCriteria");
        builder.HasKey(x => x.Id);

        builder.Property(x => x.Code).IsRequired().HasMaxLength(60);
        builder.Property(x => x.Name).IsRequired().HasMaxLength(200);
        builder.Property(x => x.Description).HasMaxLength(1000);
        builder.Property(x => x.EvaluationSource).IsRequired().HasMaxLength(30);
        builder.Property(x => x.IsRequired).HasDefaultValue(true);
        builder.Property(x => x.SortOrder).HasDefaultValue(1);

        builder.HasOne(x => x.Rubric)
            .WithMany(r => r.Criteria)
            .HasForeignKey(x => x.RubricId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne(x => x.CertificateSection)
            .WithMany()
            .HasForeignKey(x => x.CertificateSectionId)
            .OnDelete(DeleteBehavior.SetNull);

        builder.HasIndex(x => new { x.RubricId, x.Code }).IsUnique().HasFilter("\"IsDeleted\" = false");

        var seed = new List<CertificateGradingCriterion>
        {
            // ==================== JLPT N5 MOCK TEST (Rubric 1) ====================
            NewObj(1, 1, null, "KNOWLEDGE_READING", "Kiến thức ngôn ngữ & Đọc hiểu", "Gộp điểm Từ vựng, Kanji, Ngữ pháp và Đọc hiểu theo chuẩn JLPT N5.", 120, 38, 1),
            NewObj(2, 1, 3, "LISTENING", "Nghe hiểu", "Phần thi Nghe hiểu JLPT N5.", 60, 19, 2),

            // ==================== JLPT N4 MOCK TEST (Rubric 2) ====================
            NewObj(3, 2, null, "KNOWLEDGE_READING", "Kiến thức ngôn ngữ & Đọc hiểu", "Gộp điểm Từ vựng, Kanji, Ngữ pháp và Đọc hiểu theo chuẩn JLPT N4.", 120, 38, 1),
            NewObj(4, 2, 7, "LISTENING", "Nghe hiểu", "Phần thi Nghe hiểu JLPT N4.", 60, 19, 2),

            // ==================== JLPT N3 MOCK TEST (Rubric 3) ====================
            NewObj(5, 3, null, "LANGUAGE_KNOWLEDGE", "Kiến thức ngôn ngữ", "Gộp Từ vựng, Kanji và Ngữ pháp JLPT N3.", 60, 19, 1),
            NewObj(6, 3, 10, "READING", "Đọc hiểu", "Phần thi Đọc hiểu JLPT N3.", 60, 19, 2),
            NewObj(7, 3, 11, "LISTENING", "Nghe hiểu", "Phần thi Nghe hiểu JLPT N3.", 60, 19, 3),

            // ==================== JLPT N2 MOCK TEST (Rubric 4) ====================
            NewObj(8, 4, null, "LANGUAGE_KNOWLEDGE", "Kiến thức ngôn ngữ", "Gộp Từ vựng, Kanji và Ngữ pháp JLPT N2.", 60, 19, 1),
            NewObj(9, 4, 14, "READING", "Đọc hiểu", "Phần thi Đọc hiểu JLPT N2.", 60, 19, 2),
            NewObj(10, 4, 15, "LISTENING", "Nghe hiểu", "Phần thi Nghe hiểu JLPT N2.", 60, 19, 3),

            // ==================== JSST PRACTICE SPEAKING (Rubric 5 — tổng 100%) ====================
            NewAi(11, 5, "JSST_TASK", "Hoàn thành nhiệm vụ & nội dung", "Trả lời đúng trọng tâm chủ đề/tình huống giao tiếp theo chuẩn JSST; nội dung rõ ràng, mạch lạc và đủ thông tin.", 10, 25, CertificateGradingCriterion.SourceTranscript, 1),
            NewAi(12, 5, "JSST_GRAMMAR", "Ngữ pháp & độ chính xác", "Sử dụng đúng trợ từ, chia động từ/tính từ, thể lịch sự/thông thường và cấu trúc câu phù hợp ngữ cảnh nói.", 10, 20, CertificateGradingCriterion.SourceTranscript, 2),
            NewAi(13, 5, "JSST_VOCAB", "Từ vựng & cách diễn đạt tự nhiên", "Chọn từ vựng chính xác, phong phú, sắc thái phù hợp (bạn bè/lịch sự/kính ngữ) trong hội thoại thực tế.", 10, 20, CertificateGradingCriterion.SourceTranscript, 3),
            NewAi(14, 5, "JSST_PRONUNCIATION", "Phát âm & trường âm / âm ngắt", "Phát âm rõ nguyên âm, phụ âm, trường âm (長音), âm ngắt (促音) và âm đục trực tiếp qua bản thu âm.", 10, 20, CertificateGradingCriterion.SourceAudio, 4),
            NewAi(15, 5, "JSST_FLUENCY", "Độ trôi chảy & ngữ điệu", "Tốc độ nói ổn định, ngắt nghỉ hợp lý, ngữ điệu tự nhiên và hạn chế ngập ngừng kéo dài.", 10, 15, CertificateGradingCriterion.SourceAudio, 5),

            // ==================== JSST MOCK TEST (Rubric 6 — 5 phần x 20 = 100 điểm) ====================
            NewObj(16, 6, null, "WARMUP", "Khởi động & Giới thiệu (Warm-up)", "Chào hỏi, giới thiệu bản thân và trả lời câu hỏi ngắn khởi động.", 20, 10, 1),
            NewObj(17, 6, null, "PICTURE", "Miêu tả tranh & tình huống", "Quan sát và miêu tả rõ ràng sự vật, hành động và bối cảnh.", 20, 10, 2),
            NewObj(18, 6, null, "ROLEPLAY", "Nhập vai giao tiếp (Role-play)", "Xử lý hội thoại đóng vai trong tình huống đời sống hoặc công việc.", 20, 10, 3),
            NewObj(19, 6, null, "OPINION", "Trình bày quan điểm & Giải thích", "Nêu quan điểm, so sánh và đưa ra lý do thuyết phục.", 20, 10, 4),
            NewObj(20, 6, null, "WORKPLACE", "Xử lý tình huống nâng cao & Công việc", "Ứng biến tình huống phát sinh nơi công sở và sử dụng kính ngữ phù hợp.", 20, 10, 5),

            // ==================== KANKEN PRACTICE WRITING (Rubric 7 — tổng 100%) ====================
            NewAi(21, 7, "KANKEN_KANJI_ACCURACY", "Độ chính xác Kanji & Okurigana", "Chọn đúng chữ Hán theo nghĩa/âm đọc/ngữ cảnh, viết chuẩn okurigana và từ ghép Kanji đúng chuẩn Kanken.", 10, 30, CertificateGradingCriterion.SourceText, 1),
            NewAi(22, 7, "KANKEN_GRAMMAR", "Ngữ pháp, trợ từ & chia thể", "Sử dụng chính xác trợ từ, chia động từ/tính từ và cấu trúc câu hoàn chỉnh trong văn viết tiếng Nhật.", 10, 25, CertificateGradingCriterion.SourceText, 2),
            NewAi(23, 7, "KANKEN_VOCAB_USAGE", "Từ vựng, từ ghép & ngữ cảnh sử dụng", "Chọn từ vựng, cụm từ cố định (熟語) và văn phong (lịch sự/thông thường/trang trọng) phù hợp mục đích viết.", 10, 25, CertificateGradingCriterion.SourceText, 3),
            NewAi(24, 7, "KANKEN_COHERENCE", "Hoàn thành yêu cầu & bố cục văn bản", "Đáp ứng đúng đề bài, câu văn rõ ý, liên kết mạch lạc giữa các câu/đoạn.", 10, 20, CertificateGradingCriterion.SourceText, 4),
        };

        // ==================== KANKEN MOCK TEST (Rubrics 8..13 -> Sections 2001..2030) ====================
        var kankenLevels = new (int RubricId, int BaseSectionId, string Code, int[] MaxScores)[]
        {
            (8, 2001, "10KYU", [30, 40, 30, 25, 25]),  // 150 pts
            (9, 2006, "9KYU", [30, 40, 30, 25, 25]),   // 150 pts
            (10, 2011, "8KYU", [40, 50, 35, 40, 35]),  // 200 pts
            (11, 2016, "7KYU", [40, 50, 35, 40, 35]),  // 200 pts
            (12, 2021, "6KYU", [40, 50, 35, 40, 35]),  // 200 pts
            (13, 2026, "5KYU", [40, 50, 35, 40, 35]),  // 200 pts
        };

        var kankenParts = new (string Suffix, string Name, string Desc, string Source)[]
        {
            ("READING", "Đọc chữ Hán (読み)", "Đọc chính xác âm On/Kun của chữ Hán trong câu.", CertificateGradingCriterion.SourceObjective),
            ("WRITING", "Viết chữ Hán & Okurigana (書き取り・送り仮名)", "Chuyển hiragana sang Kanji chuẩn và điền đúng okurigana.", CertificateGradingCriterion.SourceObjective),
            ("RADICAL_STROKE", "Bộ thủ & Thứ tự nét (部首・筆順)", "Nhận diện bộ thủ, số nét và thứ tự nét chuẩn.", CertificateGradingCriterion.SourceObjective),
            ("COMPOUND", "Từ ghép, Đồng âm & Trái nghĩa (熟語・対義語)", "Hoàn thành từ ghép Kanji, phân biệt từ đồng âm và từ trái nghĩa.", CertificateGradingCriterion.SourceObjective),
            ("SENTENCE_WRITING", "Viết câu ứng dụng chữ Hán (文章作成)", "Vận dụng chữ Hán đúng nghĩa và ngữ cảnh trong câu hoàn chỉnh.", CertificateGradingCriterion.SourceText),
        };

        var nextId = 25;
        foreach (var (rubricId, baseSecId, code, maxScores) in kankenLevels)
        {
            for (var i = 0; i < kankenParts.Length; i++)
            {
                var part = kankenParts[i];
                seed.Add(new CertificateGradingCriterion
                {
                    Id = nextId++,
                    RubricId = rubricId,
                    CertificateSectionId = baseSecId + i,
                    Code = $"KANKEN_{code}_{part.Suffix}",
                    Name = part.Name,
                    Description = part.Desc,
                    MaxScore = maxScores[i],
                    PassingScore = null, // Kanken xét tổng điểm đạt (70%–80%), không có điểm liệt riêng từng mục
                    WeightPercent = 0,
                    EvaluationSource = part.Source,
                    IsRequired = true,
                    SortOrder = i + 1,
                    CreatedDate = SeedDate,
                    IsDeleted = false,
                });
            }
        }

        builder.HasData(seed);
    }

    private static CertificateGradingCriterion NewObj(
        int id, int rubricId, int? sectionId, string code, string name, string desc,
        double maxScore, double? passingScore, int sortOrder) => new()
    {
        Id = id,
        RubricId = rubricId,
        CertificateSectionId = sectionId,
        Code = code,
        Name = name,
        Description = desc,
        MaxScore = maxScore,
        PassingScore = passingScore,
        WeightPercent = 0,
        EvaluationSource = CertificateGradingCriterion.SourceObjective,
        IsRequired = true,
        SortOrder = sortOrder,
        CreatedDate = SeedDate,
        IsDeleted = false,
    };

    private static CertificateGradingCriterion NewAi(
        int id, int rubricId, string code, string name, string desc,
        double maxScore, int weightPercent, string source, int sortOrder) => new()
    {
        Id = id,
        RubricId = rubricId,
        CertificateSectionId = null,
        Code = code,
        Name = name,
        Description = desc,
        MaxScore = maxScore,
        PassingScore = null,
        WeightPercent = weightPercent,
        EvaluationSource = source,
        IsRequired = true,
        SortOrder = sortOrder,
        CreatedDate = SeedDate,
        IsDeleted = false,
    };
}
