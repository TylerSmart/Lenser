using App.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace App.Data.Configurations;

public sealed class LogEntryConfiguration : IEntityTypeConfiguration<LogEntry>
{
    public void Configure(EntityTypeBuilder<LogEntry> builder)
    {
        builder.ToTable("LogEntries");

        builder.HasKey(l => l.Id);
        builder.Property(l => l.Id).ValueGeneratedNever();

        builder.Property(l => l.Category).IsRequired().HasMaxLength(500);
        builder.Property(l => l.Message).IsRequired();
        builder.Property(l => l.MessageTemplate).HasMaxLength(2000);
        builder.Property(l => l.TraceId).HasMaxLength(32);
        builder.Property(l => l.SpanId).HasMaxLength(16);
        builder.Property(l => l.AppVersion).HasMaxLength(100);

        builder.HasIndex(l => new { l.ApplicationId, l.Timestamp });
        builder.HasIndex(l => l.TraceId);

        builder
            .HasOne(l => l.Application)
            .WithMany(a => a.LogEntries)
            .HasForeignKey(l => l.ApplicationId)
            .OnDelete(DeleteBehavior.Cascade);

        builder
            .HasOne(l => l.HostNode)
            .WithMany()
            .HasForeignKey(l => l.HostNodeId)
            .OnDelete(DeleteBehavior.NoAction);
    }
}
