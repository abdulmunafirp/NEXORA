using System.Globalization;
using Grpc.Core;
using Microsoft.AspNetCore.Authorization;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Security;
using Nexora.BuildingBlocks.Security.Authorization;
using Nexora.Contracts.Protos.Parties.V1;
using Nexora.Party.Application;
using Nexora.Party.Application.Lookup;
using Nexora.Party.Domain.Parties;

namespace Nexora.Party.Api.Grpc;

/// <summary>
/// gRPC <c>PartyLookup</c> (PartyMaster.md §1.9) for Sales, Purchasing, Inventory and Reporting. A service caller needs
/// <c>parties.party.lookup</c> in its token, may ask for any company and gets the GSTIN; a user caller answers only for the
/// token's organisation, with the view permission of each party's type and the branch restriction of the data scope.
/// A party the caller may not see is NOT_FOUND (never revealing that it exists).
/// </summary>
[Authorize(AuthenticationSchemes = ServiceIdentity.Schemes)]
public sealed class PartyLookupGrpcService(PartyLookupService lookup, ICurrentUser currentUser, IDataScope dataScope) : PartyLookup.PartyLookupBase
{
    public override async Task<PartyInfo> Get(GetPartyRequest request, ServerCallContext context)
    {
        var (organizationId, caller) = await CallerAsync(context, request.OrganizationId);
        var partyId = ParseId(request.PartyId, "party_id");
        var item = (await lookup.GetManyAsync(organizationId, [partyId], caller, context.CancellationToken)).FirstOrDefault()
            ?? throw new RpcException(new Status(StatusCode.NotFound, "The party was not found."));
        return ToInfo(item);
    }

    public override async Task<GetPartiesReply> GetMany(GetPartiesRequest request, ServerCallContext context)
    {
        var (organizationId, caller) = await CallerAsync(context, request.OrganizationId);
        if (request.PartyIds.Count > PartyLookupService.MaxIds)
        {
            throw new RpcException(new Status(StatusCode.InvalidArgument, $"At most {PartyLookupService.MaxIds} ids per call."));
        }

        var ids = request.PartyIds.Select(id => ParseId(id, "party_ids")).Distinct().ToList();
        var reply = new GetPartiesReply();
        reply.Parties.AddRange((await lookup.GetManyAsync(organizationId, ids, caller, context.CancellationToken)).Select(ToInfo));
        return reply;
    }

    public override async Task<GetPartiesReply> Search(SearchPartiesRequest request, ServerCallContext context)
    {
        var (organizationId, caller) = await CallerAsync(context, request.OrganizationId);
        var kind = string.IsNullOrEmpty(request.Kind) ? null : request.Kind;
        if (kind is not (null or PartyTypes.Customer or PartyTypes.Supplier) || (request.SupplierType.Length > 0 && !SupplierTypes.All.Contains(request.SupplierType)))
        {
            throw new RpcException(new Status(StatusCode.InvalidArgument, "kind must be Customer or Supplier; supplier_type one of the supplier types."));
        }

        Guid? unit = string.IsNullOrEmpty(request.UnitId) ? null : ParseId(request.UnitId, "unit_id");
        var take = request.Take is > 0 and <= 100 ? request.Take : 20;
        var items = await lookup.SearchAsync(organizationId, request.Query, kind, string.IsNullOrEmpty(request.SupplierType) ? null : request.SupplierType, unit,
            request.IncludeInactive, take, caller, context.CancellationToken);
        var reply = new GetPartiesReply();
        reply.Parties.AddRange(items.Select(ToInfo));
        return reply;
    }

    private async Task<(Guid OrganizationId, LookupCaller Caller)> CallerAsync(ServerCallContext context, string organization)
    {
        var http = context.GetHttpContext();
        var organizationId = ParseId(organization, "organization_id");
        if (ServiceIdentity.EnsureServicePermission(http, context.Method, PartyPermissions.Lookup))
        {
            return (organizationId, new LookupCaller(true, true, true, true, null));
        }

        if (currentUser.OrganizationId != organizationId)
        {
            throw new RpcException(new Status(StatusCode.PermissionDenied, "Parties are answered only for the token's organisation."));
        }

        var evaluator = http.RequestServices.GetRequiredService<IPermissionEvaluator>();
        async Task<bool> Has(string permission) => await evaluator.EvaluateAsync(http.User, permission, context.CancellationToken) == PermissionDecision.Granted;
        var customers = await Has(PartyPermissions.CustomerView);
        var suppliers = await Has(PartyPermissions.SupplierView);
        if (!customers && !suppliers)
        {
            throw new RpcException(new Status(StatusCode.PermissionDenied, "The caller may not view customers or suppliers."));
        }

        var scope = dataScope.Current;
        return (organizationId, new LookupCaller(false, customers, suppliers, await Has(PartyPermissions.TaxIdReveal), scope.AllUnits ? null : scope.UnitIds));
    }

    private static PartyInfo ToInfo(PartyLookupItem item)
    {
        var p = item.Party;
        var info = new PartyInfo
        {
            Id = p.Id.ToString(),
            Code = p.Code,
            Name = p.Name,
            DisplayName = p.DisplayName,
            PartyType = p.PartyType,
            SupplierType = p.SupplierType ?? string.Empty,
            Category = p.Category ?? string.Empty,
            Active = p.Active,
            IsWalkIn = p.IsWalkIn,
            WalkInUnitId = p.WalkInUnitId?.ToString() ?? string.Empty,
            RegistrationType = p.RegistrationType,
            StateCode = p.StateCode ?? string.Empty,
            HasGstin = p.Gstin is not null,
            Gstin = item.Gstin ?? string.Empty,
            DefaultReceivableAccountId = p.DefaultReceivableAccountId?.ToString() ?? string.Empty,
            DefaultPayableAccountId = p.DefaultPayableAccountId?.ToString() ?? string.Empty,
            Terms = new PartyTermsInfo
            {
                CreditDays = p.Terms.CreditDays,
                CreditLimit = p.Terms.CreditLimit?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
                DefaultPaymentMode = p.Terms.DefaultPaymentMode ?? string.Empty,
                EarlyDiscountPercent = p.Terms.EarlyDiscountPercent?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
                EarlyDiscountDays = p.Terms.EarlyDiscountDays ?? 0,
            },
            HasVerifiedKyc = item.HasVerifiedKyc,
            Version = p.SnapshotVersion,
        };
        if (p.BillingAddress?.Address is { } a)
        {
            info.BillingAddress = new PartyAddressInfo
            {
                AddressTypeCode = p.BillingAddress.AddressTypeCode, Line1 = a.Line1, Line2 = a.Line2 ?? string.Empty, City = a.City ?? string.Empty,
                Region = a.Region ?? string.Empty, PostalCode = a.PostalCode ?? string.Empty, CountryCode = a.CountryCode ?? string.Empty,
            };
        }

        info.BranchUnitIds.AddRange(p.BranchUnitIds.Select(id => id.ToString()));
        return info;
    }

    private static Guid ParseId(string value, string field) =>
        Guid.TryParse(value, out var id) && id != Guid.Empty ? id : throw new RpcException(new Status(StatusCode.InvalidArgument, $"'{field}' must be a GUID."));
}
