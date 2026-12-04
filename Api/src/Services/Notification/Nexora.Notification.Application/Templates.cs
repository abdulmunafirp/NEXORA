using System.Text.Json;
using FluentValidation;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.BuildingBlocks.Application.Paging;
using Nexora.Notification.Domain;

namespace Nexora.Notification.Application;

public sealed record TemplateSummaryDto(string TypeCode, string TypeTitle, string Category, string Channel, bool Mandatory, bool Overridden, DateTimeOffset UpdatedAt);

public sealed record TemplateDetailDto(
    string TypeCode, string TypeTitle, string Category, string Channel, bool Mandatory, IReadOnlyList<string> Placeholders, IReadOnlyDictionary<string, string> SampleModel,
    TemplateText Effective, TemplateText Standard, bool Overridden, uint? RowVersion);

public sealed record TemplatePreviewDto(string Subject, string Title, string BodyText, string? BodyHtml);

public sealed record ListTemplates;

public sealed record GetTemplate(string TypeCode, string Channel);

/// <summary>Saves the company override; <paramref name="RowVersion"/> of the existing override (null when creating one).</summary>
public sealed record SaveTemplate(string TypeCode, string Channel, string? Subject, string? Title, string? BodyText, string? BodyHtml, uint? RowVersion);

public sealed record ResetTemplate(string TypeCode, string Channel);

/// <summary>Preview of the draft text (when <paramref name="BodyText"/> is given) or of the effective template.</summary>
public sealed record PreviewTemplate(string TypeCode, string Channel, string? Subject, string? Title, string? BodyText, string? BodyHtml);

public sealed record EmailMessageDto(
    Guid Id, string TypeCode, string RecipientMasked, string Subject, string Status, string? SuppressReason, int Attempts, string? LastError, DateTimeOffset CreatedAt, DateTimeOffset? SentAt, DateTimeOffset? NextAttemptAt);

public sealed record ListEmails(string? Status, string? TypeCode, DateOnly? From, DateOnly? To, int PageNumber = PagingLimits.MinPageNumber, int PageSize = PagingLimits.DefaultPageSize);

public sealed class ListEmailsValidator : AbstractValidator<ListEmails>
{
    public ListEmailsValidator()
    {
        RuleFor(q => q.Status).Must(s => s is null || EmailStatuses.All.Contains(s)).WithMessage("status must be Queued, Sent, Failed or Suppressed.");
        RuleFor(q => q.TypeCode).MaximumLength(NotificationType.CodeMaxLength);
        RuleFor(q => q).Must(q => q.From is null || q.To is null || q.From <= q.To).WithMessage("from must not be after to.");
        RuleFor(q => q.PageNumber).ValidPageNumber();
        RuleFor(q => q.PageSize).ValidPageSize();
    }
}

public sealed record RetryEmail(Guid Id);

/// <summary>
/// Templates of the active company (Notifications.md §1.2, N4): global templates are read-only seed data; saving creates
/// or changes the company's override, reset removes it. Changes are audited (category Configuration).
/// </summary>
public static class TemplateHandler
{
    public static async Task<IReadOnlyList<TemplateSummaryDto>> Handle(ListTemplates query, INotificationStore store, ICurrentUser user, CancellationToken cancellationToken)
    {
        var companyId = Company(user);
        var types = await store.ListTypesAsync(cancellationToken);
        var templates = await store.ListTemplatesAsync(companyId, cancellationToken);
        return types.OrderBy(t => t.SortOrder)
            .SelectMany(t => t.Channels.Select(channel =>
            {
                var companyOverride = templates.FirstOrDefault(x => x.TypeCode == t.Code && x.Channel == channel && x.OrganizationId == companyId);
                var global = templates.FirstOrDefault(x => x.TypeCode == t.Code && x.Channel == channel && x.OrganizationId is null);
                return new TemplateSummaryDto(t.Code, t.Title, t.Category, channel, t.Mandatory, companyOverride is not null, (companyOverride ?? global)?.UpdatedAt ?? default);
            }))
            .ToList();
    }

