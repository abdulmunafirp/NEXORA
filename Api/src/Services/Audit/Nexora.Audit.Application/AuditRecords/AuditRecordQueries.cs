using FluentValidation;
using Microsoft.Extensions.Options;
using Nexora.Audit.Application.Users;
using Nexora.Audit.Domain.AuditRecords;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.BuildingBlocks.Application.Paging;

namespace Nexora.Audit.Application.AuditRecords;

/// <summary>
/// Filters and order shared by the audit search and the audit export (query parameters of both endpoints).
/// <c>From</c>/<c>To</c> are mandatory and at most 93 days apart, which also bounds the cost of sorting.
/// </summary>
/// <param name="From">Inclusive start (UTC).</param>
/// <param name="To">Exclusive end (UTC).</param>
/// <param name="UserId">Acting user.</param>
/// <param name="OrganizationId">Organisation of the record.</param>
/// <param name="Category">Exact category.</param>
/// <param name="Action">Exact action, e.g. <c>auth.login.failed</c>.</param>
/// <param name="Outcome"><c>Succeeded</c>, <c>Failed</c> or <c>Denied</c>.</param>
/// <param name="EntityType">Affected entity type.</param>
/// <param name="EntityId">Affected entity id.</param>
/// <param name="CorrelationId">Request correlation id.</param>
/// <param name="Search">Table search: part of the summary, action, entity id or acting user's username (case-insensitive).</param>
/// <param name="SortBy">One of <see cref="AuditRecordSortFields"/> (default: occurredAt).</param>
/// <param name="SortDirection"><c>asc</c> or <c>desc</c> (default).</param>
public sealed record AuditRecordCriteria(
    DateTimeOffset From = default,
    DateTimeOffset To = default,
    string? UserId = null,
    Guid? OrganizationId = null,
    string? Category = null,
    string? Action = null,
    string? Outcome = null,
    string? EntityType = null,
    string? EntityId = null,
    string? CorrelationId = null,
    string? Search = null,
    string? SortBy = null,
    string? SortDirection = null)
{
    public AuditRecordFilter ToFilter() =>
        new(From, To, UserId, OrganizationId, Category, Action, Outcome, EntityType, EntityId, CorrelationId, Search?.Trim());

    public ListSort ToSort() => new(SortBy, SortDirections.IsDescending(SortDirection, defaultDescending: true));

    /// <summary>The filters as audit metadata of the query/export record.</summary>
    public Dictionary<string, object?> ToMetadata() => new()
    {
        ["from"] = From,
        ["to"] = To,
        ["userId"] = UserId,
        ["organizationId"] = OrganizationId,
        ["category"] = Category,
        ["action"] = Action,
        ["outcome"] = Outcome,
        ["entityType"] = EntityType,
        ["entityId"] = EntityId,
        ["correlationId"] = CorrelationId,
        ["search"] = Search,
        ["sortBy"] = SortBy,
        ["sortDirection"] = SortDirection,
    };
}

/// <summary>Searches the audit trail, newest first by default (AuditTrail.md §1.3).</summary>
public sealed record SearchAuditRecords(
    AuditRecordCriteria Criteria,
    int PageNumber = PagingLimits.MinPageNumber,
    int PageSize = PagingLimits.DefaultPageSize);

/// <summary>All visible records matching the criteria, up to <c>Export:MaxRows</c>; audited (<c>audit.records.exported</c>).</summary>
public sealed record ExportAuditRecords(AuditRecordCriteria Criteria);

/// <summary>Returns one audit record with its previous/new values.</summary>
public sealed record GetAuditRecord(Guid Id);

/// <summary>Audit query limits.</summary>
public static class AuditQueryLimits
{
    /// <summary>Maximum search range (AuditTrail.md §1.3).</summary>
    public static readonly TimeSpan MaxSearchRange = TimeSpan.FromDays(93);

    /// <summary>Maximum integrity-check range (bounds the cost of one check).</summary>
    public static readonly TimeSpan MaxIntegrityRange = TimeSpan.FromDays(366);
}

public sealed class SearchAuditRecordsValidator : AbstractValidator<SearchAuditRecords>
{
    public SearchAuditRecordsValidator()
    {
        RuleFor(q => q.Criteria).NotNull().SetValidator(new AuditRecordCriteriaValidator());
        RuleFor(q => q.PageNumber).ValidPageNumber();
        RuleFor(q => q.PageSize).ValidPageSize();
    }
}

public sealed class ExportAuditRecordsValidator : AbstractValidator<ExportAuditRecords>
{
    public ExportAuditRecordsValidator()
    {
        RuleFor(q => q.Criteria).NotNull().SetValidator(new AuditRecordCriteriaValidator());
    }
}

