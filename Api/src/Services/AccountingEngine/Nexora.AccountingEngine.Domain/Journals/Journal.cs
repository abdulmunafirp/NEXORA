using Nexora.BuildingBlocks.Domain;

namespace Nexora.AccountingEngine.Domain.Journals;

/// <summary>Journal statuses (JournalManagement.md §1.2, BaseWorkflow §5.7).</summary>
public static class JournalStatuses
{
    public const string Draft = "Draft";
    public const string Submitted = "Submitted";
    public const string UnderApproval = "UnderApproval";
    public const string Approved = "Approved";
    public const string Rejected = "Rejected";
    public const string Cancelled = "Cancelled";
    public const string Posted = "Posted";
    public const string Reversed = "Reversed";

    /// <summary>Waiting for approval or posting: these keep a period from closing (FinancialPeriods.md §1.3).</summary>
    public static IReadOnlyList<string> Pending { get; } = [Submitted, UnderApproval, Approved];
}

/// <summary>Journal types (Phase2B_Overview.md §4.1): vouchers are typed journals sharing one lifecycle.</summary>
public static class JournalTypes
{
    public const string General = "General";
    public const string Reversal = "Reversal";
    public const string Receipt = "Receipt";
    public const string Payment = "Payment";
    public const string Contra = "Contra";
    public const string Opening = "Opening";
    public const string Closing = "Closing";
    public const string Auto = "Auto";
}

/// <summary>One line as entered.</summary>
/// <param name="LedgerAccountId">Account (Accounting Configuration id).</param>
/// <param name="OrganizationUnitId">Branch of the line; null = the header's branch.</param>
/// <param name="Debit">Debit amount (0 when the line is a credit).</param>
/// <param name="Credit">Credit amount (0 when the line is a debit).</param>
/// <param name="Description">Line text.</param>
/// <param name="PartyId">Party of a line on a Receivable / Payable control account (ReceivablesPayables.md §1.2).</param>
/// <param name="DocumentRef">Invoice / document number of the open item.</param>
/// <param name="DocumentDate">Document date (defaults to the journal date at posting).</param>
/// <param name="DueDate">Due date (defaults to document date + the party's credit days at posting).</param>
/// <param name="IsGenerated">Line created by the Engine (voucher bank line, opening difference); not editable.</param>
public sealed record JournalLineInput(
    Guid LedgerAccountId,
    Guid? OrganizationUnitId,
    decimal Debit,
    decimal Credit,
    string? Description,
    Guid? PartyId = null,
    string? DocumentRef = null,
    DateOnly? DocumentDate = null,
    DateOnly? DueDate = null,
    bool IsGenerated = false);

/// <summary>The voucher header of a Receipt / Payment / Contra journal (VoucherManagement.md §1.1).</summary>
/// <param name="VoucherType"><c>Receipt</c>, <c>Payment</c> or <c>Contra</c>.</param>
/// <param name="VoucherMode"><c>Bank</c> or <c>Cash</c> (the header bank account's kind).</param>
/// <param name="BankAccountId">Header bank / cash account (Contra: the account money leaves).</param>
/// <param name="CounterBankAccountId">Contra: the account money goes to.</param>
/// <param name="PartyId">Received from / paid to (party), when any.</param>
/// <param name="Payee">Free-text payer / payee when there is no party.</param>
/// <param name="InstrumentNo">Cheque / transfer reference.</param>
/// <param name="InstrumentDate">Instrument date.</param>
public sealed record VoucherHeader(
    string VoucherType,
    string VoucherMode,
    Guid BankAccountId,
    Guid? CounterBankAccountId,
    Guid? PartyId,
    string? Payee,
    string? InstrumentNo,
    DateOnly? InstrumentDate);

/// <summary>The editable content of a draft.</summary>
/// <param name="JournalDate">Accounting date.</param>
/// <param name="OrganizationUnitId">Header branch, already resolved (the company id for company level).</param>
/// <param name="Narration">Description of the journal.</param>
/// <param name="Lines">Lines in entry order.</param>
public sealed record JournalDraft(DateOnly JournalDate, Guid OrganizationUnitId, string Narration, IReadOnlyList<JournalLineInput> Lines);

