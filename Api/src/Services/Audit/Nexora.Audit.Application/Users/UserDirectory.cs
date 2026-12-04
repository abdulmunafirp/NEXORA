using Microsoft.Extensions.Logging;
using Nexora.Audit.Domain.AuditRecords;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.Contracts.IntegrationEvents.Users;

namespace Nexora.Audit.Application.Users;

/// <summary>The Audit service's copy of user names (next_step.md R3).</summary>
public interface IUserDirectory
{
    /// <summary>
    /// Inserts or updates one user. <paramref name="username"/> null keeps the stored username (it never changes) and
    /// skips users that are not known yet. Data older than the stored <c>updated_at</c> is ignored.
    /// </summary>
    Task UpsertAsync(Guid userId, string? username, string displayName, DateTimeOffset occurredAt, CancellationToken cancellationToken);

    Task<bool> IsEmptyAsync(CancellationToken cancellationToken);

    /// <summary>Username and display name of one user id, or null.</summary>
    Task<(string Username, string DisplayName)?> FindAsync(string userId, CancellationToken cancellationToken);
}

/// <summary>Keeps the directory current from user events and resync batches. Every write is an idempotent upsert.</summary>
public sealed class UserDirectoryHandler(IUserDirectory directory)
{
    public Task Handle(UserCreatedV1 created, CancellationToken cancellationToken) =>
        directory.UpsertAsync(created.TargetUserId, created.Username, created.DisplayName, created.OccurredAt, cancellationToken);

    public Task Handle(UserUpdatedV1 updated, CancellationToken cancellationToken) =>
        directory.UpsertAsync(updated.TargetUserId, null, updated.DisplayName, updated.OccurredAt, cancellationToken);

    public async Task Handle(UserDirectoryEntriesV1 batch, CancellationToken cancellationToken)
    {
        foreach (var entry in batch.Entries)
        {
            await directory.UpsertAsync(entry.UserId, entry.Username, entry.DisplayName, batch.OccurredAt, cancellationToken);
        }
    }
}

/// <summary>Asks User Administration for every user when the directory is empty (first start, or after a reset).</summary>
public sealed record RequestUserDirectoryResync;

public static partial class RequestUserDirectoryResyncHandler
{
    public const string ServiceName = "nexora-audit";

    /// <returns>Whether a resync was requested.</returns>
    public static async Task<bool> Handle(
        RequestUserDirectoryResync command,
        IUserDirectory directory,
        IIntegrationEventPublisher publisher,
        IUnitOfWork unitOfWork,
        ILogger<UserDirectoryHandler> logger,
        CancellationToken cancellationToken)
    {
        if (!await directory.IsEmptyAsync(cancellationToken))
        {
            return false;
        }

        await publisher.PublishAsync(new UserDirectoryResyncRequestedV1(ServiceName));
        await unitOfWork.SaveChangesAsync(cancellationToken);
        LogRequested(logger);
        return true;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "User directory is empty; resync requested from User Administration.")]
    private static partial void LogRequested(ILogger logger);
}
