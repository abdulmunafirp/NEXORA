using System.Globalization;
using Grpc.Core;
using Microsoft.AspNetCore.Authorization;
using Nexora.AccountingConfig.Application;
using Nexora.AccountingConfig.Application.Tax;
using Nexora.BuildingBlocks.Domain;
using Nexora.BuildingBlocks.Security;
using Nexora.BuildingBlocks.Security.Authorization;
using Nexora.Contracts.Protos.Accounts.V1;
using Wolverine;

namespace Nexora.AccountingConfig.Api.Grpc;

/// <summary>
/// gRPC <c>TaxService</c> (TaxConfiguration.md §1.1–§1.6). <c>GetRegions</c>: <c>accounts.tax.view</c> (service or user; regions
/// are global). <c>GetRegistration</c>, <c>GetCodes</c>, <c>Resolve</c>: a service caller needs <c>accounts.tax.resolve</c> in its
/// token (Sales, Purchasing – none holds it in C2, T12) and runs without data scope; a user caller needs
/// <c>accounts.tax.view</c> and may read only its token's organisation. Resolution errors answer <c>FailedPrecondition</c>
/// with the error code first in the detail.
/// </summary>
[Authorize(AuthenticationSchemes = ServiceIdentity.Schemes)]
public sealed class TaxGrpcService(IMessageBus bus) : TaxService.TaxServiceBase
{
    public override async Task<GetTaxRegionsReply> GetRegions(GetTaxRegionsRequest request, ServerCallContext context)
    {
        var http = context.GetHttpContext();
        if (!ServiceIdentity.EnsureServicePermission(http, context.Method, AccountingConfigPermissions.TaxView))
        {
            await EnsureUserPermissionAsync(context);
        }

        IReadOnlyList<TaxRegionDto> regions;
        try
        {
            regions = await bus.InvokeAsync<IReadOnlyList<TaxRegionDto>>(new ListTaxRegions(request.CountryCode), context.CancellationToken);
        }
        catch (FluentValidation.ValidationException ex)
        {
            throw new RpcException(new Status(StatusCode.InvalidArgument, ex.Message));
        }

        var reply = new GetTaxRegionsReply();
        reply.Regions.AddRange(regions.Select(r => new TaxRegion
        {
            Id = r.Id.ToString(),
            CountryCode = r.CountryCode,
            Code = r.Code,
            Name = r.Name,
            IntraStateComponent = r.IntraStateComponent,
            Active = r.Active,
        }));
        return reply;
    }

    public override async Task<TaxRegistrationReply> GetRegistration(GetTaxRegistrationRequest request, ServerCallContext context)
    {
        var query = new GetTaxRegistrationForUnit(ParseId(request.OrganizationId, "organization_id"), ParseId(request.UnitId, "unit_id"), ParseDate(request.Date, "date"));
        var registration = await RunAsync(context, () => bus.InvokeAsync<ResolvedRegistrationDto>(query, context.CancellationToken));
        return ToReply(registration);
    }

    public override async Task<GetTaxCodesReply> GetCodes(GetTaxCodesRequest request, ServerCallContext context)
    {
        var query = new GetTaxCodesForCompany(ParseId(request.OrganizationId, "organization_id"));
        var codes = await RunAsync(context, () => bus.InvokeAsync<TaxCodesSnapshotDto>(query, context.CancellationToken));
        var reply = new GetTaxCodesReply();
        reply.Codes.AddRange(codes.Codes.Select(c =>
        {
            var code = new TaxCode { Id = c.Id.ToString(), Code = c.Code, Name = c.Name, Kind = c.Kind, Treatment = c.Treatment, Active = c.Active };
            code.Rates.AddRange(c.Rates.Select(r => new TaxRateVersion
            {
                Id = r.Id.ToString(),
                EffectiveFrom = Date(r.EffectiveFrom),
                RatePercent = Number(r.RatePercent),
                CessPercent = r.CessPercent is { } cess ? Number(cess) : string.Empty,
            }));
            return code;
        }));
        reply.HsnCodes.AddRange(codes.HsnCodes.Select(h => new HsnCode
        {
            Id = h.Id.ToString(),
            Code = h.Code,
            Kind = h.Kind,
            Description = h.Description,
            DefaultTaxCodeId = h.DefaultTaxCodeId.ToString(),
            Active = h.Active,
        }));
        return reply;
    }

