using Microsoft.Extensions.Logging;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.BuildingBlocks.Application.Numbering;
using Nexora.BuildingBlocks.Domain;
using Nexora.Contracts.IntegrationEvents.Accounting;
using Nexora.Contracts.IntegrationEvents.Inventory;
using Nexora.Contracts.IntegrationEvents.Sales;
using Nexora.Contracts.IntegrationEvents.Workflow;
using Nexora.Sales.Application.Controls;
using Nexora.Sales.Application.Invoices;
using Nexora.Sales.Application.Organizations;
using Nexora.Sales.Domain.OldGold;
using Nexora.Sales.Domain.Orders;
using Nexora.Sales.Domain.Organizations;
using Nexora.Sales.Domain.Pricing;

namespace Nexora.Sales.Application.OldGold;

/// <summary>The fine rate of a metal at a time: the basis purity (board-rate basis of the metal), its board rate and the derived fine rate (OG-R4).</summary>
public sealed record OldGoldRate(PurityFacts Basis, decimal BasisRate, decimal FineRate);

/// <summary>A receipt checked for a save or a preview: branch, today, the open year, settings, customer, order, location, payment, lines and the rate.</summary>
public sealed record PreparedOldGold(
    SalesOrganization Unit, DateOnly Today, FinancialYearFacts Year, SalesSettings Settings, OldGoldCustomer Customer, PartyFacts Party, OldGoldOrderRef? Order,
    OldGoldLocation Location, OldGoldPayment? Payment, IReadOnlyList<OldGoldLineValues> Lines, OldGoldRate Rate);

