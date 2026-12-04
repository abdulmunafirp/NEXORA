using System.Globalization;
using System.Text.Json;
using Grpc.Core;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.Contracts.Protos.UserAdmin.V1;
using Nexora.Notification.Application;
using DirectoryContactPage = Nexora.Notification.Application.DirectoryContactPage;

namespace Nexora.Notification.Infrastructure.Directory;

/// <summary>
/// User Administration <c>UserDirectory</c> with the Notification service's own token (client <c>nexora-notification</c>,
/// permission <c>admin.directory.resolve</c>). Any failure to answer is transient: the message or the contacts load is retried.
/// A singleton (the Engine's AccountingEventConsumer pattern): Wolverine's generated handler code injects singletons as they are,
/// while the factory-registered gRPC client and the token provider are resolved in a scope of their own for each call.
/// </summary>
public sealed class GrpcUserDirectory(IServiceScopeFactory scopes, IOptions<NotificationOptions> options) : IUserDirectory
{
    public async Task<IReadOnlyList<Guid>> RoleHoldersAsync(Guid organizationId, Guid roleId, CancellationToken cancellationToken)
    {
        var request = new ListRoleHoldersRequest { OrganizationId = organizationId.ToString(), RoleId = roleId.ToString() };
        var reply = await CallAsync("role holders", (c, h, d) => c.ListRoleHoldersAsync(request, h, d, cancellationToken).ResponseAsync, cancellationToken);
        return reply.UserIds.Select(Guid.Parse).ToList();
    }

    public async Task<IReadOnlyList<Guid>> PermissionHoldersAsync(Guid organizationId, string permissionKey, CancellationToken cancellationToken)
    {
        var request = new ListUsersWithPermissionRequest { OrganizationId = organizationId.ToString(), PermissionKey = permissionKey };
        var reply = await CallAsync("permission holders", (c, h, d) => c.ListUsersWithPermissionAsync(request, h, d, cancellationToken).ResponseAsync, cancellationToken);
        return reply.UserIds.Select(Guid.Parse).ToList();
    }

    public async Task<DirectoryContactPage> ContactsAsync(Guid? afterUserId, int limit, CancellationToken cancellationToken)
    {
        var request = new ListContactsRequest { AfterUserId = afterUserId?.ToString() ?? string.Empty, Limit = limit };
        var reply = await CallAsync("contacts", (c, h, d) => c.ListContactsAsync(request, h, d, cancellationToken).ResponseAsync, cancellationToken);
        return new DirectoryContactPage(
            reply.Contacts.Select(c => new DirectoryContact(Guid.Parse(c.UserId), c.Username, c.DisplayName, c.Email, c.Active, c.OrganizationIds.Select(Guid.Parse).ToList())).ToList(),
            reply.IsLast);
    }

    private async Task<TReply> CallAsync<TReply>(string what, Func<UserDirectory.UserDirectoryClient, Metadata, DateTime, Task<TReply>> call, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var token = await scope.ServiceProvider.GetRequiredService<IServiceTokenProvider>().GetTokenAsync(cancellationToken);
        try
        {
            return await call(scope.ServiceProvider.GetRequiredService<UserDirectory.UserDirectoryClient>(), new Metadata { { "Authorization", $"Bearer {token}" } }, DateTime.UtcNow.AddSeconds(options.Value.CallTimeoutSeconds));
        }
        catch (RpcException ex)
        {
            throw new DependencyUnavailableException($"User Administration did not answer the {what} request ({ex.StatusCode}); the notification is retried.", ex);
        }
    }
}

/// <summary>
/// The service's business settings (organisation → global → default). When Configuration and its cache cannot answer, the
/// platform provider reports the outage and the message is retried – settings are never guessed; a company-less request
/// and an unparsable value use the catalogue default.
/// </summary>
/// <remarks>A singleton: the scoped settings provider (factory-built gRPC client) is resolved in a scope of its own per read.</remarks>
public sealed partial class NotificationSettings(IServiceScopeFactory scopes, ILogger<NotificationSettings> logger) : INotificationSettings
{
    public async Task<bool> EmailEnabledAsync(Guid? organizationId, CancellationToken cancellationToken)
    {
        var value = await ReadAsync(organizationId, NotificationSettingCatalog.EmailEnabledKey, cancellationToken);
        return value is not { } json || !bool.TryParse(json.Trim('"'), out var enabled) || enabled;
    }

