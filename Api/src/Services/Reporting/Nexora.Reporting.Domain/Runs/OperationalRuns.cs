namespace Nexora.Reporting.Domain.Runs;

/// <summary>Checks of the operational reconciliation (OperationalAccountingEvents.md §3.1).</summary>
public static class OperationalChecks
{
    /// <summary>Documents ↔ journals.</summary>
    public const string Documents = "D";

    /// <summary>Stock ↔ GL.</summary>
    public const string Stock = "S";

    /// <summary>Karigar metal payable ↔ GL.</summary>
    public const string Payable = "M";

    /// <summary>Customers' old-gold metal balances ↔ GL <i>Old gold payable – customers</i> (C14b, OldGoldExchange.md OG-13).</summary>
    public const string CustomerMetal = "C";

    /// <summary>Open items ↔ control accounts.</summary>
    public const string OpenItems = "O";

    /// <summary>Stock legs Pending / Failed.</summary>
    public const string StockLegs = "K";

    /// <summary>Job-work accrual (information only, O32).</summary>
    public const string Accrual = "J";

    public static IReadOnlyList<string> All { get; } = [Documents, Stock, Payable, CustomerMetal, OpenItems, StockLegs, Accrual];
}

/// <summary>Difference kinds (Phase4_Database_Design.md §25.2); <see cref="IsInformation"/> kinds never make a run Drift (OR-R11).</summary>
public static class OperationalKinds
{
    public const string EventMissing = "EventMissing";
    public const string JournalMissing = "JournalMissing";
    public const string AnswerMissing = "AnswerMissing";
    public const string StatusMismatch = "StatusMismatch";
    public const string JournalWithoutDocument = "JournalWithoutDocument";
    public const string DuplicateJournal = "DuplicateJournal";
    public const string StockValue = "StockValue";
    public const string StockAccount = "StockAccount";
    public const string StockLocation = "StockLocation";
    public const string MetalPayable = "MetalPayable";
    public const string OpenItems = "OpenItems";
    public const string StockPending = "StockPending";
    public const string StockFailed = "StockFailed";
    public const string JobWorkAccrual = "JobWorkAccrual";
    public const string UnbilledJobWork = "UnbilledJobWork";
    public const string CustomerMetalPayable = "CustomerMetalPayable";

    /// <summary>G3-C14b: an old-gold slot (payable or stock) has no active mapping rule – check C is drift, never Matched.</summary>
    public const string CustomerMetalMapping = "CustomerMetalMapping";

    /// <summary>
    /// Old gold is not used by the company (old-gold mapping missing or incomplete, no old-gold activity in Sales, no balance on the old-gold
    /// payable accounts): information – check C is neither drift nor Matched (shown as Not applicable).
    /// </summary>
    public const string CustomerMetalNotApplicable = "CustomerMetalNotApplicable";

    public static IReadOnlyList<string> All { get; } =
    [
        EventMissing, JournalMissing, AnswerMissing, StatusMismatch, JournalWithoutDocument, DuplicateJournal, StockValue, StockAccount, StockLocation, MetalPayable,
        OpenItems, StockPending, StockFailed, JobWorkAccrual, UnbilledJobWork, CustomerMetalPayable, CustomerMetalMapping, CustomerMetalNotApplicable,
    ];

    /// <summary>Information rows: shown with the run, never counted as drift.</summary>
    public static bool IsInformation(string kind) => kind is StockAccount or StockLocation or JobWorkAccrual or UnbilledJobWork or CustomerMetalNotApplicable;
}

/// <summary>Counts and totals of a finished run (one value per check, OperationalAccountingEvents.md §3.3 step 4).</summary>
public sealed record OperationalRunSummary(
    int DocumentsChecked, int Documents, int Stock, int Payable, int OpenItems, int StockLegs, decimal? StockExpected, decimal? StockGl, decimal? PayableExpected,
    decimal? PayableGl, decimal? AccrualUnbilled, decimal? AccrualGl, int OpenExceptions, int PendingEvents, bool Truncated, int CustomerMetal = 0,
    decimal? CustomerMetalExpected = null, decimal? CustomerMetalGl = null, bool CustomerMetalApplicable = true)
{
    /// <summary>Differences of checks D, S, M, C, O and K (J and information rows excluded, OR-R11).</summary>
    public int DriftCount => Documents + Stock + Payable + CustomerMetal + OpenItems + StockLegs;
}

