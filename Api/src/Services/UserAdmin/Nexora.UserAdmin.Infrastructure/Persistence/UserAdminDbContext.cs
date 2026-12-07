using Microsoft.EntityFrameworkCore;
using Nexora.BuildingBlocks.Infrastructure.Persistence;
using Nexora.BuildingBlocks.Messaging.Idempotency;
using Nexora.UserAdmin.Domain.Authorization;
using Nexora.UserAdmin.Domain.Organizations;
using Nexora.UserAdmin.Domain.Users;
using Wolverine.EntityFrameworkCore;

namespace Nexora.UserAdmin.Infrastructure.Persistence;

/// <summary>
/// Database of the User Administration service (<c>nexora_useradmin</c>). It holds two modules with separate folders
/// (D2): Organizations and Users. Each module reads only its own tables; cross-module access goes through
/// application interfaces (<c>IOrganizationLookup</c>, <c>IOrganizationAssignmentCheck</c>).
/// </summary>
public sealed class UserAdminDbContext(DbContextOptions<UserAdminDbContext> options) : DbContext(options)
{
    public const string Schema = "useradmin";
    public const string WolverineSchema = "wolverine";

    public DbSet<OrganizationUnitType> OrganizationUnitTypes => Set<OrganizationUnitType>();

    public DbSet<OrganizationUnit> OrganizationUnits => Set<OrganizationUnit>();

    public DbSet<Currency> Currencies => Set<Currency>();

    public DbSet<User> Users => Set<User>();

    public DbSet<UserOrganization> UserOrganizations => Set<UserOrganization>();

    public DbSet<UserAvatar> UserAvatars => Set<UserAvatar>();

    public DbSet<Permission> Permissions => Set<Permission>();

    public DbSet<PermissionCatalogRegistration> PermissionCatalogRegistrations => Set<PermissionCatalogRegistration>();

    public DbSet<Role> Roles => Set<Role>();

    public DbSet<UserRole> UserRoles => Set<UserRole>();

    public DbSet<MenuItem> MenuItems => Set<MenuItem>();

    public DbSet<UserDataScope> UserDataScopes => Set<UserDataScope>();

    public DbSet<SetupState> SetupStates => Set<SetupState>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(UserAdminDbContext).Assembly);
        modelBuilder.ApplyNexoraAddressModel();
        modelBuilder.AddProcessedIntegrationEvents();
        modelBuilder.MapWolverineEnvelopeStorage(WolverineSchema);
    }
}
