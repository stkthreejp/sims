using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SIMS.Domain.Entities.Accounting;

namespace SIMS.Infrastructure.Data.Configurations.Accounting;

public class CreditNoteApplicationConfiguration : IEntityTypeConfiguration<CreditNoteApplication>
{
    public void Configure(EntityTypeBuilder<CreditNoteApplication> builder)
    {
        builder.ToTable("credit_note_applications");
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Amount).HasColumnType("numeric(19,4)");
        builder.Property(e => e.Reason).HasMaxLength(200);

        builder.HasOne(e => e.CreditInvoice)
            .WithMany()
            .HasForeignKey(e => e.CreditInvoiceId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(e => e.Invoice)
            .WithMany()
            .HasForeignKey(e => e.InvoiceId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(e => e.CreditInvoiceId);
        builder.HasIndex(e => e.InvoiceId);
    }
}
