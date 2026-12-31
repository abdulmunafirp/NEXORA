using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.BuildingBlocks.Application.Numbering;
using Nexora.BuildingBlocks.Domain;
using Nexora.Purchasing.Application.Bills;
using Nexora.Purchasing.Application.Organizations;
using Nexora.Purchasing.Domain.Bills;
using Nexora.Purchasing.Domain.JobWork;
using Nexora.Purchasing.Domain.Organizations;
using Nexora.Purchasing.Domain.Returns;

namespace Nexora.Purchasing.Application.JobWork;

/// <summary>
/// Maps job-work rules to answers (KarigarJobWork.md §1): input rules 400 on their field; state and stock rules 409 (<c>purchasing.status_invalid</c>,
/// <c>jobwork.metal_owed</c>, <c>jobwork.metal_exceeds_balance</c>, <c>jobwork.line_complete</c>, <c>jobwork.huid_duplicate</c>,
/// <c>stock.lot_insufficient</c>, …); period, rate and party rules stay 422.
/// </summary>
public static class JobWorkFailures
{
    private static readonly HashSet<string> Conflicts =
    [
        BillErrors.StatusInvalid, ReturnErrors.StockStatusInvalid, JobWorkErrors.MetalOwed, JobWorkErrors.MetalExceedsBalance, JobWorkErrors.LineComplete,
        JobWorkErrors.HuidDuplicate, JobWorkErrors.LotInsufficient, SettlementErrors.NothingOwed, SettlementErrors.ExceedsOwed,
    ];

    private static readonly HashSet<string> Input =
    [
        JobWorkErrors.LineInvalid, JobWorkErrors.KarigarInvalid, JobWorkErrors.MetalMixed, JobWorkErrors.LocationInvalid, JobWorkErrors.OrderInvalid, BillErrors.DateInvalid,
    ];

    public static async Task<T> RunAsync<T>(Func<Task<T>> body)
    {
        ArgumentNullException.ThrowIfNull(body);
        try
        {
            return await body();
        }
        catch (DomainException ex) when (Conflicts.Contains(ex.Code) || Input.Contains(ex.Code))
        {
            throw Translate(ex);
        }
    }

    public static Exception Translate(DomainException exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        return Conflicts.Contains(exception.Code)
            ? new ConflictException(exception.Code, exception.Message)
            : PurchasingValidation.From(exception, exception.Code switch
            {
                JobWorkErrors.KarigarInvalid => "partyId",
                JobWorkErrors.LocationInvalid => "locationId",
                JobWorkErrors.OrderInvalid => "jobOrderId",
                BillErrors.DateInvalid => "date",
                _ => "lines",
            });
    }
}

/// <summary>The date of a job-work document with its financial year and period state.</summary>
public sealed record JobWorkDate(DateOnly Date, FinancialYearFacts Year, bool PeriodOpen);

