using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Nexora.Identity.Application;
using Nexora.Identity.Infrastructure.Persistence;

namespace Nexora.Identity.Infrastructure.Maintenance;

/// <summary>
/// Daily cleanup (IdentityAndAuthentication.md §1.4, §1.5): deletes sessions (and, by cascade, their refresh tokens)
/// that ended more than <c>Identity:EndedSessionRetentionDays</c> ago, and login history older than
/// <c>Identity:LoginHistoryRetentionDays</c>. Audit records keep the security history. Several replicas may run it;
/// the deletes are idempotent.
/// </summary>
public sealed partial class IdentityCleanupService(
    IServiceScopeFactory scopeFactory,
    IOptions<IdentityOptions> options,
    IOptions<PasswordResetOptions> resetOptions,
    TimeProvider timeProvider,
    ILogger<IdentityCleanupService> logger) : BackgroundService
{
    private static readonly TimeSpan StartupDelay = TimeSpan.FromMinutes(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var settings = options.Value;
        var interval = TimeSpan.FromHours(Math.Max(1, settings.CleanupIntervalHours));
        try
        {
            await Task.Delay(StartupDelay, timeProvider, stoppingToken);
            while (!stoppingToken.IsCancellationRequested)
            {
                await RunOnceAsync(settings, stoppingToken);
                await Task.Delay(interval, timeProvider, stoppingToken);
            }
        }
        catch (OperationCanceledException)
        {
            // Host shutdown.
        }
    }

    private async Task RunOnceAsync(IdentityOptions settings, CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var context = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
            var now = timeProvider.GetUtcNow();
            var sessionCutoff = now.AddDays(-settings.EndedSessionRetentionDays);
            var historyCutoff = now.AddDays(-settings.LoginHistoryRetentionDays);

            var sessions = await context.Sessions
                .Where(s => (s.RevokedAt != null && s.RevokedAt < sessionCutoff)
                    || (s.RevokedAt == null && (s.AbsoluteExpiresAt < sessionCutoff || s.IdleExpiresAt < sessionCutoff)))
                .ExecuteDeleteAsync(cancellationToken);
            var attempts = await context.LoginAttempts.Where(a => a.OccurredAt < historyCutoff).ExecuteDeleteAsync(cancellationToken);

            // Phase 3 C8: reset links that ended (used, replaced or expired) more than TokenRetentionDays ago.
            var tokenCutoff = now.AddDays(-resetOptions.Value.TokenRetentionDays);
            await context.PasswordResetTokens.Where(r => r.ExpiresAt < tokenCutoff).ExecuteDeleteAsync(cancellationToken);
            LogCleanup(logger, sessions, attempts);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogCleanupFailed(logger, ex);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Identity cleanup removed {Sessions} ended session(s) and {Attempts} old login-history row(s).")]
    private static partial void LogCleanup(ILogger logger, int sessions, int attempts);

    [LoggerMessage(Level = LogLevel.Error, Message = "Identity cleanup failed; it runs again at the next interval.")]
    private static partial void LogCleanupFailed(ILogger logger, Exception exception);
}
