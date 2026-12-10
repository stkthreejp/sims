using System.Text.Json;
using SIMS.Domain.Entities;
using SIMS.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace SIMS.Infrastructure.Data.Configurations;

public class WorkflowEmailActionConfiguration : IEntityTypeConfiguration<WorkflowEmailAction>
{
    public void Configure(EntityTypeBuilder<WorkflowEmailAction> builder)
    {
        builder.ToTable("workflow_email_actions");
        builder.HasKey(a => a.Id);

        builder.Property(a => a.Name).IsRequired().HasMaxLength(200);
        builder.Property(a => a.TriggerCondition).HasMaxLength(500);
        builder.Property(a => a.ToRecipients).IsRequired().HasMaxLength(1000);
        builder.Property(a => a.CcRecipients).HasMaxLength(1000);
        builder.Property(a => a.ReplyTo).HasMaxLength(320);
        builder.Property(a => a.SendDateFormula).HasMaxLength(200);
        builder.Property(a => a.Purpose).HasConversion<int>();
        builder.Property(a => a.SendMode).HasConversion<int>();

        builder.Property(a => a.AttachmentTemplateIds)
            .HasConversion(
                v => JsonSerializer.Serialize(v, (JsonSerializerOptions?)null),
                v => JsonSerializer.Deserialize<List<Guid>>(v, (JsonSerializerOptions?)null) ?? new List<Guid>())
            .HasColumnType("jsonb");
        builder.Property(a => a.AttachmentTemplateIds).Metadata.SetValueComparer(new ValueComparer<List<Guid>>(
            (x, y) => x != null && y != null && x.SequenceEqual(y),
            v => v.Aggregate(0, (h, g) => HashCode.Combine(h, g.GetHashCode())),
            v => v.ToList()));

        builder.Property(a => a.AttachExistingDocumentTypes)
            .HasConversion(
                v => JsonSerializer.Serialize(v, (JsonSerializerOptions?)null),
                v => JsonSerializer.Deserialize<List<string>>(v, (JsonSerializerOptions?)null) ?? new List<string>())
            .HasColumnType("jsonb");
        builder.Property(a => a.AttachExistingDocumentTypes).Metadata.SetValueComparer(new ValueComparer<List<string>>(
            (x, y) => x != null && y != null && x.SequenceEqual(y),
            v => v.Aggregate(0, (h, s) => HashCode.Combine(h, s.GetHashCode())),
            v => v.ToList()));

        builder.HasOne(a => a.WorkflowTemplate)
            .WithMany(t => t.EmailActions)
            .HasForeignKey(a => a.WorkflowTemplateId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne(a => a.EmailTemplate)
            .WithMany()
            .HasForeignKey(a => a.EmailTemplateId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(a => new { a.WorkflowTemplateId, a.StepOrder });
    }
}

public class AutomatedEmailConfiguration : IEntityTypeConfiguration<AutomatedEmail>
{
    public void Configure(EntityTypeBuilder<AutomatedEmail> builder)
    {
        builder.ToTable("automated_emails");
        builder.HasKey(e => e.Id);

        builder.Property(e => e.EventName).IsRequired().HasMaxLength(200);
        builder.Property(e => e.EntityType).HasConversion<int>();
        builder.Property(e => e.Status).HasConversion<int>();
        builder.Property(e => e.Note).HasMaxLength(2000);

        builder.HasOne(e => e.WorkflowEmailAction)
            .WithMany()
            .HasForeignKey(e => e.WorkflowEmailActionId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(e => e.OutboundCommunication)
            .WithMany()
            .HasForeignKey(e => e.OutboundCommunicationId)
            .OnDelete(DeleteBehavior.SetNull)
            .IsRequired(false);

        builder.HasIndex(e => new { e.Status, e.DueAt });
        builder.HasIndex(e => new { e.WorkflowEmailActionId, e.EntityId });
        builder.HasIndex(e => e.PolicyId);
        builder.HasIndex(e => e.PolicyTransactionId);
    }
}
