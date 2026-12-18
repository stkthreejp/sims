using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SIMS.Domain.Entities;

namespace SIMS.Infrastructure.Data.Configurations;

public class NoticeRequirementRuleConfiguration : IEntityTypeConfiguration<NoticeRequirementRule>
{
    public void Configure(EntityTypeBuilder<NoticeRequirementRule> b)
    {
        b.ToTable("notice_requirement_rules");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.StateCode).HasColumnName("state_code").HasMaxLength(2).IsRequired();
        b.Property(x => x.NoticeType).HasColumnName("notice_type").HasConversion<string>().HasMaxLength(20);
        b.Property(x => x.ReasonScope).HasColumnName("reason_scope").HasConversion<string>().HasMaxLength(30);
        b.Property(x => x.LineOfBusiness).HasColumnName("line_of_business").HasConversion<string>().HasMaxLength(50);
        b.Property(x => x.MinimumNoticeDays).HasColumnName("minimum_notice_days");
        b.Property(x => x.MinimumMailingDays).HasColumnName("minimum_mailing_days");
        b.Property(x => x.Citation).HasColumnName("citation").HasMaxLength(500);
        b.Property(x => x.Notes).HasColumnName("notes").HasMaxLength(1000);
        b.Property(x => x.EffectiveDate).HasColumnName("effective_date");
        b.Property(x => x.ExpirationDate).HasColumnName("expiration_date");
        b.Property(x => x.IsActive).HasColumnName("is_active");
        b.Property(x => x.CreatedAt).HasColumnName("created_at");
        b.Property(x => x.UpdatedAt).HasColumnName("updated_at");
        b.Property(x => x.IsDeleted).HasColumnName("is_deleted");
        b.Property(x => x.DeletedAt).HasColumnName("deleted_at");
        b.HasIndex(x => new { x.StateCode, x.NoticeType });
    }
}
