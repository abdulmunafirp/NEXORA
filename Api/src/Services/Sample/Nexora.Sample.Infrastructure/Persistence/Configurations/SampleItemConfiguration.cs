using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Nexora.Sample.Domain.SampleItems;

namespace Nexora.Sample.Infrastructure.Persistence.Configurations;

internal sealed class SampleItemConfiguration : IEntityTypeConfiguration<SampleItem>
{
    public void Configure(EntityTypeBuilder<SampleItem> builder)
    {
        builder.ToTable("sample_items");
        builder.HasKey(item => item.Id);
        builder.Property(item => item.Id).ValueGeneratedNever();

        builder.Property(item => item.Name).HasMaxLength(SampleItem.NameMaxLength).IsRequired();
        builder.HasIndex(item => item.Name).IsUnique();

        builder.Property(item => item.Description).HasMaxLength(SampleItem.DescriptionMaxLength);
        builder.Property(item => item.Status).HasConversion<string>().HasMaxLength(20).IsRequired();

        builder.Property(item => item.CreatedAt).IsRequired();
        builder.Property(item => item.CreatedBy).HasMaxLength(100);
        builder.Property(item => item.ModifiedBy).HasMaxLength(100);
        builder.HasIndex(item => item.CreatedAt);

        // Data scope (DataAccessScopes.md §1.3): ids of User Administration organisation units (no FK across databases).
        builder.Property(item => item.OrganizationId).IsRequired();
        builder.Property(item => item.OrganizationUnitId).IsRequired();
        builder.Property(item => item.AssignedToUserId);
        builder.HasIndex(item => new { item.OrganizationId, item.OrganizationUnitId });

        // Optimistic concurrency using PostgreSQL's system column xmin.
        builder.Property<uint>("Version").IsRowVersion();
    }
}
