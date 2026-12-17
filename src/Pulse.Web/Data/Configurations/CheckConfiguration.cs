using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Pulse.Web.Domain;

namespace Pulse.Web.Data.Configurations;

public sealed class CheckConfiguration : IEntityTypeConfiguration<Check>
{
    public void Configure(EntityTypeBuilder<Check> builder)
    {
        builder.ToTable("Check", t =>
        {
            t.HasCheckConstraint(
                "ck_check_timeout_bounds",
                "\"TimeoutMs\" BETWEEN 1000 AND 60000 AND \"TimeoutMs\" <= \"IntervalSeconds\" * 1000");
            t.HasCheckConstraint("ck_check_interval_range", "\"IntervalSeconds\" BETWEEN 30 AND 3600");
            // Both ends. SPEC-04 C-04 and the form both say 1 to 100, but only the form enforced the
            // upper one - and an unbounded threshold is a silent way to switch off alerting entirely,
            // because an outage that needs a million failures is never confirmed.
            t.HasCheckConstraint("ck_check_threshold_range", "\"FailureThreshold\" BETWEEN 1 AND 100");
            t.HasCheckConstraint(
                "ck_check_kind_shape",
                $"""
                ("Kind" = {(int)CheckKind.Http} AND "Scheme" IS NOT NULL)
                OR ("Kind" = {(int)CheckKind.Tcp} AND "Port" IS NOT NULL AND "Scheme" IS NULL AND "Path" IS NULL)
                """);
        });

        builder.Property(c => c.Host).HasMaxLength(255);
        builder.Property(c => c.Path).HasMaxLength(2048);

        builder.HasIndex(c => c.TenantId);
        builder.HasIndex(c => c.SiteId);

        builder.HasOne(c => c.Site)
            .WithMany(s => s.Checks)
            .HasForeignKey(c => c.SiteId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
