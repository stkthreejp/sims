using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SIMS.Domain.Entities;

namespace SIMS.Infrastructure.Data.Configurations;

public class ClaimsHandlerConfiguration : IEntityTypeConfiguration<ClaimsHandler>
{
    public void Configure(EntityTypeBuilder<ClaimsHandler> builder)
    {
        builder.ToTable("claims_handlers");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Name).HasMaxLength(200).IsRequired();
        builder.Property(x => x.ContactName).HasMaxLength(200);
        builder.Property(x => x.Phone).HasMaxLength(50);
        builder.Property(x => x.TollFreePhone).HasMaxLength(50);
        builder.Property(x => x.Fax).HasMaxLength(50);
        builder.Property(x => x.Email).HasMaxLength(254);
        builder.Property(x => x.Website).HasMaxLength(300);
        builder.Property(x => x.AddressLine1).HasMaxLength(200);
        builder.Property(x => x.AddressLine2).HasMaxLength(200);
        builder.Property(x => x.City).HasMaxLength(100);
        builder.Property(x => x.State).HasMaxLength(2);
        builder.Property(x => x.ZipCode).HasMaxLength(20);
        builder.Property(x => x.ReportingInstructions).HasMaxLength(2000);
        builder.Property(x => x.Notes).HasMaxLength(1000);
        builder.HasIndex(x => new { x.Name, x.IsDeleted });
    }
}

public class ClaimsHandlerAssignmentConfiguration : IEntityTypeConfiguration<ClaimsHandlerAssignment>
{
    public void Configure(EntityTypeBuilder<ClaimsHandlerAssignment> builder)
    {
        builder.ToTable("claims_handler_assignments");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.State).HasMaxLength(2);
        builder.Property(x => x.Notes).HasMaxLength(1000);

        builder.HasIndex(x => new { x.ProgramConfigurationId, x.CarrierId, x.LineOfBusiness, x.State, x.IsDeleted })
            .HasDatabaseName("ix_claims_handler_assignment_scope");

        builder.HasOne(x => x.ClaimsHandler).WithMany(h => h.Assignments)
            .HasForeignKey(x => x.ClaimsHandlerId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(x => x.ProgramConfiguration).WithMany()
            .HasForeignKey(x => x.ProgramConfigurationId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(x => x.Carrier).WithMany()
            .HasForeignKey(x => x.CarrierId).OnDelete(DeleteBehavior.Restrict);
    }
}
