using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Pulse.Web.Domain;

namespace Pulse.Web.Data.Configurations;

public sealed class IncidentConfiguration : IEntityTypeConfiguration<Incident>
{
    public void Configure(EntityTypeBuilder<Incident> builder)
    {
        builder.ToTable("Incident");

        builder.Property(i => i.AcknowledgedBy).HasMaxLength(256);
        builder.Property(i => i.AcknowledgedNote).HasMaxLength(512);

        builder.HasIndex(i => i.TenantId);
        builder.HasIndex(i => new { i.TenantId, i.StartedAt }).IsDescending(false, true);
        builder.HasIndex(i => new { i.CheckId, i.ResolvedAt });
        builder.HasIndex(i => i.CheckId).IsUnique().HasFilter("\"ResolvedAt\" IS NULL");

        builder.HasOne(i => i.Check)
            .WithMany()
            .HasForeignKey(i => i.CheckId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
