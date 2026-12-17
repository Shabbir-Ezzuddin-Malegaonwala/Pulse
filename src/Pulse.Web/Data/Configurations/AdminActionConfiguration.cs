using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Pulse.Web.Administration;

namespace Pulse.Web.Data.Configurations;

public sealed class AdminActionConfiguration : IEntityTypeConfiguration<AdminAction>
{
    public void Configure(EntityTypeBuilder<AdminAction> builder)
    {
        builder.ToTable("AdminAction");

        builder.Property(a => a.AdministratorEmail).HasMaxLength(256);
        builder.Property(a => a.TenantName).HasMaxLength(200);
        builder.Property(a => a.Detail).HasMaxLength(512);

        // No foreign key to Tenant on purpose: the record must survive the account being removed,
        // which is exactly the moment somebody will ask what happened to it.
        builder.HasIndex(a => a.At).IsDescending();
        builder.HasIndex(a => a.TenantId);
    }
}
