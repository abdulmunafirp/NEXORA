namespace Nexora.UserAdmin.Domain.Users;

/// <summary>
/// One-time first-installation marker (table <c>setup_state</c>, a single row, TemporarySetupAccount.md §3.1). Records
/// when the temporary setup account was created and when setup completed (the account was removed). Once the row
/// exists, the temporary setup account is never created again.
/// </summary>
public sealed class SetupState
{
    /// <summary>The single row's key.</summary>
    public const int SingletonId = 1;

    private SetupState()
    {
    }

    public int Id { get; private set; }

    /// <summary>Id of the temporary setup account (kept after its removal, for the record).</summary>
    public Guid SetupAccountId { get; private set; }

    public DateTimeOffset SetupAccountCreatedAt { get; private set; }

    /// <summary>When the temporary setup account was removed; <c>null</c> while setup is in progress.</summary>
    public DateTimeOffset? CompletedAt { get; private set; }

    public bool IsCompleted => CompletedAt is not null;

    public static SetupState Start(Guid setupAccountId, DateTimeOffset at) => new()
    {
        Id = SingletonId,
        SetupAccountId = setupAccountId,
        SetupAccountCreatedAt = at,
    };

    /// <summary>Marks setup completed. Idempotent.</summary>
    public void Complete(DateTimeOffset at) => CompletedAt ??= at;
}
