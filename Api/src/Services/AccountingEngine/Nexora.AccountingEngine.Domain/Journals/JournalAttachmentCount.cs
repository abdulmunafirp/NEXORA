namespace Nexora.AccountingEngine.Domain.Journals;

/// <summary>
/// Number of active attachments of a journal (Phase 3 C9, M10; table <c>journal_attachment_counts</c>), kept from the
/// Document service's events. A table of its own, so an upload never changes the journal row (its row version stays
/// valid for a user editing the draft).
/// </summary>
public sealed class JournalAttachmentCount
{
    private JournalAttachmentCount()
    {
    }

    public JournalAttachmentCount(Guid journalId)
    {
        JournalId = journalId;
    }

    public Guid JournalId { get; private set; }

    public int Count { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public void Add(int delta, DateTimeOffset now)
    {
        Count = Math.Max(0, Count + delta);
        UpdatedAt = now;
    }
}
