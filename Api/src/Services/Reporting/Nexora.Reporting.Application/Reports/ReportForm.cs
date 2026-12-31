using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.Reporting.Application.Companies;

namespace Nexora.Reporting.Application.Reports;

/// <summary>
/// C6 (Phase3_C6_Task_Plan.md §2.1, addition A-C6-1): the reference lists a report screen's parameter bar needs – branches of
/// the caller's data scope, financial years and periods, accounts, account groups and statement classifications – read from
/// Reporting's own reference projections, so a user with only <c>reports.*</c> permissions can run a report (the Engine
/// forms check the old <c>accounts.*</c> keys). <see cref="Report"/> names the screen; its family's view permission is
/// checked inside the use case (as <c>export-log</c>, W8); <c>layouts</c> needs <c>reports.layout.view</c>.
/// </summary>
public sealed record GetReportForm(string Report);

/// <summary>Customers / suppliers of the active company for a party filter (up to <see cref="ReportFormLimits.MaxParties"/>).</summary>
public sealed record SearchReportParties(string Report, string? PartyType, string? Search);

public sealed record ReportFormCompanyDto(Guid Id, string Code, string Name, string? BaseCurrencyCode, string Status);

public sealed record ReportFormBranchDto(Guid Id, string Code, string Name, bool IsCompany);

public sealed record ReportFormYearDto(Guid Id, string Code, DateOnly StartDate, DateOnly EndDate, string Status);

public sealed record ReportFormPeriodDto(Guid Id, Guid YearId, int Number, string Name, DateOnly StartDate, DateOnly EndDate, string Status);

/// <summary>An account of the form; <see cref="ControlKind"/> (Bank, Cash, Receivable, Payable or null) feeds the voucher register's bank / cash filter (C6b).</summary>
public sealed record ReportFormAccountDto(
    Guid Id, Guid GroupId, string Code, string Name, string AccountTypeCode, string NormalBalance, string ClassificationCode, string CashFlowCategory, bool IsContra, bool Active,
    string? ControlKind);

public sealed record ReportFormGroupDto(Guid Id, string Code, string Name, string AccountTypeCode, Guid? ParentId, int Depth, bool Active);

public sealed record ReportFormClassificationDto(string Code, string Name, string AccountTypeCode, string Statement, int SortOrder);

/// <summary>
/// The parameter lists. <see cref="DefaultPeriodId"/> is the period of today (else the latest period before today);
/// <see cref="CompanyWide"/> is false for a branch-limited caller (the branch list is then the scope's units only);
/// <see cref="PartyCategories"/> are the distinct customer / supplier categories of the company (ageing filter, C6b).
/// <see cref="OperationalStatus"/> is set for the operational reports only (OP-R7): their lists are complete once it is <c>Live</c> or
/// <c>Rebuilding</c>.
/// </summary>
public sealed record ReportFormDto(
    ReportFormCompanyDto Company, bool CompanyWide, IReadOnlyList<ReportFormBranchDto> Branches, IReadOnlyList<ReportFormYearDto> Years,
    IReadOnlyList<ReportFormPeriodDto> Periods, Guid? DefaultPeriodId, IReadOnlyList<ReportFormAccountDto> Accounts, IReadOnlyList<ReportFormGroupDto> Groups,
    int MaxGroupDepth, IReadOnlyList<ReportFormClassificationDto> Classifications, IReadOnlyList<string> PartyCategories,
    IReadOnlyList<ReportFormCategoryDto>? Categories = null, InventoryReferenceSet? Inventory = null, IReadOnlyList<ReportFormPartyDto>? Karigars = null,
    string? OperationalStatus = null);

public sealed record ReportFormPartyDto(Guid Id, string PartyType, string Code, string Name, bool Active);

/// <summary>Reads of the reference projections used only by the report form.</summary>
public interface IReportFormReader
{
    Task<IReadOnlyList<ReportFormYearDto>> YearsAsync(Guid companyId, CancellationToken cancellationToken);

    Task<IReadOnlyList<ReportFormPeriodDto>> PeriodsAsync(Guid companyId, CancellationToken cancellationToken);

    /// <summary>The company and every organisation unit below it (active ones only).</summary>
    Task<IReadOnlyList<ReportFormBranchDto>> UnitsAsync(Guid companyId, CancellationToken cancellationToken);

