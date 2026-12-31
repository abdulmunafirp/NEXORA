using Nexora.BuildingBlocks.Domain;
using Nexora.Purchasing.Domain.Bills;

namespace Nexora.Purchasing.Domain.JobWork;

/// <summary>Status of a job order (KarigarJobWork.md §1.2): Draft → Open → Completed, or Cancelled.</summary>
public static class JobOrderStatuses
{
    public const string Draft = "Draft";
    public const string Open = "Open";
    public const string Completed = "Completed";
    public const string Cancelled = "Cancelled";

    public static IReadOnlyList<string> All { get; } = [Draft, Open, Completed, Cancelled];
}

/// <summary>Error codes of karigar job work (KarigarJobWork.md §1).</summary>
public static class JobWorkErrors
{
    public const string KarigarInvalid = "jobwork.karigar_invalid";
    public const string LineInvalid = "jobwork.line_invalid";
    public const string MetalMixed = "jobwork.metal_mixed";
    public const string MetalOwed = "jobwork.metal_owed";
    public const string MetalExceedsBalance = "jobwork.metal_exceeds_balance";
    public const string LineComplete = "jobwork.line_complete";
    public const string HuidDuplicate = "jobwork.huid_duplicate";
    public const string LocationInvalid = "jobwork.location_invalid";
    public const string OrderInvalid = "jobwork.order_invalid";
    public const string LotInsufficient = "stock.lot_insufficient";
    public const string RateMissing = "rate.missing";
}

/// <summary>Limits and rounding shared by the job-work documents.</summary>
public static class JobWorkMath
{
    public const decimal MaxWastagePercent = 30m;

    /// <summary>Wastage allowance of a piece (J7): net × wastage % ÷ 100, 3 decimals.</summary>
    public static decimal Allowance(decimal net, decimal wastagePercent) => decimal.Round(net * wastagePercent / 100m, 3, MidpointRounding.AwayFromZero);

    public static decimal Money(decimal value) => decimal.Round(value, 2, MidpointRounding.AwayFromZero);

    public static string? Cut(string? value, int max) => value is null ? null : value.Length <= max ? value : value[..max];
}

/// <summary>The karigar of a job-work document as saved (a snapshot of the party).</summary>
public sealed record KarigarSnapshot(Guid PartyId, string PartyName, string PartyCode);

/// <summary>A job order line as computed by the save (category facts copied from Inventory).</summary>
public sealed record JobOrderLineValues(
    Guid CategoryId, string CategoryCode, Guid MetalId, Guid PurityId, decimal PurityPercent, string Description, string? StoneDetails, int PiecesOrdered,
    decimal? EstGrossWeight, decimal? EstNetWeight, decimal WastagePercent, decimal MakingPerGram, Guid? SalesOrderLineId = null);

/// <summary>
/// A job order (KarigarJobWork.md §1.2): what a karigar is asked to make. A draft is changed freely; confirming numbers it (<c>JO/…</c>)
/// and fixes its terms (wastage and making decide the karigar's metal credit); receipts count the pieces received and complete it.
/// Carries no value and publishes no accounting event.
/// </summary>
public sealed class JobOrder : AuditableAggregateRoot<Guid>, IUnitScoped
{
    public const int MaxLines = 50;
    public const int NoteMaxLength = 500;
    public const int DescriptionMaxLength = 200;
    public const int StoneDetailsMaxLength = 300;

    private readonly List<JobOrderLine> lines = [];

    private JobOrder()
    {
    }

    public Guid OrganizationId { get; private set; }

    public Guid OrganizationUnitId { get; private set; }

    public Guid PartyId { get; private set; }

    public string PartyName { get; private set; } = string.Empty;

    public string PartyCode { get; private set; } = string.Empty;

    public DateOnly OrderDate { get; private set; }

    public DateOnly? PromisedDate { get; private set; }

    public Guid YearId { get; private set; }

    public string? Number { get; private set; }

    public string DraftRef { get; private set; } = string.Empty;

    public string Status { get; private set; } = JobOrderStatuses.Draft;

    public string? Note { get; private set; }

    public DateTimeOffset? ConfirmedAt { get; private set; }

    public string? ConfirmedBy { get; private set; }

    public DateTimeOffset? CompletedAt { get; private set; }

    public string? CompletedBy { get; private set; }

    /// <summary>The sales order this job order was made for (C8b, L20); set at insert.</summary>
    public Guid? SalesOrderId { get; private set; }

    public string? SalesOrderNumber { get; private set; }

    public string? CustomerName { get; private set; }

    public uint RowVersion { get; private set; }

    public IReadOnlyList<JobOrderLine> Lines => lines;

