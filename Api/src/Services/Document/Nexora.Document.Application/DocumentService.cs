using FluentValidation;
using FluentValidation.Results;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.Contracts.IntegrationEvents.Documents;
using Nexora.Contracts.IntegrationEvents.Notifications;
using Nexora.Document.Domain;

namespace Nexora.Document.Application;

public sealed record DocumentDto(Guid Id, string OwnerType, Guid OwnerId, string FileName, string ContentType, long SizeBytes, string ScanStatus, string UploadedBy, DateTimeOffset UploadedAt);

/// <summary>A download: the content stream with its name and type.</summary>
public sealed record DocumentContent(Stream Content, string FileName, string ContentType, long SizeBytes);

/// <summary>Owner actions asked of the owning service.</summary>
public static class OwnerActions
{
    public const string View = "View";
    public const string Attach = "Attach";
    public const string Remove = "Remove";
}

/// <summary>
/// Attachments (DocumentManagement.md §1.3–§1.4). Called directly by the API (streams are never messages). Every
/// operation first asks the owning service with the caller's token; then validates, stores, audits (category
/// Transaction – attachments are part of the transaction's trail) and publishes the attachment events through the outbox.
/// </summary>
public sealed partial class DocumentService(
    IDocumentRepository documents,
    IFileStore files,
    IDocumentOwner owners,
    IDocumentSettings settings,
    IIntegrationEventPublisher publisher,
    IAuditPublisher audit,
    IUnitOfWork unitOfWork,
    ICurrentUser currentUser,
    IOptions<DocumentOptions> options,
    TimeProvider time,
    ILogger<DocumentService> logger)
{
    public const string InvalidCode = "document.invalid";

    public async Task<DocumentDto> UploadAsync(string ownerType, Guid ownerId, string? fileName, Stream content, CancellationToken cancellationToken)
    {
        var owner = await RequireAsync(ownerType, ownerId, OwnerActions.Attach, cancellationToken);
        var limits = await settings.GetAsync(owner.OrganizationId, cancellationToken);
        var name = FileNameSanitizer.Clean(fileName);
        var extension = FileNameSanitizer.ExtensionOf(name);
        if (!limits.AllowedExtensions.Contains(extension))
        {
            Invalid("file", $"Files of type '.{extension}' cannot be attached. Allowed: {string.Join(", ", limits.AllowedExtensions)}.");
        }

        if (options.Value.IsImageOwner(ownerType) && !DocumentCatalogs.ImageExtensions.Contains(extension))
        {
            Invalid("file", $"Only images can be attached here: {string.Join(", ", DocumentCatalogs.ImageExtensions)}.");
        }

        if (await documents.CountActiveAsync(ownerType, ownerId, cancellationToken) >= options.Value.MaxPerEntity)
        {
            Invalid("file", $"At most {options.Value.MaxPerEntity} files can be attached.");
        }

        var id = Guid.CreateVersion7();
        var now = time.GetUtcNow();
        var stored = await SaveAsync(id, now, content, limits.MaxBytes, cancellationToken);
        try
        {
            await VerifySignatureAsync(stored, extension, cancellationToken);
            var document = new StoredDocument(id, owner.OrganizationId, owner.UnitId, ownerType, ownerId, name, extension, FileSignature.ContentTypeOf(extension),
                stored.Size, stored.Sha256, stored.Key, UserId, now);
            documents.Add(document);
            await publisher.PublishAsync(new DocumentAttachedV1(id, ownerType, ownerId, name) { OrganizationId = owner.OrganizationId, UserId = UserId });
            await audit.RecordAsync(Entry("document.attached", document, $"'{name}' attached ({stored.Size} bytes)."), cancellationToken);
            await unitOfWork.SaveChangesAsync(cancellationToken);
            return ToDto(document);
        }
        catch
        {
            await DeleteQuietlyAsync(stored.Key);
            throw;
        }
    }

    public async Task<IReadOnlyList<DocumentDto>> ListAsync(string ownerType, Guid ownerId, CancellationToken cancellationToken)
    {
        await RequireAsync(ownerType, ownerId, OwnerActions.View, cancellationToken);
        return (await documents.ListActiveAsync(ownerType, ownerId, cancellationToken)).Select(ToDto).ToList();
    }

    public async Task<DocumentContent> DownloadAsync(Guid id, CancellationToken cancellationToken)
    {
        var document = await ActiveAsync(id, cancellationToken);
        await RequireAsync(document.OwnerType, document.OwnerId, OwnerActions.View, cancellationToken);
        if (document.ScanStatus != ScanStatuses.Clean)
        {
            throw new ConflictException("document.not_available", document.ScanStatus == ScanStatuses.Pending
                ? "The file is still being checked. Try again shortly."
                : "The file cannot be downloaded (blocked by the virus check).");
        }

        documents.Add(new DocumentAccessEntry(document.Id, UserId, DocumentAccessEntry.Download, time.GetUtcNow()));
        await audit.RecordAsync(Entry("document.downloaded", document, $"'{document.FileName}' downloaded."), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return new DocumentContent(await files.OpenAsync(document.StorageKey, cancellationToken), document.FileName, document.ContentType, document.SizeBytes);
    }

    public async Task RemoveAsync(Guid id, string? reason, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(reason) || reason.Trim().Length < 3)
        {
            Invalid("reason", "Give a reason (at least 3 characters).");
        }

        var document = await ActiveAsync(id, cancellationToken);
        await RequireAsync(document.OwnerType, document.OwnerId, OwnerActions.Remove, cancellationToken);
        document.Remove(UserId, reason!.Trim(), time.GetUtcNow());
        await publisher.PublishAsync(new DocumentRemovedV1(document.Id, document.OwnerType, document.OwnerId) { OrganizationId = document.OrganizationId, UserId = UserId });
        await audit.RecordAsync(Entry("document.removed", document, $"'{document.FileName}' removed: {document.RemovalReason}"), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        await DeleteQuietlyAsync(document.StorageKey);
        if (document.ThumbnailKey is { } thumbnail)
        {
            await DeleteQuietlyAsync(thumbnail);
        }
    }

    private string UserId => currentUser.UserId ?? throw new ForbiddenAccessException("Attachments need a signed-in user.");

    private async Task<OwnerAccess> RequireAsync(string ownerType, Guid ownerId, string action, CancellationToken cancellationToken)
    {
        var access = await owners.CheckAsync(ownerType, ownerId, action, cancellationToken);
        return access switch
        {
            { Allowed: true } => access,
            { Reason: "not_found" } => throw new NotFoundException("Owner", ownerId),
            { Reason: "status" } => throw new ConflictException("document.owner_status", access.Message ?? "Not possible in the owner's current status."),
            _ => throw new ForbiddenAccessException(access.Message ?? "You may not do this with the attachments of this record.", "document.owner_denied"),
        };
    }

    private async Task<StoredDocument> ActiveAsync(Guid id, CancellationToken cancellationToken) =>
        await documents.GetAsync(id, cancellationToken) is { IsRemoved: false } document ? document : throw new NotFoundException("Document", id);

    private async Task<StoredFile> SaveAsync(Guid id, DateTimeOffset now, Stream content, long maxBytes, CancellationToken cancellationToken)
    {
        StoredFile stored;
        try
        {
            stored = await files.SaveAsync(id, now, content, maxBytes, cancellationToken);
        }
        catch (FileTooLargeException)
        {
            throw InvalidException("file", $"The file is larger than {maxBytes / (1024 * 1024)} MB.");
        }

        if (stored.Size == 0)
        {
            await DeleteQuietlyAsync(stored.Key);
            Invalid("file", "The file is empty.");
        }

        return stored;
    }

    private async Task VerifySignatureAsync(StoredFile stored, string extension, CancellationToken cancellationToken)
    {
        await using var stream = await files.OpenAsync(stored.Key, cancellationToken);
        var header = new byte[FileSignature.HeaderBytes];
        var read = await stream.ReadAtLeastAsync(header, header.Length, throwOnEndOfStream: false, cancellationToken);
        if (!FileSignature.Matches(extension, header.AsSpan(0, read)))
        {
            Invalid("file", $"The content of the file is not a valid .{extension} file.");
        }
    }

    private async Task DeleteQuietlyAsync(string key)
    {
        try
        {
            await files.DeleteAsync(key, CancellationToken.None);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LogDeleteFailed(logger, ex.GetType().Name);
        }
    }

    private static DocumentDto ToDto(StoredDocument d) =>
        new(d.Id, d.OwnerType, d.OwnerId, d.FileName, d.ContentType, d.SizeBytes, d.ScanStatus, d.UploadedBy, d.UploadedAt);

    private static AuditEntry Entry(string action, StoredDocument document, string summary) => new()
    {
        Category = AuditCategories.Transaction,
        Action = action,
        Summary = summary,
        EntityType = "Document",
        EntityId = document.Id.ToString(),
        OrganizationId = document.OrganizationId,
        Metadata = new Dictionary<string, object?>
        {
            ["ownerType"] = document.OwnerType, ["ownerId"] = document.OwnerId, ["fileName"] = document.FileName, ["sha256"] = document.Sha256,
        },
    };

    private static ValidationException InvalidException(string field, string message) =>
        new([new ValidationFailure(field, message) { ErrorCode = InvalidCode }]);

    private static void Invalid(string field, string message) => throw InvalidException(field, message);

    [LoggerMessage(Level = LogLevel.Warning, Message = "A stored file could not be deleted ({Error}); the orphan sweep removes it later.")]
    private static partial void LogDeleteFailed(ILogger logger, string error);
}

/// <summary>
/// Scans one pending document (M5, M6): Clean → downloadable; Infected → file deleted, uploader notified, audited;
/// scanner error → retried up to <c>Documents:ScanAttempts</c>, then ScanFailed.
/// </summary>
public sealed partial class ScanProcessor(IFileStore files, IFileScanner scanner, ThumbnailService thumbnails, IIntegrationEventPublisher publisher, IAuditPublisher audit, IOptions<DocumentOptions> options, TimeProvider time, ILogger<ScanProcessor> logger)
{
    public const string InfectedType = "document.infected";

    /// <summary>Scans and updates the (tracked) document; the caller commits.</summary>
    public async Task ScanAsync(StoredDocument document, CancellationToken cancellationToken)
    {
        ScanVerdict verdict;
        try
        {
            await using var stream = await files.OpenAsync(document.StorageKey, cancellationToken);
            verdict = await scanner.ScanAsync(stream, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            document.MarkScanError(options.Value.ScanAttempts, time.GetUtcNow());
            LogScanError(logger, document.Id, document.ScanAttempts, ex.GetType().Name);
            return;
        }

        if (verdict == ScanVerdict.Clean)
        {
            document.MarkClean(time.GetUtcNow());
            await thumbnails.CreateAsync(document, cancellationToken);
            return;
        }

        document.MarkInfected(time.GetUtcNow());
        await files.DeleteAsync(document.StorageKey, cancellationToken);
        var model = new Dictionary<string, string> { ["fileName"] = document.FileName };
        if (Guid.TryParse(document.UploadedBy, out var uploader))
        {
            await publisher.PublishAsync(new NotificationRequestedV1(InfectedType, [uploader], null, model, null) { OrganizationId = document.OrganizationId });
        }

        await audit.RecordAsync(new AuditEntry
        {
            Category = AuditCategories.Transaction,
            Action = "document.infected",
            Outcome = AuditOutcomes.Denied,
            Summary = $"'{document.FileName}' was blocked by the virus check and deleted.",
            EntityType = "Document",
            EntityId = document.Id.ToString(),
            UserId = "system:document-scan",
            OrganizationId = document.OrganizationId,
        }, cancellationToken);
        LogInfected(logger, document.Id);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Scan of document {DocumentId} failed (attempt {Attempt}, {Error}).")]
    private static partial void LogScanError(ILogger logger, Guid documentId, int attempt, string error);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Document {DocumentId} is infected; the file was deleted.")]
    private static partial void LogInfected(ILogger logger, Guid documentId);
}
