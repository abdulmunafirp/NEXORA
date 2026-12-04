using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Nexora.BuildingBlocks.Domain;
using Nexora.Configuration.Domain.Settings;

namespace Nexora.Configuration.Infrastructure.Persistence;

internal sealed class SettingDefinitionConfiguration : IEntityTypeConfiguration<SettingDefinition>
{
    public void Configure(EntityTypeBuilder<SettingDefinition> builder)
    {
        builder.ToTable("setting_definitions");
        builder.HasKey(d => d.Id);
        builder.Property(d => d.Id).ValueGeneratedNever();
        builder.Property(d => d.Key).HasMaxLength(SettingDefinition.KeyMaxLength).IsRequired();
        builder.HasIndex(d => d.Key).IsUnique();
        builder.Property(d => d.Module).HasMaxLength(SettingDefinition.ModuleMaxLength).IsRequired();
        builder.Property(d => d.OwnerService).HasMaxLength(SettingDefinition.ServiceMaxLength).IsRequired();
        builder.Property(d => d.DataType).HasMaxLength(30).IsRequired();
        builder.Property(d => d.Validation).HasColumnType("jsonb");
        builder.Property(d => d.DefaultValue).HasColumnType("jsonb").IsRequired();
        builder.Property(d => d.AllowGlobal).HasDefaultValue(true);
        builder.Property(d => d.AllowOrganization).HasDefaultValue(true);
        builder.Property(d => d.Description).HasMaxLength(SettingDefinition.DescriptionMaxLength).IsRequired();
        builder.Property(d => d.Active).HasDefaultValue(true).HasSentinel(true);
        builder.Property(d => d.RowVersion).IsRowVersion();
        AuditColumns.Map(builder);
    }
}

internal sealed class SettingValueConfiguration : IEntityTypeConfiguration<SettingValue>
{
    public void Configure(EntityTypeBuilder<SettingValue> builder)
    {
        builder.ToTable("setting_values");
        builder.HasKey(v => v.Id);
        builder.Property(v => v.Id).ValueGeneratedNever();
        builder.HasOne<SettingDefinition>().WithMany().HasForeignKey(v => v.DefinitionId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(v => v.Scope).HasMaxLength(30).IsRequired();
        builder.Property(v => v.Value).HasColumnType("jsonb").IsRequired();
        builder.Property(v => v.RowVersion).IsRowVersion();
        AuditColumns.Map(builder);

        // ConfigurationSettings.md §1.2: unique (definition, scope, organisation), NULL organisation (global) not distinct.
        builder.HasIndex(v => new { v.DefinitionId, v.Scope, v.OrganizationId }).IsUnique().AreNullsDistinct(false);
        builder.HasIndex(v => v.OrganizationId);
        builder.ToTable(t => t.HasCheckConstraint("ck_setting_values_scope", "(scope = 'Global' AND organization_id IS NULL) OR (scope = 'Organization' AND organization_id IS NOT NULL)"));
    }
}

internal sealed class SettingCatalogRegistrationConfiguration : IEntityTypeConfiguration<SettingCatalogRegistration>
{
    public void Configure(EntityTypeBuilder<SettingCatalogRegistration> builder)
    {
        builder.ToTable("setting_catalog_registrations");
        builder.HasKey(r => r.ServiceName);
        builder.Property(r => r.ServiceName).HasMaxLength(SettingDefinition.ServiceMaxLength);
        builder.Property(r => r.CatalogHash).HasMaxLength(64).IsRequired();
    }
}

internal sealed class KnownOrganizationConfiguration : IEntityTypeConfiguration<KnownOrganization>
{
    public void Configure(EntityTypeBuilder<KnownOrganization> builder)
    {
        builder.ToTable("organization_states");
        builder.HasKey(o => o.OrganizationId);
        builder.Property(o => o.OrganizationId).ValueGeneratedNever();
    }
}

/// <summary>The standard audit columns (Phase1_Overview §4.1).</summary>
internal static class AuditColumns
{
    public static void Map<T>(EntityTypeBuilder<T> builder)
        where T : class, IAuditableEntity
    {
        builder.Property(e => e.CreatedAt).IsRequired();
        builder.Property(e => e.CreatedBy).HasMaxLength(100);
        builder.Property(e => e.ModifiedBy).HasMaxLength(100);
    }
}
