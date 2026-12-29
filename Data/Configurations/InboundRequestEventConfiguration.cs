using App.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace App.Data.Configurations;

public sealed class InboundRequestEventConfiguration : IEntityTypeConfiguration<InboundRequestEvent>
{
    public void Configure(EntityTypeBuilder<InboundRequestEvent> builder)
    {
        builder.ToTable("InboundRequestEvents");

        builder.HasKey(r => r.Id);
        builder.Property(r => r.Id).ValueGeneratedNever();

        builder.Property(r => r.TraceId).IsRequired().HasMaxLength(32);
        builder.Property(r => r.SpanId).IsRequired().HasMaxLength(16);
        builder.Property(r => r.ParentSpanId).HasMaxLength(16);
        builder.Property(r => r.Method).IsRequired().HasMaxLength(16);
        builder.Property(r => r.RouteTemplate).HasMaxLength(500);
        builder.Property(r => r.Path).IsRequired().HasMaxLength(2048);
        builder.Property(r => r.QueryString).HasMaxLength(2048);
        builder.Property(r => r.ClientIp).HasMaxLength(64);
        builder.Property(r => r.UserAgent).HasMaxLength(1024);
        builder.Property(r => r.AuthenticatedUserId).HasMaxLength(256);
        builder.Property(r => r.AppVersion).HasMaxLength(100);

        builder
            .HasIndex(r => new { r.ApplicationId, r.Timestamp })
            .IncludeProperties(r => new
            {
                r.TraceId,
                r.DurationMs,
                r.StatusCode,
            });
        builder
            .HasIndex(r => r.TraceId)
            .IncludeProperties(r => new { r.Timestamp, r.ApplicationId });
        builder
            .HasIndex(r => r.Timestamp)
            .IncludeProperties(r => new
            {
                r.TraceId,
                r.ApplicationId,
                r.DurationMs,
                r.StatusCode,
            });
        builder.HasIndex(r => r.ClientIp);

        builder
            .HasOne(r => r.Application)
            .WithMany(a => a.InboundRequests)
            .HasForeignKey(r => r.ApplicationId)
            .OnDelete(DeleteBehavior.Cascade);

        builder
            .HasOne(r => r.HostNode)
            .WithMany()
            .HasForeignKey(r => r.HostNodeId)
            .OnDelete(DeleteBehavior.NoAction);
    }
}
