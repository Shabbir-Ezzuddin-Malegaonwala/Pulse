using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Pulse.Web.Domain;

namespace Pulse.Web.Data.Configurations;

public sealed class CheckResultConfiguration : IEntityTypeConfiguration<CheckResult>
{
    public void Configure(EntityTypeBuilder<CheckResult> builder)
    {
        builder.ToTable("CheckResult");
        builder.HasKey(r => new { r.CheckId, r.ScheduledFor });

        builder.Property(r => r.ErrorDetail).HasMaxLength(512);
        builder.Property(r => r.ObservedFrom).HasMaxLength(64).HasDefaultValue("local");

        builder.HasIndex(r => r.TenantId);
        builder.HasIndex(r => new { r.CheckId, r.ScheduledFor }).IsDescending(false, true);

        builder.HasOne<Check>()
            .WithMany()
            .HasForeignKey(r => r.CheckId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
