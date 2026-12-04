using System.Data.Common;
using System.Globalization;
using Microsoft.EntityFrameworkCore;
using NpgsqlTypes;
using Nexora.Reporting.Application.Reports;
using Nexora.Reporting.Infrastructure.Persistence;

namespace Nexora.Reporting.Infrastructure.Reports;

/// <summary>
/// SQL of the C5 register and sub-ledger reports (RegistersAndSubledgerReports.md, Phase3_C5_Task_Plan.md §2). Every ledger
/// statement is built through <see cref="ReportCommand"/> (scope placeholder, fail closed): registers by the journal's header
/// unit (Z9), lines / open items / allocations by their own unit. Open amounts at a date come from the allocation history (§2.2).
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class SqlSubledgerReader(ReportingDbContext context) : ISubledgerReader
{
    private const string VoucherTypes = "'Receipt','Payment','Contra'";

    // Journals of the range that pass the filters and whose header unit is in scope (h), then one row per journal (j).
    private const string RegisterCte = $"""
        WITH h AS (
          SELECT DISTINCT ON (l.journal_id) l.journal_id, l.header_unit_id AS organization_unit_id
          FROM reporting.ledger_lines l
          WHERE l.organization_id = @org AND l.posting_date BETWEEN @from AND @to
            AND (NOT @vouchers OR l.journal_type IN ({VoucherTypes}))
            AND (@types::text[] IS NULL OR l.journal_type = ANY(@types))
            AND (@sources::text[] IS NULL OR l.source_module = ANY(@sources))
            AND (@nfrom::text IS NULL OR l.journal_number >= @nfrom) AND (@nto::text IS NULL OR l.journal_number <= @nto)
            AND (@banks::uuid[] IS NULL OR l.bank_account_id = ANY(@banks) OR l.counter_bank_account_id = ANY(@banks))
            AND (@mode::text IS NULL OR l.voucher_mode = @mode)
            AND (@party::uuid IS NULL OR l.header_party_id = @party)
        ), s AS (
          SELECT h.journal_id FROM h WHERE true {"{scope:h}"}
        ), j AS (
          SELECT l.journal_id, min(l.journal_number) AS number, min(l.journal_type) AS type, min(l.journal_class) AS class, min(l.posting_date) AS date,
                 min(l.narration) AS narration, min(l.header_unit_id::text)::uuid AS header_unit, min(l.source_module) AS src, min(l.source_document_type) AS srctype,
                 min(l.source_document_id) AS srcid, max(l.posted_at) AS posted_at, min(l.posted_by_user_id::text)::uuid AS posted_by,
                 min(l.reversal_of_journal_id::text)::uuid AS reversal_of, sum(l.debit) AS d, sum(l.credit) AS c,
                 min(l.voucher_mode) AS vmode, min(l.bank_account_id::text)::uuid AS bank, min(l.counter_bank_account_id::text)::uuid AS counter,
                 min(l.instrument_no) AS instno, min(l.instrument_date) AS instdate, min(l.payee) AS payee, min(l.header_party_id::text)::uuid AS hparty
          FROM reporting.ledger_lines l JOIN s ON s.journal_id = l.journal_id
          WHERE l.organization_id = @org
          GROUP BY l.journal_id
        )
        """;

    // Control accounts of the ledger (receivable / payable) by attribute, never by code.
    private const string ControlAccounts = "(SELECT a.id FROM reporting.accounts a WHERE a.organization_id = @org AND a.control_kind = @kind)";

    public async Task<RegisterPage> RegisterAsync(Guid companyId, ReportScope scope, RegisterFilter filter, int offset, int limit, CancellationToken cancellationToken)
    {
        long total;
        decimal totalDebit, totalCredit;
        await using (var command = RegisterCommand(companyId, scope, filter, $"{RegisterCte} SELECT count(*), COALESCE(sum(d), 0), COALESCE(sum(c), 0) FROM j"))
        {
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            await reader.ReadAsync(cancellationToken);
            (total, totalDebit, totalCredit) = (reader.GetInt64(0), reader.GetDecimal(1), reader.GetDecimal(2));
        }

        var rows = new List<RegisterRow>();
        await using (var command = RegisterCommand(companyId, scope, filter, $"""
            {RegisterCte}, p AS (SELECT * FROM j ORDER BY date, number, journal_id OFFSET @offset LIMIT @limit)
            SELECT p.journal_id, p.number, p.type, p.class, p.date, p.narration, p.header_unit, p.src, p.srctype, p.srcid, p.posted_at, p.posted_by, p.reversal_of,
                   o.journal_number, r.journal_id, r.journal_number, r.posting_date, p.d, p.c, p.vmode, p.bank, p.counter, p.instno, p.instdate, p.payee, p.hparty
            FROM p
            LEFT JOIN LATERAL (SELECT x.journal_number FROM reporting.ledger_lines x WHERE x.journal_id = p.reversal_of LIMIT 1) o ON true
            LEFT JOIN LATERAL (SELECT x.journal_id, x.journal_number, x.posting_date FROM reporting.ledger_lines x
                               WHERE x.organization_id = @org AND x.reversal_of_journal_id = p.journal_id LIMIT 1) r ON true
            ORDER BY p.date, p.number, p.journal_id
            """))
        {
            LedgerSql.Add(command, "offset", NpgsqlDbType.Integer, offset);
            LedgerSql.Add(command, "limit", NpgsqlDbType.Integer, limit);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                rows.Add(new RegisterRow(
                    reader.GetGuid(0), reader.GetString(1), reader.GetString(2), reader.GetString(3), reader.GetFieldValue<DateOnly>(4), Text(reader, 5), reader.GetGuid(6),
                    reader.GetString(7), Text(reader, 8), Text(reader, 9), reader.GetFieldValue<DateTimeOffset>(10), Id(reader, 11), Id(reader, 12), Text(reader, 13), Id(reader, 14),
                    Text(reader, 15), reader.IsDBNull(16) ? null : reader.GetFieldValue<DateOnly>(16), reader.GetDecimal(17), reader.GetDecimal(18), Text(reader, 19), Id(reader, 20),
                    Id(reader, 21), Text(reader, 22), reader.IsDBNull(23) ? null : reader.GetFieldValue<DateOnly>(23), Text(reader, 24), Id(reader, 25)));
            }
        }

        return new RegisterPage(rows, total, totalDebit, totalCredit);
    }

    public async Task<IReadOnlyList<VoucherTotalRow>> VoucherTotalsAsync(Guid companyId, ReportScope scope, RegisterFilter filter, CancellationToken cancellationToken)
    {
        await using var command = RegisterCommand(companyId, scope, filter, $"{RegisterCte} SELECT bank, type, count(*), sum(d) FROM j GROUP BY bank, type");
        var rows = new List<VoucherTotalRow>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            rows.Add(new VoucherTotalRow(Id(reader, 0), reader.GetString(1), reader.GetInt64(2), reader.GetDecimal(3)));
        }

        return rows;
    }

    public async Task<IReadOnlyList<SummaryRow>> SummaryAsync(
        Guid companyId, ReportScope scope, DateOnly from, DateOnly to, string groupBy, string? thenBy, IReadOnlyCollection<Guid>? accountIds, CancellationToken cancellationToken)
    {
        // Dimensions are validated against a fixed list before they reach here (no user text in the SQL).
        static string Column(string dimension) => dimension switch
        {
            "account" => "l.ledger_account_id::text",
            "journalType" => "l.journal_type",
            "sourceModule" => "l.source_module",
            "period" => "l.period_id::text",
            _ => throw new ArgumentOutOfRangeException(nameof(dimension), dimension, "Unknown summary dimension."),
        };

        var second = thenBy is null ? "NULL::text" : Column(thenBy);
        await using var command = ReportCommand.Create(context, scope, $"""
            SELECT {Column(groupBy)}, {second}, count(*), sum(l.debit), sum(l.credit)
            FROM reporting.ledger_lines l
            WHERE l.organization_id = @org {"{scope:l}"} AND l.posting_date BETWEEN @from AND @to AND (@accounts::uuid[] IS NULL OR l.ledger_account_id = ANY(@accounts))
            GROUP BY 1, 2
            """);
        LedgerSql.Add(command, "org", NpgsqlDbType.Uuid, companyId);
        LedgerSql.Add(command, "from", NpgsqlDbType.Date, from);
        LedgerSql.Add(command, "to", NpgsqlDbType.Date, to);
        // An absent query parameter binds as an empty array: no account filter (never "no account").
        LedgerSql.Add(command, "accounts", NpgsqlDbType.Array | NpgsqlDbType.Uuid, accountIds is { Count: > 0 } ? accountIds.ToArray() : null);
        var rows = new List<SummaryRow>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            rows.Add(new SummaryRow(Text(reader, 0), Text(reader, 1), reader.GetInt64(2), reader.GetDecimal(3), reader.GetDecimal(4)));
        }

        return rows;
    }

    public async Task<IReadOnlyList<AgeingItemRow>> OpenItemsAtAsync(
        Guid companyId, ReportScope scope, string controlKind, DateOnly asOf, IReadOnlyCollection<Guid>? partyIds, CancellationToken cancellationToken)
    {
        // Open at @asof: posted by then, not reversed by then; original − allocations made by then and not reversed by then (Z1, Z4).
        await using var command = ReportCommand.Create(context, scope, $"""
            SELECT i.id, i.party_id, i.organization_unit_id, i.ledger_account_id, i.journal_number, i.kind, i.side, i.document_ref, i.document_date, i.due_date,
                   i.original_amount,
                   i.original_amount
                     - COALESCE((SELECT sum(a.amount) FROM reporting.allocations a
                                 WHERE a.debit_open_item_id = i.id AND a.allocated_on <= @asof AND (a.reversed_on IS NULL OR a.reversed_on > @asof)), 0)
                     - COALESCE((SELECT sum(a.amount) FROM reporting.allocations a
                                 WHERE a.credit_open_item_id = i.id AND a.allocated_on <= @asof AND (a.reversed_on IS NULL OR a.reversed_on > @asof)), 0),
                   i.open_amount, i.status
            FROM reporting.open_items i
            WHERE i.organization_id = @org {"{scope:i}"}
              AND i.ledger_account_id IN {ControlAccounts}
              AND (@parties::uuid[] IS NULL OR i.party_id = ANY(@parties))
              AND EXISTS (SELECT 1 FROM reporting.ledger_lines p WHERE p.journal_id = i.journal_id AND p.posting_date <= @asof)
              AND NOT EXISTS (SELECT 1 FROM reporting.ledger_lines r
                              WHERE r.organization_id = @org AND r.reversal_of_journal_id = i.journal_id AND r.posting_date <= @asof)
            """);
        LedgerSql.Add(command, "org", NpgsqlDbType.Uuid, companyId);
        LedgerSql.Add(command, "kind", NpgsqlDbType.Text, controlKind);
        LedgerSql.Add(command, "asof", NpgsqlDbType.Date, asOf);
        LedgerSql.Add(command, "parties", NpgsqlDbType.Array | NpgsqlDbType.Uuid, partyIds is { Count: > 0 } ? partyIds.ToArray() : null);
        var rows = new List<AgeingItemRow>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            rows.Add(new AgeingItemRow(reader.GetGuid(0), reader.GetGuid(1), reader.GetGuid(2), reader.GetGuid(3), reader.GetString(4), reader.GetString(5), reader.GetString(6),
                Text(reader, 7), reader.GetFieldValue<DateOnly>(8), reader.GetFieldValue<DateOnly>(9), reader.GetDecimal(10), reader.GetDecimal(11), reader.GetDecimal(12),
                reader.GetString(13)));
        }

        return rows;
    }

    public async Task<IReadOnlyDictionary<Guid, decimal>> ControlBalancesAsync(Guid companyId, ReportScope scope, string controlKind, DateOnly asOf, CancellationToken cancellationToken)
    {
        await using var command = ReportCommand.Create(context, scope, $"""
            SELECT l.ledger_account_id, sum(l.debit - l.credit)
            FROM reporting.ledger_lines l
            WHERE l.organization_id = @org {"{scope:l}"} AND l.party_id IS NOT NULL AND l.posting_date <= @asof AND l.ledger_account_id IN {ControlAccounts}
            GROUP BY 1
            """);
        LedgerSql.Add(command, "org", NpgsqlDbType.Uuid, companyId);
        LedgerSql.Add(command, "kind", NpgsqlDbType.Text, controlKind);
        LedgerSql.Add(command, "asof", NpgsqlDbType.Date, asOf);
        var rows = new Dictionary<Guid, decimal>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            rows[reader.GetGuid(0)] = reader.GetDecimal(1);
        }

        return rows;
    }

    public async Task<decimal> PartyBalanceBeforeAsync(Guid companyId, ReportScope scope, string controlKind, Guid partyId, DateOnly before, CancellationToken cancellationToken)
    {
        await using var command = PartyCommand(companyId, scope, controlKind, partyId, before, before, "COALESCE(sum(l.debit - l.credit), 0)", "l.posting_date < @from");
        return Convert.ToDecimal(await command.ExecuteScalarAsync(cancellationToken), CultureInfo.InvariantCulture);
    }

    public async Task<long> PartyLineCountAsync(Guid companyId, ReportScope scope, string controlKind, Guid partyId, DateOnly from, DateOnly to, CancellationToken cancellationToken)
    {
        await using var command = PartyCommand(companyId, scope, controlKind, partyId, from, to, "count(*)", "l.posting_date BETWEEN @from AND @to");
        return Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken), CultureInfo.InvariantCulture);
    }

    public async Task<IReadOnlyList<StatementLineRow>> PartyLinesAsync(
        Guid companyId, ReportScope scope, string controlKind, Guid partyId, DateOnly from, DateOnly to, CancellationToken cancellationToken)
    {
        await using var command = PartyCommand(companyId, scope, controlKind, partyId, from, to,
            "l.gl_entry_id, l.posting_date, l.journal_id, l.journal_number, l.journal_type, l.line_no, l.document_ref, l.description, l.organization_unit_id, l.debit, l.credit",
            "l.posting_date BETWEEN @from AND @to ORDER BY l.posting_date, l.journal_number, l.line_no, l.gl_entry_id");
        var rows = new List<StatementLineRow>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            rows.Add(new StatementLineRow(reader.GetGuid(0), reader.GetFieldValue<DateOnly>(1), reader.GetGuid(2), reader.GetString(3), reader.GetString(4), reader.GetInt32(5),
                Text(reader, 6), reader.GetString(7), reader.GetGuid(8), reader.GetDecimal(9), reader.GetDecimal(10)));
        }

        return rows;
    }

    public async Task<IReadOnlyList<StatementAllocationRow>> PartyAllocationsAsync(
        Guid companyId, ReportScope scope, string controlKind, Guid partyId, DateOnly from, DateOnly to, CancellationToken cancellationToken)
    {
        await using var command = ReportCommand.Create(context, scope, $"""
            SELECT a.id, a.allocated_on, a.reversed_on, a.amount, a.source, d.journal_number, d.document_ref, c.journal_number, c.document_ref
            FROM reporting.allocations a
            JOIN reporting.open_items d ON d.id = a.debit_open_item_id
            JOIN reporting.open_items c ON c.id = a.credit_open_item_id
            WHERE a.organization_id = @org AND a.party_id = @party {"{scope:d}"} AND d.ledger_account_id IN {ControlAccounts}
              AND (a.allocated_on BETWEEN @from AND @to OR a.reversed_on BETWEEN @from AND @to)
            ORDER BY a.allocated_on, a.id
            """);
        LedgerSql.Add(command, "org", NpgsqlDbType.Uuid, companyId);
        LedgerSql.Add(command, "kind", NpgsqlDbType.Text, controlKind);
        LedgerSql.Add(command, "party", NpgsqlDbType.Uuid, partyId);
        LedgerSql.Add(command, "from", NpgsqlDbType.Date, from);
        LedgerSql.Add(command, "to", NpgsqlDbType.Date, to);
        var rows = new List<StatementAllocationRow>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            rows.Add(new StatementAllocationRow(reader.GetGuid(0), reader.GetFieldValue<DateOnly>(1), reader.IsDBNull(2) ? null : reader.GetFieldValue<DateOnly>(2), reader.GetDecimal(3),
                reader.GetString(4), reader.GetString(5), Text(reader, 6), reader.GetString(7), Text(reader, 8)));
        }

        return rows;
    }

    public async Task<ReportParty?> PartyAsync(Guid companyId, Guid partyId, CancellationToken cancellationToken) =>
        await context.Parties.AsNoTracking().Where(p => p.OrganizationId == companyId && p.Id == partyId)
            .Select(p => new ReportParty(p.Id, p.PartyType, p.Code, p.Name, p.Category, p.Active)).FirstOrDefaultAsync(cancellationToken);

    public async Task<IReadOnlyDictionary<Guid, ReportParty>> PartiesAsync(Guid companyId, CancellationToken cancellationToken) =>
        await context.Parties.AsNoTracking().Where(p => p.OrganizationId == companyId)
            .ToDictionaryAsync(p => p.Id, p => new ReportParty(p.Id, p.PartyType, p.Code, p.Name, p.Category, p.Active), cancellationToken);

    private DbCommand RegisterCommand(Guid companyId, ReportScope scope, RegisterFilter filter, string sql)
    {
        var command = ReportCommand.Create(context, scope, sql);
        LedgerSql.Add(command, "org", NpgsqlDbType.Uuid, companyId);
        LedgerSql.Add(command, "from", NpgsqlDbType.Date, filter.From);
        LedgerSql.Add(command, "to", NpgsqlDbType.Date, filter.To);
        LedgerSql.Add(command, "vouchers", NpgsqlDbType.Boolean, filter.VouchersOnly);
        LedgerSql.Add(command, "types", NpgsqlDbType.Array | NpgsqlDbType.Text, filter.Types is { Count: > 0 } t ? t.ToArray() : null);
        LedgerSql.Add(command, "sources", NpgsqlDbType.Array | NpgsqlDbType.Text, filter.SourceModules is { Count: > 0 } s ? s.ToArray() : null);
        LedgerSql.Add(command, "nfrom", NpgsqlDbType.Text, string.IsNullOrWhiteSpace(filter.NumberFrom) ? null : filter.NumberFrom);
        LedgerSql.Add(command, "nto", NpgsqlDbType.Text, string.IsNullOrWhiteSpace(filter.NumberTo) ? null : filter.NumberTo);
        LedgerSql.Add(command, "banks", NpgsqlDbType.Array | NpgsqlDbType.Uuid, filter.BankAccountIds is { Count: > 0 } b ? b.ToArray() : null);
        LedgerSql.Add(command, "mode", NpgsqlDbType.Text, filter.VoucherMode);
        LedgerSql.Add(command, "party", NpgsqlDbType.Uuid, filter.PartyId);
        return command;
    }

    private DbCommand PartyCommand(Guid companyId, ReportScope scope, string controlKind, Guid partyId, DateOnly from, DateOnly to, string select, string condition)
    {
        var command = ReportCommand.Create(context, scope, $"""
            SELECT {select}
            FROM reporting.ledger_lines l
            WHERE l.organization_id = @org {"{scope:l}"} AND l.party_id = @party AND l.ledger_account_id IN {ControlAccounts} AND {condition}
            """);
        LedgerSql.Add(command, "org", NpgsqlDbType.Uuid, companyId);
        LedgerSql.Add(command, "kind", NpgsqlDbType.Text, controlKind);
        LedgerSql.Add(command, "party", NpgsqlDbType.Uuid, partyId);
        LedgerSql.Add(command, "from", NpgsqlDbType.Date, from);
        LedgerSql.Add(command, "to", NpgsqlDbType.Date, to);
        return command;
    }

    private static string? Text(DbDataReader reader, int ordinal) => reader.IsDBNull(ordinal) ? null : reader.GetString(ordinal);

    private static Guid? Id(DbDataReader reader, int ordinal) => reader.IsDBNull(ordinal) ? null : reader.GetGuid(ordinal);
}
