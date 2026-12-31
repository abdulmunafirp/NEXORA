using Grpc.Core;
using Microsoft.AspNetCore.Authorization;
using Nexora.AccountingEngine.Application;
using Nexora.AccountingEngine.Application.Parties;
using Nexora.AccountingEngine.Domain.Parties;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Security;
using Nexora.Contracts.Protos.Accounts.V1;
using Wolverine;

namespace Nexora.AccountingEngine.Api.Grpc;

/// <summary>
/// Shared frame of the party-master gRPC methods: service clients only, with the method's permission in the token. A service
/// caller has no user data scope, so the call reads the requested company unscoped (as <c>LedgerFeed</c> does); the returned
/// handle ends that for the call.
/// </summary>
internal static class PartyMasterGrpc
{
    public static IDisposable EnsureServiceCaller(ServerCallContext context, string permission, IDataScope dataScope)
    {
        var http = context.GetHttpContext();
        if (ServiceIdentity.ClientId(http.User) is null)
        {
            throw new RpcException(new Status(StatusCode.PermissionDenied, "This method is available to service clients only."));
        }

        ServiceIdentity.EnsureServicePermission(http, context.Method, permission);
        return dataScope.IgnoreDataScope($"service client {ServiceIdentity.ClientId(http.User)}: party master call filters by the requested company");
    }

    /// <summary>As <see cref="EnsureServiceCaller(ServerCallContext, string, IDataScope)"/>, for methods several service permissions open (the first one the caller holds is checked).</summary>
    public static IDisposable EnsureServiceCaller(ServerCallContext context, IReadOnlyList<string> permissions, IDataScope dataScope)
    {
        ArgumentNullException.ThrowIfNull(permissions);
        var user = context.GetHttpContext().User;
        var held = permissions.FirstOrDefault(p => user.HasClaim(ServiceIdentity.PermissionClaim, p)) ?? permissions[0];
        return EnsureServiceCaller(context, held, dataScope);
    }

    public static Guid ParseId(string? value, string field) =>
        Guid.TryParse(value, out var id) && id != Guid.Empty ? id : throw new RpcException(new Status(StatusCode.InvalidArgument, $"{field} must be a GUID."));
}

/// <summary>
/// gRPC <c>PartyMigration</c> for the Party service (PartyMaster.md §1.8, E-C1-2): the companies the Engine still holds,
/// a paged export of their Phase 2B parties (tax id included – it travels only over this authenticated internal channel
/// and is never logged) and the checksum switch. Service clients with <c>accounts.party.migrate</c> only.
/// </summary>
[Authorize(AuthenticationSchemes = ServiceIdentity.Schemes)]
public sealed class PartyMigrationGrpcService(IMessageBus bus, IDataScope dataScope) : PartyMigration.PartyMigrationBase
{
    public override async Task<ListMigrationCompaniesReply> ListCompanies(ListMigrationCompaniesRequest request, ServerCallContext context)
    {
        using var unscoped = PartyMasterGrpc.EnsureServiceCaller(context, EnginePermissions.PartyMigrate, dataScope);
        var companies = await bus.InvokeAsync<IReadOnlyList<MigrationCompanyFacts>>(new ListMigrationCompanies(), context.CancellationToken);
        var reply = new ListMigrationCompaniesReply();
        reply.Companies.AddRange(companies.Select(c => new MigrationCompany { OrganizationId = c.OrganizationId.ToString(), PartyCount = c.PartyCount }));
        return reply;
    }

    public override async Task<ExportPartiesReply> Export(ExportPartiesRequest request, ServerCallContext context)
    {
        using var unscoped = PartyMasterGrpc.EnsureServiceCaller(context, EnginePermissions.PartyMigrate, dataScope);
        var organizationId = PartyMasterGrpc.ParseId(request.OrganizationId, "organization_id");
        Guid? afterId = string.IsNullOrEmpty(request.AfterId) ? null : PartyMasterGrpc.ParseId(request.AfterId, "after_id");
        var page = await bus.InvokeAsync<ExportEnginePartiesResult>(new ExportEngineParties(organizationId, afterId, request.Limit <= 0 ? 500 : request.Limit), context.CancellationToken);
        var reply = new ExportPartiesReply { HasMore = page.HasMore, LastId = page.LastId?.ToString() ?? string.Empty, Mode = page.Mode };
        reply.Parties.AddRange(page.Parties.Select(ToExport));
        return reply;
    }

