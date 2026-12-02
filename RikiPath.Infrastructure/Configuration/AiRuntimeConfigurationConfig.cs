using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using RikiPath.Domain.Entities;

namespace RikiPath.Infrastructure.Configuration;

public sealed class AiRuntimeConfigurationConfig : IEntityTypeConfiguration<AiRuntimeConfiguration>
{
    public void Configure(EntityTypeBuilder<AiRuntimeConfiguration> builder)
    {
        builder.ToTable("AiRuntimeConfigurations", table =>
            table.HasCheckConstraint("CK_AiRuntimeConfiguration_Singleton", "\"Id\" = 1 AND \"Revision\" > 0"));
        builder.HasKey(x => x.Id);
        builder.Property(x => x.SettingsJson).HasColumnType("jsonb").IsRequired();
        builder.Property(x => x.ProtectedSecretsJson).IsRequired();
        builder.Property(x => x.Revision).IsConcurrencyToken();
        builder.Property(x => x.UpdatedAtUtc).HasColumnType("timestamp with time zone");
    }
}
