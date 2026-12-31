using System.Globalization;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using Grpc.Core;
using Grpc.Net.ClientFactory;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.Contracts.Protos.Accounts.V1;
using Nexora.Document.Application;
using Nexora.Document.Domain;
using Nexora.Document.Infrastructure.Persistence;

namespace Nexora.Document.Infrastructure.Storage;

/// <summary>
/// Files under <c>Documents:Storage:Root</c> as <c>yyyy/MM/{id:N}</c> – paths are built from ids only. Writes go to a
/// temporary file first and are moved into place; the SHA-256 is computed while streaming.
/// </summary>
public sealed class FileSystemFileStore(IOptions<DocumentOptions> options) : IFileStore
{
    private const int BufferSize = 81920;
    private const string ThumbnailSuffix = ".thumb";

    public string Root => Path.GetFullPath(Environment.ExpandEnvironmentVariables(options.Value.Storage.Root));

    public async Task<StoredFile> SaveAsync(Guid documentId, DateTimeOffset at, Stream content, long maxBytes, CancellationToken cancellationToken)
    {
        var key = string.Create(CultureInfo.InvariantCulture, $"{at:yyyy}/{at:MM}/{documentId:N}");
        var target = PathOf(key);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        var temporary = target + ".tmp";
        long size = 0;
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        try
        {
            await using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, BufferSize, useAsync: true))
            {
                var buffer = new byte[BufferSize];
                int read;
                while ((read = await content.ReadAsync(buffer, cancellationToken)) > 0)
                {
                    size += read;
                    if (size > maxBytes)
                    {
                        throw new FileTooLargeException();
                    }

                    hash.AppendData(buffer, 0, read);
                    await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                }
            }

            File.Move(temporary, target, overwrite: false);
        }
        catch
        {
            File.Delete(temporary);
            throw;
        }

        return new StoredFile(key, size, Convert.ToHexStringLower(hash.GetHashAndReset()));
    }

    public Task<Stream> OpenAsync(string key, CancellationToken cancellationToken) =>
        Task.FromResult<Stream>(new FileStream(PathOf(key), FileMode.Open, FileAccess.Read, FileShare.Read, BufferSize, useAsync: true));

    public Task DeleteAsync(string key, CancellationToken cancellationToken)
    {
        var path = PathOf(key);
        if (File.Exists(path))
        {
            File.Delete(path);
        }

        return Task.CompletedTask;
    }

    public async Task<string> SaveThumbnailAsync(string key, byte[] content, CancellationToken cancellationToken)
    {
        var thumbnailKey = key + ThumbnailSuffix;
        await File.WriteAllBytesAsync(PathOf(thumbnailKey), content, cancellationToken);
        return thumbnailKey;
    }

    /// <summary>Keys of stored files and thumbnails older than <paramref name="before"/> (orphan sweep).</summary>
    public IEnumerable<(string Key, Guid Id)> ListOlderThan(DateTime before)
    {
        if (!System.IO.Directory.Exists(Root))
        {
            yield break;
        }

        foreach (var file in System.IO.Directory.EnumerateFiles(Root, "*", SearchOption.AllDirectories))
        {
            if (File.GetLastWriteTimeUtc(file) >= before || !Guid.TryParseExact(DocumentName(file), "N", out var id))
            {
                continue;
            }

            yield return (Path.GetRelativePath(Root, file).Replace('\\', '/'), id);
        }
    }

    /// <summary>The document id a stored file or thumbnail is named after.</summary>
    private static string DocumentName(string file)
    {
        var name = Path.GetFileName(file);
        return name.EndsWith(ThumbnailSuffix, StringComparison.Ordinal) ? name[..^ThumbnailSuffix.Length] : name;
    }

    private string PathOf(string key)
    {
        var path = Path.GetFullPath(Path.Combine(Root, key));
        if (!path.StartsWith(Root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("A storage key resolved outside the storage root.");
        }

        return path;
    }
}

/// <summary>
/// Development only (P3-Q15, M4): every file is Clean except one containing the standard EICAR anti-virus test string,
/// which is reported Infected so the infected path can be tested. Refused outside Development at start-up.
/// </summary>
public sealed partial class DevelopmentFileScanner(ILogger<DevelopmentFileScanner> logger) : IFileScanner
{
    private static readonly byte[] Eicar = Encoding.ASCII.GetBytes("EICAR-STANDARD-ANTIVIRUS-TEST-FILE");

