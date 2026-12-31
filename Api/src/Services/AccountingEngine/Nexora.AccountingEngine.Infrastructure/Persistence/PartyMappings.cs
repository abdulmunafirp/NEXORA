using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Nexora.AccountingEngine.Domain.Journals;
using Nexora.AccountingEngine.Domain.Organizations;
using Nexora.AccountingEngine.Domain.Parties;
using Nexora.BuildingBlocks.Domain.Addresses;

namespace Nexora.AccountingEngine.Infrastructure.Persistence;

/// <summary>Parties (Phase2B_Database_Design.md §3.4). <c>ux_parties_code_ci</c> is created in the migration (raw SQL).</summary>
internal sealed class PartyConfiguration : IEntityTypeConfiguration<Party>
{
    public void Configure(EntityTypeBuilder<Party> builder)
    {
        builder.ToTable("parties", t =>
        {
            t.HasCheckConstraint("ck_parties_type", "party_type IN ('Customer','Supplier','Both')");
            t.HasCheckConstraint("ck_parties_credit_days", "credit_days BETWEEN 0 AND 3650");
            t.HasCheckConstraint("ck_parties_accounts",
                "(party_type = 'Supplier' OR receivable_account_id IS NOT NULL) AND (party_type = 'Customer' OR payable_account_id IS NOT NULL)");
            t.HasCheckConstraint("ck_parties_supplier_type",
                "supplier_type IS NULL OR (party_type <> 'Customer' AND supplier_type IN ('Trade','BullionDealer','JobWorker','Service'))");
        });
        builder.HasKey(p => p.Id);
        builder.Property(p => p.Id).ValueGeneratedNever();
        builder.HasOne<AccountingOrganization>().WithMany().HasForeignKey(p => p.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(p => p.Code).HasMaxLength(Party.CodeMaxLength).IsRequired();
        builder.Property(p => p.Name).HasMaxLength(Party.NameMaxLength).IsRequired();
        builder.Property(p => p.PartyType).HasMaxLength(20).IsRequired();
        builder.Property(p => p.Category).HasMaxLength(Party.CategoryMaxLength);
        builder.Property(p => p.TaxId).HasMaxLength(Party.TaxIdMaxLength);
        builder.Property(p => p.Email).HasMaxLength(Party.EmailMaxLength);
        builder.Property(p => p.Phone).HasMaxLength(Party.PhoneMaxLength);
        builder.Property(p => p.Active).HasDefaultValue(true).HasSentinel(true);
        builder.Property(p => p.SupplierType).HasMaxLength(20);
        builder.Property(p => p.SnapshotVersion).HasDefaultValue(0L);
        builder.Property(p => p.RowVersion).IsRowVersion();
        builder.HasMany(p => p.Addresses).WithOne().HasForeignKey(a => a.PartyId).OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(p => p.Addresses).HasField("addresses").UsePropertyAccessMode(PropertyAccessMode.Field);
        builder.HasMany(p => p.ControlAccounts).WithOne().HasForeignKey(a => a.PartyId).OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(p => p.ControlAccounts).HasField("controlAccounts").UsePropertyAccessMode(PropertyAccessMode.Field);
        builder.HasIndex(p => new { p.OrganizationId, p.PartyType });
        builder.HasIndex(p => new { p.OrganizationId, p.Active });
        builder.Property(p => p.CreatedAt).IsRequired();
        builder.Property(p => p.CreatedBy).HasMaxLength(100);
        builder.Property(p => p.ModifiedBy).HasMaxLength(100);
    }
}

/// <summary>
/// Party-master mode per company (Phase4_Database_Design.md §4.2). A missing row means the Engine for a company that has
/// Phase 2B parties, the Party service otherwise; the trigger <c>party_master_modes_guard</c> keeps <c>PartyService</c> final.
/// </summary>
internal sealed class PartyMasterModeConfiguration : IEntityTypeConfiguration<PartyMasterMode>
{
    public void Configure(EntityTypeBuilder<PartyMasterMode> builder)
    {
        builder.ToTable("party_master_modes", t =>
        {
            t.HasCheckConstraint("ck_party_master_modes_mode", "mode IN ('Engine','PartyService')");
            t.HasCheckConstraint("ck_party_master_modes_switched", "(mode = 'PartyService') = (switched_at IS NOT NULL)");
        });
        builder.HasKey(m => m.OrganizationId);
        builder.Property(m => m.OrganizationId).ValueGeneratedNever();
        builder.HasOne<AccountingOrganization>().WithMany().HasForeignKey(m => m.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(m => m.Mode).HasMaxLength(20).IsRequired();
        builder.Ignore(m => m.IsPartyService);
    }
}

internal sealed class PartyAddressConfiguration : IEntityTypeConfiguration<PartyAddress>
{
    public void Configure(EntityTypeBuilder<PartyAddress> builder)
    {
        builder.ToTable("party_addresses");
        builder.HasKey(l => l.Id);
        builder.Property(l => l.Id).ValueGeneratedNever();
        builder.Property(l => l.AddressTypeCode).HasMaxLength(AddressType.CodeMaxLength).IsRequired();
        builder.HasOne<AddressType>().WithMany().HasForeignKey(l => l.AddressTypeCode).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(l => l.Address).WithOne().HasForeignKey<PartyAddress>(l => l.AddressId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(l => new { l.PartyId, l.AddressTypeCode }).IsUnique();
        builder.Navigation(l => l.Address).AutoInclude();
    }
}

/// <summary>
/// Receivable / payable accounts of a party (several per kind; the default is also kept on <c>parties</c>). Ledger accounts
/// live in Accounting Configuration, so <c>ledger_account_id</c> has no foreign key (checked through <c>AccountLookup</c>).
/// </summary>
internal sealed class PartyControlAccountConfiguration : IEntityTypeConfiguration<PartyControlAccount>
{
    public void Configure(EntityTypeBuilder<PartyControlAccount> builder)
    {
        builder.ToTable("party_control_accounts", t => t.HasCheckConstraint("ck_party_control_accounts_kind", "control_kind IN ('Receivable','Payable')"));
        builder.HasKey(a => a.Id);
        builder.Property(a => a.Id).ValueGeneratedNever();
        builder.Property(a => a.ControlKind).HasMaxLength(20).IsRequired();
        builder.HasIndex(a => new { a.PartyId, a.ControlKind, a.LedgerAccountId }).IsUnique();
        builder.HasIndex(a => a.LedgerAccountId);
    }
}

/// <summary>Open items (design §3.5): changed only by allocations and reversals (trigger <c>open_items_guard</c>).</summary>
internal sealed class OpenItemConfiguration : IEntityTypeConfiguration<OpenItem>
{
    public void Configure(EntityTypeBuilder<OpenItem> builder)
    {
        builder.ToTable("open_items", t =>
        {
            t.HasCheckConstraint("ck_open_items_kind", "kind IN ('Invoice','CreditNote','Advance','Opening')");
            t.HasCheckConstraint("ck_open_items_side", "side IN ('Dr','Cr')");
            t.HasCheckConstraint("ck_open_items_amounts", "original_amount > 0 AND open_amount >= 0 AND open_amount <= original_amount");
            t.HasCheckConstraint("ck_open_items_status", "status IN ('Open','PartlyAllocated','Settled','Reversed')");
            t.HasCheckConstraint("ck_open_items_status_amount", "status <> 'Settled' OR open_amount = 0");
            t.HasCheckConstraint("ck_open_items_change_version", "change_version >= 1");
        });
        builder.HasKey(i => i.Id);
        builder.Property(i => i.Id).ValueGeneratedNever();
        builder.HasOne<AccountingOrganization>().WithMany().HasForeignKey(i => i.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Party>().WithMany().HasForeignKey(i => i.PartyId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Journal>().WithMany().HasForeignKey(i => i.JournalId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<JournalLine>().WithMany().HasForeignKey(i => i.JournalLineId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(i => i.JournalNumber).HasMaxLength(50).IsRequired();
        builder.Property(i => i.Kind).HasMaxLength(20).IsRequired();
        builder.Property(i => i.Side).HasMaxLength(2).IsRequired();
        builder.Property(i => i.DocumentRef).HasMaxLength(50);
        builder.Property(i => i.OriginalAmount).HasPrecision(19, 4);
        builder.Property(i => i.OpenAmount).HasPrecision(19, 4);
        builder.Property(i => i.Status).HasMaxLength(20).IsRequired();
        builder.Property(i => i.CreatedBy).HasMaxLength(100).IsRequired();
        builder.Property(i => i.ChangeVersion).HasDefaultValue(1);
        builder.Property(i => i.RowVersion).IsRowVersion();
        builder.HasIndex(i => i.JournalLineId).IsUnique().HasDatabaseName("ux_open_items_journal_line_id");
        builder.HasIndex(i => new { i.OrganizationId, i.PartyId, i.LedgerAccountId, i.Status, i.DueDate }).HasDatabaseName("ix_open_items_party");
        builder.HasIndex(i => i.OrganizationUnitId);
        builder.HasIndex(i => i.JournalId);
        // Phase 4 C6 (Z4): allocation by document ref inside event postings looks the open item up by its reference.
        builder.HasIndex(i => new { i.OrganizationId, i.PartyId, i.LedgerAccountId, i.DocumentRef }).HasDatabaseName("ix_open_items_document_ref")
            .HasFilter("status IN ('Open', 'PartlyAllocated')");
    }
}
