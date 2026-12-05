using App.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace App.Data.Configurations;

public sealed class ApplicationConfiguration : IEntityTypeConfiguration<Application>
{
    public void Configure(EntityTypeBuilder<Application> builder)
    {
        builder.ToTable("Applications");

        builder.HasKey(a => a.Id);
        builder.Property(a => a.Id).ValueGeneratedNever();

        builder.Property(a => a.Name).IsRequired().HasMaxLength(120);
        builder.Property(a => a.Slug).IsRequired().HasMaxLength(140);
        builder.Property(a => a.Description).HasMaxLength(500);
        builder.Property(a => a.CreatedBy).IsRequired().HasMaxLength(256);
        builder.Property(a => a.ModifiedBy).IsRequired().HasMaxLength(256);

        builder.HasIndex(a => a.Slug).IsUnique();
        builder.HasIndex(a => new { a.Name, a.Environment });
        builder.HasIndex(a => a.IsSystemSelfMonitor);
    }
}
