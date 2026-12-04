namespace Nexora.Reporting.Domain.Reference;

/// <summary>
/// Base of every reference projection row (ReportingProjections.md §1.1 step 7): a change carries the time it describes and
/// is applied only when it is not older than the row's last applied change. Events and backfilled snapshots therefore
/// converge on the newest facts in any order, and a repeated message changes nothing.
/// </summary>
public abstract class ProjectionRow
{
    public DateTimeOffset LastEventAt { get; protected set; }

    /// <summary>True (and the time recorded) when a change at <paramref name="at"/> may be applied.</summary>
    protected bool Accept(DateTimeOffset at)
    {
        if (LastEventAt != default && at < LastEventAt)
        {
            return false;
        }

        LastEventAt = at;
        return true;
    }
}

public sealed record OrganizationFacts(Guid Id, Guid? ParentId, string TypeCode, string Code, string Name, bool IsFinancialEntity, string? BaseCurrencyCode, string? Path, bool Active);

/// <summary>An organisation unit (User Administration).</summary>
public sealed class ReportingOrganization : ProjectionRow
{
    public const int CodeMaxLength = 50;
    public const int NameMaxLength = 200;
    public const int PathMaxLength = 2000;

    private ReportingOrganization()
    {
    }

    public Guid Id { get; private set; }
    public Guid? ParentId { get; private set; }
    public string TypeCode { get; private set; } = string.Empty;
    public string Code { get; private set; } = string.Empty;
    public string Name { get; private set; } = string.Empty;
    public bool IsFinancialEntity { get; private set; }
    public string? BaseCurrencyCode { get; private set; }
    public string? Path { get; private set; }
    public bool Active { get; private set; } = true;

    public static ReportingOrganization From(OrganizationFacts facts, DateTimeOffset at)
    {
        var row = new ReportingOrganization { Id = facts.Id };
        row.Apply(facts, at);
        return row;
    }

    public bool Apply(OrganizationFacts facts, DateTimeOffset at)
    {
        ArgumentNullException.ThrowIfNull(facts);
        if (!Accept(at))
        {
            return false;
        }

        ParentId = facts.ParentId;
        TypeCode = facts.TypeCode;
        Code = facts.Code;
        Name = facts.Name;
        IsFinancialEntity = facts.IsFinancialEntity;
        BaseCurrencyCode = Currency(facts.BaseCurrencyCode);
        Path = facts.Path ?? Path;
        Active = facts.Active;
        return true;
    }

    public bool ApplyDetails(string code, string name, string? baseCurrencyCode, DateTimeOffset at)
    {
        if (!Accept(at))
        {
            return false;
        }

        Code = code;
        Name = name;
        BaseCurrencyCode = Currency(baseCurrencyCode);
        return true;
    }

    public bool ApplyStatus(bool active, DateTimeOffset at)
    {
        if (!Accept(at))
        {
            return false;
        }

        Active = active;
        return true;
    }

    public string? ChildPath(Guid childId) => Path is null ? null : $"{Path}{childId}/";

    private static string? Currency(string? code) => string.IsNullOrWhiteSpace(code) ? null : code.Trim().ToUpperInvariant();
}

/// <summary>A statement classification (seeded; same codes as Accounting Configuration, ChartOfAccounts.md §1.2).</summary>
public sealed class StatementClassification
{
    private StatementClassification()
    {
    }

    public StatementClassification(string code, string name, string accountTypeCode, int sortOrder)
    {
        Code = code;
        Name = name;
        AccountTypeCode = accountTypeCode;
        Statement = StatementOf(accountTypeCode);
        SortOrder = sortOrder;
    }

    public string Code { get; private set; } = string.Empty;
    public string Name { get; private set; } = string.Empty;
    public string AccountTypeCode { get; private set; } = string.Empty;

    /// <summary><c>BS</c> or <c>PL</c>, from the account type.</summary>
    public string Statement { get; private set; } = string.Empty;
    public int SortOrder { get; private set; }

    public void Update(string name, string accountTypeCode, int sortOrder)
    {
        Name = name;
        AccountTypeCode = accountTypeCode;
        Statement = StatementOf(accountTypeCode);
        SortOrder = sortOrder;
    }

    public static string StatementOf(string accountTypeCode) => accountTypeCode is "INCOME" or "EXPENSE" ? "PL" : "BS";
}

public sealed record GroupFacts(Guid Id, Guid OrganizationId, Guid? ParentId, string Code, string Name, string AccountTypeCode, string? Path, int? Depth, bool Active);

