using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SIMS.Domain.Entities.Accounting;
using SIMS.Domain.Entities.Bordereaux;

namespace SIMS.Infrastructure.Data.Configurations.Bordereaux;

public class BordereauxReportedItemConfiguration : IEntityTypeConfiguration<BordereauxReportedItem>
{
    public void Configure(EntityTypeBuilder<BordereauxReportedItem> builder)
    {
        builder.ToTable("bordereaux_reported_items");

        // The once-only guarantee: an invoice goes to a given carrier at most once.
        builder.HasIndex(x => new { x.CarrierId, x.InvoiceId }).IsUnique();
        builder.HasIndex(x => x.BordereauxRunId);
        builder.HasIndex(x => x.BordereauxProfileId);
        builder.HasIndex(x => x.PolicyTransactionId);

        // A submitted run is carrier evidence: never let a delete take its ledger rows.
        builder.HasOne(x => x.Run)
            .WithMany(r => r.ReportedItems)
            .HasForeignKey(x => x.BordereauxRunId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<Invoice>()
            .WithMany()
            .HasForeignKey(x => x.InvoiceId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
