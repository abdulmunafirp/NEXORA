using Microsoft.Extensions.Logging;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.Contracts.IntegrationEvents.Users;

namespace Nexora.UserAdmin.Application.Users;

/// <summary>
/// Answers <see cref="UserDirectoryResyncRequestedV1"/> (next_step.md R3): publishes every user's id, username and
/// display name in batches through the outbox, so a service that keeps a copy of user names (the Audit service) can
/// fill it. Repeated requests only republish the same data; consumers upsert.
/// </summary>
public sealed partial class UserDirectoryResyncRequestedHandler(
    IUserRepository users,
    IIntegrationEventPublisher publisher,
    IUnitOfWork unitOfWork,
    ILogger<UserDirectoryResyncRequestedHandler> logger)
{
    public const int BatchSize = 500;

    public async Task Handle(UserDirectoryResyncRequestedV1 request, CancellationToken cancellationToken)
    {
        var batch = 0;
        var sent = 0;
        while (true)
        {
            var page = await users.ListDirectoryAsync(batch * BatchSize, BatchSize, cancellationToken);
            batch++;
            var isLast = page.Count < BatchSize;
            var entries = page.Select(u => new UserDirectoryEntry(u.Id, u.Username, u.DisplayName)).ToList();
            await publisher.PublishAsync(new UserDirectoryEntriesV1(entries, batch, isLast) { CorrelationId = request.CorrelationId });
            sent += entries.Count;
            if (isLast) break;
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);
        LogAnswered(logger, sent, batch, request.RequestingService);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "User directory sent: {Users} users in {Batches} batch(es) for {Service}.")]
    private static partial void LogAnswered(ILogger logger, int users, int batches, string service);
}
