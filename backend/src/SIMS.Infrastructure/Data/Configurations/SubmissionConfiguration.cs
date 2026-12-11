using SIMS.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace SIMS.Infrastructure.Data.Configurations;

public class SubmissionConfiguration : IEntityTypeConfiguration<Submission>
{
    public void Configure(EntityTypeBuilder<Submission> builder)
    {
        builder.ToTable("submissions");
        builder.HasKey(s => s.Id);
        builder.Property(s => s.SubmissionNumber).IsRequired().HasMaxLength(50);
        builder.HasIndex(s => s.SubmissionNumber).IsUnique();
        builder.HasIndex(s => s.EndorsingPolicyId);
        builder.Property(s => s.DescriptionOfOperations).HasMaxLength(2000);
        builder.Property(s => s.QuotingLineOfBusiness).HasMaxLength(50);

        builder.HasOne(s => s.Insured).WithMany(i => i.Submissions)
            .HasForeignKey(s => s.InsuredId).OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(s => s.Agent).WithMany(a => a.Submissions)
            .HasForeignKey(s => s.AgentId).OnDelete(DeleteBehavior.SetNull);

        builder.HasOne(s => s.Underwriter).WithMany()
            .HasForeignKey(s => s.UnderwriterId).OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(s => s.AssistantUW).WithMany()
            .HasForeignKey(s => s.AssistantUWId).OnDelete(DeleteBehavior.SetNull);

        builder.HasOne(s => s.CreatedBy).WithMany()
            .HasForeignKey(s => s.CreatedById).OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(s => s.RenewingPolicy).WithMany(p => p.RenewalSubmissions)
            .HasForeignKey(s => s.RenewingPolicyId).OnDelete(DeleteBehavior.SetNull);
    }
}
