using Microsoft.AspNetCore.Mvc;
using Nexora.AccountingConfig.Application;
using Nexora.AccountingConfig.Application.Tax;
using Nexora.BuildingBlocks.Application.Responses;
using Nexora.BuildingBlocks.Security.Authorization;
using Nexora.BuildingBlocks.Web.Controllers;
using Wolverine;

namespace Nexora.AccountingConfig.Api.Controllers;

public sealed record UpdateTaxRegistrationRequest(TaxRegistrationDetails Registration, uint RowVersion);

public sealed record UpdateTaxCodeRequest(TaxCodeDetails TaxCode, uint RowVersion);

public sealed record UpdateHsnCodeRequest(HsnCodeDetails Hsn, uint RowVersion);

public sealed record TaxStatusRequest(uint RowVersion);

/// <summary>
/// Tax configuration (TaxConfiguration.md): tax regions (C1), the company's GST registrations, tax codes with dated rates,
/// HSN / SAC codes, the GST template and the test panel's resolve preview (C2). Viewing needs <c>accounts.tax.view</c> and is
/// not audited; every change needs <c>accounts.tax.configure</c> and is audited. All data belongs to the session's company.
/// </summary>
[Route("api/v1/accounts/tax")]
public sealed class TaxController(IMessageBus bus) : ApiControllerBase
{
    private const string Base = "/api/v1/accounts/tax";