/// <summary>
/// A journal (JournalManagement.md §1.4). Edited only as a draft; the accounting number is assigned at posting (D11).
/// Company-level journals carry the company id as branch, so the Phase 1 data-scope filters apply unchanged.
/// </summary>
public sealed class Journal : AuditableAggregateRoot<Guid>, IUnitScoped, IOwnedRecord
{
    public const int NarrationMaxLength = 500;
    public const int ReasonMaxLength = 500;

    private readonly List<JournalLine> lines = [];

    private Journal()
    {
    }

    public Guid OrganizationId { get; private set; }

    public Guid OrganizationUnitId { get; private set; }

    public string JournalType { get; private set; } = JournalTypes.General;

    public string Status { get; private set; } = JournalStatuses.Draft;

    public string DraftNumber { get; private set; } = string.Empty;

    public string? Number { get; private set; }

    public DateOnly JournalDate { get; private set; }

    public Guid? PeriodId { get; private set; }

    public Guid? YearId { get; private set; }

    public string Narration { get; private set; } = string.Empty;

    public string CurrencyCode { get; private set; } = string.Empty;

    public decimal ExchangeRate { get; private set; } = 1m;

    public decimal TotalDebit { get; private set; }

    public decimal TotalCredit { get; private set; }

    public decimal BaseTotalDebit { get; private set; }

    public decimal BaseTotalCredit { get; private set; }

    public bool HasControlAccountWarning { get; private set; }

    public string SourceModule { get; private set; } = "Manual";

    public string? SourceDocumentType { get; private set; }

    public string? SourceDocumentId { get; private set; }

    public Guid? SourceEventId { get; private set; }

    public Guid? CopiedFromJournalId { get; private set; }

    public Guid? ReversalOfJournalId { get; private set; }

    public Guid? ReversedByJournalId { get; private set; }

    public Guid? SubmissionId { get; private set; }

    public Guid? ApprovalInstanceId { get; private set; }

    public string? SubmittedBy { get; private set; }

    public Guid? SubmittedByUserId { get; private set; }

    public DateTimeOffset? SubmittedAt { get; private set; }

    public DateTimeOffset? ApprovedAt { get; private set; }

    public List<Guid> ApprovedByUserIds { get; private set; } = [];

    public bool IndependentApprovalRequired { get; private set; }

    public string? PostedBy { get; private set; }

    public Guid? PostedByUserId { get; private set; }

    public DateTimeOffset? PostedAt { get; private set; }

    public string? CancelReason { get; private set; }

    public string? RejectionComment { get; private set; }

    public string? VoucherMode { get; private set; }

    public Guid? BankAccountId { get; private set; }

    public Guid? CounterBankAccountId { get; private set; }

    public Guid? PartyId { get; private set; }

    public string? Payee { get; private set; }

    public string? InstrumentNo { get; private set; }

    public DateOnly? InstrumentDate { get; private set; }

    public uint RowVersion { get; private set; }

    /// <summary>Voucher types (Phase2B_Overview.md §4.1).</summary>
    public static IReadOnlyList<string> VoucherTypes { get; } = [JournalTypes.Receipt, JournalTypes.Payment, JournalTypes.Contra];

    public bool IsVoucher => VoucherTypes.Contains(JournalType);

    public IReadOnlyList<JournalLine> Lines => lines;

    public bool IsDraft => Status == JournalStatuses.Draft;

    public bool IsBalanced => TotalDebit == TotalCredit && BaseTotalDebit == BaseTotalCredit && BaseTotalDebit > 0;

    public static Journal Create(Guid organizationId, string draftNumber, string currencyCode, JournalDraft draft)
    {
        var journal = new Journal { Id = Guid.CreateVersion7(), OrganizationId = organizationId, DraftNumber = draftNumber, CurrencyCode = currencyCode };
        journal.Apply(draft);
        return journal;
    }

    /// <summary>The company's opening journal (OpeningBalances.md §1.2): type Opening, dated on the first day of the first financial year.</summary>
    public static Journal CreateOpening(Guid organizationId, string draftNumber, string currencyCode, JournalDraft draft)
    {
        var journal = Create(organizationId, draftNumber, currencyCode, draft);
        journal.JournalType = JournalTypes.Opening;
        return journal;
    }

