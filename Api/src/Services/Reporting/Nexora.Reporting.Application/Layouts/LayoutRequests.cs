using FluentValidation.Results;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.Reporting.Application.Companies;
using Nexora.Reporting.Application.Reports;
using Nexora.Reporting.Domain.Layouts;

namespace Nexora.Reporting.Application.Layouts;

/// <summary>One layout line as the API reads and writes it (parent by code).</summary>
public sealed record LayoutLineInput(
    string Code, string? ParentCode, int SortOrder, string LineKind, string Label, IReadOnlyList<string>? ClassificationCodes, IReadOnlyList<Guid>? AccountGroupIds,
    IReadOnlyList<Guid>? AccountIds, IReadOnlyList<Guid>? ExcludeAccountIds, IReadOnlyList<string>? CashFlowCategories, string? Sign, string? Formula,
    string? CashFlowSection, bool NonCash, bool ShowWhenZero = true, bool? Contra = null)
{
    public LayoutLineSpec ToSpec() => new(
        (Code ?? string.Empty).Trim(), string.IsNullOrWhiteSpace(ParentCode) ? null : ParentCode.Trim(), SortOrder, LineKind ?? string.Empty, (Label ?? string.Empty).Trim(),
        ClassificationCodes, AccountGroupIds, AccountIds, ExcludeAccountIds, CashFlowCategories, string.IsNullOrWhiteSpace(Sign) ? LineSigns.AsIs : Sign, Formula,
        string.IsNullOrWhiteSpace(CashFlowSection) ? null : CashFlowSection, NonCash, ShowWhenZero, Contra);

    public static LayoutLineInput From(LayoutLineSpec s) => new(
        s.Code, s.ParentCode, s.SortOrder, s.LineKind, s.Label, s.ClassificationCodes, s.AccountGroupIds, s.AccountIds, s.ExcludeAccountIds, s.CashFlowCategories, s.Sign, s.Formula,
        s.CashFlowSection, s.NonCash, s.ShowWhenZero, s.Contra);
}

public sealed record StatementLayoutDto(
    Guid Id, string Kind, string Standard, string Name, int Version, bool IsStandard, Guid? SourceLayoutId, uint RowVersion, DateTimeOffset? ModifiedAt,
    IReadOnlyList<LayoutLineInput> Lines, LayoutValidationDto Validation);

/// <summary>The effective layout of a kind: the company's copy, or the standard of <c>reports.statement.standard</c>.</summary>
public sealed record GetEffectiveLayout(string Kind);

public sealed record GetLayout(Guid Id);

public sealed record CustomiseLayout(string Kind);

public sealed record UpdateLayout(Guid Id, IReadOnlyList<LayoutLineInput>? Lines, uint RowVersion);

public sealed record ResetLayout(Guid Id);

/// <summary>The reset company copy and the standard now in use (null while no standard is installed – G2).</summary>
public sealed record LayoutResetDto(Guid ResetLayoutId, StatementLayoutDto? Effective);

public sealed record ValidateLayout(Guid Id);

public static class LayoutErrors
{
    public const string KindInvalid = "layout.kind_invalid";
    public const string AlreadyCustomised = "layout.already_customised";
    public const string StandardReadOnly = "layout.standard_read_only";
    public const string StandardMissing = "layout.standard_missing";
}

