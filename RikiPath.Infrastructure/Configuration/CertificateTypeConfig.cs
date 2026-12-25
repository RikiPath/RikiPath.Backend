using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using RikiPath.Domain.Entities;

namespace RikiPath.Infrastructure.Configuration
{
    public class CertificateTypeConfig : IEntityTypeConfiguration<CertificateType>
    {
        public void Configure(EntityTypeBuilder<CertificateType> builder)
        {
            builder.ToTable("CertificateTypes", t =>
            {
                t.HasCheckConstraint("CK_CertificateTypes_SortOrder", "\"SortOrder\" >= 1");
            });
            builder.HasKey(x => x.Id);
            builder.Property(x => x.Name).IsRequired().HasMaxLength(100);
            builder.Property(x => x.Revision).IsConcurrencyToken().HasDefaultValue(1);
            builder.HasIndex(x => x.Name).IsUnique();

            builder.HasData(
                new CertificateType
                {
                    Id = 1,
                    Name = "JLPT",
                    Description = "Japanese-Language Proficiency Test",
                    IsActive = true,
                    SortOrder = 1,
                    Revision = 1,
                    CreatedDate = new DateTime(2026, 9, 29, 0, 0, 0, DateTimeKind.Utc),
                    IsDeleted = false
                },
                new CertificateType
                {
                    Id = 10,
                    Name = "JSST",
                    Description = "Japanese Standard Speaking Test — Kỳ thi đánh giá năng lực nói tiếng Nhật chuẩn thực tế (Level 1–10)",
                    IsActive = true,
                    SortOrder = 2,
                    Revision = 1,
                    CreatedDate = new DateTime(2026, 12, 25, 0, 0, 0, DateTimeKind.Utc),
                    IsDeleted = false
                },
                new CertificateType
                {
                    Id = 11,
                    Name = "Kanken",
                    Description = "日本漢字能力検定 (Nihon Kanji Noryoku Kentei) — Kỳ thi năng lực Hán tự & Viết tiếng Nhật",
                    IsActive = true,
                    SortOrder = 3,
                    Revision = 1,
                    CreatedDate = new DateTime(2026, 12, 25, 0, 0, 0, DateTimeKind.Utc),
                    IsDeleted = false
                });
        }
    }
}