/// <summary>Checks shared by the job-work documents: the karigar, the date and period, branch visibility, numbers and the cost key.</summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class JobWorkSupport(
    IPartyDirectory parties, IFinancialYears years, IPurchasingSettings settings, IDocumentSequences sequences, IPermissionProbe permissions, IDataScope dataScope,
    ICurrentUser currentUser, TimeProvider clock)
{
    public const string JobWorker = "JobWorker";

    /// <summary>The user (or <c>system</c>) recorded as poster.</summary>
    public string Actor => currentUser.UserId ?? "system";

    public DateTimeOffset Now => clock.GetUtcNow();

    /// <summary>
    /// A karigar of the company (party type <c>Supplier</c> / <c>Both</c>, supplier type <c>JobWorker</c>; 400 <c>jobwork.karigar_invalid</c>), active
    /// (422 <c>party.inactive</c>) and used by the branch.
    /// </summary>
    public async Task<SupplierFacts> RequireKarigarAsync(PurchasingOrganization company, PurchasingOrganization unit, Guid? partyId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(company);
        ArgumentNullException.ThrowIfNull(unit);
        var id = partyId ?? throw PurchasingValidation.Invalid(JobWorkErrors.KarigarInvalid, "partyId", "Choose the karigar.");
        var karigar = await parties.GetAsync(company.Id, id, cancellationToken);
        if (!karigar.Found || karigar.PartyType is not ("Supplier" or "Both") || !string.Equals(karigar.SupplierType, JobWorker, StringComparison.Ordinal))
        {
            throw PurchasingValidation.Invalid(JobWorkErrors.KarigarInvalid, "partyId", "Choose a karigar (a supplier of type job worker) of the company.");
        }

        if (!karigar.Active)
        {
            throw new DomainException(BillDrafter.PartyInactive, $"Karigar {karigar.Code} is inactive.");
        }

        if (karigar.BranchUnitIds.Count > 0 && !karigar.BranchUnitIds.Intersect(PurchasingOrganizationResolver.PathIds(unit)).Any())
        {
            throw PurchasingValidation.Invalid(JobWorkErrors.KarigarInvalid, "partyId", $"Karigar {karigar.Code} is not used by this branch.");
        }

        return karigar;
    }

    /// <summary>
    /// The document date (today when empty; not in the future), its financial year (422 <c>period.not_found</c>) and, when
    /// <paramref name="requireOpen"/>, an open period (422 <c>period.not_open</c>).
    /// </summary>
    public async Task<JobWorkDate> DateAsync(PurchasingOrganization company, DateOnly? date, string property, bool requireOpen, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(company);
        var today = (await settings.GetAsync(company.Id, cancellationToken)).LocalDate(clock.GetUtcNow());
        var value = date ?? today;
        if (value > today)
        {
            throw PurchasingValidation.Invalid(BillErrors.DateInvalid, property, "The date cannot be in the future.");
        }

        var year = await years.ForDateAsync(company.Id, value, cancellationToken)
            ?? throw new DomainException(BillDrafter.PeriodNotFound, $"No financial year covers {PurchasingFormat.Date(value)}.");
        var open = string.Equals(year.PeriodStatus, "Open", StringComparison.Ordinal);
        if (requireOpen && !open)
        {
            throw new DomainException(BillPosting.PeriodNotOpen, $"The accounting period of {PurchasingFormat.Date(value)} is not open.");
        }

        return new JobWorkDate(value, year, open);
    }

    public async Task<DateOnly> TodayAsync(Guid organizationId, CancellationToken cancellationToken) =>
        (await settings.GetAsync(organizationId, cancellationToken)).LocalDate(clock.GetUtcNow());

    /// <summary>The unit is in the user's branch scope (consumers ignore the scope).</summary>
    public bool Visible(Guid unitId) => dataScope.IsIgnored || (dataScope.Current is { Granted: true } scope && (scope.AllUnits || scope.UnitIds.Contains(unitId)));

    /// <summary>A branch the user works in → 403 <c>DataScopeDenied</c> otherwise.</summary>
    public void RequireVisible(PurchasingOrganization company, PurchasingOrganization unit, string entityType)
    {
        ArgumentNullException.ThrowIfNull(company);
        ArgumentNullException.ThrowIfNull(unit);
        if (!Visible(unit.Id))
        {
            throw new DataScopeDeniedException(entityType, company.Id, unit.Id);
        }
    }

    /// <summary>Stock values are shown only with <c>inventory.cost.view</c>.</summary>
    public Task<bool> CostVisibleAsync(CancellationToken cancellationToken) => permissions.HasAsync(PurchasingPermissions.CostView, cancellationToken);

    /// <summary>The next gapless number of a document type (row lock held until the open transaction ends, D11).</summary>
    public async Task<string> NumberAsync(
        PurchasingOrganization company, PurchasingOrganization unit, string documentType, Func<PurchasingSettings, string> format, FinancialYearFacts year, DateOnly date,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(company);
        ArgumentNullException.ThrowIfNull(unit);
        ArgumentNullException.ThrowIfNull(format);
        ArgumentNullException.ThrowIfNull(year);
        var pattern = format(await settings.GetAsync(company.Id, cancellationToken));
        var scope = DocumentNumber.IsPerBranch(pattern) ? unit.Id : company.Id;
        var value = await sequences.NextValueAsync(company.Id, documentType, scope, year.YearId, cancellationToken);
        return DocumentNumber.Format(pattern, new DocumentNumberContext(documentType, year.YearCode, year.StartDate, year.EndDate, date, unit.Code, value));
    }

    public static decimal Money(decimal value) => JobWorkMath.Money(value);

    public static decimal? Masked(decimal? value, bool visible) => visible && value is { } v ? Money(v) : null;
}