    public override async Task<SwitchPartyMasterReply> Switch(SwitchPartyMasterRequest request, ServerCallContext context)
    {
        using var unscoped = PartyMasterGrpc.EnsureServiceCaller(context, EnginePermissions.PartyMigrate, dataScope);
        var organizationId = PartyMasterGrpc.ParseId(request.OrganizationId, "organization_id");
        if (string.IsNullOrWhiteSpace(request.Checksum))
        {
            throw new RpcException(new Status(StatusCode.InvalidArgument, "checksum is required."));
        }

        var hashes = new Dictionary<Guid, string>();
        foreach (var row in request.Rows)
        {
            if (!hashes.TryAdd(PartyMasterGrpc.ParseId(row.PartyId, "rows.party_id"), row.Hash))
            {
                throw new RpcException(new Status(StatusCode.InvalidArgument, "rows must not repeat a party."));
            }
        }

        var result = await bus.InvokeAsync<SwitchPartyMasterResult>(new SwitchPartyMaster(organizationId, request.Checksum, hashes), context.CancellationToken);
        var reply = new SwitchPartyMasterReply { Result = result.Result, EngineCount = result.EngineCount };
        reply.ChangedIds.AddRange(result.ChangedIds.Select(id => id.ToString()));
        reply.MissingIds.AddRange(result.MissingIds.Select(id => id.ToString()));
        reply.ExtraIds.AddRange(result.ExtraIds.Select(id => id.ToString()));
        return reply;
    }

    private static ExportParty ToExport(Party party)
    {
        var row = new ExportParty
        {
            Id = party.Id.ToString(),
            Code = party.Code,
            Name = party.Name,
            PartyType = party.PartyType,
            Category = party.Category ?? string.Empty,
            TaxId = party.TaxId ?? string.Empty,
            Email = party.Email ?? string.Empty,
            Phone = party.Phone ?? string.Empty,
            CreditDays = party.CreditDays,
            Active = party.Active,
            CreatedBy = party.CreatedBy ?? string.Empty,
            CreatedAt = party.CreatedAt.ToString("O"),
        };
        row.Addresses.AddRange(party.Addresses.Select(a => new ExportAddress
        {
            AddressTypeCode = a.AddressTypeCode,
            Line1 = a.Address.Line1,
            Line2 = a.Address.Line2 ?? string.Empty,
            City = a.Address.City ?? string.Empty,
            Region = a.Address.Region ?? string.Empty,
            PostalCode = a.Address.PostalCode ?? string.Empty,
            CountryCode = a.Address.CountryCode ?? string.Empty,
        }));
        row.ControlAccounts.AddRange(party.ControlAccounts.OrderBy(a => a.ControlKind, StringComparer.Ordinal).ThenBy(a => a.SortOrder).Select(a => new ExportControlAccount
        {
            ControlKind = a.ControlKind,
            LedgerAccountId = a.LedgerAccountId.ToString(),
            IsDefault = a.LedgerAccountId == party.ControlAccountFor(a.ControlKind),
            SortOrder = a.SortOrder,
        }));
        return row;
    }
}

/// <summary>
/// gRPC <c>PartyUsage</c> for the Party service (PM-06): whether journal lines or open items refer to a party, per side,
/// so a used party's code and used side stay locked. Service clients with <c>accounts.party.view</c> only.
/// </summary>
[Authorize(AuthenticationSchemes = ServiceIdentity.Schemes)]
public sealed class PartyUsageGrpcService(IMessageBus bus, IDataScope dataScope) : PartyUsage.PartyUsageBase
{
    public override async Task<PartyUsageReply> Get(PartyUsageRequest request, ServerCallContext context)
    {
        using var unscoped = PartyMasterGrpc.EnsureServiceCaller(context, EnginePermissions.PartyView, dataScope);
        var facts = await bus.InvokeAsync<PartyUsageFacts>(
            new GetEnginePartyUsage(PartyMasterGrpc.ParseId(request.OrganizationId, "organization_id"), PartyMasterGrpc.ParseId(request.PartyId, "party_id")), context.CancellationToken);
        return new PartyUsageReply { Used = facts.Used, UsedAsCustomer = facts.UsedAsCustomer, UsedAsSupplier = facts.UsedAsSupplier };
    }
}
