using Nexora.AccountingEngine.Domain.Journals;
using Nexora.BuildingBlocks.Domain;

namespace Nexora.AccountingEngine.Domain.Ledger;

/// <summary>
/// One immutable general ledger row per journal line (PostingEngine.md §1.3, table <c>gl_entries</c>). Written only by
/// the posting transaction; the runtime role cannot update or delete it and triggers refuse it for every role.
/// The branch is the line's branch, which is never null (the company id for company level).
/// </summary>
public sealed class GlEntry : IUnitScoped
{
    public const int DescriptionMaxLength = 500;

    private GlEntry()
    {
    }

    public Guid Id { get; private set; }

    public Guid JournalId { get; private set; }

    public Guid JournalLineId { get; private set; }

    public int LineNo { get; private set; }

    public string JournalNumber { get; private set; } = string.Empty;

    public string JournalType { get; private set; } = string.Empty;

    public Guid OrganizationId { get; private set; }

    public Guid OrganizationUnitId { get; private set; }

    public Guid LedgerAccountId { get; private set; }

    public Guid PeriodId { get; private set; }

    public Guid YearId { get; private set; }

    public DateOnly PostingDate { get; private set; }

    public decimal Debit { get; private set; }

    public decimal Credit { get; private set; }

    public string CurrencyCode { get; private set; } = string.Empty;

    public decimal ExchangeRate { get; private set; }

    public decimal BaseDebit { get; private set; }

    public decimal BaseCredit { get; private set; }

    public string Description { get; private set; } = string.Empty;

    public string SourceModule { get; private set; } = string.Empty;

    public string? SourceDocumentType { get; private set; }

    public string? SourceDocumentId { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public string CreatedBy { get; private set; } = string.Empty;

    /// <summary>The GL rows of a journal that is being posted (its number is already assigned).</summary>
    public static IReadOnlyList<GlEntry> For(Journal journal, string by, DateTimeOffset at)
    {
        ArgumentNullException.ThrowIfNull(journal);
        var number = journal.Number ?? throw new InvalidOperationException("A journal gets its number before its GL rows.");
        var periodId = journal.PeriodId ?? throw new InvalidOperationException("A posted journal has a period.");
        var yearId = journal.YearId ?? throw new InvalidOperationException("A posted journal has a year.");
        return journal.Lines.Select(line => new GlEntry
        {
            Id = Guid.CreateVersion7(),
            JournalId = journal.Id,
            JournalLineId = line.Id,
            LineNo = line.LineNo,
            JournalNumber = number,
            JournalType = journal.JournalType,
            OrganizationId = journal.OrganizationId,
            OrganizationUnitId = line.OrganizationUnitId,
            LedgerAccountId = line.LedgerAccountId,
            PeriodId = periodId,
            YearId = yearId,
            PostingDate = journal.JournalDate,
            Debit = line.Debit,
            Credit = line.Credit,
            CurrencyCode = journal.CurrencyCode,
            ExchangeRate = journal.ExchangeRate,
            BaseDebit = line.BaseDebit,
            BaseCredit = line.BaseCredit,
            Description = Truncate(line.Description ?? journal.Narration),
            SourceModule = journal.SourceModule,
            SourceDocumentType = journal.SourceDocumentType,
            SourceDocumentId = journal.SourceDocumentId,
            CreatedAt = at,
            CreatedBy = by,
        }).ToList();
    }

    private static string Truncate(string text) => text.Length <= DescriptionMaxLength ? text : text[..DescriptionMaxLength];
}

/// <summary>Posting actions with a stored result (table <c>posting_requests</c>).</summary>
public static class PostingActions
{
    public const string Post = "post";
    public const string Reverse = "reverse";
}

/// <summary>
/// The stored result of a post or reverse (PostingEngine.md §1.2 step 1): written in the posting transaction, so it
/// exists only when the posting committed; a repeat returns it instead of posting again. Append-only.
/// </summary>
public sealed class PostingRequest
{
    public const int KeyMaxLength = 100;

    private PostingRequest()
    {
    }

    public Guid JournalId { get; private set; }

    public string Action { get; private set; } = string.Empty;

    public string? IdempotencyKey { get; private set; }

    /// <summary>The response as JSON (number, reversal id, status).</summary>
    public string Result { get; private set; } = "{}";

    public DateTimeOffset CompletedAt { get; private set; }

    public string CompletedBy { get; private set; } = string.Empty;

    public static PostingRequest Completed(Guid journalId, string action, string? idempotencyKey, string resultJson, string by, DateTimeOffset at) => new()
    {
        JournalId = journalId,
        Action = action,
        IdempotencyKey = string.IsNullOrWhiteSpace(idempotencyKey) ? null : idempotencyKey.Trim()[..Math.Min(idempotencyKey.Trim().Length, KeyMaxLength)],
        Result = resultJson,
        CompletedAt = at,
        CompletedBy = by,
    };
}
