using App.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace App.Data.Configurations;

public sealed class SyntheticMonitorConfiguration : IEntityTypeConfiguration<SyntheticMonitor>
{
    public void Configure(EntityTypeBuilder<SyntheticMonitor> builder)
    {
        builder.ToTable("SyntheticMonitors");

        builder.HasKey(m => m.Id);
        builder.Property(m => m.Id).ValueGeneratedNever();

        builder.Property(m => m.Name).IsRequired().HasMaxLength(200);
        builder.Property(m => m.TargetUrlOrHost).IsRequired().HasMaxLength(1000);
        builder.Property(m => m.ExpectedBodySubstring).HasMaxLength(500);
        builder.Property(m => m.LastError).HasMaxLength(1000);
        builder.Property(m => m.CreatedBy).IsRequired().HasMaxLength(256);
        builder.Property(m => m.ModifiedBy).IsRequired().HasMaxLength(256);

        builder.HasIndex(m => new { m.IsEnabled, m.LastCheckedAt });
        builder.HasIndex(m => m.ApplicationId);

        builder
            .HasOne(m => m.Application)
            .WithMany()
            .HasForeignKey(m => m.ApplicationId)
            .OnDelete(DeleteBehavior.NoAction);
    }
}
