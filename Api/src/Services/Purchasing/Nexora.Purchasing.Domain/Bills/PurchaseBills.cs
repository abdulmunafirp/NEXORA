using Nexora.BuildingBlocks.Domain;

namespace Nexora.Purchasing.Domain.Bills;

public static class BillStatuses
{
    public const string Draft = "Draft";
    public const string Submitted = "Submitted";
    public const string Posted = "Posted";
    public const string Rejected = "Rejected";
    public const string Cancelled = "Cancelled";
}

/// <summary>Line kinds = the kind of the line's Inventory item category (SupplierBills.md §1.3, Y5).</summary>
public static class BillLineKinds
{
    public const string Metal = "Metal";
    public const string Jewellery = "Jewellery";
    public const string Stone = "Stone";
    public const string Service = "Service";

    public static IReadOnlyList<string> All { get; } = [Metal, Jewellery, Stone, Service];

    /// <summary>Metal and Jewellery lines are received into Inventory (lots).</summary>
    public static bool IsStock(string kind) => kind is Metal or Jewellery;
}

public static class TaxTreatments
{
    public const string Charged = "Charged";

    /// <summary>The supplier charges no GST (composition, unregistered, overseas – Y10).</summary>
    public const string NotCharged = "NotCharged";
}

public static class BillAccountingStatuses
{
    public const string NotRequired = "NotRequired";
    public const string Pending = "Pending";
    public const string Posted = "Posted";
    public const string Failed = "Failed";
}

public static class BillStockStatuses
{
    public const string NotRequired = "NotRequired";
    public const string Pending = "Pending";
    public const string Received = "Received";
}

/// <summary>Error codes of supplier bills (SupplierBills.md).</summary>
public static class BillErrors
{
    public const string SupplierInvalid = "purchasing.supplier_invalid";
    public const string SupplierBillDuplicate = "purchasing.supplier_bill_duplicate";
    public const string LineInvalid = "purchasing.line_invalid";
    public const string LocationInvalid = "purchasing.location_invalid";
    public const string RoundOffInvalid = "purchasing.round_off_invalid";
    public const string DateInvalid = "purchasing.date_invalid";
    public const string StatusInvalid = "purchasing.status_invalid";
    public const string AttachmentRequired = "purchasing.attachment_required";
    public const string UnitInvalid = "purchasing.unit_invalid";
    public const string TaxChanged = "tax.changed";
    public const string TaxOverrideForbidden = "purchasing.tax_override_forbidden";
}

/// <summary>Weights of purchase lines (Phase4_Overview.md §4.2): grams with 3 decimals, fine = weight × purity % / 100 rounded to 3.</summary>
public static class BillMath
{
    public static bool IsWeight(decimal value) => decimal.Round(value, 3) == value;

    public static bool IsMoney(decimal value) => decimal.Round(value, 2) == value;

    public static decimal Fine(decimal weight, decimal purityPercent) => decimal.Round(weight * purityPercent / 100m, 3, MidpointRounding.AwayFromZero);

    public static decimal Money(decimal value) => decimal.Round(value, 2, MidpointRounding.AwayFromZero);

    /// <summary>The supplier's number for the uniqueness rule: upper case, without white space.</summary>
    public static string SupplierBillKey(string supplierBillNo) =>
        new string(supplierBillNo.Where(c => !char.IsWhiteSpace(c)).ToArray()).ToUpperInvariant();
}

/// <summary>The header of a bill as saved (party name and code from the Party service at the save).</summary>
public sealed record BillHeader(
    Guid PartyId, string PartyName, string PartyCode, string SupplierBillNo, DateOnly BillDate, DateOnly DueDate, Guid YearId, Guid? LocationId,
    bool InterState, string TaxTreatment, decimal RoundOff, bool TaxOverridden, IReadOnlyList<Guid> RateVersionIds, string? Note);

/// <summary>A line as computed by the save (weights, tax components); the domain checks its invariants.</summary>
public sealed record BillLineValues(
    string Kind, Guid CategoryId, string CategoryCode, Guid? MetalId, Guid? PurityId, decimal? PurityPercent, string Description,
    decimal? GrossWeight, decimal? StoneWeight, decimal? NetWeight, decimal? FineWeight, decimal Amount, string? HsnCode,
    Guid? TaxCodeId, string? TaxCode, Guid? DefaultTaxCodeId, Guid? RateVersionId, decimal? TaxRatePercent,
    decimal Cgst, decimal Sgst, decimal Utgst, decimal Igst, decimal Cess);