    public async Task<ScanVerdict> ScanAsync(Stream content, CancellationToken cancellationToken)
    {
        using var buffer = new MemoryStream();
        await content.CopyToAsync(buffer, cancellationToken);
        LogDevelopmentScan(logger);
        return buffer.GetBuffer().AsSpan(0, (int)buffer.Length).IndexOf(Eicar) >= 0 ? ScanVerdict.Infected : ScanVerdict.Clean;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Development scanner used: files are not checked for viruses (only the EICAR test string is detected).")]
    private static partial void LogDevelopmentScan(ILogger logger);
}

/// <summary>
/// ClamAV (clamd <c>INSTREAM</c> over TCP, M3): chunks of length-prefixed data, then <c>stream: OK</c> or
/// <c>… FOUND</c>. Not verified locally (Docker deferred); any other answer is a scan error.
/// </summary>
public sealed class ClamAvFileScanner(IOptions<DocumentOptions> options) : IFileScanner
{
    public async Task<ScanVerdict> ScanAsync(Stream content, CancellationToken cancellationToken)
    {
        var settings = options.Value.ClamAV;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(settings.TimeoutSeconds));
        using var client = new TcpClient();
        await client.ConnectAsync(settings.Host, settings.Port, timeout.Token);
        await using var network = client.GetStream();
        await network.WriteAsync("zINSTREAM\0"u8.ToArray(), timeout.Token);
        var buffer = new byte[64 * 1024];
        int read;
        while ((read = await content.ReadAsync(buffer, timeout.Token)) > 0)
        {
            var length = BitConverter.GetBytes(System.Net.IPAddress.HostToNetworkOrder(read));
            await network.WriteAsync(length, timeout.Token);
            await network.WriteAsync(buffer.AsMemory(0, read), timeout.Token);
        }

        await network.WriteAsync(new byte[4], timeout.Token);
        using var reader = new StreamReader(network, Encoding.ASCII);
        var reply = (await reader.ReadToEndAsync(timeout.Token)).TrimEnd('\0', '\n', '\r');
        return reply.EndsWith("OK", StringComparison.Ordinal) ? ScanVerdict.Clean
            : reply.EndsWith("FOUND", StringComparison.Ordinal) ? ScanVerdict.Infected
            : throw new IOException($"Unexpected clamd answer: {reply}");
    }
}

/// <summary>
/// <c>DocumentOwner.CheckAccess</c> of the service owning the owner type (picked by prefix, Y15) with the caller's bearer token
/// forwarded. An owner type without a configured prefix → 404 (as an unknown owner type always was). Unavailable → 503
/// <c>dependency_unavailable</c>, nothing changed.
/// </summary>
public sealed class GrpcDocumentOwner(GrpcClientFactory clients, IHttpContextAccessor http, IOptions<DocumentOptions> options) : IDocumentOwner
{
    public async Task<OwnerAccess> CheckAsync(string ownerType, Guid ownerId, string action, CancellationToken cancellationToken)
    {
        var request = new CheckAccessRequest { OwnerType = ownerType, OwnerId = ownerId.ToString(), Action = action };
        var reply = await CallAsync(ownerType, ownerId, (client, headers, deadline) => client.CheckAccessAsync(request, headers, deadline, cancellationToken));
        return new OwnerAccess(reply.Allowed, Empty(reply.Reason), Empty(reply.Message), Id(reply.OrganizationId), Id(reply.UnitId), Empty(reply.Status));
    }

    public async Task<IReadOnlyCollection<Guid>> FilterViewableAsync(string ownerType, IReadOnlyCollection<Guid> ownerIds, CancellationToken cancellationToken)
    {
        var request = new FilterViewableRequest { OwnerType = ownerType };
        request.OwnerIds.AddRange(ownerIds.Select(id => id.ToString()));
        var reply = await CallAsync(ownerType, ownerIds.First(), (client, headers, deadline) => client.FilterViewableAsync(request, headers, deadline, cancellationToken));
        return reply.ViewableIds.Select(Id).Where(ownerIds.Contains).ToHashSet();
    }

    private async Task<T> CallAsync<T>(string ownerType, Guid ownerId, Func<DocumentOwner.DocumentOwnerClient, Metadata, DateTime, AsyncUnaryCall<T>> call)
    {
        var prefix = options.Value.EffectiveOwnerServices().Keys.FirstOrDefault(p => ownerType.StartsWith(p, StringComparison.Ordinal))
            ?? throw new NotFoundException("Owner", ownerId);
        var client = clients.CreateClient<DocumentOwner.DocumentOwnerClient>(prefix);
        var authorization = http.HttpContext?.Request.Headers.Authorization.ToString();
        var headers = string.IsNullOrEmpty(authorization) ? new Metadata() : new Metadata { { "Authorization", authorization } };
        try
        {
            return await call(client, headers, DateTime.UtcNow.AddSeconds(options.Value.CallTimeoutSeconds));
        }
        catch (RpcException ex) when (ex.StatusCode is StatusCode.InvalidArgument)
        {
            throw new NotFoundException("Owner", ownerId);
        }
        catch (RpcException ex) when (ex.StatusCode is StatusCode.PermissionDenied or StatusCode.Unauthenticated)
        {
            throw new ForbiddenAccessException("The owning service refused the request.", "document.owner_denied");
        }
        catch (RpcException ex)
        {
            throw new DependencyUnavailableException($"The owning service did not answer the attachment check ({ex.StatusCode}).", ex);
        }
    }

