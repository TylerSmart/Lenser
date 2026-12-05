using App.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace App.Data.Configurations;

public sealed class SourceMapArtifactConfiguration : IEntityTypeConfiguration<SourceMapArtifact>
{
    public void Configure(EntityTypeBuilder<SourceMapArtifact> builder)
    {
        builder.ToTable("SourceMapArtifacts");

        builder.HasKey(s => s.Id);
        builder.Property(s => s.Id).ValueGeneratedNever();

        builder.Property(s => s.AppVersion).IsRequired().HasMaxLength(100);
        builder.Property(s => s.MinifiedFilePath).IsRequired().HasMaxLength(500);
        builder.Property(s => s.Sha256Hash).IsRequired().HasMaxLength(64);
        builder.Property(s => s.StoragePath).IsRequired().HasMaxLength(1000);
        builder.Property(s => s.CreatedBy).IsRequired().HasMaxLength(256);
        builder.Property(s => s.ModifiedBy).IsRequired().HasMaxLength(256);

        builder
            .HasIndex(s => new
            {
                s.ApplicationId,
                s.AppVersion,
                s.MinifiedFilePath,
            })
            .IsUnique();

        builder
            .HasOne(s => s.Application)
            .WithMany(a => a.SourceMapArtifacts)
            .HasForeignKey(s => s.ApplicationId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