/// <summary>What the printed bill needs of the supplier, taken at posting (Phase4_Overview.md §4.3).</summary>
public sealed record PartySnapshot(string? Gstin, string? StateCode, string? RegistrationType, string? Address);

/// <summary>
/// A supplier bill (SupplierBills.md §1.2): a draft with lines, submitted to Workflow, numbered and immutable once posted (guard
/// trigger). The posted bill later records the Accounting Engine's and Inventory's answers and its attachment count.
/// </summary>
public sealed class PurchaseBill : AuditableAggregateRoot<Guid>, IUnitScoped, IAccountingAnswered
{
    public const int MaxLines = 200;
    public const int SupplierBillNoMaxLength = 40;
    public const int NoteMaxLength = 500;
    public const int TextMaxLength = 300;
    public const int MessageMaxLength = 500;

    private readonly List<PurchaseBillLine> lines = [];

    private PurchaseBill()
    {
    }

    public Guid OrganizationId { get; private set; }

    public Guid OrganizationUnitId { get; private set; }

    public Guid PartyId { get; private set; }

    public string PartyName { get; private set; } = string.Empty;

    public string PartyCode { get; private set; } = string.Empty;

    public string? PartyGstin { get; private set; }

    public string? PartyStateCode { get; private set; }

    public string? PartyRegistrationType { get; private set; }

    public string? PartyAddress { get; private set; }

    public string SupplierBillNo { get; private set; } = string.Empty;

    public string SupplierBillKey { get; private set; } = string.Empty;

    public DateOnly BillDate { get; private set; }

    public DateOnly DueDate { get; private set; }

    public Guid YearId { get; private set; }

    public string? Number { get; private set; }

    public string DraftRef { get; private set; } = string.Empty;

    public string Status { get; private set; } = BillStatuses.Draft;

    public Guid? LocationId { get; private set; }

    public bool InterState { get; private set; }

    public string TaxTreatment { get; private set; } = TaxTreatments.Charged;

    public decimal TaxableAmount { get; private set; }

    public decimal TaxAmount { get; private set; }

    public decimal RoundOff { get; private set; }

    public decimal TotalAmount { get; private set; }

    public bool TaxOverridden { get; private set; }

    public Guid[] RateVersionIds { get; private set; } = [];

    public int AttachmentCount { get; private set; }

    public string? Note { get; private set; }

    public string? ApprovalType { get; private set; }

    public Guid? ApprovalSubmissionId { get; private set; }

    public string? ApprovedBy { get; private set; }

    public DateTimeOffset? ApprovedAt { get; private set; }

    public string? PostedBy { get; private set; }

    public DateTimeOffset? PostedAt { get; private set; }

    public string? RejectionReason { get; private set; }

    public string AccountingStatus { get; private set; } = BillAccountingStatuses.NotRequired;

    public Guid? JournalId { get; private set; }

    public string? JournalNumber { get; private set; }

    public string? AccountingMessage { get; private set; }

    public string StockStatus { get; private set; } = BillStockStatuses.NotRequired;

    public Guid? StockDocumentId { get; private set; }

    public string? StockDocumentNumber { get; private set; }

    public uint RowVersion { get; private set; }

    public IReadOnlyList<PurchaseBillLine> Lines => lines;

    public bool HasStockLines => lines.Any(l => BillLineKinds.IsStock(l.LineKind));

    public static PurchaseBill Draft(Guid organizationId, Guid unitId, BillHeader header, IReadOnlyList<BillLineValues> lineValues)
    {
        var id = Guid.CreateVersion7();
        var bill = new PurchaseBill
        {
            Id = id,
            OrganizationId = organizationId,
            OrganizationUnitId = unitId,
            DraftRef = "DRAFT-" + id.ToString("N")[^8..].ToUpperInvariant(),
        };
        bill.Apply(unitId, header, lineValues);
        return bill;
    }

