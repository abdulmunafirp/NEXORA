using Microsoft.AspNetCore.Mvc;
using Nexora.BuildingBlocks.Application.Paging;
using Nexora.BuildingBlocks.Application.Responses;
using Nexora.BuildingBlocks.Security.Authorization;
using Nexora.BuildingBlocks.Web.Controllers;
using Nexora.Purchasing.Application;
using Nexora.Purchasing.Application.Bills;
using Nexora.Purchasing.Application.JobWork;
using Wolverine;

namespace Nexora.Purchasing.Api.Controllers;

/// <summary>Body of <c>PUT /job-orders/{id}</c>.</summary>
public sealed record UpdateJobOrderRequest(JobOrderInput Order, uint RowVersion);

/// <summary>Body of <c>PUT /metal-issues/{id}</c>.</summary>
public sealed record UpdateMetalDocumentRequest(MetalDocumentInput Document, uint RowVersion);

/// <summary>Body of <c>PUT /job-receipts/{id}</c>.</summary>
public sealed record UpdateJobReceiptRequest(JobReceiptInput Receipt, uint RowVersion);

/// <summary>Body of the job-work state changes (cancel, confirm, complete, post, retry stock).</summary>
public sealed record JobWorkVersionRequest(uint RowVersion);

/// <summary>Job orders of the active company (KarigarJobWork.md §1.2); branch scope applies.</summary>
[Route("api/v1/purchasing/job-orders")]
public sealed class JobOrdersController(IMessageBus bus) : ApiControllerBase
{
    [HttpGet]
    [HasPermission(PurchasingPermissions.JobWorkView)]
    public async Task<ActionResult<ApiResponse<PagedResult<JobOrderSummaryDto>>>> List([FromQuery] ListJobOrders query, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<PagedResult<JobOrderSummaryDto>>(query, cancellationToken));

    [HttpGet("export")]
    [HasPermission(PurchasingPermissions.JobWorkExport)]
    public async Task<ActionResult<ApiResponse<ExportResult<JobOrderSummaryDto>>>> Export([FromQuery] ExportJobOrders query, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<ExportResult<JobOrderSummaryDto>>(query, cancellationToken));

    [HttpGet("{id:guid}")]
    [HasPermission(PurchasingPermissions.JobWorkView)]
    public async Task<ActionResult<ApiResponse<JobOrderDto>>> Get(Guid id, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<JobOrderDto>(new GetJobOrder(id), cancellationToken));

    [HttpPost]
    [HasPermission(PurchasingPermissions.JobWorkCreate)]
    public async Task<ActionResult<ApiResponse<JobOrderDto>>> Create(JobOrderInput order, CancellationToken cancellationToken)
    {
        var result = await bus.InvokeAsync<JobOrderDto>(new CreateJobOrder(order), cancellationToken);
        return CreatedResponse($"/api/v1/purchasing/job-orders/{result.Id}", result);
    }

    [HttpPut("{id:guid}")]
    [HasPermission(PurchasingPermissions.JobWorkCreate)]
    public async Task<ActionResult<ApiResponse<JobOrderDto>>> Update(Guid id, UpdateJobOrderRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<JobOrderDto>(new UpdateJobOrder(id, request.Order, request.RowVersion), cancellationToken));

    [HttpPost("{id:guid}/cancel")]
    [HasPermission(PurchasingPermissions.JobWorkCreate)]
    public async Task<ActionResult<ApiResponse<JobOrderDto>>> Cancel(Guid id, JobWorkVersionRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<JobOrderDto>(new CancelJobOrder(id, request.RowVersion), cancellationToken));

    /// <summary>Numbers the order (<c>JO/…</c>) and opens it; its terms are fixed from then on.</summary>
    [HttpPost("{id:guid}/confirm")]
    [HasPermission(PurchasingPermissions.JobWorkCreate)]
    public async Task<ActionResult<ApiResponse<JobOrderDto>>> Confirm(Guid id, JobWorkVersionRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<JobOrderDto>(new ConfirmJobOrder(id, request.RowVersion), cancellationToken));

    [HttpPost("{id:guid}/complete")]
    [HasPermission(PurchasingPermissions.JobWorkCreate)]
    public async Task<ActionResult<ApiResponse<JobOrderDto>>> Complete(Guid id, JobWorkVersionRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<JobOrderDto>(new CompleteJobOrder(id, request.RowVersion), cancellationToken));
}

/// <summary>Karigar metal issues and returns (KarigarJobWork.md §1.3): posted without Workflow; Inventory moves the metal, then the journal follows.</summary>
[Route("api/v1/purchasing/metal-issues")]
public sealed class MetalDocumentsController(IMessageBus bus) : ApiControllerBase
{
    [HttpGet]
    [HasPermission(PurchasingPermissions.JobWorkView)]
    public async Task<ActionResult<ApiResponse<PagedResult<MetalDocumentSummaryDto>>>> List([FromQuery] ListMetalDocuments query, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<PagedResult<MetalDocumentSummaryDto>>(query, cancellationToken));

