using Microsoft.EntityFrameworkCore;
using Nexora.AccountingEngine.Application.Journals;
using Nexora.AccountingEngine.Domain.Journals;

namespace Nexora.AccountingEngine.Infrastructure.Persistence;

/// <summary>Phase 3 C9 attachment counts. Public on purpose: Wolverine's generated handler code constructs it.</summary>
public sealed class AttachmentCountStore(AccountingEngineDbContext context) : IAttachmentCountStore
{
    public async Task<IReadOnlyDictionary<Guid, int>> GetAsync(IReadOnlyCollection<Guid> journalIds, CancellationToken cancellationToken) =>
        journalIds.Count == 0
            ? new Dictionary<Guid, int>()
            : await context.JournalAttachmentCounts.AsNoTracking().Where(c => journalIds.Contains(c.JournalId) && c.Count > 0).ToDictionaryAsync(c => c.JournalId, c => c.Count, cancellationToken);

    public Task<JournalAttachmentCount?> FindAsync(Guid journalId, CancellationToken cancellationToken) =>
        context.JournalAttachmentCounts.FirstOrDefaultAsync(c => c.JournalId == journalId, cancellationToken);

    public void Add(JournalAttachmentCount count) => context.JournalAttachmentCounts.Add(count);
}