using App.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace App.Data.Configurations;

public sealed class HostNodeConfiguration : IEntityTypeConfiguration<HostNode>
{
    public void Configure(EntityTypeBuilder<HostNode> builder)
    {
        builder.ToTable("HostNodes");

        builder.HasKey(h => h.Id);
        builder.Property(h => h.Id).ValueGeneratedNever();

        builder.Property(h => h.HostName).IsRequired().HasMaxLength(256);
        builder.Property(h => h.PhysicalHostName).HasMaxLength(256);
        builder.Property(h => h.InstanceId).IsRequired().HasMaxLength(128);
        builder.Property(h => h.OsDescription).HasMaxLength(256);
        builder.Property(h => h.Architecture).HasMaxLength(64);
        builder.Property(h => h.CpuModel).HasMaxLength(256);
        builder.Property(h => h.SdkVersion).HasMaxLength(100);
        builder.Property(h => h.CreatedBy).IsRequired().HasMaxLength(256);
        builder.Property(h => h.ModifiedBy).IsRequired().HasMaxLength(256);

        builder.HasIndex(h => new { h.HostName, h.InstanceId }).IsUnique();
        builder.HasIndex(h => h.PhysicalHostName);
        builder.HasIndex(h => h.ApplicationId);
        builder.HasIndex(h => h.LastHeartbeatAt);

        builder
            .HasOne(h => h.Application)
            .WithMany(a => a.HostNodes)
            .HasForeignKey(h => h.ApplicationId)
            .OnDelete(DeleteBehavior.NoAction);
    }
}
