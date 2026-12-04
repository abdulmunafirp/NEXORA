namespace Nexora.UserAdmin.Domain.Users;

/// <summary>
/// A user's profile picture (next_step.md R2), kept apart from the <see cref="User"/> row so that user queries never load
/// image bytes. One picture per user; deleted with the user.
/// </summary>
public sealed class UserAvatar
{
    public const string Png = "image/png";
    public const string Jpeg = "image/jpeg";
    public const string Webp = "image/webp";

    private UserAvatar()
    {
    }

    public Guid UserId { get; private set; }

    public string ContentType { get; private set; } = string.Empty;

    public byte[] Content { get; private set; } = [];

    public DateTimeOffset UpdatedAt { get; private set; }

    /// <summary>A new picture; <paramref name="content"/> must already be validated with <see cref="DetectContentType"/>.</summary>
    public static UserAvatar Create(Guid userId, string contentType, byte[] content, DateTimeOffset now) =>
        new() { UserId = userId, ContentType = contentType, Content = content, UpdatedAt = now };

    public void Replace(string contentType, byte[] content, DateTimeOffset now)
    {
        ContentType = contentType;
        Content = content;
        UpdatedAt = now;
    }

    /// <summary>
    /// The image type from the file signature (PNG, JPEG or WebP), or null for anything else. The declared content type
    /// of an upload is never trusted.
    /// </summary>
    public static string? DetectContentType(ReadOnlySpan<byte> content)
    {
        if (content.StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]))
        {
            return Png;
        }

        if (content.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF]))
        {
            return Jpeg;
        }

        var isWebp = content.Length >= 12
            && content[..4].SequenceEqual("RIFF"u8)
            && content.Slice(8, 4).SequenceEqual("WEBP"u8);
        return isWebp ? Webp : null;
    }
}
