using System.Text;
using Nexora.Contracts.IntegrationEvents.Authorization;
using Nexora.Contracts.IntegrationEvents.Configuration;
using Nexora.Document.Domain;

namespace Nexora.Document.Application;

/// <summary>Service name, permissions and settings of the Document service (DocumentManagement.md §3).</summary>
public static class DocumentCatalogs
{
    public const string ServiceName = "nexora-document";
    public const string MaxSizeKey = "document.max-size-mb";
    public const string AllowedTypesKey = "document.allowed-types";

    /// <summary>Every extension the service can verify by signature (the setting may only narrow it).</summary>
    public static readonly IReadOnlyList<string> SupportedExtensions = ["pdf", "png", "jpg", "jpeg", "xlsx", "csv", "docx"];

    /// <summary>The supported extensions that are images.</summary>
    public static readonly IReadOnlyList<string> ImageExtensions = ["png", "jpg", "jpeg"];

    /// <summary>Attachments have no keys of their own (the owner decides); only the platform keys.</summary>
    public static IReadOnlyList<PermissionDeclaration> Permissions { get; } =
    [
        new("platform.dead-letter.view", "View failed messages (dead letters) of the service."),
        new("platform.dead-letter.replay", "Replay a failed message (dead letter) of the service."),
    ];

    public static IReadOnlyList<SettingDeclaration> Settings { get; } =
    [
        new(MaxSizeKey, "Integer", "10", """{"min":1,"max":50}""", true, true, "Largest attachment in MB (1-50)."),
        new(AllowedTypesKey, "String", "\"pdf,png,jpg,jpeg,xlsx,csv,docx\"",
            """{"regex":"^(pdf|png|jpg|jpeg|xlsx|csv|docx)(,(pdf|png|jpg|jpeg|xlsx|csv|docx)){0,6}$"}""", true, true,
            "File types that may be attached, separated by commas – a subset of pdf, png, jpg, jpeg, xlsx, csv, docx."),
    ];
}

/// <summary>Technical settings (section <c>Documents</c>).</summary>
public sealed class DocumentOptions
{
    public const string SectionName = "Documents";

    /// <summary>Owner types of the Accounting Engine (journals).</summary>
    public const string AccountsOwnerPrefix = "accounts.";

    public StorageOptions Storage { get; set; } = new();

    /// <summary><c>Development</c> (refused outside Development) or <c>ClamAV</c>.</summary>
    public string Scanner { get; set; } = "ClamAV";

    public ClamAvOptions ClamAV { get; set; } = new();

    public int MaxPerEntity { get; set; } = 20;

    public int ScanAttempts { get; set; } = 3;

    public int ScanPollSeconds { get; set; } = 2;

    /// <summary>Technical ceiling of a request body; the business limit is the setting.</summary>
    public long MaxUploadBytes { get; set; } = 50L * 1024 * 1024;

    public int OrphanSweepMinutes { get; set; } = 60;

    /// <summary>gRPC address of the Accounting Engine (DocumentOwner).</summary>
    public string EngineAddress { get; set; } = string.Empty;

    /// <summary>
    /// C5 (Y15, E-C5-5): gRPC address of the service that owns each owner-type prefix (<c>purchasing.</c> → Purchasing). The prefix
    /// <c>accounts.</c> uses <see cref="EngineAddress"/> unless listed here; an owner type without a matching prefix is not found.
    /// </summary>
    public Dictionary<string, string> OwnerServices { get; set; } = new(StringComparer.Ordinal);

    public int CallTimeoutSeconds { get; set; } = 10;

    /// <summary>Owner types that take images only (<see cref="DocumentCatalogs.ImageExtensions"/>) and get thumbnails.</summary>
    public IList<string> ImageOwnerTypes { get; } = [];

    public ThumbnailOptions Thumbnails { get; set; } = new();

    public bool IsImageOwner(string ownerType) => ImageOwnerTypes.Contains(ownerType, StringComparer.Ordinal);