    /// <summary>Replaces header and lines of a draft; totals follow from the lines and the round-off.</summary>
    public void Apply(Guid unitId, BillHeader header, IReadOnlyList<BillLineValues> lineValues)
    {
        ArgumentNullException.ThrowIfNull(header);
        ArgumentNullException.ThrowIfNull(lineValues);
        EnsureStatus(BillStatuses.Draft);
        var supplierBillNo = header.SupplierBillNo?.Trim() ?? string.Empty;
        if (supplierBillNo.Length is 0 or > SupplierBillNoMaxLength)
        {
            throw new DomainException(BillErrors.LineInvalid, $"The supplier bill no. has 1 to {SupplierBillNoMaxLength} characters.");
        }

        if (header.DueDate < header.BillDate)
        {
            throw new DomainException(BillErrors.DateInvalid, "The due date cannot be before the bill date.");
        }

        if (lineValues.Count is 0 or > MaxLines)
        {
            throw new DomainException(BillErrors.LineInvalid, $"A bill has 1 to {MaxLines} lines.");
        }

        if (!BillMath.IsMoney(header.RoundOff))
        {
            throw new DomainException(BillErrors.RoundOffInvalid, "The round-off has at most 2 decimals.");
        }

        var note = header.Note?.Trim();
        if (note?.Length > NoteMaxLength)
        {
            throw new DomainException(BillErrors.LineInvalid, $"The note has at most {NoteMaxLength} characters.");
        }

        OrganizationUnitId = unitId;
        PartyId = header.PartyId;
        PartyName = header.PartyName;
        PartyCode = header.PartyCode;
        SupplierBillNo = supplierBillNo;
        SupplierBillKey = BillMath.SupplierBillKey(supplierBillNo);
        BillDate = header.BillDate;
        DueDate = header.DueDate;
        YearId = header.YearId;
        LocationId = header.LocationId;
        InterState = header.InterState;
        TaxTreatment = header.TaxTreatment;
        RoundOff = header.RoundOff;
        TaxOverridden = header.TaxOverridden;
        RateVersionIds = header.RateVersionIds.Distinct().ToArray();
        Note = string.IsNullOrEmpty(note) ? null : note;

        lines.Clear();
        var no = 1;
        foreach (var value in lineValues)
        {
            lines.Add(PurchaseBillLine.Create(Id, no++, value));
        }

        TaxableAmount = lines.Sum(l => l.Amount);
        TaxAmount = lines.Sum(l => l.TaxAmount);
        TotalAmount = TaxableAmount + TaxAmount + RoundOff;
        if (TotalAmount <= 0)
        {
            throw new DomainException(BillErrors.RoundOffInvalid, "The bill total must be above zero.");
        }
    }

    public bool IsDraft => Status == BillStatuses.Draft;

    public void EnsureStatus(params string[] statuses)
    {
        if (!statuses.Contains(Status))
        {
            throw new DomainException(BillErrors.StatusInvalid, $"The bill is {Status}; this needs {string.Join(" or ", statuses)}.");
        }
    }

    public void Cancel()
    {
        EnsureStatus(BillStatuses.Draft);
        Status = BillStatuses.Cancelled;
    }

    /// <summary>Submitted to Workflow (SupplierBills.md §1.8).</summary>
    public void Submit(string approvalType, Guid submissionId)
    {
        EnsureStatus(BillStatuses.Draft);
        Status = BillStatuses.Submitted;
        ApprovalType = approvalType;
        ApprovalSubmissionId = submissionId;
    }

    public void Approve(string? by, DateTimeOffset at)
    {
        EnsureStatus(BillStatuses.Submitted);
        ApprovedBy = by;
        ApprovedAt = at;
    }

    public void Reject(string reason, string? by, DateTimeOffset at)
    {
        EnsureStatus(BillStatuses.Submitted);
        Status = BillStatuses.Rejected;
        RejectionReason = Cut(reason, TextMaxLength);
        ApprovedBy = by;
        ApprovedAt = at;
    }

    /// <summary>The number taken inside the posting transaction.</summary>
    public void AssignNumber(string number)
    {
        EnsureStatus(BillStatuses.Submitted);
        Number = number;
    }

    /// <summary>Posted under its number with the supplier snapshot; accounting and (with stock lines) the stock receipt are pending.</summary>
    public void Post(PartySnapshot snapshot, string by, DateTimeOffset at)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        EnsureStatus(BillStatuses.Submitted);
        if (Number is null)
        {
            throw new DomainException(BillErrors.StatusInvalid, "The bill has no number yet.");
        }