    /// <summary>A new Receipt / Payment / Contra draft; the lines already contain the generated bank line(s).</summary>
    public static Journal CreateVoucher(Guid organizationId, string draftNumber, string currencyCode, VoucherHeader header, JournalDraft draft)
    {
        var journal = Create(organizationId, draftNumber, currencyCode, draft);
        journal.ApplyHeader(header);
        return journal;
    }

    /// <summary>Replaces header and lines of a voucher draft; the voucher type cannot change.</summary>
    public void ReplaceVoucher(VoucherHeader header, JournalDraft draft)
    {
        ArgumentNullException.ThrowIfNull(header);
        EnsureStatus(JournalStatuses.Draft);
        if (header.VoucherType != JournalType)
        {
            throw new DomainException("voucher.type_locked", $"This voucher is a {JournalType}; its type cannot change.");
        }

        Apply(draft);
        ApplyHeader(header);
    }

    /// <summary>The voucher header, or null for other journal types.</summary>
    public VoucherHeader? Header => IsVoucher
        ? new VoucherHeader(JournalType, VoucherMode ?? string.Empty, BankAccountId!.Value, CounterBankAccountId, PartyId, Payee, InstrumentNo, InstrumentDate)
        : null;

    /// <summary>A new draft with the same branch, narration, lines and voucher header (JournalManagement.md §1.2 Copy).</summary>
    public static Journal CopyFrom(Journal source, string draftNumber, DateOnly journalDate)
    {
        ArgumentNullException.ThrowIfNull(source);
        var draft = new JournalDraft(journalDate, source.OrganizationUnitId, source.Narration, source.lines.Select(l => l.ToInput()).ToList());
        var copy = source.Header is { } header
            ? CreateVoucher(source.OrganizationId, draftNumber, source.CurrencyCode, header, draft)
            : Create(source.OrganizationId, draftNumber, source.CurrencyCode, draft);
        copy.CopiedFromJournalId = source.Id;
        return copy;
    }

    /// <summary>Replaces date, branch, narration and every line of a draft.</summary>
    public void ReplaceDraft(JournalDraft draft)
    {
        EnsureStatus(JournalStatuses.Draft);
        Apply(draft);
    }

    /// <summary>Draft → Submitted with the period of the date and a new submission id (JournalManagement.md §1.2).</summary>
    public JournalStatusChange Submit(Guid periodId, Guid yearId, bool controlAccountUsed, string by, Guid? userId, DateTimeOffset at)
    {
        EnsureStatus(JournalStatuses.Draft);
        PeriodId = periodId;
        YearId = yearId;
        HasControlAccountWarning = controlAccountUsed;
        SubmissionId = Guid.CreateVersion7();
        SubmittedBy = by;
        SubmittedByUserId = userId;
        SubmittedAt = at;
        return Move(JournalStatuses.Submitted, null, at, by);
    }

    /// <summary>Submitted / under approval → Approved (all levels approved, or no rule applies).</summary>
    public JournalStatusChange Approve(Guid? instanceId, IReadOnlyList<Guid> approvers, bool independentApprovalRequired, string by, DateTimeOffset at)
    {
        EnsureStatus(JournalStatuses.Submitted, JournalStatuses.UnderApproval);
        ApprovalInstanceId = instanceId ?? ApprovalInstanceId;
        ApprovedAt = at;
        ApprovedByUserIds = [.. approvers];
        IndependentApprovalRequired = independentApprovalRequired;
        return Move(JournalStatuses.Approved, null, at, by);
    }

    /// <summary>Approved → Posted with the accounting number (PostingEngine.md §1.2 step 9).</summary>
    public JournalStatusChange Post(string number, string by, Guid? userId, DateTimeOffset at)
    {
        EnsureStatus(JournalStatuses.Approved);
        Number = number;
        PostedBy = by;
        PostedByUserId = userId;
        PostedAt = at;
        return Move(JournalStatuses.Posted, null, at, by);
    }

