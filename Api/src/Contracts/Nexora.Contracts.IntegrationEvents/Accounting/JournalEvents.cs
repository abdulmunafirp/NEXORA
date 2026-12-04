namespace Nexora.Contracts.IntegrationEvents.Accounting;

/// <summary>Published by the Accounting Engine when a journal is submitted for approval (JournalManagement.md §1.5).</summary>
/// <param name="JournalId">The journal.</param>
/// <param name="SubmissionId">This submission (approval answers refer to it).</param>
/// <param name="DraftNumber">Working reference.</param>
/// <param name="JournalDate">Accounting date.</param>
/// <param name="UnitId">Header branch (the company id for company level).</param>
/// <param name="BaseAmount">Total debit in the base currency.</param>
public sealed record JournalSubmittedV1(Guid JournalId, Guid SubmissionId, string DraftNumber, DateOnly JournalDate, Guid UnitId, decimal BaseAmount) : IntegrationEvent;

/// <summary>Published by the Accounting Engine when a draft or an approved journal is cancelled.</summary>
/// <param name="JournalId">The journal.</param>
/// <param name="FromStatus">Status before the cancellation.</param>
/// <param name="Reason">Reason (required when cancelled from Approved).</param>
public sealed record JournalCancelledV1(Guid JournalId, string FromStatus, string? Reason) : IntegrationEvent;

/// <summary>Published by the Accounting Engine when a journal is posted to the general ledger (PostingEngine.md §1.2, §1.6).</summary>
/// <param name="JournalId">The posted journal.</param>
/// <param name="Number">Accounting number (gapless per company, journal type and year).</param>
/// <param name="JournalType"><c>General</c> or <c>Reversal</c>.</param>
/// <param name="JournalDate">Posting date.</param>
/// <param name="PeriodId">Financial period.</param>
/// <param name="YearId">Financial year.</param>
/// <param name="UnitId">Header branch (the company id for company level).</param>
/// <param name="CurrencyCode">Base currency.</param>
/// <param name="BaseTotal">Total debit in the base currency.</param>
/// <param name="LedgerAccountIds">Accounts of the GL rows.</param>
/// <param name="ReversalOfJournalId">The reversed journal, for a reversal.</param>
/// <param name="SourceModule">Originating module (<c>Manual</c> in 2A).</param>
/// <param name="SourceDocumentType">Originating document type, when any.</param>
/// <param name="SourceDocumentId">Originating document, when any.</param>
public sealed record JournalPostedV1(
    Guid JournalId,
    string Number,
    string JournalType,
    DateOnly JournalDate,
    Guid PeriodId,
    Guid YearId,
    Guid UnitId,
    string CurrencyCode,
    decimal BaseTotal,
    IReadOnlyList<Guid> LedgerAccountIds,
    Guid? ReversalOfJournalId,
    string SourceModule,
    string? SourceDocumentType,
    string? SourceDocumentId) : IntegrationEvent;

/// <summary>Published by the Accounting Engine when a posted journal is reversed (PostingEngine.md §1.4).</summary>
/// <param name="JournalId">The original journal.</param>
/// <param name="Number">Its accounting number.</param>
/// <param name="ReversalJournalId">The reversal journal.</param>
/// <param name="ReversalNumber">The reversal's accounting number.</param>
/// <param name="ReversalDate">Date of the reversal.</param>
public sealed record JournalReversedV1(Guid JournalId, string Number, Guid ReversalJournalId, string ReversalNumber, DateOnly ReversalDate) : IntegrationEvent;