        PartyGstin = snapshot.Gstin;
        PartyStateCode = snapshot.StateCode;
        PartyRegistrationType = snapshot.RegistrationType;
        PartyAddress = Cut(snapshot.Address, 600);
        Status = BillStatuses.Posted;
        PostedBy = by;
        PostedAt = at;
        AccountingStatus = BillAccountingStatuses.Pending;
        StockStatus = HasStockLines ? BillStockStatuses.Pending : BillStockStatuses.NotRequired;
    }

    public void AccountingCompleted(Guid journalId, string journalNumber)
    {
        AccountingStatus = BillAccountingStatuses.Posted;
        JournalId = journalId;
        JournalNumber = journalNumber;
        AccountingMessage = null;
    }

    public void AccountingFailed(string reasonCode, string message)
    {
        // A failure never overwrites a later success (answers may arrive out of order after a reprocess).
        if (AccountingStatus == BillAccountingStatuses.Posted)
        {
            return;
        }

        AccountingStatus = BillAccountingStatuses.Failed;
        AccountingMessage = Cut($"{reasonCode}: {message}", MessageMaxLength);
    }

    /// <summary>Inventory received the stock lines (StockReceiptRecordedV1); lots per bill line.</summary>
    public void StockReceived(Guid stockDocumentId, string stockDocumentNumber, IReadOnlyDictionary<Guid, (Guid LotId, string LotNumber)> lots)
    {
        ArgumentNullException.ThrowIfNull(lots);
        if (Status != BillStatuses.Posted)
        {
            return;
        }

        StockStatus = BillStockStatuses.Received;
        StockDocumentId = stockDocumentId;
        StockDocumentNumber = stockDocumentNumber;
        foreach (var line in lines)
        {
            if (lots.TryGetValue(line.Id, out var lot))
            {
                line.SetLot(lot.LotId, lot.LotNumber);
            }
        }
    }

    public void AttachmentAdded() => AttachmentCount++;

    public void AttachmentRemoved() => AttachmentCount = Math.Max(0, AttachmentCount - 1);

    private static string? Cut(string? value, int max) => value is null ? null : value.Length <= max ? value : value[..max];
}

/// <summary>A line of a supplier bill (SupplierBills.md §1.3); the lot is set from Inventory's receipt answer.</summary>
public sealed class PurchaseBillLine
{
    public const int DescriptionMaxLength = 200;

    private PurchaseBillLine()
    {
    }

    public Guid Id { get; private set; }

    public Guid BillId { get; private set; }

    public int LineNo { get; private set; }

    public string LineKind { get; private set; } = BillLineKinds.Metal;

    public Guid CategoryId { get; private set; }

    public string CategoryCode { get; private set; } = string.Empty;

    public Guid? MetalId { get; private set; }

    public Guid? PurityId { get; private set; }

    public decimal? PurityPercent { get; private set; }

    public string Description { get; private set; } = string.Empty;

    public decimal? GrossWeight { get; private set; }

    public decimal? StoneWeight { get; private set; }

    public decimal? NetWeight { get; private set; }

    public decimal? FineWeight { get; private set; }

    public decimal Amount { get; private set; }

    public string? HsnCode { get; private set; }

    public Guid? TaxCodeId { get; private set; }

    public string? TaxCode { get; private set; }

    public Guid? DefaultTaxCodeId { get; private set; }

    public Guid? RateVersionId { get; private set; }

    public decimal? TaxRatePercent { get; private set; }

    public decimal CgstAmount { get; private set; }

    public decimal SgstAmount { get; private set; }

    public decimal UtgstAmount { get; private set; }

    public decimal IgstAmount { get; private set; }

    public decimal CessAmount { get; private set; }

    public decimal TaxAmount { get; private set; }

    public Guid? LotId { get; private set; }

    public string? LotNumber { get; private set; }

