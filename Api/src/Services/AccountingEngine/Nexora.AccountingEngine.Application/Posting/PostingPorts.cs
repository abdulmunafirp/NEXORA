using System.Globalization;
using System.Text.RegularExpressions;
using Nexora.AccountingEngine.Domain.Ledger;

namespace Nexora.AccountingEngine.Application.Posting;

/// <summary>Error codes of posting (PostingEngine.md §1.2, §1.4).</summary>
public static class PostingErrors
{
    public const string NotApproved = "journal.not_approved";
    public const string NotReversible = "journal.not_reversible";
    public const string InitiatorCannotPost = "posting.initiator_cannot_post";
    public const string SodViolation = "posting.sod_violation";
    public const string NumberConflict = "posting.number_conflict";
    public const string ClosingNotReversible = "journal.closing_not_reversible";
}

/// <summary>Company settings used by posting, read with the caller's token at the start of the action.</summary>
/// <param name="JournalFormat"><c>numbering.journal.format</c> (General journals).</param>
/// <param name="ReversalFormat"><c>numbering.reversal.format</c>.</param>
/// <param name="ReversalDefaultDate"><c>accounts.reversal.default-date</c>: <c>original</c> or <c>today</c>.</param>
/// <param name="BlockLinesWithoutParty"><c>accounts.control-account.manual-lines</c> = Block (true) or Warn (false).</param>
/// <param name="VoucherFormat"><c>numbering.voucher.format</c> (voucher types; <c>{TYPE}</c> distinguishes them).</param>
/// <param name="AutoSuggestAllocations"><c>accounts.allocation.auto-suggest</c>: the voucher allocation panel pre-fills the oldest-first suggestion.</param>
public sealed record PostingSettings(
    string JournalFormat, string ReversalFormat, string ReversalDefaultDate, bool BlockLinesWithoutParty = true, string VoucherFormat = "{TYPE}-{FY}-{SEQ:6}", bool AutoSuggestAllocations = true);

/// <summary>Reads <see cref="PostingSettings"/> (organisation → global → default).</summary>
public interface IPostingSettings
{
    /// <exception cref="Nexora.BuildingBlocks.Application.Exceptions.DependencyUnavailableException">Settings could not be read.</exception>
    Task<PostingSettings> GetAsync(Guid organizationId, CancellationToken cancellationToken);
}

/// <summary>The stored results of post / reverse actions and the posting transaction.</summary>
public interface IPostingStore
{
    /// <summary>The stored result of a completed action, or null.</summary>
    Task<PostingRequest?> FindRequestAsync(Guid journalId, string action, CancellationToken cancellationToken);

    /// <summary>Starts the one database transaction of a posting (journal lock, number, GL, balances, outbox).</summary>
    Task<IPostingTransaction> BeginAsync(CancellationToken cancellationToken);

    /// <summary>GL rows of a journal in line order (data scope applies).</summary>
    Task<IReadOnlyList<GlEntry>> ListEntriesAsync(Guid organizationId, Guid journalId, CancellationToken cancellationToken);
}

/// <summary>
/// The posting transaction (PostingEngine.md §1.2 steps 2–10). Lock order is always journal row → sequence row.
/// Disposing without <see cref="CommitAsync"/> rolls everything back, including the sequence increment.
/// </summary>
public interface IPostingTransaction : IAsyncDisposable
{
    /// <summary>Locks the journal row (<c>FOR UPDATE</c>); false when the company has no such journal.</summary>
    Task<bool> LockJournalAsync(Guid organizationId, Guid journalId, CancellationToken cancellationToken);

    /// <summary>
    /// Locks the sequence row of (company, journal type, year), creating it with <paramref name="format"/> as the format
    /// snapshot on the first allocation; returns the value to use and the snapshot. The increment happens in
    /// <see cref="ConsumeAsync"/> within the same transaction.
    /// </summary>
    Task<(long Value, string Format)> ReserveNumberAsync(Guid organizationId, string journalType, Guid yearId, string format, CancellationToken cancellationToken);

    /// <summary>Increments the sequence after the number was used.</summary>
    Task ConsumeAsync(Guid organizationId, string journalType, Guid yearId, string number, CancellationToken cancellationToken);

    /// <summary>Adds the GL rows and upserts the balances per account, period and branch.</summary>
    Task AddEntriesAsync(IReadOnlyList<GlEntry> entries, DateOnly periodStart, DateOnly periodEnd, DateTimeOffset at, CancellationToken cancellationToken);

    void Add(PostingRequest request);

    /// <summary>Writes pending changes inside the transaction (a reversal's draft lines before it is approved).</summary>
    Task FlushAsync(CancellationToken cancellationToken);

    /// <summary>Commits after the unit of work saved the changes and the outbox (no-op when it already committed).</summary>
    Task CommitAsync(CancellationToken cancellationToken);
}

/// <summary>Result of post / reverse (also the stored idempotent answer).</summary>
public sealed record PostingResultDto(Guid JournalId, string Number, string Status, Guid? ReversalJournalId, string? ReversalNumber);

/// <summary>A GL row for the journal view.</summary>
public sealed record GlEntryDto(int LineNo, string JournalNumber, Guid LedgerAccountId, Guid OrganizationUnitId, Guid PeriodId, DateOnly PostingDate,
    decimal Debit, decimal Credit, decimal BaseDebit, decimal BaseCredit, string Description, DateTimeOffset CreatedAt, string CreatedBy, string? CreatedByName);

/// <summary>
/// Accounting numbers from a NumberingFormat (ConfigurationSettings.md §1.1, PostingEngine.md §1.2): <c>{TYPE}</c> =
/// JV / RV, <c>{FY}</c> = year code, <c>{YYYY}</c> / <c>{MM}</c> = journal date, <c>{BRANCH}</c> = header branch code,
/// <c>{SEQ:n}</c> = the sequence value zero-padded to n digits.
/// </summary>
public static partial class AccountingNumber
{
    public static string Format(string format, string journalType, string yearCode, DateOnly date, string branchCode, long sequence) =>
        TokenPattern().Replace(format, m => m.Groups[1].Value switch
        {
            "TYPE" => NumberFormats.TypeToken(journalType),
            "FY" => yearCode,
            "YYYY" => date.Year.ToString("0000", CultureInfo.InvariantCulture),
            "MM" => date.Month.ToString("00", CultureInfo.InvariantCulture),
            "BRANCH" => branchCode,
            var token when SequencePattern().Match(token) is { Success: true } seq =>
                sequence.ToString(CultureInfo.InvariantCulture).PadLeft(int.Parse(seq.Groups[1].Value, CultureInfo.InvariantCulture), '0'),
            _ => m.Value,
        });

    [GeneratedRegex(@"\{([A-Z]+(?::\d+)?)\}")]
    private static partial Regex TokenPattern();

    [GeneratedRegex(@"^SEQ:(\d+)$")]
    private static partial Regex SequencePattern();
}
