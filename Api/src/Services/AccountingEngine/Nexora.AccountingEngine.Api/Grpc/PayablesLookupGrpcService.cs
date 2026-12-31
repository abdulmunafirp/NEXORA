using System.Globalization;
using Grpc.Core;
using Microsoft.AspNetCore.Authorization;
using Nexora.AccountingEngine.Application;
using Nexora.AccountingEngine.Application.Parties;
using Nexora.AccountingEngine.Domain.Banking;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Security;
using Nexora.Contracts.Protos.Accounts.V1;
using Wolverine;

namespace Nexora.AccountingEngine.Api.Grpc;

/// <summary>
/// gRPC <c>OpenItems</c> (SupplierPayments.md §1.6, C6 Z5): a party's open items for the Purchasing payment screen. Service
/// clients with <c>accounts.payables.lookup</c> (Purchasing) or <c>accounts.receivables.lookup</c> (Sales, C8b) only; the read runs without data scope and keeps the branches the caller names.
/// </summary>
[Authorize(AuthenticationSchemes = ServiceIdentity.Schemes)]
public sealed class OpenItemsGrpcService(IMessageBus bus, IDataScope dataScope) : OpenItems.OpenItemsBase
{
    /// <summary>Purchasing (payables) and, from C8b, Sales (receivables) read open items and bank accounts.</summary>
    internal static readonly IReadOnlyList<string> LookupPermissions = [EnginePermissions.PayablesLookup, EnginePermissions.ReceivablesLookup];

    public override async Task<ListForPartyReply> ListForParty(ListForPartyRequest request, ServerCallContext context)
    {
        using var unscoped = PartyMasterGrpc.EnsureServiceCaller(context, LookupPermissions, dataScope);
        var organizationId = PartyMasterGrpc.ParseId(request.OrganizationId, "organization_id");
        var partyId = PartyMasterGrpc.ParseId(request.PartyId, "party_id");
        if (request.Side is { Length: > 0 } side && side is not ("Dr" or "Cr"))
        {
            throw new RpcException(new Status(StatusCode.InvalidArgument, "side must be Dr, Cr or empty."));
        }

        var units = request.UnitIds.Select(u => PartyMasterGrpc.ParseId(u, "unit_ids")).ToList();
        var result = await bus.InvokeAsync<PartyOpenItems>(new ListPartyOpenItems(organizationId, partyId, request.Side is { Length: > 0 } ? request.Side : null, units), context.CancellationToken);
        var reply = new ListForPartyReply
        {
            PartyFound = result.PartyFound,
            OpenDebit = Amount(result.Items.Where(i => i.Side == "Dr").Sum(i => i.OpenAmount)),
            OpenCredit = Amount(result.Items.Where(i => i.Side == "Cr").Sum(i => i.OpenAmount)),
        };
        reply.Items.AddRange(result.Items.Select(i => new OpenItemInfo
        {
            Id = i.Id.ToString(),
            UnitId = i.OrganizationUnitId.ToString(),
            LedgerAccountId = i.LedgerAccountId.ToString(),
            JournalId = i.JournalId.ToString(),
            JournalNumber = i.JournalNumber,
            Kind = i.Kind,
            Side = i.Side,
            DocumentRef = i.DocumentRef ?? string.Empty,
            DocumentDate = i.DocumentDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            DueDate = i.DueDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            OriginalAmount = Amount(i.OriginalAmount),
            OpenAmount = Amount(i.OpenAmount),
        }));
        return reply;
    }

    internal static string Amount(decimal value) => value.ToString("0.00##", CultureInfo.InvariantCulture);
}

/// <summary>
/// gRPC <c>BankAccountLookup</c> (SupplierPayments.md §1.6, C6 Z5): the company's active bank and cash accounts with masked numbers.
/// Service clients with <c>accounts.payables.lookup</c> or <c>accounts.receivables.lookup</c> only.
/// </summary>
[Authorize(AuthenticationSchemes = ServiceIdentity.Schemes)]
public sealed class BankAccountLookupGrpcService(IMessageBus bus, IDataScope dataScope) : BankAccountLookup.BankAccountLookupBase
{
    private static readonly IReadOnlyList<string> LookupPermissions = OpenItemsGrpcService.LookupPermissions;

    public override async Task<ListBankAccountsReply> List(ListBankAccountsRequest request, ServerCallContext context)
    {
        using var unscoped = PartyMasterGrpc.EnsureServiceCaller(context, LookupPermissions, dataScope);
        var organizationId = PartyMasterGrpc.ParseId(request.OrganizationId, "organization_id");
        var accounts = await bus.InvokeAsync<IReadOnlyList<BankAccount>>(new ListActiveBankAccounts(organizationId), context.CancellationToken);
        var reply = new ListBankAccountsReply();
        reply.Accounts.AddRange(accounts.Select(a => new BankAccountInfo
        {
            Id = a.Id.ToString(),
            Name = a.Name,
            Kind = a.Kind,
            MaskedNumber = SensitiveValues.Mask(a.AccountNumber) ?? string.Empty,
            LedgerAccountId = a.LedgerAccountId.ToString(),
        }));
        return reply;
    }
}
