using App.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace App.Data.Configurations;

public sealed class SyntheticCheckResultConfiguration
    : IEntityTypeConfiguration<SyntheticCheckResult>
{
    public void Configure(EntityTypeBuilder<SyntheticCheckResult> builder)
    {
        builder.ToTable("SyntheticCheckResults");

        builder.HasKey(r => r.Id);
        builder.Property(r => r.Id).ValueGeneratedNever();

        builder.Property(r => r.ErrorMessage).HasMaxLength(1000);

        builder.HasIndex(r => new { r.SyntheticMonitorId, r.Timestamp });
        builder.HasIndex(r => r.Timestamp);

        builder
            .HasOne(r => r.SyntheticMonitor)
            .WithMany(m => m.CheckResults)
            .HasForeignKey(r => r.SyntheticMonitorId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
