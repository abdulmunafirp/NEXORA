using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MimeKit;
using Nexora.Notification.Application;
using Nexora.Notification.Domain;
using Nexora.Notification.Infrastructure.Persistence;

namespace Nexora.Notification.Infrastructure.Email;

/// <summary>Sends one email message (Notifications.md §1.6).</summary>
public interface IEmailTransport
{
    Task SendAsync(EmailMessage message, CancellationToken cancellationToken);
}

/// <summary>The MIME message of an email row: plain + HTML alternative, <c>Message-Id</c> from the row id.</summary>
internal static class MimeMessages
{
    public static MimeMessage Build(EmailMessage message, EmailOptions options)
    {
        var mime = new MimeMessage { Subject = message.Subject, MessageId = $"{message.Id:N}@nexora.notification" };
        mime.From.Add(new MailboxAddress(options.SenderName, options.SenderAddress));
        mime.To.Add(MailboxAddress.Parse(message.ToAddress));
        mime.Body = new BodyBuilder { TextBody = message.BodyText, HtmlBody = message.BodyHtml }.ToMessageBody();
        return mime;
    }
}

/// <summary>SMTP through MailKit (host, port, security, sender from configuration; the password from the secret store).</summary>
internal sealed class SmtpEmailTransport(IOptions<NotificationOptions> options) : IEmailTransport
{
    public async Task SendAsync(EmailMessage message, CancellationToken cancellationToken)
    {
        var email = options.Value.Email;
        using var client = new SmtpClient { Timeout = email.TimeoutSeconds * 1000 };
        await client.ConnectAsync(email.Host, email.Port, Enum.Parse<SecureSocketOptions>(email.Security, ignoreCase: true), cancellationToken);
        if (!string.IsNullOrEmpty(email.UserName))
        {
            await client.AuthenticateAsync(email.UserName, email.Password, cancellationToken);
        }

        await client.SendAsync(MimeMessages.Build(message, email), cancellationToken);
        await client.DisconnectAsync(true, cancellationToken);
    }
}

/// <summary>Development only (P3-Q12): writes <c>{id}.eml</c> to the pickup folder instead of sending (written to a temporary name, then renamed).</summary>
internal sealed class PickupEmailTransport(IOptions<NotificationOptions> options) : IEmailTransport
{
    public async Task SendAsync(EmailMessage message, CancellationToken cancellationToken)
    {
        var email = options.Value.Email;
        // Environment variables (e.g. %LOCALAPPDATA%) are expanded so the folder stays outside the repository.
        var folder = Environment.ExpandEnvironmentVariables(email.PickupDirectory);
        System.IO.Directory.CreateDirectory(folder);
        var target = Path.Combine(folder, $"{message.Id:N}.eml");
        var temporary = target + ".tmp";
        await MimeMessages.Build(message, email).WriteToAsync(temporary, cancellationToken);
        File.Move(temporary, target, overwrite: true);
    }
}

/// <summary>
/// Sends due queued emails (N8): claims a batch with <c>FOR UPDATE SKIP LOCKED</c> (several instances never send the same
/// message), marks each Sent, or schedules the next attempt with <c>Notification:Email:RetryDelaysSeconds</c>; after the
/// last attempt the message is Failed with the transport's error text (never credentials).
/// </summary>
internal sealed partial class EmailDispatchWorker(IServiceScopeFactory scopes, IOptions<NotificationOptions> options, TimeProvider time, ILogger<EmailDispatchWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            var sent = 0;
            try
            {
                sent = await DispatchBatchAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogBatchFailed(logger, ex);
            }

            if (sent < options.Value.Email.BatchSize)
            {
                await Task.Delay(TimeSpan.FromSeconds(options.Value.Email.PollSeconds), time, stoppingToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            }
        }
    }

    private async Task<int> DispatchBatchAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<NotificationDbContext>();
        var transport = scope.ServiceProvider.GetRequiredService<IEmailTransport>();
        var email = options.Value.Email;
        var now = time.GetUtcNow();
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var due = await context.EmailMessages
            .FromSqlInterpolated($"SELECT * FROM notification.email_messages WHERE status = 'Queued' AND next_attempt_at <= {now} ORDER BY next_attempt_at LIMIT {email.BatchSize} FOR UPDATE SKIP LOCKED")
            .ToListAsync(cancellationToken);
        var codes = due.Select(m => m.TypeCode).Distinct().ToList();
        var redacted = (await context.NotificationTypes.Where(t => t.RedactAfterSend && codes.Contains(t.Code)).Select(t => t.Code).ToListAsync(cancellationToken)).ToHashSet();
        foreach (var message in due)
        {
            try
            {
                await transport.SendAsync(message, cancellationToken);
                message.MarkSent(time.GetUtcNow());
                LogSent(logger, message.Id, message.TypeCode, message.ToMasked);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                var attempt = message.Attempts;
                TimeSpan? delay = attempt < email.RetryDelaysSeconds.Length ? TimeSpan.FromSeconds(email.RetryDelaysSeconds[attempt]) : null;
                message.MarkAttemptFailed($"{ex.GetType().Name}: {ex.Message}", delay, time.GetUtcNow());
                LogAttemptFailed(logger, message.Id, message.ToMasked, attempt + 1, message.Status, ex.GetType().Name);
            }

            // C8 (E-C8-2): a security email's body (reset link) is not kept once it left or finally failed.
            if (redacted.Contains(message.TypeCode) && message.Status != EmailStatuses.Queued)
            {
                message.Redact();
            }
        }

        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return due.Count;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Email {MessageId} ({TypeCode}) sent to {Recipient}.")]
    private static partial void LogSent(ILogger logger, Guid messageId, string typeCode, string recipient);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Email {MessageId} to {Recipient}: attempt {Attempt} failed ({Error}); status {Status}.")]
    private static partial void LogAttemptFailed(ILogger logger, Guid messageId, string recipient, int attempt, string status, string error);

    [LoggerMessage(Level = LogLevel.Error, Message = "The email dispatch batch failed; retried at the next poll.")]
    private static partial void LogBatchFailed(ILogger logger, Exception exception);
}

/// <summary>N10: runs the contacts load at the first start and whenever a consumer requested a re-read.</summary>
internal sealed partial class ContactSyncWorker(IServiceScopeFactory scopes, IOptions<NotificationOptions> options, TimeProvider time, ILogger<ContactSyncWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<ContactSynchronizer>().RunIfDueAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogFailed(logger, ex.GetType().Name, ex.Message);
            }

            await Task.Delay(TimeSpan.FromSeconds(options.Value.ContactSyncPollSeconds), time, stoppingToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Contacts load failed ({Error}: {Message}); retried at the next poll.")]
    private static partial void LogFailed(ILogger logger, string error, string message);
}
