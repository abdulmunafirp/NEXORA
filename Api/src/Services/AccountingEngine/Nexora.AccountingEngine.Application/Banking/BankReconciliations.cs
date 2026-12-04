using FluentValidation.Results;
using Nexora.AccountingEngine.Application.Organizations;
using Nexora.AccountingEngine.Domain.Banking;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.BuildingBlocks.Application.Exceptions;

namespace Nexora.AccountingEngine.Application.Banking;

/// <summary>Live figures of a reconciliation: book balance at the statement date, the uncleared rows and the difference.</summary>
public sealed record ReconciliationFigures(decimal BookBalance, decimal UnclearedTotal, IReadOnlyList<ReconciliationRow> Rows)
{
    public decimal AdjustedBalance => BookBalance - UnclearedTotal;

    /// <summary>Statement balance − (book balance − uncleared); completion needs 0 (exit X7).</summary>
    public decimal DifferenceTo(decimal statementBalance) => statementBalance - AdjustedBalance;
}

/// <summary>Checks, figures, mapping and audit of bank reconciliations (CashAndBank.md §1.3).</summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class ReconciliationRules(IBankReconciliationRepository repository, BankAccountRules banks, IDataScope dataScope, FinancialEntityGuard guard)
{
    public IBankReconciliationRepository Repository => repository;

    public BankAccountRules Banks => banks;

    /// <summary>The company, when the caller sees every branch (reconciliation reads rows of all branches); otherwise 403.</summary>
    public async Task<Guid> RequireCompanyScopeAsync(bool forChange, CancellationToken cancellationToken)
    {
        var company = forChange ? await guard.RequireActiveCompanyAsync(cancellationToken) : await guard.RequireCompanyAsync(cancellationToken);
        if (!dataScope.IsIgnored && dataScope.Current is not { AllUnits: true, OwnOnly: false, AssignedOnly: false })
        {
            throw new DataScopeDeniedException("BankReconciliation", company.Id, null);
        }

        return company.Id;
    }

    public async Task<BankReconciliation> RequireAsync(Guid organizationId, Guid id, CancellationToken cancellationToken) =>
        await repository.GetAsync(organizationId, id, cancellationToken) ?? throw new NotFoundException("Bank reconciliation", id);

    public static void ExpectVersion(IBankReconciliationRepository repository, BankReconciliation reconciliation, uint rowVersion)
    {
        if (reconciliation.RowVersion != rowVersion)
        {
            throw new ConflictException("concurrency_conflict", "The reconciliation was changed by someone else. Reload it and try again.");
        }

        repository.ExpectVersion(reconciliation, rowVersion);
    }

    public async Task<ReconciliationFigures> FiguresAsync(BankReconciliation reconciliation, Guid ledgerAccountId, CancellationToken cancellationToken)
    {
        var book = await repository.BookBalanceAsync(reconciliation.OrganizationId, ledgerAccountId, reconciliation.StatementDate, cancellationToken);
        var rows = await repository.CandidateRowsAsync(reconciliation.OrganizationId, ledgerAccountId, reconciliation.StatementDate, reconciliation.Id, cancellationToken);
        var ticked = reconciliation.Items.Where(i => i.GlEntryId is not null).Select(i => i.GlEntryId!.Value).ToHashSet();
        var uncleared = rows.Where(r => !ticked.Contains(r.GlEntryId)).Sum(r => r.Debit - r.Credit);
        return new ReconciliationFigures(book, uncleared, rows);
    }

    /// <summary>Each ticked row must be a candidate (this ledger account, dated ≤ statement date, not cleared elsewhere) with a cleared date between its posting date and the statement date.</summary>
    public static void EnsureTicksValid(IReadOnlyList<ReconciliationRow> candidates, IReadOnlyList<ClearedRowInput> cleared, DateOnly statementDate)
    {
        var byId = candidates.ToDictionary(r => r.GlEntryId);
        var failures = cleared.Select((c, i) => (c, i))
            .Where(x => !byId.TryGetValue(x.c.GlEntryId, out var row) || x.c.ClearedDate < row.PostingDate || x.c.ClearedDate > statementDate)
            .Select(x => new ValidationFailure($"cleared[{x.i}]", "The row is not an uncleared GL row of this bank account up to the statement date, or its cleared date is outside posting date … statement date.") { ErrorCode = ReconciliationErrors.RowInvalid })
            .ToList();
        if (failures.Count > 0)
        {
            throw new FluentValidation.ValidationException(failures);
        }
    }

    public static BankReconciliationSummaryDto Summary(BankReconciliation r) =>
        new(r.Id, r.BankAccountId, r.StatementDate, r.StatementBalance, r.Status, r.BookBalance, r.UnclearedTotal, r.CompletedAt, r.CompletedBy, r.CreatedAt, r.RowVersion);

    public async Task<BankReconciliationDto> ToDtoAsync(BankReconciliation reconciliation, CancellationToken cancellationToken)
    {
        var account = await banks.RequireAsync(reconciliation.OrganizationId, reconciliation.BankAccountId, cancellationToken);
        var figures = await FiguresAsync(reconciliation, account.LedgerAccountId, cancellationToken);
        var clearedOn = reconciliation.Items.Where(i => i.GlEntryId is not null).ToDictionary(i => i.GlEntryId!.Value, i => i.ClearedDate);
        var rows = figures.Rows.Select(r => new ReconciliationRowDto(r.GlEntryId, r.PostingDate, r.JournalNumber, r.JournalType, r.JournalId, r.Description, r.Debit, r.Credit,
            clearedOn.ContainsKey(r.GlEntryId), clearedOn.GetValueOrDefault(r.GlEntryId))).ToList();
        var lines = reconciliation.Items.Where(i => i.ItemKind == ReconciliationItemKinds.StatementLine)
            .Select(i => new StatementLineDto(i.StatementDate!.Value, i.Description!, i.Amount!.Value)).OrderBy(l => l.Date).ToList();
        var latest = await repository.LatestCompletedAsync(reconciliation.BankAccountId, cancellationToken);
        var canReopen = !reconciliation.IsDraft && latest?.Id == reconciliation.Id;
        return new BankReconciliationDto(Summary(reconciliation), account.Name, account.CurrencyCode, rows, lines, figures.BookBalance, figures.UnclearedTotal,
            figures.AdjustedBalance, figures.DifferenceTo(reconciliation.StatementBalance), canReopen);
    }

    public static AuditEntry Audit(string action, BankReconciliation r, string summary, IReadOnlyDictionary<string, object?>? values) => new()
    {
        Category = AuditCategories.Transaction,
        Action = action,
        Summary = summary,
        EntityType = "BankReconciliation",
        EntityId = r.Id.ToString(),
        NewValues = values,
    };

    /// <summary>Audit values: statement figures and the cleared count and amount.</summary>
    public static Dictionary<string, object?> Snapshot(BankReconciliation r, IReadOnlyList<ReconciliationRow> rows)
    {
        var ticked = r.Items.Where(i => i.GlEntryId is not null).Select(i => i.GlEntryId!.Value).ToHashSet();
        return new()
        {
            ["bankAccountId"] = r.BankAccountId,
            ["statementDate"] = r.StatementDate,
            ["statementBalance"] = r.StatementBalance,
            ["clearedCount"] = ticked.Count,
            ["clearedAmount"] = rows.Where(x => ticked.Contains(x.GlEntryId)).Sum(x => x.Debit - x.Credit),
            ["status"] = r.Status,
        };
    }
}
