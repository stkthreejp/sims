using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SIMS.Domain.Entities;

namespace SIMS.Infrastructure.Data.Configurations;

public class BinderCapacityLimitConfiguration : IEntityTypeConfiguration<BinderCapacityLimit>
{
    public void Configure(EntityTypeBuilder<BinderCapacityLimit> builder)
    {
        builder.ToTable("binder_capacity_limits");

        builder.Property(x => x.StateCode).HasMaxLength(2);
        builder.Property(x => x.BinderReference).HasMaxLength(100);
        builder.Property(x => x.Notes).HasMaxLength(1000);
        builder.Property(x => x.PremiumLimit).HasPrecision(18, 2);
        builder.Property(x => x.WarnAtPercent).HasPrecision(5, 2);
        builder.Property(x => x.BlockAtPercent).HasPrecision(5, 2);
        builder.Property(x => x.PremiumBasis).HasConversion<int>();

        builder.HasIndex(x => new { x.ProgramCarrierLineOfBusinessId, x.StateCode, x.PeriodStart });
        builder.HasIndex(x => x.IsActive);
        builder.HasQueryFilter(x => !x.IsDeleted);

        builder.HasOne(x => x.ProgramCarrierLineOfBusiness)
            .WithMany()
            .HasForeignKey(x => x.ProgramCarrierLineOfBusinessId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