/// <summary>
/// One operational reconciliation of a company (OperationalAccountingEvents.md §3; Phase4_Database_Design.md §25.1): Running →
/// Matched / Drift / Failed; at most one Running run per company (<c>ux_operational_reconciliation_runs_running</c>). Reporting
/// reads only – a run never repairs anything (OR-R9).
/// </summary>
public sealed class OperationalReconciliationRun
{
    public const int FailureReasonMaxLength = 500;
    public const int RequestedByMaxLength = 100;

    private OperationalReconciliationRun()
    {
    }

    public Guid Id { get; private set; }
    public Guid OrganizationId { get; private set; }
    public string Trigger { get; private set; } = ReconciliationTriggers.Manual;
    public string Outcome { get; private set; } = ReconciliationOutcomes.Running;
    public DateOnly WindowFrom { get; private set; }
    public DateOnly WindowTo { get; private set; }
    public int DocumentsChecked { get; private set; }
    public int DifferencesDocuments { get; private set; }
    public int DifferencesStock { get; private set; }
    public int DifferencesPayable { get; private set; }
    public int DifferencesOpenItems { get; private set; }
    public int DifferencesStockLegs { get; private set; }
    public int DifferencesCustomerMetal { get; private set; }
    public decimal? StockExpected { get; private set; }
    public decimal? StockGl { get; private set; }
    public decimal? PayableExpected { get; private set; }
    public decimal? PayableGl { get; private set; }
    public decimal? AccrualUnbilled { get; private set; }
    public decimal? AccrualGl { get; private set; }
    public decimal? CustomerMetalExpected { get; private set; }
    public decimal? CustomerMetalGl { get; private set; }

    /// <summary>False when check C was not applicable (old gold not used by the company): neither drift nor Matched.</summary>
    public bool CustomerMetalApplicable { get; private set; } = true;
    public int OpenExceptions { get; private set; }
    public int PendingEvents { get; private set; }
    public bool Truncated { get; private set; }
    public string? FailureReason { get; private set; }

    /// <summary>The requesting user's id (manual runs); the screen shows the user's display name.</summary>
    public string? RequestedBy { get; private set; }
    public DateTimeOffset StartedAt { get; private set; }

    /// <summary>Set when the run worker takes the run, so a run is executed exactly once (as the Phase 3 runs).</summary>
    public DateTimeOffset? ClaimedAt { get; private set; }
    public DateTimeOffset? FinishedAt { get; private set; }

    public static OperationalReconciliationRun Start(Guid organizationId, string trigger, DateOnly from, DateOnly to, string? requestedBy, DateTimeOffset at) => new()
    {
        Id = Guid.CreateVersion7(),
        OrganizationId = organizationId,
        Trigger = trigger,
        Outcome = ReconciliationOutcomes.Running,
        WindowFrom = from,
        WindowTo = to,
        RequestedBy = requestedBy is { Length: > RequestedByMaxLength } ? requestedBy[..RequestedByMaxLength] : requestedBy,
        StartedAt = at,
    };

