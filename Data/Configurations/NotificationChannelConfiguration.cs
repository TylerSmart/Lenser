using App.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace App.Data.Configurations;

public sealed class NotificationChannelConfiguration : IEntityTypeConfiguration<NotificationChannel>
{
    public void Configure(EntityTypeBuilder<NotificationChannel> builder)
    {
        builder.HasKey(c => c.Id);

        builder.Property(c => c.Name).IsRequired().HasMaxLength(150);
        builder.Property(c => c.EndpointUrl).HasMaxLength(1000);
        builder.Property(c => c.AccessTokenOrKey).HasMaxLength(500);
        builder.Property(c => c.RecipientOrUserKey).HasMaxLength(320);
        builder.Property(c => c.SmtpHost).HasMaxLength(255);
        builder.Property(c => c.SmtpUsername).HasMaxLength(255);
        builder.Property(c => c.SmtpFromAddress).HasMaxLength(320);
        builder.Property(c => c.LastDeliveryStatus).HasMaxLength(500);
        builder.Property(c => c.CreatedBy).HasMaxLength(256);
        builder.Property(c => c.ModifiedBy).HasMaxLength(256);

        builder.HasIndex(c => new { c.IsEnabled, c.MinSeverity });
    }
}