    /// <summary>Parties of the company of one of <paramref name="partyTypes"/> (null = every type) matching the search.</summary>
    Task<IReadOnlyList<ReportFormPartyDto>> PartiesAsync(Guid companyId, IReadOnlyCollection<string>? partyTypes, string? search, int limit, CancellationToken cancellationToken);

    /// <summary>Control kind of every account of the company that has one.</summary>
    Task<IReadOnlyDictionary<Guid, string>> ControlKindsAsync(Guid companyId, CancellationToken cancellationToken);

    /// <summary>Distinct party categories of the company, sorted.</summary>
    Task<IReadOnlyList<string>> PartyCategoriesAsync(Guid companyId, CancellationToken cancellationToken);
}

public static class ReportFormLimits
{
    public const int MaxParties = 50;
    public const int MaxSearchLength = 100;
    public const string Layouts = "layouts";

    /// <summary>C11: the management dashboard's filter bar (financial years, periods, the caller's branches).</summary>
    public const string Dashboard = "dashboard";

    /// <summary>C12b: the karigar metal report (its form also lists the karigars with metal entries).</summary>
    public const string KarigarMetal = "karigar-metal";

    /// <summary>C12b: screens whose form carries the Inventory reference lists.</summary>
    public static IReadOnlyList<string> Stock { get; } = ["stock-summary", "stock-ledger", "board-rate-history", KarigarMetal];

    /// <summary>C12: the screen shows an operational report (its data comes from the lazy operational load, OP-R7).</summary>
    public static bool IsOperational(string report) => ReportFamilies.Of(report) is "sales" or "purchases" or "gst" or "stock";
}

public static class ReportFormPermissions
{
    /// <summary>The view permission of a screen; null for an unknown screen (404).</summary>
    public static string? ViewPermission(string report) => report switch
    {
        ReportFormLimits.Layouts => ReportingPermissions.LayoutView,
        ReportFormLimits.Dashboard => ReportingPermissions.DashboardView,
        _ => ReportFamilies.Of(report) is { } family ? $"reports.{family}.view" : null,
    };

    /// <summary>
    /// Party types searched for a screen: an explicit type, else customers and Both parties for the receivable screens,
    /// suppliers and Both parties for the payable screens, every type otherwise.
    /// </summary>
    public static IReadOnlyCollection<string>? PartyTypes(string report, string? partyType) =>
        partyType is not null ? [partyType] : ReportFamilies.Of(report) switch
        {
            "receivables" => ["Customer", "Both"],
            "payables" => ["Supplier", "Both"],
            "sales" => ["Customer", "Both"],
            _ => null,
        };

    /// <summary>The parent group id from the materialised path "/root/…/parent/own/".</summary>
    public static Guid? ParentOf(string path, Guid id)
    {
        var parts = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length >= 2 && Guid.TryParse(parts[^2], out var parent) && parent != id ? parent : null;
    }
}

/// <remarks>Wolverine discovers handlers by the exact "Handler" suffix.</remarks>
public static class GetReportFormHandler
{
    public static async Task<ReportFormDto> Handle(
        GetReportForm query, ReportingCompanyGuard guard, IDataScope dataScope, IPermissionGuard permissions, IReportFormReader forms, IReportReader reader,
        IReportingStore store, IOperationalReportReader operational, IUnitOfWork unitOfWork, TimeProvider time, CancellationToken cancellationToken)
    {
        var permission = ReportFormPermissions.ViewPermission(query.Report) ?? throw new NotFoundException("Report", query.Report);
        await permissions.EnsureAsync(permission, cancellationToken);

        var (organization, company) = await guard.ActiveCompanyAsync(cancellationToken);
        var scope = ReportScope.Resolve(dataScope, company.OrganizationId, null); // 403 when the company is not in the caller's scope
        var units = await forms.UnitsAsync(company.OrganizationId, cancellationToken);
        var branches = scope.CompanyWide ? units : units.Where(u => scope.UnitIds.Contains(u.Id)).ToList();

        // OP-R7: opening the screen starts the lazy load. The metal, location and category lists come from it, so a screen that needs one of
        // them (board-rate history: the metal) could otherwise never send the report request that starts the load.
        var isOperational = ReportFormLimits.IsOperational(query.Report);
        if (isOperational && company.RequestOperationalLoad())
        {
            await unitOfWork.SaveChangesAsync(cancellationToken); // the run worker starts the load
        }

        var periods = await forms.PeriodsAsync(company.OrganizationId, cancellationToken);
        var today = DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime);
        var current = periods.FirstOrDefault(p => p.StartDate <= today && p.EndDate >= today) ?? periods.LastOrDefault(p => p.EndDate < today) ?? periods.FirstOrDefault();

