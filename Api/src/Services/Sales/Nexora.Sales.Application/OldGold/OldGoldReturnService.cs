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
using Nexora.Sales.Application.Organizations;
using Nexora.Sales.Domain.Invoices;
using Nexora.Sales.Domain.OldGold;
using Nexora.Sales.Domain.Orders;
using Nexora.Sales.Domain.Organizations;
using Nexora.Sales.Domain.Pricing;

namespace Nexora.Sales.Application.OldGold;

/// <summary>
/// A return checked for a save, a preview or <i>Post</i>: branch, today, the open year, settings, the customer, the balance (unlocked) with the
/// fine still available (less the other returns waiting for approval), payment, lot lines and (Cash / Bank) the fine rate.
/// </summary>
public sealed record PreparedOldGoldReturn(
    SalesOrganization Unit, DateOnly Today, FinancialYearFacts Year, SalesSettings Settings, OldGoldReturnCustomer Customer, CustomerMetalBalance Balance, decimal Available,
    string Mode, OldGoldPayment? Payment, IReadOnlyList<OldGoldReturnLineValues> Lines, OldGoldRate? Rate);

/// <summary>
/// The checks of balance returns shared by the save, the preview and <i>Post</i> (OldGoldExchange.md §3.1, §3.3): branch in the user's scope;
/// a named active customer; an open balance of the branch, customer and metal holding the fine (OGR-R1, 409
/// <c>sales.old_gold.balance_insufficient</c>, returns waiting for approval counted); Cash / Bank: the fine rate of now (422 <c>rate.missing</c>)
/// and a matching account of the branch; Gold: open lots of the metal at the branch, not at a karigar / in-transit / melting location, each
/// holding the weight (400 <c>sales.old_gold.return_lot_invalid</c>); today in an open period.
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class OldGoldReturnPreparation(
    SalesOrganizationResolver organizations, OldGoldPreparation preparation, IOldGoldRepository repository, IInventoryCatalogue inventory, IStockReservations stock,
    IBankAccounts bankAccounts, IDataScope dataScope, TimeProvider clock)
{
    /// <summary>Location types whose lots are never given back (as the Inventory issue refuses them).</summary>
    public static readonly IReadOnlySet<string> ExcludedLocationTypes = new HashSet<string>(StringComparer.Ordinal) { "Karigar", "InTransit", "Melting" };

    public async Task<PreparedOldGoldReturn> PrepareAsync(SalesOrganization company, OldGoldReturnInput input, OldGoldReturn? existing, bool preview,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(company);
        ArgumentNullException.ThrowIfNull(input);
        var unit = await RequireUnitAsync(company, input.UnitId ?? Guid.Empty, cancellationToken);
        if (existing is not null && (existing.OrganizationUnitId != unit.Id || existing.CustomerId != input.CustomerId || existing.MetalId != input.MetalId))
        {
            throw SalesValidation.Invalid(SalesErrors.UnitInvalid, "unitId", "A draft return stays with its branch, customer and metal; cancel it and start a new one.");
        }

        var (today, year, companySettings) = await preparation.TodayAsync(company.Id, cancellationToken);
        var customer = await CustomerAsync(company.Id, input.CustomerId ?? Guid.Empty, cancellationToken);
        var fine = input.FineWeight ?? 0m;
        var (balance, available) = await BalanceAsync(company.Id, unit.Id, customer.Id, input.MetalId ?? Guid.Empty, fine, existing?.Id ?? Guid.Empty, cancellationToken);
        var mode = input.Mode ?? OldGoldReturnModes.Cash;
        var rate = mode == OldGoldReturnModes.Gold ? null : await preparation.RateAsync(company.Id, balance.MetalId, balance.MetalCode, clock.GetUtcNow(), cancellationToken);
        var payment = mode == OldGoldReturnModes.Gold ? NoPayment(input) : await PaymentAsync(company.Id, unit.Id, input, mode, preview, cancellationToken);
        var lines = mode == OldGoldReturnModes.Gold ? await LotsAsync(company.Id, unit.Id, balance.MetalId, input.Lines ?? [], cancellationToken) : NoLots(input);
        return new PreparedOldGoldReturn(unit, today, year, companySettings, customer, balance, available, mode, payment, lines, rate);
    }

    /// <summary>The branch in the user's scope.</summary>
    public async Task<SalesOrganization> RequireUnitAsync(SalesOrganization company, Guid unitId, CancellationToken cancellationToken)
    {
        var unit = await organizations.RequireUnitAsync(company, unitId, "unitId", cancellationToken);
        if (!(dataScope.IsIgnored || (dataScope.Current is { Granted: true } scope && (scope.AllUnits || scope.UnitIds.Contains(unit.Id)))))
        {
            throw new DataScopeDeniedException(OldGoldReturnService.EntityType, company.Id, unit.Id);
        }

        return unit;
    }

    /// <summary>
    /// The balance of the key and the fine still available to return (balance − returns waiting for approval); 409
    /// <c>sales.old_gold.balance_insufficient</c> when it is missing or below <paramref name="fine"/>.
    /// </summary>
    public async Task<(CustomerMetalBalance Balance, decimal Available)> BalanceAsync(
        Guid organizationId, Guid unitId, Guid customerId, Guid metalId, decimal fine, Guid exceptId, CancellationToken cancellationToken)
    {
        var balance = (await repository.CustomerBalancesAsync(organizationId, unitId, customerId, metalId, cancellationToken)).FirstOrDefault();
        if (balance is null || balance.FineWeight <= 0m)
        {
            throw new ConflictException(OldGoldErrors.BalanceInsufficient, "The customer has no open old-gold balance of this metal at this branch.");
        }

        var pending = await repository.PendingReturnFineAsync(organizationId, unitId, customerId, metalId, exceptId, cancellationToken);
        var available = Math.Max(0m, balance.FineWeight - pending);
        return fine <= available
            ? (balance, available)
            : throw new ConflictException(OldGoldErrors.BalanceInsufficient,
                $"The customer's open balance is {SalesFormat.Number(balance.FineWeight)} g fine {balance.MetalCode}"
                + (pending > 0m ? $" ({SalesFormat.Number(pending)} g waiting for approval on other returns)" : string.Empty)
                + $"; {SalesFormat.Number(fine)} g cannot be returned.");
    }

    /// <summary>The open lots of the metal at the branch that may be given back (only <paramref name="lotIds"/> when given).</summary>
    public async Task<IReadOnlyList<StockLotFacts>> AvailableLotsAsync(Guid organizationId, Guid unitId, Guid metalId, IReadOnlyCollection<Guid> lotIds,
        CancellationToken cancellationToken) =>
        (await stock.GetMetalLotsAsync(organizationId, metalId, lotIds, cancellationToken))
            .Where(l => l.UnitId == unitId && l.MetalId == metalId && l.OpenGrossWeight > 0m && !ExcludedLocationTypes.Contains(l.LocationType ?? string.Empty)).ToList();

    private async Task<OldGoldReturnCustomer> CustomerAsync(Guid organizationId, Guid customerId, CancellationToken cancellationToken)
    {
        var party = await preparation.PartyAsync(organizationId, customerId, cancellationToken);
        if (!party.Found || party.PartyType is not ("Customer" or "Both") || !party.Active || party.IsWalkIn)
        {
            throw SalesValidation.Invalid(OldGoldErrors.CustomerInvalid, "customerId",
                party.Found ? $"Customer {party.Code} is not an active named customer." : "Choose a customer of the company.");
        }

        return new OldGoldReturnCustomer(party.Id, party.Name, party.Code);
    }

    private static OldGoldPayment? NoPayment(OldGoldReturnInput input) =>
        input.PaymentMode is null && input.BankAccountId is null
            ? null
            : throw SalesValidation.Invalid(OldGoldErrors.AccountInvalid, "paymentMode", "Gold given back is not paid; leave the payment empty.");

    private static IReadOnlyList<OldGoldReturnLineValues> NoLots(OldGoldReturnInput input) =>
        input.Lines is not { Count: > 0 } ? [] : throw SalesValidation.Invalid(OldGoldReturnErrors.LotInvalid, "lines", "A cash or bank return gives back no lots.");

    private async Task<OldGoldPayment?> PaymentAsync(Guid organizationId, Guid unitId, OldGoldReturnInput input, string mode, bool preview, CancellationToken cancellationToken)
    {
        if (preview && (input.PaymentMode is null || input.BankAccountId is null))
        {
            return null;
        }

        var cash = mode == OldGoldReturnModes.Cash;
        if (input.PaymentMode is not { } paymentMode || input.BankAccountId is not { } accountId)
        {
            throw SalesValidation.Invalid(OldGoldErrors.AccountInvalid, input.PaymentMode is null ? "paymentMode" : "bankAccountId",
                cash ? "Choose the cash account the return is paid from." : "Choose how the return is paid and the bank account.");
        }

        if ((paymentMode == AdvanceModes.Cash) != cash)
        {
            throw SalesValidation.Invalid(OldGoldErrors.AccountInvalid, "paymentMode", cash ? "A cash return is paid in cash." : "A bank return is paid by card, UPI, bank transfer or cheque.");
        }

        var found = (await bankAccounts.ListAsync(organizationId, unitId, cancellationToken)).FirstOrDefault(a => a.Id == accountId)
            ?? throw SalesValidation.Invalid(OldGoldErrors.AccountInvalid, "bankAccountId", "Choose a bank or cash account of the branch.");
        if (string.Equals(found.Kind, "Cash", StringComparison.Ordinal) != cash)
        {
            throw SalesValidation.Invalid(OldGoldErrors.AccountInvalid, "bankAccountId", cash ? "A cash return is paid from a cash account." : "A bank return is paid from a bank account.");
        }

        return new OldGoldPayment(paymentMode, new BankAccountRef(found.Id, found.MaskedNumber is null ? found.Name : $"{found.Name} {found.MaskedNumber}", found.Kind),
            input.PaymentReference);
    }

    private async Task<IReadOnlyList<OldGoldReturnLineValues>> LotsAsync(
        Guid organizationId, Guid unitId, Guid metalId, IReadOnlyList<OldGoldReturnLineInput> lines, CancellationToken cancellationToken)
    {
        if (lines.Count == 0)
        {
            return [];
        }

        var ids = lines.Select(l => l.LotId ?? Guid.Empty).Distinct().ToList();
        var lotsTask = AvailableLotsAsync(organizationId, unitId, metalId, ids, cancellationToken);
        var categoriesTask = inventory.GetCategoriesAsync(organizationId, [], cancellationToken);
        await Task.WhenAll(lotsTask, categoriesTask);
        var lots = (await lotsTask).ToDictionary(l => l.Id);
        var categories = (await categoriesTask).ToDictionary(c => c.Id);
        return lines.Select((l, i) =>
        {
            var lot = lots.GetValueOrDefault(l.LotId ?? Guid.Empty);
            if (lot is null || categories.GetValueOrDefault(lot.CategoryId) is not { Kind: CategoryKinds.Metal })
            {
                throw SalesValidation.Invalid(OldGoldReturnErrors.LotInvalid, $"lines[{i}].lotId",
                    $"Line {i + 1}: choose an open metal lot of the return's metal at this branch (not at a karigar, in-transit or melting location).");
            }

            var gross = l.GrossWeight ?? 0m;
            return gross <= lot.OpenGrossWeight
                ? new OldGoldReturnLineValues(lot.Id, lot.LotNo, lot.CategoryId, lot.CategoryCode ?? string.Empty, lot.PurityId, lot.PurityCode, lot.PurityPercent, gross)
                : throw SalesValidation.Invalid(OldGoldReturnErrors.LotInvalid, $"lines[{i}].grossWeight",
                    $"Line {i + 1}: lot {lot.LotNo} holds {SalesFormat.Number(lot.OpenGrossWeight)} g; {SalesFormat.Number(gross)} g cannot be given.");
        }).ToList();
    }
}

