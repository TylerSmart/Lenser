using App.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace App.Data.Configurations;

public sealed class IngestionKeyConfiguration : IEntityTypeConfiguration<IngestionKey>
{
    public void Configure(EntityTypeBuilder<IngestionKey> builder)
    {
        builder.ToTable("IngestionKeys");

        builder.HasKey(k => k.Id);
        builder.Property(k => k.Id).ValueGeneratedNever();

        builder.Property(k => k.Name).IsRequired().HasMaxLength(120);
        builder.Property(k => k.KeyPrefix).IsRequired().HasMaxLength(24);
        builder.Property(k => k.KeyHash).IsRequired().HasMaxLength(64);
        builder.Property(k => k.AllowedOrigins).HasMaxLength(1000);
        builder.Property(k => k.CreatedBy).IsRequired().HasMaxLength(256);
        builder.Property(k => k.ModifiedBy).IsRequired().HasMaxLength(256);

        builder.HasIndex(k => k.KeyHash).IsUnique();
        builder.HasIndex(k => new { k.ApplicationId, k.CreatedAt });

        builder
            .HasOne(k => k.Application)
            .WithMany(a => a.IngestionKeys)
            .HasForeignKey(k => k.ApplicationId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
