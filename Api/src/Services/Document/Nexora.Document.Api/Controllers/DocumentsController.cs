using Microsoft.AspNetCore.Mvc;
using Nexora.BuildingBlocks.Application.Responses;
using Nexora.BuildingBlocks.Web.Controllers;
using Nexora.Document.Application;

namespace Nexora.Document.Api.Controllers;

/// <summary>Body of a removal.</summary>
public sealed record RemoveDocumentRequest(string? Reason);

/// <summary>
/// Attachments (DocumentManagement.md §1.3–§1.4). No permission keys of their own: every call asks the owning service
/// with the caller's token. Storage keys never appear in an answer; downloads are attachments with <c>nosniff</c>.
/// </summary>
[Route("api/v1/documents")]
public sealed class DocumentsController(DocumentService documents, ThumbnailService thumbnails) : ApiControllerBase
{
    [HttpPost]
    [Consumes("multipart/form-data")]
    public async Task<ActionResult<ApiResponse<DocumentDto>>> Upload([FromForm] string ownerType, [FromForm] Guid ownerId, IFormFile file, CancellationToken cancellationToken)
    {
        await using var content = file.OpenReadStream();
        var document = await documents.UploadAsync(ownerType, ownerId, file.FileName, content, cancellationToken);
        return CreatedResponse($"/api/v1/documents/{document.Id}", document, "File attached; it can be downloaded once the virus check is done.");
    }

    [HttpGet]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<DocumentDto>>>> List([FromQuery] string ownerType, [FromQuery] Guid ownerId, CancellationToken cancellationToken) =>
        OkResponse(await documents.ListAsync(ownerType, ownerId, cancellationToken));

    /// <summary>Thumbnails of records that carry images: the newest per record, or all of one record (<c>latestOnly=false</c>).</summary>
    [HttpGet("thumbnails")]
    public async Task<ActionResult<ApiResponse<ThumbnailsDto>>> Thumbnails(
        [FromQuery] string ownerType, [FromQuery] Guid[] ownerIds, [FromQuery] bool latestOnly = true, CancellationToken cancellationToken = default) =>
        OkResponse(await thumbnails.ListAsync(ownerType, ownerIds, latestOnly, cancellationToken));

    [HttpGet("{id:guid}/content")]
    public async Task<IActionResult> Download(Guid id, CancellationToken cancellationToken)
    {
        var content = await documents.DownloadAsync(id, cancellationToken);
        Response.Headers.XContentTypeOptions = "nosniff";
        return File(content.Content, content.ContentType, content.FileName);
    }

    [HttpDelete("{id:guid}")]
    public async Task<ActionResult<ApiResponse<object?>>> Remove(Guid id, [FromBody] RemoveDocumentRequest request, CancellationToken cancellationToken)
    {
        await documents.RemoveAsync(id, request.Reason, cancellationToken);
        return OkResponse<object?>(null, "Attachment removed.");
    }
}
