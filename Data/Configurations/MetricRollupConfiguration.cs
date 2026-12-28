using App.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace App.Data.Configurations;

public sealed class MetricRollupConfiguration : IEntityTypeConfiguration<MetricRollup>
{
    public void Configure(EntityTypeBuilder<MetricRollup> builder)
    {
        builder.HasKey(r => r.Id);

        builder.Property(r => r.Granularity).IsRequired();
        builder.Property(r => r.BucketStart).IsRequired();

        builder.HasIndex(r => new { r.Granularity, r.BucketStart });
        builder.HasIndex(r => new
        {
            r.ApplicationId,
            r.Granularity,
            r.BucketStart,
        });
        builder.HasIndex(r => new
        {
            r.HostNodeId,
            r.Granularity,
            r.BucketStart,
        });
        builder
            .HasIndex(r => new
            {
                r.ApplicationId,
                r.HostNodeId,
                r.Granularity,
                r.BucketStart,
            })
            .IsUnique()
            .HasFilter(null);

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
