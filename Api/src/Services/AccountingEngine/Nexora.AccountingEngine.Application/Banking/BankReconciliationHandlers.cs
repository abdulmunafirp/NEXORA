using System.Globalization;
using Nexora.AccountingEngine.Domain.Banking;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.BuildingBlocks.Application.Exceptions;

namespace Nexora.AccountingEngine.Application.Banking;

/// <summary>Starts a Draft: one Draft per bank account, statement date after the last completed one (CashAndBank.md §1.3 step 1).</summary>
public static class StartBankReconciliationHandler
{
    public static async Task<BankReconciliationDto> Handle(StartBankReconciliation command, ReconciliationRules rules, IAuditPublisher audit, IUnitOfWork unitOfWork, CancellationToken cancellationToken)
    {
        var companyId = await rules.RequireCompanyScopeAsync(true, cancellationToken);
        var account = await rules.Banks.RequireAsync(companyId, command.BankAccountId, cancellationToken);
        if (await rules.Repository.DraftExistsAsync(account.Id, cancellationToken))
        {
            throw new ConflictException(ReconciliationErrors.DraftExists, $"{account.Name} already has a draft reconciliation. Complete or cancel it first.");
        }

        if (await rules.Repository.LatestCompletedAsync(account.Id, cancellationToken) is { } last && command.StatementDate <= last.StatementDate)
        {
            throw new ConflictException(ReconciliationErrors.DateNotAfterLast, $"The statement date must be after {last.StatementDate:yyyy-MM-dd}, the last completed reconciliation of {account.Name}.");
        }

        var reconciliation = BankReconciliation.Start(companyId, account.Id, command.StatementDate, command.StatementBalance);
        rules.Repository.Add(reconciliation);
        await audit.RecordAsync(ReconciliationRules.Audit("accounts.bank-reconciliation.started", reconciliation,
            $"Reconciliation of {account.Name} to {command.StatementDate:yyyy-MM-dd} started.", ReconciliationRules.Snapshot(reconciliation, [])), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return await rules.ToDtoAsync(reconciliation, cancellationToken);
    }
}

/// <summary>Replaces the ticked rows, statement-only lines and statement balance of a Draft (step 3).</summary>
public static class UpdateBankReconciliationItemsHandler
{
    public static async Task<BankReconciliationDto> Handle(UpdateBankReconciliationItems command, ReconciliationRules rules, IUnitOfWork unitOfWork, CancellationToken cancellationToken)
    {
        var companyId = await rules.RequireCompanyScopeAsync(true, cancellationToken);
        var reconciliation = await BankReconciliationSteps.RequireDraftAsync(rules, companyId, command.Id, command.RowVersion, cancellationToken);
        var account = await rules.Banks.RequireAsync(companyId, reconciliation.BankAccountId, cancellationToken);
        var candidates = await rules.Repository.CandidateRowsAsync(companyId, account.LedgerAccountId, reconciliation.StatementDate, reconciliation.Id, cancellationToken);
        ReconciliationRules.EnsureTicksValid(candidates, command.Cleared, reconciliation.StatementDate);
        reconciliation.ReplaceItems(command.Cleared, command.StatementLines, command.StatementBalance);
        rules.Repository.MarkChanged(reconciliation);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return await rules.ToDtoAsync(reconciliation, cancellationToken);
    }
}

/// <summary>Completes when book balance − uncleared = statement balance (step 4, exit X7); freezes the figures.</summary>
public static class CompleteBankReconciliationHandler
{
    public static async Task<BankReconciliationDto> Handle(
        CompleteBankReconciliation command, ReconciliationRules rules, ICurrentUser currentUser, IAuditPublisher audit, IUnitOfWork unitOfWork, TimeProvider timeProvider, CancellationToken cancellationToken)
    {
        var companyId = await rules.RequireCompanyScopeAsync(true, cancellationToken);
        var reconciliation = await BankReconciliationSteps.RequireDraftAsync(rules, companyId, command.Id, command.RowVersion, cancellationToken);
        var account = await rules.Banks.RequireAsync(companyId, reconciliation.BankAccountId, cancellationToken);
        var figures = await rules.FiguresAsync(reconciliation, account.LedgerAccountId, cancellationToken);
        var difference = figures.DifferenceTo(reconciliation.StatementBalance);
        if (difference != 0)
        {
            throw new ConflictException(ReconciliationErrors.Difference,
                $"Book balance {Amount(figures.BookBalance)} − uncleared {Amount(figures.UnclearedTotal)} = {Amount(figures.AdjustedBalance)} differs from the statement balance {Amount(reconciliation.StatementBalance)} by {Amount(difference)}.");
        }

        reconciliation.Complete(figures.BookBalance, figures.UnclearedTotal, currentUser.UserId ?? "unknown", timeProvider.GetUtcNow());
        await audit.RecordAsync(ReconciliationRules.Audit("accounts.bank-reconciliation.completed", reconciliation,
            $"Reconciliation of {account.Name} to {reconciliation.StatementDate:yyyy-MM-dd} completed.", ReconciliationRules.Snapshot(reconciliation, figures.Rows)), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return await rules.ToDtoAsync(reconciliation, cancellationToken);
    }

    private static string Amount(decimal value) => value.ToString("N2", CultureInfo.InvariantCulture);
}

/// <summary>Deletes a Draft with its items (step 5).</summary>
public static class CancelBankReconciliationHandler
{
    public static async Task<BankReconciliationSummaryDto> Handle(CancelBankReconciliation command, ReconciliationRules rules, IAuditPublisher audit, IUnitOfWork unitOfWork, CancellationToken cancellationToken)
    {
        var companyId = await rules.RequireCompanyScopeAsync(true, cancellationToken);
        var reconciliation = await BankReconciliationSteps.RequireDraftAsync(rules, companyId, command.Id, command.RowVersion, cancellationToken);
        var account = await rules.Banks.RequireAsync(companyId, reconciliation.BankAccountId, cancellationToken);
        var snapshot = ReconciliationRules.Snapshot(reconciliation, []);
        rules.Repository.Remove(reconciliation);
        await audit.RecordAsync(ReconciliationRules.Audit("accounts.bank-reconciliation.cancelled", reconciliation,
            $"Draft reconciliation of {account.Name} to {reconciliation.StatementDate:yyyy-MM-dd} cancelled.", snapshot), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return ReconciliationRules.Summary(reconciliation);
    }
}

/// <summary>Re-opens the latest completed reconciliation (to fix a wrong tick) when the account has no other Draft (step 5).</summary>
public static class ReopenBankReconciliationHandler
{
    public static async Task<BankReconciliationDto> Handle(ReopenBankReconciliation command, ReconciliationRules rules, IAuditPublisher audit, IUnitOfWork unitOfWork, CancellationToken cancellationToken)
    {
        var companyId = await rules.RequireCompanyScopeAsync(true, cancellationToken);
        var reconciliation = await rules.RequireAsync(companyId, command.Id, cancellationToken);
        ReconciliationRules.ExpectVersion(rules.Repository, reconciliation, command.RowVersion);
        var latest = await rules.Repository.LatestCompletedAsync(reconciliation.BankAccountId, cancellationToken);
        if (reconciliation.IsDraft || latest?.Id != reconciliation.Id)
        {
            throw new ConflictException(ReconciliationErrors.NotLatest, "Only the latest completed reconciliation of a bank account can be re-opened.");
        }

        if (await rules.Repository.DraftExistsAsync(reconciliation.BankAccountId, cancellationToken))
        {
            throw new ConflictException(ReconciliationErrors.DraftExists, "The bank account has a draft reconciliation. Cancel it before re-opening this one.");
        }

        var values = new Dictionary<string, object?> { ["reason"] = command.Reason.Trim(), ["statementDate"] = reconciliation.StatementDate, ["previousBookBalance"] = reconciliation.BookBalance };
        reconciliation.Reopen();
        await audit.RecordAsync(ReconciliationRules.Audit("accounts.bank-reconciliation.reopened", reconciliation,
            $"Reconciliation to {reconciliation.StatementDate:yyyy-MM-dd} re-opened: {command.Reason.Trim()}", values), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return await rules.ToDtoAsync(reconciliation, cancellationToken);
    }
}

public static class GetBankReconciliationHandler
{
    public static async Task<BankReconciliationDto> Handle(GetBankReconciliation query, ReconciliationRules rules, CancellationToken cancellationToken)
    {
        var companyId = await rules.RequireCompanyScopeAsync(false, cancellationToken);
        return await rules.ToDtoAsync(await rules.RequireAsync(companyId, query.Id, cancellationToken), cancellationToken);
    }
}

/// <summary>Reconciliations of one bank account, latest statement first.</summary>
public static class ListBankReconciliationsHandler
{
    public static async Task<IReadOnlyList<BankReconciliationSummaryDto>> Handle(ListBankReconciliations query, ReconciliationRules rules, CancellationToken cancellationToken)
    {
        var companyId = await rules.RequireCompanyScopeAsync(false, cancellationToken);
        var account = await rules.Banks.RequireAsync(companyId, query.BankAccountId, cancellationToken);
        var list = await rules.Repository.ListAsync(companyId, account.Id, cancellationToken);
        return list.OrderByDescending(r => r.StatementDate).Select(ReconciliationRules.Summary).ToList();
    }
}

/// <summary>Shared step: load a reconciliation, check the row version and that it is still a Draft (409 otherwise).</summary>
public static class BankReconciliationSteps
{
    public static async Task<BankReconciliation> RequireDraftAsync(ReconciliationRules rules, Guid companyId, Guid id, uint rowVersion, CancellationToken cancellationToken)
    {
        var reconciliation = await rules.RequireAsync(companyId, id, cancellationToken);
        ReconciliationRules.ExpectVersion(rules.Repository, reconciliation, rowVersion);
        return reconciliation.IsDraft
            ? reconciliation
            : throw new ConflictException(ReconciliationErrors.Completed, "The reconciliation is completed and read-only. Re-open it first.");
    }
}