    /// <summary>The prefix → address map in effect (<c>accounts.</c> from <see cref="EngineAddress"/> when not configured).</summary>
    public IReadOnlyDictionary<string, string> EffectiveOwnerServices()
    {
        var map = new Dictionary<string, string>(OwnerServices, StringComparer.Ordinal);
        map.TryAdd(AccountsOwnerPrefix, EngineAddress);
        return map;
    }
}

/// <summary>Thumbnails of image owners.</summary>
public sealed class ThumbnailOptions
{
    /// <summary>Longest side in pixels.</summary>
    public int Size { get; set; } = 256;

    /// <summary>JPEG quality.</summary>
    public int Quality { get; set; } = 80;

    /// <summary>Larger images get no thumbnail (protects the memory of the service against decompression bombs).</summary>
    public long MaxSourcePixels { get; set; } = 60_000_000;

    /// <summary>Most owners answered in one request (a full page of a list).</summary>
    public int MaxOwners { get; set; } = 100;
}

public sealed class StorageOptions
{
    /// <summary><c>FileSystem</c> (S3 with the Docker work, M2).</summary>
    public string Provider { get; set; } = "FileSystem";

    /// <summary>Root folder; environment variables are expanded.</summary>
    public string Root { get; set; } = string.Empty;
}

public sealed class ClamAvOptions
{
    public string Host { get; set; } = string.Empty;

    public int Port { get; set; } = 3310;

    public int TimeoutSeconds { get; set; } = 30;
}

/// <summary>A stored file: its key, size and SHA-256 (hex).</summary>
public sealed record StoredFile(string Key, long Size, string Sha256);

/// <summary>The file store (DocumentManagement.md §2.2). Keys are made from ids only – never from user input.</summary>
public interface IFileStore
{
    /// <summary>Streams to the store; throws <see cref="FileTooLargeException"/> beyond <paramref name="maxBytes"/> (nothing kept).</summary>
    Task<StoredFile> SaveAsync(Guid documentId, DateTimeOffset at, Stream content, long maxBytes, CancellationToken cancellationToken);

    Task<Stream> OpenAsync(string key, CancellationToken cancellationToken);

    Task DeleteAsync(string key, CancellationToken cancellationToken);

    /// <summary>Stores (or replaces) the thumbnail of a stored file and returns its key.</summary>
    Task<string> SaveThumbnailAsync(string key, byte[] content, CancellationToken cancellationToken);
}

public sealed class FileTooLargeException : Exception
{
    public FileTooLargeException()
        : base("The file is larger than allowed.")
    {
    }

    public FileTooLargeException(string message)
        : base(message)
    {
    }

    public FileTooLargeException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>Makes thumbnails.</summary>
public interface IThumbnailMaker
{
    /// <summary>A JPEG no larger than the configured size, upright; null when the content is no readable image or too large.</summary>
    byte[]? Create(byte[] image);
}

public enum ScanVerdict
{
    Clean,
    Infected,
}

/// <summary>Virus scanner (<c>Development</c> or <c>ClamAV</c>); an exception means the scan could not be done.</summary>
public interface IFileScanner
{
    Task<ScanVerdict> ScanAsync(Stream content, CancellationToken cancellationToken);
}

/// <summary>Answer of the owning service (Engine <c>DocumentOwner.CheckAccess</c>).</summary>
public sealed record OwnerAccess(bool Allowed, string? Reason, string? Message, Guid OrganizationId, Guid UnitId, string? Status);

/// <summary>Asks the owning service with the caller's token (unavailable → <c>DependencyUnavailableException</c>).</summary>
public interface IDocumentOwner
{
    Task<OwnerAccess> CheckAsync(string ownerType, Guid ownerId, string action, CancellationToken cancellationToken);

