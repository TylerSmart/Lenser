using App.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace App.Data.Configurations;

public sealed class AlarmRuleConfiguration : IEntityTypeConfiguration<AlarmRule>
{
    public void Configure(EntityTypeBuilder<AlarmRule> builder)
    {
        builder.HasKey(r => r.Id);

        builder.Property(r => r.Name).IsRequired().HasMaxLength(200);
        builder.Property(r => r.MinSampleCount).HasDefaultValue(1);
        builder.Property(r => r.TargetPathPattern).HasMaxLength(500);
        builder.Property(r => r.ExcludedPathPatterns).HasMaxLength(2000);
        builder.Property(r => r.CreatedBy).HasMaxLength(256);
        builder.Property(r => r.ModifiedBy).HasMaxLength(256);

        builder.HasIndex(r => new { r.RuleType, r.IsBuiltInDefault });
        builder.HasIndex(r => new { r.ApplicationId, r.IsEnabled });

        builder
            .HasOne(r => r.Application)
            .WithMany()
            .HasForeignKey(r => r.ApplicationId)
            .OnDelete(DeleteBehavior.NoAction);

        builder
            .HasOne(r => r.HostNode)
            .WithMany()
            .HasForeignKey(r => r.HostNodeId)
            .OnDelete(DeleteBehavior.NoAction);
    }
}