    public void Finish(OperationalRunSummary summary, DateTimeOffset at)
    {
        ArgumentNullException.ThrowIfNull(summary);
        DocumentsChecked = summary.DocumentsChecked;
        DifferencesDocuments = summary.Documents;
        DifferencesStock = summary.Stock;
        DifferencesPayable = summary.Payable;
        DifferencesOpenItems = summary.OpenItems;
        DifferencesStockLegs = summary.StockLegs;
        DifferencesCustomerMetal = summary.CustomerMetal;
        CustomerMetalExpected = summary.CustomerMetalExpected;
        CustomerMetalGl = summary.CustomerMetalGl;
        CustomerMetalApplicable = summary.CustomerMetalApplicable;
        StockExpected = summary.StockExpected;
        StockGl = summary.StockGl;
        PayableExpected = summary.PayableExpected;
        PayableGl = summary.PayableGl;
        AccrualUnbilled = summary.AccrualUnbilled;
        AccrualGl = summary.AccrualGl;
        OpenExceptions = summary.OpenExceptions;
        PendingEvents = summary.PendingEvents;
        Truncated = summary.Truncated;
        Outcome = summary.DriftCount == 0 ? ReconciliationOutcomes.Matched : ReconciliationOutcomes.Drift;
        FinishedAt = at;
    }

    /// <summary>A source could not answer or the configuration cannot be read: no differences, no drift claimed (OR-R5).</summary>
    public void Fail(string reason, DateTimeOffset at)
    {
        Outcome = ReconciliationOutcomes.Failed;
        FailureReason = reason.Length <= FailureReasonMaxLength ? reason : reason[..FailureReasonMaxLength];
        FinishedAt = at;
    }
}

/// <summary>Values of one difference before it is numbered (the runner keeps the ones present in both passes).</summary>
public sealed record OperationalDifferenceValues(
    string CheckCode, string Kind, string Message, string? SourceModule = null, string? DocumentType = null, string? DocumentId = null, string? DocumentNumber = null,
    Guid? SourceEventId = null, Guid? JournalId = null, string? JournalNumber = null, Guid? LedgerAccountId = null, string? AccountCode = null, decimal? Expected = null,
    decimal? Actual = null, decimal? Difference = null);

/// <summary>One difference or information row of a run (Phase4_Database_Design.md §25.2).</summary>
public sealed class OperationalReconciliationDifference
{
    public const int ModuleMaxLength = 30;
    public const int DocumentIdMaxLength = 100;
    public const int NumberMaxLength = 40;
    public const int AccountCodeMaxLength = 20;
    public const int MessageMaxLength = 500;

    private OperationalReconciliationDifference()
    {
    }

    public Guid RunId { get; private set; }
    public int Seq { get; private set; }
    public string CheckCode { get; private set; } = OperationalChecks.Documents;
    public string Kind { get; private set; } = OperationalKinds.EventMissing;
    public string? SourceModule { get; private set; }
    public string? DocumentType { get; private set; }
    public string? DocumentId { get; private set; }
    public string? DocumentNumber { get; private set; }
    public Guid? SourceEventId { get; private set; }
    public Guid? JournalId { get; private set; }
    public string? JournalNumber { get; private set; }
    public Guid? LedgerAccountId { get; private set; }
    public string? AccountCode { get; private set; }
    public decimal? Expected { get; private set; }
    public decimal? Actual { get; private set; }
    public decimal? Difference { get; private set; }
    public string Message { get; private set; } = string.Empty;

    public static OperationalReconciliationDifference Create(Guid runId, int seq, OperationalDifferenceValues v)
    {
        ArgumentNullException.ThrowIfNull(v);
        return new OperationalReconciliationDifference
        {
            RunId = runId, Seq = seq, CheckCode = v.CheckCode, Kind = v.Kind, SourceModule = Cut(v.SourceModule, ModuleMaxLength), DocumentType = Cut(v.DocumentType, ModuleMaxLength),
            DocumentId = Cut(v.DocumentId, DocumentIdMaxLength), DocumentNumber = Cut(v.DocumentNumber, NumberMaxLength), SourceEventId = v.SourceEventId, JournalId = v.JournalId,
            JournalNumber = Cut(v.JournalNumber, NumberMaxLength), LedgerAccountId = v.LedgerAccountId, AccountCode = Cut(v.AccountCode, AccountCodeMaxLength),
            Expected = v.Expected, Actual = v.Actual, Difference = v.Difference, Message = Cut(v.Message, MessageMaxLength) ?? string.Empty,
        };
    }

    private static string? Cut(string? value, int max) => value is { } s && s.Length > max ? s[..max] : value;
}
