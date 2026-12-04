using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Nexora.Audit.Application.Users;
using Wolverine;

namespace Nexora.Audit.Infrastructure.Startup;

/// <summary>
/// After start-up, asks User Administration for every user when the user directory is empty (next_step.md R3). The
/// request travels through the outbox, so it is delivered even if User Administration starts later.
/// </summary>
public sealed partial class UserDirectoryStartupService(
    IServiceScopeFactory scopeFactory,
    IHostApplicationLifetime lifetime,
    ILogger<UserDirectoryStartupService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var onStarted = lifetime.ApplicationStarted.Register(() => started.TrySetResult());
        using var onStopping = stoppingToken.Register(() => started.TrySetCanceled(stoppingToken));
        try
        {
            await started.Task;
            await using var scope = scopeFactory.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<IMessageBus>().InvokeAsync<bool>(new RequestUserDirectoryResync(), stoppingToken);
        }
        catch (OperationCanceledException)
        {
            // Host shutdown.
        }
        catch (Exception ex)
        {
            LogFailed(logger, ex);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not check or request the user directory resync; names may show as ids until the next start.")]
    private static partial void LogFailed(ILogger logger, Exception exception);
}
