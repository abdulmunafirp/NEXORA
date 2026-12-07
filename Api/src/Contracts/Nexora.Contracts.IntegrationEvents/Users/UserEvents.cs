namespace Nexora.Contracts.IntegrationEvents.Users;

/// <summary>
/// Published by User Administration when a user is created (UserManagement.md §1.6). The Identity Service creates
/// its credential record from it. Never carries a password.
/// </summary>
/// <param name="TargetUserId">NEXORA user id (also the token <c>sub</c> claim).</param>
/// <param name="Username">Login name (lower-case, immutable).</param>
/// <param name="Email">Email address.</param>
/// <param name="FirstName">Given name.</param>
/// <param name="LastName">Family name.</param>
/// <param name="DisplayName">Name shown in the UI and in the token <c>name</c> claim.</param>
/// <param name="DefaultOrganizationId">Organisation activated at login.</param>
/// <param name="OrganizationIds">Assigned financial-entity organisations.</param>
/// <param name="IsBootstrap">The seeded initial administrator (Identity sets its initial password from its own secret).</param>
/// <param name="IsTemporarySetup">
/// The temporary first-time setup account (TemporarySetupAccount.md): no organisation yet; Identity sets its initial
/// password from its own secret and opens setup sessions for it. Defaults to <c>false</c>, so earlier messages and
/// consumers are unaffected.
/// </param>
public sealed record UserCreatedV1(
    Guid TargetUserId,
    string Username,
    string Email,
    string FirstName,
    string LastName,
    string DisplayName,
    Guid? DefaultOrganizationId,
    IReadOnlyList<Guid> OrganizationIds,
    bool IsBootstrap,
    bool IsTemporarySetup = false) : IntegrationEvent;

/// <summary>Published by User Administration when a user's profile or organisation assignments change.</summary>
/// <param name="TargetUserId">Changed user.</param>
/// <param name="Email">Current email address.</param>
/// <param name="FirstName">Current given name.</param>
/// <param name="LastName">Current family name.</param>
/// <param name="DisplayName">Current display name.</param>
/// <param name="DefaultOrganizationId">Current default organisation.</param>
/// <param name="OrganizationIds">Current assigned organisations (complete set).</param>
public sealed record UserUpdatedV1(
    Guid TargetUserId,
    string Email,
    string FirstName,
    string LastName,
    string DisplayName,
    Guid? DefaultOrganizationId,
    IReadOnlyList<Guid> OrganizationIds) : IntegrationEvent;

/// <summary>Published by User Administration when a user is deactivated; Identity revokes all sessions.</summary>
/// <param name="TargetUserId">Deactivated user.</param>
public sealed record UserDeactivatedV1(Guid TargetUserId) : IntegrationEvent;

/// <summary>
/// Published by a service that keeps a copy of user names (the Audit service's user directory, next_step.md R3) when
/// its copy is empty, e.g. after the service was added to an existing installation. User Administration answers with
/// <see cref="UserDirectoryEntriesV1"/> batches. Carries no personal data.
/// </summary>
/// <param name="RequestingService">Logical name of the requesting service, for logs.</param>
public sealed record UserDirectoryResyncRequestedV1(string RequestingService) : IntegrationEvent;

/// <summary>One user in a <see cref="UserDirectoryEntriesV1"/> batch.</summary>
/// <param name="UserId">NEXORA user id.</param>
/// <param name="Username">Login name (lower-case, immutable).</param>
/// <param name="DisplayName">Current display name.</param>
public sealed record UserDirectoryEntry(Guid UserId, string Username, string DisplayName);

/// <summary>
/// Published by User Administration in answer to <see cref="UserDirectoryResyncRequestedV1"/>: every user (active and
/// inactive) in batches. Consumers upsert the entries; ongoing changes keep arriving as <c>UserCreatedV1</c> /
/// <c>UserUpdatedV1</c>.
/// </summary>
/// <param name="Entries">Users of this batch.</param>
/// <param name="BatchNumber">1-based batch number.</param>
/// <param name="IsLast">Whether this is the final batch.</param>
public sealed record UserDirectoryEntriesV1(IReadOnlyList<UserDirectoryEntry> Entries, int BatchNumber, bool IsLast) : IntegrationEvent;

/// <summary>Published by User Administration when a user is reactivated.</summary>
/// <param name="TargetUserId">Reactivated user.</param>
public sealed record UserReactivatedV1(Guid TargetUserId) : IntegrationEvent;

/// <summary>
/// Published by User Administration when the temporary first-time setup account is removed after setup completed
/// (TemporarySetupAccount.md). Services that keep a copy of the user delete it; the audit trail keeps its records.
/// </summary>
/// <param name="TargetUserId">Removed user.</param>
public sealed record UserRemovedV1(Guid TargetUserId) : IntegrationEvent;
