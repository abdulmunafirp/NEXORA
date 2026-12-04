using FluentValidation;
using Nexora.AccountingEngine.Application.Journals;
using Nexora.AccountingEngine.Application.Organizations;
using Nexora.AccountingEngine.Application.Parties;
using Nexora.AccountingEngine.Domain.Banking;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.BuildingBlocks.Application.Exceptions;

namespace Nexora.AccountingEngine.Application.Banking;

/// <summary>Error codes of bank / cash accounts (CashAndBank.md §1.1).</summary>
public static class BankAccountErrors
{
    public const string LedgerAccountInvalid = "bank_account.ledger_account_invalid";
    public const string LedgerAccountTaken = "bank_account.ledger_account_taken";
    public const string InUse = "bank_account.in_use";
    public const string Unknown = "bank_account.unknown";
    public const string Inactive = "voucher.bank_account_inactive";
}

/// <summary>A GL row of a bank account's ledger account; <paramref name="ClearedDate"/> is set when a completed reconciliation cleared it.</summary>
public sealed record BankTransactionRow(Guid GlEntryId, DateOnly PostingDate, string JournalNumber, string JournalType, Guid JournalId, string Description, decimal Debit, decimal Credit, DateOnly? ClearedDate);

/// <summary>Persistence of bank / cash accounts and their book reads.</summary>
public interface IBankAccountRepository
{
    Task<BankAccount?> GetAsync(Guid organizationId, Guid id, CancellationToken cancellationToken);

    Task<IReadOnlyDictionary<Guid, BankAccount>> GetManyAsync(Guid organizationId, IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken);

    Task<IReadOnlyList<BankAccount>> ListAsync(Guid organizationId, CancellationToken cancellationToken);

    Task<bool> LedgerAccountTakenAsync(Guid organizationId, Guid ledgerAccountId, Guid? exceptId, CancellationToken cancellationToken);

    /// <summary>Whether a voucher refers to the bank account.</summary>
    Task<bool> IsUsedAsync(Guid bankAccountId, CancellationToken cancellationToken);

    /// <summary>Book balance (Σ debit − credit of all periods, caller's scope) per ledger account.</summary>
    Task<IReadOnlyDictionary<Guid, decimal>> BookBalancesAsync(Guid organizationId, IReadOnlyCollection<Guid> ledgerAccountIds, CancellationToken cancellationToken);

    Task<decimal> OpeningAsync(Guid organizationId, Guid ledgerAccountId, DateOnly before, CancellationToken cancellationToken);

    Task<IReadOnlyList<BankTransactionRow>> TransactionsAsync(Guid organizationId, Guid ledgerAccountId, DateOnly from, DateOnly to, CancellationToken cancellationToken);

    void Add(BankAccount account);

    void ExpectVersion(BankAccount account, uint rowVersion);
}

public sealed record BankAccountInput(string Kind, Guid LedgerAccountId, string Name, string? BankName, string? BranchName, string? AccountNumber, string? RoutingCode)
{
    public BankAccountDetails ToDetails() => new(Kind, LedgerAccountId, Name, BankName, BranchName, AccountNumber, RoutingCode);
}

public sealed record BankAccountDto(
    Guid Id,
    string Kind,
    Guid LedgerAccountId,
    string? LedgerAccountCode,
    string? LedgerAccountName,
    string Name,
    string? BankName,
    string? BranchName,
    string? AccountNumberMasked,
    string? RoutingCode,
    string CurrencyCode,
    bool Active,
    decimal BookBalance,
    bool IsUsed,
    uint RowVersion);

public sealed record BankAccountNumberDto(Guid BankAccountId, string? AccountNumber);

public sealed record BankTransactionDto(Guid GlEntryId, DateOnly PostingDate, string JournalNumber, string JournalType, Guid JournalId, string Description, decimal Debit, decimal Credit, decimal Balance, bool Cleared, DateOnly? ClearedDate);

public sealed record BankTransactionsDto(Guid BankAccountId, DateOnly From, DateOnly To, decimal OpeningBalance, IReadOnlyList<BankTransactionDto> Lines, decimal ClosingBalance);

public sealed record CreateBankAccount(BankAccountInput Account);

public sealed record UpdateBankAccount(Guid Id, BankAccountInput Account, uint RowVersion);

