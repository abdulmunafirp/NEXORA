using System.Data.Common;
using System.Text;
using Microsoft.EntityFrameworkCore;
using NpgsqlTypes;
using Nexora.Reporting.Application.Reports;
using Nexora.Reporting.Infrastructure.Persistence;

namespace Nexora.Reporting.Infrastructure.Reports;

/// <summary>
/// Report SQL (FinancialReports.md §1.2, task plan §3.2). Ledger statements are built through <see cref="ReportCommand"/>
/// (branch scope, D2); reference reads are company-level. Everything runs inside the open report session. Amounts come from
/// <c>ledger_lines</c> / <c>period_balances</c>; periods are joined with outer joins so rows of periods not yet synchronised are
/// taken by posting date (R2).
/// </summary>
public sealed class SqlReportReader(ReportingDbContext context) : IReportReader
{
    /// <summary>The event types the Reporting service consumes (X3 option A: counted per company).</summary>
    private static readonly string[] LedgerEvents =
    [
        "Nexora.Contracts.IntegrationEvents.Accounting.LedgerEntriesPostedV1",
        "Nexora.Contracts.IntegrationEvents.Accounting.OpenItemChangedV1",
    ];

    private static readonly string[] ReferenceEvents =
    [
        "Nexora.Contracts.IntegrationEvents.Accounting.AccountGroupChangedV1",
        "Nexora.Contracts.IntegrationEvents.Accounting.LedgerAccountCreatedV1",
        "Nexora.Contracts.IntegrationEvents.Accounting.LedgerAccountUpdatedV1",
        "Nexora.Contracts.IntegrationEvents.Accounting.LedgerAccountStatusChangedV1",
        "Nexora.Contracts.IntegrationEvents.Accounting.FinancialYearCreatedV1",
        "Nexora.Contracts.IntegrationEvents.Accounting.FinancialYearStatusChangedV1",
        "Nexora.Contracts.IntegrationEvents.Accounting.FinancialPeriodStatusChangedV1",
        "Nexora.Contracts.IntegrationEvents.Accounting.PartyCreatedV1",
        "Nexora.Contracts.IntegrationEvents.Accounting.PartyUpdatedV1",
        "Nexora.Contracts.IntegrationEvents.Accounting.PartyStatusChangedV1",
        "Nexora.Contracts.IntegrationEvents.Organizations.OrganizationCreatedV1",
        "Nexora.Contracts.IntegrationEvents.Organizations.OrganizationUpdatedV1",
        "Nexora.Contracts.IntegrationEvents.Organizations.OrganizationStatusChangedV1",
    ];

    public async Task<ReportCompanyState> CompanyStateAsync(Guid companyId, CancellationToken cancellationToken)
    {
        var c = await context.Companies.AsNoTracking().FirstAsync(x => x.OrganizationId == companyId, cancellationToken);
        return new ReportCompanyState(c.LastPostedAt, c.LedgerLineCount, c.EngineLineCount, c.PendingSince, c.EngineCheckedAt, c.ReconciliationStatus, c.LastReconciledAt);
    }

