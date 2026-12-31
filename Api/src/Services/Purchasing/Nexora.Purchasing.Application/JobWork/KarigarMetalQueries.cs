using FluentValidation;
using Microsoft.Extensions.Options;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.BuildingBlocks.Application.Paging;
using Nexora.Purchasing.Application.Bills;
using Nexora.Purchasing.Application.Organizations;
using Nexora.Purchasing.Domain.JobWork;

namespace Nexora.Purchasing.Application.JobWork;

/// <summary>A karigar's balance of a branch and metal (Dr + / Cr −) with the owed metal and its carrying value.</summary>
public sealed record KarigarBalanceDto(
    Guid UnitId, string? UnitName, Guid PartyId, string PartyName, string PartyCode, Guid MetalId, string? MetalCode, decimal FineBalance, string Side, decimal OwedFine,
    decimal OwedValue, DateTimeOffset ModifiedAt);

public sealed record KarigarLedgerRowDto(
    Guid Id, DateOnly EntryDate, string DocumentType, Guid DocumentId, string DocumentNumber, decimal DebitWeight, decimal CreditWeight, decimal RunningBalance,
    decimal OwedValueChange, DateTimeOffset CreatedAt, string? CreatedBy);

/// <summary>The karigar's ledger of a branch and metal: opening balance (before <c>from</c>), rows oldest first with the running balance.</summary>
public sealed record KarigarLedgerDto(
    Guid PartyId, Guid UnitId, Guid MetalId, string? MetalCode, decimal OpeningBalance, decimal ClosingBalance, IReadOnlyList<KarigarLedgerRowDto> Rows);

public sealed record ListKarigarBalances(Guid? UnitId = null, Guid? PartyId = null, Guid? MetalId = null, bool IncludeZero = false);

public sealed record ExportKarigarBalances(Guid? UnitId = null, Guid? PartyId = null, Guid? MetalId = null, bool IncludeZero = false);

public sealed record GetKarigarLedger(Guid PartyId, Guid UnitId, Guid MetalId, DateOnly? From = null, DateOnly? To = null);

public sealed record ExportKarigarLedger(Guid PartyId, Guid UnitId, Guid MetalId, DateOnly? From = null, DateOnly? To = null);

public sealed class GetKarigarLedgerValidator : AbstractValidator<GetKarigarLedger>
{
    public GetKarigarLedgerValidator()
    {
        RuleFor(q => q.UnitId).NotEmpty().WithMessage("Choose the branch.");
        RuleFor(q => q.MetalId).NotEmpty().WithMessage("Choose the metal.");
        RuleFor(q => q).Must(q => q.From is null || q.To is null || q.From <= q.To).WithName("from").WithMessage("'From' must not be after 'To'.");
    }
}

public sealed class ExportKarigarLedgerValidator : AbstractValidator<ExportKarigarLedger>
{
    public ExportKarigarLedgerValidator()
    {
        RuleFor(q => q.UnitId).NotEmpty().WithMessage("Choose the branch.");
        RuleFor(q => q.MetalId).NotEmpty().WithMessage("Choose the metal.");
        RuleFor(q => q).Must(q => q.From is null || q.To is null || q.From <= q.To).WithName("from").WithMessage("'From' must not be after 'To'.");
    }
}

