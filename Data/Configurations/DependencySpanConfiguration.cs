using App.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace App.Data.Configurations;

public sealed class DependencySpanConfiguration : IEntityTypeConfiguration<DependencySpan>
{
    public void Configure(EntityTypeBuilder<DependencySpan> builder)
    {
        builder.ToTable("DependencySpans");

        builder.HasKey(s => s.Id);
        builder.Property(s => s.Id).ValueGeneratedNever();

        builder.Property(s => s.TraceId).IsRequired().HasMaxLength(32);
        builder.Property(s => s.SpanId).IsRequired().HasMaxLength(16);
        builder.Property(s => s.ParentSpanId).HasMaxLength(16);
        builder.Property(s => s.Target).IsRequired().HasMaxLength(500);
        builder.Property(s => s.OperationName).IsRequired().HasMaxLength(1000);

        builder.HasIndex(s => s.TraceId);
        builder
            .HasIndex(s => new { s.ApplicationId, s.Timestamp })
            .IncludeProperties(s => new { s.TraceId, s.DurationMs });
        builder
            .HasIndex(s => new { s.Timestamp, s.TraceId })
            .IncludeProperties(s => new { s.ApplicationId, s.DurationMs });

        builder
            .HasOne(s => s.Application)
            .WithMany(a => a.DependencySpans)
            .HasForeignKey(s => s.ApplicationId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