    public static async Task<TemplateDetailDto> Handle(GetTemplate query, INotificationStore store, ICurrentUser user, CancellationToken cancellationToken) =>
        await DetailAsync(store, query.TypeCode, query.Channel, Company(user), cancellationToken);

    public static async Task<TemplateDetailDto> Handle(SaveTemplate command, INotificationStore store, IAuditPublisher audit, IUnitOfWork unitOfWork, ICurrentUser user, TimeProvider time, CancellationToken cancellationToken)
    {
        var companyId = Company(user);
        var type = await TypeAsync(store, command.TypeCode, command.Channel, cancellationToken);
        var text = new TemplateText(Clean(command.Subject), Clean(command.Title), command.BodyText?.Trim() ?? string.Empty, Clean(command.BodyHtml));
        if (command.Channel == Channels.InApp)
        {
            text = text with { Subject = null, BodyHtml = null };
        }
        else
        {
            text = text with { Title = null };
        }

        TemplateRenderer.Validate(type, command.Channel, text);
        var (global, companyOverride) = await store.GetTemplatesAsync(type.Code, command.Channel, companyId, cancellationToken);
        var before = (companyOverride ?? global)?.Text;
        if (companyOverride is null)
        {
            store.Add(NotificationTemplate.Override(type.Code, command.Channel, companyId, text, time.GetUtcNow(), user.UserId));
        }
        else
        {
            if (command.RowVersion is { } version)
            {
                store.ExpectVersion(companyOverride, version);
            }

            companyOverride.Set(text, time.GetUtcNow(), user.UserId);
        }

        await audit.RecordAsync(Entry("notification.template.customised", type, command.Channel, $"Notification template {type.Code} ({command.Channel}) customised for the company.", before, text), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return await DetailAsync(store, type.Code, command.Channel, companyId, cancellationToken);
    }

    public static async Task<TemplateDetailDto> Handle(ResetTemplate command, INotificationStore store, IAuditPublisher audit, IUnitOfWork unitOfWork, ICurrentUser user, CancellationToken cancellationToken)
    {
        var companyId = Company(user);
        var type = await TypeAsync(store, command.TypeCode, command.Channel, cancellationToken);
        var (global, companyOverride) = await store.GetTemplatesAsync(type.Code, command.Channel, companyId, cancellationToken);
        if (companyOverride is not null)
        {
            store.Remove(companyOverride);
            await audit.RecordAsync(Entry("notification.template.reset", type, command.Channel, $"Notification template {type.Code} ({command.Channel}) reset to the standard text.", companyOverride.Text, global?.Text), cancellationToken);
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }

        return await DetailAsync(store, type.Code, command.Channel, companyId, cancellationToken);
    }

    public static async Task<TemplatePreviewDto> Handle(PreviewTemplate query, INotificationStore store, NotificationDispatcher dispatcher, ICurrentUser user, CancellationToken cancellationToken)
    {
        var companyId = Company(user);
        var type = await TypeAsync(store, query.TypeCode, query.Channel, cancellationToken);
        TemplateText text;
        if (query.BodyText is null)
        {
            text = await dispatcher.EffectiveAsync(type.Code, query.Channel, companyId, cancellationToken);
        }
        else
        {
            text = new TemplateText(Clean(query.Subject), Clean(query.Title), query.BodyText.Trim(), Clean(query.BodyHtml));
            TemplateRenderer.Validate(type, query.Channel, text);
        }

        var model = new Dictionary<string, string>(Sample(type), StringComparer.Ordinal) { [BuiltInPlaceholders.Link] = dispatcher.AbsoluteLink(type.DefaultLink) };
        model.TryAdd(NotificationDispatcher.CountPlaceholder, "1");
        var rendered = TemplateRenderer.Render(text, model);
        return query.Channel == Channels.Email
            ? new TemplatePreviewDto(rendered.Subject, string.Empty, rendered.BodyText, rendered.BodyHtml)
            : new TemplatePreviewDto(string.Empty, rendered.Title, rendered.BodyText, null);
    }

    private static async Task<TemplateDetailDto> DetailAsync(INotificationStore store, string typeCode, string channel, Guid companyId, CancellationToken cancellationToken)
    {
        var type = await TypeAsync(store, typeCode, channel, cancellationToken);
        var (global, companyOverride) = await store.GetTemplatesAsync(type.Code, channel, companyId, cancellationToken);
        var standard = global?.Text ?? new TemplateText(null, null, string.Empty, null);
        return new TemplateDetailDto(type.Code, type.Title, type.Category, channel, type.Mandatory, [.. type.Placeholders, .. BuiltInPlaceholders.All], Sample(type),
            companyOverride?.Text ?? standard, standard, companyOverride is not null, companyOverride?.RowVersion);
    }

    private static async Task<NotificationType> TypeAsync(INotificationStore store, string typeCode, string channel, CancellationToken cancellationToken)
    {
        var type = await store.GetTypeAsync(typeCode, cancellationToken);
        if (type is null || !type.Allows(channel))
        {
            throw new NotFoundException("Notification template", $"{typeCode}/{channel}");
        }

        return type;
    }

    private static Dictionary<string, string> Sample(NotificationType type) =>
        JsonSerializer.Deserialize<Dictionary<string, string>>(type.SampleModelJson) ?? [];

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static Guid Company(ICurrentUser user) =>
        user.OrganizationId ?? throw new ForbiddenAccessException("The access token has no active company.");

    private static AuditEntry Entry(string action, NotificationType type, string channel, string summary, TemplateText? before, TemplateText? after) => new()
    {
        Category = AuditCategories.Configuration,
        Action = action,
        Summary = summary,
        EntityType = "NotificationTemplate",
        EntityId = $"{type.Code}/{channel}",
        PreviousValues = Values(before),
        NewValues = Values(after),
    };

    private static Dictionary<string, object?>? Values(TemplateText? text) => text is null ? null : new()
    {
        ["subject"] = text.Subject, ["title"] = text.Title, ["bodyText"] = text.BodyText, ["bodyHtml"] = text.BodyHtml,
    };
}

/// <summary>Email delivery log of the active company (addresses masked) and the retry of failed emails (audited).</summary>
public static class EmailLogHandler
{
    public static async Task<PagedResult<EmailMessageDto>> Handle(ListEmails query, INotificationStore store, ICurrentUser user, CancellationToken cancellationToken)
    {
        var companyId = user.OrganizationId ?? throw new ForbiddenAccessException("The access token has no active company.");
        var page = await store.ListEmailsAsync(companyId, new EmailLogFilter(query.Status, query.TypeCode, query.From, query.To), query.PageNumber, query.PageSize, cancellationToken);
        return new PagedResult<EmailMessageDto>(page.Items.Select(ToDto).ToList(), page.PageNumber, page.PageSize, page.TotalCount);
    }