    public static JobOrder Draft(Guid organizationId, Guid unitId, KarigarSnapshot karigar, DateOnly orderDate, DateOnly? promisedDate, Guid yearId, string? note,
        IReadOnlyList<JobOrderLineValues> values)
    {
        var id = Guid.CreateVersion7();
        var order = new JobOrder { Id = id, OrganizationId = organizationId, DraftRef = "DRAFT-" + id.ToString("N")[^8..].ToUpperInvariant() };
        order.Apply(unitId, karigar, orderDate, promisedDate, yearId, note, values);
        return order;
    }

    /// <summary>A Draft job order made by Purchasing for a confirmed sales order (C8b, L20): linked once, at creation.</summary>
    public static JobOrder ForSalesOrder(Guid organizationId, Guid unitId, KarigarSnapshot karigar, DateOnly orderDate, DateOnly? promisedDate, Guid yearId, string? note,
        IReadOnlyList<JobOrderLineValues> values, Guid salesOrderId, string salesOrderNumber, string customerName)
    {
        var order = Draft(organizationId, unitId, karigar, orderDate, promisedDate, yearId, note, values);
        order.SalesOrderId = salesOrderId;
        order.SalesOrderNumber = JobWorkMath.Cut(salesOrderNumber, 40);
        order.CustomerName = JobWorkMath.Cut(customerName, 200);
        return order;
    }

    /// <summary>Replaces header and lines of a draft.</summary>
    public void Apply(Guid unitId, KarigarSnapshot karigar, DateOnly orderDate, DateOnly? promisedDate, Guid yearId, string? note, IReadOnlyList<JobOrderLineValues> values)
    {
        ArgumentNullException.ThrowIfNull(karigar);
        ArgumentNullException.ThrowIfNull(values);
        EnsureStatus(JobOrderStatuses.Draft);
        if (promisedDate is { } promised && promised < orderDate)
        {
            throw new DomainException(BillErrors.DateInvalid, "The promised date is on or after the order date.");
        }

        if (values.Count is 0 or > MaxLines)
        {
            throw new DomainException(JobWorkErrors.LineInvalid, $"A job order has 1 to {MaxLines} lines.");
        }

        var created = new List<JobOrderLine>();
        var no = 1;
        foreach (var value in values)
        {
            created.Add(JobOrderLine.Create(Id, no++, value));
        }

        OrganizationUnitId = unitId;
        PartyId = karigar.PartyId;
        PartyName = karigar.PartyName;
        PartyCode = karigar.PartyCode;
        OrderDate = orderDate;
        PromisedDate = promisedDate;
        YearId = yearId;
        Note = JobWorkMath.Cut(string.IsNullOrWhiteSpace(note) ? null : note.Trim(), NoteMaxLength);
        lines.Clear();
        lines.AddRange(created);
    }

    public void EnsureStatus(params string[] statuses)
    {
        if (!statuses.Contains(Status))
        {
            throw new DomainException(BillErrors.StatusInvalid, $"The job order is {Status}; this needs {string.Join(" or ", statuses)}.");
        }
    }

    /// <summary>Numbered and open: its terms are fixed from now on.</summary>
    public void Confirm(string number, string by, DateTimeOffset at)
    {
        EnsureStatus(JobOrderStatuses.Draft);
        Number = number;
        Status = JobOrderStatuses.Open;
        ConfirmedAt = at;
        ConfirmedBy = by;
    }

    public void Complete(string by, DateTimeOffset at)
    {
        EnsureStatus(JobOrderStatuses.Open);
        Status = JobOrderStatuses.Completed;
        CompletedAt = at;
        CompletedBy = by;
    }

    /// <summary>A draft, or an open order without receipts (the caller checks the receipts).</summary>
    public void Cancel()
    {
        EnsureStatus(JobOrderStatuses.Draft, JobOrderStatuses.Open);
        if (lines.Any(l => l.PiecesReceived > 0))
        {
            throw new DomainException(BillErrors.StatusInvalid, "Pieces were received against the job order; it can only be completed.");
        }

        Status = JobOrderStatuses.Cancelled;
    }

    /// <summary>
    /// A posted receipt adds its pieces per line (409 <c>jobwork.line_complete</c> above the ordered count); the order completes when every
    /// line has its pieces. Returns true when it completed.
    /// </summary>
    public bool Receive(IReadOnlyDictionary<Guid, int> pieces, string by, DateTimeOffset at)
    {
        ArgumentNullException.ThrowIfNull(pieces);
        EnsureStatus(JobOrderStatuses.Open);
        foreach (var (lineId, count) in pieces)
        {
            var line = lines.FirstOrDefault(l => l.Id == lineId) ?? throw new DomainException(JobWorkErrors.LineInvalid, "The piece's job order line is not on the order.");
            line.Receive(count);
        }

        if (lines.All(l => l.PiecesReceived >= l.PiecesOrdered))
        {
            Complete(by, at);
            return true;
        }

        return false;
    }
}

