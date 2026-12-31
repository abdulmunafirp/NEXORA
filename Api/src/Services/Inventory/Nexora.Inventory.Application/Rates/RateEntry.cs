using FluentValidation;
using Microsoft.Extensions.Options;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.BuildingBlocks.Domain;
using Nexora.Contracts.IntegrationEvents.Inventory;
using Nexora.Contracts.IntegrationEvents.Workflow;
using Nexora.Inventory.Application.Organizations;
using Nexora.Inventory.Application.Reporting;
using Nexora.Inventory.Domain.Masters;
using Nexora.Inventory.Domain.Organizations;
using Nexora.Inventory.Domain.Rates;

namespace Nexora.Inventory.Application.Rates;

public sealed record RateEntryInput(Guid PurityId, decimal RatePerGram);

/// <summary>Board rates of one metal (BoardRates.md §1.1): usually the basis purity only; the other purities are derived.</summary>
public sealed record EnterBoardRates(Guid MetalId, DateTimeOffset? EffectiveAt, IReadOnlyList<RateEntryInput> Entries, string? Note);

/// <summary>The rows <see cref="EnterBoardRates"/> would store, without saving.</summary>
public sealed record PreviewBoardRates(Guid MetalId, DateTimeOffset? EffectiveAt, IReadOnlyList<RateEntryInput> Entries, string? Note);

/// <summary>The grid metal × purity with the rate in force now, or at the end of <paramref name="Date"/>.</summary>
public sealed record GetTodayRates(DateOnly? Date);

public sealed record ListRateHistory(Guid? MetalId, Guid? PurityId, DateOnly? From, DateOnly? To, int Limit);

public sealed record BoardRateDto(
    Guid Id, Guid MetalId, string? MetalCode, Guid PurityId, string? PurityCode, decimal? PurityPercent, decimal RatePerGram, DateOnly RateDate, DateTimeOffset EffectiveAt,
    string Source, string Status, Guid EntryId, Guid? BasisRateId, string? Note, string? CreatedBy, string? ApprovedBy, DateTimeOffset? ApprovedAt);

public sealed record RateEntryResultDto(Guid EntryId, DateOnly RateDate, DateTimeOffset EffectiveAt, string Status, IReadOnlyList<BoardRateDto> Rows);

/// <summary>A purity of the grid: the rate in force (null when missing) and whether rows of the day wait for approval (never served).</summary>
public sealed record TodayRateRowDto(
    Guid MetalId, string MetalCode, Guid PurityId, string PurityCode, decimal PurityPercent, bool IsRateBasis, string RateMode, bool Missing, BoardRateDto? Rate, bool Pending);

public sealed record TodayRatesDto(DateOnly RateDate, DateTimeOffset At, IReadOnlyList<TodayRateRowDto> Rows);

public sealed class EnterBoardRatesValidator : AbstractValidator<EnterBoardRates>
{
    public EnterBoardRatesValidator() => Include(new RateEntryRules<EnterBoardRates>(c => c.MetalId, c => c.Entries));
}

public sealed class PreviewBoardRatesValidator : AbstractValidator<PreviewBoardRates>
{
    public PreviewBoardRatesValidator() => Include(new RateEntryRules<PreviewBoardRates>(c => c.MetalId, c => c.Entries));
}

public sealed class ListRateHistoryValidator : AbstractValidator<ListRateHistory>
{
    public const int MaxLimit = 5000;

    public ListRateHistoryValidator()
    {
        RuleFor(q => q.Limit).InclusiveBetween(1, MaxLimit).WithErrorCode("limit_invalid").WithMessage($"The limit is 1 to {MaxLimit}.");
        RuleFor(q => q).Must(q => q.From is null || q.To is null || q.From <= q.To).WithErrorCode("range_invalid").WithMessage("The start date is not after the end date.");
    }
}

/// <summary>Shared rules of an entry: a metal and 1–20 distinct purities.</summary>
public sealed class RateEntryRules<T> : AbstractValidator<T>
{
    public const int MaxEntries = 20;

    public RateEntryRules(Func<T, Guid> metal, Func<T, IReadOnlyList<RateEntryInput>> entries)
    {
        RuleFor(c => metal(c)).NotEmpty().OverridePropertyName("metalId").WithErrorCode(RateErrors.PurityInvalid).WithMessage("Choose the metal.");
        RuleFor(c => entries(c)).NotNull().OverridePropertyName("entries")
            .Must(e => e is { Count: > 0 and <= MaxEntries } && e.Select(x => x.PurityId).Distinct().Count() == e.Count)
            .WithErrorCode(RateErrors.EntryInvalid).WithMessage($"Enter 1 to {MaxEntries} rates, one per purity.");
    }
}

