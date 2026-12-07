using System.Net.Mail;
using System.Text.RegularExpressions;
using Nexora.BuildingBlocks.Domain;

namespace Nexora.UserAdmin.Domain.Users;

/// <summary>Whether the Identity Service has created the user's credential record.</summary>
public static class IdentityStatus
{
    public const string Pending = "Pending";
    public const string Provisioned = "Provisioned";
}

/// <summary>
/// Business identity of a person using NEXORA (UserManagement.md §1.1). Credentials live only in the Identity Service;
/// this aggregate never holds a password or token. Username is immutable (Q8).
/// </summary>
public sealed partial class User : AuditableAggregateRoot<Guid>
{
    public const int UsernameMaxLength = 100;
    public const int EmailMaxLength = 256;
    public const int NamePartMaxLength = 100;
    public const int DisplayNameMaxLength = 200;
    public const int PhoneMaxLength = 30;
    public const int DeactivationReasonMinLength = 10;
    public const int DeactivationReasonMaxLength = 500;

    private readonly List<UserOrganization> _organizations = [];

    private User()
    {
    }

    public string Username { get; private set; } = string.Empty;

    public string Email { get; private set; } = string.Empty;

    public string FirstName { get; private set; } = string.Empty;

    public string LastName { get; private set; } = string.Empty;

    public string DisplayName { get; private set; } = string.Empty;

    public string? Phone { get; private set; }

    public bool Active { get; private set; } = true;

    public string IdentityStatus { get; private set; } = Users.IdentityStatus.Pending;

    public Guid? DefaultOrganizationId { get; private set; }

    public bool SystemDefined { get; private set; }

    /// <summary>
    /// The temporary first-time setup account (TemporarySetupAccount.md): created on an empty installation without an
    /// organisation, removed automatically once a permanent System Administrator has signed in. Never system-defined.
    /// </summary>
    public bool TemporarySetup { get; private set; }

    public DateTimeOffset? DeactivatedAt { get; private set; }

    public string? DeactivatedReason { get; private set; }

    /// <summary>Projection of the last successful login (from Identity's <c>UserLoginRecordedV1</c>).</summary>
    public DateTimeOffset? LastLoginAt { get; private set; }

    public uint RowVersion { get; private set; }

    public IReadOnlyCollection<UserOrganization> Organizations => _organizations;

    /// <summary>Creates an active user assigned to the given organisations (exactly one default).</summary>
    public static User Create(
        string username,
        string email,
        string firstName,
        string lastName,
        IReadOnlyCollection<Guid> organizationIds,
        Guid defaultOrganizationId,
        bool systemDefined)
    {
        var normalisedUsername = (username ?? string.Empty).Trim().ToLowerInvariant();
        if (!UsernamePattern().IsMatch(normalisedUsername))
        {
            throw new DomainException("user.username_invalid", "Username must be 3-100 characters: letters, digits, '.', '_' or '-'.");
        }

        var trimmedEmail = (email ?? string.Empty).Trim();
        if (trimmedEmail.Length is 0 or > EmailMaxLength || !MailAddress.TryCreate(trimmedEmail, out _))
        {
            throw new DomainException("user.email_invalid", "A valid email address is required.");
        }

        var first = RequiredName(firstName, "first name");
        var last = RequiredName(lastName, "last name");
        if (organizationIds.Count == 0 || !organizationIds.Contains(defaultOrganizationId))
        {
            throw new DomainException("user.default_organization_required", "An active user needs at least one organisation and exactly one default.");
        }

        var id = Guid.CreateVersion7();
        var user = new User
        {
            Id = id,
            Username = normalisedUsername,
            Email = trimmedEmail,
            FirstName = first,
            LastName = last,
            DisplayName = $"{first} {last}",
            DefaultOrganizationId = defaultOrganizationId,
            SystemDefined = systemDefined,
        };
        foreach (var organizationId in organizationIds.Distinct())
        {
            user._organizations.Add(new UserOrganization(id, organizationId, organizationId == defaultOrganizationId));
        }

        return user;
    }