    /// <summary>Posted → Reversed, linked to its reversal (only these fields may change on a posted journal).</summary>
    public JournalStatusChange MarkReversed(Guid reversalJournalId, string reversalNumber, string by, DateTimeOffset at)
    {
        EnsureStatus(JournalStatuses.Posted);
        ReversedByJournalId = reversalJournalId;
        return Move(JournalStatuses.Reversed, $"Reversed by {reversalNumber}.", at, by);
    }

    /// <summary>Whether this journal can be reversed: posted, not reversed yet and not itself a reversal.</summary>
    public bool IsReversible => Status == JournalStatuses.Posted && ReversedByJournalId is null && JournalType != JournalTypes.Reversal;

    /// <summary>
    /// The reversal of a posted journal (PostingEngine.md §1.4 step 4): type Reversal, same accounts and branches with debit
    /// and credit swapped, linked to the original. It starts as a draft (lines may only be written to drafts) and is
    /// approved by <see cref="ApproveReversal"/> before posting.
    /// </summary>
    public static Journal CreateReversal(Journal original, string draftNumber, DateOnly date, string narration)
    {
        ArgumentNullException.ThrowIfNull(original);
        var lines = original.lines.Select(l => l.ToInput() with { Debit = l.Credit, Credit = l.Debit, IsGenerated = false }).ToList();
        var reversal = Create(original.OrganizationId, draftNumber, original.CurrencyCode, new JournalDraft(date, original.OrganizationUnitId, narration, lines));
        reversal.JournalType = JournalTypes.Reversal;
        reversal.ReversalOfJournalId = original.Id;
        reversal.SourceModule = original.SourceModule;
        return reversal;
    }

    /// <summary>An automatic journal from an accounting event (AccountingEventMapping.md §1.4): type Auto, linked to its source.</summary>
    public static Journal CreateAuto(Guid organizationId, string draftNumber, string currencyCode, JournalDraft draft, string sourceModule, string sourceDocumentType, string sourceDocumentId, Guid sourceEventId)
    {
        var journal = Create(organizationId, draftNumber, currencyCode, draft);
        journal.JournalType = JournalTypes.Auto;
        journal.SourceModule = sourceModule;
        journal.SourceDocumentType = sourceDocumentType;
        journal.SourceDocumentId = sourceDocumentId;
        journal.SourceEventId = sourceEventId;
        return journal;
    }

    /// <summary>
    /// The closing journal of a year-end close (YearEndClosing.md §1.2): type Closing, linked to the close request (its id
    /// is also the source event id, so one request can never post twice).
    /// </summary>
    public static Journal CreateClosing(Guid organizationId, string draftNumber, string currencyCode, JournalDraft draft, Guid closeRequestId)
    {
        var journal = Create(organizationId, draftNumber, currencyCode, draft);
        journal.JournalType = JournalTypes.Closing;
        journal.SourceModule = "accounts";
        journal.SourceDocumentType = "YearClose";
        journal.SourceDocumentId = closeRequestId.ToString();
        journal.SourceEventId = closeRequestId;
        return journal;
    }

    /// <summary>Draft Auto or Closing journal → Approved: system postings need no approval (P2B-Q9, P2B-Q11).</summary>
    public JournalStatusChange ApproveAuto(Guid periodId, Guid yearId, string by, DateTimeOffset at)
    {
        EnsureStatus(JournalStatuses.Draft);
        if (JournalType is not (JournalTypes.Auto or JournalTypes.Closing))
        {
            throw new DomainException("journal.not_auto", "Only automatic and closing journals are approved by the system.");
        }

        PeriodId = periodId;
        YearId = yearId;
        SubmittedBy = by;
        SubmittedAt = at;
        ApprovedAt = at;
        return Move(JournalStatuses.Approved, "Approved by the accounting event (no approval for automatic postings).", at, by);
    }