    public override async Task<ResolveTaxReply> Resolve(ResolveTaxRequest request, ServerCallContext context)
    {
        var lines = request.Lines.Select(l => new Application.Tax.ResolveTaxLine(
            l.LineRef,
            string.IsNullOrWhiteSpace(l.TaxCodeId) ? null : ParseId(l.TaxCodeId, "lines.tax_code_id"),
            string.IsNullOrWhiteSpace(l.HsnCode) ? null : l.HsnCode,
            decimal.TryParse(l.TaxableAmount, NumberStyles.Number, CultureInfo.InvariantCulture, out var amount)
                ? amount
                : throw new RpcException(new Status(StatusCode.InvalidArgument, "lines.taxable_amount must be an invariant-culture decimal."))))
            .ToList();
        var query = new ResolveTax(
            ParseId(request.OrganizationId, "organization_id"), ParseId(request.SellerUnitId, "seller_unit_id"), ParseDate(request.DocumentDate, "document_date"),
            request.Direction, NullIfEmpty(request.CounterpartyStateCode), NullIfEmpty(request.CounterpartyRegistrationType), lines, RevealGstin: true);
        var result = await RunAsync(context, () => bus.InvokeAsync<TaxResolutionDto>(query, context.CancellationToken));

        var reply = new ResolveTaxReply
        {
            InterState = result.InterState,
            CompositionSeller = result.CompositionSeller,
            ExportTreatmentReview = result.ExportTreatmentReview,
            RoundingLevel = result.RoundingLevel,
            Registration = ToReply(result.Registration),
            TaxableAmount = Number(result.TaxableAmount),
            TaxAmount = Number(result.TaxAmount),
            TotalAmount = Number(result.TotalAmount),
        };
        reply.Groups.AddRange(result.Groups.Select(g =>
        {
            var group = new ResolvedTaxGroup
            {
                TaxCodeId = g.TaxCodeId.ToString(),
                TaxCode = g.TaxCode,
                Treatment = g.Treatment,
                RateVersionId = g.RateVersionId.ToString(),
                RatePercent = Number(g.RatePercent),
                CessPercent = g.CessPercent is { } cess ? Number(cess) : string.Empty,
                TaxableAmount = Number(g.TaxableAmount),
                TaxAmount = Number(g.TaxAmount),
            };
            group.Components.AddRange(g.Components.Select(Component));
            return group;
        }));
        reply.Lines.AddRange(result.Lines.Select(l =>
        {
            var line = new ResolvedTaxLine
            {
                LineRef = l.LineRef,
                TaxCodeId = l.TaxCodeId.ToString(),
                TaxCode = l.TaxCode,
                HsnCode = l.HsnCode ?? string.Empty,
                RateVersionId = l.RateVersionId.ToString(),
                TaxableAmount = Number(l.TaxableAmount),
                TaxAmount = Number(l.TaxAmount),
            };
            line.Components.AddRange(l.Components.Select(Component));
            return line;
        }));
        reply.RateVersionIds.AddRange(result.RateVersionIds.Select(id => id.ToString()));
        return reply;
    }

    /// <summary>Service caller: <c>accounts.tax.resolve</c> in the token (no data scope); user caller: <c>accounts.tax.view</c>.</summary>
    private static async Task<T> RunAsync<T>(ServerCallContext context, Func<Task<T>> call)
    {
        var http = context.GetHttpContext();
        if (ServiceIdentity.ClientId(http.User) is null)
        {
            await EnsureUserPermissionAsync(context);
        }

        try
        {
            return await InternalGrpcCall.RunAsync(context, AccountingConfigPermissions.TaxResolve, call);
        }
        catch (DomainException ex)
        {
            throw new RpcException(new Status(StatusCode.FailedPrecondition, $"{ex.Code}: {ex.Message}"));
        }
    }

    private static async Task EnsureUserPermissionAsync(ServerCallContext context)
    {
        var http = context.GetHttpContext();
        var decision = await http.RequestServices.GetRequiredService<IPermissionEvaluator>().EvaluateAsync(http.User, AccountingConfigPermissions.TaxView, context.CancellationToken);
        if (decision != PermissionDecision.Granted)
        {
            throw new RpcException(decision == PermissionDecision.Unavailable
                ? new Status(StatusCode.Unavailable, "The permission check could not be completed; please try again shortly.")
                : new Status(StatusCode.PermissionDenied, $"The caller lacks '{AccountingConfigPermissions.TaxView}'."));
        }
    }

    private static TaxRegistrationReply ToReply(ResolvedRegistrationDto r) => new()
    {
        Id = r.Id.ToString(),
        UnitId = r.UnitId.ToString(),
        Gstin = r.Gstin,
        LegalName = r.LegalName,
        TradeName = r.TradeName ?? string.Empty,
        StateCode = r.StateCode,
        StateName = r.StateName,
        RegistrationType = r.RegistrationType,
    };

    private static TaxComponent Component(TaxComponentDto c) => new() { Component = c.Component, RatePercent = Number(c.RatePercent), Amount = Number(c.Amount) };

    private static string Number(decimal value) => value.ToString(CultureInfo.InvariantCulture);

    private static string Date(DateOnly value) => value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string? NullIfEmpty(string value) => string.IsNullOrWhiteSpace(value) ? null : value;

    private static Guid ParseId(string value, string field) =>
        Guid.TryParse(value, out var id) ? id : throw new RpcException(new Status(StatusCode.InvalidArgument, $"{field} must be a GUID."));

    private static DateOnly ParseDate(string value, string field) =>
        DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
            ? date
            : throw new RpcException(new Status(StatusCode.InvalidArgument, $"{field} must be a date (yyyy-MM-dd)."));
}
