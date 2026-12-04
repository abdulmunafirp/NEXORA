using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Nexora.AccountingConfig.Domain.Organizations;

namespace Nexora.AccountingConfig.Infrastructure.Persistence;

/// <summary>Organisation projection (Phase2A_Database_Design.md §2.4). Not auditable; changed only by events and on-demand reads.</summary>
internal sealed class AccountingOrganizationConfiguration : IEntityTypeConfiguration<AccountingOrganization>
{
    public void Configure(EntityTypeBuilder<AccountingOrganization> builder)
    {
        builder.ToTable("organizations");
        builder.HasKey(o => o.Id);
        builder.Property(o => o.Id).ValueGeneratedNever();
        builder.Property(o => o.Code).HasMaxLength(AccountingOrganization.CodeMaxLength).IsRequired();
        builder.Property(o => o.Name).HasMaxLength(AccountingOrganization.NameMaxLength).IsRequired();
        builder.Property(o => o.BaseCurrencyCode).HasColumnType("char(3)");
        builder.Property(o => o.Path).HasMaxLength(AccountingOrganization.PathMaxLength);
        builder.Property(o => o.IsFinancialEntity).HasDefaultValue(false);
        builder.Property(o => o.Active).HasDefaultValue(true).HasSentinel(true);
        builder.Property(o => o.LastEventAt).IsRequired();
        builder.HasIndex(o => o.Path).HasOperators("varchar_pattern_ops");
    }
}
