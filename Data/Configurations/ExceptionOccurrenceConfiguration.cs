using App.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace App.Data.Configurations;

public sealed class ExceptionOccurrenceConfiguration : IEntityTypeConfiguration<ExceptionOccurrence>
{
    public void Configure(EntityTypeBuilder<ExceptionOccurrence> builder)
    {
        builder.ToTable("ExceptionOccurrences");

        builder.HasKey(o => o.Id);
        builder.Property(o => o.Id).ValueGeneratedNever();

        builder.Property(o => o.TraceId).HasMaxLength(32);
        builder.Property(o => o.ExceptionType).IsRequired().HasMaxLength(300);
        builder.Property(o => o.Message).IsRequired();
        builder.Property(o => o.RequestPath).HasMaxLength(2048);
        builder.Property(o => o.BrowserUrl).HasMaxLength(2048);
        builder.Property(o => o.ClientIp).HasMaxLength(64);
        builder.Property(o => o.UserAgent).HasMaxLength(1024);
        builder.Property(o => o.AppVersion).HasMaxLength(100);

        builder.HasIndex(o => new { o.ExceptionIssueId, o.Timestamp });
        builder.HasIndex(o => new { o.ApplicationId, o.Timestamp });
        builder.HasIndex(o => o.TraceId);

        builder
            .HasOne(o => o.ExceptionIssue)
            .WithMany(i => i.Occurrences)
            .HasForeignKey(o => o.ExceptionIssueId)
            .OnDelete(DeleteBehavior.Cascade);

        builder
            .HasOne(o => o.Application)
            .WithMany()
            .HasForeignKey(o => o.ApplicationId)
            .OnDelete(DeleteBehavior.NoAction);

        builder
            .HasOne(o => o.InboundRequest)
            .WithMany()
            .HasForeignKey(o => o.InboundRequestId)
            .OnDelete(DeleteBehavior.NoAction);
    }
}
