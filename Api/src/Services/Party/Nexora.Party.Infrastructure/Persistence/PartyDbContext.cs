using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Nexora.BuildingBlocks.Domain.Addresses;
using Nexora.BuildingBlocks.Infrastructure;
using Nexora.BuildingBlocks.Infrastructure.Persistence;
using Nexora.BuildingBlocks.Messaging.Idempotency;
using Nexora.Party.Domain.Kyc;
using Nexora.Party.Domain.Migration;
using Nexora.Party.Domain.Organizations;
using Nexora.Party.Domain.Parties;
using Wolverine.EntityFrameworkCore;
using PartyEntity = Nexora.Party.Domain.Parties.Party;

namespace Nexora.Party.Infrastructure.Persistence;

/// <summary>
/// Database of the Party service (<c>nexora_party</c>, schema <c>party</c>; Phase4_Database_Design.md §3). The service
/// connects as <see cref="RuntimeRole"/>; migrations run as the owner. Parties are company-level: the branch restriction is
/// applied by the repositories, not by data-scope query filters.
/// </summary>
public sealed class PartyDbContext(DbContextOptions<PartyDbContext> options) : DbContext(options)
{
    public const string Schema = "party";
    public const string WolverineSchema = "wolverine";
    public const string RuntimeRole = "nexora_party_app";

    public DbSet<PartyOrganization> Organizations => Set<PartyOrganization>();

    public DbSet<PartyEntity> Parties => Set<PartyEntity>();

    public DbSet<KycDocumentType> KycDocumentTypes => Set<KycDocumentType>();

    public DbSet<PartyKyc> PartyKyc => Set<PartyKyc>();

    public DbSet<PartyMigrationRun> Migrations => Set<PartyMigrationRun>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.ApplyNexoraAddressModel();
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(PartyDbContext).Assembly);
        modelBuilder.AddProcessedIntegrationEvents();
        modelBuilder.MapWolverineEnvelopeStorage(WolverineSchema);
    }
}

/// <summary>Used only by <c>dotnet ef</c>; never connects (no credentials in the connection string).</summary>
internal sealed class PartyDbContextDesignTimeFactory : IDesignTimeDbContextFactory<PartyDbContext>
{
    public PartyDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<PartyDbContext>();
        options.UseNexoraPostgres("Host=localhost;Database=nexora_party", typeof(PartyDbContext).Assembly.GetName().Name!);
        return new PartyDbContext(options.Options);
    }
}

internal sealed class PartyOrganizationConfiguration : IEntityTypeConfiguration<PartyOrganization>
{
    public void Configure(EntityTypeBuilder<PartyOrganization> builder)
    {
        builder.ToTable("organizations");
        builder.HasKey(o => o.Id);
        builder.Property(o => o.Id).ValueGeneratedNever();
        builder.Property(o => o.Code).HasMaxLength(PartyOrganization.CodeMaxLength).IsRequired();
        builder.Property(o => o.Name).HasMaxLength(PartyOrganization.NameMaxLength).IsRequired();
        builder.Property(o => o.BaseCurrencyCode).HasColumnType("char(3)");
        builder.Property(o => o.Path).HasMaxLength(PartyOrganization.PathMaxLength);
        builder.Property(o => o.IsFinancialEntity).HasDefaultValue(false);
        builder.Property(o => o.Active).HasDefaultValue(true).HasSentinel(true);
        builder.Property(o => o.LastEventAt).IsRequired();
        builder.HasIndex(o => o.Path).HasOperators("varchar_pattern_ops");
    }
}

