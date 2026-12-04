using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using NpgsqlTypes;
using Nexora.Reporting.Application.Ledger;

namespace Nexora.Reporting.Infrastructure.Persistence;

/// <summary>
/// Set-based SQL of the ledger consumers (C2 plan §2, Phase3_Database_Design.md §2.2). Plain ADO.NET commands on the EF
/// connection inside the EF transaction: EF may wrap <c>SqlQuery</c> text in a sub-query, and PostgreSQL allows
/// data-modifying CTEs only at the top level.
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class LedgerProjectionWriter(ReportingDbContext context) : ILedgerProjectionWriter
{
    public async Task<ILedgerWriteScope> BeginAsync(Guid organizationId, CancellationToken cancellationToken)
    {
        var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            await CompanyLocks.SharedAsync(context, organizationId, cancellationToken);
            return new Scope(context, transaction);
        }
        catch
        {
            await transaction.DisposeAsync();
            throw;
        }
    }

    private sealed class Scope(ReportingDbContext context, IDbContextTransaction transaction) : ILedgerWriteScope
    {
        // ON CONFLICT DO NOTHING + RETURNING: only rows really inserted reach the balances and counters (idempotent).
        // Balance keys are grouped (one upsert per key) and ordered, so parallel consumers lock rows in the same order.
        private const string InsertLinesSql = $"""
            WITH input AS ({LedgerSql.LineInput}
            ), ins AS (
              INSERT INTO reporting.ledger_lines (organization_id, {LedgerSql.LineColumns})
              SELECT @org, {LedgerSql.LineColumns} FROM input
              ON CONFLICT (gl_entry_id) DO NOTHING
              RETURNING organization_unit_id, ledger_account_id, period_id, year_id, journal_class, debit, credit, posted_at
            ), bal AS (
              INSERT INTO reporting.period_balances AS b (organization_id, ledger_account_id, period_id, organization_unit_id, journal_class, year_id, debit_total, credit_total)
              SELECT @org, ledger_account_id, period_id, organization_unit_id, journal_class, year_id, sum(debit), sum(credit)
              FROM ins
              GROUP BY ledger_account_id, period_id, organization_unit_id, journal_class, year_id
              ORDER BY ledger_account_id, period_id, organization_unit_id, journal_class
              ON CONFLICT (organization_id, ledger_account_id, period_id, organization_unit_id, journal_class)
              DO UPDATE SET debit_total = b.debit_total + EXCLUDED.debit_total, credit_total = b.credit_total + EXCLUDED.credit_total
              RETURNING 1
            ), cnt AS (
              UPDATE reporting.reporting_companies c
              SET ledger_line_count = c.ledger_line_count + (SELECT count(*) FROM ins),
                  last_posted_at = GREATEST(c.last_posted_at, (SELECT max(posted_at) FROM ins)),
                  last_event_at = GREATEST(c.last_event_at, @occurred)
              WHERE c.organization_id = @org
              RETURNING 1
            )
            SELECT (SELECT count(*) FROM ins)::int
            """;

        // Newest version wins: an equal or older version (duplicate, late retry, replay) changes nothing.
        private const string UpsertOpenItemSql = """
            INSERT INTO reporting.open_items AS i (id, organization_id, organization_unit_id, party_id, ledger_account_id, journal_id, journal_number, kind, side,
                   document_ref, document_date, due_date, original_amount, open_amount, status, version)
            VALUES (@id, @org, @unit, @party, @account, @journal, @jnum, @kind, @side, @docref, @docdate, @duedate, @original, @open, @status, @version)
            ON CONFLICT (id) DO UPDATE SET organization_unit_id = EXCLUDED.organization_unit_id, party_id = EXCLUDED.party_id, ledger_account_id = EXCLUDED.ledger_account_id,
                   journal_id = EXCLUDED.journal_id, journal_number = EXCLUDED.journal_number, kind = EXCLUDED.kind, side = EXCLUDED.side, document_ref = EXCLUDED.document_ref,
                   document_date = EXCLUDED.document_date, due_date = EXCLUDED.due_date, original_amount = EXCLUDED.original_amount, open_amount = EXCLUDED.open_amount,
                   status = EXCLUDED.status, version = EXCLUDED.version
            WHERE i.version < EXCLUDED.version
            """;

        public async Task<int> InsertLinesAsync(Guid organizationId, IReadOnlyList<LedgerRow> rows, DateTimeOffset occurredAt, CancellationToken cancellationToken)
        {
            if (rows.Count == 0)
            {
                return 0;
            }

            await using var command = LedgerSql.Command(context, InsertLinesSql, transaction);
            LedgerSql.Add(command, "org", NpgsqlDbType.Uuid, organizationId);
            LedgerSql.Add(command, "occurred", NpgsqlDbType.TimestampTz, occurredAt.ToUniversalTime());
            LedgerSql.AddLineArrays(command, rows);
            return Convert.ToInt32(await command.ExecuteScalarAsync(cancellationToken), System.Globalization.CultureInfo.InvariantCulture);
        }

        // C5: newest version wins, as for open items (1 created, 2 reversed).
        private const string UpsertAllocationSql = """
            INSERT INTO reporting.allocations AS a (id, organization_id, party_id, debit_open_item_id, credit_open_item_id, amount, source, journal_id, allocated_on, reversed_on, version)
            VALUES (@id, @org, @party, @debit, @credit, @amount, @source, @journal, @allocated, @reversed, @version)
            ON CONFLICT (id) DO UPDATE SET party_id = EXCLUDED.party_id, debit_open_item_id = EXCLUDED.debit_open_item_id, credit_open_item_id = EXCLUDED.credit_open_item_id,
                   amount = EXCLUDED.amount, source = EXCLUDED.source, journal_id = EXCLUDED.journal_id, allocated_on = EXCLUDED.allocated_on,
                   reversed_on = EXCLUDED.reversed_on, version = EXCLUDED.version
            WHERE a.version < EXCLUDED.version
            """;

        public async Task<bool> UpsertAllocationAsync(Guid organizationId, AllocationRow row, CancellationToken cancellationToken)
        {
            await using var command = LedgerSql.Command(context, UpsertAllocationSql, transaction);
            LedgerSql.Add(command, "id", NpgsqlDbType.Uuid, row.Id);
            LedgerSql.Add(command, "org", NpgsqlDbType.Uuid, organizationId);
            LedgerSql.Add(command, "party", NpgsqlDbType.Uuid, row.PartyId);
            LedgerSql.Add(command, "debit", NpgsqlDbType.Uuid, row.DebitOpenItemId);
            LedgerSql.Add(command, "credit", NpgsqlDbType.Uuid, row.CreditOpenItemId);
            LedgerSql.Add(command, "amount", NpgsqlDbType.Numeric, row.Amount);
            LedgerSql.Add(command, "source", NpgsqlDbType.Text, row.Source);
            LedgerSql.Add(command, "journal", NpgsqlDbType.Uuid, row.JournalId);
            LedgerSql.Add(command, "allocated", NpgsqlDbType.Date, row.AllocatedOn);
            LedgerSql.Add(command, "reversed", NpgsqlDbType.Date, row.ReversedOn);
            LedgerSql.Add(command, "version", NpgsqlDbType.Integer, row.Version);
            return await command.ExecuteNonQueryAsync(cancellationToken) > 0;
        }

        public async Task<bool> UpsertOpenItemAsync(Guid organizationId, OpenItemRow row, CancellationToken cancellationToken)
        {
            await using var command = LedgerSql.Command(context, UpsertOpenItemSql, transaction);
            LedgerSql.Add(command, "id", NpgsqlDbType.Uuid, row.Id);
            LedgerSql.Add(command, "org", NpgsqlDbType.Uuid, organizationId);
            LedgerSql.Add(command, "unit", NpgsqlDbType.Uuid, row.UnitId);
            LedgerSql.Add(command, "party", NpgsqlDbType.Uuid, row.PartyId);
            LedgerSql.Add(command, "account", NpgsqlDbType.Uuid, row.LedgerAccountId);
            LedgerSql.Add(command, "journal", NpgsqlDbType.Uuid, row.JournalId);
            LedgerSql.Add(command, "jnum", NpgsqlDbType.Text, row.JournalNumber);
            LedgerSql.Add(command, "kind", NpgsqlDbType.Text, row.Kind);
            LedgerSql.Add(command, "side", NpgsqlDbType.Text, row.Side);
            LedgerSql.Add(command, "docref", NpgsqlDbType.Text, row.DocumentRef);
            LedgerSql.Add(command, "docdate", NpgsqlDbType.Date, row.DocumentDate);
            LedgerSql.Add(command, "duedate", NpgsqlDbType.Date, row.DueDate);
            LedgerSql.Add(command, "original", NpgsqlDbType.Numeric, row.OriginalAmount);
            LedgerSql.Add(command, "open", NpgsqlDbType.Numeric, row.OpenAmount);
            LedgerSql.Add(command, "status", NpgsqlDbType.Text, row.Status);
            LedgerSql.Add(command, "version", NpgsqlDbType.Integer, row.Version);
            return await command.ExecuteNonQueryAsync(cancellationToken) > 0;
        }

        /// <summary>
        /// The caller's outbox unit of work commits the open transaction when it flushes (same as the Engine's posting
        /// transaction); commit here only if it is still open.
        /// </summary>
        public async Task CommitAsync(CancellationToken cancellationToken)
        {
            if (context.Database.CurrentTransaction is not null)
            {
                await transaction.CommitAsync(cancellationToken);
            }
        }

        public ValueTask DisposeAsync() => transaction.DisposeAsync();
    }
}

/// <summary>
/// Per-company advisory locks (transaction-scoped): ledger consumers take the <b>shared</b> lock, the rebuild swap the
/// <b>exclusive</b> one – the swap never runs while a consumer transaction is open, and consumers wait while it runs.
/// Both statements use the same key: <c>hashtextextended('reporting-ledger:' || company id, 0)</c>.
/// </summary>
internal static class CompanyLocks
{
    public static Task SharedAsync(ReportingDbContext context, Guid organizationId, CancellationToken cancellationToken) =>
        context.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock_shared(hashtextextended('reporting-ledger:' || {organizationId}::text, 0))", cancellationToken);

    public static Task ExclusiveAsync(ReportingDbContext context, Guid organizationId, CancellationToken cancellationToken) =>
        context.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended('reporting-ledger:' || {organizationId}::text, 0))", cancellationToken);
}