    /// <summary>Which of the owners the caller may view.</summary>
    Task<IReadOnlyCollection<Guid>> FilterViewableAsync(string ownerType, IReadOnlyCollection<Guid> ownerIds, CancellationToken cancellationToken);
}

/// <summary>Effective upload settings of a company.</summary>
public sealed record UploadLimits(long MaxBytes, IReadOnlyList<string> AllowedExtensions);

public interface IDocumentSettings
{
    Task<UploadLimits> GetAsync(Guid organizationId, CancellationToken cancellationToken);
}

/// <summary>Persistence of documents and the access log.</summary>
public interface IDocumentRepository
{
    Task<StoredDocument?> GetAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Not removed documents of the owner (infected ones included, shown as blocked), newest first.</summary>
    Task<IReadOnlyList<StoredDocument>> ListActiveAsync(string ownerType, Guid ownerId, CancellationToken cancellationToken);

    /// <summary>The same for several owners.</summary>
    Task<IReadOnlyList<StoredDocument>> ListActiveAsync(string ownerType, IReadOnlyCollection<Guid> ownerIds, CancellationToken cancellationToken);

    /// <summary>Not removed, not infected documents of the owner (the per-owner cap).</summary>
    Task<int> CountActiveAsync(string ownerType, Guid ownerId, CancellationToken cancellationToken);

    void Add(StoredDocument document);

    void Add(DocumentAccessEntry entry);
}

/// <summary>
/// File type by content (DocumentManagement.md §1.3): the first bytes must match the extension. xlsx / docx are ZIP
/// containers holding <c>[Content_Types].xml</c>; csv is text without NUL bytes.
/// </summary>
public static class FileSignature
{
    public const int HeaderBytes = 8192;

    private static readonly byte[] Pdf = "%PDF-"u8.ToArray();
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
    private static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF];
    private static readonly byte[] Zip = [0x50, 0x4B, 0x03, 0x04];
    private static readonly byte[] ContentTypes = "[Content_Types].xml"u8.ToArray();

    public static bool Matches(string extension, ReadOnlySpan<byte> header) => extension switch
    {
        "pdf" => header.StartsWith(Pdf),
        "png" => header.StartsWith(Png),
        "jpg" or "jpeg" => header.StartsWith(Jpeg),
        "xlsx" or "docx" => header.StartsWith(Zip) && header.IndexOf(ContentTypes) >= 0,
        "csv" => header.Length > 0 && header.IndexOf((byte)0) < 0,
        _ => false,
    };

    public static string ContentTypeOf(string extension) => extension switch
    {
        "pdf" => "application/pdf",
        "png" => "image/png",
        "jpg" or "jpeg" => "image/jpeg",
        "xlsx" => "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
        "docx" => "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
        "csv" => "text/csv",
        _ => "application/octet-stream",
    };
}

/// <summary>Display name of an upload: no path parts, no control or reserved characters, at most 200 characters.</summary>
public static class FileNameSanitizer
{
    private static readonly char[] Reserved = ['<', '>', ':', '"', '/', '\\', '|', '?', '*'];

    public static string Clean(string? name)
    {
        var raw = (name ?? string.Empty).Replace('\\', '/');
        var last = raw[(raw.LastIndexOf('/') + 1)..];
        var builder = new StringBuilder(last.Length);
        foreach (var c in last)
        {
            builder.Append(char.IsControl(c) || Reserved.Contains(c) ? '_' : c);
        }

        var cleaned = builder.ToString().Trim().TrimStart('.').Trim();
        if (cleaned.Length == 0)
        {
            cleaned = "file";
        }

        if (cleaned.Length <= StoredDocument.FileNameMaxLength)
        {
            return cleaned;
        }

        var extension = Path.GetExtension(cleaned);
        return cleaned[..(StoredDocument.FileNameMaxLength - extension.Length)] + extension;
    }

    public static string ExtensionOf(string fileName) => Path.GetExtension(fileName).TrimStart('.').ToLowerInvariant();
}