    /// <summary>Draft reversal → Approved: the right to reverse is the permission, no separate approval.</summary>
    public JournalStatusChange ApproveReversal(Guid periodId, Guid yearId, string by, Guid? userId, DateTimeOffset at)
    {
        EnsureStatus(JournalStatuses.Draft);
        if (JournalType != JournalTypes.Reversal)
        {
            throw new DomainException("journal.not_reversal", "Only reversal journals are approved by the reversal itself.");
        }

        PeriodId = periodId;
        YearId = yearId;
        SubmittedBy = by;
        SubmittedByUserId = userId;
        SubmittedAt = at;
        ApprovedAt = at;
        return Move(JournalStatuses.Approved, "Approved by the reversal.", at, by);
    }

    /// <summary>Whether the journal waits for an answer of the Workflow to this submission.</summary>
    public bool AwaitsApproval(Guid submissionId) =>
        SubmissionId == submissionId && Status is JournalStatuses.Submitted or JournalStatuses.UnderApproval;

    /// <summary>Submitted → Under approval: a rule applies and its first level is waiting (<c>ApprovalStartedV1</c>).</summary>
    public JournalStatusChange StartApproval(Guid instanceId, int levelCount, string by, DateTimeOffset at)
    {
        EnsureStatus(JournalStatuses.Submitted);
        ApprovalInstanceId = instanceId;
        return Move(JournalStatuses.UnderApproval, $"Approval started ({levelCount} level{(levelCount == 1 ? string.Empty : "s")}).", at, by);
    }

    /// <summary>Submitted / under approval → Rejected (final); the comment is the approver's or the system reason.</summary>
    public JournalStatusChange Reject(Guid? instanceId, string comment, string by, DateTimeOffset at)
    {
        EnsureStatus(JournalStatuses.Submitted, JournalStatuses.UnderApproval);
        ApprovalInstanceId = instanceId ?? ApprovalInstanceId;
        var text = (comment ?? string.Empty).Trim();
        RejectionComment = text.Length <= JournalStatusChange.CommentMaxLength ? text : text[..JournalStatusChange.CommentMaxLength];
        return Move(JournalStatuses.Rejected, RejectionComment, at, by);
    }

    /// <summary>Submitted / under approval → Draft by the initiator (JournalManagement.md §1.2 Withdraw).</summary>
    public JournalStatusChange Withdraw(string by, DateTimeOffset at)
    {
        EnsureStatus(JournalStatuses.Submitted, JournalStatuses.UnderApproval);
        ApprovalInstanceId = null;
        return Move(JournalStatuses.Draft, "Withdrawn by the initiator.", at, by);
    }

    /// <summary>Draft or Approved → Cancelled (a reason is required from Approved).</summary>
    public JournalStatusChange Cancel(string? reason, string by, DateTimeOffset at)
    {
        EnsureStatus(JournalStatuses.Draft, JournalStatuses.Approved);
        CancelReason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
        return Move(JournalStatuses.Cancelled, CancelReason, at, by);
    }

    /// <summary>The first history row of a new journal.</summary>
    public JournalStatusChange Created(string by, DateTimeOffset at) => JournalStatusChange.Create(Id, null, Status, null, at, by);

    private void Apply(JournalDraft draft)
    {
        ArgumentNullException.ThrowIfNull(draft);
        JournalDate = draft.JournalDate;
        OrganizationUnitId = draft.OrganizationUnitId;
        Narration = draft.Narration.Trim();
        lines.Clear();
        lines.AddRange(draft.Lines.Select((l, i) => JournalLine.Create(Id, i + 1, l, draft.OrganizationUnitId, ExchangeRate)));
        TotalDebit = lines.Sum(l => l.Debit);
        TotalCredit = lines.Sum(l => l.Credit);
        BaseTotalDebit = lines.Sum(l => l.BaseDebit);
        BaseTotalCredit = lines.Sum(l => l.BaseCredit);
    }

    private void ApplyHeader(VoucherHeader header)
    {
        if (!VoucherTypes.Contains(header.VoucherType))
        {
            throw new DomainException("voucher.type_invalid", $"Voucher type must be one of {string.Join(", ", VoucherTypes)}.");
        }

        if ((header.VoucherType == JournalTypes.Contra) != (header.CounterBankAccountId is not null) || header.CounterBankAccountId == header.BankAccountId)
        {
            throw new DomainException("voucher.counter_bank_account_invalid", "A contra voucher moves money between two different bank / cash accounts; other vouchers have one.");
        }

        JournalType = header.VoucherType;
        VoucherMode = header.VoucherMode;
        BankAccountId = header.BankAccountId;
        CounterBankAccountId = header.CounterBankAccountId;
        PartyId = header.PartyId;
        Payee = string.IsNullOrWhiteSpace(header.Payee) ? null : header.Payee.Trim();
        InstrumentNo = string.IsNullOrWhiteSpace(header.InstrumentNo) ? null : header.InstrumentNo.Trim();
        InstrumentDate = header.InstrumentDate;
    }

