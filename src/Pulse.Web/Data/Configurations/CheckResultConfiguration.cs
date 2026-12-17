using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Pulse.Web.Domain;

namespace Pulse.Web.Data.Configurations;

public sealed class CheckResultConfiguration : IEntityTypeConfiguration<CheckResult>
{
    public void Configure(EntityTypeBuilder<CheckResult> builder)
    {
        builder.ToTable("CheckResult", t =>
            t.HasCheckConstraint("ck_result_interval_positive", "\"IntervalSeconds\" > 0"));
        builder.HasKey(r => new { r.CheckId, r.ScheduledFor });

        builder.Property(r => r.ErrorDetail).HasMaxLength(512);
        builder.Property(r => r.ObservedFrom).HasMaxLength(64).HasDefaultValue("local");

        builder.HasIndex(r => r.TenantId);
        builder.HasIndex(r => new { r.CheckId, r.ScheduledFor }).IsDescending(false, true);

        // Restrict, not Cascade. A cascade made "delete this check" quietly mean "delete every
        // observation it ever produced, in one transaction" - up to a hundred million rows for a
        // large account, inside a request. Refusing the delete until the history is cleared makes the
        // caller do it in bounded batches, and makes forgetting to an error rather than a stall.
        builder.HasOne<Check>()
            .WithMany()
            .HasForeignKey(r => r.CheckId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
