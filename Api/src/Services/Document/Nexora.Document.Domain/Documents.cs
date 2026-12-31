namespace Nexora.Document.Domain;

/// <summary>Scan states of a document (DocumentManagement.md §1.3).</summary>
public static class ScanStatuses
{
    public const string Pending = "Pending";
    public const string Clean = "Clean";
    public const string Infected = "Infected";
    public const string ScanFailed = "ScanFailed";
}

/// <summary>
/// An attached file (table <c>documents</c>, Phase 3 C9). Content is immutable and lives in the file store under
/// <see cref="StorageKey"/>, which never leaves the service. Removal is a flag; the stored file is deleted after commit.
/// </summary>
public sealed class StoredDocument
{
    public const int FileNameMaxLength = 200;
    public const int OwnerTypeMaxLength = 60;
    public const int ContentTypeMaxLength = 100;
    public const int ReasonMaxLength = 500;

    private StoredDocument()
    {
    }

    public StoredDocument(Guid id, Guid organizationId, Guid unitId, string ownerType, Guid ownerId, string fileName, string extension, string contentType,
        long sizeBytes, string sha256, string storageKey, string uploadedBy, DateTimeOffset now)
    {
        Id = id;
        OrganizationId = organizationId;
        UnitId = unitId;
        OwnerType = ownerType;
        OwnerId = ownerId;
        FileName = fileName;
        Extension = extension;
        ContentType = contentType;
        SizeBytes = sizeBytes;
        Sha256 = sha256;
        StorageKey = storageKey;
        UploadedBy = uploadedBy;
        UploadedAt = now;
    }

    public Guid Id { get; private set; }

    public Guid OrganizationId { get; private set; }

    public Guid UnitId { get; private set; }

    public string OwnerType { get; private set; } = string.Empty;

    public Guid OwnerId { get; private set; }

    public string FileName { get; private set; } = string.Empty;

    public string Extension { get; private set; } = string.Empty;

    public string ContentType { get; private set; } = string.Empty;

    public long SizeBytes { get; private set; }

    public string Sha256 { get; private set; } = string.Empty;

    /// <summary>Opaque key in the file store – never returned by the API.</summary>
    public string StorageKey { get; private set; } = string.Empty;

    /// <summary>Key of the thumbnail in the file store (images of image owners, made once the file is clean) – never returned by the API.</summary>
    public string? ThumbnailKey { get; private set; }

    public string ScanStatus { get; private set; } = ScanStatuses.Pending;

    public int ScanAttempts { get; private set; }

    public DateTimeOffset? ScannedAt { get; private set; }

    public string UploadedBy { get; private set; } = string.Empty;

    public DateTimeOffset UploadedAt { get; private set; }

    public string? RemovedBy { get; private set; }

    public DateTimeOffset? RemovedAt { get; private set; }

    public string? RemovalReason { get; private set; }

    public bool IsRemoved => RemovedAt is not null;

    public void MarkClean(DateTimeOffset now)
    {
        ScanAttempts++;
        ScanStatus = ScanStatuses.Clean;
        ScannedAt = now;
    }

    public void SetThumbnail(string key) => ThumbnailKey = key;

    public void MarkInfected(DateTimeOffset now)
    {
        ScanAttempts++;
        ScanStatus = ScanStatuses.Infected;
        ScannedAt = now;
    }

    /// <summary>A scanner error: stays Pending for another attempt, or ScanFailed after the last one.</summary>
    public void MarkScanError(int maxAttempts, DateTimeOffset now)
    {
        ScanAttempts++;
        ScannedAt = now;
        if (ScanAttempts >= maxAttempts)
        {
            ScanStatus = ScanStatuses.ScanFailed;
        }
    }

    public void Remove(string removedBy, string reason, DateTimeOffset now)
    {
        RemovedBy = removedBy;
        RemovalReason = reason.Length <= ReasonMaxLength ? reason : reason[..ReasonMaxLength];
        RemovedAt = now;
    }
}

/// <summary>A download of a document (table <c>document_access_log</c>).</summary>
public sealed class DocumentAccessEntry
{
    public const string Download = "Download";

    private DocumentAccessEntry()
    {
    }

    public DocumentAccessEntry(Guid documentId, string userId, string action, DateTimeOffset at)
    {
        Id = Guid.CreateVersion7();
        DocumentId = documentId;
        UserId = userId;
        Action = action;
        At = at;
    }

    public Guid Id { get; private set; }

    public Guid DocumentId { get; private set; }

    public string UserId { get; private set; } = string.Empty;

    public string Action { get; private set; } = string.Empty;

    public DateTimeOffset At { get; private set; }
}