/// <summary>Karigar metal balances and ledgers (KarigarJobWork.md §1.5; branch scope applies; <c>purchasing.metal.view</c>).</summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class KarigarMetalQueryService(
    CompanyGuard guard, IJobWorkRepository jobWork, IPurchasingOrganizationRepository units, IPartyDirectory parties, IInventoryCatalogue inventory)
{
    public const string EntityType = "KarigarMetal";

    public async Task<IReadOnlyList<KarigarBalanceDto>> BalancesAsync(ListKarigarBalances query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var balances = (await jobWork.ListBalancesAsync(company.Id, query.UnitId, query.PartyId, query.MetalId, cancellationToken))
            .Where(b => query.IncludeZero || b.FineBalance != 0 || b.OwedValue != 0).ToList();
        var metals = await MetalCodesAsync(company.Id, cancellationToken);
        var names = new Dictionary<Guid, string?>();
        foreach (var unitId in balances.Select(b => b.OrganizationUnitId).Distinct())
        {
            names[unitId] = (await units.GetAsync(unitId, cancellationToken))?.Name;
        }

        var karigars = new Dictionary<Guid, SupplierFacts>();
        foreach (var partyId in balances.Select(b => b.PartyId).Distinct())
        {
            karigars[partyId] = await parties.GetAsync(company.Id, partyId, cancellationToken);
        }

        return balances.OrderBy(b => karigars[b.PartyId].Name, StringComparer.OrdinalIgnoreCase).ThenBy(b => names.GetValueOrDefault(b.OrganizationUnitId))
            .Select(b => new KarigarBalanceDto(
                b.OrganizationUnitId, names.GetValueOrDefault(b.OrganizationUnitId), b.PartyId, karigars[b.PartyId].Name, karigars[b.PartyId].Code, b.MetalId,
                metals.GetValueOrDefault(b.MetalId), b.FineBalance, b.FineBalance < 0 ? "Cr" : "Dr", b.OwedFine, JobWorkMath.Money(b.OwedValue), b.ModifiedAt)).ToList();
    }

    public async Task<KarigarLedgerDto> LedgerAsync(GetKarigarLedger query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var company = await guard.RequireCompanyAsync(cancellationToken);
        if (await jobWork.FindBalanceAsync(company.Id, query.UnitId, query.PartyId, query.MetalId, cancellationToken) is null)
        {
            throw new NotFoundException("Karigar metal balance", query.PartyId);
        }

        var opening = query.From is { } from ? await jobWork.LedgerBalanceBeforeAsync(company.Id, query.PartyId, query.UnitId, query.MetalId, from, cancellationToken) : 0m;
        var entries = await jobWork.ListLedgerAsync(company.Id, query.PartyId, query.UnitId, query.MetalId, query.From, query.To, cancellationToken);
        var running = opening;
        var rows = new List<KarigarLedgerRowDto>();
        foreach (var e in entries)
        {
            running += e.DebitWeight - e.CreditWeight;
            rows.Add(new KarigarLedgerRowDto(
                e.Id, e.EntryDate, e.DocumentType, e.DocumentId, e.DocumentNumber, e.DebitWeight, e.CreditWeight, running, JobWorkMath.Money(e.OwedValueChange), e.CreatedAt,
                e.CreatedBy));
        }

        var metals = await MetalCodesAsync(company.Id, cancellationToken);
        return new KarigarLedgerDto(query.PartyId, query.UnitId, query.MetalId, metals.GetValueOrDefault(query.MetalId), opening, running, rows);
    }

    private async Task<Dictionary<Guid, string>> MetalCodesAsync(Guid organizationId, CancellationToken cancellationToken)
    {
        try
        {
            return (await inventory.GetPuritiesAsync(organizationId, null, cancellationToken)).GroupBy(p => p.MetalId).ToDictionary(g => g.Key, g => g.First().MetalCode);
        }
        catch (DependencyUnavailableException)
        {
            // The code is a convenience; balances are shown without it while Inventory is unavailable.
            return [];
        }
    }
}

public static class KarigarMetalQueryHandler
{
    public static Task<IReadOnlyList<KarigarBalanceDto>> Handle(ListKarigarBalances query, KarigarMetalQueryService service, CancellationToken cancellationToken) =>
        service.BalancesAsync(query, cancellationToken);

    public static Task<KarigarLedgerDto> Handle(GetKarigarLedger query, KarigarMetalQueryService service, CancellationToken cancellationToken) =>
        service.LedgerAsync(query, cancellationToken);