/// <summary>Shared services of the layout requests.</summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class LayoutWorkspace(
    ReportingCompanyGuard guard, IDataScope dataScope, IReportingStore store, ILayoutStore layouts, IReportReader reader, IStatementStandardSettings standards,
    IAuditPublisher audit, IUnitOfWork unitOfWork)
{
    public ILayoutStore Layouts => layouts;

    public IAuditPublisher Audit => audit;

    public IUnitOfWork UnitOfWork => unitOfWork;

    /// <summary>The active company; <paramref name="configure"/> also needs the whole company in the data scope (X5).</summary>
    public async Task<Guid> CompanyAsync(bool configure, CancellationToken cancellationToken)
    {
        var (_, company) = await guard.ActiveCompanyAsync(cancellationToken);
        if (configure && !dataScope.IsIgnored && dataScope.Current is not { AllUnits: true, OwnOnly: false, AssignedOnly: false })
        {
            throw new DataScopeDeniedException("StatementLayout", company.OrganizationId, null);
        }

        return company.OrganizationId;
    }

    public static string Kind(string? kind) =>
        kind is not null && LayoutKinds.Supported.Contains(kind.ToUpperInvariant())
            ? kind.ToUpperInvariant()
            : throw new FluentValidation.ValidationException([new ValidationFailure("kind", "The layout kind is BS, PL or CF.") { ErrorCode = LayoutErrors.KindInvalid }]);

    public Task<string> StandardAsync(Guid companyId, CancellationToken cancellationToken) => standards.StandardAsync(companyId, cancellationToken);

    /// <summary>A layout the caller may see: a standard, or the caller's company copy (another company's copy is 404).</summary>
    public async Task<StatementLayout> VisibleAsync(Guid id, Guid companyId, CancellationToken cancellationToken)
    {
        var layout = await layouts.GetAsync(id, cancellationToken);
        return layout is not null && (layout.IsStandard || layout.OrganizationId == companyId) ? layout : throw new NotFoundException("Statement layout", id);
    }

    public async Task<LayoutValidationDto> ValidateAsync(Guid companyId, string kind, bool isStandard, IReadOnlyList<LayoutLineSpec> lines, CancellationToken cancellationToken) =>
        LayoutRules.Validate(kind, isStandard, lines, await store.ListClassificationsAsync(cancellationToken), await reader.AccountsAsync(companyId, cancellationToken),
            await reader.GroupsAsync(companyId, cancellationToken));

    public async Task<StatementLayoutDto> ToDtoAsync(StatementLayout layout, Guid companyId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(layout);
        var specs = layout.Specs();
        var validation = await ValidateAsync(companyId, layout.StatementKind, layout.IsStandard, specs, cancellationToken);
        return new StatementLayoutDto(layout.Id, layout.StatementKind, layout.StandardCode, layout.Name, layout.Version, layout.IsStandard, layout.SourceLayoutId, layout.RowVersion,
            layout.ModifiedAt, specs.Select(LayoutLineInput.From).ToList(), validation);
    }

    public static AuditEntry AuditEntry(StatementLayout layout, string action, string summary, IReadOnlyDictionary<string, object?>? before, IReadOnlyDictionary<string, object?>? after) => new()
    {
        Category = AuditCategories.Report,
        Action = action,
        Summary = summary,
        EntityType = "StatementLayout",
        EntityId = layout.Id.ToString(),
        OrganizationId = layout.OrganizationId,
        PreviousValues = before,
        NewValues = after,
        Metadata = new Dictionary<string, object?> { ["kind"] = layout.StatementKind, ["standard"] = layout.StandardCode, ["version"] = layout.Version },
    };

    public static IReadOnlyDictionary<string, object?> Snapshot(StatementLayout layout) =>
        new Dictionary<string, object?> { ["lines"] = layout.Specs().Select(LayoutLineInput.From).ToList() };
}

public static class GetEffectiveLayoutHandler
{
    public static async Task<StatementLayoutDto> Handle(GetEffectiveLayout query, LayoutWorkspace ws, CancellationToken cancellationToken)
    {
        var kind = LayoutWorkspace.Kind(query.Kind);
        var company = await ws.CompanyAsync(configure: false, cancellationToken);
        var layout = await ws.Layouts.CompanyCopyAsync(company, kind, cancellationToken)
                     ?? await ws.Layouts.StandardAsync(await ws.StandardAsync(company, cancellationToken), kind, cancellationToken)
                     ?? throw new NotFoundException($"No {kind} statement layout is installed yet (standard layouts are seeded after their approval).");
        return await ws.ToDtoAsync(layout, company, cancellationToken);
    }
}

public static class GetLayoutHandler
{
    public static async Task<StatementLayoutDto> Handle(GetLayout query, LayoutWorkspace ws, CancellationToken cancellationToken)
    {
        var company = await ws.CompanyAsync(configure: false, cancellationToken);
        return await ws.ToDtoAsync(await ws.VisibleAsync(query.Id, company, cancellationToken), company, cancellationToken);
    }
}

public static class ValidateLayoutHandler
{
    public static async Task<LayoutValidationDto> Handle(ValidateLayout query, LayoutWorkspace ws, CancellationToken cancellationToken)
    {
        var company = await ws.CompanyAsync(configure: false, cancellationToken);
        var layout = await ws.VisibleAsync(query.Id, company, cancellationToken);
        return await ws.ValidateAsync(company, layout.StatementKind, layout.IsStandard, layout.Specs(), cancellationToken);
    }
}

