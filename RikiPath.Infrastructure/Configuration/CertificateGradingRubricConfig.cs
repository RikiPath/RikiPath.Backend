using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using RikiPath.Domain.Entities;

namespace RikiPath.Infrastructure.Configuration;

public sealed class CertificateGradingRubricConfig : IEntityTypeConfiguration<CertificateGradingRubric>
{
    private static readonly DateTime SeedDate = new(2026, 12, 25, 0, 0, 0, DateTimeKind.Utc);

    private const string JsstBandsJson =
        "[{\"code\":\"LV1\",\"label\":\"Level 1 (Novice Low)\",\"minScore\":0,\"maxScore\":9.9,\"descriptor\":\"Chỉ nói được vài từ đơn lẻ hoặc cụm chào hỏi thuộc lòng.\"}," +
        "{\"code\":\"LV2\",\"label\":\"Level 2 (Novice Mid)\",\"minScore\":10,\"maxScore\":19.9,\"descriptor\":\"Ghép được cụm từ/câu rất ngắn về chủ đề quen thuộc, thường ngập ngừng.\"}," +
        "{\"code\":\"LV3\",\"label\":\"Level 3 (Novice High)\",\"minScore\":20,\"maxScore\":29.9,\"descriptor\":\"Trả lời câu hỏi đơn giản hằng ngày bằng câu ngắn nhưng còn nhiều lỗi trợ từ.\"}," +
        "{\"code\":\"LV4\",\"label\":\"Level 4 (Intermediate Low)\",\"minScore\":30,\"maxScore\":39.9,\"descriptor\":\"Xử lý tình huống giao tiếp cơ bản (mua sắm, hỏi đường, giới thiệu) bằng câu đơn liên tiếp.\"}," +
        "{\"code\":\"LV5\",\"label\":\"Level 5 (Intermediate Mid)\",\"minScore\":40,\"maxScore\":49.9,\"descriptor\":\"Hội thoại về chủ đề đời sống quen thuộc, giải thích lý do đơn giản.\"}," +
        "{\"code\":\"LV6\",\"label\":\"Level 6 (Intermediate High)\",\"minScore\":50,\"maxScore\":61.9,\"descriptor\":\"Diễn đạt mạch lạc kinh nghiệm, kế hoạch bằng đoạn ngắn; phát âm tương đối dễ nghe.\"}," +
        "{\"code\":\"LV7\",\"label\":\"Level 7 (Advanced Low)\",\"minScore\":62,\"maxScore\":73.9,\"descriptor\":\"Trình bày rõ ràng quan điểm và xử lý tình huống công việc/đời sống phát sinh.\"}," +
        "{\"code\":\"LV8\",\"label\":\"Level 8 (Advanced Mid)\",\"minScore\":74,\"maxScore\":83.9,\"descriptor\":\"Giao tiếp tự tin, giải thích chi tiết vấn đề phức tạp với ngữ điệu tự nhiên.\"}," +
        "{\"code\":\"LV9\",\"label\":\"Level 9 (Advanced High)\",\"minScore\":84,\"maxScore\":92.9,\"descriptor\":\"Trình bày lập luận sắc bén, linh hoạt kính ngữ trong môi trường công sở.\"}," +
        "{\"code\":\"LV10\",\"label\":\"Level 10 (Superior)\",\"minScore\":93,\"maxScore\":100,\"descriptor\":\"Nói trôi chảy, chuẩn xác và tinh tế bậc cao trong mọi tình huống chuyên môn.\"}]";

    private const string KankenWritingBandsJson =
        "[{\"code\":\"FAIL\",\"label\":\"Chưa đạt chuẩn Kanken\",\"minScore\":0,\"maxScore\":54.9,\"descriptor\":\"Còn nhiều lỗi chọn sai Kanji, okurigana và cấu trúc câu cơ bản.\"}," +
        "{\"code\":\"NEAR_PASS\",\"label\":\"Cận chuẩn (Cần củng cố)\",\"minScore\":55,\"maxScore\":69.9,\"descriptor\":\"Hiểu ý chính và dùng được một số Kanji quen thuộc nhưng chưa đạt độ chính xác 70%.\"}," +
        "{\"code\":\"PASS_70\",\"label\":\"Đạt chuẩn Kanken (70%+)\",\"minScore\":70,\"maxScore\":79.9,\"descriptor\":\"Đạt ngưỡng chuẩn Kanken cấp trung (7–5 kyu); dùng đúng phần lớn Kanji và ngữ pháp.\"}," +
        "{\"code\":\"PASS_80\",\"label\":\"Đạt chuẩn cao (80%+)\",\"minScore\":80,\"maxScore\":89.9,\"descriptor\":\"Đạt ngưỡng chuẩn Kanken sơ cấp (10–8 kyu); viết rõ ràng, đúng Kanji và okurigana.\"}," +
        "{\"code\":\"EXCELLENT\",\"label\":\"Xuất sắc (90%+)\",\"minScore\":90,\"maxScore\":100,\"descriptor\":\"Sử dụng Kanji, từ ghép và diễn đạt văn viết tiếng Nhật rất chuẩn xác và tự nhiên.\"}]";

