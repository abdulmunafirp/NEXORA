using Nexora.UserAdmin.Domain.Users;

namespace Nexora.UserAdmin.Application.Setup;

/// <summary>
/// Persistence for the one-time first-installation setup (TemporarySetupAccount.md). Kept apart from
/// <see cref="Users.IUserRepository"/> so the existing user module is unchanged.
/// </summary>
public interface ISetupRepository
{
    /// <summary>The single setup marker row, or <c>null</c> when setup never started on this installation.</summary>
    Task<SetupState?> GetStateAsync(CancellationToken cancellationToken);

    void Add(SetupState state);

    /// <summary>Whether the installation holds no organisation unit (active or not) and no user at all.</summary>
    Task<bool> IsEmptyInstallationAsync(CancellationToken cancellationToken);

    /// <summary>The temporary setup account with its organisation assignments, or <c>null</c>.</summary>
    Task<User?> GetSetupAccountAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Whether a permanent System Administrator is ready (decision D3): an active user other than
    /// <paramref name="setupAccountId"/>, not a setup account, provisioned in Identity and signed in at least once,
    /// holding the active System Administrator role in an active organisation it is assigned to.
    /// </summary>
    Task<bool> PermanentAdministratorReadyAsync(Guid setupAccountId, CancellationToken cancellationToken);

    /// <summary>Deletes the user row; assignments, roles, data scopes and avatar go with it (cascade).</summary>
    void Remove(User user);
}

/// <summary>Setup account settings (section <c>Bootstrap</c>). Not secrets: the initial password lives in Identity.</summary>
public sealed class SetupAccountOptions
{
    public const string SectionName = "Bootstrap";

    public string SetupAccountUsername { get; set; } = "setup-admin";

    public string SetupAccountEmail { get; set; } = "setup-admin@nexora.local";

    public string SetupAccountFirstName { get; set; } = "Setup";

    public string SetupAccountLastName { get; set; } = "Administrator";
}