/// <summary>A line of a job order: what is made, the karat, the agreed wastage allowance and making charge.</summary>
public sealed class JobOrderLine
{
    private JobOrderLine()
    {
    }

    public Guid Id { get; private set; }

    public Guid JobOrderId { get; private set; }

    public int LineNo { get; private set; }

    public Guid CategoryId { get; private set; }

    public string CategoryCode { get; private set; } = string.Empty;

    public Guid MetalId { get; private set; }

    public Guid PurityId { get; private set; }

    public decimal PurityPercent { get; private set; }

    public Guid? DesignId { get; private set; }

    public string? DesignCode { get; private set; }

    public string Description { get; private set; } = string.Empty;

    public string? StoneDetails { get; private set; }

    public int PiecesOrdered { get; private set; }

    public int PiecesReceived { get; private set; }

    public decimal? EstGrossWeight { get; private set; }

    public decimal? EstNetWeight { get; private set; }

    public decimal WastagePercent { get; private set; }

    public decimal MakingPerGram { get; private set; }

    /// <summary>The sales order line this line makes (C8b); set at insert.</summary>
    public Guid? SalesOrderLineId { get; private set; }

    public int PiecesOpen => Math.Max(0, PiecesOrdered - PiecesReceived);

    internal static JobOrderLine Create(Guid orderId, int lineNo, JobOrderLineValues v)
    {
        var description = v.Description?.Trim() ?? string.Empty;
        if (description.Length is 0 or > JobOrder.DescriptionMaxLength)
        {
            throw new DomainException(JobWorkErrors.LineInvalid, $"Line {lineNo}: the description has 1 to {JobOrder.DescriptionMaxLength} characters.");
        }

        if (v.PiecesOrdered is < 1 or > 10000)
        {
            throw new DomainException(JobWorkErrors.LineInvalid, $"Line {lineNo}: order 1 to 10000 pieces.");
        }

        if (v.WastagePercent < 0 || v.WastagePercent > JobWorkMath.MaxWastagePercent || decimal.Round(v.WastagePercent, 4) != v.WastagePercent)
        {
            throw new DomainException(JobWorkErrors.LineInvalid, $"Line {lineNo}: the wastage allowance is 0 to {JobWorkMath.MaxWastagePercent} %.");
        }

        if (v.MakingPerGram < 0 || decimal.Round(v.MakingPerGram, 4) != v.MakingPerGram)
        {
            throw new DomainException(JobWorkErrors.LineInvalid, $"Line {lineNo}: the making charge per gram is zero or more.");
        }

        if ((v.EstGrossWeight is { } g && (g < 0 || !BillMath.IsWeight(g))) || (v.EstNetWeight is { } n && (n < 0 || !BillMath.IsWeight(n)))
            || (v.EstGrossWeight is { } gross && v.EstNetWeight is { } net && net > gross))
        {
            throw new DomainException(JobWorkErrors.LineInvalid, $"Line {lineNo}: estimated weights are zero or more (grams, 3 decimals), net not above gross.");
        }

        return new JobOrderLine
        {
            Id = Guid.CreateVersion7(),
            JobOrderId = orderId,
            LineNo = lineNo,
            CategoryId = v.CategoryId,
            CategoryCode = v.CategoryCode,
            MetalId = v.MetalId,
            PurityId = v.PurityId,
            PurityPercent = v.PurityPercent,
            Description = description,
            StoneDetails = JobWorkMath.Cut(string.IsNullOrWhiteSpace(v.StoneDetails) ? null : v.StoneDetails.Trim(), JobOrder.StoneDetailsMaxLength),
            PiecesOrdered = v.PiecesOrdered,
            EstGrossWeight = v.EstGrossWeight,
            EstNetWeight = v.EstNetWeight,
            WastagePercent = v.WastagePercent,
            MakingPerGram = v.MakingPerGram,
            SalesOrderLineId = v.SalesOrderLineId,
        };
    }

    internal void Receive(int count)
    {
        if (count <= 0 || PiecesReceived + count > PiecesOrdered)
        {
            throw new DomainException(JobWorkErrors.LineComplete,
                $"Line {LineNo} ({Description}): {PiecesOpen} of {PiecesOrdered} pieces are still open; {count} cannot be received.");
        }

        PiecesReceived += count;
    }
}
