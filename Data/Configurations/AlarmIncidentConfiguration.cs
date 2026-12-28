using App.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace App.Data.Configurations;

public sealed class AlarmIncidentConfiguration : IEntityTypeConfiguration<AlarmIncident>
{
    public void Configure(EntityTypeBuilder<AlarmIncident> builder)
    {
        builder.HasKey(i => i.Id);

        builder.Property(i => i.DeduplicationKey).IsRequired().HasMaxLength(320);
        builder.Property(i => i.Title).IsRequired().HasMaxLength(500);
        builder.Property(i => i.Summary).IsRequired().HasMaxLength(2000);
        builder.Property(i => i.ResolutionNote).HasMaxLength(500);
        builder.Property(i => i.CreatedBy).HasMaxLength(256);
        builder.Property(i => i.ModifiedBy).HasMaxLength(256);

        builder.HasIndex(i => new { i.Status, i.TriggeredAt });
        builder.HasIndex(i => new
        {
            i.AlarmRuleId,
            i.DeduplicationKey,
            i.TriggeredAt,
        });
        builder.HasIndex(i => new { i.ApplicationId, i.TriggeredAt });

        builder
            .HasOne(i => i.AlarmRule)
            .WithMany(r => r.Incidents)
            .HasForeignKey(i => i.AlarmRuleId)
            .OnDelete(DeleteBehavior.Cascade);

        builder
            .HasOne(i => i.Application)
            .WithMany()
            .HasForeignKey(i => i.ApplicationId)
            .OnDelete(DeleteBehavior.NoAction);

        builder
            .HasOne(i => i.HostNode)
            .WithMany()
            .HasForeignKey(i => i.HostNodeId)
            .OnDelete(DeleteBehavior.NoAction);
    }
}
