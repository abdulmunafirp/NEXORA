using Microsoft.EntityFrameworkCore;
using Nexora.Reporting.Application.Reports;
using Nexora.Reporting.Infrastructure.Persistence;

namespace Nexora.Reporting.Infrastructure.Reports;

/// <summary>C6: reference lists of the report form (read-only, no tracking).</summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class ReportFormReader(ReportingDbContext context) : IReportFormReader
{
    public async Task<IReadOnlyList<ReportFormYearDto>> YearsAsync(Guid companyId, CancellationToken cancellationToken) =>
        await context.FinancialYears.AsNoTracking().Where(y => y.OrganizationId == companyId).OrderBy(y => y.StartDate)
            .Select(y => new ReportFormYearDto(y.Id, y.Code, y.StartDate, y.EndDate, y.Status)).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<ReportFormPeriodDto>> PeriodsAsync(Guid companyId, CancellationToken cancellationToken) =>
        await context.FinancialPeriods.AsNoTracking().Where(p => p.OrganizationId == companyId).OrderBy(p => p.StartDate).ThenBy(p => p.Number)
            .Select(p => new ReportFormPeriodDto(p.Id, p.YearId, p.Number, p.Name, p.StartDate, p.EndDate, p.Status)).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<ReportFormBranchDto>> UnitsAsync(Guid companyId, CancellationToken cancellationToken)
    {
        var company = await context.Organizations.AsNoTracking().FirstOrDefaultAsync(o => o.Id == companyId, cancellationToken);
        if (company is null)
        {
            return [];
        }

        if (string.IsNullOrEmpty(company.Path))
        {
            return [new ReportFormBranchDto(company.Id, company.Code, company.Name, true)];
        }

        var path = company.Path;
        return await context.Organizations.AsNoTracking()
            .Where(o => o.Active && o.Path != null && o.Path.StartsWith(path))
            .OrderBy(o => o.Id != companyId).ThenBy(o => o.Code)
            .Select(o => new ReportFormBranchDto(o.Id, o.Code, o.Name, o.Id == companyId))
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyDictionary<Guid, string>> ControlKindsAsync(Guid companyId, CancellationToken cancellationToken) =>
        await context.Accounts.AsNoTracking().Where(a => a.OrganizationId == companyId && a.ControlKind != null)
            .ToDictionaryAsync(a => a.Id, a => a.ControlKind!, cancellationToken);

    public async Task<IReadOnlyList<string>> PartyCategoriesAsync(Guid companyId, CancellationToken cancellationToken) =>
        await context.Parties.AsNoTracking().Where(p => p.OrganizationId == companyId && p.Category != null)
            .Select(p => p.Category!).Distinct().OrderBy(c => c).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<ReportFormPartyDto>> PartiesAsync(Guid companyId, IReadOnlyCollection<string>? partyTypes, string? search, int limit, CancellationToken cancellationToken)
    {
        var query = context.Parties.AsNoTracking().Where(p => p.OrganizationId == companyId);
        if (partyTypes is not null)
        {
            query = query.Where(p => partyTypes.Contains(p.PartyType));
        }

        if (search is not null)
        {
            var pattern = "%" + search.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("%", "\\%", StringComparison.Ordinal).Replace("_", "\\_", StringComparison.Ordinal) + "%";
            query = query.Where(p => EF.Functions.ILike(p.Code, pattern, "\\") || EF.Functions.ILike(p.Name, pattern, "\\"));
        }

        return await query.OrderBy(p => p.Name).ThenBy(p => p.Code).Take(limit)
            .Select(p => new ReportFormPartyDto(p.Id, p.PartyType, p.Code, p.Name, p.Active)).ToListAsync(cancellationToken);
    }
}