public sealed record SetBankAccountStatus(Guid Id, bool Active, uint RowVersion);

public sealed record ListBankAccounts(bool IncludeInactive);

public sealed record GetBankAccount(Guid Id);

public sealed record GetBankAccountNumber(Guid Id);

/// <summary>GL rows of a bank account; <paramref name="Cleared"/> true / false limits the rows to cleared / uncleared ones (running balance over all rows).</summary>
public sealed record GetBankTransactions(Guid Id, DateOnly? From, DateOnly? To, bool? Cleared = null);

public sealed class BankAccountInputValidator : AbstractValidator<BankAccountInput>
{
    public BankAccountInputValidator()
    {
        RuleFor(a => a.Kind).Must(k => BankAccountKinds.All.Contains(k)).WithErrorCode("bank_account.kind_invalid").WithMessage("Kind must be Bank or Cash.");
        RuleFor(a => a.LedgerAccountId).NotEmpty().WithErrorCode(BankAccountErrors.LedgerAccountInvalid).WithMessage("Choose the bank / cash ledger account.");
        RuleFor(a => a.Name).NotEmpty().MaximumLength(BankAccount.NameMaxLength);
        RuleFor(a => a.BankName).MaximumLength(BankAccount.NameMaxLength);
        RuleFor(a => a.BranchName).MaximumLength(BankAccount.NameMaxLength);
        RuleFor(a => a.AccountNumber).MaximumLength(BankAccount.AccountNumberMaxLength);
        RuleFor(a => a.RoutingCode).MaximumLength(BankAccount.RoutingCodeMaxLength);
    }
}

public sealed class CreateBankAccountValidator : AbstractValidator<CreateBankAccount>
{
    public CreateBankAccountValidator() => RuleFor(c => c.Account).NotNull().SetValidator(new BankAccountInputValidator());
}

public sealed class UpdateBankAccountValidator : AbstractValidator<UpdateBankAccount>
{
    public UpdateBankAccountValidator() => RuleFor(c => c.Account).NotNull().SetValidator(new BankAccountInputValidator());
}

/// <summary>Checks, mapping and audit of bank / cash accounts.</summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class BankAccountRules(IBankAccountRepository repository, IChartLookup chart)
{
    public IBankAccountRepository Repository => repository;

    public async Task<BankAccount> RequireAsync(Guid organizationId, Guid id, CancellationToken cancellationToken) =>
        await repository.GetAsync(organizationId, id, cancellationToken) ?? throw new NotFoundException("Bank account", id);

    /// <summary>The ledger account must be active, posting allowed, with control kind = the bank account's kind, and not used by another bank account.</summary>
    public async Task EnsureLedgerAccountAsync(Guid organizationId, BankAccountInput input, Guid? exceptId, CancellationToken cancellationToken)
    {
        var facts = await chart.GetAccountsAsync(organizationId, [input.LedgerAccountId], cancellationToken);
        if (facts.GetValueOrDefault(input.LedgerAccountId) is not { Found: true, Active: true, IsPostingAllowed: true } account || account.ControlKind != input.Kind)
        {
            throw PartyErrors.Invalid(BankAccountErrors.LedgerAccountInvalid, "ledgerAccountId", $"The ledger account must be an active, posting-allowed account with control kind {input.Kind}.");
        }

        if (await repository.LedgerAccountTakenAsync(organizationId, input.LedgerAccountId, exceptId, cancellationToken))
        {
            throw new ConflictException(BankAccountErrors.LedgerAccountTaken, $"Ledger account {account.Code} already has a bank / cash account.");
        }
    }

    public async Task<BankAccountDto> ToDtoAsync(BankAccount account, CancellationToken cancellationToken) =>
        (await ToDtosAsync(account.OrganizationId, [account], cancellationToken))[0] with { IsUsed = await repository.IsUsedAsync(account.Id, cancellationToken) };

    public async Task<IReadOnlyList<BankAccountDto>> ToDtosAsync(Guid organizationId, IReadOnlyList<BankAccount> accounts, CancellationToken cancellationToken)
    {
        var ledgerIds = accounts.Select(a => a.LedgerAccountId).Distinct().ToList();
        var balances = await repository.BookBalancesAsync(organizationId, ledgerIds, cancellationToken);
        IReadOnlyDictionary<Guid, AccountFacts> facts = new Dictionary<Guid, AccountFacts>();
        if (ledgerIds.Count > 0)
        {
            try
            {
                facts = await chart.GetAccountsAsync(organizationId, ledgerIds, cancellationToken);
            }
            catch (DependencyUnavailableException)
            {
                // Account codes are optional for display.
            }
        }

        return accounts.Select(a => new BankAccountDto(a.Id, a.Kind, a.LedgerAccountId, facts.GetValueOrDefault(a.LedgerAccountId)?.Code, facts.GetValueOrDefault(a.LedgerAccountId)?.Name,
            a.Name, a.BankName, a.BranchName, SensitiveValues.Mask(a.AccountNumber), a.RoutingCode, a.CurrencyCode, a.Active, balances.GetValueOrDefault(a.LedgerAccountId), false, a.RowVersion)).ToList();
    }

    public static AuditEntry Audit(string action, BankAccount account, string summary, IReadOnlyDictionary<string, object?>? previous, IReadOnlyDictionary<string, object?>? current) => new()
    {
        Category = AuditCategories.MasterData,
        Action = action,
        Summary = summary,
        EntityType = "BankAccount",
        EntityId = account.Id.ToString(),
        PreviousValues = previous,
        NewValues = current,
    };

    /// <summary>Audit values (account number masked, Phase2B_Overview.md §4.7).</summary>
    public static Dictionary<string, object?> Snapshot(BankAccount account) => new()
    {
        ["kind"] = account.Kind,
        ["ledgerAccountId"] = account.LedgerAccountId,
        ["name"] = account.Name,
        ["bankName"] = account.BankName,
        ["branchName"] = account.BranchName,
        ["accountNumber"] = SensitiveValues.Mask(account.AccountNumber),
        ["routingCode"] = account.RoutingCode,
        ["active"] = account.Active,
    };

    public static void ExpectVersion(IBankAccountRepository repository, BankAccount account, uint rowVersion)
    {
        if (account.RowVersion != rowVersion)
        {
            throw new ConflictException("concurrency_conflict", "The bank account was changed by someone else. Reload it and try again.");
        }

        repository.ExpectVersion(account, rowVersion);
    }
}

