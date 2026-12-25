using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using RikiPath.Domain.Entities;

namespace RikiPath.Infrastructure.Configuration
{
    public class CertificateLevelConfig : IEntityTypeConfiguration<CertificateLevel>
    {
        public void Configure(EntityTypeBuilder<CertificateLevel> builder)
        {
            builder.ToTable("CertificateLevels", t =>
            {
                t.HasCheckConstraint("CK_CertificateLevels_SortOrder", "\"SortOrder\" >= 1");
            });
            builder.HasKey(x => x.Id);
            builder.Property(x => x.CertificateTypeId).HasColumnName("CertificationId");
            builder.Property(x => x.Code).IsRequired().HasMaxLength(50);
            builder.Property(x => x.Revision).IsConcurrencyToken().HasDefaultValue(1);

            builder.HasOne(x => x.CertificateType)
                .WithMany(x => x.Levels)
                .HasForeignKey(x => x.CertificateTypeId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.HasIndex(x => new { x.CertificateTypeId, x.Code }).IsUnique();

            builder.HasData(
                new CertificateLevel
                {
                    Id = 1, CertificateTypeId = 1, Code = "N5", Description = "JLPT N5", SortOrder = 1, Revision = 1,
                    CreatedDate = new DateTime(2026, 9, 29, 0, 0, 0, DateTimeKind.Utc), IsDeleted = false
                },
                new CertificateLevel
                {
                    Id = 2, CertificateTypeId = 1, Code = "N4", Description = "JLPT N4", SortOrder = 2, Revision = 1,
                    CreatedDate = new DateTime(2026, 9, 29, 0, 0, 0, DateTimeKind.Utc), IsDeleted = false
                },
                new CertificateLevel
                {
                    Id = 3, CertificateTypeId = 1, Code = "N3", Description = "JLPT N3", SortOrder = 3, Revision = 1,
                    CreatedDate = new DateTime(2026, 9, 29, 0, 0, 0, DateTimeKind.Utc), IsDeleted = false
                },
                new CertificateLevel
                {
                    Id = 4, CertificateTypeId = 1, Code = "N2", Description = "JLPT N2", SortOrder = 4, Revision = 1,
                    CreatedDate = new DateTime(2026, 9, 29, 0, 0, 0, DateTimeKind.Utc), IsDeleted = false
                },
                new CertificateLevel
                {
                    Id = 5, CertificateTypeId = 1, Code = "N1", Description = "JLPT N1", SortOrder = 5, Revision = 1,
                    CreatedDate = new DateTime(2026, 9, 29, 0, 0, 0, DateTimeKind.Utc), IsDeleted = false
                },
                // ==================== JSST (CertificateTypeId = 10) ====================
                new CertificateLevel
                {
                    Id = 101, CertificateTypeId = 10, Code = "LV1-3", Description = "JSST Level 1–3 · Sơ cấp (Novice — Giao tiếp cơ bản hằng ngày)", SortOrder = 1, Revision = 1,
                    CreatedDate = new DateTime(2026, 12, 25, 0, 0, 0, DateTimeKind.Utc), IsDeleted = false
                },
                new CertificateLevel
                {
                    Id = 102, CertificateTypeId = 10, Code = "LV4-6", Description = "JSST Level 4–6 · Trung cấp (Intermediate — Giao tiếp đời sống & xã hội)", SortOrder = 2, Revision = 1,
                    CreatedDate = new DateTime(2026, 12, 25, 0, 0, 0, DateTimeKind.Utc), IsDeleted = false
                },
                new CertificateLevel
                {
                    Id = 103, CertificateTypeId = 10, Code = "LV7-8", Description = "JSST Level 7–8 · Trung cao cấp (Advanced — Giao tiếp công việc & phỏng vấn)", SortOrder = 3, Revision = 1,
                    CreatedDate = new DateTime(2026, 12, 25, 0, 0, 0, DateTimeKind.Utc), IsDeleted = false
                },
                new CertificateLevel
                {
                    Id = 104, CertificateTypeId = 10, Code = "LV9-10", Description = "JSST Level 9–10 · Cao cấp (Superior — Kính ngữ công sở, họp hành & đàm phán)", SortOrder = 4, Revision = 1,
                    CreatedDate = new DateTime(2026, 12, 25, 0, 0, 0, DateTimeKind.Utc), IsDeleted = false
                },
                // ==================== KANKEN (CertificateTypeId = 11) ====================
                new CertificateLevel
                {
                    Id = 201, CertificateTypeId = 11, Code = "10-kyu", Description = "Kanken Cấp 10 (10級) · 80 Kanji nền tảng (tương đương N5 · đạt 80%)", SortOrder = 1, Revision = 1,
                    CreatedDate = new DateTime(2026, 12, 25, 0, 0, 0, DateTimeKind.Utc), IsDeleted = false
                },
                new CertificateLevel
                {
                    Id = 202, CertificateTypeId = 11, Code = "9-kyu", Description = "Kanken Cấp 9 (9級) · 240 Kanji cơ bản (tương đương N5–N4 · đạt 80%)", SortOrder = 2, Revision = 1,
                    CreatedDate = new DateTime(2026, 12, 25, 0, 0, 0, DateTimeKind.Utc), IsDeleted = false
                },
                new CertificateLevel
                {
                    Id = 203, CertificateTypeId = 11, Code = "8-kyu", Description = "Kanken Cấp 8 (8級) · 440 Kanji (tương đương N4 · đạt 80%)", SortOrder = 3, Revision = 1,
                    CreatedDate = new DateTime(2026, 12, 25, 0, 0, 0, DateTimeKind.Utc), IsDeleted = false
                },
                new CertificateLevel
                {
                    Id = 204, CertificateTypeId = 11, Code = "7-kyu", Description = "Kanken Cấp 7 (7級) · 642 Kanji (tương đương N4–N3 · đạt 70%)", SortOrder = 4, Revision = 1,
                    CreatedDate = new DateTime(2026, 12, 25, 0, 0, 0, DateTimeKind.Utc), IsDeleted = false
                },
                new CertificateLevel
                {
                    Id = 205, CertificateTypeId = 11, Code = "6-kyu", Description = "Kanken Cấp 6 (6級) · 835 Kanji (tương đương N3 · đạt 70%)", SortOrder = 5, Revision = 1,
                    CreatedDate = new DateTime(2026, 12, 25, 0, 0, 0, DateTimeKind.Utc), IsDeleted = false
                },
                new CertificateLevel
                {
                    Id = 206, CertificateTypeId = 11, Code = "5-kyu", Description = "Kanken Cấp 5 (5級) · 1.026 Kanji giáo dục (tương đương N3–N2 · đạt 70%)", SortOrder = 6, Revision = 1,
                    CreatedDate = new DateTime(2026, 12, 25, 0, 0, 0, DateTimeKind.Utc), IsDeleted = false
                });
        }
    }
}