    /// <summary>
    /// Creates the temporary first-time setup account (TemporarySetupAccount.md §3.1 A): active, without organisation
    /// (the only user allowed to have none, and only until <see cref="AssignFirstOrganization"/>), not system-defined.
    /// </summary>
    public static User CreateTemporarySetupAccount(string username, string email, string firstName, string lastName)
    {
        var normalisedUsername = (username ?? string.Empty).Trim().ToLowerInvariant();
        if (!UsernamePattern().IsMatch(normalisedUsername))
        {
            throw new DomainException("user.username_invalid", "Username must be 3-100 characters: letters, digits, '.', '_' or '-'.");
        }

        var trimmedEmail = (email ?? string.Empty).Trim();
        if (trimmedEmail.Length is 0 or > EmailMaxLength || !MailAddress.TryCreate(trimmedEmail, out _))
        {
            throw new DomainException("user.email_invalid", "A valid email address is required.");
        }

        var first = RequiredName(firstName, "first name");
        var last = RequiredName(lastName, "last name");
        return new User
        {
            Id = Guid.CreateVersion7(),
            Username = normalisedUsername,
            Email = trimmedEmail,
            FirstName = first,
            LastName = last,
            DisplayName = $"{first} {last}",
            TemporarySetup = true,
        };
    }

    /// <summary>
    /// Assigns the first organisation to the temporary setup account (TemporarySetupAccount.md §3.1 C), as its default.
    /// Allowed only for that account while it has no organisation.
    /// </summary>
    public void AssignFirstOrganization(Guid organizationId)
    {
        if (!TemporarySetup || _organizations.Count > 0)
        {
            throw new DomainException("user.setup_assignment_invalid", "Only the temporary setup account without an organisation can receive its first organisation this way.");
        }

        _organizations.Add(new UserOrganization(Id, organizationId, isDefault: true));
        DefaultOrganizationId = organizationId;
    }

    /// <summary>Identity created the credential record. Idempotent.</summary>
    public void MarkProvisioned() => IdentityStatus = Users.IdentityStatus.Provisioned;

    /// <summary>
    /// Administrator edit (UserManagement.md §1.1 step 3): email, names, phone and the default organisation, which must
    /// be one of the current assignments. The username is immutable (Q8).
    /// </summary>
    public void UpdateProfile(string email, string firstName, string lastName, string? phone, Guid defaultOrganizationId)
    {
        var trimmedEmail = (email ?? string.Empty).Trim();
        if (trimmedEmail.Length is 0 or > EmailMaxLength || !MailAddress.TryCreate(trimmedEmail, out _))
        {
            throw new DomainException("user.email_invalid", "A valid email address is required.");
        }

        if (_organizations.All(o => o.OrganizationId != defaultOrganizationId))
        {
            throw new DomainException("user.default_organization_not_assigned", "The default organisation must be one of the user's organisations.");
        }

        Email = trimmedEmail;
        UpdateOwnProfile(firstName, lastName, phone);
        SetDefault(defaultOrganizationId);
    }

    /// <summary>Self-service edit (<c>PUT /api/v1/me</c>): names and phone only.</summary>
    public void UpdateOwnProfile(string firstName, string lastName, string? phone)
    {
        FirstName = RequiredName(firstName, "first name");
        LastName = RequiredName(lastName, "last name");
        DisplayName = $"{FirstName} {LastName}";
        var trimmedPhone = phone?.Trim();
        Phone = string.IsNullOrEmpty(trimmedPhone) ? null
            : trimmedPhone.Length <= PhoneMaxLength ? trimmedPhone
            : throw new DomainException("user.phone_invalid", $"The phone number may have at most {PhoneMaxLength} characters.");
    }

