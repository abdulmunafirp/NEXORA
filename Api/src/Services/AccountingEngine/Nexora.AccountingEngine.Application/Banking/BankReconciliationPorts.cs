using FluentValidation;
using Nexora.AccountingEngine.Domain.Banking;

namespace Nexora.AccountingEngine.Application.Banking;

/// <summary>Error codes of bank reconciliation (CashAndBank.md §1.3).</summary>
public static class ReconciliationErrors
{
    public const string DraftExists = "reconciliation.draft_exists";
    public const string DateNotAfterLast = "reconciliation.date_not_after_last";
    public const string RowInvalid = "reconciliation.row_invalid";
    public const string RowCleared = "reconciliation.row_cleared";
    public const string Difference = "reconciliation.difference";
    public const string NotLatest = "reconciliation.not_latest";
    public const string Completed = "reconciliation.completed";
}

/// <summary>Limits of a reconciliation request.</summary>
public static class ReconciliationLimits
{
    public const int MaxClearedRows = 5000;
    public const int MaxStatementLines = 500;
    public const int ReasonMinLength = 5;
    public const int ReasonMaxLength = 500;
    public const decimal MaxAmount = 999_999_999_999_999m;
}

/// <summary>A GL row of the bank account's ledger account that a reconciliation may tick.</summary>
public sealed record ReconciliationRow(Guid GlEntryId, DateOnly PostingDate, string JournalNumber, string JournalType, Guid JournalId, string Description, decimal Debit, decimal Credit);

/// <summary>Persistence and book reads of bank reconciliations.</summary>
public interface IBankReconciliationRepository
{
    /// <summary>The reconciliation with its items (tracked).</summary>
    Task<BankReconciliation?> GetAsync(Guid organizationId, Guid id, CancellationToken cancellationToken);

    Task<IReadOnlyList<BankReconciliation>> ListAsync(Guid organizationId, Guid bankAccountId, CancellationToken cancellationToken);

    Task<bool> DraftExistsAsync(Guid bankAccountId, CancellationToken cancellationToken);

    /// <summary>The completed reconciliation with the latest statement date, or null.</summary>
    Task<BankReconciliation?> LatestCompletedAsync(Guid bankAccountId, CancellationToken cancellationToken);

    /// <summary>GL rows of the ledger account dated ≤ <paramref name="statementDate"/> not cleared by another reconciliation.</summary>
    Task<IReadOnlyList<ReconciliationRow>> CandidateRowsAsync(Guid organizationId, Guid ledgerAccountId, DateOnly statementDate, Guid reconciliationId, CancellationToken cancellationToken);

    /// <summary>Σ (base debit − base credit) of the ledger account's GL rows dated ≤ <paramref name="asOf"/>.</summary>
    Task<decimal> BookBalanceAsync(Guid organizationId, Guid ledgerAccountId, DateOnly asOf, CancellationToken cancellationToken);

    void Add(BankReconciliation reconciliation);

    void Remove(BankReconciliation reconciliation);

    void ExpectVersion(BankReconciliation reconciliation, uint rowVersion);

    /// <summary>Forces an update of the reconciliation row so the row version is checked and advanced when only its items change.</summary>
    void MarkChanged(BankReconciliation reconciliation);
}

public sealed record ReconciliationRowDto(
    Guid GlEntryId, DateOnly PostingDate, string JournalNumber, string JournalType, Guid JournalId, string Description, decimal Debit, decimal Credit, bool Cleared, DateOnly? ClearedDate);

public sealed record StatementLineDto(DateOnly Date, string Description, decimal Amount);

public sealed record BankReconciliationSummaryDto(
    Guid Id, Guid BankAccountId, DateOnly StatementDate, decimal StatementBalance, string Status, decimal? BookBalance, decimal? UnclearedTotal,
    DateTimeOffset? CompletedAt, string? CompletedBy, DateTimeOffset CreatedAt, uint RowVersion);

/// <summary>The workspace: candidate rows (ticked or not), statement-only lines and the live figures.</summary>
public sealed record BankReconciliationDto(
    BankReconciliationSummaryDto Reconciliation,
    string BankAccountName,
    string CurrencyCode,
    IReadOnlyList<ReconciliationRowDto> Rows,
    IReadOnlyList<StatementLineDto> StatementLines,
    decimal BookBalance,
    decimal UnclearedTotal,
    decimal AdjustedBalance,
    decimal Difference,
    bool CanReopen);

public sealed record StartBankReconciliation(Guid BankAccountId, DateOnly StatementDate, decimal StatementBalance);

public sealed record UpdateBankReconciliationItems(Guid Id, IReadOnlyList<ClearedRowInput> Cleared, IReadOnlyList<StatementLineInput> StatementLines, decimal StatementBalance, uint RowVersion);

public sealed record CompleteBankReconciliation(Guid Id, uint RowVersion);

public sealed record CancelBankReconciliation(Guid Id, uint RowVersion);

public sealed record ReopenBankReconciliation(Guid Id, string Reason, uint RowVersion);

public sealed record GetBankReconciliation(Guid Id);

public sealed record ListBankReconciliations(Guid BankAccountId);

public sealed class StartBankReconciliationValidator : AbstractValidator<StartBankReconciliation>
{
    public StartBankReconciliationValidator()
    {
        RuleFor(c => c.BankAccountId).NotEmpty();
        RuleFor(c => c.StatementDate).NotEmpty();
        RuleFor(c => c.StatementBalance).InclusiveBetween(-ReconciliationLimits.MaxAmount, ReconciliationLimits.MaxAmount);
    }
}

public sealed class UpdateBankReconciliationItemsValidator : AbstractValidator<UpdateBankReconciliationItems>
{
    public UpdateBankReconciliationItemsValidator()
    {
        RuleFor(c => c.Cleared).NotNull().Must(c => c.Count <= ReconciliationLimits.MaxClearedRows).WithMessage($"At most {ReconciliationLimits.MaxClearedRows} cleared rows.");
        RuleFor(c => c.Cleared).Must(c => c.Select(r => r.GlEntryId).Distinct().Count() == c.Count).WithErrorCode(ReconciliationErrors.RowInvalid).WithMessage("A GL row is ticked twice.");
        RuleFor(c => c.StatementLines).NotNull().Must(l => l.Count <= ReconciliationLimits.MaxStatementLines).WithMessage($"At most {ReconciliationLimits.MaxStatementLines} statement lines.");
        RuleForEach(c => c.StatementLines).ChildRules(line =>
        {
            line.RuleFor(l => l.Description).NotEmpty().MaximumLength(BankReconciliation.DescriptionMaxLength);
            line.RuleFor(l => l.Amount).NotEqual(0).InclusiveBetween(-ReconciliationLimits.MaxAmount, ReconciliationLimits.MaxAmount);
        });
        RuleFor(c => c.StatementBalance).InclusiveBetween(-ReconciliationLimits.MaxAmount, ReconciliationLimits.MaxAmount);
    }
}

public sealed class ReopenBankReconciliationValidator : AbstractValidator<ReopenBankReconciliation>
{
    public ReopenBankReconciliationValidator() =>
        RuleFor(c => c.Reason).NotEmpty().Must(r => r.Trim().Length >= ReconciliationLimits.ReasonMinLength).WithMessage($"Give a reason of at least {ReconciliationLimits.ReasonMinLength} characters.")
            .MaximumLength(ReconciliationLimits.ReasonMaxLength);
}
