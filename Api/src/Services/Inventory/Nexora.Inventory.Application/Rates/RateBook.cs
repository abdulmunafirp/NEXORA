using FluentValidation;
using Microsoft.Extensions.Options;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.BuildingBlocks.Domain;
using Nexora.Inventory.Application.Organizations;
using Nexora.Inventory.Domain.Masters;
using Nexora.Inventory.Domain.Rates;

namespace Nexora.Inventory.Application.Rates;

/// <summary>Rate settings of the service (section <c>Inventory</c>).</summary>
public sealed class InventoryRateOptions
{
    public const string SectionName = "Inventory";

    /// <summary>Clock tolerance between the services (BoardRates.md §1.2: <c>Inventory:RateClockToleranceSeconds</c>).</summary>
    public int RateClockToleranceSeconds { get; set; } = 60;

    public TimeSpan ClockTolerance => TimeSpan.FromSeconds(RateClockToleranceSeconds);
}

/// <summary>A rate in force (or missing) for a purity at a time.</summary>
public sealed record RateAtDto(
    Guid PurityId, string PurityCode, decimal PurityPercent, Guid MetalId, string MetalCode, bool Missing, Guid? RateId, decimal? RatePerGram, DateOnly RateDate,
    DateTimeOffset? EffectiveAt, string? Source);

public sealed record RateLockDto(
    Guid Id, Guid RateId, Guid MetalId, Guid PurityId, decimal RatePerGram, DateTimeOffset LockedAt, string OwnerType, Guid OwnerId);

/// <summary>Maps the rate rules to their answers: <c>rate.missing</c> stays 422 (DomainException), the input rules answer 400.</summary>
public static class RateFailures
{
    public static async Task<T> RunAsync<T>(string property, Func<Task<T>> body)
    {
        ArgumentNullException.ThrowIfNull(body);
        try
        {
            return await body();
        }
        catch (DomainException ex) when (ex.Code.StartsWith("rate.", StringComparison.Ordinal) && ex.Code != RateErrors.Missing)
        {
            throw InventoryValidation.From(ex, property);
        }
    }
}

/// <summary>
/// The rates in force (BoardRates.md §1.1–§1.2): the Active rows of the company's business day of <c>at</c>, from Redis
/// first (removed after every committed activation; Redis down → database), and among them the latest <c>effective_at ≤ at</c>.
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class RateBook(IRateRepository rates, IMasterRepository masters, IRateCache cache, IInventorySettings settings)
{
    public async Task<(DateOnly RateDate, IReadOnlyList<CachedRate> Rows)> ActiveRowsAsync(Guid organizationId, DateTimeOffset at, CancellationToken cancellationToken)
    {
        var rateDate = (await settings.GetAsync(organizationId, cancellationToken)).LocalDate(at);
        var rows = await cache.GetAsync(organizationId, rateDate, cancellationToken);

        if (rows is null)
        {
            rows = (await rates.ListActiveForDayAsync(organizationId, rateDate, cancellationToken))
                .Select(r => new CachedRate(r.Id, r.MetalId, r.PurityId, r.RatePerGram, r.EffectiveAt, r.Source))
                .ToList();
            await cache.SetAsync(organizationId, rateDate, rows, cancellationToken);
        }

        return (rateDate, rows);
    }

    /// <summary>The row in force for a purity at a time, or null (missing).</summary>
    public static CachedRate? InForce(IReadOnlyList<CachedRate> rows, Guid purityId, DateTimeOffset at) =>
        rows.Where(r => r.PurityId == purityId && r.EffectiveAt <= at).OrderBy(r => r.EffectiveAt).ThenBy(r => r.Id).LastOrDefault();

    /// <summary>The rate of a purity at a time (missing answered as <see cref="RateAtDto.Missing"/>).</summary>
    public async Task<RateAtDto> RateAtAsync(Guid organizationId, Guid purityId, DateTimeOffset at, CancellationToken cancellationToken)
    {
        var purity = await masters.GetPurityAsync(organizationId, purityId, cancellationToken)
            ?? throw new DomainException(RateErrors.PurityInvalid, "The purity is not one of the company's purities.");
        var metal = await masters.GetMetalAsync(organizationId, purity.MetalId, cancellationToken)
            ?? throw new DomainException(RateErrors.PurityInvalid, "The purity's metal is not one of the company's metals.");
        var (rateDate, rows) = await ActiveRowsAsync(organizationId, at, cancellationToken);
        return ToDto(purity, metal, rateDate, InForce(rows, purity.Id, at));
    }

    /// <summary>Every purity's rate at a time (active metals and purities).</summary>
    public async Task<(DateOnly RateDate, IReadOnlyList<RateAtDto> Rates)> RatesAtAsync(Guid organizationId, DateTimeOffset at, CancellationToken cancellationToken)
    {
        var metals = (await masters.ListMetalsAsync(organizationId, cancellationToken)).Where(m => m.Active).ToDictionary(m => m.Id);
        var purities = (await masters.ListPuritiesAsync(organizationId, cancellationToken)).Where(p => p.Active && metals.ContainsKey(p.MetalId));
        var (rateDate, rows) = await ActiveRowsAsync(organizationId, at, cancellationToken);
        var list = purities
            .OrderBy(p => metals[p.MetalId].Code, StringComparer.OrdinalIgnoreCase).ThenBy(p => p.SortOrder)
            .Select(p => ToDto(p, metals[p.MetalId], rateDate, InForce(rows, p.Id, at)))
            .ToList();
        return (rateDate, list);
    }

    internal static RateAtDto ToDto(Purity purity, Metal metal, DateOnly rateDate, CachedRate? row) => new(
        purity.Id, purity.Code, purity.PurityPercent, metal.Id, metal.Code, row is null, row?.Id, row?.RatePerGram, rateDate, row?.EffectiveAt, row?.Source);
}

