using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SIMS.Domain.Entities;

namespace SIMS.Infrastructure.Data.Configurations;

public class QuoteUWWriteupConditionConfiguration : IEntityTypeConfiguration<QuoteUWWriteupCondition>
{
    public void Configure(EntityTypeBuilder<QuoteUWWriteupCondition> builder)
    {
        builder.ToTable("quote_uw_writeup_conditions");
        builder.HasKey(c => c.Id);

        builder.Property(c => c.Id).HasColumnName("id");
        builder.Property(c => c.CreatedAt).HasColumnName("created_at");
        builder.Property(c => c.UpdatedAt).HasColumnName("updated_at");
        builder.Property(c => c.IsDeleted).HasColumnName("is_deleted");
        builder.Property(c => c.DeletedAt).HasColumnName("deleted_at");

        builder.Property(c => c.WriteupId).HasColumnName("writeup_id");
        builder.Property(c => c.Text).HasColumnName("text").HasMaxLength(1000);
        builder.Property(c => c.Required).HasColumnName("required");
        builder.Property(c => c.Satisfied).HasColumnName("satisfied");
        builder.Property(c => c.SortOrder).HasColumnName("sort_order");
        builder.Property(c => c.DueDate).HasColumnName("due_date");
        builder.Property(c => c.SatisfiedAt).HasColumnName("satisfied_at");
        builder.Property(c => c.SatisfiedById).HasColumnName("satisfied_by_id");
        builder.Property(c => c.SatisfiedByName).HasColumnName("satisfied_by_name").HasMaxLength(200);
        builder.Property(c => c.ClearanceNote).HasColumnName("clearance_note").HasMaxLength(1000);

        builder.HasIndex(c => c.WriteupId);

        builder.HasOne(c => c.Writeup).WithMany(w => w.Conditions)
            .HasForeignKey(c => c.WriteupId).OnDelete(DeleteBehavior.Cascade);
    }
}
