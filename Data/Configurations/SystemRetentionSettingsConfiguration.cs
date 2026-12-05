using App.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace App.Data.Configurations;

public sealed class SystemRetentionSettingsConfiguration
    : IEntityTypeConfiguration<SystemRetentionSettings>
{
    public void Configure(EntityTypeBuilder<SystemRetentionSettings> builder)
    {
        builder.ToTable("SystemRetentionSettings");

        builder.HasKey(s => s.Id);
        builder.Property(s => s.Id).ValueGeneratedNever();

        builder.Property(s => s.CreatedBy).IsRequired().HasMaxLength(256);
        builder.Property(s => s.ModifiedBy).IsRequired().HasMaxLength(256);
    }
}