        var groups = await reader.GroupsAsync(company.OrganizationId, cancellationToken);
        var accounts = await reader.AccountsAsync(company.OrganizationId, cancellationToken);
        var classifications = await store.ListClassificationsAsync(cancellationToken);
        var controlKinds = await forms.ControlKindsAsync(company.OrganizationId, cancellationToken);
        var categories = await forms.PartyCategoriesAsync(company.OrganizationId, cancellationToken);
        // C12a: item categories of the projected document lines for the operational reports' category filter.
        var itemCategories = ReportFamilies.Of(query.Report) is "sales" or "purchases" or "gst" ? await operational.CategoriesAsync(company.OrganizationId, cancellationToken) : null;
        // C12b: Inventory reference (locations of the caller's branches, metals, purities, categories) and the karigars with metal entries.
        var inventory = ReportFormLimits.Stock.Contains(query.Report) ? await operational.InventoryReferenceAsync(company.OrganizationId, cancellationToken) : null;
        if (inventory is not null && !scope.CompanyWide)
        {
            inventory = inventory with { Locations = [.. inventory.Locations.Where(l => scope.UnitIds.Contains(l.UnitId))] };
        }

        var karigars = query.Report == ReportFormLimits.KarigarMetal ? await operational.KarigarPartiesAsync(company.OrganizationId, cancellationToken) : null;
        return new ReportFormDto(
            new ReportFormCompanyDto(organization.Id, organization.Code, organization.Name, organization.BaseCurrencyCode, company.Status),
            scope.CompanyWide,
            branches,
            await forms.YearsAsync(company.OrganizationId, cancellationToken),
            periods,
            current?.Id,
            [.. accounts.OrderBy(a => a.Code, StringComparer.Ordinal).Select(a => new ReportFormAccountDto(
                a.Id, a.GroupId, a.Code, a.Name, a.AccountTypeCode, a.NormalBalance, a.StatementClassificationCode, a.CashFlowCategory, a.IsContra, a.Active,
                controlKinds.GetValueOrDefault(a.Id)))],
            [.. groups.OrderBy(g => g.Code, StringComparer.Ordinal).Select(g => new ReportFormGroupDto(g.Id, g.Code, g.Name, g.AccountTypeCode, ReportFormPermissions.ParentOf(g.Path, g.Id), g.Depth, g.Active))],
            groups.Count == 0 ? 0 : groups.Max(g => g.Depth),
            [.. classifications.OrderBy(c => c.SortOrder).ThenBy(c => c.Code, StringComparer.Ordinal).Select(c => new ReportFormClassificationDto(c.Code, c.Name, c.AccountTypeCode, c.Statement, c.SortOrder))],
            categories,
            itemCategories,
            inventory,
            karigars,
            isOperational ? company.OperationalStatus : null);
    }
}

public static class SearchReportPartiesHandler
{
    public static async Task<IReadOnlyList<ReportFormPartyDto>> Handle(
        SearchReportParties query, ReportingCompanyGuard guard, IDataScope dataScope, IPermissionGuard permissions, IReportFormReader forms, CancellationToken cancellationToken)
    {
        var permission = ReportFormPermissions.ViewPermission(query.Report) ?? throw new NotFoundException("Report", query.Report);
        await permissions.EnsureAsync(permission, cancellationToken);
        var (_, company) = await guard.ActiveCompanyAsync(cancellationToken);
        ReportScope.Resolve(dataScope, company.OrganizationId, null);
        var search = string.IsNullOrWhiteSpace(query.Search) ? null : query.Search.Trim();
        if (search is { Length: > ReportFormLimits.MaxSearchLength })
        {
            search = search[..ReportFormLimits.MaxSearchLength];
        }

        var types = ReportFormPermissions.PartyTypes(query.Report, string.IsNullOrWhiteSpace(query.PartyType) ? null : query.PartyType.Trim());
        return await forms.PartiesAsync(company.OrganizationId, types, search, ReportFormLimits.MaxParties, cancellationToken);
    }
}
