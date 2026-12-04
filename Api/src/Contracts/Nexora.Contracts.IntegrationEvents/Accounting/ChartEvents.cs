namespace Nexora.Contracts.IntegrationEvents.Accounting;

/// <summary>Values of <see cref="AccountGroupChangedV1.Change"/>.</summary>
public static class AccountGroupChanges
{
    public const string Created = "Created";
    public const string Updated = "Updated";
    public const string StatusChanged = "StatusChanged";
}

/// <summary>Published by Accounting Configuration when an account group is created, edited or (de)activated (ChartOfAccounts.md §1.6).</summary>
/// <param name="GroupId">The group.</param>
/// <param name="ParentId">Parent group (null for a root group).</param>
/// <param name="Code">Group code as typed.</param>
/// <param name="Name">Display name.</param>
/// <param name="AccountTypeCode">ASSET, LIABILITY, EQUITY, INCOME or EXPENSE.</param>
/// <param name="Change">One of <see cref="AccountGroupChanges"/>.</param>
/// <param name="Active">Whether the group is active after the change.</param>
public sealed record AccountGroupChangedV1(Guid GroupId, Guid? ParentId, string Code, string Name, string AccountTypeCode, string Change, bool Active) : IntegrationEvent;

/// <summary>Published by Accounting Configuration when a ledger account is created.</summary>
public sealed record LedgerAccountCreatedV1(
    Guid AccountId,
    Guid GroupId,
    string Code,
    string Name,
    string AccountTypeCode,
    string NormalBalance,
    string StatementClassificationCode,
    string CashFlowCategory,
    string? ControlKind,
    bool IsPostingAllowed) : IntegrationEvent;

/// <summary>Published by Accounting Configuration when a ledger account's details change.</summary>
/// <param name="AccountId">The account.</param>
/// <param name="Code">Current code.</param>
/// <param name="Name">Current name.</param>
/// <param name="ChangedFields">Names of the fields that changed.</param>
public sealed record LedgerAccountUpdatedV1(Guid AccountId, string Code, string Name, IReadOnlyList<string> ChangedFields) : IntegrationEvent;

/// <summary>Published by Accounting Configuration when a ledger account is deactivated or reactivated.</summary>
/// <param name="AccountId">The account.</param>
/// <param name="Status"><c>Active</c> or <c>Inactive</c>.</param>
public sealed record LedgerAccountStatusChangedV1(Guid AccountId, string Status) : IntegrationEvent;
