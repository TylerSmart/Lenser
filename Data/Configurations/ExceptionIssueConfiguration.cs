using App.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace App.Data.Configurations;

public sealed class ExceptionIssueConfiguration : IEntityTypeConfiguration<ExceptionIssue>
{
    public void Configure(EntityTypeBuilder<ExceptionIssue> builder)
    {
        builder.ToTable("ExceptionIssues");

        builder.HasKey(i => i.Id);
        builder.Property(i => i.Id).ValueGeneratedNever();

        builder.Property(i => i.FingerprintHash).IsRequired().HasMaxLength(64);
        builder.Property(i => i.ExceptionType).IsRequired().HasMaxLength(300);
        builder.Property(i => i.Title).IsRequired().HasMaxLength(1000);
        builder.Property(i => i.Culprit).HasMaxLength(500);
        builder.Property(i => i.ResolvedInVersion).HasMaxLength(100);
        builder.Property(i => i.FirstSeenVersion).HasMaxLength(100);
        builder.Property(i => i.LastSeenVersion).HasMaxLength(100);
        builder.Property(i => i.CreatedBy).IsRequired().HasMaxLength(256);
        builder.Property(i => i.ModifiedBy).IsRequired().HasMaxLength(256);

        builder.HasIndex(i => new { i.ApplicationId, i.FingerprintHash }).IsUnique();
        builder.HasIndex(i => new
        {
            i.ApplicationId,
            i.Status,
            i.LastSeenAt,
        });

        builder
            .HasOne(i => i.Application)
            .WithMany(a => a.ExceptionIssues)
            .HasForeignKey(i => i.ApplicationId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
