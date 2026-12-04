using FluentValidation;
using FluentValidation.Results;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.BuildingBlocks.Domain;
using Nexora.Workflow.Domain.Approvals;

namespace Nexora.Workflow.Application.Approvals;

/// <summary>One approval of a bulk request with the row version the caller saw.</summary>
public sealed record BulkApprovalItem(Guid InstanceId, uint RowVersion);

/// <summary>Approve several pending approvals at once (next_step 2026-11-24): one optional comment for all of them.</summary>
public sealed record BulkApproveInstances(IReadOnlyList<BulkApprovalItem>? Items, string? Comment);

/// <summary>The outcome of one item: approved (with the new status) or failed with the same code a single approval returns.</summary>
public sealed record BulkApprovalOutcomeDto(Guid InstanceId, bool Approved, string? Status, string? Code, string? Message);

public sealed record BulkApprovalResultDto(int Requested, int ApprovedCount, int FailedCount, IReadOnlyList<BulkApprovalOutcomeDto> Items);

/// <summary>
/// Runs one single-approval use case (<see cref="ApproveInstance"/>) as its own unit of work: same checks, audit record
/// and outbox message as the single Approve, committed or rolled back on its own. Implemented over the message bus.
/// </summary>
public interface IApprovalCommandSender
{
    Task<ApprovalInstanceDto> ApproveAsync(ApproveInstance command, CancellationToken cancellationToken);
}

/// <summary>
/// Bulk approval: validates the request, then approves the items one by one, each in its own transaction, so one failure
/// never undoes or blocks the others. Every item passes exactly the single-approval rules (permission, approver role or
/// System Administrator, segregation of duties, row version – no double approval).
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed partial class BulkApprovalCoordinator(IApprovalCommandSender sender, IOptions<WorkflowOptions> options, ILogger<BulkApprovalCoordinator> logger)
{
    private const string FailedCode = "workflow.approval_failed";

    public async Task<BulkApprovalResultDto> RunAsync(BulkApproveInstances command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var items = Validate(command, Math.Clamp(options.Value.BulkApprovalMaxItems, 1, 500));
        var outcomes = new List<BulkApprovalOutcomeDto>(items.Count);
        foreach (var item in items)
        {
            outcomes.Add(await ApproveOneAsync(item, command.Comment, cancellationToken));
        }

        var approved = outcomes.Count(o => o.Approved);
        return new BulkApprovalResultDto(items.Count, approved, items.Count - approved, outcomes);
    }

    private async Task<BulkApprovalOutcomeDto> ApproveOneAsync(BulkApprovalItem item, string? comment, CancellationToken cancellationToken)
    {
        try
        {
            var result = await sender.ApproveAsync(new ApproveInstance(item.InstanceId, comment, item.RowVersion), cancellationToken);
            return new BulkApprovalOutcomeDto(item.InstanceId, true, result.Status, null, null);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            var (code, message) = Describe(ex);
            if (code == FailedCode)
            {
                LogUnexpected(logger, item.InstanceId, ex);
            }

            return new BulkApprovalOutcomeDto(item.InstanceId, false, null, code, message);
        }
    }

    private static List<BulkApprovalItem> Validate(BulkApproveInstances command, int max)
    {
        var items = command.Items ?? [];
        var failure = items.Count switch
        {
            0 => "Select at least one approval.",
            _ when items.Count > max => $"At most {max} approvals can be approved at once.",
            _ when items.Select(i => i.InstanceId).Distinct().Count() != items.Count => "Each approval may appear only once.",
            _ when items.Any(i => i.InstanceId == Guid.Empty) => "Every item needs an approval id.",
            _ when command.Comment is { Length: > ApprovalStep.CommentMaxLength } => $"The comment may have at most {ApprovalStep.CommentMaxLength} characters.",
            _ => null,
        };
        return failure is null ? items.ToList() : throw new ValidationException([new ValidationFailure("items", failure) { ErrorCode = WorkflowErrors.BulkInvalid }]);
    }

    /// <summary>The code and message a single approval would answer with (never internal details).</summary>
    private static (string Code, string Message) Describe(Exception ex) => ex switch
    {
        ForbiddenAccessException f => (f.Code, f.Message),
        ConflictException c => (c.Code, c.Message),
        NotFoundException => ("not_found", "The approval does not exist or is not visible to you."),
        DomainException d => (d.Code, d.Message),
        ValidationException v => (v.Errors.FirstOrDefault()?.ErrorCode ?? "validation_failed", v.Errors.FirstOrDefault()?.ErrorMessage ?? v.Message),
        DataScopeDeniedException => (DataScopeDeniedException.Code, "The approval is outside your data access scope."),
        DependencyUnavailableException or AuthorizationUnavailableException => (DependencyUnavailableException.Code, "A required service is temporarily unavailable. Please try again shortly."),
        _ => (FailedCode, "The approval could not be completed. Reload the list and try again."),
    };

    [LoggerMessage(Level = LogLevel.Error, Message = "Bulk approval of {InstanceId} failed unexpectedly.")]
    private static partial void LogUnexpected(ILogger logger, Guid instanceId, Exception exception);
}
