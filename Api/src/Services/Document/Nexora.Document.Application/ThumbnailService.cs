using FluentValidation;
using FluentValidation.Results;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Nexora.Document.Domain;

namespace Nexora.Document.Application;

/// <summary>A thumbnail (JPEG, base64 in JSON).</summary>
public sealed record ThumbnailDto(Guid OwnerId, Guid DocumentId, string ContentType, byte[] Data);

/// <summary>Thumbnails of the asked owners; <paramref name="PendingOwnerIds"/> have an image still being checked (ask again shortly).</summary>
public sealed record ThumbnailsDto(IReadOnlyList<ThumbnailDto> Thumbnails, IReadOnlyList<Guid> PendingOwnerIds);

/// <summary>
/// Thumbnails of image owners (DocumentManagement.md §6): made by the scan worker once a file is clean and answered for a whole
/// list page in one request. The owning service decides which owners the caller may view. Showing a thumbnail is not a download:
/// it is neither logged nor audited.
/// </summary>
public sealed partial class ThumbnailService(
    IDocumentRepository documents, IFileStore files, IDocumentOwner owners, IThumbnailMaker maker, IOptions<DocumentOptions> options, ILogger<ThumbnailService> logger)
{
    public const string ContentType = "image/jpeg";

    /// <summary>The newest image of each owner, or every image of one owner (<paramref name="latestOnly"/> false).</summary>
    public async Task<ThumbnailsDto> ListAsync(string ownerType, IReadOnlyCollection<Guid> ownerIds, bool latestOnly, CancellationToken cancellationToken)
    {
        var ids = Validate(ownerType, ownerIds, latestOnly);
        var viewable = await owners.FilterViewableAsync(ownerType, ids, cancellationToken);
        if (viewable.Count == 0)
        {
            return new ThumbnailsDto([], []);
        }

        var all = await documents.ListActiveAsync(ownerType, viewable, cancellationToken);
        var pending = all.Where(d => d.ScanStatus == ScanStatuses.Pending).Select(d => d.OwnerId).Distinct().ToList();
        var ready = all.Where(d => d.ThumbnailKey is not null && d.ScanStatus == ScanStatuses.Clean);
        var chosen = latestOnly ? ready.DistinctBy(d => d.OwnerId) : ready;
        var thumbnails = new List<ThumbnailDto>();
        foreach (var document in chosen)
        {
            if (await ReadAsync(document, cancellationToken) is { } data)
            {
                thumbnails.Add(new ThumbnailDto(document.OwnerId, document.Id, ContentType, data));
            }
        }

        return new ThumbnailsDto(thumbnails, pending);
    }

    /// <summary>Makes the thumbnail of a clean image; a failure leaves the document without one and never fails the scan.</summary>
    public async Task CreateAsync(StoredDocument document, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (!options.Value.IsImageOwner(document.OwnerType) || !DocumentCatalogs.ImageExtensions.Contains(document.Extension))
        {
            return;
        }

        try
        {
            if (maker.Create(await ReadAllAsync(document.StorageKey, cancellationToken)) is { } thumbnail)
            {
                document.SetThumbnail(await files.SaveThumbnailAsync(document.StorageKey, thumbnail, cancellationToken));
                return;
            }

            LogNotCreated(logger, document.Id, "unreadable or too large");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogNotCreated(logger, document.Id, ex.GetType().Name);
        }
    }

    private List<Guid> Validate(string ownerType, IReadOnlyCollection<Guid> ownerIds, bool latestOnly)
    {
        if (!options.Value.IsImageOwner(ownerType))
        {
            throw Invalid("ownerType", "This kind of record has no thumbnails.");
        }

        var ids = ownerIds.Distinct().ToList();
        var most = latestOnly ? options.Value.Thumbnails.MaxOwners : 1;
        return ids.Count >= 1 && ids.Count <= most ? ids : throw Invalid("ownerIds", $"Ask for 1 to {most} record(s).");
    }

    private async Task<byte[]?> ReadAsync(StoredDocument document, CancellationToken cancellationToken)
    {
        try
        {
            return await ReadAllAsync(document.ThumbnailKey!, cancellationToken);
        }
        catch (IOException ex)
        {
            LogUnreadable(logger, document.Id, ex.GetType().Name);
            return null;
        }
    }

    private async Task<byte[]> ReadAllAsync(string key, CancellationToken cancellationToken)
    {
        await using var stream = await files.OpenAsync(key, cancellationToken);
        using var buffer = new MemoryStream();
        await stream.CopyToAsync(buffer, cancellationToken);
        return buffer.ToArray();
    }

    private static ValidationException Invalid(string field, string message) =>
        new([new ValidationFailure(field, message) { ErrorCode = DocumentService.InvalidCode }]);

    [LoggerMessage(Level = LogLevel.Warning, Message = "No thumbnail for document {DocumentId} ({Reason}).")]
    private static partial void LogNotCreated(ILogger logger, Guid documentId, string reason);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The thumbnail of document {DocumentId} cannot be read ({Error}).")]
    private static partial void LogUnreadable(ILogger logger, Guid documentId, string error);
}
