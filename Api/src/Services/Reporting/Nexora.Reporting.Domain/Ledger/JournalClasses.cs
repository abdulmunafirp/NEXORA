namespace Nexora.Reporting.Domain.Ledger;

/// <summary>
/// Journal classes of the reporting store (ReportingProjections.md §1.3, FinancialReports.md §1.2). This is the **only**
/// place that decides a GL row's class, so every report treats Opening, Closing and Regular postings the same way:
/// trial balance, balance sheet and ledgers include all classes; profit and loss and cash-flow movements exclude
/// <see cref="Closing"/>; cash-flow movements also exclude <see cref="Opening"/>.
/// </summary>
public static class JournalClasses
{
    public const string Regular = "Regular";
    public const string Opening = "Opening";
    public const string Closing = "Closing";

    public static IReadOnlyList<string> All { get; } = [Regular, Opening, Closing];

    /// <summary>
    /// The class of a journal: Opening and Closing journals by type; a reversal takes the class of the journal it reverses
    /// (the re-open of a year reverses the Closing journal, which must undo it in the same class); everything else is Regular.
    /// </summary>
    /// <param name="journalType">Engine journal type.</param>
    /// <param name="reversalOfJournalType">For a reversal: the reversed journal's type.</param>
    public static string Of(string journalType, string? reversalOfJournalType) => journalType switch
    {
        "Opening" => Opening,
        "Closing" => Closing,
        "Reversal" => reversalOfJournalType switch
        {
            "Opening" => Opening,
            "Closing" => Closing,
            _ => Regular,
        },
        _ => Regular,
    };
}
