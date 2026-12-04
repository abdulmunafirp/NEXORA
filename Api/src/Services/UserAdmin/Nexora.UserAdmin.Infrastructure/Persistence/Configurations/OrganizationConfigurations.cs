using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Nexora.BuildingBlocks.Domain.Addresses;
using Nexora.UserAdmin.Domain.Organizations;

namespace Nexora.UserAdmin.Infrastructure.Persistence.Configurations;

internal static class AuditColumns
{
    public static void Map<T>(EntityTypeBuilder<T> builder)
        where T : class, Nexora.BuildingBlocks.Domain.IAuditableEntity
    {
        builder.Property(e => e.CreatedAt).IsRequired();
        builder.Property(e => e.CreatedBy).HasMaxLength(100);
        builder.Property(e => e.ModifiedBy).HasMaxLength(100);
    }
}

internal sealed class OrganizationUnitTypeConfiguration : IEntityTypeConfiguration<OrganizationUnitType>
{
    public void Configure(EntityTypeBuilder<OrganizationUnitType> builder)
    {
        builder.ToTable("organization_unit_types");
        builder.HasKey(t => t.Id);
        builder.Property(t => t.Id).ValueGeneratedNever();
        builder.Property(t => t.Code).HasMaxLength(OrganizationRules.CodeMaxLength).IsRequired();
        // Code is unique ignoring case: expression index on lower(code) created by migration CaseInsensitiveCodes
        // (EF Core cannot model expression indexes); repositories look codes up by lower(code).
        builder.Property(t => t.Name).HasMaxLength(OrganizationRules.NameMaxLength).IsRequired();
        builder.Property(t => t.IsRoot).HasDefaultValue(false);
        builder.Property(t => t.IsFinancialEntity).HasDefaultValue(false);
        builder.Property(t => t.SortOrder).HasDefaultValue(0);
        builder.Property(t => t.Active).HasDefaultValue(true).HasSentinel(true);
        builder.Property(t => t.RowVersion).IsRowVersion();
        AuditColumns.Map(builder);

        builder.HasMany(t => t.AllowedParents).WithOne().HasForeignKey(p => p.TypeId).OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(t => t.AllowedParents).UsePropertyAccessMode(PropertyAccessMode.Field).HasField("_allowedParents");
    }
}

internal sealed class OrganizationUnitTypeParentConfiguration : IEntityTypeConfiguration<OrganizationUnitTypeParent>
{
    public void Configure(EntityTypeBuilder<OrganizationUnitTypeParent> builder)
    {
        builder.ToTable("organization_unit_type_parents");
        builder.HasKey(p => new { p.TypeId, p.ParentTypeId });
        builder.HasOne<OrganizationUnitType>().WithMany().HasForeignKey(p => p.ParentTypeId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class OrganizationUnitConfiguration : IEntityTypeConfiguration<OrganizationUnit>
{
    public void Configure(EntityTypeBuilder<OrganizationUnit> builder)
    {
        builder.ToTable("organization_units");
        builder.HasKey(u => u.Id);
        builder.Property(u => u.Id).ValueGeneratedNever();
        builder.HasOne<OrganizationUnitType>().WithMany().HasForeignKey(u => u.TypeId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<OrganizationUnit>().WithMany().HasForeignKey(u => u.ParentId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(u => u.Code).HasMaxLength(OrganizationRules.CodeMaxLength).IsRequired();
        // Code is unique ignoring case: expression index on lower(code) created by migration CaseInsensitiveCodes
        // (EF Core cannot model expression indexes); repositories look codes up by lower(code).
        builder.Property(u => u.Name).HasMaxLength(OrganizationRules.NameMaxLength).IsRequired();
        builder.Property(u => u.LegalName).HasMaxLength(OrganizationRules.LegalNameMaxLength);
        builder.Property(u => u.RegistrationNumber).HasMaxLength(OrganizationRules.RegistrationNumberMaxLength);
        builder.Property(u => u.BaseCurrencyCode).HasColumnType("char(3)");
        builder.HasOne<Currency>().WithMany().HasForeignKey(u => u.BaseCurrencyCode).OnDelete(DeleteBehavior.Restrict);
        builder.Property(u => u.CurrencyLocked).HasDefaultValue(false);
        builder.HasMany(u => u.Addresses).WithOne().HasForeignKey(a => a.OrganizationUnitId).OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(u => u.Addresses).UsePropertyAccessMode(PropertyAccessMode.Field);
        builder.Property(u => u.Path).HasMaxLength(1000).IsRequired();
        builder.HasIndex(u => u.Path).HasOperators("varchar_pattern_ops");
        builder.Property(u => u.Depth).HasDefaultValue(0);
        builder.Property(u => u.Active).HasDefaultValue(true).HasSentinel(true);
        builder.Property(u => u.RowVersion).IsRowVersion();
        AuditColumns.Map(builder);
    }
}

internal sealed class CurrencyConfiguration : IEntityTypeConfiguration<Currency>
{
    public void Configure(EntityTypeBuilder<Currency> builder)
    {
        builder.ToTable("currencies");
        builder.HasKey(c => c.Code);
        builder.Property(c => c.Code).HasColumnType("char(3)");
        builder.Property(c => c.Name).HasMaxLength(100).IsRequired();
        builder.Property(c => c.MinorUnits).HasDefaultValue((short)2);
        builder.Property(c => c.Active).HasDefaultValue(true).HasSentinel(true);
    }
}

/// <summary>
/// Organisation unit ↔ address link (next_step.md 2026-11-21, NS2-2): foreign keys to the unit (cascade), the reusable
/// <c>addresses</c> row (cascade from the address) and the <c>address_types</c> code (restrict); one address per type
/// per unit, one link per address.
/// </summary>
internal sealed class OrganizationUnitAddressConfiguration : IEntityTypeConfiguration<OrganizationUnitAddress>
{
    public void Configure(EntityTypeBuilder<OrganizationUnitAddress> builder)
    {
        builder.ToTable("organization_unit_addresses");
        builder.HasKey(l => l.Id);
        builder.Property(l => l.Id).ValueGeneratedNever();
        builder.Property(l => l.AddressTypeCode).HasMaxLength(AddressType.CodeMaxLength).IsRequired();
        builder.HasOne<AddressType>().WithMany().HasForeignKey(l => l.AddressTypeCode).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(l => l.Address).WithOne().HasForeignKey<OrganizationUnitAddress>(l => l.AddressId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(l => new { l.OrganizationUnitId, l.AddressTypeCode }).IsUnique();
        builder.Navigation(l => l.Address).AutoInclude();
    }
}
