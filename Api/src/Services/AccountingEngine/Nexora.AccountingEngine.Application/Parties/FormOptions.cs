using Nexora.AccountingEngine.Application.Banking;
using Nexora.AccountingEngine.Application.Journals;
using Nexora.AccountingEngine.Application.Organizations;
using Nexora.AccountingEngine.Domain.Parties;

namespace Nexora.AccountingEngine.Application.Parties;

/// <summary>
/// A party offered on journal / voucher lines (active parties of the company): default receivable / payable account and
/// every assigned account of each kind (default first).
/// </summary>
public sealed record PartyOptionDto(
    Guid Id, string Code, string Name, string PartyType, Guid? ReceivableAccountId, Guid? PayableAccountId, IReadOnlyList<Guid> ReceivableAccountIds, IReadOnlyList<Guid> PayableAccountIds);

/// <summary>A bank / cash account offered on vouchers (active accounts of the company).</summary>
public sealed record BankAccountOptionDto(Guid Id, string Kind, string Name, Guid LedgerAccountId);

/// <summary>Active parties for the line grids (served under the screen's own view permission).</summary>
public sealed record GetPartyOptions;

/// <summary>Active bank / cash accounts for the voucher form.</summary>
public sealed record GetBankAccountOptions;

/// <summary>Postable accounts with one of the control kinds (party form: Receivable / Payable; bank form: Bank / Cash).</summary>
public sealed record GetControlAccountOptions(IReadOnlyList<string> ControlKinds);

public static class GetPartyOptionsHandler
{
    public static async Task<IReadOnlyList<PartyOptionDto>> Handle(GetPartyOptions query, FinancialEntityGuard guard, IPartyRepository parties, CancellationToken cancellationToken)
    {
        var company = await guard.RequireCompanyAsync(cancellationToken);
        return (await parties.ListActiveAsync(company.Id, cancellationToken))
            .Select(p => new PartyOptionDto(p.Id, p.Code, p.Name, p.PartyType, p.ReceivableAccountId, p.PayableAccountId,
                p.ControlAccountsOf(PartyControlKinds.Receivable), p.ControlAccountsOf(PartyControlKinds.Payable))).ToList();
    }
}

public static class GetBankAccountOptionsHandler
{
    public static async Task<IReadOnlyList<BankAccountOptionDto>> Handle(GetBankAccountOptions query, FinancialEntityGuard guard, IBankAccountRepository bankAccounts, CancellationToken cancellationToken)
    {
        var company = await guard.RequireCompanyAsync(cancellationToken);
        return (await bankAccounts.ListAsync(company.Id, cancellationToken)).Where(a => a.Active).OrderBy(a => a.Kind).ThenBy(a => a.Name, StringComparer.OrdinalIgnoreCase)
            .Select(a => new BankAccountOptionDto(a.Id, a.Kind, a.Name, a.LedgerAccountId)).ToList();
    }
}

public static class GetControlAccountOptionsHandler
{
    public static async Task<IReadOnlyList<PostableAccountDto>> Handle(GetControlAccountOptions query, FinancialEntityGuard guard, IChartLookup chart, CancellationToken cancellationToken)
    {
        var company = await guard.RequireCompanyAsync(cancellationToken);
        return (await chart.GetPostableAccountsAsync(company.Id, cancellationToken)).Where(a => a.ControlKind is not null && query.ControlKinds.Contains(a.ControlKind)).ToList();
    }
}