public static class CreateBankAccountHandler
{
    public static async Task<BankAccountDto> Handle(CreateBankAccount command, FinancialEntityGuard guard, BankAccountRules rules, IAuditPublisher audit, IUnitOfWork unitOfWork, CancellationToken cancellationToken)
    {
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        await rules.EnsureLedgerAccountAsync(company.Id, command.Account, null, cancellationToken);
        var account = BankAccount.Create(company.Id, JournalRules.BaseCurrency(company), command.Account.ToDetails());
        rules.Repository.Add(account);
        await audit.RecordAsync(BankAccountRules.Audit("accounts.bank-account.created", account, $"{account.Kind} account {account.Name} created.", null, BankAccountRules.Snapshot(account)), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return await rules.ToDtoAsync(account, cancellationToken);
    }
}

public static class UpdateBankAccountHandler
{
    public static async Task<BankAccountDto> Handle(UpdateBankAccount command, FinancialEntityGuard guard, BankAccountRules rules, IAuditPublisher audit, IUnitOfWork unitOfWork, CancellationToken cancellationToken)
    {
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        var account = await rules.RequireAsync(company.Id, command.Id, cancellationToken);
        BankAccountRules.ExpectVersion(rules.Repository, account, command.RowVersion);
        if ((command.Account.LedgerAccountId != account.LedgerAccountId || command.Account.Kind != account.Kind) && await rules.Repository.IsUsedAsync(account.Id, cancellationToken))
        {
            throw new ConflictException(BankAccountErrors.InUse, "The ledger account and kind cannot change once the bank account is used on a voucher.");
        }

        await rules.EnsureLedgerAccountAsync(company.Id, command.Account, account.Id, cancellationToken);
        var before = BankAccountRules.Snapshot(account);
        account.Update(command.Account.ToDetails());
        var (previous, current) = AuditChanges.Diff(before, BankAccountRules.Snapshot(account));
        if (current is { Count: > 0 })
        {
            await audit.RecordAsync(BankAccountRules.Audit("accounts.bank-account.updated", account, $"Bank account {account.Name} updated.", previous, current), cancellationToken);
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }

        return await rules.ToDtoAsync(account, cancellationToken);
    }
}

public static class SetBankAccountStatusHandler
{
    public static async Task<BankAccountDto> Handle(SetBankAccountStatus command, FinancialEntityGuard guard, BankAccountRules rules, IAuditPublisher audit, IUnitOfWork unitOfWork, CancellationToken cancellationToken)
    {
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        var account = await rules.RequireAsync(company.Id, command.Id, cancellationToken);
        BankAccountRules.ExpectVersion(rules.Repository, account, command.RowVersion);
        if (account.Active == command.Active)
        {
            throw new ConflictException("bank_account.status_unchanged", command.Active ? "The bank account is already active." : "The bank account is already inactive.");
        }

        account.SetActive(command.Active);
        await audit.RecordAsync(BankAccountRules.Audit("accounts.bank-account.status-changed", account, $"Bank account {account.Name} {(account.Active ? "reactivated" : "deactivated")}.",
            new Dictionary<string, object?> { ["active"] = !account.Active }, new Dictionary<string, object?> { ["active"] = account.Active }), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return await rules.ToDtoAsync(account, cancellationToken);
    }
}

public static class ListBankAccountsHandler
{
    public static async Task<IReadOnlyList<BankAccountDto>> Handle(ListBankAccounts query, FinancialEntityGuard guard, BankAccountRules rules, CancellationToken cancellationToken)
    {
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var accounts = (await rules.Repository.ListAsync(company.Id, cancellationToken)).Where(a => query.IncludeInactive || a.Active)
            .OrderBy(a => a.Kind).ThenBy(a => a.Name, StringComparer.OrdinalIgnoreCase).ToList();
        return await rules.ToDtosAsync(company.Id, accounts, cancellationToken);
    }
}

public static class GetBankAccountHandler
{
    public static async Task<BankAccountDto> Handle(GetBankAccount query, FinancialEntityGuard guard, BankAccountRules rules, CancellationToken cancellationToken)
    {
        var company = await guard.RequireCompanyAsync(cancellationToken);
        return await rules.ToDtoAsync(await rules.RequireAsync(company.Id, query.Id, cancellationToken), cancellationToken);
    }
}

/// <summary>Reveals the account number to a configurer; audited (Security) without the value.</summary>
public static class GetBankAccountNumberHandler
{
    public static async Task<BankAccountNumberDto> Handle(GetBankAccountNumber query, FinancialEntityGuard guard, BankAccountRules rules, IAuditPublisher audit, IUnitOfWork unitOfWork, CancellationToken cancellationToken)
    {
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var account = await rules.RequireAsync(company.Id, query.Id, cancellationToken);
        await audit.RecordAsync(BankAccountRules.Audit("accounts.bank-account.number-viewed", account, $"Account number of {account.Name} viewed.", null, null) with { Category = AuditCategories.Security }, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return new BankAccountNumberDto(account.Id, account.AccountNumber);
    }
}

/// <summary>GL rows of the bank account's ledger account with running balance and cleared status (default: this year to date).</summary>
public static class GetBankTransactionsHandler
{
    public static async Task<BankTransactionsDto> Handle(GetBankTransactions query, FinancialEntityGuard guard, BankAccountRules rules, TimeProvider timeProvider, CancellationToken cancellationToken)
    {
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var account = await rules.RequireAsync(company.Id, query.Id, cancellationToken);
        var to = query.To ?? DateOnly.FromDateTime(timeProvider.GetUtcNow().UtcDateTime);
        var from = query.From ?? new DateOnly(to.Year, 1, 1);
        var opening = await rules.Repository.OpeningAsync(company.Id, account.LedgerAccountId, from, cancellationToken);
        var balance = opening;
        var lines = new List<BankTransactionDto>();
        foreach (var r in await rules.Repository.TransactionsAsync(company.Id, account.LedgerAccountId, from, to, cancellationToken))
        {
            balance += r.Debit - r.Credit;
            if (query.Cleared is null || query.Cleared == (r.ClearedDate is not null))
            {
                lines.Add(new BankTransactionDto(r.GlEntryId, r.PostingDate, r.JournalNumber, r.JournalType, r.JournalId, r.Description, r.Debit, r.Credit, balance, r.ClearedDate is not null, r.ClearedDate));
            }
        }

        return new BankTransactionsDto(account.Id, from, to, opening, lines, balance);
    }
}
