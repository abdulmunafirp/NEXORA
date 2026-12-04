using Microsoft.AspNetCore.Mvc;
using Nexora.BuildingBlocks.Application.Paging;
using Nexora.BuildingBlocks.Application.Responses;
using Nexora.BuildingBlocks.Security.Authorization;
using Nexora.BuildingBlocks.Web.Controllers;
using Nexora.Notification.Application;
using Wolverine;

namespace Nexora.Notification.Api.Controllers;

/// <summary>Body of a preference change.</summary>
public sealed record PreferencesRequest(IReadOnlyList<PreferenceChange> Preferences);

/// <summary>Body of a template save (row version of the existing company override; null when creating one).</summary>
public sealed record TemplateRequest(string? Subject, string? Title, string? BodyText, string? BodyHtml, uint? RowVersion);

/// <summary>Body of a template preview (the draft text; empty body = the saved template).</summary>
public sealed record PreviewRequest(string? Subject, string? Title, string? BodyText, string? BodyHtml);

/// <summary>
/// The signed-in user's in-app inbox and email preferences (Notifications.md §1.7–§1.8, §2): own rows of the active
/// company plus company-less rows (N6). No permission needed.
/// </summary>
[Route("api/v1/notifications")]
public sealed class NotificationsController(IMessageBus bus) : ApiControllerBase
{
    [HttpGet]
    public async Task<ActionResult<ApiResponse<PagedResult<NotificationDto>>>> List(
        [FromQuery] string? status, [FromQuery] int pageNumber = PagingLimits.MinPageNumber, [FromQuery] int pageSize = PagingLimits.DefaultPageSize, CancellationToken cancellationToken = default) =>
        OkResponse(await bus.InvokeAsync<PagedResult<NotificationDto>>(new ListMyNotifications(status, pageNumber, pageSize), cancellationToken));

    [HttpGet("unread-count")]
    public async Task<ActionResult<ApiResponse<UnreadCountDto>>> UnreadCount(CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<UnreadCountDto>(new GetUnreadCount(), cancellationToken));

    [HttpPost("{id:guid}/read")]
    public async Task<ActionResult<ApiResponse<object?>>> Read(Guid id, CancellationToken cancellationToken)
    {
        await bus.InvokeAsync(new MarkNotificationRead(id), cancellationToken);
        return OkResponse<object?>(null, "Marked as read.");
    }

    [HttpPost("read-all")]
    public async Task<ActionResult<ApiResponse<int>>> ReadAll(CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<int>(new MarkAllNotificationsRead(), cancellationToken), "All notifications marked as read.");

    [HttpPost("{id:guid}/archive")]
    public async Task<ActionResult<ApiResponse<object?>>> Archive(Guid id, CancellationToken cancellationToken)
    {
        await bus.InvokeAsync(new ArchiveNotification(id), cancellationToken);
        return OkResponse<object?>(null, "Archived.");
    }

    [HttpGet("preferences")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<PreferenceDto>>>> Preferences(CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<IReadOnlyList<PreferenceDto>>(new GetMyPreferences(), cancellationToken));

    [HttpPut("preferences")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<PreferenceDto>>>> SetPreferences([FromBody] PreferencesRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<IReadOnlyList<PreferenceDto>>(new SetMyPreferences(request.Preferences ?? []), cancellationToken));
}

/// <summary>Notification templates of the active company (Notifications.md §1.2, N4): global text read-only, company overrides editable.</summary>
[Route("api/v1/notifications/templates")]
public sealed class NotificationTemplatesController(IMessageBus bus) : ApiControllerBase
{
    [HttpGet]
    [HasPermission(NotificationPermissions.TemplateView)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<TemplateSummaryDto>>>> List(CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<IReadOnlyList<TemplateSummaryDto>>(new ListTemplates(), cancellationToken));

    [HttpGet("{typeCode}/{channel}")]
    [HasPermission(NotificationPermissions.TemplateView)]
    public async Task<ActionResult<ApiResponse<TemplateDetailDto>>> Get(string typeCode, string channel, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<TemplateDetailDto>(new GetTemplate(typeCode, channel), cancellationToken));

    [HttpPut("{typeCode}/{channel}")]
    [HasPermission(NotificationPermissions.TemplateConfigure)]
    public async Task<ActionResult<ApiResponse<TemplateDetailDto>>> Save(string typeCode, string channel, [FromBody] TemplateRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<TemplateDetailDto>(
            new SaveTemplate(typeCode, channel, request.Subject, request.Title, request.BodyText, request.BodyHtml, request.RowVersion), cancellationToken), "Template saved for the company.");

    [HttpDelete("{typeCode}/{channel}")]
    [HasPermission(NotificationPermissions.TemplateConfigure)]
    public async Task<ActionResult<ApiResponse<TemplateDetailDto>>> Reset(string typeCode, string channel, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<TemplateDetailDto>(new ResetTemplate(typeCode, channel), cancellationToken), "Template reset to the standard text.");

    [HttpPost("{typeCode}/{channel}/preview")]
    [HasPermission(NotificationPermissions.TemplateView)]
    public async Task<ActionResult<ApiResponse<TemplatePreviewDto>>> Preview(string typeCode, string channel, [FromBody] PreviewRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<TemplatePreviewDto>(
            new PreviewTemplate(typeCode, channel, request.Subject, request.Title, string.IsNullOrEmpty(request.BodyText) ? null : request.BodyText, request.BodyHtml), cancellationToken));
}

/// <summary>Email delivery log of the active company (addresses masked) and the retry of failed emails.</summary>
[Route("api/v1/notifications/emails")]
public sealed class EmailLogController(IMessageBus bus) : ApiControllerBase
{
    [HttpGet]
    [HasPermission(NotificationPermissions.DeliveryView)]
    public async Task<ActionResult<ApiResponse<PagedResult<EmailMessageDto>>>> List(
        [FromQuery] string? status, [FromQuery] string? type, [FromQuery] DateOnly? from, [FromQuery] DateOnly? to,
        [FromQuery] int pageNumber = PagingLimits.MinPageNumber, [FromQuery] int pageSize = PagingLimits.DefaultPageSize, CancellationToken cancellationToken = default) =>
        OkResponse(await bus.InvokeAsync<PagedResult<EmailMessageDto>>(new ListEmails(status, type, from, to, pageNumber, pageSize), cancellationToken));

    [HttpPost("{id:guid}/retry")]
    [HasPermission(NotificationPermissions.DeliveryRetry)]
    public async Task<ActionResult<ApiResponse<EmailMessageDto>>> Retry(Guid id, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<EmailMessageDto>(new RetryEmail(id), cancellationToken), "The email is queued again.");
}
