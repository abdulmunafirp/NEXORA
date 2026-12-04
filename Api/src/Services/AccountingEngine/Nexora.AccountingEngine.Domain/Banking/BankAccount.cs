using Nexora.BuildingBlocks.Domain;

namespace Nexora.AccountingEngine.Domain.Banking;

/// <summary>Kinds of bank / cash accounts (CashAndBank.md §1.1); equal to the ledger account's control kind.</summary>
public static class BankAccountKinds
{
    public const string Bank = "Bank";
    public const string Cash = "Cash";

    public static IReadOnlyList<string> All { get; } = [Bank, Cash];
}

/// <summary>Editable fields of a bank / cash account.</summary>
public sealed record BankAccountDetails(
    string Kind,
    Guid LedgerAccountId,
    string Name,
    string? BankName,
    string? BranchName,
    string? AccountNumber,
    string? RoutingCode);

/// <summary>
/// Where money is held (CashAndBank.md §1.1): one Bank or Cash control ledger account with the bank details printed on
/// vouchers. Company-level. The account number is sensitive (masked outside the reveal endpoint, never logged).
/// </summary>
public sealed class BankAccount : AuditableAggregateRoot<Guid>, IOrganizationScoped
{
    public const int NameMaxLength = 200;
    public const int AccountNumberMaxLength = 34;
    public const int RoutingCodeMaxLength = 20;

    private BankAccount()
    {
    }

    public Guid OrganizationId { get; private set; }

    public string Kind { get; private set; } = BankAccountKinds.Bank;

    public Guid LedgerAccountId { get; private set; }

    public string Name { get; private set; } = string.Empty;

    public string? BankName { get; private set; }

    public string? BranchName { get; private set; }

    public string? AccountNumber { get; private set; }

    public string? RoutingCode { get; private set; }

    public string CurrencyCode { get; private set; } = string.Empty;

    public bool Active { get; private set; }

    public uint RowVersion { get; private set; }

    public static BankAccount Create(Guid organizationId, string currencyCode, BankAccountDetails details)
    {
        var account = new BankAccount { Id = Guid.CreateVersion7(), OrganizationId = organizationId, CurrencyCode = currencyCode, Active = true };
        account.Update(details);
        return account;
    }

    public void Update(BankAccountDetails details)
    {
        ArgumentNullException.ThrowIfNull(details);
        if (!BankAccountKinds.All.Contains(details.Kind))
        {
            throw new DomainException("bank_account.kind_invalid", "Kind must be Bank or Cash.");
        }

        Kind = details.Kind;
        LedgerAccountId = details.LedgerAccountId;
        Name = details.Name.Trim();
        BankName = Clean(details.BankName);
        BranchName = Clean(details.BranchName);
        AccountNumber = Clean(details.AccountNumber);
        RoutingCode = Clean(details.RoutingCode)?.ToUpperInvariant();
    }

    public void SetActive(bool active) => Active = active;

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