    private static string? Empty(string value) => string.IsNullOrEmpty(value) ? null : value;

    private static Guid Id(string value) => Guid.TryParse(value, out var id) ? id : Guid.Empty;
}

/// <summary>Upload limits from the settings (user token), the catalogue defaults when a value is unusable.</summary>
public sealed class DocumentSettings(ISettingsProvider settings) : IDocumentSettings
{
    public async Task<UploadLimits> GetAsync(Guid organizationId, CancellationToken cancellationToken)
    {
        var values = await settings.GetAsync(organizationId, [DocumentCatalogs.MaxSizeKey, DocumentCatalogs.AllowedTypesKey], cancellationToken);
        var mb = values.TryGetValue(DocumentCatalogs.MaxSizeKey, out var size) && int.TryParse(size.ValueJson.Trim('"'), NumberStyles.Integer, CultureInfo.InvariantCulture, out var m) && m is >= 1 and <= 50 ? m : 10;
        var types = values.TryGetValue(DocumentCatalogs.AllowedTypesKey, out var allowed) ? allowed.ValueJson.Trim('"') : string.Join(',', DocumentCatalogs.SupportedExtensions);
        var list = types.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(t => t.ToLowerInvariant())
            .Where(t => DocumentCatalogs.SupportedExtensions.Contains(t)).Distinct().ToList();
        return new UploadLimits(mb * 1024L * 1024L, list);
    }
}

/// <summary>Scans pending documents one at a time (claimed with <c>SKIP LOCKED</c>, so several instances never scan the same file).</summary>
internal sealed partial class ScanWorker(IServiceScopeFactory scopes, IOptions<DocumentOptions> options, TimeProvider time, ILogger<ScanWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            var scanned = false;
            try
            {
                scanned = await ScanNextAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogFailed(logger, ex);
            }

            if (!scanned)
            {
                await Task.Delay(TimeSpan.FromSeconds(options.Value.ScanPollSeconds), time, stoppingToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            }
        }
    }

    private async Task<bool> ScanNextAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<DocumentDbContext>();
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var document = await context.Documents
            .FromSql($"SELECT * FROM document.documents WHERE scan_status = 'Pending' AND removed_at IS NULL ORDER BY uploaded_at LIMIT 1 FOR UPDATE SKIP LOCKED")
            .FirstOrDefaultAsync(cancellationToken);
        if (document is null)
        {
            return false;
        }

        await scope.ServiceProvider.GetRequiredService<ScanProcessor>().ScanAsync(document, cancellationToken);

        // Through the outbox unit of work: the infected notification and the audit record are sent with the change. It commits
        // the open transaction itself, so commit here only when it is still open (the C2 Reporting lesson).
        await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync(cancellationToken);
        if (context.Database.CurrentTransaction is not null)
        {
            await transaction.CommitAsync(cancellationToken);
        }
        return document.ScanStatus != ScanStatuses.Pending;
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "The document scan pass failed; retried at the next poll.")]
    private static partial void LogFailed(ILogger logger, Exception exception);
}

/// <summary>Deletes stored files without a live document (failed deletes, aborted uploads); files younger than an hour are kept.</summary>
internal sealed partial class OrphanSweepWorker(IServiceScopeFactory scopes, IOptions<DocumentOptions> options, TimeProvider time, ILogger<OrphanSweepWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            await Task.Delay(TimeSpan.FromMinutes(options.Value.OrphanSweepMinutes), time, stoppingToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            if (stoppingToken.IsCancellationRequested)
            {
                return;
            }

            try
            {
                await SweepAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogFailed(logger, ex.GetType().Name);
            }
        }
    }

    private async Task SweepAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var store = scope.ServiceProvider.GetRequiredService<FileSystemFileStore>();
        var context = scope.ServiceProvider.GetRequiredService<DocumentDbContext>();
        var candidates = store.ListOlderThan(time.GetUtcNow().UtcDateTime.AddHours(-1)).ToList();
        var ids = candidates.Select(c => c.Id).ToList();
        var live = (await context.Documents.Where(d => ids.Contains(d.Id) && d.RemovedAt == null && d.ScanStatus != ScanStatuses.Infected).Select(d => d.Id).ToListAsync(cancellationToken)).ToHashSet();
        var deleted = 0;
        foreach (var (key, id) in candidates.Where(c => !live.Contains(c.Id)))
        {
            await store.DeleteAsync(key, cancellationToken);
            deleted++;
        }

        LogSwept(logger, deleted);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Orphan sweep deleted {Count} stored file(s).")]
    private static partial void LogSwept(ILogger logger, int count);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Orphan sweep failed ({Error}); retried at the next interval.")]
    private static partial void LogFailed(ILogger logger, string error);
}