    /// <summary>
    /// Wolverine stores the envelope (with the event JSON) in <c>body</c>; there is no company column, so the company is matched
    /// by its <c>"organizationId":"…"</c> bytes. Inside a savepoint: if the store cannot be read, the answer is null ("unknown"),
    /// never 0, and the report snapshot stays usable.
    /// </summary>
    public async Task<DeadLetterSummary?> DeadLettersAsync(Guid companyId, CancellationToken cancellationToken)
    {
        var transaction = context.Database.CurrentTransaction;
        const string Savepoint = "report_dead_letters";
        if (transaction is not null)
        {
            await transaction.CreateSavepointAsync(Savepoint, cancellationToken);
        }

        try
        {
            await using var command = LedgerSql.Command(context, """
                SELECT count(*) FILTER (WHERE message_type = ANY(@ledger)), count(*) FILTER (WHERE message_type = ANY(@reference))
                FROM wolverine.wolverine_dead_letters
                WHERE archived_at IS NULL AND (message_type = ANY(@ledger) OR message_type = ANY(@reference)) AND position(@needle IN body) > 0
                """);
            LedgerSql.Add(command, "ledger", NpgsqlDbType.Array | NpgsqlDbType.Text, LedgerEvents);
            LedgerSql.Add(command, "reference", NpgsqlDbType.Array | NpgsqlDbType.Text, ReferenceEvents);
            LedgerSql.Add(command, "needle", NpgsqlDbType.Bytea, Encoding.UTF8.GetBytes($"\"organizationId\":\"{companyId}\""));
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            await reader.ReadAsync(cancellationToken);
            var summary = new DeadLetterSummary((int)reader.GetInt64(0), (int)reader.GetInt64(1));
            await reader.CloseAsync();
            if (transaction is not null)
            {
                await transaction.ReleaseSavepointAsync(Savepoint, cancellationToken);
            }

            return summary;
        }
        catch (DbException)
        {
            if (transaction is not null)
            {
                await transaction.RollbackToSavepointAsync(Savepoint, cancellationToken);
            }

            return null;
        }
    }

    public async Task<IReadOnlyList<ReportPeriod>> PeriodsAsync(Guid companyId, CancellationToken cancellationToken) =>
        await context.FinancialPeriods.AsNoTracking().Where(p => p.OrganizationId == companyId).OrderBy(p => p.StartDate)
            .Select(p => new ReportPeriod(p.Id, p.YearId, p.Number, p.Name, p.StartDate, p.EndDate)).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<(DateOnly Start, DateOnly End)>> YearSpansAsync(Guid companyId, CancellationToken cancellationToken) =>
        (await context.FinancialYears.AsNoTracking().Where(y => y.OrganizationId == companyId).Select(y => new { y.StartDate, y.EndDate }).ToListAsync(cancellationToken))
            .Select(y => (y.StartDate, y.EndDate)).ToList();

    public async Task<IReadOnlyList<ReportAccount>> AccountsAsync(Guid companyId, CancellationToken cancellationToken) =>
        await context.Accounts.AsNoTracking().Where(a => a.OrganizationId == companyId)
            .Select(a => new ReportAccount(a.Id, a.GroupId, a.Code, a.Name, a.AccountTypeCode, a.NormalBalance, a.StatementClassificationCode, a.Active, a.IsOpeningDifference, a.CashFlowCategory, a.IsContra, a.ControlKind))
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<ReportGroup>> GroupsAsync(Guid companyId, CancellationToken cancellationToken) =>
        await context.AccountGroups.AsNoTracking().Where(g => g.OrganizationId == companyId)
            .Select(g => new ReportGroup(g.Id, g.Code, g.Name, g.AccountTypeCode, g.Path, g.Depth, g.Active)).ToListAsync(cancellationToken);

    public async Task<IReadOnlyDictionary<Guid, ReportName>> UnitNamesAsync(IReadOnlyCollection<Guid> unitIds, CancellationToken cancellationToken) =>
        unitIds.Count == 0
            ? new Dictionary<Guid, ReportName>()
            : await context.Organizations.AsNoTracking().Where(o => unitIds.Contains(o.Id)).ToDictionaryAsync(o => o.Id, o => new ReportName(o.Id, o.Code, o.Name), cancellationToken);

    public async Task<IReadOnlyDictionary<Guid, ReportName>> PartyNamesAsync(Guid companyId, IReadOnlyCollection<Guid> partyIds, CancellationToken cancellationToken) =>
        partyIds.Count == 0
            ? new Dictionary<Guid, ReportName>()
            : await context.Parties.AsNoTracking().Where(p => p.OrganizationId == companyId && partyIds.Contains(p.Id))
                .ToDictionaryAsync(p => p.Id, p => new ReportName(p.Id, p.Code, p.Name), cancellationToken);

