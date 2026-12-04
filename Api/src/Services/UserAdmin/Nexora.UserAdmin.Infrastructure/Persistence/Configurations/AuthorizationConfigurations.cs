using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Nexora.UserAdmin.Domain.Authorization;
using Nexora.UserAdmin.Domain.Organizations;
using Nexora.UserAdmin.Domain.Users;

namespace Nexora.UserAdmin.Infrastructure.Persistence.Configurations;

internal sealed class PermissionConfiguration : IEntityTypeConfiguration<Permission>
{
    public void Configure(EntityTypeBuilder<Permission> builder)
    {
        builder.ToTable("permissions");
        builder.HasKey(p => p.Id);
        builder.Property(p => p.Id).ValueGeneratedNever();
        builder.Property(p => p.Key).HasMaxLength(Permission.KeyMaxLength).IsRequired();
        builder.HasIndex(p => p.Key).IsUnique();
        builder.Property(p => p.Module).HasMaxLength(Permission.SegmentMaxLength).IsRequired();
        builder.Property(p => p.Resource).HasMaxLength(Permission.SegmentMaxLength).IsRequired();
        builder.Property(p => p.Action).HasMaxLength(Permission.SegmentMaxLength).IsRequired();
        builder.Property(p => p.Description).HasMaxLength(Permission.DescriptionMaxLength).IsRequired();
        builder.Property(p => p.OwnerService).HasMaxLength(Permission.ServiceMaxLength).IsRequired();
        builder.Property(p => p.Active).HasDefaultValue(true).HasSentinel(true);
    }
}

internal sealed class PermissionCatalogRegistrationConfiguration : IEntityTypeConfiguration<PermissionCatalogRegistration>
{
    public void Configure(EntityTypeBuilder<PermissionCatalogRegistration> builder)
    {
        builder.ToTable("permission_catalog_registrations");
        builder.HasKey(r => r.ServiceName);
        builder.Property(r => r.ServiceName).HasMaxLength(Permission.ServiceMaxLength);
        builder.Property(r => r.CatalogHash).HasMaxLength(64).IsRequired();
    }
}

internal sealed class RoleConfiguration : IEntityTypeConfiguration<Role>
{
    public void Configure(EntityTypeBuilder<Role> builder)
    {
        builder.ToTable("roles");
        builder.HasKey(r => r.Id);
        builder.Property(r => r.Id).ValueGeneratedNever();
        builder.Property(r => r.Code).HasMaxLength(Role.CodeMaxLength).IsRequired();
        // Code is unique ignoring case: expression index on lower(code) created by migration CaseInsensitiveCodes
        // (EF Core cannot model expression indexes); repositories look codes up by lower(code).
        builder.Property(r => r.Name).HasMaxLength(Role.NameMaxLength).IsRequired();
        builder.Property(r => r.Description).HasMaxLength(Role.DescriptionMaxLength);
        builder.Property(r => r.IsSystem).HasDefaultValue(false);
        builder.Property(r => r.GrantsAll).HasDefaultValue(false);
        builder.Property(r => r.Active).HasDefaultValue(true).HasSentinel(true);
        builder.Property(r => r.RowVersion).IsRowVersion();
        AuditColumns.Map(builder);
        builder.HasMany(r => r.Permissions).WithOne().HasForeignKey(p => p.RoleId).OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(r => r.Permissions).UsePropertyAccessMode(PropertyAccessMode.Field).HasField("_permissions");
    }
}

internal sealed class RolePermissionConfiguration : IEntityTypeConfiguration<RolePermission>
{
    public void Configure(EntityTypeBuilder<RolePermission> builder)
    {
        builder.ToTable("role_permissions");
        builder.HasKey(p => new { p.RoleId, p.PermissionId });
        builder.HasOne<Permission>().WithMany().HasForeignKey(p => p.PermissionId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(p => p.GrantedAt).HasDefaultValueSql("now()");
        builder.Property(p => p.GrantedBy).HasMaxLength(100).IsRequired();
    }
}

internal sealed class UserRoleConfiguration : IEntityTypeConfiguration<UserRole>
{
    public void Configure(EntityTypeBuilder<UserRole> builder)
    {
        builder.ToTable("user_roles");
        builder.HasKey(r => r.Id);
        builder.Property(r => r.Id).ValueGeneratedNever();
        builder.HasOne<User>().WithMany().HasForeignKey(r => r.UserId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<Role>().WithMany().HasForeignKey(r => r.RoleId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<OrganizationUnit>().WithMany().HasForeignKey(r => r.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(r => new { r.UserId, r.RoleId, r.OrganizationId }).IsUnique();
        builder.HasIndex(r => r.RoleId);
        AuditColumns.Map(builder);
    }
}

internal sealed class UserDataScopeConfiguration : IEntityTypeConfiguration<UserDataScope>
{
    public void Configure(EntityTypeBuilder<UserDataScope> builder)
    {
        builder.ToTable("user_data_scopes");
        builder.HasKey(s => s.Id);
        builder.Property(s => s.Id).ValueGeneratedNever();
        builder.HasOne<User>().WithMany().HasForeignKey(s => s.UserId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<OrganizationUnit>().WithMany().HasForeignKey(s => s.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<OrganizationUnit>().WithMany().HasForeignKey(s => s.UnitId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(s => s.ScopeType).HasMaxLength(30).IsRequired();
        builder.Property(s => s.IncludeDescendants).HasDefaultValue(true);
        builder.Ignore(s => s.Key);

        // DataAccessScopes.md §1.1: unique (user, organisation, type, unit); a NULL unit (record scopes) counts as equal.
        builder.HasIndex(s => new { s.UserId, s.OrganizationId, s.ScopeType, s.UnitId }).IsUnique().AreNullsDistinct(false);
        builder.HasIndex(s => new { s.OrganizationId, s.ScopeType });
        AuditColumns.Map(builder);
    }
}

internal sealed class MenuItemConfiguration : IEntityTypeConfiguration<MenuItem>
{
    public void Configure(EntityTypeBuilder<MenuItem> builder)
    {
        builder.ToTable("menu_items");
        builder.HasKey(m => m.Id);
        builder.Property(m => m.Id).ValueGeneratedNever();
        builder.HasOne<MenuItem>().WithMany().HasForeignKey(m => m.ParentId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(m => m.Code).HasMaxLength(MenuItem.CodeMaxLength).IsRequired();
        // Code is unique ignoring case: expression index on lower(code) created by migration CaseInsensitiveCodes
        // (EF Core cannot model expression indexes); repositories look codes up by lower(code).
        builder.Property(m => m.Title).HasMaxLength(MenuItem.TitleMaxLength).IsRequired();
        builder.Property(m => m.Icon).HasMaxLength(MenuItem.IconMaxLength);
        builder.Property(m => m.Route).HasMaxLength(MenuItem.RouteMaxLength);
        builder.Property(m => m.PermissionKey).HasMaxLength(Permission.KeyMaxLength);
        builder.HasOne<Permission>().WithMany().HasForeignKey(m => m.PermissionKey).HasPrincipalKey(p => p.Key).OnDelete(DeleteBehavior.Restrict);
        builder.Property(m => m.SortOrder).HasDefaultValue(0);
        builder.Property(m => m.Active).HasDefaultValue(true).HasSentinel(true);
        builder.Property(m => m.RowVersion).IsRowVersion();
        AuditColumns.Map(builder);
    }
}
