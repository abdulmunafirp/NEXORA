namespace Nexora.UserAdmin.Domain.Organizations;

/// <summary>ISO 4217 currency (seeded reference data, not auditable).</summary>
public sealed class Currency
{
    private Currency()
    {
    }

    public Currency(string code, string name, short minorUnits)
    {
        Code = code;
        Name = name;
        MinorUnits = minorUnits;
        Active = true;
    }

    public string Code { get; private set; } = string.Empty;

    public string Name { get; private set; } = string.Empty;

    /// <summary>Decimal places (informational; money is stored as numeric(19,4), D10).</summary>
    public short MinorUnits { get; private set; }

    /// <summary>Selectable for new companies.</summary>
    public bool Active { get; private set; }
}