    public async Task<int> PollSecondsAsync(Guid? organizationId, CancellationToken cancellationToken)
    {
        var value = await ReadAsync(organizationId, NotificationSettingCatalog.PollSecondsKey, cancellationToken);
        return value is { } json && int.TryParse(json.Trim('"'), NumberStyles.Integer, CultureInfo.InvariantCulture, out var seconds) && seconds is >= 15 and <= 600
            ? seconds
            : NotificationSettingCatalog.DefaultPollSeconds;
    }

    private async Task<string?> ReadAsync(Guid? organizationId, string key, CancellationToken cancellationToken)
    {
        if (organizationId is not { } company)
        {
            return null;
        }

        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var values = await scope.ServiceProvider.GetRequiredService<ISettingsProvider>().GetAsync(company, [key], cancellationToken);
            return values.TryGetValue(key, out var value) ? value.ValueJson : null;
        }
        catch (Exception ex) when (ex is DependencyUnavailableException or RpcException or TimeoutException)
        {
            LogDefault(logger, key, ex.GetType().Name);
            return null;
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Setting {Key} could not be read ({Error}); the catalogue default is used.")]
    private static partial void LogDefault(ILogger logger, string key, string error);
}

/// <summary>The catalogue seed file (<c>Catalog/notification-types.json</c>): types with their standard templates, transaction types.</summary>
public sealed class CatalogFile
{
    public List<CatalogType> Types { get; set; } = [];

    public Dictionary<string, CatalogTransactionType> TransactionTypes { get; set; } = [];

    public static CatalogFile Load(string path) =>
        JsonSerializer.Deserialize<CatalogFile>(File.ReadAllText(path), new JsonSerializerOptions { PropertyNameCaseInsensitive = true, ReadCommentHandling = JsonCommentHandling.Skip })
        ?? throw new InvalidOperationException($"The notification catalogue '{path}' is empty.");
}

public sealed class CatalogType
{
    public string Code { get; set; } = string.Empty;

    public string Category { get; set; } = string.Empty;

    public string Title { get; set; } = string.Empty;

    public List<string> Channels { get; set; } = [];

    public bool Mandatory { get; set; }

    public List<string> Placeholders { get; set; } = [];

    public string? DefaultLink { get; set; }

    public Dictionary<string, string> SampleModel { get; set; } = [];

    public Dictionary<string, CatalogTemplate> Templates { get; set; } = [];

    /// <summary>Phase 3 C8 (E-C8-2): redact the stored email body after sending.</summary>
    public bool RedactAfterSend { get; set; }
}

public sealed class CatalogTemplate
{
    public string? Subject { get; set; }

    public string? Title { get; set; }

    public string BodyText { get; set; } = string.Empty;

    public string? BodyHtml { get; set; }
}

public sealed class CatalogTransactionType
{
    public string Name { get; set; } = string.Empty;

    public string? Link { get; set; }
}

/// <summary>Display names and links of approval transaction types from the catalogue file (read once).</summary>
public sealed class FileTransactionTypeCatalog(CatalogLocation location) : ITransactionTypeCatalog
{
    private readonly Lazy<IReadOnlyDictionary<string, CatalogTransactionType>> types = new(() => CatalogFile.Load(location.Path).TransactionTypes);

    public (string Name, string? Link) Describe(string transactionType) =>
        types.Value.TryGetValue(transactionType, out var type) ? (type.Name, type.Link) : (transactionType, null);
}

/// <summary>Absolute path of the catalogue file (content root + <c>Notification:CatalogDirectory</c>).</summary>
public sealed record CatalogLocation(string Path)
{
    public const string FileName = "notification-types.json";
}
