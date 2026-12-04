using Nexora.BuildingBlocks.Domain;

namespace Nexora.AccountingEngine.Domain.Banking;

/// <summary>Status of a bank reconciliation (CashAndBank.md §1.3).</summary>
public static class ReconciliationStatuses
{
    public const string Draft = "Draft";
    public const string Completed = "Completed";
}

/// <summary>Kinds of reconciliation items: a ticked GL row or a statement-only line.</summary>
public static class ReconciliationItemKinds
{
    public const string Cleared = "Cleared";
    public const string StatementLine = "StatementLine";
}

/// <summary>A GL row ticked as cleared on the statement.</summary>
public sealed record ClearedRowInput(Guid GlEntryId, DateOnly ClearedDate);

/// <summary>A line seen only on the statement (bank charges not yet booked); informational.</summary>
public sealed record StatementLineInput(DateOnly Date, string Description, decimal Amount);

/// <summary>
/// Bank reconciliation (CashAndBank.md §1.3, P2B-Q15): the statement date and closing balance of one bank account, the GL
/// rows ticked as cleared and statement-only lines. Completes only when book balance − uncleared = statement balance
/// (checked by the application); a completed reconciliation is read-only until re-opened. GL rows are never changed.
/// </summary>
public sealed class BankReconciliation : AuditableAggregateRoot<Guid>, IOrganizationScoped
{
    public const int DescriptionMaxLength = 200;

    private readonly List<BankReconciliationItem> _items = [];

    private BankReconciliation()
    {
    }

    public Guid OrganizationId { get; private set; }

    public Guid BankAccountId { get; private set; }

    public DateOnly StatementDate { get; private set; }

    public decimal StatementBalance { get; private set; }

    /// <summary>Book balance at completion (frozen).</summary>
    public decimal? BookBalance { get; private set; }

    /// <summary>Σ uncleared GL rows (debit − credit) at completion (frozen).</summary>
    public decimal? UnclearedTotal { get; private set; }

    public string Status { get; private set; } = ReconciliationStatuses.Draft;

    public DateTimeOffset? CompletedAt { get; private set; }

    public string? CompletedBy { get; private set; }

    public uint RowVersion { get; private set; }

    public IReadOnlyList<BankReconciliationItem> Items => _items;

    public bool IsDraft => Status == ReconciliationStatuses.Draft;

    public static BankReconciliation Start(Guid organizationId, Guid bankAccountId, DateOnly statementDate, decimal statementBalance) => new()
    {
        Id = Guid.CreateVersion7(),
        OrganizationId = organizationId,
        BankAccountId = bankAccountId,
        StatementDate = statementDate,
        StatementBalance = statementBalance,
    };

    /// <summary>Replaces the ticked rows, the statement-only lines and the statement balance (Draft only).</summary>
    public void ReplaceItems(IReadOnlyCollection<ClearedRowInput> cleared, IReadOnlyCollection<StatementLineInput> lines, decimal statementBalance)
    {
        EnsureDraft();
        _items.Clear();
        _items.AddRange(cleared.Select(c => BankReconciliationItem.ClearedRow(Id, c)));
        _items.AddRange(lines.Select(l => BankReconciliationItem.Line(Id, l)));
        StatementBalance = statementBalance;
    }

    /// <summary>Freezes the balances and completes; the caller has checked that the difference is zero.</summary>
    public void Complete(decimal bookBalance, decimal unclearedTotal, string completedBy, DateTimeOffset at)
    {
        EnsureDraft();
        BookBalance = bookBalance;
        UnclearedTotal = unclearedTotal;
        Status = ReconciliationStatuses.Completed;
        CompletedAt = at;
        CompletedBy = completedBy;
    }

    /// <summary>Back to Draft (the caller has checked that it is the latest completed one).</summary>
    public void Reopen()
    {
        if (IsDraft)
        {
            throw new DomainException("reconciliation.not_completed", "Only a completed reconciliation can be re-opened.");
        }

        Status = ReconciliationStatuses.Draft;
        BookBalance = null;
        UnclearedTotal = null;
        CompletedAt = null;
        CompletedBy = null;
    }

    public void EnsureDraft()
    {
        if (!IsDraft)
        {
            throw new DomainException("reconciliation.completed", "The reconciliation is completed and read-only. Re-open it first.");
        }
    }
}

/// <summary>A cleared GL row or a statement-only line of a reconciliation.</summary>
public sealed class BankReconciliationItem
{
    private BankReconciliationItem()
    {
    }

    public Guid Id { get; private set; }

    public Guid ReconciliationId { get; private set; }

    public string ItemKind { get; private set; } = ReconciliationItemKinds.Cleared;

    public Guid? GlEntryId { get; private set; }

    public DateOnly? ClearedDate { get; private set; }

    public DateOnly? StatementDate { get; private set; }

    public string? Description { get; private set; }

    public decimal? Amount { get; private set; }

    internal static BankReconciliationItem ClearedRow(Guid reconciliationId, ClearedRowInput input) => new()
    {
        Id = Guid.CreateVersion7(),
        ReconciliationId = reconciliationId,
        ItemKind = ReconciliationItemKinds.Cleared,
        GlEntryId = input.GlEntryId,
        ClearedDate = input.ClearedDate,
    };

    internal static BankReconciliationItem Line(Guid reconciliationId, StatementLineInput input) => new()
    {
        Id = Guid.CreateVersion7(),
        ReconciliationId = reconciliationId,
        ItemKind = ReconciliationItemKinds.StatementLine,
        StatementDate = input.Date,
        Description = input.Description.Trim(),
        Amount = input.Amount,
    };
}