    [HttpGet("export")]
    [HasPermission(PurchasingPermissions.JobWorkExport)]
    public async Task<ActionResult<ApiResponse<ExportResult<MetalDocumentSummaryDto>>>> Export([FromQuery] ExportMetalDocuments query, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<ExportResult<MetalDocumentSummaryDto>>(query, cancellationToken));

    [HttpGet("{id:guid}")]
    [HasPermission(PurchasingPermissions.JobWorkView)]
    public async Task<ActionResult<ApiResponse<MetalDocumentDto>>> Get(Guid id, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<MetalDocumentDto>(new GetMetalDocument(id), cancellationToken));

    [HttpPost]
    [HasPermission(PurchasingPermissions.JobWorkIssue)]
    public async Task<ActionResult<ApiResponse<MetalDocumentDto>>> Create(MetalDocumentInput document, CancellationToken cancellationToken)
    {
        var result = await bus.InvokeAsync<MetalDocumentDto>(new CreateMetalDocument(document), cancellationToken);
        return CreatedResponse($"/api/v1/purchasing/metal-issues/{result.Id}", result);
    }

    [HttpPut("{id:guid}")]
    [HasPermission(PurchasingPermissions.JobWorkIssue)]
    public async Task<ActionResult<ApiResponse<MetalDocumentDto>>> Update(Guid id, UpdateMetalDocumentRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<MetalDocumentDto>(new UpdateMetalDocument(id, request.Document, request.RowVersion), cancellationToken));

    [HttpPost("{id:guid}/cancel")]
    [HasPermission(PurchasingPermissions.JobWorkIssue)]
    public async Task<ActionResult<ApiResponse<MetalDocumentDto>>> Cancel(Guid id, JobWorkVersionRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<MetalDocumentDto>(new CancelMetalDocument(id, request.RowVersion), cancellationToken));

    [HttpPost("{id:guid}/post")]
    [HasPermission(PurchasingPermissions.JobWorkIssue)]
    public async Task<ActionResult<ApiResponse<MetalDocumentDto>>> Post(Guid id, JobWorkVersionRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<MetalDocumentDto>(new PostMetalDocument(id, request.RowVersion), cancellationToken));

    [HttpPost("{id:guid}/retry-stock")]
    [HasPermission(PurchasingPermissions.JobWorkIssue)]
    public async Task<ActionResult<ApiResponse<MetalDocumentDto>>> RetryStock(Guid id, JobWorkVersionRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<MetalDocumentDto>(new RetryMetalDocumentStock(id, request.RowVersion), cancellationToken));

    [HttpPost("preview")]
    [HasPermission(PurchasingPermissions.JobWorkView)]
    public async Task<ActionResult<ApiResponse<MetalPreviewDto>>> Preview(MetalDocumentInput document, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<MetalPreviewDto>(new PreviewMetalDocument(document), cancellationToken));
}

/// <summary>Job-work receipts (KarigarJobWork.md §1.4): finished pieces from karigars, posted without Workflow.</summary>
[Route("api/v1/purchasing/job-receipts")]
public sealed class JobReceiptsController(IMessageBus bus) : ApiControllerBase
{
    [HttpGet]
    [HasPermission(PurchasingPermissions.JobWorkView)]
    public async Task<ActionResult<ApiResponse<PagedResult<JobReceiptSummaryDto>>>> List([FromQuery] ListJobReceipts query, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<PagedResult<JobReceiptSummaryDto>>(query, cancellationToken));

    [HttpGet("export")]
    [HasPermission(PurchasingPermissions.JobWorkExport)]
    public async Task<ActionResult<ApiResponse<ExportResult<JobReceiptSummaryDto>>>> Export([FromQuery] ExportJobReceipts query, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<ExportResult<JobReceiptSummaryDto>>(query, cancellationToken));

    [HttpGet("{id:guid}")]
    [HasPermission(PurchasingPermissions.JobWorkView)]
    public async Task<ActionResult<ApiResponse<JobReceiptDto>>> Get(Guid id, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<JobReceiptDto>(new GetJobReceipt(id), cancellationToken));

    [HttpPost]
    [HasPermission(PurchasingPermissions.JobWorkReceive)]
    public async Task<ActionResult<ApiResponse<JobReceiptDto>>> Create(JobReceiptInput receipt, CancellationToken cancellationToken)
    {
        var result = await bus.InvokeAsync<JobReceiptDto>(new CreateJobReceipt(receipt), cancellationToken);
        return CreatedResponse($"/api/v1/purchasing/job-receipts/{result.Id}", result);
    }

    [HttpPut("{id:guid}")]
    [HasPermission(PurchasingPermissions.JobWorkReceive)]
    public async Task<ActionResult<ApiResponse<JobReceiptDto>>> Update(Guid id, UpdateJobReceiptRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<JobReceiptDto>(new UpdateJobReceipt(id, request.Receipt, request.RowVersion), cancellationToken));