    public static async Task<ExportResult<KarigarBalanceDto>> Handle(
        ExportKarigarBalances query, KarigarMetalQueryService service, IAuditPublisher audit, IUnitOfWork unitOfWork, IOptions<ExportOptions> options,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var rows = await service.BalancesAsync(new ListKarigarBalances(query.UnitId, query.PartyId, query.MetalId, query.IncludeZero), cancellationToken);
        var result = ExportResult<KarigarBalanceDto>.FromList(rows.Take(options.Value.MaxRows + 1).ToList(), options.Value.MaxRows);
        var filters = new Dictionary<string, object?> { ["unitId"] = query.UnitId, ["partyId"] = query.PartyId, ["metalId"] = query.MetalId, ["includeZero"] = query.IncludeZero };
        await audit.RecordAsync(ListExportAudit.Entry(AuditCategories.Transaction, "purchasing.karigar-metal.exported", KarigarMetalQueryService.EntityType, result, filters),
            cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return result;
    }

    public static async Task<ExportResult<KarigarLedgerRowDto>> Handle(
        ExportKarigarLedger query, KarigarMetalQueryService service, IAuditPublisher audit, IUnitOfWork unitOfWork, IOptions<ExportOptions> options,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var ledger = await service.LedgerAsync(new GetKarigarLedger(query.PartyId, query.UnitId, query.MetalId, query.From, query.To), cancellationToken);
        var result = ExportResult<KarigarLedgerRowDto>.FromList(ledger.Rows.Take(options.Value.MaxRows + 1).ToList(), options.Value.MaxRows);
        var filters = new Dictionary<string, object?>
        {
            ["partyId"] = query.PartyId,
            ["unitId"] = query.UnitId,
            ["metalId"] = query.MetalId,
            ["from"] = query.From is { } f ? PurchasingFormat.Date(f) : null,
            ["to"] = query.To is { } t ? PurchasingFormat.Date(t) : null,
        };
        await audit.RecordAsync(ListExportAudit.Entry(AuditCategories.Transaction, "purchasing.karigar-ledger.exported", KarigarMetalQueryService.EntityType, result, filters),
            cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return result;
    }
}

// ---- Drawer options ------------------------------------------------------------------------------------------------

public sealed record JobWorkCategoryOptionDto(
    Guid Id, string Code, string Name, string Kind, Guid? MetalId, string? MetalCode, Guid? PurityId, string? PurityCode, decimal? PurityPercent, decimal WastagePercent,
    decimal MakingPerGram, bool HuidRequired, string? MainCategoryName);

/// <summary>Everything the job-work drawers need except karigars (searched), lots and locations (per branch) and order lines (per order).</summary>
public sealed record JobWorkFormOptionsDto(
    IReadOnlyList<BranchOptionDto> Branches, IReadOnlyList<JobWorkCategoryOptionDto> Categories, IReadOnlyList<PurityOptionDto> Purities, DateOnly Today, bool CostVisible);

/// <summary>An open metal lot of the branch that can be issued to a karigar.</summary>
public sealed record KarigarLotOptionDto(
    Guid Id, string LotNo, Guid CategoryId, string CategoryCode, Guid? PurityId, decimal PurityPercent, decimal OpenGrossWeight, decimal OpenFineWeight, Guid? LocationId);

public sealed record JobOrderLineOptionDto(
    Guid Id, int LineNo, string CategoryCode, string Description, decimal PurityPercent, int PiecesOrdered, int PiecesReceived, int PiecesOpen, decimal WastagePercent,
    decimal MakingPerGram, string? StoneDetails, bool HuidRequired);

public sealed record GetJobWorkFormOptions;

public sealed record SearchKarigars(string? Query, Guid? UnitId, int Take = 20);

public sealed record GetKarigarLots(Guid UnitId, Guid MetalId);

public sealed record GetJobOrderLineOptions(Guid JobOrderId);

public sealed record GetReceivingLocations(Guid UnitId);

/// <summary>The job-work drawers' options (<c>purchasing.jobwork.view</c>; Inventory and Party through gRPC).</summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class JobWorkFormService(
    CompanyGuard guard, IPurchasingOrganizationRepository units, IJobWorkRepository jobWork, IPartyDirectory parties, IInventoryCatalogue inventory, IStockDirectory stock,
    JobWorkSupport support)
{
    public async Task<JobWorkFormOptionsDto> OptionsAsync(CancellationToken cancellationToken)
    {
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var categoriesTask = inventory.GetCategoriesAsync(company.Id, [], cancellationToken);
        var puritiesTask = inventory.GetPuritiesAsync(company.Id, null, cancellationToken);
        await Task.WhenAll(categoriesTask, puritiesTask);
        var branches = (await units.ListSubtreeAsync(company, cancellationToken)).Where(u => u.Active && support.Visible(u.Id))
            .OrderBy(u => u.Path ?? u.Code, StringComparer.Ordinal).Select(u => new BranchOptionDto(u.Id, u.Code, u.Name)).ToList();
        return new JobWorkFormOptionsDto(
            branches,
            (await categoriesTask).Where(c => c.Active && c.Kind is "Jewellery" or "Metal").Select(c => new JobWorkCategoryOptionDto(
                c.Id, c.Code, c.Name, c.Kind, c.MetalId, c.MetalCode, c.PurityId, c.PurityCode, c.PurityPercent, c.WastagePercent ?? 0m,
                string.Equals(c.MakingBasis, JobOrderService.PerGram, StringComparison.Ordinal) ? c.MakingValue ?? 0m : 0m, c.HuidRequired, c.MainCategoryName)).ToList(),
            (await puritiesTask).Where(p => p.Active).Select(p => new PurityOptionDto(p.Id, p.MetalId, p.MetalCode, p.Code, p.Name, p.PurityPercent, p.IsRateBasis)).ToList(),
            await support.TodayAsync(company.Id, cancellationToken),
            await support.CostVisibleAsync(cancellationToken));
    }

    public async Task<IReadOnlyList<SupplierOptionDto>> KarigarsAsync(SearchKarigars query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var found = await parties.SearchAsync(company.Id, query.Query?.Trim(), query.UnitId, 50, cancellationToken);
        return found.Where(p => p.Active && string.Equals(p.SupplierType, JobWorkSupport.JobWorker, StringComparison.Ordinal)).Take(Math.Clamp(query.Take, 1, 50))
            .Select(p => new SupplierOptionDto(p.Id, p.Code, p.Name, p.SupplierType, true, p.RegistrationType, p.StateCode, p.CreditDays,
                !BillDrafter.NotChargingTypes.Contains(p.RegistrationType ?? string.Empty))).ToList();
    }

    public async Task<IReadOnlyList<KarigarLotOptionDto>> LotsAsync(GetKarigarLots query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var company = await guard.RequireCompanyAsync(cancellationToken);
        if (!support.Visible(query.UnitId))
        {
            return [];
        }

        var lotsTask = stock.GetMetalLotsAsync(company.Id, query.MetalId, cancellationToken);
        var categoriesTask = inventory.GetCategoriesAsync(company.Id, [], cancellationToken);
        await Task.WhenAll(lotsTask, categoriesTask);
        var metalCategories = (await categoriesTask).Where(c => c.Kind == "Metal").Select(c => c.Id).ToHashSet();
        return (await lotsTask).Where(l => l.UnitId == query.UnitId && metalCategories.Contains(l.CategoryId) && !BillDrafter.RefusedLocationTypes.Contains(l.LocationType))
            .OrderBy(l => l.LotNo, StringComparer.Ordinal)
            .Select(l => new KarigarLotOptionDto(l.Id, l.LotNo, l.CategoryId, l.CategoryCode, l.PurityId, l.PurityPercent, l.OpenGrossWeight, l.OpenFineWeight, l.LocationId))
            .ToList();
    }

    public async Task<IReadOnlyList<JobOrderLineOptionDto>> OrderLinesAsync(GetJobOrderLineOptions query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var order = await jobWork.GetOrderAsync(company.Id, query.JobOrderId, cancellationToken) ?? throw new NotFoundException("Job order", query.JobOrderId);
        var categories = (await inventory.GetCategoriesAsync(company.Id, order.Lines.Select(l => l.CategoryId).Distinct().ToList(), cancellationToken)).ToDictionary(c => c.Id);
        return order.Lines.OrderBy(l => l.LineNo).Select(l => new JobOrderLineOptionDto(
            l.Id, l.LineNo, l.CategoryCode, l.Description, l.PurityPercent, l.PiecesOrdered, l.PiecesReceived, l.PiecesOpen, l.WastagePercent, l.MakingPerGram, l.StoneDetails,
            categories.GetValueOrDefault(l.CategoryId)?.HuidRequired ?? false)).ToList();
    }

    public async Task<IReadOnlyList<LocationOptionDto>> LocationsAsync(GetReceivingLocations query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var company = await guard.RequireCompanyAsync(cancellationToken);
        if (!support.Visible(query.UnitId))
        {
            return [];
        }

        return (await inventory.GetLocationsAsync(company.Id, query.UnitId, [], cancellationToken))
            .Where(l => l.Active && !BillDrafter.RefusedLocationTypes.Contains(l.LocationType))
            .Select(l => new LocationOptionDto(l.Id, l.Code, l.Name, l.LocationType, l.WarehouseName)).ToList();
    }
}

public static class JobWorkFormHandler
{
    public static Task<JobWorkFormOptionsDto> Handle(GetJobWorkFormOptions query, JobWorkFormService service, CancellationToken cancellationToken) =>
        service.OptionsAsync(cancellationToken);