/// <summary>
/// Rate entry (task plan §2.2): manual rows as entered, derived rows for the other Derived-mode purities when the basis is
/// entered, all in one transaction with their events (outbox); approval through Workflow when the company requires it.
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class RateEntryService(
    CompanyGuard guard, IMasterRepository masters, IRateRepository rates, IInventorySettings settings, RateBook book, IRateCache cache,
    IIntegrationEventPublisher publisher, IAuditPublisher audit, IUnitOfWork unitOfWork, ICurrentUser currentUser, TimeProvider clock, IOptions<InventoryRateOptions> options)
{
    public Task<RateEntryResultDto> PreviewAsync(PreviewBoardRates query, CancellationToken cancellationToken) => RateFailures.RunAsync("entries", async () =>
    {
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var plan = await PlanAsync(company, query.MetalId, query.EffectiveAt, query.Entries, query.Note, cancellationToken);
        return plan.ToResult(EntryStatus(plan.Rows));
    });

    public Task<RateEntryResultDto> EnterAsync(EnterBoardRates command, CancellationToken cancellationToken) => RateFailures.RunAsync("entries", async () =>
    {
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        var plan = await PlanAsync(company, command.MetalId, command.EffectiveAt, command.Entries, command.Note, cancellationToken);
        foreach (var row in plan.Rows)
        {
            rates.Add(row);
        }

        if (plan.Pending)
        {
            await RequestApprovalAsync(company, plan);
        }
        else
        {
            await RateActivation.PublishAsync(publisher, company.Id, plan.Rows, plan.Purities);
        }

        await audit.RecordAsync(RateActivation.Audit("inventory.rate.entered", $"Board rates of {plan.Metal.Code} entered for {InventoryFormat.Date(plan.RateDate)} ({(plan.Pending ? "pending approval" : "active")}).", plan.EntryId, plan.Rows, plan.Purities), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        if (!plan.Pending)
        {
            await RateActivation.ForgetAsync(cache, company.Id, plan.RateDate, cancellationToken);
        }

        return plan.ToResult(EntryStatus(plan.Rows));
    });

    public async Task<TodayRatesDto> TodayAsync(GetTodayRates query, CancellationToken cancellationToken)
    {
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var companySettings = await settings.GetAsync(company.Id, cancellationToken);
        var now = clock.GetUtcNow();
        var at = query.Date is { } date && date != companySettings.LocalDate(now) ? EndOfDay(date, companySettings.TimeZone) : now;
        var (rateDate, active) = await book.ActiveRowsAsync(company.Id, at, cancellationToken);
        var metals = (await masters.ListMetalsAsync(company.Id, cancellationToken)).Where(m => m.Active).ToDictionary(m => m.Id);
        var purities = (await masters.ListPuritiesAsync(company.Id, cancellationToken)).Where(p => p.Active && metals.ContainsKey(p.MetalId)).ToList();
        var stored = (await rates.HistoryAsync(company.Id, null, null, rateDate, rateDate, ListRateHistoryValidator.MaxLimit, cancellationToken)).ToDictionary(r => r.Id);
        var rows = purities
            .OrderBy(p => metals[p.MetalId].Code, StringComparer.OrdinalIgnoreCase).ThenBy(p => p.SortOrder)
            .Select(p =>
            {
                var inForce = RateBook.InForce(active, p.Id, at);
                var rate = inForce is not null && stored.TryGetValue(inForce.Id, out var row) ? ToDto(row, metals[p.MetalId], p) : null;
                var pending = stored.Values.Any(r => r.PurityId == p.Id && r.Status == RateStatuses.PendingApproval);
                return new TodayRateRowDto(p.MetalId, metals[p.MetalId].Code, p.Id, p.Code, p.PurityPercent, p.IsRateBasis, p.RateMode, inForce is null, rate, pending);
            })
            .ToList();
        return new TodayRatesDto(rateDate, at, rows);
    }

    public async Task<IReadOnlyList<BoardRateDto>> HistoryAsync(ListRateHistory query, CancellationToken cancellationToken)
    {
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var today = (await settings.GetAsync(company.Id, cancellationToken)).LocalDate(clock.GetUtcNow());
        var from = query.From ?? today.AddDays(-30);
        var to = query.To ?? today;
        var metals = (await masters.ListMetalsAsync(company.Id, cancellationToken)).ToDictionary(m => m.Id);
        var purities = (await masters.ListPuritiesAsync(company.Id, cancellationToken)).ToDictionary(p => p.Id);
        return (await rates.HistoryAsync(company.Id, query.MetalId, query.PurityId, from, to, query.Limit, cancellationToken))
            .Select(r => ToDto(r, metals.GetValueOrDefault(r.MetalId), purities.GetValueOrDefault(r.PurityId)))
            .ToList();
    }

    internal static BoardRateDto ToDto(BoardRate r, Metal? metal, Purity? purity) => new(
        r.Id, r.MetalId, metal?.Code, r.PurityId, purity?.Code, purity?.PurityPercent, r.RatePerGram, r.RateDate, r.EffectiveAt, r.Source, r.Status, r.EntryId,
        r.BasisRateId, r.Note, r.CreatedBy, r.ApprovedBy, r.ApprovedAt);

    private static string EntryStatus(IReadOnlyList<BoardRate> rows) => rows.Count > 0 ? rows[0].Status : RateStatuses.Active;

    /// <summary>The last instant of a local date in the company's zone.</summary>
    private static DateTimeOffset EndOfDay(DateOnly date, TimeZoneInfo zone)
    {
        var local = date.AddDays(1).ToDateTime(TimeOnly.MinValue).AddTicks(-1);
        return new DateTimeOffset(local, zone.GetUtcOffset(local));
    }

    private async Task<RatePlan> PlanAsync(
        InventoryOrganization company, Guid metalId, DateTimeOffset? effectiveAt, IReadOnlyList<RateEntryInput> entries, string? note, CancellationToken cancellationToken)
    {
        var companySettings = await settings.GetAsync(company.Id, cancellationToken);
        var now = clock.GetUtcNow();
        var at = effectiveAt ?? now;
        var rateDate = companySettings.LocalDate(at);
        if (at < now - options.Value.ClockTolerance || rateDate != companySettings.LocalDate(now))
        {
            throw new DomainException(RateErrors.EffectiveInvalid, "The effective time is not in the past and falls on today's business date.");
        }

        var metal = await masters.GetMetalAsync(company.Id, metalId, cancellationToken);
        if (metal is not { Active: true })
        {
            throw new DomainException(RateErrors.PurityInvalid, "Choose an active metal of the company.");
        }

        var purities = (await masters.ListPuritiesAsync(company.Id, cancellationToken)).Where(p => p.MetalId == metal.Id).ToDictionary(p => p.Id);
        if (entries.Any(e => !purities.TryGetValue(e.PurityId, out var p) || !p.Active))
        {
            throw new DomainException(RateErrors.PurityInvalid, "Every rate is for an active purity of the chosen metal.");
        }

        var entryId = Guid.CreateVersion7();
        var pending = companySettings.RateApprovalRequired;
        var manual = entries.Select(e => BoardRate.Entered(company.Id, metal.Id, e.PurityId, e.RatePerGram, rateDate, at, entryId, pending, note)).ToList();
        var rows = new List<BoardRate>(manual);
        var basis = purities.Values.FirstOrDefault(p => p.IsRateBasis && p.Active);
        var basisRow = basis is null ? null : manual.FirstOrDefault(r => r.PurityId == basis.Id);
        if (basis is not null && basisRow is not null)
        {
            var overridden = await rates.ManualPuritiesForDayAsync(company.Id, metal.Id, rateDate, cancellationToken);
            foreach (var purity in purities.Values.Where(p => p.Active && p.Id != basis.Id && p.RateMode == RateModes.Derived)
                         .Where(p => !overridden.Contains(p.Id) && manual.All(m => m.PurityId != p.Id))
                         .OrderBy(p => p.SortOrder))
            {
                rows.Add(basisRow.DeriveFor(purity.Id, RateDerivation.Derive(basisRow.RatePerGram, basis.PurityPercent, purity.PurityPercent, companySettings.RateRounding)));
            }
        }

        return new RatePlan(metal, purities, entryId, rateDate, at, pending, rows, basisRow ?? manual[0]);
    }

    private async Task RequestApprovalAsync(InventoryOrganization company, RatePlan plan)
    {
        var submissionId = Guid.CreateVersion7();
        foreach (var row in plan.Rows)
        {
            row.AttachSubmission(submissionId);
        }

        var initiator = Guid.TryParse(currentUser.UserId, out var userId) ? userId : Guid.Empty;
        var currency = company.BaseCurrencyCode
            ?? throw InventoryValidation.Invalid(RateErrors.EntryInvalid, "organizationId", "The company has no base currency; approvals need one.");
        var headline = plan.Purities[plan.Headline.PurityId];
        var description = string.Join(", ", plan.Rows.Select(r => $"{plan.Purities[r.PurityId].Code} {InventoryFormat.Number(r.RatePerGram)}"));
        await publisher.PublishAsync(new ApprovalRequestedV1(
            submissionId, InventoryApprovalTypes.BoardRate, plan.EntryId, company.Id, InventoryOrganizationResolver.PathIds(company), plan.Headline.RatePerGram, currency, initiator,
            ApprovalRequiredWithoutRule: true,
            new ApprovalSummary($"{plan.Metal.Code} {headline.Code} {InventoryFormat.Date(plan.RateDate)}", plan.RateDate, description, plan.Rows.Count))
        {
            OrganizationId = company.Id,
        });
    }

    private sealed record RatePlan(
        Metal Metal, IReadOnlyDictionary<Guid, Purity> Purities, Guid EntryId, DateOnly RateDate, DateTimeOffset EffectiveAt, bool Pending, IReadOnlyList<BoardRate> Rows,
        BoardRate Headline)
    {
        public RateEntryResultDto ToResult(string status) =>
            new(EntryId, RateDate, EffectiveAt, status, Rows.Select(r => ToDto(r, Metal, Purities.GetValueOrDefault(r.PurityId))).ToList());
    }
}

/// <summary>Events, audit and cache of activated rows (entry without approval, or approval answer).</summary>
public static class RateActivation
{
    public static async Task PublishAsync(IIntegrationEventPublisher publisher, Guid organizationId, IReadOnlyList<BoardRate> rows, IReadOnlyDictionary<Guid, Purity> purities)
    {
        ArgumentNullException.ThrowIfNull(publisher);
        foreach (var r in rows)
        {
            // C12b: the Reporting record (with the approver) – the same builder as the reporting feed.
            await publisher.PublishAsync(InventoryReportingSnapshots.ForRate(r, purities.GetValueOrDefault(r.PurityId)?.Code ?? string.Empty) with { OrganizationId = organizationId });
        }
    }

    public static AuditEntry Audit(string action, string summary, Guid entryId, IReadOnlyList<BoardRate> rows, IReadOnlyDictionary<Guid, Purity> purities) =>
        InventoryAudit.Entry(action, summary, "BoardRateEntry", entryId, null, new Dictionary<string, object?>
        {
            ["rows"] = rows.Select(r => new Dictionary<string, object?>
            {
                ["id"] = r.Id,
                ["purity"] = purities.GetValueOrDefault(r.PurityId)?.Code,
                ["ratePerGram"] = InventoryFormat.Number(r.RatePerGram),
                ["rateDate"] = InventoryFormat.Date(r.RateDate),
                ["effectiveAt"] = InventoryFormat.Time(r.EffectiveAt),
                ["source"] = r.Source,
                ["status"] = r.Status,
                ["approvedBy"] = r.ApprovedBy,
            }).ToList(),
            ["note"] = rows.Count > 0 ? rows[0].Note : null,
        });

    /// <summary>Removes the day's cache entry after the commit (the next read goes to the database).</summary>
    public static Task ForgetAsync(IRateCache cache, Guid organizationId, DateOnly rateDate, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(cache);
        return cache.RemoveAsync(organizationId, rateDate, cancellationToken);
    }
}

public static class RateEntryHandler
{
    public static Task<RateEntryResultDto> Handle(EnterBoardRates command, RateEntryService service, CancellationToken cancellationToken) => service.EnterAsync(command, cancellationToken);

    public static Task<RateEntryResultDto> Handle(PreviewBoardRates query, RateEntryService service, CancellationToken cancellationToken) => service.PreviewAsync(query, cancellationToken);

    public static Task<TodayRatesDto> Handle(GetTodayRates query, RateEntryService service, CancellationToken cancellationToken) => service.TodayAsync(query, cancellationToken);

    public static Task<IReadOnlyList<BoardRateDto>> Handle(ListRateHistory query, RateEntryService service, CancellationToken cancellationToken) => service.HistoryAsync(query, cancellationToken);
}
