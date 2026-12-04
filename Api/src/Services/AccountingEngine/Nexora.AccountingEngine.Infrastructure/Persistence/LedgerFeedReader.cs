using Microsoft.EntityFrameworkCore;
using Nexora.AccountingEngine.Application.Ledger;

namespace Nexora.AccountingEngine.Infrastructure.Persistence;

/// <summary>
/// SQL behind gRPC <c>LedgerFeed</c> (Phase3_Database_Design.md §3.2). Read-only, runtime role. Paging compares UUIDs in
/// PostgreSQL (byte order, the same order as <c>ORDER BY id</c>), which LINQ cannot express for <see cref="Guid"/>.
/// Raw queries into unmapped row types bypass the data-scope filter on purpose: the gRPC frame admits service clients only,
/// and every statement filters by the requested company.
/// </summary>
/// <remarks>
/// Column aliases are the snake_case form of the row types' property names: the context's naming convention also applies
/// to the result types of <c>SqlQuery</c>. Public on purpose: Wolverine's generated handler code cannot reference internal types.
/// </remarks>
public sealed class LedgerFeedReader(AccountingEngineDbContext context) : ILedgerFeedReader
{
    public async Task<IReadOnlyList<FeedEntryRow>> GetEntriesAsync(Guid organizationId, Guid? afterId, int limit, CancellationToken cancellationToken) =>
        await context.Database.SqlQuery<FeedEntryRow>($"""
            SELECT e.id AS gl_entry_id, e.journal_id, e.journal_number, e.journal_type,
                   o.journal_type AS reversal_of_journal_type, j.reversal_of_journal_id,
                   e.posting_date, e.period_id, e.year_id,
                   j.organization_unit_id AS header_unit_id, e.organization_unit_id AS unit_id, e.ledger_account_id,
                   e.line_no, l.party_id, l.document_ref, e.description,
                   e.base_debit, e.base_credit, e.source_module, e.source_document_type, e.source_document_id,
                   COALESCE(j.posted_at, e.created_at) AS posted_at, j.posted_by_user_id,
                   j.narration, j.voucher_mode, ba.ledger_account_id AS bank_account_id, cb.ledger_account_id AS counter_bank_account_id, j.instrument_no, j.instrument_date, j.payee, j.party_id AS header_party_id
            FROM engine.gl_entries e
            JOIN engine.journals j ON j.id = e.journal_id
            JOIN engine.journal_lines l ON l.id = e.journal_line_id
            LEFT JOIN engine.journals o ON o.id = j.reversal_of_journal_id
            LEFT JOIN engine.bank_accounts ba ON ba.id = j.bank_account_id
            LEFT JOIN engine.bank_accounts cb ON cb.id = j.counter_bank_account_id
            WHERE e.organization_id = {organizationId} AND ({afterId}::uuid IS NULL OR e.id > {afterId}::uuid)
            ORDER BY e.id
            LIMIT {limit}
            """).ToListAsync(cancellationToken);

