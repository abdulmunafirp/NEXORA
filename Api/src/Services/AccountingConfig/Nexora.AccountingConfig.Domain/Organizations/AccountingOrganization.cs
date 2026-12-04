namespace Nexora.AccountingConfig.Domain.Organizations;

/// <summary>The facts of an organisation unit as published by User Administration (or read from it on demand).</summary>
/// <param name="Id">Unit id.</param>
/// <param name="ParentId">Parent unit (null for the root).</param>
/// <param name="Code">Unit code as typed.</param>
/// <param name="Name">Display name.</param>
/// <param name="IsFinancialEntity">Whether the unit owns books (Company).</param>
/// <param name="BaseCurrencyCode">ISO 4217 base currency of a financial entity.</param>
/// <param name="Path">Materialised path <c>/rootId/.../id/</c>, when known.</param>
/// <param name="Active">Whether the unit is active.</param>
public sealed record OrganizationSnapshot(Guid Id, Guid? ParentId, string Code, string Name, bool IsFinancialEntity, string? BaseCurrencyCode, string? Path, bool Active);

/// <summary>
/// Read-only projection of a User Administration organisation unit (ChartOfAccounts.md §1.1, Database design §2.4). It
/// is changed only by organisation events or an on-demand read; an event older than the last applied change is ignored.
/// </summary>
public sealed class AccountingOrganization
{
    public const int CodeMaxLength = 50;
    public const int NameMaxLength = 200;
    public const int PathMaxLength = 1000;

    private AccountingOrganization()
    {
    }

    public Guid Id { get; private set; }

    public Guid? ParentId { get; private set; }

    public string Code { get; private set; } = string.Empty;

    public string Name { get; private set; } = string.Empty;

    public bool IsFinancialEntity { get; private set; }

    public string? BaseCurrencyCode { get; private set; }

    public string? Path { get; private set; }

    public bool Active { get; private set; }

    /// <summary>Occurred-at of the last applied event, or the time of the on-demand read.</summary>
    public DateTimeOffset LastEventAt { get; private set; }

    public static AccountingOrganization From(OrganizationSnapshot snapshot, DateTimeOffset at)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var organization = new AccountingOrganization { Id = snapshot.Id };
        organization.Apply(snapshot, at);
        return organization;
    }

    /// <summary>Replaces every fact (creation event or on-demand read). Returns false for an outdated change.</summary>
    public bool Apply(OrganizationSnapshot snapshot, DateTimeOffset at)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (IsOutdated(at))
        {
            return false;
        }

        ParentId = snapshot.ParentId;
        Code = snapshot.Code;
        Name = snapshot.Name;
        IsFinancialEntity = snapshot.IsFinancialEntity;
        BaseCurrencyCode = NormalizeCurrency(snapshot.BaseCurrencyCode);
        Path = snapshot.Path ?? Path;
        Active = snapshot.Active;
        LastEventAt = at;
        return true;
    }

    /// <summary>Details changed (<c>OrganizationUpdatedV1</c>). Returns false for an outdated change.</summary>
    public bool ApplyDetails(string code, string name, string? baseCurrencyCode, DateTimeOffset at)
    {
        if (IsOutdated(at))
        {
            return false;
        }

        Code = code;
        Name = name;
        BaseCurrencyCode = NormalizeCurrency(baseCurrencyCode);
        LastEventAt = at;
        return true;
    }

    /// <summary>Deactivated or reactivated (<c>OrganizationStatusChangedV1</c>). Returns false for an outdated change.</summary>
    public bool ApplyStatus(bool active, DateTimeOffset at)
    {
        if (IsOutdated(at))
        {
            return false;
        }

        Active = active;
        LastEventAt = at;
        return true;
    }

    /// <summary>The path of a child of this unit (null while this unit's own path is unknown).</summary>
    public string? ChildPath(Guid childId) => Path is null ? null : $"{Path}{childId}/";

    private bool IsOutdated(DateTimeOffset at) => Id != Guid.Empty && LastEventAt != default && at < LastEventAt;

    private static string? NormalizeCurrency(string? code) => string.IsNullOrWhiteSpace(code) ? null : code.Trim().ToUpperInvariant();
}