    /// <summary>
    /// Replaces the organisation assignments (UserManagement.md §1.2): at least one, exactly one default. Existing
    /// assignment rows are kept (their history and audit fields stay); removed ones are deleted.
    /// </summary>
    public void ReplaceOrganizations(IReadOnlyCollection<Guid> organizationIds, Guid defaultOrganizationId)
    {
        var wanted = organizationIds.Distinct().ToList();
        if (wanted.Count == 0 || !wanted.Contains(defaultOrganizationId))
        {
            throw new DomainException("user.default_organization_required", "An active user needs at least one organisation and exactly one default.");
        }

        _organizations.RemoveAll(o => !wanted.Contains(o.OrganizationId));
        foreach (var organizationId in wanted.Where(id => _organizations.All(o => o.OrganizationId != id)))
        {
            _organizations.Add(new UserOrganization(Id, organizationId, isDefault: false));
        }

        SetDefault(defaultOrganizationId);
    }

    /// <summary>Deactivates the user (UserManagement.md §1.3). The reason is mandatory (10–500 characters).</summary>
    public void Deactivate(string reason, DateTimeOffset at)
    {
        var trimmed = reason?.Trim() ?? string.Empty;
        if (trimmed.Length is < DeactivationReasonMinLength or > DeactivationReasonMaxLength)
        {
            throw new DomainException("user.deactivation_reason_invalid", $"A reason of {DeactivationReasonMinLength}-{DeactivationReasonMaxLength} characters is required.");
        }

        if (!Active)
        {
            throw new DomainException("user.already_inactive", "The user is already inactive.");
        }

        Active = false;
        DeactivatedAt = at;
        DeactivatedReason = trimmed;
    }

    /// <summary>Reactivates the user; assignments (and later roles) are kept. The last deactivation stays recorded.</summary>
    public void Reactivate()
    {
        if (Active)
        {
            throw new DomainException("user.already_active", "The user is already active.");
        }

        Active = true;
    }

    /// <summary>Marks exactly one assignment as the default and mirrors it in <see cref="DefaultOrganizationId"/>.</summary>
    private void SetDefault(Guid organizationId)
    {
        foreach (var assignment in _organizations)
        {
            assignment.MarkDefault(assignment.OrganizationId == organizationId);
        }

        DefaultOrganizationId = organizationId;
    }

    /// <summary>Keeps the latest login time; older or repeated notifications are ignored.</summary>
    public void RecordLogin(DateTimeOffset at)
    {
        if (LastLoginAt is null || at > LastLoginAt)
        {
            LastLoginAt = at;
        }
    }

    private static string RequiredName(string? value, string field)
    {
        var trimmed = value?.Trim() ?? string.Empty;
        return trimmed.Length is 0 or > NamePartMaxLength
            ? throw new DomainException("user.name_invalid", $"The {field} is required (max {NamePartMaxLength}).")
            : trimmed;
    }

    [GeneratedRegex("^[a-z0-9._-]{3,100}$")]
    private static partial Regex UsernamePattern();
}

/// <summary>Assignment of a user to a financial-entity organisation unit (table <c>user_organizations</c>, auditable).</summary>
public sealed class UserOrganization : IAuditableEntity
{
    private UserOrganization()
    {
    }

    public UserOrganization(Guid userId, Guid organizationId, bool isDefault)
    {
        Id = Guid.CreateVersion7();
        UserId = userId;
        OrganizationId = organizationId;
        IsDefault = isDefault;
    }

    public Guid Id { get; private set; }

    public Guid UserId { get; private set; }

    public Guid OrganizationId { get; private set; }

    public bool IsDefault { get; private set; }

    internal void MarkDefault(bool isDefault) => IsDefault = isDefault;

    public DateTimeOffset CreatedAt { get; private set; }

    public string? CreatedBy { get; private set; }

    public DateTimeOffset? ModifiedAt { get; private set; }

    public string? ModifiedBy { get; private set; }

    void IAuditableEntity.MarkCreated(DateTimeOffset at, string? by)
    {
        CreatedAt = at;
        CreatedBy = by;
    }

    void IAuditableEntity.MarkModified(DateTimeOffset at, string? by)
    {
        ModifiedAt = at;
        ModifiedBy = by;
    }
}