    internal static PurchaseBillLine Create(Guid billId, int lineNo, BillLineValues v)
    {
        if (!BillLineKinds.All.Contains(v.Kind))
        {
            throw new DomainException(BillErrors.LineInvalid, $"Line {lineNo}: unknown line kind.");
        }

        if (v.Amount <= 0 || !BillMath.IsMoney(v.Amount))
        {
            throw new DomainException(BillErrors.LineInvalid, $"Line {lineNo}: the amount is above zero with at most 2 decimals.");
        }

        var description = v.Description?.Trim() ?? string.Empty;
        if (description.Length is 0 or > DescriptionMaxLength)
        {
            throw new DomainException(BillErrors.LineInvalid, $"Line {lineNo}: the description has 1 to {DescriptionMaxLength} characters.");
        }

        if (new[] { v.Cgst, v.Sgst, v.Utgst, v.Igst, v.Cess }.Any(t => t < 0))
        {
            throw new DomainException(BillErrors.LineInvalid, $"Line {lineNo}: tax amounts are zero or more.");
        }

        if (BillLineKinds.IsStock(v.Kind))
        {
            if (v.PurityId is null || v.MetalId is null || v.PurityPercent is not { } purity || purity <= 0 || purity > 100
                || v.GrossWeight is not { } gross || gross <= 0 || !BillMath.IsWeight(gross)
                || v.StoneWeight is { } stone && (stone < 0 || stone >= gross || !BillMath.IsWeight(stone))
                || v.FineWeight is not > 0)
            {
                throw new DomainException(BillErrors.LineInvalid, $"Line {lineNo}: a {v.Kind.ToLowerInvariant()} line needs a purity (above 0, at most 100 %), a gross weight above zero (grams, 3 decimals), a stone weight below the gross weight and a fine weight above zero.");
            }

            if (v.Kind == BillLineKinds.Metal && v.StoneWeight is > 0)
            {
                throw new DomainException(BillErrors.LineInvalid, $"Line {lineNo}: a metal line has no stone weight.");
            }
        }
        else if (v.GrossWeight is not null || v.StoneWeight is not null || v.FineWeight is not null)
        {
            throw new DomainException(BillErrors.LineInvalid, $"Line {lineNo}: a {v.Kind.ToLowerInvariant()} line has no weights.");
        }

        var stock = BillLineKinds.IsStock(v.Kind);
        return new PurchaseBillLine
        {
            Id = Guid.CreateVersion7(),
            BillId = billId,
            LineNo = lineNo,
            LineKind = v.Kind,
            CategoryId = v.CategoryId,
            CategoryCode = v.CategoryCode,
            MetalId = stock ? v.MetalId : null,
            PurityId = stock ? v.PurityId : null,
            PurityPercent = stock ? v.PurityPercent : null,
            Description = description,
            GrossWeight = v.GrossWeight,
            StoneWeight = stock ? v.StoneWeight ?? 0m : null,
            NetWeight = v.NetWeight,
            FineWeight = v.FineWeight,
            Amount = v.Amount,
            HsnCode = string.IsNullOrWhiteSpace(v.HsnCode) ? null : v.HsnCode.Trim(),
            TaxCodeId = v.TaxCodeId,
            TaxCode = v.TaxCode,
            DefaultTaxCodeId = v.DefaultTaxCodeId,
            RateVersionId = v.RateVersionId,
            TaxRatePercent = v.TaxRatePercent,
            CgstAmount = v.Cgst,
            SgstAmount = v.Sgst,
            UtgstAmount = v.Utgst,
            IgstAmount = v.Igst,
            CessAmount = v.Cess,
            TaxAmount = v.Cgst + v.Sgst + v.Utgst + v.Igst + v.Cess,
        };
    }

    internal void SetLot(Guid lotId, string lotNumber)
    {
        LotId ??= lotId;
        LotNumber ??= lotNumber;
    }
}

/// <summary>The accounting event a posted bill published and the Engine's answer (Phase4_Database_Design.md §12.5).</summary>
public sealed class PurchaseAccountingEvent : IOrganizationScoped
{
    public const string BillEventCode = "PURCHASE_BILL_POSTED";
    public const string PaymentEventCode = "SUPPLIER_PAYMENT_MADE";
    public const string ReturnEventCode = "PURCHASE_RETURN_POSTED";
    public const string JobWorkMetalEventCode = "JOBWORK_METAL_ISSUED";
    public const string JobWorkReceiptEventCode = "JOBWORK_METAL_RECEIVED";
    public const string SettlementEventCode = "METAL_SETTLEMENT_POSTED";

    private PurchaseAccountingEvent()
    {
    }

    public Guid EventId { get; private set; }

    public Guid OrganizationId { get; private set; }

    /// <summary>The bill that published the event (one owner per row: bill, payment, return, metal document, job-work receipt or settlement).</summary>
    public Guid? BillId { get; private set; }