/// <summary>Rate at a time for a user of the company (REST <c>GET board-rates/rate</c>); missing → 422 <c>rate.missing</c>.</summary>
public sealed record GetRateAt(Guid PurityId, DateTimeOffset? At);

/// <summary>Rate at a time for a named company (gRPC <c>RateService.GetRate</c>; missing answered in the reply).</summary>
public sealed record GetCompanyRate(Guid OrganizationId, Guid PurityId, DateTimeOffset? At);

/// <summary>Every purity's rate at a time for a named company (gRPC <c>RateService.GetRates</c>).</summary>
public sealed record GetCompanyRates(Guid OrganizationId, DateTimeOffset? At);

public sealed record CompanyRatesDto(DateOnly RateDate, IReadOnlyList<RateAtDto> Rates);

/// <summary>Locks the rate in force at <paramref name="At"/> for a document (gRPC <c>RateService.LockRate</c>; idempotent per owner and purity).</summary>
public sealed record LockRate(Guid OrganizationId, Guid PurityId, DateTimeOffset At, string OwnerType, Guid OwnerId);

/// <summary>A stored lock of a named company (gRPC <c>RateService.GetLock</c>).</summary>
public sealed record GetCompanyRateLock(Guid OrganizationId, Guid LockId);

/// <summary>A stored lock of the active company (REST <c>GET rate-locks/{id}</c>).</summary>
public sealed record GetRateLock(Guid Id);

public sealed class LockRateValidator : AbstractValidator<LockRate>
{
    public LockRateValidator()
    {
        RuleFor(c => c.OwnerType).NotEmpty().MaximumLength(RateLock.OwnerTypeMaxLength).WithErrorCode(RateErrors.EntryInvalid).WithMessage("The owner type has 1 to 50 characters.");
        RuleFor(c => c.OwnerId).NotEmpty().WithErrorCode(RateErrors.EntryInvalid).WithMessage("The owner id is required.");
        RuleFor(c => c.PurityId).NotEmpty().WithErrorCode(RateErrors.PurityInvalid).WithMessage("The purity is required.");
    }
}

public static class RateQueryHandler
{
    public static async Task<RateAtDto> Handle(GetRateAt query, CompanyGuard guard, RateBook book, TimeProvider clock, CancellationToken cancellationToken)
    {
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var rate = await RateFailures.RunAsync("purityId", () => book.RateAtAsync(company.Id, query.PurityId, query.At ?? clock.GetUtcNow(), cancellationToken));
        return rate.Missing
            ? throw new DomainException(RateErrors.Missing, $"No board rate for {rate.MetalCode} {rate.PurityCode} on {InventoryFormat.Date(rate.RateDate)}. Enter today's rate on Board rates.")
            : rate;
    }

    public static async Task<RateAtDto> Handle(GetCompanyRate query, CompanyGuard guard, RateBook book, TimeProvider clock, CancellationToken cancellationToken)
    {
        var company = await guard.CompanyAsync(query.OrganizationId, cancellationToken);
        return await book.RateAtAsync(company.Id, query.PurityId, query.At ?? clock.GetUtcNow(), cancellationToken);
    }

    public static async Task<CompanyRatesDto> Handle(GetCompanyRates query, CompanyGuard guard, RateBook book, TimeProvider clock, CancellationToken cancellationToken)
    {
        var company = await guard.CompanyAsync(query.OrganizationId, cancellationToken);
        var (rateDate, rates) = await book.RatesAtAsync(company.Id, query.At ?? clock.GetUtcNow(), cancellationToken);
        return new CompanyRatesDto(rateDate, rates);
    }