/// <summary>
/// The checks of old-gold receipts shared by the save, the preview and <i>Post</i> (OldGoldExchange.md §1.4): branch in the user's scope;
/// customer OG-R1 (Customer / Both, active, served by the branch, registration <c>Consumer</c> / <c>Unregistered</c>; none = the branch's
/// walk-in); the customer's open Custom order (OG-R8); a receivable location of the branch; the bank / cash account of the branch (OG-R7);
/// lines of active <c>Metal</c> categories of one metal with a purity of that metal (OG-R2); a deduction below the setting only with
/// <c>sales.oldgold.override</c> (OG-R3, 403); the fine rate of now (OG-R4, 422 <c>rate.missing</c>); today in an open period.
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class OldGoldPreparation(
    SalesOrganizationResolver organizations, IPartyDirectory parties, IFinancialYears years, ISalesSettings settings, IInventoryCatalogue inventory, IBankAccounts bankAccounts,
    IOrderRepository orders, IPermissionProbe permissions, IDataScope dataScope, TimeProvider clock)
{
    public async Task<PreparedOldGold> PrepareAsync(SalesOrganization company, OldGoldReceiptInput input, OldGoldReceipt? existing, bool preview,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(company);
        ArgumentNullException.ThrowIfNull(input);
        var unit = await organizations.RequireUnitAsync(company, input.UnitId ?? Guid.Empty, "unitId", cancellationToken);
        if (!(dataScope.IsIgnored || (dataScope.Current is { Granted: true } scope && (scope.AllUnits || scope.UnitIds.Contains(unit.Id)))))
        {
            throw new DataScopeDeniedException(OldGoldService.EntityType, company.Id, unit.Id);
        }

        if (existing is not null && existing.OrganizationUnitId != unit.Id)
        {
            throw SalesValidation.Invalid(SalesErrors.UnitInvalid, "unitId", "A draft stays in its branch; cancel it and start a new one.");
        }

        var companySettings = await settings.GetAsync(company.Id, cancellationToken);
        var now = clock.GetUtcNow();
        var today = companySettings.LocalDate(now);
        var year = await RequireYearAsync(company.Id, today, cancellationToken);
        var settlement = input.Settlement ?? OldGoldSettlements.PayOut;
        var (customer, party) = await CustomerAsync(company, unit, input, settlement, preview, cancellationToken);
        var order = input.OrderId is { } orderId ? await OrderAsync(company, party, settlement, orderId, cancellationToken) : null;
        var location = await LocationAsync(company, unit, input.LocationId, cancellationToken);
        var payment = await PaymentAsync(company, unit, input, settlement, preview, cancellationToken);
        var (lines, rate) = await LinesAsync(company, companySettings, input.Lines ?? [], now, cancellationToken);
        return new PreparedOldGold(unit, today, year, companySettings, customer, party, order, location, payment, lines, rate);
    }

    /// <summary>The fine rate of the metal now: basis purity of the metal with today's board rate (422 <c>rate.missing</c> without either).</summary>
    public async Task<OldGoldRate> RateAsync(Guid organizationId, Guid metalId, string metalCode, DateTimeOffset at, CancellationToken cancellationToken)
    {
        var puritiesTask = inventory.GetPuritiesAsync(organizationId, cancellationToken);
        var ratesTask = inventory.GetRatesAsync(organizationId, at, cancellationToken);
        await Task.WhenAll(puritiesTask, ratesTask);
        return Rate(await puritiesTask, await ratesTask, metalId, metalCode);
    }

    /// <summary>Today in the company's time zone, in an open period (422 <c>sales.period_not_found</c> / <c>sales.period_not_open</c>).</summary>
    public async Task<(DateOnly Today, FinancialYearFacts Year, SalesSettings Settings)> TodayAsync(Guid organizationId, CancellationToken cancellationToken)
    {
        var companySettings = await settings.GetAsync(organizationId, cancellationToken);
        var today = companySettings.LocalDate(clock.GetUtcNow());
        return (today, await RequireYearAsync(organizationId, today, cancellationToken), companySettings);
    }

    /// <summary>The open year of a date (the posting after an approval, dated at <i>Post</i>).</summary>
    public async Task<FinancialYearFacts> RequireYearAsync(Guid organizationId, DateOnly date, CancellationToken cancellationToken)
    {
        var year = await years.ForDateAsync(organizationId, date, cancellationToken)
            ?? throw new DomainException(SalesErrors.PeriodNotFound, $"No financial year covers {SalesFormat.Date(date)}.");
        return string.Equals(year.PeriodStatus, "Open", StringComparison.Ordinal)
            ? year
            : throw new DomainException(SalesErrors.PeriodNotOpen, $"The period of {SalesFormat.Date(date)} is not open; old gold cannot be entered.");
    }

    public Task<PartyFacts> PartyAsync(Guid organizationId, Guid customerId, CancellationToken cancellationToken) =>
        parties.GetAsync(organizationId, customerId, cancellationToken);

    /// <summary>The branch's walk-in customer: the one of the branch, else the company's (as invoices).</summary>
    public async Task<PartyFacts?> WalkInAsync(Guid organizationId, Guid unitId, CancellationToken cancellationToken)
    {
        var found = await parties.SearchAsync(organizationId, "Customer", null, SalesInvoicePricing.WalkInCodePrefix, unitId, 100, cancellationToken);
        return found.Where(p => p.IsWalkIn && p.Active && (p.WalkInUnitId is null || p.WalkInUnitId == unitId)).OrderByDescending(p => p.WalkInUnitId == unitId).FirstOrDefault();
    }

    private static OldGoldRate Rate(IReadOnlyList<PurityFacts> purities, IReadOnlyList<BoardRateFacts> rates, Guid metalId, string metalCode)
    {
        var basis = purities.FirstOrDefault(p => p.MetalId == metalId && p.IsRateBasis && p.Active)
            ?? throw new DomainException(SalesErrors.RateMissing, $"{metalCode} has no board-rate basis purity; set one in the purities first.");
        var rate = rates.FirstOrDefault(r => r.PurityId == basis.Id)?.RatePerGram is { } value && value > 0m
            ? value
            : throw new DomainException(SalesErrors.RateMissing, $"There is no board rate for {basis.Code} today; enter today's rate first.");
        return new OldGoldRate(basis, rate, OldGoldPricing.FineRate(rate, basis.PurityPercent));
    }

    private async Task<(OldGoldCustomer Customer, PartyFacts Party)> CustomerAsync(
        SalesOrganization company, SalesOrganization unit, OldGoldReceiptInput input, string settlement, bool preview, CancellationToken cancellationToken)
    {
        var party = input.CustomerId is { } id
            ? await parties.GetAsync(company.Id, id, cancellationToken)
            : await WalkInAsync(company.Id, unit.Id, cancellationToken)
                ?? throw SalesValidation.Invalid(OldGoldErrors.CustomerInvalid, "customerId", "The branch has no walk-in customer; create it in Parties or choose a customer.");
        if (!party.Found || party.PartyType is not ("Customer" or "Both") || !party.Active)
        {
            throw SalesValidation.Invalid(OldGoldErrors.CustomerInvalid, "customerId", party.Found ? $"Customer {party.Code} is not an active customer." : "Choose a customer of the company.");
        }

        if (!party.IsWalkIn && party.BranchUnitIds.Count > 0 && !party.BranchUnitIds.Intersect(SalesOrganizationResolver.PathIds(unit)).Any())
        {
            throw SalesValidation.Invalid(OldGoldErrors.CustomerInvalid, "customerId", $"Customer {party.Code} is not served by this branch.");
        }

        if (!party.IsWalkIn && !OldGoldSellers.RegistrationTypes.Contains(party.RegistrationType ?? string.Empty))
        {
            throw SalesValidation.Invalid(OldGoldErrors.CustomerInvalid, "customerId",
                $"Customer {party.Code} is {party.RegistrationType ?? "not classified"}; old gold is bought from consumers and unregistered persons only (a registered dealer issues a bill).");
        }

        if (party.IsWalkIn && settlement == OldGoldSettlements.MetalCredit)
        {
            throw SalesValidation.Invalid(OldGoldErrors.WalkInCredit, "customerId", "Old gold is held for a named customer only; a walk-in customer is paid now.");
        }

        if (party.IsWalkIn && !preview && (string.IsNullOrWhiteSpace(input.WalkInName) || string.IsNullOrWhiteSpace(input.WalkInMobile)))
        {
            throw SalesValidation.Invalid(OldGoldErrors.WalkInDetails, string.IsNullOrWhiteSpace(input.WalkInName) ? "walkInName" : "walkInMobile",
                "Enter the walk-in seller's name and mobile number.");
        }

        var customer = new OldGoldCustomer(party.Id, party.Name, party.Code, party.IsWalkIn, party.IsWalkIn ? input.WalkInName?.Trim() : null,
            party.IsWalkIn ? input.WalkInMobile?.Trim() : null, party.RegistrationType);
        return (customer, party);
    }

    private async Task<OldGoldOrderRef> OrderAsync(SalesOrganization company, PartyFacts party, string settlement, Guid orderId, CancellationToken cancellationToken)
    {
        if (settlement != OldGoldSettlements.MetalCredit)
        {
            throw SalesValidation.Invalid(OldGoldErrors.OrderInvalid, "orderId", "Only old gold held for the customer (MetalCredit) is linked to a sales order.");
        }

        var order = await orders.GetAsync(company.Id, orderId, cancellationToken);
        if (order is null || order.CustomerId != party.Id || order.OrderType != SalesOrderTypes.Custom || order.Number is null
            || order.Status is not (SalesOrderStatuses.Confirmed or SalesOrderStatuses.InProduction or SalesOrderStatuses.Ready or SalesOrderStatuses.PartlyInvoiced))
        {
            throw SalesValidation.Invalid(OldGoldErrors.OrderInvalid, "orderId", "Choose an open Custom order of this customer (not cancelled or invoiced).");
        }

        return new OldGoldOrderRef(order.Id, order.Number);
    }

    private async Task<OldGoldLocation> LocationAsync(SalesOrganization company, SalesOrganization unit, Guid? locationId, CancellationToken cancellationToken)
    {
        var id = locationId ?? Guid.Empty;
        var location = (await inventory.GetLocationsAsync(company.Id, null, [id], cancellationToken)).FirstOrDefault(l => l.Id == id);
        return location is { Receivable: true } && location.UnitId == unit.Id
            ? new OldGoldLocation(location.Id, location.Name)
            : throw SalesValidation.Invalid(OldGoldErrors.LocationInvalid, "locationId", "Choose an active location of the branch (not a karigar, in-transit or melting location).");
    }

    private async Task<OldGoldPayment?> PaymentAsync(
        SalesOrganization company, SalesOrganization unit, OldGoldReceiptInput input, string settlement, bool preview, CancellationToken cancellationToken)
    {
        if (settlement == OldGoldSettlements.MetalCredit)
        {
            return input.PaymentMode is null && input.BankAccountId is null
                ? null
                : throw SalesValidation.Invalid(OldGoldErrors.AccountInvalid, "paymentMode", "Old gold held for the customer is not paid; leave the payment empty.");
        }

        if (preview && (input.PaymentMode is null || input.BankAccountId is null))
        {
            return null;
        }

        if (input.PaymentMode is not { } mode || input.BankAccountId is not { } accountId)
        {
            throw SalesValidation.Invalid(OldGoldErrors.AccountInvalid, input.PaymentMode is null ? "paymentMode" : "bankAccountId", "Choose how the old gold is paid and the bank or cash account.");
        }

        var found = (await bankAccounts.ListAsync(company.Id, unit.Id, cancellationToken)).FirstOrDefault(a => a.Id == accountId)
            ?? throw SalesValidation.Invalid(OldGoldErrors.AccountInvalid, "bankAccountId", "Choose a bank or cash account of the branch.");
        if (string.Equals(found.Kind, "Cash", StringComparison.Ordinal) != (mode == AdvanceModes.Cash))
        {
            throw SalesValidation.Invalid(OldGoldErrors.AccountInvalid, "bankAccountId", mode == AdvanceModes.Cash ? "Cash is paid from a cash account." : $"{mode} is paid from a bank account.");
        }

        var account = new BankAccountRef(found.Id, found.MaskedNumber is null ? found.Name : $"{found.Name} {found.MaskedNumber}", found.Kind);
        return new OldGoldPayment(mode, account, input.PaymentReference);
    }

    private async Task<(IReadOnlyList<OldGoldLineValues> Lines, OldGoldRate Rate)> LinesAsync(
        SalesOrganization company, SalesSettings companySettings, IReadOnlyList<OldGoldLineInput> lines, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var ids = lines.Select(l => l.CategoryId ?? Guid.Empty).Distinct().ToList();
        var categoriesTask = inventory.GetCategoriesAsync(company.Id, ids, cancellationToken);
        var puritiesTask = inventory.GetPuritiesAsync(company.Id, cancellationToken);
        var ratesTask = inventory.GetRatesAsync(company.Id, now, cancellationToken);
        await Task.WhenAll(categoriesTask, puritiesTask, ratesTask);
        var categories = (await categoriesTask).ToDictionary(c => c.Id);
        var purities = await puritiesTask;
        var resolved = lines.Select((l, i) => Resolve(l, i, categories, purities)).ToList();
        if (resolved.Select(r => r.Category.MetalId).Distinct().Count() > 1)
        {
            throw SalesValidation.Invalid(OldGoldErrors.MetalMixed, "lines", "One old-gold receipt holds one metal; enter the other metal on its own receipt.");
        }

        var first = resolved[0];
        var rate = Rate(purities, await ratesTask, first.Category.MetalId!.Value, first.Category.MetalCode ?? first.Purity.MetalCode);
        var lowered = lines.Select((l, i) => (l, i)).FirstOrDefault(x => x.l.DeductionPercent is { } d && d < companySettings.OldGoldDeductionPercent);
        if (lowered.l is not null && !await permissions.HasAsync(SalesPermissions.OldGoldOverride, cancellationToken))
        {
            throw new ForbiddenAccessException(
                $"Line {lowered.i + 1}: a deduction below {SalesFormat.Number(companySettings.OldGoldDeductionPercent)} % needs {SalesPermissions.OldGoldOverride}.", OldGoldErrors.DeductionDenied);
        }

        var values = resolved.Select((r, i) => new OldGoldLineValues(
            r.Category.Id, r.Category.Code, r.Category.MetalId!.Value, r.Category.MetalCode ?? r.Purity.MetalCode, r.Purity.Id, r.Purity.Code, lines[i].Description,
            lines[i].Pieces ?? 1, lines[i].GrossWeight ?? 0m, lines[i].LessWeight ?? 0m, lines[i].TestedPurityPercent ?? r.Purity.PurityPercent,
            lines[i].DeductionPercent ?? companySettings.OldGoldDeductionPercent, rate.FineRate)).ToList();
        return (values, rate);
    }

    private static (CategoryFacts Category, PurityFacts Purity) Resolve(
        OldGoldLineInput line, int index, Dictionary<Guid, CategoryFacts> categories, IReadOnlyList<PurityFacts> purities)
    {
        if (line.CategoryId is not { } id || !categories.TryGetValue(id, out var category) || category is not { Active: true, Kind: CategoryKinds.Metal, MetalId: not null })
        {
            throw SalesValidation.Invalid(OldGoldErrors.LineInvalid, $"lines[{index}].categoryId", $"Line {index + 1}: choose an active metal category (e.g. old gold).");
        }

        var purityId = line.PurityId ?? category.PurityId ?? Guid.Empty;
        var purity = purities.FirstOrDefault(p => p.Id == purityId && p.MetalId == category.MetalId && p.Active)
            ?? throw SalesValidation.Invalid(OldGoldErrors.LineInvalid, $"lines[{index}].purityId", $"Line {index + 1}: choose an active purity of {category.MetalCode}.");
        return (category, purity);
    }
}