    public async Task<IReadOnlyList<AccountUnitTotal>> CumulativeAsync(Guid companyId, ReportScope scope, DateOnly through, IReadOnlyCollection<Guid>? accountIds, CancellationToken cancellationToken)
    {
        await using var command = ReportCommand.Create(context, scope, """
            WITH p AS (SELECT id, end_date FROM reporting.financial_periods WHERE organization_id = @org),
            t AS (
                SELECT b.ledger_account_id, b.organization_unit_id, b.debit_total AS debit, b.credit_total AS credit
                FROM reporting.period_balances b JOIN p ON p.id = b.period_id AND p.end_date <= @through
                WHERE b.organization_id = @org {scope:b} AND (@accounts::uuid[] IS NULL OR b.ledger_account_id = ANY(@accounts))
                UNION ALL
                SELECT l.ledger_account_id, l.organization_unit_id, l.debit, l.credit
                FROM reporting.ledger_lines l LEFT JOIN p ON p.id = l.period_id
                WHERE l.organization_id = @org {scope:l} AND l.posting_date <= @through AND (p.end_date > @through OR p.id IS NULL)
                  AND (@accounts::uuid[] IS NULL OR l.ledger_account_id = ANY(@accounts)))
            SELECT ledger_account_id, organization_unit_id, sum(debit), sum(credit) FROM t GROUP BY 1, 2
            """);
        LedgerSql.Add(command, "org", NpgsqlDbType.Uuid, companyId);
        LedgerSql.Add(command, "through", NpgsqlDbType.Date, through);
        LedgerSql.Add(command, "accounts", NpgsqlDbType.Array | NpgsqlDbType.Uuid, accountIds?.ToArray());
        return await ReadTotalsAsync(command, cancellationToken);
    }

    public async Task<IReadOnlyList<AccountUnitTotal>> MovementAsync(Guid companyId, ReportScope scope, DateOnly from, DateOnly to, IReadOnlyCollection<string>? classes, CancellationToken cancellationToken)
    {
        await using var command = ReportCommand.Create(context, scope, """
            WITH p AS (SELECT id, start_date, end_date FROM reporting.financial_periods WHERE organization_id = @org),
            t AS (
                SELECT b.ledger_account_id, b.organization_unit_id, b.debit_total AS debit, b.credit_total AS credit
                FROM reporting.period_balances b JOIN p ON p.id = b.period_id AND p.start_date >= @from AND p.end_date <= @to
                WHERE b.organization_id = @org {scope:b} AND (@classes::text[] IS NULL OR b.journal_class = ANY(@classes))
                UNION ALL
                SELECT l.ledger_account_id, l.organization_unit_id, l.debit, l.credit
                FROM reporting.ledger_lines l LEFT JOIN p ON p.id = l.period_id
                WHERE l.organization_id = @org {scope:l} AND p.id IS NULL AND l.posting_date BETWEEN @from AND @to
                  AND (@classes::text[] IS NULL OR l.journal_class = ANY(@classes)))
            SELECT ledger_account_id, organization_unit_id, sum(debit), sum(credit) FROM t GROUP BY 1, 2
            """);
        LedgerSql.Add(command, "org", NpgsqlDbType.Uuid, companyId);
        LedgerSql.Add(command, "from", NpgsqlDbType.Date, from);
        LedgerSql.Add(command, "to", NpgsqlDbType.Date, to);
        LedgerSql.Add(command, "classes", NpgsqlDbType.Array | NpgsqlDbType.Text, classes?.ToArray());
        return await ReadTotalsAsync(command, cancellationToken);
    }

    public async Task<IReadOnlyList<LedgerAccountTotal>> LedgerTotalsAsync(Guid companyId, ReportScope scope, LedgerFilter filter, CancellationToken cancellationToken)
    {
        await using var command = LedgerCommand(companyId, scope, filter, """
            SELECT l.ledger_account_id, sum(l.debit), sum(l.credit), count(*)
            FROM reporting.ledger_lines l
            WHERE l.organization_id = @org {scope:l} AND l.posting_date BETWEEN @from AND @to {filters}
            GROUP BY l.ledger_account_id
            """);
        var rows = new List<LedgerAccountTotal>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            rows.Add(new LedgerAccountTotal(reader.GetGuid(0), reader.GetDecimal(1), reader.GetDecimal(2), reader.GetInt64(3)));
        }