/// <summary>
/// Old-gold balance returns (OldGoldExchange.md §3, C14b): drafts replaced freely and cancelled; <i>Post</i> checks the balance (OGR-R1), the
/// cash payout limit (OG-R6, cash returns), today's fine rate (Cash / Bank, 409 <c>sales.old_gold.figures_changed</c>) and the lots (Gold), and
/// submits to Workflow <c>sales.old-gold</c> (kind Return); the approval posts. Sales never writes GL.
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class OldGoldReturnService(
    CompanyGuard guard, IOldGoldRepository repository, ISalesOrganizationRepository units, OldGoldReturnPreparation preparation, OldGoldControls controls,
    IIntegrationEventPublisher publisher, IAuditPublisher audit, IUnitOfWork unitOfWork, ICurrentUser currentUser, OldGoldReturnQueryService queries, TimeProvider clock)
{
    public const string EntityType = "OldGoldReturn";

    private string Actor => currentUser.UserId ?? "system";

    public Task<OldGoldReturnDto> CreateAsync(CreateOldGoldReturn command, CancellationToken cancellationToken) => SalesFailures.RunAsync(async () =>
    {
        ArgumentNullException.ThrowIfNull(command);
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        var p = await preparation.PrepareAsync(company, command.Return, null, false, cancellationToken);
        var input = command.Return;
        var document = OldGoldReturn.Draft(company.Id, p.Unit.Id, p.Today, p.Year.YearId, p.Customer, p.Balance.MetalId, p.Balance.MetalCode, p.Mode, p.Payment,
            input.FineWeight!.Value, p.Rate?.FineRate ?? 0m, input.Note, p.Lines);
        repository.AddReturn(document);
        await audit.RecordAsync(OldGoldReturnPosting.Entry("sales.old-gold-return.created", document), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return await queries.DetailAsync(document, cancellationToken);
    });

    public Task<OldGoldReturnDto> UpdateAsync(UpdateOldGoldReturn command, CancellationToken cancellationToken) => SalesFailures.RunAsync(async () =>
    {
        ArgumentNullException.ThrowIfNull(command);
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        var document = await RequireAsync(company.Id, command.Id, command.RowVersion, cancellationToken);
        document.EnsureStatus(OldGoldStatuses.Draft);
        var p = await preparation.PrepareAsync(company, command.Return, document, false, cancellationToken);
        var before = OldGoldReturnPosting.Values(document);
        document.Apply(p.Today, p.Year.YearId, p.Customer, p.Balance.MetalId, p.Balance.MetalCode, p.Mode, p.Payment, command.Return.FineWeight!.Value, p.Rate?.FineRate ?? 0m,
            command.Return.Note, p.Lines);
        await audit.RecordAsync(SalesAudit.Entry("sales.old-gold-return.updated", $"Old-gold balance return {document.DraftRef} changed.", document.Id, before,
            OldGoldReturnPosting.Values(document), EntityType), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return await queries.DetailAsync(document, cancellationToken);
    });

    public Task<OldGoldReturnDto> CancelAsync(CancelOldGoldReturn command, CancellationToken cancellationToken) => SalesFailures.RunAsync(async () =>
    {
        ArgumentNullException.ThrowIfNull(command);
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        var document = await RequireAsync(company.Id, command.Id, command.RowVersion, cancellationToken);
        document.Cancel(Actor, clock.GetUtcNow());
        await audit.RecordAsync(OldGoldReturnPosting.Entry("sales.old-gold-return.cancelled", document), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return await queries.DetailAsync(document, cancellationToken);
    });

    /// <summary>
    /// <i>Post</i>: the draft re-checked as a save (balance less the waiting returns, account, lots still open and heavy enough), the cash payout
    /// limit (cash returns), the fine rate of now unchanged; then <c>Submitted</c> with <c>ApprovalRequestedV1</c> (summary kind <c>Return</c>;
    /// amount = the amount paid, Gold the carried value of the fine) in one transaction.
    /// </summary>
    public Task<OldGoldReturnDto> PostAsync(PostOldGoldReturn command, CancellationToken cancellationToken) => SalesFailures.RunAsync(async () =>
    {
        ArgumentNullException.ThrowIfNull(command);
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        var document = await RequireAsync(company.Id, command.Id, command.RowVersion, cancellationToken);
        document.EnsureStatus(OldGoldStatuses.Draft);
        var p = await preparation.PrepareAsync(company, InputOf(document), document, false, cancellationToken);
        await controls.RequireReturnAsync(document, p.Settings, p.Today, Actor, cancellationToken);
        var currency = company.BaseCurrencyCode ?? throw SalesValidation.Invalid(SalesErrors.UnitInvalid, "unitId", "The company has no base currency; approvals need one.");
        var unit = await units.GetAsync(document.OrganizationUnitId, cancellationToken) ?? throw new NotFoundException("Organisation", document.OrganizationUnitId);
        await using var transaction = await repository.BeginTransactionAsync(cancellationToken);
        await repository.LockReturnAsync(document.Id, cancellationToken);
        var submissionId = Guid.CreateVersion7();
        document.Submit(submissionId, p.Today, p.Year.YearId, p.Rate?.FineRate ?? 0m, Actor, clock.GetUtcNow());
        var amount = document.Mode == OldGoldReturnModes.Gold ? p.Balance.CarriedFor(document.FineWeight) : PriceEngine.Money(document.Amount);
        var description = $"Return - {document.DraftRef} - {document.CustomerName} - {document.Mode} - {SalesFormat.Number(document.FineWeight)} g fine {document.MetalCode}"
            + (document.Mode == OldGoldReturnModes.Gold ? string.Empty : $" - {SalesFormat.Number(PriceEngine.Money(document.Amount))}");
        await publisher.PublishAsync(new ApprovalRequestedV1(
            submissionId, OldGoldApprovalTypes.OldGold, document.Id, unit.Id, SalesOrganizationResolver.PathIds(unit), amount, currency,
            Guid.TryParse(currentUser.UserId, out var userId) ? userId : Guid.Empty, ApprovalRequiredWithoutRule: false,
            new ApprovalSummary(document.DraftRef, document.ReturnDate, description.Length <= 200 ? description : description[..200], Math.Max(1, document.Lines.Count)))
        {
            OrganizationId = company.Id,
        });
        await audit.RecordAsync(OldGoldReturnPosting.Entry("sales.old-gold-return.submitted", document), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return await queries.DetailAsync(document, cancellationToken);
    });

    /// <summary><i>Retry stock</i>: asks Inventory again to issue the lots of a posted gold return whose issue was refused.</summary>
    public Task<OldGoldReturnDto> RetryStockAsync(RetryOldGoldReturnStock command, CancellationToken cancellationToken) => SalesFailures.RunAsync(async () =>
    {
        ArgumentNullException.ThrowIfNull(command);
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        var document = await RequireAsync(company.Id, command.Id, command.RowVersion, cancellationToken);
        document.RetryStock();
        await publisher.PublishAsync(OldGoldReturnPosting.StockEvent(document));
        await audit.RecordAsync(OldGoldReturnPosting.Entry("sales.old-gold-return.stock-retried", document), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return await queries.DetailAsync(document, cancellationToken);
    });

    /// <summary>The draft as an input (the checks of <i>Post</i> are those of a save).</summary>
    public static OldGoldReturnInput InputOf(OldGoldReturn document)
    {
        ArgumentNullException.ThrowIfNull(document);
        return new OldGoldReturnInput(document.OrganizationUnitId, document.CustomerId, document.MetalId, document.FineWeight, document.Mode, document.PaymentMode,
            document.BankAccountId, document.PaymentReference, document.Note, document.Lines.OrderBy(l => l.LineNo).Select(l => new OldGoldReturnLineInput(l.LotId, l.GrossWeight)).ToList());
    }

    private async Task<OldGoldReturn> RequireAsync(Guid organizationId, Guid id, uint rowVersion, CancellationToken cancellationToken)
    {
        var document = await repository.GetReturnAsync(organizationId, id, cancellationToken) ?? throw new NotFoundException("Old-gold balance return", id);
        if (document.RowVersion != rowVersion)
        {
            throw new ConflictException("concurrency_conflict", "The old-gold balance return was changed by someone else. Reload it and try again.");
        }

        repository.ExpectReturnVersion(document, rowVersion);
        return document;
    }
}

/// <summary>
/// The posting of an approved return inside the caller's transaction (§3.1): gapless number (<c>OGR/…</c>, date and year stamped at
/// <i>Post</i>), the balance row locked (<c>FOR UPDATE</c>) and debited with a ledger row (carried value released, OGR-R5; 409
/// <c>sales.old_gold.balance_insufficient</c> when it no longer holds the fine), <c>Posted</c> with frozen lines; Cash / Bank:
/// <c>OLD_GOLD_BALANCE_RETURNED</c> at once with its accounting event row; Gold: outbox <c>OldGoldReturnIssuedV1</c> (the event follows
/// Inventory's answer); audit.
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class OldGoldReturnPosting(IOldGoldRepository repository, IDocumentSequences sequences, IIntegrationEventPublisher publisher, IAuditPublisher audit)
{
    public async Task PostAsync(OldGoldReturn document, SalesOrganization unit, FinancialYearFacts year, SalesSettings settings, string actor, DateTimeOffset at,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(unit);
        ArgumentNullException.ThrowIfNull(year);
        ArgumentNullException.ThrowIfNull(settings);
        var balance = await repository.LockBalanceAsync(new MetalBalanceKey(
            document.OrganizationId, document.OrganizationUnitId, document.CustomerId, document.CustomerName, document.CustomerCode, document.MetalId, document.MetalCode),
            cancellationToken);
        if (document.FineWeight > balance.FineWeight)
        {
            throw new DomainException(OldGoldErrors.BalanceInsufficient,
                $"The customer's balance is {SalesFormat.Number(balance.FineWeight)} g fine; {SalesFormat.Number(document.FineWeight)} g cannot be returned.");
        }

        var format = settings.OldGoldReturnFormat;
        var scope = DocumentNumber.IsPerBranch(format) ? unit.Id : document.OrganizationId;
        var value = await sequences.NextValueAsync(document.OrganizationId, SalesDocumentTypes.OldGoldReturn, scope, year.YearId, cancellationToken);
        var number = DocumentNumber.Format(format, new DocumentNumberContext(
            SalesDocumentTypes.OldGoldReturn, year.YearCode, year.StartDate, year.EndDate, document.ReturnDate, unit.Code, value));
        var (entry, carried) = balance.Debit(document.FineWeight, document.ReturnDate, CustomerMetalSources.OldGoldReturn, document.Id, number, at);
        repository.AddLedgerEntry(entry);
        document.Post(number, carried, actor, at);
        if (document.Mode == OldGoldReturnModes.Gold)
        {
            await publisher.PublishAsync(StockEvent(document));
        }
        else
        {
            var accounting = Accounting(document);
            repository.AddAccountingEvent(SalesAccountingEvent.ForOldGoldReturn(accounting.EventId, document.OrganizationId, document.Id, at));
            await publisher.PublishAsync(accounting);
        }

        await audit.RecordAsync(Entry("sales.old-gold-return.posted", document) with { UserId = actor, OrganizationId = document.OrganizationId }, cancellationToken);
    }

    /// <summary><c>OldGoldReturnIssuedV1</c>: the lots for Inventory's <c>CustomerMetalIssue</c> (idempotent by return id there).</summary>
    public static OldGoldReturnIssuedV1 StockEvent(OldGoldReturn document)
    {
        ArgumentNullException.ThrowIfNull(document);
        var lines = document.Lines.OrderBy(l => l.LineNo).Select(l => new OldGoldReturnStockLine(l.Id, l.LineNo, l.LotId, l.GrossWeight, l.FineWeight)).ToList();
        return new OldGoldReturnIssuedV1(document.Id, document.Number!, document.OrganizationUnitId, document.MetalId, document.ReturnDate, lines)
        {
            OrganizationId = document.OrganizationId,
        };
    }

    /// <summary>
    /// <c>OLD_GOLD_BALANCE_RETURNED</c> v1 (§4.3): <c>PayableSettled</c> (Dr) = the carried value released; <c>PaidOut</c> (Cr) with the account
    /// (Cash / Bank) or <c>InventoryIssued</c> (Cr) per item category at Inventory's cost (Gold); <c>ReturnGain</c> (Cr) / <c>ReturnLoss</c> (Dr)
    /// for the difference. Zero lines are left out.
    /// </summary>
    public static OldGoldBalanceReturnedAccountingPostedV1 Accounting(OldGoldReturn document)
    {
        ArgumentNullException.ThrowIfNull(document);
        var carried = PriceEngine.Money(document.CarriedReleased ?? 0m);
        var lines = new List<AccountingComponentLine> { new("PayableSettled", carried, null) };
        if (document.Mode == OldGoldReturnModes.Gold)
        {
            lines.AddRange(document.Lines.GroupBy(l => l.CategoryCode).OrderBy(g => g.Key, StringComparer.Ordinal)
                .Select(g => new AccountingComponentLine("InventoryIssued", PriceEngine.Money(g.Sum(l => l.Cost ?? 0m)), g.Key)));
        }
        else
        {
            lines.Add(new AccountingComponentLine("PaidOut", PriceEngine.Money(document.Amount), null, document.BankAccountId));
        }

        var given = lines.Where(l => l.Component is "PaidOut" or "InventoryIssued").Sum(l => l.Amount);
        var difference = PriceEngine.Money(carried - given);
        lines.Add(difference >= 0m ? new AccountingComponentLine("ReturnGain", difference, null) : new AccountingComponentLine("ReturnLoss", -difference, null));
        var narration = $"Old gold balance returned {document.Number} - {document.CustomerName} - {SalesFormat.Number(document.FineWeight)} g fine {document.MetalCode} - {document.Mode}";
        var source = new AccountingSourceDocument(
            document.OrganizationUnitId, OldGoldPosting.SourceModule, SalesDocumentTypes.OldGoldReturn, document.Id.ToString(), document.Number!, document.ReturnDate,
            narration.Length <= 300 ? narration : narration[..300], document.CustomerId, document.BankAccountId, document.PaymentMode, null);
        return new OldGoldBalanceReturnedAccountingPostedV1(source, lines.Where(l => l.Amount > 0m).ToList()) { OrganizationId = document.OrganizationId };
    }

    public static AuditEntry Entry(string action, OldGoldReturn document)
    {
        ArgumentNullException.ThrowIfNull(action);
        ArgumentNullException.ThrowIfNull(document);
        return SalesAudit.Entry(action, $"Old-gold balance return {document.Number ?? document.DraftRef} {action[(action.LastIndexOf('.') + 1)..]}.", document.Id, null,
            Values(document), OldGoldReturnService.EntityType);
    }

    /// <summary>Audit values: the mode, the fine and amount, the account by id, the lots with their weights (no carried value or cost).</summary>
    public static Dictionary<string, object?> Values(OldGoldReturn document)
    {
        ArgumentNullException.ThrowIfNull(document);
        return new Dictionary<string, object?>
        {
            ["number"] = document.Number,
            ["draftRef"] = document.DraftRef,
            ["status"] = document.Status,
            ["unitId"] = document.OrganizationUnitId,
            ["customerId"] = document.CustomerId,
            ["customerCode"] = document.CustomerCode,
            ["returnDate"] = SalesFormat.Date(document.ReturnDate),
            ["metalCode"] = document.MetalCode,
            ["mode"] = document.Mode,
            ["paymentMode"] = document.PaymentMode,
            ["bankAccountId"] = document.BankAccountId,
            ["fineWeight"] = SalesFormat.Number(document.FineWeight),
            ["fineRate"] = SalesFormat.Number(document.FineRate),
            ["amount"] = SalesFormat.Number(PriceEngine.Money(document.Amount)),
            ["rejectionReason"] = document.RejectionReason,
            ["stockStatus"] = document.StockStatus,
            ["lines"] = document.Lines.OrderBy(l => l.LineNo).Select(l => new
            {
                l.LineNo,
                l.LotNumber,
                l.CategoryCode,
                Purity = SalesFormat.Number(l.PurityPercent),
                Gross = SalesFormat.Number(l.GrossWeight),
                Fine = SalesFormat.Number(l.FineWeight),
            }).ToList(),
        };
    }
}

/// <summary>
/// Answers of other services for balance returns, each idempotent (inbox) under a row lock on the return: Workflow (approved → posted; a
/// posting failure (balance used meanwhile, period closed) or a rejection → back to <c>Draft</c> with the reason) and Inventory (lots issued
/// with their cost → <c>OLD_GOLD_BALANCE_RETURNED</c> published; refused → <i>Retry stock</i>). A dependency outage is thrown so the message
/// is retried.
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class OldGoldReturnAnswers(
    IOldGoldRepository repository, OldGoldPreparation preparation, OldGoldReturnPosting posting, ISalesOrganizationRepository units, ISalesSettings settings,
    IIntegrationEventPublisher publisher, IAuditPublisher audit, IProcessedEventStore processedEvents, IUnitOfWork unitOfWork, IDataScope dataScope, TimeProvider clock,
    ILogger<OldGoldReturnAnswers> logger)
{
    public async Task ApprovalAsync(Guid eventId, string consumer, Guid returnId, Guid submissionId, bool approved, string? by, string? comment,
        CancellationToken cancellationToken)
    {
        if (await processedEvents.HasBeenProcessedAsync(eventId, consumer, cancellationToken))
        {
            return;
        }

        var actor = by ?? OldGoldAnswers.WorkflowActor;
        using var system = SystemActor.Enter(actor);
        using var scope = dataScope.IgnoreDataScope("Workflow answer for an old-gold balance return (message consumer without a user)");
        var document = await repository.GetReturnBySubmissionAsync(submissionId, cancellationToken);
        var waiting = document is { Status: OldGoldStatuses.Submitted } && document.Id == returnId;
        string? refusal = approved ? null : string.IsNullOrWhiteSpace(comment) ? "Rejected in the approval workflow." : comment.Trim();
        if (waiting && approved)
        {
            try
            {
                await PostApprovedAsync(eventId, consumer, document!, actor, cancellationToken);
                return;
            }
            catch (DomainException ex)
            {
                logger.LogWarning("Approved old-gold balance return {ReturnId} could not be posted: {Code}.", returnId, ex.Code);
                repository.ClearChanges();
                refusal = $"{ex.Code}: {ex.Message}";
                document = await repository.GetReturnBySubmissionAsync(submissionId, cancellationToken);
                waiting = document is { Status: OldGoldStatuses.Submitted } && document.Id == returnId;
            }
        }

        await using var transaction = await repository.BeginTransactionAsync(cancellationToken);
        await repository.LockReturnAsync(returnId, cancellationToken);
        if (waiting && refusal is not null)
        {
            document!.ReturnToDraft(refusal);
            await audit.RecordAsync(OldGoldReturnPosting.Entry("sales.old-gold-return.rejected", document) with { UserId = actor, OrganizationId = document.OrganizationId },
                cancellationToken);
        }

        processedEvents.MarkProcessed(eventId, consumer);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    /// <summary>
    /// Inventory issued the lots (<c>OldGoldReturnStockRecordedV1</c>: costs stored, stock <c>Issued</c>, then <c>OLD_GOLD_BALANCE_RETURNED</c>
    /// with its accounting event row) or refused (<c>OldGoldReturnStockRefusedV1</c>: <c>Failed</c>, no accounting).
    /// </summary>
    public async Task StockAsync(Guid eventId, string consumer, Guid returnId, Func<OldGoldReturn, bool> apply, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(apply);
        if (await processedEvents.HasBeenProcessedAsync(eventId, consumer, cancellationToken))
        {
            return;
        }

        using var system = SystemActor.Enter(OldGoldAnswers.InventoryActor);
        using var scope = dataScope.IgnoreDataScope("Inventory answer for an old-gold balance return (message consumer without a user)");
        await using var transaction = await repository.BeginTransactionAsync(cancellationToken);
        await repository.LockReturnAsync(returnId, cancellationToken);
        if (await repository.GetReturnAnyScopeAsync(returnId, cancellationToken) is { } document && apply(document))
        {
            if (document.StockStatus == SalesStockStatuses.Issued)
            {
                var accounting = OldGoldReturnPosting.Accounting(document);
                repository.AddAccountingEvent(SalesAccountingEvent.ForOldGoldReturn(accounting.EventId, document.OrganizationId, document.Id, clock.GetUtcNow()));
                await publisher.PublishAsync(accounting);
            }

            await audit.RecordAsync(SalesAudit.Entry("sales.old-gold-return.stock-answered", $"Old-gold balance return {document.Number}: stock {document.StockStatus}.",
                document.Id, null, new Dictionary<string, object?>
                {
                    ["stockStatus"] = document.StockStatus,
                    ["stockDocumentNumber"] = document.StockDocumentNumber,
                    ["stockMessage"] = document.StockMessage,
                }, OldGoldReturnService.EntityType) with { UserId = OldGoldAnswers.InventoryActor, OrganizationId = document.OrganizationId }, cancellationToken);
        }

        processedEvents.MarkProcessed(eventId, consumer);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    private async Task PostApprovedAsync(Guid eventId, string consumer, OldGoldReturn document, string actor, CancellationToken cancellationToken)
    {
        var year = await preparation.RequireYearAsync(document.OrganizationId, document.ReturnDate, cancellationToken);
        var companySettings = await settings.GetAsync(document.OrganizationId, cancellationToken);
        var unit = await units.GetAsync(document.OrganizationUnitId, cancellationToken) ?? throw new DomainException(SalesErrors.UnitInvalid, "The return's branch is unknown.");
        await using var transaction = await repository.BeginTransactionAsync(cancellationToken);
        await repository.LockReturnAsync(document.Id, cancellationToken);
        await posting.PostAsync(document, unit, year, companySettings, actor, clock.GetUtcNow(), cancellationToken);
        processedEvents.MarkProcessed(eventId, consumer);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }
}

/// <summary>Inventory issued the lots of a posted gold return: stock document and the cost of each line.</summary>
public static class OldGoldReturnStockRecordedHandler
{
    public const string ConsumerName = "sales.old-gold-return-stock-recorded";

    public static Task Handle(OldGoldReturnStockRecordedV1 recorded, OldGoldReturnAnswers answers, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(recorded);
        var costs = recorded.Lines.GroupBy(l => l.SourceLineId).ToDictionary(g => g.Key, g => g.Sum(l => l.CostValue));
        return answers.StockAsync(recorded.EventId, ConsumerName, recorded.ReturnId, r => r.StockIssued(recorded.StockDocumentId, recorded.StockDocumentNumber, costs),
            cancellationToken);
    }
}

/// <summary>Inventory refused to issue the lots (closed, too light, held, other metal or location): <i>Retry stock</i>.</summary>
public static class OldGoldReturnStockRefusedHandler
{
    public const string ConsumerName = "sales.old-gold-return-stock-refused";

    public static Task Handle(OldGoldReturnStockRefusedV1 refused, OldGoldReturnAnswers answers, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(refused);
        return answers.StockAsync(refused.EventId, ConsumerName, refused.ReturnId, r => r.StockRefused(refused.ReasonCode, refused.Message), cancellationToken);
    }
}

public static class OldGoldReturnHandler
{
    public static Task<OldGoldReturnDto> Handle(CreateOldGoldReturn command, OldGoldReturnService service, CancellationToken cancellationToken) =>
        service.CreateAsync(command, cancellationToken);

    public static Task<OldGoldReturnDto> Handle(UpdateOldGoldReturn command, OldGoldReturnService service, CancellationToken cancellationToken) =>
        service.UpdateAsync(command, cancellationToken);

    public static Task<OldGoldReturnDto> Handle(CancelOldGoldReturn command, OldGoldReturnService service, CancellationToken cancellationToken) =>
        service.CancelAsync(command, cancellationToken);

    public static Task<OldGoldReturnDto> Handle(PostOldGoldReturn command, OldGoldReturnService service, CancellationToken cancellationToken) =>
        service.PostAsync(command, cancellationToken);

    public static Task<OldGoldReturnDto> Handle(RetryOldGoldReturnStock command, OldGoldReturnService service, CancellationToken cancellationToken) =>
        service.RetryStockAsync(command, cancellationToken);
}