/// <summary>
/// Old-gold receipts (OldGoldExchange.md §1, C14a): drafts replaced freely and cancelled; <i>Post</i> checks KYC (OG-R5) and the cash payout
/// limit (OG-R6), re-prices at today's fine rate (409 <c>sales.old_gold.figures_changed</c>) and submits to Workflow <c>sales.old-gold</c>;
/// the approval posts. Sales never writes GL: Inventory receives the lots and the Engine posts <c>OLD_GOLD_RECEIVED</c> after the stock answer.
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class OldGoldService(
    CompanyGuard guard, IOldGoldRepository receipts, ISalesOrganizationRepository units, OldGoldPreparation preparation, OldGoldControls controls,
    IIntegrationEventPublisher publisher, IAuditPublisher audit, IUnitOfWork unitOfWork, ICurrentUser currentUser, OldGoldQueryService queries, TimeProvider clock)
{
    public const string EntityType = "OldGoldReceipt";

    private string Actor => currentUser.UserId ?? "system";

    public Task<OldGoldReceiptDto> CreateAsync(CreateOldGoldReceipt command, CancellationToken cancellationToken) => SalesFailures.RunAsync(async () =>
    {
        ArgumentNullException.ThrowIfNull(command);
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        var p = await preparation.PrepareAsync(company, command.Receipt, null, false, cancellationToken);
        var input = command.Receipt;
        var receipt = OldGoldReceipt.Draft(company.Id, p.Unit.Id, p.Today, p.Year.YearId, p.Customer, input.Settlement!, p.Order, p.Location, p.Payment, input.Note, p.Lines);
        receipts.Add(receipt);
        await audit.RecordAsync(OldGoldPosting.Entry("sales.old-gold.created", receipt), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return await queries.DetailAsync(receipt, cancellationToken);
    });

    public Task<OldGoldReceiptDto> UpdateAsync(UpdateOldGoldReceipt command, CancellationToken cancellationToken) => SalesFailures.RunAsync(async () =>
    {
        ArgumentNullException.ThrowIfNull(command);
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        var receipt = await RequireAsync(company.Id, command.Id, command.RowVersion, cancellationToken);
        receipt.EnsureStatus(OldGoldStatuses.Draft);
        var p = await preparation.PrepareAsync(company, command.Receipt, receipt, false, cancellationToken);
        var before = OldGoldPosting.Values(receipt);
        var input = command.Receipt;
        receipt.Apply(p.Today, p.Year.YearId, p.Customer, input.Settlement!, p.Order, p.Location, p.Payment, input.Note, p.Lines);
        await audit.RecordAsync(SalesAudit.Entry("sales.old-gold.updated", $"Old-gold receipt {receipt.DraftRef} changed.", receipt.Id, before, OldGoldPosting.Values(receipt),
            EntityType), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return await queries.DetailAsync(receipt, cancellationToken);
    });

    public Task<OldGoldReceiptDto> CancelAsync(CancelOldGoldReceipt command, CancellationToken cancellationToken) => SalesFailures.RunAsync(async () =>
    {
        ArgumentNullException.ThrowIfNull(command);
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        var receipt = await RequireAsync(company.Id, command.Id, command.RowVersion, cancellationToken);
        receipt.Cancel(Actor, clock.GetUtcNow());
        await audit.RecordAsync(OldGoldPosting.Entry("sales.old-gold.cancelled", receipt), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return await queries.DetailAsync(receipt, cancellationToken);
    });

    /// <summary>
    /// <i>Post</i>: today in an open period, the customer still active, KYC (OG-R5) and the cash payout limit (OG-R6, cash PayOut), the figures
    /// at today's fine rate unchanged; then <c>Submitted</c> with <c>ApprovalRequestedV1</c> (amount = the value) in one transaction.
    /// </summary>
    public Task<OldGoldReceiptDto> PostAsync(PostOldGoldReceipt command, CancellationToken cancellationToken) => SalesFailures.RunAsync(async () =>
    {
        ArgumentNullException.ThrowIfNull(command);
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        var receipt = await RequireAsync(company.Id, command.Id, command.RowVersion, cancellationToken);
        receipt.EnsureStatus(OldGoldStatuses.Draft);
        var (today, year, companySettings) = await preparation.TodayAsync(company.Id, cancellationToken);
        var party = await preparation.PartyAsync(company.Id, receipt.CustomerId, cancellationToken);
        if (!party.Found || !party.Active)
        {
            throw SalesValidation.Invalid(OldGoldErrors.CustomerInvalid, "customerId", $"Customer {receipt.CustomerCode} is no longer an active customer.");
        }

        var rate = await preparation.RateAsync(company.Id, receipt.MetalId, receipt.MetalCode, clock.GetUtcNow(), cancellationToken);
        await controls.RequireAsync(receipt, party, companySettings, today, Actor, cancellationToken);
        var currency = company.BaseCurrencyCode ?? throw SalesValidation.Invalid(SalesErrors.UnitInvalid, "unitId", "The company has no base currency; approvals need one.");
        var unit = await units.GetAsync(receipt.OrganizationUnitId, cancellationToken) ?? throw new NotFoundException("Organisation", receipt.OrganizationUnitId);
        await using var transaction = await receipts.BeginTransactionAsync(cancellationToken);
        await receipts.LockAsync(receipt.Id, cancellationToken);
        var submissionId = Guid.CreateVersion7();
        receipt.Submit(submissionId, today, year.YearId, Enumerable.Repeat(rate.FineRate, receipt.Lines.Count).ToList(), Actor, clock.GetUtcNow());
        var description = $"{receipt.DraftRef} - {receipt.CustomerName} - {receipt.Settlement} - {SalesFormat.Number(receipt.CreditedFineWeight)} g fine - {SalesFormat.Number(receipt.TotalValue)}";
        await publisher.PublishAsync(new ApprovalRequestedV1(
            submissionId, OldGoldApprovalTypes.OldGold, receipt.Id, unit.Id, SalesOrganizationResolver.PathIds(unit), receipt.TotalValue, currency,
            Guid.TryParse(currentUser.UserId, out var userId) ? userId : Guid.Empty, ApprovalRequiredWithoutRule: false,
            new ApprovalSummary(receipt.DraftRef, receipt.ReceiptDate, description.Length <= 200 ? description : description[..200], receipt.Lines.Count))
        {
            OrganizationId = company.Id,
        });
        await audit.RecordAsync(OldGoldPosting.Entry("sales.old-gold.submitted", receipt), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return await queries.DetailAsync(receipt, cancellationToken);
    });

    /// <summary><i>Retry stock</i>: asks Inventory again to receive the gold of a posted receipt whose stock receipt was refused.</summary>
    public Task<OldGoldReceiptDto> RetryStockAsync(RetryOldGoldStock command, CancellationToken cancellationToken) => SalesFailures.RunAsync(async () =>
    {
        ArgumentNullException.ThrowIfNull(command);
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        var receipt = await RequireAsync(company.Id, command.Id, command.RowVersion, cancellationToken);
        receipt.RetryStock();
        await publisher.PublishAsync(OldGoldPosting.StockEvent(receipt));
        await audit.RecordAsync(OldGoldPosting.Entry("sales.old-gold.stock-retried", receipt), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return await queries.DetailAsync(receipt, cancellationToken);
    });

    private async Task<OldGoldReceipt> RequireAsync(Guid organizationId, Guid id, uint rowVersion, CancellationToken cancellationToken)
    {
        var receipt = await receipts.GetAsync(organizationId, id, cancellationToken) ?? throw new NotFoundException("Old-gold receipt", id);
        if (receipt.RowVersion != rowVersion)
        {
            throw new ConflictException("concurrency_conflict", "The old-gold receipt was changed by someone else. Reload it and try again.");
        }

        receipts.ExpectVersion(receipt, rowVersion);
        return receipt;
    }
}

/// <summary>
/// The controls of <i>Post</i> (OldGoldExchange.md §1.4): KYC on the value (OG-R5, the shared rule of the sales controls) and the cash payout
/// limit (OG-R6): cash paid to the customer (walk-in: per mobile) on the day for old gold + this payout ≥ <c>sales.old-gold.cash-payout-limit</c>
/// (0 = off) → audited <c>sales.old-gold.cash-limit-refused</c> in its own scope and 422 <c>sales.old_gold.cash_limit</c> with the total.
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class OldGoldControls(SalesControls sales, IOldGoldRepository receipts, IIsolatedAudit audit)
{
    public async Task RequireAsync(OldGoldReceipt receipt, PartyFacts party, SalesSettings settings, DateOnly date, string actor, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(receipt);
        ArgumentNullException.ThrowIfNull(settings);
        var name = $"Old-gold receipt {receipt.DraftRef}";
        await sales.RequireKycAsync(receipt.OrganizationId, settings.KycThreshold, receipt.TotalValue, party, name, receipt.Id, actor, cancellationToken);
        if (receipt is { Settlement: OldGoldSettlements.PayOut, PaymentMode: AdvanceModes.Cash })
        {
            await RequireCashAsync(receipt, settings.OldGoldCashPayoutLimit, date, name, actor, cancellationToken);
        }
    }

    /// <summary>
    /// C14b: the cash payout limit (OG-R6) for a cash balance return: cash paid to the customer on the day for old gold (receipts and returns) +
    /// this amount ≥ the limit → audited refusal and 422 <c>sales.old_gold.cash_limit</c>. Bank and gold returns are not limited.
    /// </summary>
    public async Task RequireReturnAsync(OldGoldReturn document, SalesSettings settings, DateOnly date, string actor, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(settings);
        var limit = settings.OldGoldCashPayoutLimit;
        if (document.Mode != OldGoldReturnModes.Cash || limit <= 0m)
        {
            return;
        }

        var amount = PriceEngine.Money(document.Amount);
        var earlier = await receipts.CashPaidOutAsync(document.OrganizationId, new CashOwner(document.CustomerId, false, null), date, document.Id, cancellationToken);
        var total = earlier + amount;
        if (total < limit)
        {
            return;
        }

        var name = $"Old-gold balance return {document.DraftRef}";
        var message = $"Cash paid for old gold on the day {SalesControls.Rupees(total)} (earlier {SalesControls.Rupees(earlier)} + this {SalesControls.Rupees(amount)}) "
            + $"reaches the cash payout limit of {SalesControls.Rupees(limit)}; return the balance by bank or in gold.";
        await audit.RecordAsync(SalesAudit.Entry("sales.old-gold.cash-limit-refused", $"{name}: {message}", document.Id, null, new Dictionary<string, object?>
        {
            ["document"] = name,
            ["customerId"] = document.CustomerId,
            ["isWalkIn"] = false,
            ["date"] = SalesFormat.Date(date),
            ["earlier"] = SalesFormat.Number(earlier),
            ["cash"] = SalesFormat.Number(amount),
            ["limit"] = SalesFormat.Number(limit),
        }, SalesControls.EntityType) with { UserId = actor, OrganizationId = document.OrganizationId }, cancellationToken);
        throw new DomainException(OldGoldErrors.CashLimit, message);
    }

    private async Task RequireCashAsync(OldGoldReceipt receipt, decimal limit, DateOnly date, string name, string actor, CancellationToken cancellationToken)
    {
        if (limit <= 0m)
        {
            return;
        }

        var owner = new CashOwner(receipt.CustomerId, receipt.IsWalkIn, receipt.WalkInMobile);
        var earlier = owner.IsWalkIn && string.IsNullOrWhiteSpace(owner.WalkInMobile) ? 0m
            : await receipts.CashPaidOutAsync(receipt.OrganizationId, owner, date, receipt.Id, cancellationToken);
        var total = earlier + receipt.TotalValue;
        if (total < limit)
        {
            return;
        }

        var message = $"Cash paid for old gold on the day {SalesControls.Rupees(total)} (earlier {SalesControls.Rupees(earlier)} + this {SalesControls.Rupees(receipt.TotalValue)}) "
            + $"reaches the cash payout limit of {SalesControls.Rupees(limit)}; pay by bank transfer or cheque, or hold the gold as a metal credit.";
        await audit.RecordAsync(SalesAudit.Entry("sales.old-gold.cash-limit-refused", $"{name}: {message}", receipt.Id, null, new Dictionary<string, object?>
        {
            ["document"] = name,
            ["customerId"] = receipt.CustomerId,
            ["isWalkIn"] = receipt.IsWalkIn,
            ["walkInMobile"] = SalesFormat.Mask(receipt.WalkInMobile),
            ["date"] = SalesFormat.Date(date),
            ["earlier"] = SalesFormat.Number(earlier),
            ["cash"] = SalesFormat.Number(receipt.TotalValue),
            ["limit"] = SalesFormat.Number(limit),
        }, SalesControls.EntityType) with { UserId = actor, OrganizationId = receipt.OrganizationId }, cancellationToken);
        throw new DomainException(OldGoldErrors.CashLimit, message);
    }
}

/// <summary>
/// The posting of an approved receipt inside the caller's transaction (§1.3): gapless number (<c>OG/…</c>, date and year stamped at
/// <i>Post</i>), <c>Posted</c> with frozen lines, stock <c>Pending</c>; MetalCredit: the customer's balance row locked (<c>FOR UPDATE</c>) and
/// credited with a ledger row; outbox <c>OldGoldReceivedV1</c>; audit. <c>OLD_GOLD_RECEIVED</c> follows Inventory's answer (§4.1).
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class OldGoldPosting(IOldGoldRepository receipts, IDocumentSequences sequences, IIntegrationEventPublisher publisher, IAuditPublisher audit)
{
    public const string SourceModule = "Sales";

    public async Task PostAsync(OldGoldReceipt receipt, SalesOrganization unit, FinancialYearFacts year, SalesSettings settings, string actor, DateTimeOffset at,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(receipt);
        ArgumentNullException.ThrowIfNull(unit);
        ArgumentNullException.ThrowIfNull(year);
        ArgumentNullException.ThrowIfNull(settings);
        var format = settings.OldGoldFormat;
        var scope = DocumentNumber.IsPerBranch(format) ? unit.Id : receipt.OrganizationId;
        var value = await sequences.NextValueAsync(receipt.OrganizationId, SalesDocumentTypes.OldGoldReceipt, scope, year.YearId, cancellationToken);
        var number = DocumentNumber.Format(format, new DocumentNumberContext(
            SalesDocumentTypes.OldGoldReceipt, year.YearCode, year.StartDate, year.EndDate, receipt.ReceiptDate, unit.Code, value));
        receipt.Post(number, actor, at);
        if (receipt.Settlement == OldGoldSettlements.MetalCredit)
        {
            var balance = await receipts.LockBalanceAsync(new MetalBalanceKey(
                receipt.OrganizationId, receipt.OrganizationUnitId, receipt.CustomerId, receipt.CustomerName, receipt.CustomerCode, receipt.MetalId, receipt.MetalCode), cancellationToken);
            receipts.AddLedgerEntry(balance.Credit(receipt, at));
        }

        await publisher.PublishAsync(StockEvent(receipt));
        await audit.RecordAsync(Entry("sales.old-gold.posted", receipt) with { UserId = actor, OrganizationId = receipt.OrganizationId }, cancellationToken);
    }

    /// <summary><c>OldGoldReceivedV1</c>: the lines for Inventory's lots (net weight at the tested purity, cost = value; idempotent by receipt id there).</summary>
    public static OldGoldReceivedV1 StockEvent(OldGoldReceipt receipt)
    {
        ArgumentNullException.ThrowIfNull(receipt);
        var lines = receipt.Lines.OrderBy(l => l.LineNo)
            .Select(l => new OldGoldStockLine(l.Id, l.LineNo, l.CategoryId, receipt.MetalId, l.PurityId, l.TestedPurityPercent, l.NetWeight, l.Value)).ToList();
        return new OldGoldReceivedV1(receipt.Id, receipt.Number!, receipt.OrganizationUnitId, receipt.LocationId, receipt.ReceiptDate, lines)
        {
            OrganizationId = receipt.OrganizationId,
        };
    }

    /// <summary>
    /// <c>OLD_GOLD_RECEIVED</c> v1 (§4.1): <c>MetalReceived</c> per item category (Dr) and, PayOut, <c>PaidOut</c> with the bank / cash account or,
    /// MetalCredit, <c>CustomerMetalPayable</c> (Cr) – both the receipt value. Zero lines are left out.
    /// </summary>
    public static OldGoldReceivedAccountingPostedV1 Accounting(OldGoldReceipt receipt)
    {
        ArgumentNullException.ThrowIfNull(receipt);
        var lines = receipt.Lines.GroupBy(l => l.CategoryCode).OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => new AccountingComponentLine("MetalReceived", PriceEngine.Money(g.Sum(l => l.Value)), g.Key)).ToList();
        var total = PriceEngine.Money(receipt.TotalValue);
        lines.Add(receipt.Settlement == OldGoldSettlements.PayOut
            ? new AccountingComponentLine("PaidOut", total, null, receipt.BankAccountId)
            : new AccountingComponentLine("CustomerMetalPayable", total, null));
        var narration = $"Old gold {receipt.Number} - {receipt.CustomerName} - {SalesFormat.Number(receipt.CreditedFineWeight)} g fine {receipt.MetalCode}";
        var document = new AccountingSourceDocument(
            receipt.OrganizationUnitId, SourceModule, SalesDocumentTypes.OldGoldReceipt, receipt.Id.ToString(), receipt.Number!, receipt.ReceiptDate,
            narration.Length <= 300 ? narration : narration[..300], receipt.CustomerId, receipt.BankAccountId, receipt.PaymentMode, null);
        return new OldGoldReceivedAccountingPostedV1(document, lines.Where(l => l.Amount > 0m).ToList()) { OrganizationId = receipt.OrganizationId };
    }

    public static AuditEntry Entry(string action, OldGoldReceipt receipt)
    {
        ArgumentNullException.ThrowIfNull(action);
        ArgumentNullException.ThrowIfNull(receipt);
        return SalesAudit.Entry(action, $"Old-gold receipt {receipt.Number ?? receipt.DraftRef} {action[(action.LastIndexOf('.') + 1)..]}.", receipt.Id, null, Values(receipt),
            OldGoldService.EntityType);
    }

    /// <summary>Audit values: the walk-in mobile masked (OG-R12); lines with their weights, purity and deduction (OG-R3); the account by id.</summary>
    public static Dictionary<string, object?> Values(OldGoldReceipt receipt)
    {
        ArgumentNullException.ThrowIfNull(receipt);
        return new Dictionary<string, object?>
        {
            ["number"] = receipt.Number,
            ["draftRef"] = receipt.DraftRef,
            ["status"] = receipt.Status,
            ["unitId"] = receipt.OrganizationUnitId,
            ["customerId"] = receipt.CustomerId,
            ["customerCode"] = receipt.CustomerCode,
            ["isWalkIn"] = receipt.IsWalkIn,
            ["walkInMobile"] = SalesFormat.Mask(receipt.WalkInMobile),
            ["receiptDate"] = SalesFormat.Date(receipt.ReceiptDate),
            ["settlement"] = receipt.Settlement,
            ["orderNumber"] = receipt.OrderNumber,
            ["locationId"] = receipt.LocationId,
            ["paymentMode"] = receipt.PaymentMode,
            ["bankAccountId"] = receipt.BankAccountId,
            ["metalCode"] = receipt.MetalCode,
            ["creditedFineWeight"] = SalesFormat.Number(receipt.CreditedFineWeight),
            ["totalValue"] = SalesFormat.Number(PriceEngine.Money(receipt.TotalValue)),
            ["rejectionReason"] = receipt.RejectionReason,
            ["stockStatus"] = receipt.StockStatus,
            ["lines"] = receipt.Lines.OrderBy(l => l.LineNo).Select(l => new
            {
                l.LineNo,
                l.CategoryCode,
                l.PurityCode,
                Gross = SalesFormat.Number(l.GrossWeight),
                Less = SalesFormat.Number(l.LessWeight),
                TestedPurity = SalesFormat.Number(l.TestedPurityPercent),
                Deduction = SalesFormat.Number(l.DeductionPercent),
                Credited = SalesFormat.Number(l.CreditedFineWeight),
                FineRate = SalesFormat.Number(l.FineRate),
                Value = SalesFormat.Number(l.Value),
            }).ToList(),
        };
    }
}

/// <summary>
/// Answers of other services for old-gold receipts, each idempotent (inbox) under a row lock on the receipt: Workflow (approved → posted; a
/// posting failure (period closed) or a rejection → back to <c>Draft</c> with the reason) and Inventory (gold received with a lot per line →
/// <c>OLD_GOLD_RECEIVED</c> published; refused → <i>Retry stock</i>). A dependency outage is thrown so the message is retried.
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class OldGoldAnswers(
    IOldGoldRepository receipts, OldGoldPreparation preparation, OldGoldPosting posting, ISalesOrganizationRepository units, ISalesSettings settings,
    IIntegrationEventPublisher publisher, IAuditPublisher audit, IProcessedEventStore processedEvents, IUnitOfWork unitOfWork, IDataScope dataScope, TimeProvider clock,
    ILogger<OldGoldAnswers> logger, OldGoldReturnAnswers returns)
{
    public const string WorkflowActor = "system:workflow";
    public const string InventoryActor = "system:inventory";

    public async Task ApprovalAsync(Guid eventId, string consumer, Guid receiptId, Guid submissionId, bool approved, string? by, string? comment,
        CancellationToken cancellationToken)
    {
        if (await processedEvents.HasBeenProcessedAsync(eventId, consumer, cancellationToken))
        {
            return;
        }

        // C14b: Workflow type sales.old-gold carries receipts and balance returns (kind Return); a return is found by its submission.
        using (dataScope.IgnoreDataScope("Workflow answer routing for old gold (message consumer without a user)"))
        {
            if (await receipts.GetReturnBySubmissionAsync(submissionId, cancellationToken) is not null)
            {
                await returns.ApprovalAsync(eventId, consumer, receiptId, submissionId, approved, by, comment, cancellationToken);
                return;
            }
        }

        var actor = by ?? WorkflowActor;
        using var system = SystemActor.Enter(actor);
        using var scope = dataScope.IgnoreDataScope("Workflow answer for an old-gold receipt (message consumer without a user)");
        var receipt = await receipts.GetBySubmissionAsync(submissionId, cancellationToken);
        var waiting = receipt is { Status: OldGoldStatuses.Submitted } && receipt.Id == receiptId;
        string? refusal = approved ? null : string.IsNullOrWhiteSpace(comment) ? "Rejected in the approval workflow." : comment.Trim();
        if (waiting && approved)
        {
            try
            {
                await PostApprovedAsync(eventId, consumer, receipt!, actor, cancellationToken);
                return;
            }
            catch (DomainException ex)
            {
                logger.LogWarning("Approved old-gold receipt {ReceiptId} could not be posted: {Code}.", receiptId, ex.Code);
                receipts.ClearChanges();
                refusal = $"{ex.Code}: {ex.Message}";
                receipt = await receipts.GetBySubmissionAsync(submissionId, cancellationToken);
                waiting = receipt is { Status: OldGoldStatuses.Submitted } && receipt.Id == receiptId;
            }
        }

        await using var transaction = await receipts.BeginTransactionAsync(cancellationToken);
        await receipts.LockAsync(receiptId, cancellationToken);
        if (waiting && refusal is not null)
        {
            receipt!.ReturnToDraft(refusal);
            await audit.RecordAsync(OldGoldPosting.Entry("sales.old-gold.rejected", receipt) with { UserId = actor, OrganizationId = receipt.OrganizationId }, cancellationToken);
        }

        processedEvents.MarkProcessed(eventId, consumer);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    /// <summary>
    /// Inventory received the gold (<c>OldGoldStockRecordedV1</c>: lots stored, stock <c>Received</c>, then <c>OLD_GOLD_RECEIVED</c> with its
    /// accounting event row) or refused (<c>OldGoldStockRefusedV1</c>: <c>Failed</c>, no accounting).
    /// </summary>
    public async Task StockAsync(Guid eventId, string consumer, Guid receiptId, Func<OldGoldReceipt, bool> apply, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(apply);
        if (await processedEvents.HasBeenProcessedAsync(eventId, consumer, cancellationToken))
        {
            return;
        }

        using var system = SystemActor.Enter(InventoryActor);
        using var scope = dataScope.IgnoreDataScope("Inventory answer for an old-gold receipt (message consumer without a user)");
        await using var transaction = await receipts.BeginTransactionAsync(cancellationToken);
        await receipts.LockAsync(receiptId, cancellationToken);
        if (await receipts.GetAnyScopeAsync(receiptId, cancellationToken) is { } receipt && apply(receipt))
        {
            if (receipt.StockStatus == OldGoldStockStatuses.Received)
            {
                var accounting = OldGoldPosting.Accounting(receipt);
                receipts.AddAccountingEvent(SalesAccountingEvent.ForOldGold(accounting.EventId, receipt.OrganizationId, receipt.Id, clock.GetUtcNow()));
                await publisher.PublishAsync(accounting);
            }

            await audit.RecordAsync(SalesAudit.Entry("sales.old-gold.stock-answered", $"Old-gold receipt {receipt.Number}: stock {receipt.StockStatus}.", receipt.Id, null,
                new Dictionary<string, object?>
                {
                    ["stockStatus"] = receipt.StockStatus,
                    ["stockDocumentNumber"] = receipt.StockDocumentNumber,
                    ["stockMessage"] = receipt.StockMessage,
                }, OldGoldService.EntityType) with { UserId = InventoryActor, OrganizationId = receipt.OrganizationId }, cancellationToken);
        }

        processedEvents.MarkProcessed(eventId, consumer);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    private async Task PostApprovedAsync(Guid eventId, string consumer, OldGoldReceipt receipt, string actor, CancellationToken cancellationToken)
    {
        var year = await preparation.RequireYearAsync(receipt.OrganizationId, receipt.ReceiptDate, cancellationToken);
        var companySettings = await settings.GetAsync(receipt.OrganizationId, cancellationToken);
        var unit = await units.GetAsync(receipt.OrganizationUnitId, cancellationToken) ?? throw new DomainException(SalesErrors.UnitInvalid, "The receipt's branch is unknown.");
        await using var transaction = await receipts.BeginTransactionAsync(cancellationToken);
        await receipts.LockAsync(receipt.Id, cancellationToken);
        await posting.PostAsync(receipt, unit, year, companySettings, actor, clock.GetUtcNow(), cancellationToken);
        processedEvents.MarkProcessed(eventId, consumer);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }
}

/// <summary>Inventory received the gold of a posted receipt: stock document and the lot of each line.</summary>
public static class OldGoldStockRecordedHandler
{
    public const string ConsumerName = "sales.old-gold-stock-recorded";

    public static Task Handle(OldGoldStockRecordedV1 recorded, OldGoldAnswers answers, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(recorded);
        var lots = recorded.Lots.GroupBy(l => l.SourceLineId).ToDictionary(g => g.Key, g => (g.First().LotId, g.First().LotNumber));
        return answers.StockAsync(recorded.EventId, ConsumerName, recorded.ReceiptId, r => r.StockReceived(recorded.StockDocumentId, recorded.StockDocumentNumber, lots),
            cancellationToken);
    }
}

/// <summary>Inventory refused to receive the gold (category, purity or location no longer qualifies): <i>Retry stock</i>.</summary>
public static class OldGoldStockRefusedHandler
{
    public const string ConsumerName = "sales.old-gold-stock-refused";

    public static Task Handle(OldGoldStockRefusedV1 refused, OldGoldAnswers answers, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(refused);
        return answers.StockAsync(refused.EventId, ConsumerName, refused.ReceiptId, r => r.StockRefused(refused.ReasonCode, refused.Message), cancellationToken);
    }
}

public static class OldGoldHandler
{
    public static Task<OldGoldReceiptDto> Handle(CreateOldGoldReceipt command, OldGoldService service, CancellationToken cancellationToken) =>
        service.CreateAsync(command, cancellationToken);

    public static Task<OldGoldReceiptDto> Handle(UpdateOldGoldReceipt command, OldGoldService service, CancellationToken cancellationToken) =>
        service.UpdateAsync(command, cancellationToken);

    public static Task<OldGoldReceiptDto> Handle(CancelOldGoldReceipt command, OldGoldService service, CancellationToken cancellationToken) =>
        service.CancelAsync(command, cancellationToken);

    public static Task<OldGoldReceiptDto> Handle(PostOldGoldReceipt command, OldGoldService service, CancellationToken cancellationToken) =>
        service.PostAsync(command, cancellationToken);

    public static Task<OldGoldReceiptDto> Handle(RetryOldGoldStock command, OldGoldService service, CancellationToken cancellationToken) =>
        service.RetryStockAsync(command, cancellationToken);
}
