using Grpc.Core;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.Contracts.Protos.UserAdmin.V1;
using Nexora.Identity.Application;
using Nexora.Identity.Domain.Users;
using Nexora.Identity.Infrastructure.Persistence;
using Nexora.Identity.Infrastructure.Security;

namespace Nexora.Identity.Infrastructure.Directory;

/// <summary>
/// Phase 3 C8 (R4, E-C8-3): contacts from User Administration <c>UserDirectory.ListContacts</c>, called with a token
/// Identity issues to its own client <c>nexora-identity</c> in-process. Any failure to answer is transient.
/// </summary>
public sealed class GrpcDirectoryContactSource(UserDirectory.UserDirectoryClient client, ServiceTokenIssuer issuer, IOptions<PasswordResetOptions> options) : IDirectoryContactSource
{
    private const int CallTimeoutSeconds = 10;

    public async Task<(IReadOnlyList<DirectoryContact> Contacts, bool IsLast)> ListAsync(Guid? afterUserId, int limit, CancellationToken cancellationToken)
    {
        var headers = new Metadata { { "Authorization", $"Bearer {issuer.IssueInternal(options.Value.DirectoryClientId)}" } };
        try
        {
            var reply = await client.ListContactsAsync(new ListContactsRequest { AfterUserId = afterUserId?.ToString() ?? string.Empty, Limit = limit }, headers,
                DateTime.UtcNow.AddSeconds(CallTimeoutSeconds), cancellationToken);
            return (reply.Contacts.Select(c => new DirectoryContact(Guid.Parse(c.UserId), c.Email)).ToList(), reply.IsLast);
        }
        catch (RpcException ex)
        {
            throw new DependencyUnavailableException($"User Administration did not answer ListContacts ({ex.StatusCode}).", ex);
        }
    }
}

/// <summary>
/// Fills the email of users provisioned before C8 (or whose address is still missing) once at start-up; retried while
/// User Administration cannot answer. Only empty addresses are set – the user events stay the source afterwards.
/// </summary>
internal sealed partial class ContactBackfillWorker(IServiceScopeFactory scopes, IOptions<PasswordResetOptions> options, TimeProvider time, ILogger<ContactBackfillWorker> logger) : BackgroundService
{
    private const int PageSize = 500;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (await RunAsync(stoppingToken))
                {
                    return;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogFailed(logger, ex.GetType().Name, ex.Message);
            }

            await Task.Delay(TimeSpan.FromSeconds(options.Value.BackfillRetrySeconds), time, stoppingToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    /// <summary>True when no user lacks an email any more (or nothing more can be filled).</summary>
    private async Task<bool> RunAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        if (!await context.Users.AnyAsync(u => u.Email == null, cancellationToken))
        {
            return true;
        }

        var source = scope.ServiceProvider.GetRequiredService<IDirectoryContactSource>();
        var filled = 0;
        Guid? after = null;
        while (true)
        {
            var (contacts, isLast) = await source.ListAsync(after, PageSize, cancellationToken);
            var ids = contacts.Select(c => c.UserId).ToList();
            var missing = await context.Users.Where(u => ids.Contains(u.Id) && u.Email == null).ToListAsync(cancellationToken);
            foreach (var user in missing)
            {
                user.SetEmail(contacts.First(c => c.UserId == user.Id).Email);
                filled += user.Email is null ? 0 : 1;
            }

            await context.SaveChangesAsync(cancellationToken);
            if (isLast || contacts.Count == 0)
            {
                break;
            }

            after = contacts[^1].UserId;
        }

        LogFilled(logger, filled);
        return true;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Email backfill from User Administration: {Count} address(es) filled.")]
    private static partial void LogFilled(ILogger logger, int count);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Email backfill failed ({Error}: {Message}); retried later.")]
    private static partial void LogFailed(ILogger logger, string error, string message);
}