        return rows;
    }

    public async Task<IReadOnlyDictionary<Guid, decimal>> LedgerOpeningFromLinesAsync(Guid companyId, ReportScope scope, LedgerFilter filter, CancellationToken cancellationToken)
    {
        await using var command = LedgerCommand(companyId, scope, filter, """
            SELECT l.ledger_account_id, sum(l.debit - l.credit)
            FROM reporting.ledger_lines l
            WHERE l.organization_id = @org {scope:l} AND l.posting_date < @from {filters}
            GROUP BY l.ledger_account_id
            """);
        var rows = new Dictionary<Guid, decimal>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            rows[reader.GetGuid(0)] = reader.GetDecimal(1);
        }

        return rows;
    }

    public async Task<IReadOnlyList<LedgerLineRow>> LedgerLinesAsync(Guid companyId, ReportScope scope, LedgerFilter filter, int offset, int limit, CancellationToken cancellationToken)
    {
        // The running sum is a window over the whole filtered range (bounded by the 5 000-row cap), applied before the page.
        await using var command = LedgerCommand(companyId, scope, filter, """
            SELECT l.gl_entry_id, l.ledger_account_id, l.posting_date, l.journal_id, l.journal_number, l.journal_type, l.journal_class, l.line_no,
                   l.description, l.party_id, l.document_ref, l.organization_unit_id, l.debit, l.credit,
                   sum(l.debit - l.credit) OVER (PARTITION BY l.ledger_account_id ORDER BY l.posting_date, l.journal_number, l.line_no, l.gl_entry_id) AS running
            FROM reporting.ledger_lines l LEFT JOIN reporting.accounts a ON a.id = l.ledger_account_id
            WHERE l.organization_id = @org {scope:l} AND l.posting_date BETWEEN @from AND @to {filters}
            ORDER BY (a.code IS NULL), a.code, l.ledger_account_id, l.posting_date, l.journal_number, l.line_no, l.gl_entry_id
            OFFSET @offset LIMIT @limit
            """);
        LedgerSql.Add(command, "offset", NpgsqlDbType.Integer, offset);
        LedgerSql.Add(command, "limit", NpgsqlDbType.Integer, limit);
        var rows = new List<LedgerLineRow>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            rows.Add(new LedgerLineRow(
                reader.GetGuid(0), reader.GetGuid(1), reader.GetFieldValue<DateOnly>(2), reader.GetGuid(3), reader.GetString(4), reader.GetString(5), reader.GetString(6),
                reader.GetInt32(7), reader.GetString(8), reader.IsDBNull(9) ? null : reader.GetGuid(9), reader.IsDBNull(10) ? null : reader.GetString(10), reader.GetGuid(11),
                reader.GetDecimal(12), reader.GetDecimal(13), reader.GetDecimal(14)));
        }

        return rows;
    }

    public async Task<bool> AccountHasLinesAsync(Guid companyId, ReportScope scope, Guid accountId, CancellationToken cancellationToken)
    {
        await using var command = ReportCommand.Create(context, scope, """
            SELECT EXISTS (SELECT 1 FROM reporting.ledger_lines l WHERE l.organization_id = @org {scope:l} AND l.ledger_account_id = @account)
            """);
        LedgerSql.Add(command, "org", NpgsqlDbType.Uuid, companyId);
        LedgerSql.Add(command, "account", NpgsqlDbType.Uuid, accountId);
        return (bool)(await command.ExecuteScalarAsync(cancellationToken))!;
    }

    public async Task<IReadOnlyList<PointTotal>> MovementByPointAsync(
        Guid companyId, ReportScope scope, IReadOnlyList<DashboardPoint> points, IReadOnlyCollection<string>? classes, IReadOnlyCollection<Guid>? accountIds,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(points);
        if (points.Count == 0)
        {
            return [];
        }

        // Points as three bound arrays (ordinality = 1-based point index). Whole-period points: the period's balances plus rows
        // of periods not (yet) in the store – MovementAsync for one period; other points: every line by posting date (General Ledger).
        await using var command = ReportCommand.Create(context, scope, """
            WITH pt AS (SELECT x.from_date, x.to_date, x.period_id, x.ord
                        FROM unnest(@point_from::date[], @point_to::date[], @point_period::uuid[]) WITH ORDINALITY AS x(from_date, to_date, period_id, ord)),
            p AS (SELECT id FROM reporting.financial_periods WHERE organization_id = @org),
            t AS (
                SELECT pt.ord, b.ledger_account_id, b.journal_class, b.debit_total AS debit, b.credit_total AS credit
                FROM pt JOIN reporting.period_balances b ON b.period_id = pt.period_id
                WHERE b.organization_id = @org {scope:b}
                  AND (@classes::text[] IS NULL OR b.journal_class = ANY(@classes)) AND (@accounts::uuid[] IS NULL OR b.ledger_account_id = ANY(@accounts))
                UNION ALL
                SELECT pt.ord, l.ledger_account_id, l.journal_class, l.debit, l.credit
                FROM pt JOIN reporting.ledger_lines l ON l.organization_id = @org AND l.posting_date BETWEEN pt.from_date AND pt.to_date
                LEFT JOIN p ON p.id = l.period_id
                WHERE (pt.period_id IS NULL OR p.id IS NULL) {scope:l}
                  AND (@classes::text[] IS NULL OR l.journal_class = ANY(@classes)) AND (@accounts::uuid[] IS NULL OR l.ledger_account_id = ANY(@accounts)))
            SELECT ord, ledger_account_id, journal_class, sum(debit), sum(credit) FROM t GROUP BY 1, 2, 3
            """);
        LedgerSql.Add(command, "org", NpgsqlDbType.Uuid, companyId);
        LedgerSql.Add(command, "point_from", NpgsqlDbType.Array | NpgsqlDbType.Date, points.Select(x => x.From).ToArray());
        LedgerSql.Add(command, "point_to", NpgsqlDbType.Array | NpgsqlDbType.Date, points.Select(x => x.To).ToArray());
        LedgerSql.Add(command, "point_period", NpgsqlDbType.Array | NpgsqlDbType.Uuid, points.Select(x => x.WholePeriodId).ToArray());
        LedgerSql.Add(command, "classes", NpgsqlDbType.Array | NpgsqlDbType.Text, classes?.ToArray());
        LedgerSql.Add(command, "accounts", NpgsqlDbType.Array | NpgsqlDbType.Uuid, accountIds?.ToArray());
        var rows = new List<PointTotal>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            rows.Add(new PointTotal((int)reader.GetInt64(0) - 1, reader.GetGuid(1), reader.GetString(2), reader.GetDecimal(3), reader.GetDecimal(4)));
        }

        return rows;
    }

    private DbCommand LedgerCommand(Guid companyId, ReportScope scope, LedgerFilter filter, string sql)
    {
        var command = ReportCommand.Create(context, scope, sql.Replace("{filters}",
            "AND (@accounts::uuid[] IS NULL OR l.ledger_account_id = ANY(@accounts)) AND (@party::uuid IS NULL OR l.party_id = @party)", StringComparison.Ordinal));
        LedgerSql.Add(command, "org", NpgsqlDbType.Uuid, companyId);
        LedgerSql.Add(command, "from", NpgsqlDbType.Date, filter.From);
        LedgerSql.Add(command, "to", NpgsqlDbType.Date, filter.To);
        LedgerSql.Add(command, "accounts", NpgsqlDbType.Array | NpgsqlDbType.Uuid, filter.AccountIds?.ToArray());
        LedgerSql.Add(command, "party", NpgsqlDbType.Uuid, filter.PartyId);
        return command;
    }

    private static async Task<IReadOnlyList<AccountUnitTotal>> ReadTotalsAsync(DbCommand command, CancellationToken cancellationToken)
    {
        var rows = new List<AccountUnitTotal>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            rows.Add(new AccountUnitTotal(reader.GetGuid(0), reader.GetGuid(1), reader.GetDecimal(2), reader.GetDecimal(3)));
        }

        return rows;
    }
}
