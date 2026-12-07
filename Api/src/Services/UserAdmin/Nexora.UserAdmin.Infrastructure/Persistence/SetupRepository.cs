using Microsoft.EntityFrameworkCore;
using Nexora.UserAdmin.Application.Setup;
using Nexora.UserAdmin.Domain.Authorization;
using Nexora.UserAdmin.Domain.Users;

namespace Nexora.UserAdmin.Infrastructure.Persistence;

/// <summary>First-time setup persistence (TemporarySetupAccount.md).</summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class SetupRepository(UserAdminDbContext context) : ISetupRepository
{
    private static readonly string SystemAdministratorCodeLower = Role.SystemAdministratorCode.ToLowerInvariant();

    public Task<SetupState?> GetStateAsync(CancellationToken cancellationToken) =>
        context.SetupStates.FirstOrDefaultAsync(s => s.Id == SetupState.SingletonId, cancellationToken);

    public void Add(SetupState state) => context.SetupStates.Add(state);

    public async Task<bool> IsEmptyInstallationAsync(CancellationToken cancellationToken) =>
        !await context.OrganizationUnits.AnyAsync(cancellationToken) && !await context.Users.AnyAsync(cancellationToken);

    public Task<User?> GetSetupAccountAsync(CancellationToken cancellationToken) =>
        context.Users.Include(u => u.Organizations).FirstOrDefaultAsync(u => u.TemporarySetup, cancellationToken);

    public Task<bool> PermanentAdministratorReadyAsync(Guid setupAccountId, CancellationToken cancellationToken) =>
        context.Users.AnyAsync(
            u => u.Id != setupAccountId
                 && !u.TemporarySetup
                 && u.Active
                 && u.IdentityStatus == IdentityStatus.Provisioned
                 && u.LastLoginAt != null
                 && context.UserRoles.Any(r =>
                     r.UserId == u.Id
                     && u.Organizations.Any(o => o.OrganizationId == r.OrganizationId)
                     && context.Roles.Any(role => role.Id == r.RoleId && role.Active && role.Code.ToLower() == SystemAdministratorCodeLower)
                     && context.OrganizationUnits.Any(unit => unit.Id == r.OrganizationId && unit.Active)),
            cancellationToken);

    public void Remove(User user) => context.Users.Remove(user);
}
