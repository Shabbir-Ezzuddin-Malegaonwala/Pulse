using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Pulse.Web.Domain;

namespace Pulse.Web.Data.Configurations;

public sealed class CheckScheduleConfiguration : IEntityTypeConfiguration<CheckSchedule>
{
    public void Configure(EntityTypeBuilder<CheckSchedule> builder)
    {
        builder.ToTable("CheckSchedule");
        builder.HasKey(s => s.CheckId);

        builder.HasIndex(s => s.NextRunAt);

        builder.HasOne(s => s.Check)
            .WithOne()
            .HasForeignKey<CheckSchedule>(s => s.CheckId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