    private JournalStatusChange Move(string to, string? comment, DateTimeOffset at, string by)
    {
        var change = JournalStatusChange.Create(Id, Status, to, comment, at, by);
        Status = to;
        return change;
    }

    private void EnsureStatus(params string[] allowed)
    {
        if (!allowed.Contains(Status))
        {
            throw new DomainException("journal.invalid_status", $"The journal is {Status}; this action needs status {string.Join(" or ", allowed)}.");
        }
    }
}

/// <summary>One debit or credit of a journal; the branch is resolved (line branch, else the header's).</summary>
public sealed class JournalLine
{
    public const int DescriptionMaxLength = 500;

    private JournalLine()
    {
    }

    public Guid Id { get; private set; }

    public Guid JournalId { get; private set; }

    public int LineNo { get; private set; }

    public Guid LedgerAccountId { get; private set; }

    public Guid OrganizationUnitId { get; private set; }

    public decimal Debit { get; private set; }

    public decimal Credit { get; private set; }

    public decimal BaseDebit { get; private set; }

    public decimal BaseCredit { get; private set; }

    public string? Description { get; private set; }

    public Guid? PartyId { get; private set; }

    public string? DocumentRef { get; private set; }

    public DateOnly? DocumentDate { get; private set; }

    public DateOnly? DueDate { get; private set; }

    public bool IsGenerated { get; private set; }

    internal static JournalLine Create(Guid journalId, int lineNo, JournalLineInput input, Guid headerUnitId, decimal rate) => new()
    {
        Id = Guid.CreateVersion7(),
        JournalId = journalId,
        LineNo = lineNo,
        LedgerAccountId = input.LedgerAccountId,
        OrganizationUnitId = input.OrganizationUnitId ?? headerUnitId,
        Debit = input.Debit,
        Credit = input.Credit,
        BaseDebit = Math.Round(input.Debit * rate, 4, MidpointRounding.AwayFromZero),
        BaseCredit = Math.Round(input.Credit * rate, 4, MidpointRounding.AwayFromZero),
        Description = string.IsNullOrWhiteSpace(input.Description) ? null : input.Description.Trim(),
        PartyId = input.PartyId,
        DocumentRef = string.IsNullOrWhiteSpace(input.DocumentRef) ? null : input.DocumentRef.Trim(),
        DocumentDate = input.DocumentDate,
        DueDate = input.DueDate,
        IsGenerated = input.IsGenerated,
    };

    /// <summary>The line as editable input (copy, reversal, opening finalise).</summary>
    public JournalLineInput ToInput() => new(LedgerAccountId, OrganizationUnitId, Debit, Credit, Description, PartyId, DocumentRef, DocumentDate, DueDate, IsGenerated);
}

/// <summary>An append-only record of one status change (table <c>journal_status_history</c>).</summary>
public sealed class JournalStatusChange
{
    public const int CommentMaxLength = 1000;

    private JournalStatusChange()
    {
    }

    public Guid Id { get; private set; }

    public Guid JournalId { get; private set; }

    public string? FromStatus { get; private set; }

    public string ToStatus { get; private set; } = string.Empty;

    public string? Comment { get; private set; }

    public DateTimeOffset ChangedAt { get; private set; }

    public string ChangedBy { get; private set; } = string.Empty;

    internal static JournalStatusChange Create(Guid journalId, string? from, string to, string? comment, DateTimeOffset at, string by) => new()
    {
        Id = Guid.CreateVersion7(),
        JournalId = journalId,
        FromStatus = from,
        ToStatus = to,
        Comment = comment,
        ChangedAt = at,
        ChangedBy = by,
    };
}
