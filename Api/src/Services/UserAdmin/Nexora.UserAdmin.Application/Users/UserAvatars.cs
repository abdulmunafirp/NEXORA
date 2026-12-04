using FluentValidation;
using FluentValidation.Results;
using Microsoft.Extensions.Options;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.UserAdmin.Domain.Users;

namespace Nexora.UserAdmin.Application.Users;

/// <summary>Profile settings (configuration section <c>Profile</c>).</summary>
public sealed class ProfileOptions
{
    public const string SectionName = "Profile";
    public const int MinAvatarBytes = 1_024;
    public const int UpperAvatarBytes = 2_097_152;

    /// <summary>Largest accepted profile picture in bytes (the browser sends a 256 × 256 image, usually 10–40 KB).</summary>
    public int MaxAvatarBytes { get; set; } = 204_800;
}

/// <summary>Persistence of profile pictures.</summary>
public interface IUserAvatarRepository
{
    Task<UserAvatar?> GetAsync(Guid userId, CancellationToken cancellationToken);

    void Add(UserAvatar avatar);

    void Remove(UserAvatar avatar);
}

/// <summary>A picture to return: bytes, content type and the time it was last changed.</summary>
public sealed record AvatarImageDto(byte[] Content, string ContentType, DateTimeOffset UpdatedAt);

/// <summary>Result of an upload.</summary>
public sealed record AvatarInfoDto(string ContentType, int Size, DateTimeOffset UpdatedAt);

/// <summary>Sets the signed-in user's own picture. <c>Data</c> is the base64-encoded PNG, JPEG or WebP file.</summary>
public sealed record SetMyAvatar(string ContentType, string Data);

/// <summary>Removes the signed-in user's own picture (no-op when there is none).</summary>
public sealed record RemoveMyAvatar;

/// <summary>The signed-in user's own picture (404 when none).</summary>
public sealed record GetMyAvatar;

/// <summary>Another user's picture for administrators (<c>admin.user.view</c>; 404 when none).</summary>
public sealed record GetUserAvatar(Guid UserId);

public sealed class SetMyAvatarValidator : AbstractValidator<SetMyAvatar>
{
    public SetMyAvatarValidator()
    {
        RuleFor(c => c.ContentType).Must(t => t is UserAvatar.Png or UserAvatar.Jpeg or UserAvatar.Webp)
            .WithErrorCode("avatar.type_invalid").WithMessage("The picture must be a PNG, JPEG or WebP image.");
        RuleFor(c => c.Data).NotEmpty().WithErrorCode("avatar.empty").WithMessage("Choose a picture.");
    }
}

/// <summary>Decodes and checks an upload: valid base64, size within <see cref="ProfileOptions.MaxAvatarBytes"/>, real image type.</summary>
public static class AvatarRules
{
    public static (byte[] Content, string ContentType) Validate(SetMyAvatar command, int maxBytes)
    {
        ArgumentNullException.ThrowIfNull(command);
        var content = Decode(command.Data);
        if (content.Length > maxBytes)
        {
            throw Invalid("avatar.too_large", $"The picture may be at most {maxBytes / 1024} KB.");
        }

        var detected = UserAvatar.DetectContentType(content);
        if (detected is null || detected != command.ContentType)
        {
            throw Invalid("avatar.type_invalid", "The file is not a valid PNG, JPEG or WebP image.");
        }

        return (content, detected);
    }

    private static byte[] Decode(string data)
    {
        try
        {
            return Convert.FromBase64String(data);
        }
        catch (FormatException)
        {
            throw Invalid("avatar.data_invalid", "The picture data is not valid base64.");
        }
    }

    private static ValidationException Invalid(string code, string message) =>
        new([new ValidationFailure("data", message) { ErrorCode = code }]);

    /// <summary>Audit record of a picture change; never contains image data.</summary>
    public static AuditEntry Audit(string action, User user, string summary, IReadOnlyDictionary<string, object?>? metadata = null) => new()
    {
        Category = AuditCategories.UserAdministration,
        Action = action,
        Summary = summary,
        EntityType = "User",
        EntityId = user.Id.ToString(),
        Metadata = metadata,
    };
}

public static class SetMyAvatarHandler
{
    public static async Task<AvatarInfoDto> Handle(
        SetMyAvatar command,
        IUserRepository users,
        IUserAvatarRepository avatars,
        ICurrentUser currentUser,
        IAuditPublisher audit,
        IUnitOfWork unitOfWork,
        IOptions<ProfileOptions> options,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        var (content, contentType) = AvatarRules.Validate(command, options.Value.MaxAvatarBytes);
        var user = await MyProfileQueries.RequireCurrentUserAsync(users, currentUser, cancellationToken);
        var now = timeProvider.GetUtcNow();
        var existing = await avatars.GetAsync(user.Id, cancellationToken);
        if (existing is null) avatars.Add(UserAvatar.Create(user.Id, contentType, content, now));
        else existing.Replace(contentType, content, now);

        var metadata = new Dictionary<string, object?> { ["contentType"] = contentType, ["bytes"] = content.Length };
        await audit.RecordAsync(AvatarRules.Audit("admin.user.avatar-changed", user, $"Profile picture of '{user.Username}' changed.", metadata), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return new AvatarInfoDto(contentType, content.Length, now);
    }
}

public static class RemoveMyAvatarHandler
{
    public static async Task Handle(
        RemoveMyAvatar command,
        IUserRepository users,
        IUserAvatarRepository avatars,
        ICurrentUser currentUser,
        IAuditPublisher audit,
        IUnitOfWork unitOfWork,
        CancellationToken cancellationToken)
    {
        var user = await MyProfileQueries.RequireCurrentUserAsync(users, currentUser, cancellationToken);
        if (await avatars.GetAsync(user.Id, cancellationToken) is not { } existing)
        {
            return;
        }

        avatars.Remove(existing);
        await audit.RecordAsync(AvatarRules.Audit("admin.user.avatar-removed", user, $"Profile picture of '{user.Username}' removed."), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
    }
}

/// <remarks>The class name must end with <c>Handler</c>: Wolverine only discovers handlers by that convention.</remarks>
public static class GetAvatarHandler
{
    public static async Task<AvatarImageDto> Handle(GetMyAvatar query, IUserRepository users, IUserAvatarRepository avatars, ICurrentUser currentUser, CancellationToken cancellationToken)
    {
        var user = await MyProfileQueries.RequireCurrentUserAsync(users, currentUser, cancellationToken);
        return ToImage(await avatars.GetAsync(user.Id, cancellationToken));
    }

    public static async Task<AvatarImageDto> Handle(GetUserAvatar query, IUserAvatarRepository avatars, CancellationToken cancellationToken) =>
        ToImage(await avatars.GetAsync(query.UserId, cancellationToken));

    private static AvatarImageDto ToImage(UserAvatar? avatar) =>
        avatar is null
            ? throw new NotFoundException("The user has no profile picture.")
            : new AvatarImageDto(avatar.Content, avatar.ContentType, avatar.UpdatedAt);
}
