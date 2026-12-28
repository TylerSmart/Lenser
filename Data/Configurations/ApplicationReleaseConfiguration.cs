using App.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace App.Data.Configurations;

public sealed class ApplicationReleaseConfiguration : IEntityTypeConfiguration<ApplicationRelease>
{
    public void Configure(EntityTypeBuilder<ApplicationRelease> builder)
    {
        builder.ToTable("ApplicationReleases");

        builder.HasKey(r => r.Id);
        builder.Property(r => r.Id).ValueGeneratedNever();

        builder.Property(r => r.AppVersion).IsRequired().HasMaxLength(100);
        builder.Property(r => r.Notes).HasMaxLength(500);

        builder.HasIndex(r => new { r.ApplicationId, r.AppVersion }).IsUnique();
        builder.HasIndex(r => new { r.ApplicationId, r.FirstSeenAt });

        builder
            .HasOne(r => r.Application)
            .WithMany()
            .HasForeignKey(r => r.ApplicationId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