    /// <summary>Primary-key lookup (<c>gl_entries.id = ANY(@ids)</c>) restricted to the company; same columns as <see cref="GetEntriesAsync"/>.</summary>
    public async Task<IReadOnlyList<FeedEntryRow>> GetEntriesByIdsAsync(Guid organizationId, IReadOnlyCollection<Guid> glEntryIds, CancellationToken cancellationToken)
    {
        var ids = glEntryIds.Distinct().ToArray();
        if (ids.Length == 0)
        {
            return [];
        }

        return await context.Database.SqlQuery<FeedEntryRow>($"""
            SELECT e.id AS gl_entry_id, e.journal_id, e.journal_number, e.journal_type,
                   o.journal_type AS reversal_of_journal_type, j.reversal_of_journal_id,
                   e.posting_date, e.period_id, e.year_id,
                   j.organization_unit_id AS header_unit_id, e.organization_unit_id AS unit_id, e.ledger_account_id,
                   e.line_no, l.party_id, l.document_ref, e.description,
                   e.base_debit, e.base_credit, e.source_module, e.source_document_type, e.source_document_id,
                   COALESCE(j.posted_at, e.created_at) AS posted_at, j.posted_by_user_id,
                   j.narration, j.voucher_mode, ba.ledger_account_id AS bank_account_id, cb.ledger_account_id AS counter_bank_account_id, j.instrument_no, j.instrument_date, j.payee, j.party_id AS header_party_id
            FROM engine.gl_entries e
            JOIN engine.journals j ON j.id = e.journal_id
            JOIN engine.journal_lines l ON l.id = e.journal_line_id
            LEFT JOIN engine.journals o ON o.id = j.reversal_of_journal_id
            LEFT JOIN engine.bank_accounts ba ON ba.id = j.bank_account_id
            LEFT JOIN engine.bank_accounts cb ON cb.id = j.counter_bank_account_id
            WHERE e.organization_id = {organizationId} AND e.id = ANY({ids}::uuid[])
            ORDER BY e.id
            """).ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<FeedOpenItemRow>> GetOpenItemsAsync(Guid organizationId, Guid? afterId, int limit, CancellationToken cancellationToken) =>
        await context.Database.SqlQuery<FeedOpenItemRow>($"""
            SELECT i.id, i.organization_unit_id AS unit_id, i.party_id, i.ledger_account_id,
                   i.journal_id, i.journal_number, i.kind, i.side,
                   i.document_ref, i.document_date, i.due_date,
                   i.original_amount, i.open_amount, i.status, i.change_version AS version
            FROM engine.open_items i
            WHERE i.organization_id = {organizationId} AND ({afterId}::uuid IS NULL OR i.id > {afterId}::uuid)
            ORDER BY i.id
            LIMIT {limit}
            """).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<FeedPartyRow>> GetPartiesAsync(Guid organizationId, CancellationToken cancellationToken) =>
        await context.Parties.AsNoTracking()
            .Where(p => p.OrganizationId == organizationId)
            .OrderBy(p => p.Code)
            .Select(p => new FeedPartyRow(p.Id, p.PartyType, p.Code, p.Name, p.Category, p.Active))
            .ToListAsync(cancellationToken);

    /// <summary>Index-backed count (<c>ix_gl_entries_organization_id_organization_unit_id</c> / <c>…_period_id</c>); checked with EXPLAIN in C2.</summary>
    public async Task<FeedHeadRow> GetHeadAsync(Guid organizationId, CancellationToken cancellationToken) =>
        (await context.Database.SqlQuery<FeedHeadRow>($"""
            SELECT count(*) AS entry_count, max(e.created_at) AS last_posted_at
            FROM engine.gl_entries e
            WHERE e.organization_id = {organizationId}
            """).ToListAsync(cancellationToken))[0];

    /// <summary>Phase 3 C5 (E-C5-1): allocations in id order; version 2 once reversed.</summary>
    public async Task<IReadOnlyList<FeedAllocationRow>> GetAllocationsAsync(Guid organizationId, Guid? afterId, int limit, CancellationToken cancellationToken) =>
        await context.Database.SqlQuery<FeedAllocationRow>($"""
            SELECT a.id, a.party_id, a.debit_open_item_id, a.credit_open_item_id, a.amount, a.source, a.journal_id,
                   a.created_at AS allocated_at, a.reversed_at, CASE WHEN a.reversed_at IS NULL THEN 1 ELSE 2 END AS version
            FROM engine.allocations a
            WHERE a.organization_id = {organizationId} AND ({afterId}::uuid IS NULL OR a.id > {afterId}::uuid)
            ORDER BY a.id
            LIMIT {limit}
            """).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<FeedBalanceRow>> GetBalancesAsync(Guid organizationId, IReadOnlyCollection<Guid> periodIds, CancellationToken cancellationToken)
    {
        var periods = periodIds.Distinct().ToArray();
        return await context.Database.SqlQuery<FeedBalanceRow>($"""
            SELECT b.ledger_account_id, b.organization_unit_id AS unit_id, b.period_id, b.debit_total, b.credit_total
            FROM engine.account_balances b
            WHERE b.organization_id = {organizationId} AND (cardinality({periods}::uuid[]) = 0 OR b.period_id = ANY({periods}::uuid[]))
            ORDER BY b.period_id, b.ledger_account_id, b.organization_unit_id
            """).ToListAsync(cancellationToken);
    }
}
