using App.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace App.Data.Configurations;

public sealed class MetricSampleConfiguration : IEntityTypeConfiguration<MetricSample>
{
    public void Configure(EntityTypeBuilder<MetricSample> builder)
    {
        builder.HasKey(m => m.Id);

        builder.HasIndex(m => new { m.ApplicationId, m.Timestamp });
        builder.HasIndex(m => new { m.HostNodeId, m.Timestamp });
        builder.HasIndex(m => m.Timestamp);

        builder
            .HasOne(m => m.Application)
            .WithMany()
            .HasForeignKey(m => m.ApplicationId)
            .OnDelete(DeleteBehavior.NoAction);

        builder
            .HasOne(m => m.HostNode)
            .WithMany()
            .HasForeignKey(m => m.HostNodeId)
            .OnDelete(DeleteBehavior.NoAction);
    }
}
