using App.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace App.Data.Configurations;

public sealed class NotificationDeliveryLogConfiguration
    : IEntityTypeConfiguration<NotificationDeliveryLog>
{
    public void Configure(EntityTypeBuilder<NotificationDeliveryLog> builder)
    {
        builder.HasKey(l => l.Id);

        builder.Property(l => l.Subject).IsRequired().HasMaxLength(500);
        builder.Property(l => l.MessageBody).IsRequired().HasMaxLength(4000);
        builder.Property(l => l.ResponseSummary).HasMaxLength(500);

        builder.HasIndex(l => new { l.ChannelId, l.DeliveredAt });
        builder.HasIndex(l => l.DeliveredAt);

        builder
            .HasOne(l => l.Channel)
            .WithMany(c => c.DeliveryLogs)
            .HasForeignKey(l => l.ChannelId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
