using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Nexora.BuildingBlocks.Domain.Addresses;

namespace Nexora.BuildingBlocks.Infrastructure.Persistence;

/// <summary>
/// EF Core mapping of the reusable address tables (<c>address_types</c> with the standard types seeded, and
/// <c>addresses</c>) in the calling context's default schema. Each service that stores addresses calls
/// <see cref="ApplyNexoraAddressModel"/> and adds its own owner link table (e.g. <c>organization_unit_addresses</c>)
/// with foreign keys to <c>addresses.id</c> and <c>address_types.code</c>.
/// </summary>
public static class AddressModel
{
    public static ModelBuilder ApplyNexoraAddressModel(this ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.Entity<AddressType>(ConfigureType);
        modelBuilder.Entity<Address>(ConfigureAddress);
        return modelBuilder;
    }

    private static void ConfigureType(EntityTypeBuilder<AddressType> builder)
    {
        builder.ToTable("address_types");
        builder.HasKey(t => t.Code);
        builder.Property(t => t.Code).HasMaxLength(AddressType.CodeMaxLength);
        builder.Property(t => t.Name).HasMaxLength(AddressType.NameMaxLength).IsRequired();
        builder.Property(t => t.AppliesTo).HasMaxLength(AddressType.AppliesToMaxLength).IsRequired();
        builder.Property(t => t.Active).HasDefaultValue(true).HasSentinel(true);
        builder.HasData(AddressType.Standard.Select(t => new { t.Code, t.Name, t.AppliesTo, t.SortOrder, t.Active }));
    }

    private static void ConfigureAddress(EntityTypeBuilder<Address> builder)
    {
        builder.ToTable("addresses");
        builder.HasKey(a => a.Id);
        builder.Property(a => a.Id).ValueGeneratedNever();
        builder.Property(a => a.Line1).HasMaxLength(Address.LineMaxLength).IsRequired();
        builder.Property(a => a.Line2).HasMaxLength(Address.LineMaxLength);
        builder.Property(a => a.City).HasMaxLength(Address.CityMaxLength);
        builder.Property(a => a.Region).HasMaxLength(Address.RegionMaxLength);
        builder.Property(a => a.PostalCode).HasMaxLength(Address.PostalCodeMaxLength);
        builder.Property(a => a.CountryCode).HasColumnType("char(2)");
        builder.Property(a => a.CreatedAt).IsRequired();
        builder.Property(a => a.CreatedBy).HasMaxLength(100);
        builder.Property(a => a.ModifiedBy).HasMaxLength(100);
    }
}