public static class CustomiseLayoutHandler
{
    public static async Task<StatementLayoutDto> Handle(CustomiseLayout command, LayoutWorkspace ws, CancellationToken cancellationToken)
    {
        var kind = LayoutWorkspace.Kind(command.Kind);
        var company = await ws.CompanyAsync(configure: true, cancellationToken);
        if (await ws.Layouts.CompanyCopyAsync(company, kind, cancellationToken) is not null)
        {
            throw new ConflictException(LayoutErrors.AlreadyCustomised, $"The company already has its own {kind} layout; edit it or reset it to the standard.");
        }

        var standardCode = await ws.StandardAsync(company, cancellationToken);
        var standard = await ws.Layouts.StandardAsync(standardCode, kind, cancellationToken)
                       ?? throw new ConflictException(LayoutErrors.StandardMissing, $"No {standardCode} {kind} standard layout is installed yet.");
        var copy = standard.CopyFor(company);
        ws.Layouts.Add(copy);
        await ws.Audit.RecordAsync(LayoutWorkspace.AuditEntry(copy, "reports.layout.customised",
            $"Statement layout {kind} customised from the {standardCode} standard (version {standard.Version}).", null, LayoutWorkspace.Snapshot(copy)), cancellationToken);
        await ws.UnitOfWork.SaveChangesAsync(cancellationToken); // ux_statement_layouts_company_kind guards a concurrent customise
        return await ws.ToDtoAsync(copy, company, cancellationToken);
    }
}

public static class UpdateLayoutHandler
{
    public static async Task<StatementLayoutDto> Handle(UpdateLayout command, LayoutWorkspace ws, CancellationToken cancellationToken)
    {
        var company = await ws.CompanyAsync(configure: true, cancellationToken);
        var layout = await ws.VisibleAsync(command.Id, company, cancellationToken);
        if (layout.IsStandard)
        {
            throw new ConflictException(LayoutErrors.StandardReadOnly, "A standard layout cannot be changed; customise it first.");
        }

        var specs = (command.Lines ?? []).Select(l => l.ToSpec()).ToList();
        var validation = await ws.ValidateAsync(company, layout.StatementKind, isStandard: false, specs, cancellationToken);
        if (!validation.Valid)
        {
            throw LayoutRules.ToException(validation);
        }

        var before = LayoutWorkspace.Snapshot(layout);
        layout.ReplaceLines(specs);
        ws.Layouts.MarkChanged(layout, command.RowVersion);
        await ws.Audit.RecordAsync(LayoutWorkspace.AuditEntry(layout, "reports.layout.changed", $"Statement layout {layout.StatementKind} changed ({specs.Count} lines).",
            before, LayoutWorkspace.Snapshot(layout)), cancellationToken);
        await ws.UnitOfWork.SaveChangesAsync(cancellationToken); // stale row version → 409
        return await ws.ToDtoAsync(layout, company, cancellationToken);
    }
}

public static class ResetLayoutHandler
{
    public static async Task<LayoutResetDto> Handle(ResetLayout command, LayoutWorkspace ws, CancellationToken cancellationToken)
    {
        var company = await ws.CompanyAsync(configure: true, cancellationToken);
        var layout = await ws.VisibleAsync(command.Id, company, cancellationToken);
        if (layout.IsStandard)
        {
            throw new ConflictException(LayoutErrors.StandardReadOnly, "A standard layout cannot be reset.");
        }

        var kind = layout.StatementKind;
        await ws.Audit.RecordAsync(LayoutWorkspace.AuditEntry(layout, "reports.layout.reset", $"Statement layout {kind} reset to the standard.", LayoutWorkspace.Snapshot(layout), null),
            cancellationToken);
        ws.Layouts.Remove(layout);
        await ws.UnitOfWork.SaveChangesAsync(cancellationToken);
        var standard = await ws.Layouts.StandardAsync(await ws.StandardAsync(company, cancellationToken), kind, cancellationToken);
        return new LayoutResetDto(layout.Id, standard is null ? null : await ws.ToDtoAsync(standard, company, cancellationToken));
    }
}