    public static async Task<RateLockDto> Handle(GetCompanyRateLock query, CompanyGuard guard, IRateRepository rates, CancellationToken cancellationToken)
    {
        var company = await guard.CompanyAsync(query.OrganizationId, cancellationToken);
        return ToDto(await rates.GetLockAsync(company.Id, query.LockId, cancellationToken) ?? throw new NotFoundException("Rate lock", query.LockId));
    }

    public static async Task<RateLockDto> Handle(GetRateLock query, CompanyGuard guard, IRateRepository rates, CancellationToken cancellationToken)
    {
        var company = await guard.RequireCompanyAsync(cancellationToken);
        return ToDto(await rates.GetLockAsync(company.Id, query.Id, cancellationToken) ?? throw new NotFoundException("Rate lock", query.Id));
    }

    internal static RateLockDto ToDto(RateLock l) => new(l.Id, l.BoardRateId, l.MetalId, l.PurityId, l.RatePerGram, l.LockedAt, l.OwnerType, l.OwnerId);
}

/// <summary>
/// Rate locks (BoardRates.md §1.2): only an Active rate in force at <c>at</c>, never in the future (clock tolerance); a repeat
/// for the same owner and purity returns the stored lock. The insert decision reads the database, never the cache.
/// </summary>
public static class LockRateHandler
{
    public static async Task<RateLockDto> Handle(
        LockRate command, CompanyGuard guard, IRateRepository rates, IMasterRepository masters, IInventorySettings settings, IAuditPublisher audit, IUnitOfWork unitOfWork,
        TimeProvider clock, IOptions<InventoryRateOptions> options, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(options);
        var company = await guard.CompanyAsync(command.OrganizationId, cancellationToken);
        if (await rates.FindLockAsync(command.OwnerType.Trim(), command.OwnerId, command.PurityId, cancellationToken) is { } existing && existing.OrganizationId == company.Id)
        {
            return RateQueryHandler.ToDto(existing);
        }

        if (command.At > clock.GetUtcNow() + options.Value.ClockTolerance)
        {
            throw InventoryValidation.Invalid(RateErrors.LockTimeInvalid, "at", "A rate can only be locked at a time that has come.");
        }

        var purity = await masters.GetPurityAsync(company.Id, command.PurityId, cancellationToken)
            ?? throw InventoryValidation.Invalid(RateErrors.PurityInvalid, "purityId", "The purity is not one of the company's purities.");
        var rateDate = (await settings.GetAsync(company.Id, cancellationToken)).LocalDate(command.At);
        var rows = await rates.ListActiveForDayAsync(company.Id, rateDate, cancellationToken);
        var inForce = rows.Where(r => r.PurityId == purity.Id && r.EffectiveAt <= command.At).OrderBy(r => r.EffectiveAt).ThenBy(r => r.Id).LastOrDefault()
            ?? throw new DomainException(RateErrors.Missing, $"No board rate for purity {purity.Code} on {InventoryFormat.Date(rateDate)}.");
        var rateLock = RateLock.Take(inForce, command.At, command.OwnerType, command.OwnerId);
        rates.Add(rateLock);
        await audit.RecordAsync(
            InventoryAudit.Entry("inventory.rate.locked", $"Rate {InventoryFormat.Number(rateLock.RatePerGram)}/g of {purity.Code} locked for {rateLock.OwnerType} {rateLock.OwnerId}.", "RateLock", rateLock.Id, null,
                new Dictionary<string, object?>
                {
                    ["boardRateId"] = rateLock.BoardRateId,
                    ["purityId"] = rateLock.PurityId,
                    ["ratePerGram"] = InventoryFormat.Number(rateLock.RatePerGram),
                    ["lockedAt"] = InventoryFormat.Time(rateLock.LockedAt),
                    ["ownerType"] = rateLock.OwnerType,
                    ["ownerId"] = rateLock.OwnerId,
                }),
            cancellationToken);
        try
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch (ConflictException)
        {
            // A concurrent request locked the same owner and purity first (ux_rate_locks_owner): answer with its lock.
            return RateQueryHandler.ToDto(await rates.FindLockAsync(rateLock.OwnerType, command.OwnerId, command.PurityId, cancellationToken)
                ?? throw new ConflictException(RateErrors.EntryInvalid, "The rate lock could not be stored. Try again."));
        }

        return RateQueryHandler.ToDto(rateLock);
    }
}
