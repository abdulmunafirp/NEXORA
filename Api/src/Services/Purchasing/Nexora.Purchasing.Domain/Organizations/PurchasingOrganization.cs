namespace Nexora.Purchasing.Domain.Organizations;

/// <summary>The facts of an organisation unit as published by User Administration (or read from it on demand).</summary>
public sealed record OrganizationSnapshot(Guid Id, Guid? ParentId, string Code, string Name, bool IsFinancialEntity, string? BaseCurrencyCode, string? Path, bool Active);

/// <summary>
/// Read-only projection of a User Administration organisation unit (Phase4_Database_Design.md §12.2, same table as every
/// other service). Changed only by organisation events or an on-demand read; an event older than the last applied change is
/// ignored. Used for the company guard, the branch check of bills and the branch code of numbers.
/// </summary>
public sealed class PurchasingOrganization
{
    public const int CodeMaxLength = 50;
    public const int NameMaxLength = 200;
    public const int PathMaxLength = 1000;

    private PurchasingOrganization()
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

    public DateTimeOffset LastEventAt { get; private set; }

    public static PurchasingOrganization From(OrganizationSnapshot snapshot, DateTimeOffset at)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var organization = new PurchasingOrganization { Id = snapshot.Id };
        organization.Apply(snapshot, at);
        return organization;
    }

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
        BaseCurrencyCode = string.IsNullOrWhiteSpace(snapshot.BaseCurrencyCode) ? null : snapshot.BaseCurrencyCode.Trim().ToUpperInvariant();
        Path = snapshot.Path ?? Path;
        Active = snapshot.Active;
        LastEventAt = at;
        return true;
    }

    public bool ApplyDetails(string code, string name, string? baseCurrencyCode, DateTimeOffset at)
    {
        if (IsOutdated(at))
        {
            return false;
        }

        Code = code;
        Name = name;
        BaseCurrencyCode = string.IsNullOrWhiteSpace(baseCurrencyCode) ? null : baseCurrencyCode.Trim().ToUpperInvariant();
        LastEventAt = at;
        return true;
    }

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

    /// <summary>
    /// Fills a missing path from User Administration (the path is fixed once a unit exists, so this is not an ordered
    /// change and does not move <c>LastEventAt</c>). Returns false when the path was already known or none was given.
    /// </summary>
    public bool RepairPath(string? path)
    {
        if (Path is not null || string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        Path = path.Length <= PathMaxLength ? path : throw new ArgumentException("The organisation path is too long.", nameof(path));
        return true;
    }

    public string? ChildPath(Guid childId) => Path is null ? null : $"{Path}{childId}/";

    /// <summary>Whether <paramref name="unitPath"/> lies in this unit's subtree (this unit included).</summary>
    public bool Contains(string? unitPath) => Path is not null && unitPath is not null && unitPath.StartsWith(Path, StringComparison.Ordinal);

    private bool IsOutdated(DateTimeOffset at) => Id != Guid.Empty && LastEventAt != default && at < LastEventAt;
}
