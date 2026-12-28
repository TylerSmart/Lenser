using App.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace App.Data.Configurations;

public sealed class AlarmSilenceWindowConfiguration : IEntityTypeConfiguration<AlarmSilenceWindow>
{
    public void Configure(EntityTypeBuilder<AlarmSilenceWindow> builder)
    {
        builder.ToTable("AlarmSilenceWindows");

        builder.HasKey(w => w.Id);
        builder.Property(w => w.Id).ValueGeneratedNever();

        builder.Property(w => w.Name).IsRequired().HasMaxLength(200);
        builder.Property(w => w.Reason).HasMaxLength(500);
        builder.Property(w => w.CreatedBy).IsRequired().HasMaxLength(256);
        builder.Property(w => w.ModifiedBy).IsRequired().HasMaxLength(256);

        builder.HasIndex(w => new { w.StartsAt, w.EndsAt });

        builder
            .HasOne(w => w.Application)
            .WithMany()
            .HasForeignKey(w => w.ApplicationId)
            .OnDelete(DeleteBehavior.NoAction);

        builder
            .HasOne(w => w.HostNode)
            .WithMany()
            .HasForeignKey(w => w.HostNodeId)
            .OnDelete(DeleteBehavior.NoAction);

        builder
            .HasOne(w => w.AlarmRule)
            .WithMany()
            .HasForeignKey(w => w.AlarmRuleId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
