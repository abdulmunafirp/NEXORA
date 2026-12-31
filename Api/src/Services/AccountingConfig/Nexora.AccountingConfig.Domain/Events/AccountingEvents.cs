using Nexora.BuildingBlocks.Domain;

namespace Nexora.AccountingConfig.Domain.Events;

/// <summary>Sides of a mapping rule.</summary>
public static class MappingSides
{
    public const string Debit = "Dr";
    public const string Credit = "Cr";

    public static IReadOnlyList<string> All { get; } = [Debit, Credit];
}

/// <summary>Where a mapping rule takes its account from.</summary>
public static class AccountSources
{
    public const string Fixed = "Fixed";
    public const string Role = "Role";
}

/// <summary>Account roles an event may offer; the Engine substitutes them from the event (party, bank account).</summary>
public static class AccountRoles
{
    public const string PartyControl = "PartyControl";
    public const string BankAccount = "BankAccount";
}

/// <summary>A named amount of an event and the sides a complete mapping needs for it.</summary>
public sealed record EventComponent(string Code, string Name, bool Required, IReadOnlyList<string> Sides);

/// <summary>
/// One version of a platform-wide accounting event (AccountingEventMapping.md §1.1, P2B-Q7): loaded from data files,
/// not editable per company, never deleted (an older version is retired when a new one is loaded).
/// </summary>
public sealed class AccountingEventDefinition
{
    public const int CodeMaxLength = 60;

    private AccountingEventDefinition()
    {
    }

    public Guid Id { get; private set; }

    public string Code { get; private set; } = string.Empty;

    public int Version { get; private set; }

    public string Name { get; private set; } = string.Empty;

    public string SourceModule { get; private set; } = string.Empty;

    public string? Description { get; private set; }

    public IReadOnlyList<EventComponent> Components { get; private set; } = [];

    public IReadOnlyList<string> Dimensions { get; private set; } = [];

    public IReadOnlyList<string> AccountRoles { get; private set; } = [];

    public string PostingPolicy { get; private set; } = "AutoPost";

    public bool Active { get; private set; }

    public DateTimeOffset LoadedAt { get; private set; }

    public static AccountingEventDefinition Load(string code, int version, string name, string sourceModule, string? description,
        IReadOnlyList<EventComponent> components, IReadOnlyList<string> dimensions, IReadOnlyList<string> roles, string postingPolicy, DateTimeOffset at) => new()
    {
        Id = Guid.CreateVersion7(), Code = code, Version = version, Name = name, SourceModule = sourceModule, Description = description,
        Components = components, Dimensions = dimensions, AccountRoles = roles, PostingPolicy = postingPolicy, Active = true, LoadedAt = at,
    };

    public void Retire() => Active = false;

    public EventComponent? Component(string code) => Components.FirstOrDefault(c => c.Code == code);
}

/// <summary>The editable part of a mapping rule.</summary>
public sealed record MappingRuleDetails(
    string EventCode, string Component, string Side, string AccountSource, Guid? LedgerAccountId, string? AccountRole, Guid? BranchId, string? PartyCategory, string? PaymentMethod, string? ItemCategory = null);

/// <summary>
/// A company's rule for one event component and side (AccountingEventMapping.md §1.2, P2B-Q8): a fixed account or a role,
/// optionally limited by dimension conditions. The most specific matching active rule wins.
/// </summary>
public sealed class AccountingEventMapping : AuditableAggregateRoot<Guid>, IOrganizationScoped
{
    public const int DimensionMaxLength = 30;

    private AccountingEventMapping()
    {
    }

    public Guid OrganizationId { get; private set; }

    public string EventCode { get; private set; } = string.Empty;

    public string Component { get; private set; } = string.Empty;

    public string Side { get; private set; } = MappingSides.Debit;

    public string AccountSource { get; private set; } = AccountSources.Fixed;

    public Guid? LedgerAccountId { get; private set; }

    public string? AccountRole { get; private set; }

    public Guid? BranchId { get; private set; }

    public string? PartyCategory { get; private set; }

    public string? PaymentMethod { get; private set; }

    /// <summary>Item category code of a component line (Inventory events, W2); null = any.</summary>
    public string? ItemCategory { get; private set; }

    public short Specificity { get; private set; }

    public bool Active { get; private set; }

    public uint RowVersion { get; private set; }

    public static AccountingEventMapping Create(Guid organizationId, MappingRuleDetails details)
    {
        var rule = new AccountingEventMapping { Id = Guid.CreateVersion7(), OrganizationId = organizationId, Active = true };
        rule.Apply(details);
        return rule;
    }

    public void Apply(MappingRuleDetails details)
    {
        ArgumentNullException.ThrowIfNull(details);
        EventCode = details.EventCode.Trim();
        Component = details.Component.Trim();
        Side = details.Side;
        AccountSource = details.AccountSource;
        LedgerAccountId = details.AccountSource == AccountSources.Fixed ? details.LedgerAccountId : null;
        AccountRole = details.AccountSource == AccountSources.Role ? details.AccountRole : null;
        BranchId = details.BranchId;
        PartyCategory = Clean(details.PartyCategory);
        PaymentMethod = Clean(details.PaymentMethod);
        ItemCategory = Clean(details.ItemCategory);
        Specificity = SpecificityOf(BranchId, PartyCategory, PaymentMethod, ItemCategory);
    }

    public void SetActive(bool active) => Active = active;

    /// <summary>
    /// Item category weighs most, then branch: (item category ? 8 : 0) + (branch ? 4 : 0) + (party category ? 2 : 0) + (payment method ? 1 : 0).
    /// Rules without an item category keep their stored values.
    /// </summary>
    public static short SpecificityOf(Guid? branch, string? partyCategory, string? paymentMethod, string? itemCategory = null) =>
        (short)((itemCategory is null ? 0 : 8) + (branch is null ? 0 : 4) + (partyCategory is null ? 0 : 2) + (paymentMethod is null ? 0 : 1));

    /// <summary>Whether every condition of the rule matches the event line (null = any; codes compared ignoring case).</summary>
    public bool Matches(Guid? branch, string? partyCategory, string? paymentMethod, string? itemCategory = null) =>
        (BranchId is null || BranchId == branch)
        && (PartyCategory is null || string.Equals(PartyCategory, partyCategory, StringComparison.OrdinalIgnoreCase))
        && (PaymentMethod is null || string.Equals(PaymentMethod, paymentMethod, StringComparison.OrdinalIgnoreCase))
        && (ItemCategory is null || string.Equals(ItemCategory, itemCategory, StringComparison.OrdinalIgnoreCase));

    /// <summary>Same event, component, side and condition values as <paramref name="other"/>.</summary>
    public bool SameSlot(AccountingEventMapping other) =>
        other.EventCode == EventCode && other.Component == Component && other.Side == Side && other.BranchId == BranchId
        && string.Equals(other.PartyCategory, PartyCategory, StringComparison.OrdinalIgnoreCase)
        && string.Equals(other.PaymentMethod, PaymentMethod, StringComparison.OrdinalIgnoreCase)
        && string.Equals(other.ItemCategory, ItemCategory, StringComparison.OrdinalIgnoreCase);

    /// <summary>Same target account or role as <paramref name="other"/>.</summary>
    public bool SameTarget(AccountingEventMapping other) => other.AccountSource == AccountSource && other.LedgerAccountId == LedgerAccountId && other.AccountRole == AccountRole;

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