    public static async Task<EmailMessageDto> Handle(RetryEmail command, INotificationStore store, IAuditPublisher audit, IUnitOfWork unitOfWork, ICurrentUser user, TimeProvider time, CancellationToken cancellationToken)
    {
        var companyId = user.OrganizationId ?? throw new ForbiddenAccessException("The access token has no active company.");
        var message = await store.GetEmailAsync(command.Id, companyId, cancellationToken) ?? throw new NotFoundException("Email", command.Id);
        if (message.Status != EmailStatuses.Failed)
        {
            throw new ConflictException("notification.email_not_failed", "Only a failed email can be retried.");
        }

        if (message.BodyRedacted)
        {
            throw new ConflictException("notification.email_redacted", "This security email was redacted and cannot be sent again; the user requests a new one.");
        }

        message.Retry(time.GetUtcNow());
        await audit.RecordAsync(new AuditEntry
        {
            Category = AuditCategories.Configuration,
            Action = "notification.email.retried",
            Summary = $"Failed {message.TypeCode} email to {message.ToMasked} queued again.",
            EntityType = "EmailMessage",
            EntityId = message.Id.ToString(),
        }, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return ToDto(message);
    }

    private static EmailMessageDto ToDto(EmailMessage m) =>
        new(m.Id, m.TypeCode, m.ToMasked, m.Subject, m.Status, m.SuppressReason, m.Attempts, m.LastError, m.CreatedAt, m.SentAt, m.NextAttemptAt);
}
