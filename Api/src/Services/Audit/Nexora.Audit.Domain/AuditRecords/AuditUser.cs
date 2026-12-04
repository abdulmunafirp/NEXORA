namespace Nexora.Audit.Domain.AuditRecords;

/// <summary>
/// The Audit service's copy of a user's name (next_step.md R3), filled from User Administration's user events. Used only
/// to show names next to the user ids of audit records; the records and their hash chain never change because of it.
/// </summary>
public sealed class AuditUser
{
    public const int UserIdMaxLength = AuditRecord.UserIdMaxLength;
    public const int UsernameMaxLength = 100;
    public const int DisplayNameMaxLength = 200;

    private AuditUser()
    {
    }

    /// <summary>User id as stored in <see cref="AuditRecord.UserId"/> (lower-case GUID text).</summary>
    public string UserId { get; private set; } = string.Empty;

    public string Username { get; private set; } = string.Empty;

    public string DisplayName { get; private set; } = string.Empty;

    /// <summary>Time of the newest event applied (older events arriving late never overwrite newer data).</summary>
    public DateTimeOffset UpdatedAt { get; private set; }

    /// <summary>The key format shared with audit records.</summary>
    public static string KeyOf(Guid userId) => userId.ToString("D");
}
