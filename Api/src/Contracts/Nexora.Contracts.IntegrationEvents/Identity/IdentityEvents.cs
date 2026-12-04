namespace Nexora.Contracts.IntegrationEvents.Identity;

/// <summary>
/// Published by the Identity Service when it has created the credential record for a user
/// (IdentityAndAuthentication.md §1.9). User Administration sets <c>identity_status = Provisioned</c>.
/// </summary>
/// <param name="TargetUserId">Provisioned user.</param>
public sealed record UserIdentityProvisionedV1(Guid TargetUserId) : IntegrationEvent;

/// <summary>
/// Published by the Identity Service after a successful login; User Administration keeps the
/// <c>last_login_at</c> projection from it.
/// </summary>
/// <param name="TargetUserId">User who logged in.</param>
/// <param name="LoggedInAt">Time of the successful login (UTC).</param>
public sealed record UserLoginRecordedV1(Guid TargetUserId, DateTimeOffset LoggedInAt) : IntegrationEvent;