    [HttpPost("{id:guid}/cancel")]
    [HasPermission(PurchasingPermissions.JobWorkReceive)]
    public async Task<ActionResult<ApiResponse<JobReceiptDto>>> Cancel(Guid id, JobWorkVersionRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<JobReceiptDto>(new CancelJobReceipt(id, request.RowVersion), cancellationToken));

    [HttpPost("{id:guid}/post")]
    [HasPermission(PurchasingPermissions.JobWorkReceive)]
    public async Task<ActionResult<ApiResponse<JobReceiptDto>>> Post(Guid id, JobWorkVersionRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<JobReceiptDto>(new PostJobReceipt(id, request.RowVersion), cancellationToken));

    [HttpPost("{id:guid}/retry-stock")]
    [HasPermission(PurchasingPermissions.JobWorkReceive)]
    public async Task<ActionResult<ApiResponse<JobReceiptDto>>> RetryStock(Guid id, JobWorkVersionRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<JobReceiptDto>(new RetryJobReceiptStock(id, request.RowVersion), cancellationToken));

    [HttpPost("preview")]
    [HasPermission(PurchasingPermissions.JobWorkView)]
    public async Task<ActionResult<ApiResponse<ReceiptPreviewDto>>> Preview(JobReceiptInput receipt, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<ReceiptPreviewDto>(new PreviewJobReceipt(receipt), cancellationToken));
}

/// <summary>Karigar metal balances and ledgers (KarigarJobWork.md §1.5).</summary>
[Route("api/v1/purchasing/karigar-metal")]
public sealed class KarigarMetalController(IMessageBus bus) : ApiControllerBase
{
    [HttpGet("balances")]
    [HasPermission(PurchasingPermissions.MetalView)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<KarigarBalanceDto>>>> Balances([FromQuery] ListKarigarBalances query, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<IReadOnlyList<KarigarBalanceDto>>(query, cancellationToken));

    [HttpGet("balances/export")]
    [HasPermission(PurchasingPermissions.MetalExport)]
    public async Task<ActionResult<ApiResponse<ExportResult<KarigarBalanceDto>>>> ExportBalances([FromQuery] ExportKarigarBalances query, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<ExportResult<KarigarBalanceDto>>(query, cancellationToken));

    [HttpGet("{partyId:guid}/ledger")]
    [HasPermission(PurchasingPermissions.MetalView)]
    public async Task<ActionResult<ApiResponse<KarigarLedgerDto>>> Ledger(
        Guid partyId, [FromQuery] Guid unitId, [FromQuery] Guid metalId, [FromQuery] DateOnly? from, [FromQuery] DateOnly? to, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<KarigarLedgerDto>(new GetKarigarLedger(partyId, unitId, metalId, from, to), cancellationToken));

    [HttpGet("{partyId:guid}/ledger/export")]
    [HasPermission(PurchasingPermissions.MetalExport)]
    public async Task<ActionResult<ApiResponse<ExportResult<KarigarLedgerRowDto>>>> ExportLedger(
        Guid partyId, [FromQuery] Guid unitId, [FromQuery] Guid metalId, [FromQuery] DateOnly? from, [FromQuery] DateOnly? to, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<ExportResult<KarigarLedgerRowDto>>(new ExportKarigarLedger(partyId, unitId, metalId, from, to), cancellationToken));
}

/// <summary>Options of the job-work drawers (branches, categories, purities, karigars, lots, order lines, receiving locations).</summary>
[Route("api/v1/purchasing/job-work/form")]
public sealed class JobWorkFormController(IMessageBus bus) : ApiControllerBase
{
    [HttpGet("options")]
    [HasPermission(PurchasingPermissions.JobWorkView)]
    public async Task<ActionResult<ApiResponse<JobWorkFormOptionsDto>>> Options(CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<JobWorkFormOptionsDto>(new GetJobWorkFormOptions(), cancellationToken));

    [HttpGet("karigars")]
    [HasPermission(PurchasingPermissions.JobWorkView)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<SupplierOptionDto>>>> Karigars([FromQuery] string? q, [FromQuery] Guid? unitId, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<IReadOnlyList<SupplierOptionDto>>(new SearchKarigars(q, unitId), cancellationToken));

    [HttpGet("karigar-lots")]
    [HasPermission(PurchasingPermissions.JobWorkView)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<KarigarLotOptionDto>>>> Lots([FromQuery] Guid unitId, [FromQuery] Guid metalId, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<IReadOnlyList<KarigarLotOptionDto>>(new GetKarigarLots(unitId, metalId), cancellationToken));

    [HttpGet("job-order-lines")]
    [HasPermission(PurchasingPermissions.JobWorkView)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<JobOrderLineOptionDto>>>> OrderLines([FromQuery] Guid jobOrderId, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<IReadOnlyList<JobOrderLineOptionDto>>(new GetJobOrderLineOptions(jobOrderId), cancellationToken));

    [HttpGet("receiving-locations")]
    [HasPermission(PurchasingPermissions.JobWorkView)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<LocationOptionDto>>>> Locations([FromQuery] Guid unitId, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<IReadOnlyList<LocationOptionDto>>(new GetReceivingLocations(unitId), cancellationToken));
}