/// <summary>An account group (Accounting Configuration).</summary>
public sealed class ReportingAccountGroup : ProjectionRow
{
    private ReportingAccountGroup()
    {
    }

    public Guid Id { get; private set; }
    public Guid OrganizationId { get; private set; }
    public Guid? ParentId { get; private set; }
    public string Code { get; private set; } = string.Empty;
    public string Name { get; private set; } = string.Empty;
    public string AccountTypeCode { get; private set; } = string.Empty;
    public string Path { get; private set; } = string.Empty;
    public int Depth { get; private set; }
    public bool Active { get; private set; } = true;

    public static ReportingAccountGroup From(GroupFacts facts, DateTimeOffset at)
    {
        var row = new ReportingAccountGroup { Id = facts.Id, OrganizationId = facts.OrganizationId };
        row.Apply(facts, at);
        return row;
    }

    /// <summary>Path and depth are kept when the change does not carry them (group events do not; the chart sync does).</summary>
    public bool Apply(GroupFacts facts, DateTimeOffset at)
    {
        ArgumentNullException.ThrowIfNull(facts);
        if (!Accept(at))
        {
            return false;
        }

        ParentId = facts.ParentId;
        Code = facts.Code;
        Name = facts.Name;
        AccountTypeCode = facts.AccountTypeCode;
        Path = facts.Path ?? Path;
        Depth = facts.Depth ?? Depth;
        Active = facts.Active;
        return true;
    }
}

public sealed record AccountFacts(
    Guid Id, Guid OrganizationId, Guid GroupId, string Code, string Name, string AccountTypeCode, string NormalBalance, string StatementClassificationCode,
    string CashFlowCategory, string? ControlKind, bool IsContra, bool IsPostingAllowed, bool IsOpeningDifference, bool IsRetainedEarnings, bool Active);

/// <summary>A ledger account (Accounting Configuration) with the attributes statements need.</summary>
public sealed class ReportingAccount : ProjectionRow
{
    private ReportingAccount()
    {
    }

    public Guid Id { get; private set; }
    public Guid OrganizationId { get; private set; }
    public Guid GroupId { get; private set; }
    public string Code { get; private set; } = string.Empty;
    public string Name { get; private set; } = string.Empty;
    public string AccountTypeCode { get; private set; } = string.Empty;
    public string NormalBalance { get; private set; } = string.Empty;
    public string StatementClassificationCode { get; private set; } = string.Empty;
    public string CashFlowCategory { get; private set; } = "None";
    public string? ControlKind { get; private set; }
    public bool IsContra { get; private set; }
    public bool IsPostingAllowed { get; private set; }
    public bool IsOpeningDifference { get; private set; }
    public bool IsRetainedEarnings { get; private set; }
    public bool Active { get; private set; } = true;

    public static ReportingAccount From(AccountFacts facts, DateTimeOffset at)
    {
        var row = new ReportingAccount { Id = facts.Id, OrganizationId = facts.OrganizationId };
        row.Apply(facts, at);
        return row;
    }

    public bool Apply(AccountFacts facts, DateTimeOffset at)
    {
        ArgumentNullException.ThrowIfNull(facts);
        if (!Accept(at))
        {
            return false;
        }

        GroupId = facts.GroupId;
        Code = facts.Code;
        Name = facts.Name;
        AccountTypeCode = facts.AccountTypeCode;
        NormalBalance = facts.NormalBalance;
        StatementClassificationCode = facts.StatementClassificationCode;
        CashFlowCategory = string.IsNullOrWhiteSpace(facts.CashFlowCategory) ? "None" : facts.CashFlowCategory;
        ControlKind = string.IsNullOrWhiteSpace(facts.ControlKind) ? null : facts.ControlKind;
        IsContra = facts.IsContra;
        IsPostingAllowed = facts.IsPostingAllowed;
        IsOpeningDifference = facts.IsOpeningDifference;
        IsRetainedEarnings = facts.IsRetainedEarnings;
        Active = facts.Active;
        return true;
    }

    public bool ApplyNames(string code, string name, DateTimeOffset at)
    {
        if (!Accept(at))
        {
            return false;
        }

        Code = code;
        Name = name;
        return true;
    }

    public bool ApplyStatus(bool active, DateTimeOffset at)
    {
        if (!Accept(at))
        {
            return false;
        }

        Active = active;
        return true;
    }
}

public sealed record YearFacts(Guid Id, Guid OrganizationId, string Code, DateOnly StartDate, DateOnly EndDate, string? Status);

