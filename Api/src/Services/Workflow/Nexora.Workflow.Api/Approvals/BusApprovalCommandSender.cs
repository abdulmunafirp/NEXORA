using Microsoft.EntityFrameworkCore;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.Workflow.Application.Approvals;
using Wolverine;

namespace Nexora.Workflow.Api.Approvals;

/// <summary>
/// <see cref="IApprovalCommandSender"/> over Wolverine: every call runs the single-approval handler with its own DbContext,
/// transaction, audit record and outbox message. A lost row-version race becomes the same 409 a single approval answers.
/// </summary>
public sealed class BusApprovalCommandSender(IMessageBus bus) : IApprovalCommandSender
{
    public async Task<ApprovalInstanceDto> ApproveAsync(ApproveInstance command, CancellationToken cancellationToken)
    {
        try
        {
            return await bus.InvokeAsync<ApprovalInstanceDto>(command, cancellationToken);
        }
        catch (DbUpdateConcurrencyException ex)
        {
            throw new ConflictException("concurrency_conflict", "The approval was decided or changed by someone else. Reload it and try again.", ex);
        }
    }
}