    /// <summary>The regions of a country (default <c>IN</c>), inactive included, ordered by code.</summary>
    [HttpGet("regions")]
    [HasPermission(AccountingConfigPermissions.TaxView)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<TaxRegionDto>>>> Regions([FromQuery] string? countryCode, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<IReadOnlyList<TaxRegionDto>>(new ListTaxRegions(countryCode), cancellationToken));

    /// <summary>The active company and its units, for choosing the unit of a registration or the seller in the test panel.</summary>
    [HttpGet("units")]
    [HasPermission(AccountingConfigPermissions.TaxView)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<TaxUnitDto>>>> Units(CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<IReadOnlyList<TaxUnitDto>>(new ListTaxUnits(), cancellationToken));

    // ---- Registrations --------------------------------------------------------------------------------------------------

    /// <summary>The company's and its units' registrations (GSTIN masked).</summary>
    [HttpGet("registrations")]
    [HasPermission(AccountingConfigPermissions.TaxView)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<TaxRegistrationDto>>>> Registrations(CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<IReadOnlyList<TaxRegistrationDto>>(new ListTaxRegistrations(), cancellationToken));

    [HttpGet("registrations/{id:guid}")]
    [HasPermission(AccountingConfigPermissions.TaxView)]
    public async Task<ActionResult<ApiResponse<TaxRegistrationDto>>> Registration(Guid id, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<TaxRegistrationDto>(new GetTaxRegistration(id), cancellationToken));

    /// <summary>Adds a registration for the company or one of its units (GSTIN checked: pattern, check character, active state).</summary>
    [HttpPost("registrations")]
    [HasPermission(AccountingConfigPermissions.TaxConfigure)]
    public async Task<ActionResult<ApiResponse<TaxRegistrationDto>>> CreateRegistration([FromBody] CreateTaxRegistration command, CancellationToken cancellationToken)
    {
        var registration = await bus.InvokeAsync<TaxRegistrationDto>(command, cancellationToken);
        return CreatedResponse($"{Base}/registrations/{registration.Id}", registration);
    }

    /// <summary>Changes type, names and dates (closing = an effective-to date). GSTIN and unit never change.</summary>
    [HttpPut("registrations/{id:guid}")]
    [HasPermission(AccountingConfigPermissions.TaxConfigure)]
    public async Task<ActionResult<ApiResponse<TaxRegistrationDto>>> UpdateRegistration(Guid id, [FromBody] UpdateTaxRegistrationRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<TaxRegistrationDto>(new UpdateTaxRegistration(id, request.Registration, request.RowVersion), cancellationToken));

    [HttpPost("registrations/{id:guid}/deactivate")]
    [HasPermission(AccountingConfigPermissions.TaxConfigure)]
    public async Task<ActionResult<ApiResponse<TaxRegistrationDto>>> DeactivateRegistration(Guid id, [FromBody] TaxStatusRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<TaxRegistrationDto>(new SetTaxRegistrationStatus(id, false, request.RowVersion), cancellationToken));

    [HttpPost("registrations/{id:guid}/reactivate")]
    [HasPermission(AccountingConfigPermissions.TaxConfigure)]
    public async Task<ActionResult<ApiResponse<TaxRegistrationDto>>> ReactivateRegistration(Guid id, [FromBody] TaxStatusRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<TaxRegistrationDto>(new SetTaxRegistrationStatus(id, true, request.RowVersion), cancellationToken));

    /// <summary>The full GSTIN (audited as a <c>Security</c> record).</summary>
    [HttpGet("registrations/{id:guid}/gstin")]
    [HasPermission(AccountingConfigPermissions.TaxConfigure)]
    public async Task<ActionResult<ApiResponse<TaxRegistrationGstinDto>>> RevealGstin(Guid id, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<TaxRegistrationGstinDto>(new RevealTaxRegistrationGstin(id), cancellationToken));

    // ---- Codes and rates ------------------------------------------------------------------------------------------------

    [HttpGet("codes")]
    [HasPermission(AccountingConfigPermissions.TaxView)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<TaxCodeDto>>>> Codes(CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<IReadOnlyList<TaxCodeDto>>(new ListTaxCodes(), cancellationToken));

    [HttpGet("codes/{id:guid}")]
    [HasPermission(AccountingConfigPermissions.TaxView)]
    public async Task<ActionResult<ApiResponse<TaxCodeDto>>> Code(Guid id, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<TaxCodeDto>(new GetTaxCode(id), cancellationToken));

    /// <summary>Creates a code with its first rate version.</summary>
    [HttpPost("codes")]
    [HasPermission(AccountingConfigPermissions.TaxConfigure)]
    public async Task<ActionResult<ApiResponse<TaxCodeDto>>> CreateCode([FromBody] CreateTaxCode command, CancellationToken cancellationToken)
    {
        var code = await bus.InvokeAsync<TaxCodeDto>(command, cancellationToken);
        return CreatedResponse($"{Base}/codes/{code.Id}", code);
    }

    [HttpPut("codes/{id:guid}")]
    [HasPermission(AccountingConfigPermissions.TaxConfigure)]
    public async Task<ActionResult<ApiResponse<TaxCodeDto>>> UpdateCode(Guid id, [FromBody] UpdateTaxCodeRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<TaxCodeDto>(new UpdateTaxCode(id, request.TaxCode, request.RowVersion), cancellationToken));

    [HttpPost("codes/{id:guid}/deactivate")]
    [HasPermission(AccountingConfigPermissions.TaxConfigure)]
    public async Task<ActionResult<ApiResponse<TaxCodeDto>>> DeactivateCode(Guid id, [FromBody] TaxStatusRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<TaxCodeDto>(new SetTaxCodeStatus(id, false, request.RowVersion), cancellationToken));

    [HttpPost("codes/{id:guid}/reactivate")]
    [HasPermission(AccountingConfigPermissions.TaxConfigure)]
    public async Task<ActionResult<ApiResponse<TaxCodeDto>>> ReactivateCode(Guid id, [FromBody] TaxStatusRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<TaxCodeDto>(new SetTaxCodeStatus(id, true, request.RowVersion), cancellationToken));

    /// <summary>Adds a future rate version (effective after the company's today).</summary>
    [HttpPost("codes/{id:guid}/rates")]
    [HasPermission(AccountingConfigPermissions.TaxConfigure)]
    public async Task<ActionResult<ApiResponse<TaxCodeDto>>> AddRate(Guid id, [FromBody] TaxRateInput rate, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<TaxCodeDto>(new AddTaxRate(id, rate), cancellationToken));

    /// <summary>Changes a future rate version; a version in effect answers 409 <c>tax.rate_in_effect</c>.</summary>
    [HttpPut("codes/{id:guid}/rates/{rateId:guid}")]
    [HasPermission(AccountingConfigPermissions.TaxConfigure)]
    public async Task<ActionResult<ApiResponse<TaxCodeDto>>> ChangeRate(Guid id, Guid rateId, [FromBody] TaxRateInput rate, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<TaxCodeDto>(new ChangeTaxRate(id, rateId, rate), cancellationToken));

    /// <summary>Removes a future rate version; a version in effect answers 409 <c>tax.rate_in_effect</c>.</summary>
    [HttpDelete("codes/{id:guid}/rates/{rateId:guid}")]
    [HasPermission(AccountingConfigPermissions.TaxConfigure)]
    public async Task<ActionResult<ApiResponse<TaxCodeDto>>> RemoveRate(Guid id, Guid rateId, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<TaxCodeDto>(new RemoveTaxRate(id, rateId), cancellationToken));

    /// <summary>Copies the GST template into the company (existing codes are skipped, never changed).</summary>
    [HttpPost("codes/apply-template")]
    [HasPermission(AccountingConfigPermissions.TaxConfigure)]
    public async Task<ActionResult<ApiResponse<TaxTemplateResultDto>>> ApplyTemplate(CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<TaxTemplateResultDto>(new ApplyTaxTemplate(), cancellationToken));

    // ---- HSN / SAC ------------------------------------------------------------------------------------------------------

    [HttpGet("hsn")]
    [HasPermission(AccountingConfigPermissions.TaxView)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<HsnCodeDto>>>> Hsn(CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<IReadOnlyList<HsnCodeDto>>(new ListHsnCodes(), cancellationToken));

    [HttpPost("hsn")]
    [HasPermission(AccountingConfigPermissions.TaxConfigure)]
    public async Task<ActionResult<ApiResponse<HsnCodeDto>>> CreateHsn([FromBody] HsnCodeDetails hsn, CancellationToken cancellationToken)
    {
        var created = await bus.InvokeAsync<HsnCodeDto>(new CreateHsnCode(hsn), cancellationToken);
        return CreatedResponse($"{Base}/hsn/{created.Id}", created);
    }

    [HttpPut("hsn/{id:guid}")]
    [HasPermission(AccountingConfigPermissions.TaxConfigure)]
    public async Task<ActionResult<ApiResponse<HsnCodeDto>>> UpdateHsn(Guid id, [FromBody] UpdateHsnCodeRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<HsnCodeDto>(new UpdateHsnCode(id, request.Hsn, request.RowVersion), cancellationToken));

    [HttpPost("hsn/{id:guid}/deactivate")]
    [HasPermission(AccountingConfigPermissions.TaxConfigure)]
    public async Task<ActionResult<ApiResponse<HsnCodeDto>>> DeactivateHsn(Guid id, [FromBody] TaxStatusRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<HsnCodeDto>(new SetHsnCodeStatus(id, false, request.RowVersion), cancellationToken));

    [HttpPost("hsn/{id:guid}/reactivate")]
    [HasPermission(AccountingConfigPermissions.TaxConfigure)]
    public async Task<ActionResult<ApiResponse<HsnCodeDto>>> ReactivateHsn(Guid id, [FromBody] TaxStatusRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<HsnCodeDto>(new SetHsnCodeStatus(id, true, request.RowVersion), cancellationToken));

    // ---- Test panel -----------------------------------------------------------------------------------------------------

    /// <summary>
    /// The same calculation as gRPC <c>TaxService.Resolve</c> for the session's company (the seller GSTIN masked). Resolution
    /// problems answer 422 with <c>tax.registration_missing</c>, <c>tax.code_unknown</c>, <c>tax.rate_missing</c>,
    /// <c>tax.hsn_unknown</c>, <c>tax.state_unknown</c> or <c>tax.unit_invalid</c>. Nothing is written.
    /// </summary>
    [HttpPost("resolve-preview")]
    [HasPermission(AccountingConfigPermissions.TaxView)]
    public async Task<ActionResult<ApiResponse<TaxResolutionDto>>> ResolvePreview([FromBody] PreviewTax query, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<TaxResolutionDto>(query, cancellationToken));
}