    public static Task<IReadOnlyList<SupplierOptionDto>> Handle(SearchKarigars query, JobWorkFormService service, CancellationToken cancellationToken) =>
        service.KarigarsAsync(query, cancellationToken);

    public static Task<IReadOnlyList<KarigarLotOptionDto>> Handle(GetKarigarLots query, JobWorkFormService service, CancellationToken cancellationToken) =>
        service.LotsAsync(query, cancellationToken);

    public static Task<IReadOnlyList<JobOrderLineOptionDto>> Handle(GetJobOrderLineOptions query, JobWorkFormService service, CancellationToken cancellationToken) =>
        service.OrderLinesAsync(query, cancellationToken);

    public static Task<IReadOnlyList<LocationOptionDto>> Handle(GetReceivingLocations query, JobWorkFormService service, CancellationToken cancellationToken) =>
        service.LocationsAsync(query, cancellationToken);
}

// ---- Fine-gold settlement options (C7b) ----------------------------------------------------------------------------

/// <summary>A karigar's metal balance of the branch as shown in the payment modal's supplier list (KarigarJobWork.md §2.1 step 1).</summary>
public sealed record KarigarMetalOwedDto(Guid MetalId, string? MetalCode, decimal FineBalance, decimal OwedFine);

/// <summary>A supplier of the payment modal: the bill supplier option and, for karigars (with <c>purchasing.metal.view</c>), the metal balances of the branch.</summary>
public sealed record PaymentSupplierOptionDto(
    Guid Id, string Code, string Name, string? SupplierType, bool IsKarigar, string? RegistrationType, string? StateCode, int CreditDays, bool ChargesGst,
    IReadOnlyList<KarigarMetalOwedDto> MetalBalances);

public sealed record SearchPaymentSuppliers(string? Query, Guid? UnitId);

/// <summary>Open metal lots of the branch and metal that can settle owed metal (<c>purchasing.metal.view</c>; same rule as the karigar-issue lots).</summary>
public sealed record GetSettlementLots(Guid UnitId, Guid MetalId);

public static class SettlementOptionsHandler
{
    /// <summary>
    /// The payment modal's suppliers (money path unchanged, SupplierPayments.md) with the karigars' non-zero metal balances of the branch; the
    /// balances are left empty without a branch or without <c>purchasing.metal.view</c>.
    /// </summary>
    public static async Task<IReadOnlyList<PaymentSupplierOptionDto>> Handle(
        SearchPaymentSuppliers query, BillQueryService bills, CompanyGuard guard, IJobWorkRepository jobWork, IInventoryCatalogue inventory, IPermissionProbe permissions,
        JobWorkSupport support, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var suppliers = await bills.SuppliersAsync(new SearchSuppliers(query.Query, query.UnitId), cancellationToken);
        var balances = new Dictionary<Guid, List<KarigarMetalOwedDto>>();
        if (query.UnitId is { } unitId && suppliers.Any(s => s.IsKarigar) && support.Visible(unitId)
            && await permissions.HasAsync(PurchasingPermissions.MetalView, cancellationToken))
        {
            var company = await guard.RequireCompanyAsync(cancellationToken);
            var karigars = suppliers.Where(s => s.IsKarigar).Select(s => s.Id).ToHashSet();
            var rows = (await jobWork.ListBalancesAsync(company.Id, unitId, null, null, cancellationToken))
                .Where(b => karigars.Contains(b.PartyId) && (b.FineBalance != 0 || b.OwedFine != 0)).ToList();
            var metals = rows.Count == 0 ? [] : await MetalCodesAsync(inventory, company.Id, cancellationToken);
            foreach (var row in rows)
            {
                (balances.TryGetValue(row.PartyId, out var list) ? list : balances[row.PartyId] = [])
                    .Add(new KarigarMetalOwedDto(row.MetalId, metals.GetValueOrDefault(row.MetalId), row.FineBalance, row.OwedFine));
            }
        }

        return suppliers.Select(s => new PaymentSupplierOptionDto(
            s.Id, s.Code, s.Name, s.SupplierType, s.IsKarigar, s.RegistrationType, s.StateCode, s.CreditDays, s.ChargesGst,
            balances.TryGetValue(s.Id, out var list) ? list : [])).ToList();
    }

    public static Task<IReadOnlyList<KarigarLotOptionDto>> Handle(GetSettlementLots query, JobWorkFormService service, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        return service.LotsAsync(new GetKarigarLots(query.UnitId, query.MetalId), cancellationToken);
    }

    private static async Task<Dictionary<Guid, string>> MetalCodesAsync(IInventoryCatalogue inventory, Guid organizationId, CancellationToken cancellationToken)
    {
        try
        {
            return (await inventory.GetPuritiesAsync(organizationId, null, cancellationToken)).GroupBy(p => p.MetalId).ToDictionary(g => g.Key, g => g.First().MetalCode);
        }
        catch (DependencyUnavailableException)
        {
            // The code is a convenience; balances are shown without it while Inventory is unavailable.
            return [];
        }
    }
}