public sealed class AuditRecordCriteriaValidator : AbstractValidator<AuditRecordCriteria>
{
    public AuditRecordCriteriaValidator()
    {
        RuleFor(q => q.Search).ValidSearchText();
        RuleFor(q => q.SortBy).ValidSortBy(AuditRecordSortFields.All);
        RuleFor(q => q.SortDirection).ValidSortDirection();
        RuleFor(q => q.From).NotEmpty().WithMessage("'from' is required.");
        RuleFor(q => q.To).NotEmpty().WithMessage("'to' is required.")
            .GreaterThan(q => q.From).WithMessage("'to' must be after 'from'.");
        RuleFor(q => q).Must(q => q.To - q.From <= AuditQueryLimits.MaxSearchRange)
            .WithName("to").WithMessage("The range between 'from' and 'to' may not exceed 93 days.");
        RuleFor(q => q.Category).Must(c => c is null || AuditRecord.Categories.Contains(c))
            .WithMessage("Unknown category.");
        RuleFor(q => q.Outcome).Must(o => o is null || AuditRecord.Outcomes.Contains(o))
            .WithMessage("Unknown outcome.");
        RuleFor(q => q.UserId).MaximumLength(AuditRecord.UserIdMaxLength);
        RuleFor(q => q.Action).MaximumLength(AuditRecord.ActionMaxLength);
        RuleFor(q => q.EntityType).MaximumLength(AuditRecord.EntityTypeMaxLength);
        RuleFor(q => q.EntityId).MaximumLength(AuditRecord.EntityIdMaxLength);
        RuleFor(q => q.CorrelationId).MaximumLength(AuditRecord.CorrelationIdMaxLength);
    }
}

public sealed class GetAuditRecordValidator : AbstractValidator<GetAuditRecord>
{
    public GetAuditRecordValidator()
    {
        RuleFor(q => q.Id).NotEmpty();
    }
}

/// <summary>
/// Search handler. Only records visible to the caller are searched (active organisation; without organisation for a
/// System Administrator, S5-Q1). The query itself is audited (<c>audit.records.queried</c>, filters in metadata).
/// </summary>
public static class SearchAuditRecordsHandler
{
    public static async Task<PagedResult<AuditRecordSummaryDto>> Handle(
        SearchAuditRecords query,
        IAuditRecordStore store,
        IAuditPublisher audit,
        IUnitOfWork unitOfWork,
        IDataScope dataScope,
        CancellationToken cancellationToken)
    {
        var criteria = query.Criteria;
        var page = await store.SearchAsync(criteria.ToFilter(), criteria.ToSort(), AuditVisibility.From(dataScope.Current), query.PageNumber, query.PageSize, cancellationToken);

        var metadata = criteria.ToMetadata();
        metadata["pageNumber"] = query.PageNumber;
        metadata["pageSize"] = query.PageSize;
        metadata["totalCount"] = page.TotalCount;
        await audit.RecordAsync(
            new AuditEntry
            {
                Category = AuditCategories.Security,
                Action = "audit.records.queried",
                Summary = $"Audit trail searched ({page.TotalCount} matching records).",
                EntityType = "AuditRecord",
                Metadata = metadata,
            },
            cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return page;
    }
}

/// <summary>
/// Export handler (DT-2/DT-3): the same visibility rules as the search; the export is audited
/// (<c>audit.records.exported</c>, filters and row count in metadata).
/// </summary>
public static class ExportAuditRecordsHandler
{
    public static async Task<ExportResult<AuditRecordSummaryDto>> Handle(
        ExportAuditRecords query,
        IAuditRecordStore store,
        IAuditPublisher audit,
        IUnitOfWork unitOfWork,
        IDataScope dataScope,
        IOptions<ExportOptions> options,
        CancellationToken cancellationToken)
    {
        var maxRows = options.Value.MaxRows;
        var criteria = query.Criteria;
        var page = await store.SearchAsync(criteria.ToFilter(), criteria.ToSort(), AuditVisibility.From(dataScope.Current), PagingLimits.MinPageNumber, maxRows, cancellationToken);
        var result = ExportResult<AuditRecordSummaryDto>.FromPage(page, maxRows);
        await audit.RecordAsync(ListExportAudit.Entry(AuditCategories.Security, "audit.records.exported", "AuditRecord", result, criteria.ToMetadata()), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return result;
    }
}

/// <summary>Detail handler. Viewing a record is audited (<c>audit.records.queried</c>, record id in metadata).</summary>
public static class GetAuditRecordHandler
{
    public static async Task<AuditRecordDto> Handle(
        GetAuditRecord query,
        IAuditRecordStore store,
        IUserDirectory directory,
        IAuditPublisher audit,
        IUnitOfWork unitOfWork,
        IDataScope dataScope,
        CancellationToken cancellationToken)
    {
        var record = await store.GetAsync(query.Id, AuditVisibility.From(dataScope.Current), cancellationToken)
            ?? throw new NotFoundException("Audit record", query.Id);
        var user = record.UserId is null ? null : await directory.FindAsync(record.UserId, cancellationToken);

        await audit.RecordAsync(
            new AuditEntry
            {
                Category = AuditCategories.Security,
                Action = "audit.records.queried",
                Summary = $"Audit record {record.SequenceNumber} viewed.",
                EntityType = "AuditRecord",
                EntityId = record.Id.ToString(),
                Metadata = new Dictionary<string, object?> { ["recordId"] = record.Id },
            },
            cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return AuditRecordDto.From(record, user);
    }
}