/// <summary>Parties (design §3.4). The raw unique indexes and the trigram index are created in the migration.</summary>
internal sealed class PartyConfiguration : IEntityTypeConfiguration<PartyEntity>
{
    public void Configure(EntityTypeBuilder<PartyEntity> builder)
    {
        builder.ToTable("parties", t =>
        {
            t.HasCheckConstraint("ck_parties_type", "party_type IN ('Customer','Supplier','Both')");
            t.HasCheckConstraint("ck_parties_supplier_type",
                "(party_type = 'Customer' AND supplier_type IS NULL) OR (party_type <> 'Customer' AND supplier_type IN ('Trade','BullionDealer','JobWorker','Service'))");
            t.HasCheckConstraint("ck_parties_walk_in", "NOT is_walk_in OR (party_type = 'Customer' AND gstin IS NULL AND registration_type = 'Consumer')");
            t.HasCheckConstraint("ck_parties_walk_in_unit", "is_walk_in OR walk_in_unit_id IS NULL");
            t.HasCheckConstraint("ck_parties_walk_in_active", "NOT is_walk_in OR active");
            t.HasCheckConstraint("ck_parties_registration_type", "registration_type IN ('Registered','Composition','Unregistered','Consumer','Overseas')");
            t.HasCheckConstraint("ck_parties_gstin_format", "gstin IS NULL OR gstin ~ '^[0-9]{2}[A-Z]{5}[0-9]{4}[A-Z][1-9A-Z]Z[0-9A-Z]$'");
            t.HasCheckConstraint("ck_parties_pan_format", "pan IS NULL OR pan ~ '^[A-Z]{5}[0-9]{4}[A-Z]$'");
            t.HasCheckConstraint("ck_parties_pan_gstin", "gstin IS NULL OR pan IS NULL OR pan = substr(gstin, 3, 10)");
            t.HasCheckConstraint("ck_parties_state_gstin", "gstin IS NULL OR state_code = substr(gstin, 1, 2)");
            t.HasCheckConstraint("ck_parties_snapshot_version", "snapshot_version >= 1");
        });
        builder.HasKey(p => p.Id);
        builder.Property(p => p.Id).ValueGeneratedNever();
        builder.HasOne<PartyOrganization>().WithMany().HasForeignKey(p => p.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<PartyOrganization>().WithMany().HasForeignKey(p => p.WalkInUnitId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(p => p.Code).HasMaxLength(PartyEntity.CodeMaxLength).IsRequired();
        builder.Property(p => p.Name).HasMaxLength(PartyEntity.NameMaxLength).IsRequired();
        builder.Property(p => p.DisplayName).HasMaxLength(PartyEntity.NameMaxLength).IsRequired();
        builder.Property(p => p.PartyType).HasMaxLength(20).IsRequired();
        builder.Property(p => p.SupplierType).HasMaxLength(20);
        builder.Property(p => p.Category).HasMaxLength(PartyEntity.CategoryMaxLength);
        builder.Property(p => p.IsWalkIn).HasDefaultValue(false);
        builder.Property(p => p.Email).HasMaxLength(PartyEntity.EmailMaxLength);
        builder.Property(p => p.Mobile).HasMaxLength(PartyEntity.MobileMaxLength);
        builder.Property(p => p.Notes).HasMaxLength(PartyEntity.NotesMaxLength);
        builder.Property(p => p.RegistrationType).HasMaxLength(20).IsRequired().HasDefaultValue(RegistrationTypes.Unregistered).HasSentinel(RegistrationTypes.Unregistered);
        builder.Property(p => p.Gstin).HasMaxLength(15);
        builder.Property(p => p.Pan).HasMaxLength(10);
        builder.Property(p => p.StateCode).HasMaxLength(PartyEntity.StateCodeMaxLength);
        builder.Property(p => p.OtherTaxId).HasMaxLength(PartyEntity.OtherTaxIdMaxLength);
        builder.Property(p => p.SnapshotVersion).HasDefaultValue(1L).HasSentinel(0L);
        builder.Property(p => p.Active).HasDefaultValue(true).HasSentinel(true);
        builder.Property(p => p.RowVersion).IsRowVersion();
        builder.Property(p => p.CreatedAt).IsRequired();
        builder.Property(p => p.CreatedBy).HasMaxLength(100);
        builder.Property(p => p.ModifiedBy).HasMaxLength(100);
        builder.HasOne(p => p.Terms).WithOne().HasForeignKey<PartyTerms>(t => t.PartyId).OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(p => p.Terms).AutoInclude();
        builder.HasMany(p => p.Addresses).WithOne().HasForeignKey(a => a.PartyId).OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(p => p.Addresses).HasField("addresses").UsePropertyAccessMode(PropertyAccessMode.Field);
        builder.HasMany(p => p.ControlAccounts).WithOne().HasForeignKey(a => a.PartyId).OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(p => p.ControlAccounts).HasField("controlAccounts").UsePropertyAccessMode(PropertyAccessMode.Field);
        builder.HasMany(p => p.Contacts).WithOne().HasForeignKey(c => c.PartyId).OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(p => p.Contacts).HasField("contacts").UsePropertyAccessMode(PropertyAccessMode.Field);
        builder.HasMany(p => p.BranchAccess).WithOne().HasForeignKey(b => b.PartyId).OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(p => p.BranchAccess).HasField("branchAccess").UsePropertyAccessMode(PropertyAccessMode.Field);
        builder.Ignore(p => p.DefaultReceivableAccountId);
        builder.Ignore(p => p.DefaultPayableAccountId);
        builder.Ignore(p => p.BranchUnitIds);
        builder.Ignore(p => p.BillingAddress);
        builder.HasIndex(p => new { p.OrganizationId, p.PartyType, p.Active }).HasDatabaseName("ix_parties_organization_id_party_type_active");
        builder.HasIndex(p => new { p.OrganizationId, p.SupplierType }).HasFilter("supplier_type IS NOT NULL").HasDatabaseName("ix_parties_organization_id_supplier_type");
        builder.HasIndex(p => p.WalkInUnitId);
    }
}

internal sealed class PartyTermsConfiguration : IEntityTypeConfiguration<PartyTerms>
{
    public void Configure(EntityTypeBuilder<PartyTerms> builder)
    {
        builder.ToTable("party_terms", t =>
        {
            t.HasCheckConstraint("ck_party_terms_credit_days", "credit_days BETWEEN 0 AND 3650");
            t.HasCheckConstraint("ck_party_terms_credit_limit", "credit_limit IS NULL OR credit_limit >= 0");
            t.HasCheckConstraint("ck_party_terms_payment_mode", "default_payment_mode IS NULL OR default_payment_mode IN ('Cash','Card','Upi','BankTransfer','Cheque','Credit')");
            t.HasCheckConstraint("ck_party_terms_early_discount",
                "(early_discount_percent IS NULL) = (early_discount_days IS NULL) AND (early_discount_percent IS NULL OR (early_discount_percent > 0 AND early_discount_percent <= 100 AND early_discount_days BETWEEN 1 AND 365))");
        });
        builder.HasKey(t => t.PartyId);
        builder.Property(t => t.PartyId).ValueGeneratedNever();
        builder.Property(t => t.CreditDays).HasDefaultValue(0);
        builder.Property(t => t.CreditLimit).HasPrecision(19, 4);
        builder.Property(t => t.DefaultPaymentMode).HasMaxLength(20);
        builder.Property(t => t.EarlyDiscountPercent).HasPrecision(7, 4);
        builder.Property(t => t.RowVersion).IsRowVersion();
    }
}

internal sealed class PartyControlAccountConfiguration : IEntityTypeConfiguration<PartyControlAccount>
{
    public void Configure(EntityTypeBuilder<PartyControlAccount> builder)
    {
        builder.ToTable("party_control_accounts", t => t.HasCheckConstraint("ck_party_control_accounts_kind", "control_kind IN ('Receivable','Payable')"));
        builder.HasKey(a => a.Id);
        builder.Property(a => a.Id).ValueGeneratedNever();
        builder.Property(a => a.ControlKind).HasMaxLength(20).IsRequired();
        builder.Property(a => a.IsDefault).HasDefaultValue(false);
        builder.HasIndex(a => new { a.PartyId, a.ControlKind, a.LedgerAccountId }).IsUnique().HasDatabaseName("ux_party_control_accounts_account");
        builder.HasIndex(a => new { a.PartyId, a.ControlKind }).IsUnique().HasFilter("is_default").HasDatabaseName("ux_party_control_accounts_default");
        builder.HasIndex(a => a.LedgerAccountId);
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
        builder.HasIndex(l => new { l.PartyId, l.AddressTypeCode }).IsUnique().HasDatabaseName("ux_party_addresses_party_type");
        builder.Navigation(l => l.Address).AutoInclude();
    }
}

internal sealed class PartyContactConfiguration : IEntityTypeConfiguration<PartyContact>
{
    public void Configure(EntityTypeBuilder<PartyContact> builder)
    {
        builder.ToTable("party_contacts");
        builder.HasKey(c => c.Id);
        builder.Property(c => c.Id).ValueGeneratedNever();
        builder.Property(c => c.Name).HasMaxLength(PartyContact.NameMaxLength).IsRequired();
        builder.Property(c => c.Role).HasMaxLength(PartyContact.RoleMaxLength);
        builder.Property(c => c.Mobile).HasMaxLength(PartyEntity.MobileMaxLength);
        builder.Property(c => c.Email).HasMaxLength(PartyEntity.EmailMaxLength);
        builder.Property(c => c.IsPrimary).HasDefaultValue(false);
        builder.HasIndex(c => c.PartyId).IsUnique().HasFilter("is_primary").HasDatabaseName("ux_party_contacts_primary");
    }
}

internal sealed class PartyBranchAccessConfiguration : IEntityTypeConfiguration<PartyBranchAccess>
{
    public void Configure(EntityTypeBuilder<PartyBranchAccess> builder)
    {
        builder.ToTable("party_branch_access");
        builder.HasKey(b => new { b.PartyId, b.UnitId });
        builder.HasOne<PartyOrganization>().WithMany().HasForeignKey(b => b.UnitId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(b => b.UnitId);
    }
}

internal sealed class KycDocumentTypeConfiguration : IEntityTypeConfiguration<KycDocumentType>
{
    public void Configure(EntityTypeBuilder<KycDocumentType> builder)
    {
        builder.ToTable("kyc_document_types");
        builder.HasKey(t => t.Id);
        builder.Property(t => t.Id).ValueGeneratedNever();
        builder.Property(t => t.Code).HasMaxLength(KycDocumentType.CodeMaxLength).IsRequired();
        builder.Property(t => t.Name).HasMaxLength(KycDocumentType.NameMaxLength).IsRequired();
        builder.Property(t => t.NumberPattern).HasMaxLength(KycDocumentType.PatternMaxLength).IsRequired();
        builder.Property(t => t.StoreFullNumber).HasDefaultValue(true).HasSentinel(true);
        builder.Property(t => t.Active).HasDefaultValue(true).HasSentinel(true);
        builder.Property(t => t.RowVersion).IsRowVersion();
        builder.Property(t => t.CreatedBy).HasMaxLength(100);
        builder.Property(t => t.ModifiedBy).HasMaxLength(100);
    }
}

internal sealed class PartyKycConfiguration : IEntityTypeConfiguration<PartyKyc>
{
    public void Configure(EntityTypeBuilder<PartyKyc> builder)
    {
        builder.ToTable("party_kyc", t => t.HasCheckConstraint("ck_party_kyc_verified", "(verified_by IS NULL) = (verified_at IS NULL)"));
        builder.HasKey(k => k.Id);
        builder.Property(k => k.Id).ValueGeneratedNever();
        builder.HasOne<PartyEntity>().WithMany().HasForeignKey(k => k.PartyId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<KycDocumentType>().WithMany().HasForeignKey(k => k.KycTypeId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(k => k.Number).HasMaxLength(PartyKyc.NumberMaxLength).IsRequired();
        builder.Property(k => k.VerifiedBy).HasMaxLength(100);
        builder.Property(k => k.Active).HasDefaultValue(true).HasSentinel(true);
        builder.Property(k => k.RowVersion).IsRowVersion();
        builder.Property(k => k.CreatedBy).HasMaxLength(100);
        builder.Property(k => k.ModifiedBy).HasMaxLength(100);
        builder.Ignore(k => k.IsVerified);
        builder.HasIndex(k => new { k.PartyId, k.KycTypeId }).IsUnique().HasFilter("active").HasDatabaseName("ux_party_kyc_active_type");
        builder.HasIndex(k => k.PartyId);
    }
}

internal sealed class PartyMigrationRunConfiguration : IEntityTypeConfiguration<PartyMigrationRun>
{
    public void Configure(EntityTypeBuilder<PartyMigrationRun> builder)
    {
        builder.ToTable("party_migrations", t =>
        {
            t.HasCheckConstraint("ck_party_migrations_state", "state IN ('Pending','Running','Migrated','Failed')");
            t.HasCheckConstraint("ck_party_migrations_migrated", "state <> 'Migrated' OR checksum_matches");
        });
        builder.HasKey(r => r.OrganizationId);
        builder.Property(r => r.OrganizationId).ValueGeneratedNever();
        builder.HasOne<PartyOrganization>().WithMany().HasForeignKey(r => r.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(r => r.State).HasMaxLength(20).IsRequired();
        builder.Property(r => r.Differences).HasColumnType("jsonb");
        builder.Property(r => r.StartedBy).HasMaxLength(100);
        builder.Ignore(r => r.IsMigrated);
    }
}

/// <summary>Code sequences per company and side (design §3.10, DB-2): written only by raw SQL.</summary>
internal sealed class PartyCodeSequence
{
    public Guid OrganizationId { get; set; }

    public string SequenceKey { get; set; } = string.Empty;

    public long NextValue { get; set; }
}

internal sealed class PartyCodeSequenceConfiguration : IEntityTypeConfiguration<PartyCodeSequence>
{
    public void Configure(EntityTypeBuilder<PartyCodeSequence> builder)
    {
        builder.ToTable("party_code_sequences", t => t.HasCheckConstraint("ck_party_code_sequences_next", "next_value >= 1"));
        builder.HasKey(s => new { s.OrganizationId, s.SequenceKey });
        builder.Property(s => s.SequenceKey).HasMaxLength(30);
        builder.Property(s => s.NextValue).HasDefaultValue(1L);
        builder.HasOne<PartyOrganization>().WithMany().HasForeignKey(s => s.OrganizationId).OnDelete(DeleteBehavior.Restrict);
    }
}