/// <summary>A financial year (Accounting Configuration). Status <c>Open</c> until a status event says otherwise.</summary>
public sealed class ReportingYear : ProjectionRow
{
    private ReportingYear()
    {
    }

    public Guid Id { get; private set; }
    public Guid OrganizationId { get; private set; }
    public string Code { get; private set; } = string.Empty;
    public DateOnly StartDate { get; private set; }
    public DateOnly EndDate { get; private set; }
    public string Status { get; private set; } = "Open";

    public static ReportingYear From(YearFacts facts, DateTimeOffset at)
    {
        var row = new ReportingYear { Id = facts.Id, OrganizationId = facts.OrganizationId };
        row.Apply(facts, at);
        return row;
    }

    /// <summary>A null status keeps the known one (periods-based backfill does not know it).</summary>
    public bool Apply(YearFacts facts, DateTimeOffset at)
    {
        ArgumentNullException.ThrowIfNull(facts);
        if (!Accept(at))
        {
            return false;
        }

        Code = facts.Code;
        StartDate = facts.StartDate;
        EndDate = facts.EndDate;
        Status = facts.Status ?? Status;
        return true;
    }

    public bool ApplyStatus(string status, DateTimeOffset at)
    {
        if (!Accept(at))
        {
            return false;
        }

        Status = status;
        return true;
    }
}

public sealed record PeriodFacts(Guid Id, Guid OrganizationId, Guid YearId, int Number, string? Name, DateOnly StartDate, DateOnly EndDate, string Status);

/// <summary>A financial period (Accounting Configuration).</summary>
public sealed class ReportingPeriod : ProjectionRow
{
    private ReportingPeriod()
    {
    }

    public Guid Id { get; private set; }
    public Guid OrganizationId { get; private set; }
    public Guid YearId { get; private set; }
    public int Number { get; private set; }
    public string Name { get; private set; } = string.Empty;
    public DateOnly StartDate { get; private set; }
    public DateOnly EndDate { get; private set; }
    public string Status { get; private set; } = string.Empty;

    public static ReportingPeriod From(PeriodFacts facts, DateTimeOffset at)
    {
        var row = new ReportingPeriod { Id = facts.Id, OrganizationId = facts.OrganizationId };
        row.Apply(facts, at);
        return row;
    }

    /// <summary>A null name (status events carry none) keeps the known one, or a default until the calendar sync.</summary>
    public bool Apply(PeriodFacts facts, DateTimeOffset at)
    {
        ArgumentNullException.ThrowIfNull(facts);
        if (!Accept(at))
        {
            return false;
        }

        YearId = facts.YearId;
        Number = facts.Number;
        Name = facts.Name ?? (Name.Length > 0 ? Name : $"Period {facts.Number}");
        StartDate = facts.StartDate;
        EndDate = facts.EndDate;
        Status = facts.Status;
        return true;
    }
}

public sealed record PartyFacts(Guid Id, Guid OrganizationId, string PartyType, string Code, string Name, string? Category, bool Active);

/// <summary>A customer / supplier (Accounting Engine), without its tax id.</summary>
public sealed class ReportingParty : ProjectionRow
{
    private ReportingParty()
    {
    }

    public Guid Id { get; private set; }
    public Guid OrganizationId { get; private set; }
    public string PartyType { get; private set; } = string.Empty;
    public string Code { get; private set; } = string.Empty;
    public string Name { get; private set; } = string.Empty;
    public string? Category { get; private set; }
    public bool Active { get; private set; } = true;

    public static ReportingParty From(PartyFacts facts, DateTimeOffset at)
    {
        var row = new ReportingParty { Id = facts.Id, OrganizationId = facts.OrganizationId };
        row.Apply(facts, at);
        return row;
    }

    public bool Apply(PartyFacts facts, DateTimeOffset at)
    {
        ArgumentNullException.ThrowIfNull(facts);
        if (!Accept(at))
        {
            return false;
        }

        PartyType = facts.PartyType;
        Code = facts.Code;
        Name = facts.Name;
        Category = string.IsNullOrWhiteSpace(facts.Category) ? null : facts.Category;
        Active = facts.Active;
        return true;
    }

    public bool ApplyNames(string code, string name, DateTimeOffset at)
    {
        if (!Accept(at))
        {
            return false;
        }

        Code = code;
        Name = name;
        return true;
    }

    public bool ApplyStatus(bool active, DateTimeOffset at)
    {
        if (!Accept(at))
        {
            return false;
        }

        Active = active;
        return true;
    }
}
