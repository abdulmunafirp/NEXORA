using FluentValidation;
using Microsoft.Extensions.Options;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.BuildingBlocks.Application.Paging;
using Nexora.UserAdmin.Domain.Organizations;

namespace Nexora.UserAdmin.Application.Organizations;

/// <summary>The whole organisation tree (OrganizationManagement.md §1.2 step 4).</summary>
public sealed record GetOrganizationTree(bool IncludeInactive = true);

/// <summary>One organisation unit.</summary>
public sealed record GetOrganizationUnit(Guid Id);

/// <summary>Direct children of a unit.</summary>
public sealed record GetOrganizationChildren(Guid Id);

/// <summary>A unit and everything below it (used by data scopes, gRPC <c>GetDescendants</c>).</summary>
public sealed record GetOrganizationDescendants(Guid Id, bool IncludeInactive);

/// <summary>Search by code or name, optionally filtered by type code and active flag.</summary>
public sealed record SearchOrganizationUnits(
    string? Search = null,
    string? TypeCode = null,
    bool? Active = null,
    int PageNumber = PagingLimits.MinPageNumber,
    int PageSize = PagingLimits.DefaultPageSize);

/// <summary>All unit types (configurable hierarchy levels).</summary>
public sealed record ListOrganizationUnitTypes;

/// <summary>ISO 4217 currencies.</summary>
public sealed record ListCurrencies(bool ActiveOnly = true);

public sealed class SearchOrganizationUnitsValidator : AbstractValidator<SearchOrganizationUnits>
{
    public SearchOrganizationUnitsValidator()
    {
        RuleFor(q => q.Search).MaximumLength(OrganizationRules.NameMaxLength);
        RuleFor(q => q.TypeCode).MaximumLength(OrganizationRules.CodeMaxLength);
        RuleFor(q => q.PageNumber).ValidPageNumber();
        RuleFor(q => q.PageSize).ValidPageSize();
    }
}

/// <summary>Query handlers of the organisation module (Wolverine discovers classes ending in <c>Handler</c>).</summary>
public static class OrganizationQueriesHandler
{
    public static async Task<IReadOnlyList<OrganizationTreeNode>> Handle(
        GetOrganizationTree query,
        IOrganizationRepository repository,
        CancellationToken cancellationToken)
    {
        var units = (await repository.ListUnitsAsync(cancellationToken))
            .Where(u => query.IncludeInactive || u.Active)
            .ToList();
        var byParent = units.ToLookup(u => u.ParentId);
        var ids = units.Select(u => u.Id).ToHashSet();

        OrganizationTreeNode Build(OrganizationUnitDto unit) => new(
            unit.Id,
            unit.ParentId,
            unit.Code,
            unit.Name,
            unit.TypeCode,
            unit.TypeName,
            unit.IsFinancialEntity,
            unit.BaseCurrencyCode,
            unit.Active,
            byParent[unit.Id].OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase).Select(Build).ToList());

        // Roots of the returned forest: the root unit, or units whose parent is filtered out (inactive).
        return units.Where(u => u.ParentId is null || !ids.Contains(u.ParentId.Value))
            .OrderBy(u => u.Path, StringComparer.Ordinal)
            .Select(Build)
            .ToList();
    }

    public static async Task<OrganizationUnitDto> Handle(GetOrganizationUnit query, IOrganizationRepository repository, CancellationToken cancellationToken) =>
        await repository.GetUnitDtoAsync(query.Id, cancellationToken) ?? throw new NotFoundException("Organisation unit", query.Id);

    public static async Task<IReadOnlyList<OrganizationUnitDto>> Handle(GetOrganizationChildren query, IOrganizationRepository repository, CancellationToken cancellationToken)
    {
        _ = await repository.GetUnitAsync(query.Id, cancellationToken) ?? throw new NotFoundException("Organisation unit", query.Id);
        return await repository.ListChildrenAsync(query.Id, cancellationToken);
    }

    public static async Task<IReadOnlyList<OrganizationUnitDto>> Handle(GetOrganizationDescendants query, IOrganizationRepository repository, CancellationToken cancellationToken)
    {
        var unit = await repository.GetUnitAsync(query.Id, cancellationToken) ?? throw new NotFoundException("Organisation unit", query.Id);
        return await repository.ListSubtreeAsync(unit, query.IncludeInactive, cancellationToken);
    }

    public static Task<PagedResult<OrganizationUnitDto>> Handle(SearchOrganizationUnits query, IOrganizationRepository repository, CancellationToken cancellationToken) =>
        repository.SearchAsync(new OrganizationSearch(query.Search, query.TypeCode, query.Active, query.PageNumber, query.PageSize), cancellationToken);

    public static async Task<IReadOnlyList<OrganizationUnitTypeDto>> Handle(ListOrganizationUnitTypes query, IOrganizationRepository repository, CancellationToken cancellationToken) =>
        (await repository.ListTypesAsync(cancellationToken)).OrderBy(t => t.SortOrder).ThenBy(t => t.Code, StringComparer.Ordinal).Select(OrganizationUnitTypeDto.From).ToList();

    public static async Task<IReadOnlyList<CurrencyDto>> Handle(ListCurrencies query, IOrganizationRepository repository, CancellationToken cancellationToken) =>
        (await repository.ListCurrenciesAsync(query.ActiveOnly, cancellationToken)).Select(c => new CurrencyDto(c.Code, c.Name, c.MinorUnits, c.Active)).ToList();
}

/// <summary>All unit types for an export (DT-3), up to <c>Export:MaxRows</c>; audited (<c>admin.organization-unit-type.exported</c>).</summary>
public sealed record ExportOrganizationUnitTypes;

public static class ExportOrganizationUnitTypesHandler
{
    public static async Task<ExportResult<OrganizationUnitTypeDto>> Handle(
        ExportOrganizationUnitTypes query,
        IOrganizationRepository repository,
        IAuditPublisher audit,
        IUnitOfWork unitOfWork,
        IOptions<ExportOptions> options,
        CancellationToken cancellationToken)
    {
        var types = await OrganizationQueriesHandler.Handle(new ListOrganizationUnitTypes(), repository, cancellationToken);
        var result = ExportResult<OrganizationUnitTypeDto>.FromList(types, options.Value.MaxRows);
        await audit.RecordAsync(ListExportAudit.Entry(AuditCategories.Organization, "admin.organization-unit-type.exported", "OrganizationUnitType", result, new Dictionary<string, object?>()), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return result;
    }
}