    private const string KankenMock80BandsJson =
        "[{\"code\":\"FAIL\",\"label\":\"Chưa đạt (Dưới 80%)\",\"minScore\":0,\"maxScore\":79.9,\"descriptor\":\"Chưa đạt ngưỡng 80% của Kanken cấp 10–8.\"}," +
        "{\"code\":\"PASS\",\"label\":\"Đạt chuẩn Kanken (≥ 80%)\",\"minScore\":80,\"maxScore\":100,\"descriptor\":\"Đạt ngưỡng chuẩn Kanken cấp 10–8.\"}]";

    private const string KankenMock70BandsJson =
        "[{\"code\":\"FAIL\",\"label\":\"Chưa đạt (Dưới 70%)\",\"minScore\":0,\"maxScore\":69.9,\"descriptor\":\"Chưa đạt ngưỡng 70% của Kanken cấp 7–5.\"}," +
        "{\"code\":\"PASS\",\"label\":\"Đạt chuẩn Kanken (≥ 70%)\",\"minScore\":70,\"maxScore\":100,\"descriptor\":\"Đạt ngưỡng chuẩn Kanken cấp 7–5.\"}]";

    public void Configure(EntityTypeBuilder<CertificateGradingRubric> builder)
    {
        builder.ToTable("CertificateGradingRubrics");
        builder.HasKey(x => x.Id);

        builder.Property(x => x.EvaluationScope).IsRequired().HasMaxLength(40);
        builder.Property(x => x.Name).IsRequired().HasMaxLength(200);
        builder.Property(x => x.Description).HasMaxLength(1000);
        builder.Property(x => x.ReferenceStandard).HasMaxLength(200);
        builder.Property(x => x.ScoringBandsJson).HasColumnType("jsonb");
        builder.Property(x => x.IsActive).HasDefaultValue(true);
        builder.Property(x => x.SortOrder).HasDefaultValue(1);

        builder.HasOne(x => x.CertificateType)
            .WithMany()
            .HasForeignKey(x => x.CertificateTypeId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(x => x.CertificateLevel)
            .WithMany()
            .HasForeignKey(x => x.CertificateLevelId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(x => x.LanguageSkill)
            .WithMany()
            .HasForeignKey(x => x.LanguageSkillId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(x => new { x.CertificateTypeId, x.CertificateLevelId, x.EvaluationScope, x.IsActive });

        builder.HasData(
            // ==================== JLPT MOCK TEST (Id 1..4) ====================
            new CertificateGradingRubric
            {
                Id = 1,
                CertificateTypeId = 1,
                CertificateLevelId = 1, // N5
                LanguageSkillId = null,
                EvaluationScope = CertificateGradingRubric.ScopeMockTest,
                Name = "Chuẩn chấm thi thử JLPT N5 (Thang 180)",
                Description = "Tổng 180 điểm, đạt từ 80 điểm; điểm liệt Kiến thức ngôn ngữ & Đọc hiểu ≥ 38/120, Nghe hiểu ≥ 19/60.",
                ReferenceStandard = "JLPT N5 (180 điểm)",
                MaxTotalScore = 180d,
                PassingScore = 80d,
                IsActive = true,
                SortOrder = 1,
                CreatedDate = SeedDate,
                IsDeleted = false,
            },
            new CertificateGradingRubric
            {
                Id = 2,
                CertificateTypeId = 1,
                CertificateLevelId = 2, // N4
                LanguageSkillId = null,
                EvaluationScope = CertificateGradingRubric.ScopeMockTest,
                Name = "Chuẩn chấm thi thử JLPT N4 (Thang 180)",
                Description = "Tổng 180 điểm, đạt từ 90 điểm; điểm liệt Kiến thức ngôn ngữ & Đọc hiểu ≥ 38/120, Nghe hiểu ≥ 19/60.",
                ReferenceStandard = "JLPT N4 (180 điểm)",
                MaxTotalScore = 180d,
                PassingScore = 90d,
                IsActive = true,
                SortOrder = 2,
                CreatedDate = SeedDate,
                IsDeleted = false,
            },
            new CertificateGradingRubric
            {
                Id = 3,
                CertificateTypeId = 1,
                CertificateLevelId = 3, // N3
                LanguageSkillId = null,
                EvaluationScope = CertificateGradingRubric.ScopeMockTest,
                Name = "Chuẩn chấm thi thử JLPT N3 (Thang 180)",
                Description = "Tổng 180 điểm, đạt từ 95 điểm; mỗi phần Kiến thức ngôn ngữ, Đọc hiểu, Nghe hiểu ≥ 19/60.",
                ReferenceStandard = "JLPT N3 (180 điểm)",
                MaxTotalScore = 180d,
                PassingScore = 95d,
                IsActive = true,
                SortOrder = 3,
                CreatedDate = SeedDate,
                IsDeleted = false,
            },
            new CertificateGradingRubric
            {
                Id = 4,
                CertificateTypeId = 1,
                CertificateLevelId = 4, // N2
                LanguageSkillId = null,
                EvaluationScope = CertificateGradingRubric.ScopeMockTest,
                Name = "Chuẩn chấm thi thử JLPT N2 (Thang 180)",
                Description = "Tổng 180 điểm, đạt từ 90 điểm; mỗi phần Kiến thức ngôn ngữ, Đọc hiểu, Nghe hiểu ≥ 19/60.",
                ReferenceStandard = "JLPT N2 (180 điểm)",
                MaxTotalScore = 180d,
                PassingScore = 90d,
                IsActive = true,
                SortOrder = 4,
                CreatedDate = SeedDate,
                IsDeleted = false,
            },

            // ==================== JSST SPEAKING (Id 5..6) ====================
            new CertificateGradingRubric
            {
                Id = 5,
                CertificateTypeId = 10, // JSST
                CertificateLevelId = null,
                LanguageSkillId = 7, // Speaking
                EvaluationScope = CertificateGradingRubric.ScopePracticeSpeaking,
                Name = "Tiêu chí AI chấm Luyện nói chuẩn JSST",
                Description = "Đánh giá Speaking theo 5 tiêu chí JSST (3 tiêu chí từ Bản chép lời + 2 tiêu chí từ Âm thanh gốc), quy đổi thang 0–100 và xếp hạng Level 1–10.",
                ReferenceStandard = "JSST (Japanese Standard Speaking Test)",
                MaxTotalScore = 100d,
                PassingScore = null,
                ScoringBandsJson = JsstBandsJson,
                IsActive = true,
                SortOrder = 5,
                CreatedDate = SeedDate,
                IsDeleted = false,
            },
            new CertificateGradingRubric
            {
                Id = 6,
                CertificateTypeId = 10, // JSST
                CertificateLevelId = null,
                LanguageSkillId = 7, // Speaking
                EvaluationScope = CertificateGradingRubric.ScopeMockTest,
                Name = "Chuẩn chấm bài kiểm tra thử JSST (Thang 100)",
                Description = "Đánh giá 5 phần thi chuẩn JSST (Khởi động, Miêu tả tranh, Nhập vai, Quan điểm, Tình huống công việc), tổng 100 điểm và quy đổi JSST Level 1–10.",
                ReferenceStandard = "JSST Mock Test (Level 1–10)",
                MaxTotalScore = 100d,
                PassingScore = 50d,
                ScoringBandsJson = JsstBandsJson,
                IsActive = true,
                SortOrder = 6,
                CreatedDate = SeedDate,
                IsDeleted = false,
            },

            // ==================== KANKEN WRITING & MOCK TEST (Id 7..13) ====================
            new CertificateGradingRubric
            {
                Id = 7,
                CertificateTypeId = 11, // Kanken
                CertificateLevelId = null,
                LanguageSkillId = 6, // Writing
                EvaluationScope = CertificateGradingRubric.ScopePracticeWriting,
                Name = "Tiêu chí AI chấm Luyện viết & Hán tự chuẩn Kanken",
                Description = "Đánh giá bài viết tiếng Nhật chú trọng độ chính xác Kanji/Okurigana (30%), Ngữ pháp & trợ từ (25%), Từ vựng & ngữ cảnh (25%), Bố cục & hoàn thành yêu cầu (20%).",
                ReferenceStandard = "Kanken (日本漢字能力検定 — Writing & Kanji)",
                MaxTotalScore = 100d,
                PassingScore = 70d,
                ScoringBandsJson = KankenWritingBandsJson,
                IsActive = true,
                SortOrder = 7,
                CreatedDate = SeedDate,
                IsDeleted = false,
            },
            new CertificateGradingRubric
            {
                Id = 8,
                CertificateTypeId = 11,
                CertificateLevelId = 201, // 10-kyu
                LanguageSkillId = null,
                EvaluationScope = CertificateGradingRubric.ScopeMockTest,
                Name = "Chuẩn chấm thi thử Kanken Cấp 10 (10級 · 150 điểm)",
                Description = "Tổng 150 điểm, đạt từ 120 điểm (80%) với phạm vi 80 chữ Hán nền tảng.",
                ReferenceStandard = "Kanken 10-kyu (150 điểm, đạt 80%)",
                MaxTotalScore = 150d,
                PassingScore = 120d,
                ScoringBandsJson = KankenMock80BandsJson,
                IsActive = true,
                SortOrder = 8,
                CreatedDate = SeedDate,
                IsDeleted = false,
            },
            new CertificateGradingRubric
            {
                Id = 9,
                CertificateTypeId = 11,
                CertificateLevelId = 202, // 9-kyu
                LanguageSkillId = null,
                EvaluationScope = CertificateGradingRubric.ScopeMockTest,
                Name = "Chuẩn chấm thi thử Kanken Cấp 9 (9級 · 150 điểm)",
                Description = "Tổng 150 điểm, đạt từ 120 điểm (80%) với phạm vi 240 chữ Hán.",
                ReferenceStandard = "Kanken 9-kyu (150 điểm, đạt 80%)",
                MaxTotalScore = 150d,
                PassingScore = 120d,
                ScoringBandsJson = KankenMock80BandsJson,
                IsActive = true,
                SortOrder = 9,
                CreatedDate = SeedDate,
                IsDeleted = false,
            },
            new CertificateGradingRubric
            {
                Id = 10,
                CertificateTypeId = 11,
                CertificateLevelId = 203, // 8-kyu
                LanguageSkillId = null,
                EvaluationScope = CertificateGradingRubric.ScopeMockTest,
                Name = "Chuẩn chấm thi thử Kanken Cấp 8 (8級 · 200 điểm)",
                Description = "Tổng 200 điểm, đạt từ 160 điểm (80%) với phạm vi 440 chữ Hán.",
                ReferenceStandard = "Kanken 8-kyu (200 điểm, đạt 80%)",
                MaxTotalScore = 200d,
                PassingScore = 160d,
                ScoringBandsJson = KankenMock80BandsJson,
                IsActive = true,
                SortOrder = 10,
                CreatedDate = SeedDate,
                IsDeleted = false,
            },
            new CertificateGradingRubric
            {
                Id = 11,
                CertificateTypeId = 11,
                CertificateLevelId = 204, // 7-kyu
                LanguageSkillId = null,
                EvaluationScope = CertificateGradingRubric.ScopeMockTest,
                Name = "Chuẩn chấm thi thử Kanken Cấp 7 (7級 · 200 điểm)",
                Description = "Tổng 200 điểm, đạt từ 140 điểm (70%) với phạm vi 642 chữ Hán.",
                ReferenceStandard = "Kanken 7-kyu (200 điểm, đạt 70%)",
                MaxTotalScore = 200d,
                PassingScore = 140d,
                ScoringBandsJson = KankenMock70BandsJson,
                IsActive = true,
                SortOrder = 11,
                CreatedDate = SeedDate,
                IsDeleted = false,
            },
            new CertificateGradingRubric
            {
                Id = 12,
                CertificateTypeId = 11,
                CertificateLevelId = 205, // 6-kyu
                LanguageSkillId = null,
                EvaluationScope = CertificateGradingRubric.ScopeMockTest,
                Name = "Chuẩn chấm thi thử Kanken Cấp 6 (6級 · 200 điểm)",
                Description = "Tổng 200 điểm, đạt từ 140 điểm (70%) với phạm vi 835 chữ Hán.",
                ReferenceStandard = "Kanken 6-kyu (200 điểm, đạt 70%)",
                MaxTotalScore = 200d,
                PassingScore = 140d,
                ScoringBandsJson = KankenMock70BandsJson,
                IsActive = true,
                SortOrder = 12,
                CreatedDate = SeedDate,
                IsDeleted = false,
            },
            new CertificateGradingRubric
            {
                Id = 13,
                CertificateTypeId = 11,
                CertificateLevelId = 206, // 5-kyu
                LanguageSkillId = null,
                EvaluationScope = CertificateGradingRubric.ScopeMockTest,
                Name = "Chuẩn chấm thi thử Kanken Cấp 5 (5級 · 200 điểm)",
                Description = "Tổng 200 điểm, đạt từ 140 điểm (70%) với phạm vi 1.026 chữ Hán.",
                ReferenceStandard = "Kanken 5-kyu (200 điểm, đạt 70%)",
                MaxTotalScore = 200d,
                PassingScore = 140d,
                ScoringBandsJson = KankenMock70BandsJson,
                IsActive = true,
                SortOrder = 13,
                CreatedDate = SeedDate,
                IsDeleted = false,
            });
    }
}
