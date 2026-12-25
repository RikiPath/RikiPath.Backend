using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using RikiPath.Domain.Entities;

namespace RikiPath.Infrastructure.Configuration
{
    public class CertificateSectionConfig : IEntityTypeConfiguration<CertificateSection>
    {
        // Giữ ngày tạo của dữ liệu mẫu khớp snapshot hiện tại để EF không sinh UpdateData ở mỗi lần build.
        private static readonly DateTime SeedCreatedDate = new(2026, 10, 31, 11, 13, 24, 991, DateTimeKind.Utc);

        public void Configure(EntityTypeBuilder<CertificateSection> builder)
        {
            builder.HasKey(x => x.Id);

            // Mapping tên cột DB theo convention của dự án
            builder.Property(x => x.CertificateLevelId).HasColumnName("CertificationLevelId");

            // Cấu hình độ dài và ràng buộc bắt buộc
            builder.Property(x => x.Name)
                .IsRequired()
                .HasMaxLength(200);

            builder.Property(x => x.Code)
                .IsRequired()
                .HasMaxLength(50);

            builder.Property(x => x.Description)
                .HasMaxLength(1000);

            // Mối quan hệ 1-N: CertificateLevel (1) -> CertificateSection (N)
            builder.HasOne(x => x.CertificateLevel)
                .WithMany()
                .HasForeignKey(x => x.CertificateLevelId)
                .OnDelete(DeleteBehavior.Restrict);

            // Index tối ưu truy vấn theo Cấp độ và Mã phần thi
            builder.HasIndex(x => new { x.CertificateLevelId, x.Code })
                .IsUnique()
                .HasFilter("\"IsDeleted\" = false");

            // Seed data mẫu cho các phần thi JLPT (N5 tới N2) với Id là int.
            // N5 cũng tách riêng đủ 4 section để dữ liệu mock test và dữ liệu
            // chấm theo kỹ năng không bị gộp Ngữ pháp với Đọc hiểu.
            builder.HasData(
                // ==================== CẤP ĐỘ N5 (Giả sử CertificateLevel Id của N5 là 1) ====================
                new CertificateSection
                {
                    Id = 1,
                    CreatedDate = SeedCreatedDate.AddTicks(5285),
                    CertificateLevelId = 1, // Khớp với Id của N5 trong bảng CertificateLevel
                    Name = "Kiến thức ngôn ngữ (Từ vựng)",
                    Code = "N5_VOCAB",
                    Description = "Phần thi kiểm tra chữ Hán, cách đọc và từ vựng cấp độ N5",
                    SortOrder = 1
                },
                new CertificateSection
                {
                    Id = 2,
                    CreatedDate = SeedCreatedDate.AddTicks(5292),
                    CertificateLevelId = 1,
                    Name = "Kiến thức ngôn ngữ (Ngữ pháp)",
                    Code = "N5_GRAMMAR",
                    Description = "Phần thi kiểm tra cấu trúc ngữ pháp và sắp xếp câu cấp độ N5",
                    SortOrder = 2
                },
                new CertificateSection
                {
                    Id = 3,
                    CreatedDate = SeedCreatedDate.AddTicks(5294),
                    CertificateLevelId = 1,
                    Name = "Nghe hiểu",
                    Code = "N5_LISTENING",
                    Description = "Phần thi nghe hiểu tình huống giao tiếp hàng ngày cấp độ N5",
                    SortOrder = 4
                },
                // Không tái sử dụng Id 3/4 vì các bản ghi MockTestSection cũ có thể
                // đang tham chiếu các Id đó. Id 16 là section Reading mới của N5.
                new CertificateSection
                {
                    Id = 16,
                    CreatedDate = SeedCreatedDate.AddTicks(5308),
                    CertificateLevelId = 1,
                    Name = "Đọc hiểu",
                    Code = "N5_READING",
                    Description = "Phần thi đọc hiểu văn bản, thông báo và đoạn hội thoại ngắn cấp độ N5",
                    SortOrder = 3
                },

                // ==================== CẤP ĐỘ N4 (Giả sử CertificateLevel Id của N4 là 2) ====================
                new CertificateSection
                {
                    Id = 4,
                    CreatedDate = SeedCreatedDate.AddTicks(5295),
                    CertificateLevelId = 2, // Khớp với Id của N4 trong bảng CertificateLevel
                    Name = "Kiến thức ngôn ngữ (Từ vựng)",
                    Code = "N4_VOCAB",
                    Description = "Phần thi kiểm tra chữ Hán, cách đọc và từ vựng cấp độ N4"
                },
                new CertificateSection
                {
                    Id = 5,
                    CreatedDate = SeedCreatedDate.AddTicks(5296),
                    CertificateLevelId = 2,
                    Name = "Kiến thức ngôn ngữ (Ngữ pháp)",
                    Code = "N4_GRAMMAR",
                    Description = "Phần thi kiểm tra cấu trúc ngữ pháp và sắp xếp câu cấp độ N4"
                },
                new CertificateSection
                {
                    Id = 6,
                    CreatedDate = SeedCreatedDate.AddTicks(5297),
                    CertificateLevelId = 2,
                    Name = "Đọc hiểu",
                    Code = "N4_READING",
                    Description = "Phần thi đọc hiểu văn bản, thông báo và biểu mẫu cấp độ N4"
                },
                new CertificateSection
                {
                    Id = 7,
                    CreatedDate = SeedCreatedDate.AddTicks(5298),
                    CertificateLevelId = 2,
                    Name = "Nghe hiểu",
                    Code = "N4_LISTENING",
                    Description = "Phần thi nghe hiểu hội thoại và tình huống thực tế cấp độ N4"
                },

                // ==================== CẤP ĐỘ N3 (CertificateLevel Id = 3) ====================
                new CertificateSection
                {
                    Id = 8,
                    CreatedDate = SeedCreatedDate.AddTicks(5300),
                    CertificateLevelId = 3,
                    Name = "Kiến thức ngôn ngữ (Từ vựng)",
                    Code = "N3_VOCAB",
                    Description = "Phần thi kiểm tra chữ Hán, cách đọc và từ vựng cấp độ N3"
                },
                new CertificateSection
                {
                    Id = 9,
                    CreatedDate = SeedCreatedDate.AddTicks(5301),
                    CertificateLevelId = 3,
                    Name = "Kiến thức ngôn ngữ (Ngữ pháp)",
                    Code = "N3_GRAMMAR",
                    Description = "Phần thi kiểm tra cấu trúc ngữ pháp và sắp xếp câu cấp độ N3"
                },
                new CertificateSection
                {
                    Id = 10,
                    CreatedDate = SeedCreatedDate.AddTicks(5302),
                    CertificateLevelId = 3,
                    Name = "Đọc hiểu",
                    Code = "N3_READING",
                    Description = "Phần thi đọc hiểu văn bản, thông báo và biểu mẫu cấp độ N3"
                },
                new CertificateSection
                {
                    Id = 11,
                    CreatedDate = SeedCreatedDate.AddTicks(5303),
                    CertificateLevelId = 3,
                    Name = "Nghe hiểu",
                    Code = "N3_LISTENING",
                    Description = "Phần thi nghe hiểu hội thoại và tình huống thực tế cấp độ N3"
                },

                // ==================== CẤP ĐỘ N2 (CertificateLevel Id = 4) ====================
                new CertificateSection
                {
                    Id = 12,
                    CreatedDate = SeedCreatedDate.AddTicks(5304),
                    CertificateLevelId = 4,
                    Name = "Kiến thức ngôn ngữ (Từ vựng)",
                    Code = "N2_VOCAB",
                    Description = "Phần thi kiểm tra chữ Hán, cách đọc và từ vựng cấp độ N2"
                },
                new CertificateSection
                {
                    Id = 13,
                    CreatedDate = SeedCreatedDate.AddTicks(5305),
                    CertificateLevelId = 4,
                    Name = "Kiến thức ngôn ngữ (Ngữ pháp)",
                    Code = "N2_GRAMMAR",
                    Description = "Phần thi kiểm tra cấu trúc ngữ pháp và sắp xếp câu cấp độ N2"
                },
                new CertificateSection
                {
                    Id = 14,
                    CreatedDate = SeedCreatedDate.AddTicks(5306),
                    CertificateLevelId = 4,
                    Name = "Đọc hiểu",
                    Code = "N2_READING",
                    Description = "Phần thi đọc hiểu văn bản, thông báo và biểu mẫu cấp độ N2"
                },
                new CertificateSection
                {
                    Id = 15,
                    CreatedDate = SeedCreatedDate.AddTicks(5307),
                    CertificateLevelId = 4,
                    Name = "Nghe hiểu",
                    Code = "N2_LISTENING",
                    Description = "Phần thi nghe hiểu hội thoại và tình huống thực tế cấp độ N2"
                }
            );

            // ==================== JSST SECTIONS (Id 1001..1020) & KANKEN SECTIONS (Id 2001..2030) ====================
            var expandedSeedDate = new DateTime(2026, 12, 25, 0, 0, 0, DateTimeKind.Utc);
            var expandedSections = new List<CertificateSection>();

            var jsstLevels = new (int LevelId, string Code, int PassPerSection)[]
            {
                (101, "LV1_3", 8),
                (102, "LV4_6", 10),
                (103, "LV7_8", 12),
                (104, "LV9_10", 14),
            };
            var jsstParts = new (string Suffix, string Name, string Desc)[]
            {
                ("WARMUP", "Khởi động & Giới thiệu (Warm-up)", "Chào hỏi, giới thiệu bản thân và trả lời câu hỏi ngắn khởi động."),
                ("PICTURE", "Miêu tả tranh & tình huống", "Quan sát và miêu tả rõ ràng sự vật, hành động và bối cảnh."),
                ("ROLEPLAY", "Nhập vai giao tiếp (Role-play)", "Xử lý hội thoại đóng vai trong tình huống đời sống hoặc công việc."),
                ("OPINION", "Trình bày quan điểm & Giải thích", "Nêu quan điểm, so sánh và đưa ra lý do thuyết phục."),
                ("WORKPLACE", "Xử lý tình huống nâng cao & Công việc", "Ứng biến tình huống phát sinh nơi công sở và sử dụng kính ngữ phù hợp."),
            };

            var jsstSectionId = 1001;
            foreach (var (lvlId, lvlCode, passScore) in jsstLevels)
            {
                for (var i = 0; i < jsstParts.Length; i++)
                {
                    var part = jsstParts[i];
                    expandedSections.Add(new CertificateSection
                    {
                        Id = jsstSectionId++,
                        CertificateLevelId = lvlId,
                        Name = part.Name,
                        Code = $"JSST_{lvlCode}_{part.Suffix}",
                        Description = part.Desc,
                        DurationMinutes = 3,
                        MaxScore = 20,
                        PassingScore = passScore,
                        SortOrder = i + 1,
                        CreatedDate = expandedSeedDate,
                        IsDeleted = false,
                    });
                }
            }

            var kankenLevels = new (int LevelId, string Code, int[] MaxScores, int[] Durations)[]
            {
                (201, "10KYU", [30, 40, 30, 25, 25], [8, 10, 8, 7, 7]),
                (202, "9KYU",  [30, 40, 30, 25, 25], [8, 10, 8, 7, 7]),
                (203, "8KYU",  [40, 50, 35, 40, 35], [12, 15, 11, 12, 10]),
                (204, "7KYU",  [40, 50, 35, 40, 35], [12, 15, 11, 12, 10]),
                (205, "6KYU",  [40, 50, 35, 40, 35], [12, 15, 11, 12, 10]),
                (206, "5KYU",  [40, 50, 35, 40, 35], [12, 15, 11, 12, 10]),
            };
            var kankenParts = new (string Suffix, string Name, string Desc)[]
            {
                ("READING", "Đọc chữ Hán (読み)", "Đọc chính xác âm On/Kun của chữ Hán trong câu."),
                ("WRITING", "Viết chữ Hán & Okurigana (書き取り・送り仮名)", "Chuyển hiragana sang chữ Hán và điền đúng okurigana."),
                ("RADICAL_STROKE", "Bộ thủ & Thứ tự nét (部首・筆順)", "Nhận diện bộ thủ, số nét và thứ tự nét chuẩn của Kanji."),
                ("COMPOUND", "Từ ghép, Đồng âm & Trái nghĩa (熟語・対義語)", "Hoàn thành từ ghép Kanji, phân biệt đồng âm và trái nghĩa."),
                ("SENTENCE_WRITING", "Viết câu ứng dụng chữ Hán (文章作成)", "Vận dụng chữ Hán đúng nghĩa và ngữ cảnh trong câu hoàn chỉnh."),
            };

            var kankenSectionId = 2001;
            foreach (var (lvlId, lvlCode, maxScores, durations) in kankenLevels)
            {
                for (var i = 0; i < kankenParts.Length; i++)
                {
                    var part = kankenParts[i];
                    expandedSections.Add(new CertificateSection
                    {
                        Id = kankenSectionId++,
                        CertificateLevelId = lvlId,
                        Name = part.Name,
                        Code = $"KANKEN_{lvlCode}_{part.Suffix}",
                        Description = part.Desc,
                        DurationMinutes = durations[i],
                        MaxScore = maxScores[i],
                        PassingScore = 0,
                        SortOrder = i + 1,
                        CreatedDate = expandedSeedDate,
                        IsDeleted = false,
                    });
                }
            }

            builder.HasData(expandedSections);
        }
    }
}
