using System.Net;
using System.Text.RegularExpressions;
using FluentValidation;
using FluentValidation.Results;
using Nexora.Notification.Domain;

namespace Nexora.Notification.Application;

/// <summary>Rendered texts of one notification.</summary>
public sealed record RenderedText(string Subject, string Title, string BodyText, string? BodyHtml);

/// <summary>
/// <c>{{placeholder}}</c> substitution (Notifications.md §1.2): only the type's placeholders and the built-in ones; values
/// are HTML-encoded in the HTML body; a missing value renders empty.
/// </summary>
public static partial class TemplateRenderer
{
    public const string InvalidCode = "notification.template_invalid";

    [GeneratedRegex(@"\{\{\s*([A-Za-z][A-Za-z0-9]*)\s*\}\}", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex Placeholder();

    public static RenderedText Render(TemplateText text, IReadOnlyDictionary<string, string> model) =>
        new(Apply(text.Subject ?? text.Title ?? string.Empty, model, false), Apply(text.Title ?? text.Subject ?? string.Empty, model, false),
            Apply(text.BodyText, model, false), text.BodyHtml is null ? null : Apply(text.BodyHtml, model, true));

    /// <summary>Placeholder names used in <paramref name="value"/>.</summary>
    public static IEnumerable<string> Names(string? value) =>
        value is null ? [] : Placeholder().Matches(value).Select(m => m.Groups[1].Value);

    /// <summary>Validates a template text for a channel; throws 400 <c>notification.template_invalid</c> with the fields.</summary>
    public static void Validate(NotificationType type, string channel, TemplateText text)
    {
        var allowed = type.Placeholders.Concat(BuiltInPlaceholders.All).ToHashSet(StringComparer.Ordinal);
        var failures = new List<ValidationFailure>();
        void Fail(string field, string message) => failures.Add(new ValidationFailure(field, message) { ErrorCode = InvalidCode });

        if (channel == Channels.Email)
        {
            Required(nameof(TemplateText.Subject), text.Subject, NotificationTemplate.SubjectMaxLength, Fail);
            Optional(nameof(TemplateText.BodyHtml), text.BodyHtml, NotificationTemplate.BodyMaxLength, Fail);
        }
        else
        {
            Required(nameof(TemplateText.Title), text.Title, NotificationTemplate.TitleMaxLength, Fail);
        }

        Required(nameof(TemplateText.BodyText), text.BodyText, NotificationTemplate.BodyMaxLength, Fail);
        foreach (var (field, value) in new[] { ("Subject", text.Subject), ("Title", text.Title), ("BodyText", text.BodyText), ("BodyHtml", text.BodyHtml) })
        {
            foreach (var unknown in Names(value).Where(n => !allowed.Contains(n)).Distinct())
            {
                Fail(field, $"Unknown placeholder {{{{{unknown}}}}}. Allowed: {string.Join(", ", allowed.Order(StringComparer.Ordinal))}.");
            }
        }

        if (failures.Count > 0)
        {
            throw new ValidationException(failures);
        }
    }

    private static void Required(string field, string? value, int max, Action<string, string> fail)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            fail(field, $"{field} is required.");
        }
        else if (value.Length > max)
        {
            fail(field, $"{field} must be at most {max} characters.");
        }
    }

    private static void Optional(string field, string? value, int max, Action<string, string> fail)
    {
        if (value is not null && value.Length > max)
        {
            fail(field, $"{field} must be at most {max} characters.");
        }
    }

    private static string Apply(string template, IReadOnlyDictionary<string, string> model, bool html) =>
        Placeholder().Replace(template, m =>
        {
            var value = model.TryGetValue(m.Groups[1].Value, out var v) ? v : string.Empty;
            return html ? WebUtility.HtmlEncode(value) : value;
        });
}