    /// <summary>The supplier payment that published the event.</summary>
    public Guid? PaymentId { get; private set; }

    /// <summary>The purchase return that published the event.</summary>
    public Guid? ReturnId { get; private set; }

    /// <summary>The karigar metal issue or return that published the event (C7a).</summary>
    public Guid? MetalDocumentId { get; private set; }

    /// <summary>The job-work receipt that published the event (C7a).</summary>
    public Guid? JobReceiptId { get; private set; }

    /// <summary>The fine-gold settlement that published the event (C7b).</summary>
    public Guid? SettlementId { get; private set; }

    public string EventCode { get; private set; } = string.Empty;

    public string Status { get; private set; } = BillAccountingStatuses.Pending;

    public Guid? JournalId { get; private set; }

    public string? JournalNumber { get; private set; }

    public string? ReasonCode { get; private set; }

    public string? Message { get; private set; }

    public DateTimeOffset PublishedAt { get; private set; }

    public DateTimeOffset? AnsweredAt { get; private set; }

    public static PurchaseAccountingEvent Published(Guid eventId, PurchaseBill bill, DateTimeOffset at)
    {
        ArgumentNullException.ThrowIfNull(bill);
        return new PurchaseAccountingEvent { EventId = eventId, OrganizationId = bill.OrganizationId, BillId = bill.Id, EventCode = BillEventCode, PublishedAt = at };
    }

    public static PurchaseAccountingEvent Published(Guid eventId, Payments.SupplierPayment payment, DateTimeOffset at)
    {
        ArgumentNullException.ThrowIfNull(payment);
        return new PurchaseAccountingEvent { EventId = eventId, OrganizationId = payment.OrganizationId, PaymentId = payment.Id, EventCode = PaymentEventCode, PublishedAt = at };
    }

    public static PurchaseAccountingEvent Published(Guid eventId, Returns.PurchaseReturn purchaseReturn, DateTimeOffset at)
    {
        ArgumentNullException.ThrowIfNull(purchaseReturn);
        return new PurchaseAccountingEvent
        {
            EventId = eventId, OrganizationId = purchaseReturn.OrganizationId, ReturnId = purchaseReturn.Id, EventCode = ReturnEventCode, PublishedAt = at,
        };
    }

    public static PurchaseAccountingEvent Published(Guid eventId, JobWork.KarigarMetalDocument document, DateTimeOffset at)
    {
        ArgumentNullException.ThrowIfNull(document);
        return new PurchaseAccountingEvent
        {
            EventId = eventId, OrganizationId = document.OrganizationId, MetalDocumentId = document.Id, EventCode = JobWorkMetalEventCode, PublishedAt = at,
        };
    }

    public static PurchaseAccountingEvent Published(Guid eventId, JobWork.JobReceipt receipt, DateTimeOffset at)
    {
        ArgumentNullException.ThrowIfNull(receipt);
        return new PurchaseAccountingEvent
        {
            EventId = eventId, OrganizationId = receipt.OrganizationId, JobReceiptId = receipt.Id, EventCode = JobWorkReceiptEventCode, PublishedAt = at,
        };
    }

    public static PurchaseAccountingEvent Published(Guid eventId, JobWork.MetalSettlement settlement, DateTimeOffset at)
    {
        ArgumentNullException.ThrowIfNull(settlement);
        return new PurchaseAccountingEvent
        {
            EventId = eventId, OrganizationId = settlement.OrganizationId, SettlementId = settlement.Id, EventCode = SettlementEventCode, PublishedAt = at,
        };
    }

    public void Completed(Guid journalId, string journalNumber, DateTimeOffset at)
    {
        Status = BillAccountingStatuses.Posted;
        JournalId = journalId;
        JournalNumber = journalNumber;
        ReasonCode = null;
        Message = null;
        AnsweredAt = at;
    }

    public void Failed(string reasonCode, string message, DateTimeOffset at)
    {
        if (Status == BillAccountingStatuses.Posted)
        {
            return;
        }

        Status = BillAccountingStatuses.Failed;
        ReasonCode = reasonCode.Length <= 60 ? reasonCode : reasonCode[..60];
        Message = message.Length <= PurchaseBill.MessageMaxLength ? message : message[..PurchaseBill.MessageMaxLength];
        AnsweredAt = at;
    }
}
