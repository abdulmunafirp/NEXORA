using Grpc.Core;
using Microsoft.AspNetCore.Authorization;
using Nexora.BuildingBlocks.Security;
using Nexora.Contracts.Protos.Inventory.V1;
using Nexora.Inventory.Application;
using Nexora.Inventory.Application.Rates;
using BoardRate = Nexora.Contracts.Protos.Inventory.V1.BoardRate;
using RateErrors = Nexora.Inventory.Domain.Rates.RateErrors;
using RateLock = Nexora.Contracts.Protos.Inventory.V1.RateLock;
using Wolverine;
using static Nexora.Inventory.Api.Grpc.InventoryGrpcCall;

namespace Nexora.Inventory.Api.Grpc;

/// <summary>
/// gRPC <c>RateService</c> (BoardRates.md §1.2): the only source of rates for Sales and Purchasing. <c>GetRate</c>, <c>GetRates</c>,
/// <c>GetLock</c>: service token with <c>inventory.rate.view</c>, or a user token with it for its own organisation.
/// <c>LockRate</c>: service token with <c>inventory.rate.lock</c> only. No rate in force → <c>FailedPrecondition "rate.missing: …"</c>.
/// </summary>
[Authorize(AuthenticationSchemes = ServiceIdentity.Schemes)]
public sealed class RateGrpcService(IMessageBus bus) : RateService.RateServiceBase
{
    public override async Task<BoardRate> GetRate(GetRateRequest request, ServerCallContext context)
    {
        var organizationId = ParseId(request.OrganizationId, "organization_id");
        var query = new GetCompanyRate(organizationId, ParseId(request.PurityId, "purity_id"), ParseTime(request.At, "at"));
        var rate = await RunAsync(context, organizationId, InventoryPermissions.RateView, InventoryPermissions.RateView,
            () => bus.InvokeAsync<RateAtDto>(query, context.CancellationToken));
        return rate.Missing
            ? throw new RpcException(new Status(StatusCode.FailedPrecondition,
                $"{RateErrors.Missing}: No board rate for {rate.MetalCode} {rate.PurityCode} on {Date(rate.RateDate)}."))
            : ToReply(rate);
    }

    public override async Task<GetRatesReply> GetRates(GetRatesRequest request, ServerCallContext context)
    {
        var organizationId = ParseId(request.OrganizationId, "organization_id");
        var query = new GetCompanyRates(organizationId, ParseTime(request.At, "at"));
        var rates = await RunAsync(context, organizationId, InventoryPermissions.RateView, InventoryPermissions.RateView,
            () => bus.InvokeAsync<CompanyRatesDto>(query, context.CancellationToken));
        var reply = new GetRatesReply { RateDate = Date(rates.RateDate) };
        reply.Rates.AddRange(rates.Rates.Select(ToReply));
        return reply;
    }

    public override async Task<RateLock> LockRate(LockRateRequest request, ServerCallContext context)
    {
        var organizationId = ParseId(request.OrganizationId, "organization_id");
        var at = ParseTime(request.At, "at") ?? throw new RpcException(new Status(StatusCode.InvalidArgument, "at is required."));
        var command = new Application.Rates.LockRate(organizationId, ParseId(request.PurityId, "purity_id"), at, request.OwnerType, ParseId(request.OwnerId, "owner_id"));
        var rateLock = await RunAsync(context, organizationId, InventoryPermissions.RateLock, userPermission: null,
            () => bus.InvokeAsync<RateLockDto>(command, context.CancellationToken));
        return ToReply(rateLock);
    }

    public override async Task<RateLock> GetLock(GetLockRequest request, ServerCallContext context)
    {
        var organizationId = ParseId(request.OrganizationId, "organization_id");
        var query = new GetCompanyRateLock(organizationId, ParseId(request.LockId, "lock_id"));
        var rateLock = await RunAsync(context, organizationId, InventoryPermissions.RateView, InventoryPermissions.RateView,
            () => bus.InvokeAsync<RateLockDto>(query, context.CancellationToken));
        return ToReply(rateLock);
    }

    private static BoardRate ToReply(RateAtDto r) => new()
    {
        RateId = r.RateId?.ToString() ?? string.Empty,
        MetalId = r.MetalId.ToString(),
        MetalCode = r.MetalCode,
        PurityId = r.PurityId.ToString(),
        PurityCode = r.PurityCode,
        PurityPercent = Number(r.PurityPercent),
        RatePerGram = r.RatePerGram is { } rate ? Number(rate) : string.Empty,
        RateDate = Date(r.RateDate),
        EffectiveAt = r.EffectiveAt is { } at ? Time(at) : string.Empty,
        Source = r.Source ?? string.Empty,
        Missing = r.Missing,
    };

    private static RateLock ToReply(RateLockDto l) => new()
    {
        LockId = l.Id.ToString(),
        RateId = l.RateId.ToString(),
        MetalId = l.MetalId.ToString(),
        PurityId = l.PurityId.ToString(),
        RatePerGram = Number(l.RatePerGram),
        LockedAt = Time(l.LockedAt),
        OwnerType = l.OwnerType,
        OwnerId = l.OwnerId.ToString(),
    };
}
