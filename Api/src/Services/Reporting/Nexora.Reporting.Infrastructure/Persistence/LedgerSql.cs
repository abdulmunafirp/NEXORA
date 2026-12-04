using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using NpgsqlTypes;
using Nexora.Reporting.Application.Ledger;

namespace Nexora.Reporting.Infrastructure.Persistence;

/// <summary>Shared ADO.NET helpers of the ledger SQL (consumers, shadow load, swap): same column order and types everywhere.</summary>
internal static class LedgerSql
{
    /// <summary>The <c>unnest(…)</c> source of GL rows; its parameters come from <see cref="AddLineArrays"/>.</summary>
    public const string LineInput = """
        SELECT * FROM unnest(@gl, @unit, @account, @period, @year, @journal, @jnum, @jtype, @jclass, @pdate, @lineno, @hunit, @party, @docref,
                             @descr, @debit, @credit, @revof, @srcmod, @srctype, @srcid, @posted, @postedby,
                             @narr, @vmode, @bank, @counterbank, @instno, @instdate, @payee, @hparty)
          AS t(gl_entry_id, organization_unit_id, ledger_account_id, period_id, year_id, journal_id, journal_number, journal_type, journal_class,
               posting_date, line_no, header_unit_id, party_id, document_ref, description, debit, credit, reversal_of_journal_id,
               source_module, source_document_type, source_document_id, posted_at, posted_by_user_id,
               narration, voucher_mode, bank_account_id, counter_bank_account_id, instrument_no, instrument_date, payee, header_party_id)
        """;

    /// <summary>Every column of <c>ledger_lines</c> except <c>organization_id</c>, in the order of <see cref="LineInput"/>.</summary>
    public const string LineColumns = """
        gl_entry_id, organization_unit_id, ledger_account_id, period_id, year_id, journal_id, journal_number, journal_type, journal_class,
        posting_date, line_no, header_unit_id, party_id, document_ref, description, debit, credit, reversal_of_journal_id,
        source_module, source_document_type, source_document_id, posted_at, posted_by_user_id,
        narration, voucher_mode, bank_account_id, counter_bank_account_id, instrument_no, instrument_date, payee, header_party_id
        """;

    /// <summary>C5: every column of <c>allocations</c> except <c>organization_id</c>.</summary>
    public const string AllocationColumns = """
        id, party_id, debit_open_item_id, credit_open_item_id, amount, source, journal_id, allocated_on, reversed_on, version
        """;

    /// <summary>Every column of <c>open_items</c> except <c>organization_id</c>.</summary>
    public const string OpenItemColumns = """
        id, organization_unit_id, party_id, ledger_account_id, journal_id, journal_number, kind, side, document_ref, document_date, due_date,
        original_amount, open_amount, status, version
        """;

    public static DbCommand Command(ReportingDbContext context, string sql, IDbContextTransaction? transaction = null)
    {
        var command = context.Database.GetDbConnection().CreateCommand();
        command.CommandText = sql;
        command.Transaction = (transaction ?? context.Database.CurrentTransaction)?.GetDbTransaction();
        return command;
    }

    public static void Add(DbCommand command, string name, NpgsqlDbType type, object? value) =>
        command.Parameters.Add(new NpgsqlParameter(name, type) { Value = value ?? DBNull.Value });

    public static void AddLineArrays(DbCommand command, IReadOnlyList<LedgerRow> rows)
    {
        const NpgsqlDbType Array = NpgsqlDbType.Array;
        Add(command, "gl", Array | NpgsqlDbType.Uuid, rows.Select(r => r.GlEntryId).ToArray());
        Add(command, "unit", Array | NpgsqlDbType.Uuid, rows.Select(r => r.UnitId).ToArray());
        Add(command, "account", Array | NpgsqlDbType.Uuid, rows.Select(r => r.LedgerAccountId).ToArray());
        Add(command, "period", Array | NpgsqlDbType.Uuid, rows.Select(r => r.PeriodId).ToArray());
        Add(command, "year", Array | NpgsqlDbType.Uuid, rows.Select(r => r.YearId).ToArray());
        Add(command, "journal", Array | NpgsqlDbType.Uuid, rows.Select(r => r.JournalId).ToArray());
        Add(command, "jnum", Array | NpgsqlDbType.Text, rows.Select(r => r.JournalNumber).ToArray());
        Add(command, "jtype", Array | NpgsqlDbType.Text, rows.Select(r => r.JournalType).ToArray());
        Add(command, "jclass", Array | NpgsqlDbType.Text, rows.Select(r => r.JournalClass).ToArray());
        Add(command, "pdate", Array | NpgsqlDbType.Date, rows.Select(r => r.PostingDate).ToArray());
        Add(command, "lineno", Array | NpgsqlDbType.Integer, rows.Select(r => r.LineNo).ToArray());
        Add(command, "hunit", Array | NpgsqlDbType.Uuid, rows.Select(r => r.HeaderUnitId).ToArray());
        Add(command, "party", Array | NpgsqlDbType.Uuid, rows.Select(r => r.PartyId).ToArray());
        Add(command, "docref", Array | NpgsqlDbType.Text, rows.Select(r => r.DocumentRef).ToArray());
        Add(command, "descr", Array | NpgsqlDbType.Text, rows.Select(r => r.Description).ToArray());
        Add(command, "debit", Array | NpgsqlDbType.Numeric, rows.Select(r => r.Debit).ToArray());
        Add(command, "credit", Array | NpgsqlDbType.Numeric, rows.Select(r => r.Credit).ToArray());
        Add(command, "revof", Array | NpgsqlDbType.Uuid, rows.Select(r => r.ReversalOfJournalId).ToArray());
        Add(command, "srcmod", Array | NpgsqlDbType.Text, rows.Select(r => r.SourceModule).ToArray());
        Add(command, "srctype", Array | NpgsqlDbType.Text, rows.Select(r => r.SourceDocumentType).ToArray());
        Add(command, "srcid", Array | NpgsqlDbType.Text, rows.Select(r => r.SourceDocumentId).ToArray());
        Add(command, "posted", Array | NpgsqlDbType.TimestampTz, rows.Select(r => r.PostedAt.ToUniversalTime()).ToArray());
        Add(command, "postedby", Array | NpgsqlDbType.Uuid, rows.Select(r => r.PostedByUserId).ToArray());
        Add(command, "narr", Array | NpgsqlDbType.Text, rows.Select(r => r.Narration).ToArray());
        Add(command, "vmode", Array | NpgsqlDbType.Text, rows.Select(r => r.VoucherMode).ToArray());
        Add(command, "bank", Array | NpgsqlDbType.Uuid, rows.Select(r => r.BankAccountId).ToArray());
        Add(command, "counterbank", Array | NpgsqlDbType.Uuid, rows.Select(r => r.CounterBankAccountId).ToArray());
        Add(command, "instno", Array | NpgsqlDbType.Text, rows.Select(r => r.InstrumentNo).ToArray());
        Add(command, "instdate", Array | NpgsqlDbType.Date, rows.Select(r => r.InstrumentDate).ToArray());
        Add(command, "payee", Array | NpgsqlDbType.Text, rows.Select(r => r.Payee).ToArray());
        Add(command, "hparty", Array | NpgsqlDbType.Uuid, rows.Select(r => r.HeaderPartyId).ToArray());
    }

    /// <summary>C5: parameters of an <c>unnest</c> over allocations (rebuild swap).</summary>
    public static void AddAllocationArrays(DbCommand command, IReadOnlyList<AllocationRow> rows)
    {
        const NpgsqlDbType Array = NpgsqlDbType.Array;
        Add(command, "id", Array | NpgsqlDbType.Uuid, rows.Select(r => r.Id).ToArray());
        Add(command, "party", Array | NpgsqlDbType.Uuid, rows.Select(r => r.PartyId).ToArray());
        Add(command, "debit", Array | NpgsqlDbType.Uuid, rows.Select(r => r.DebitOpenItemId).ToArray());
        Add(command, "credit", Array | NpgsqlDbType.Uuid, rows.Select(r => r.CreditOpenItemId).ToArray());
        Add(command, "amount", Array | NpgsqlDbType.Numeric, rows.Select(r => r.Amount).ToArray());
        Add(command, "source", Array | NpgsqlDbType.Text, rows.Select(r => r.Source).ToArray());
        Add(command, "journal", Array | NpgsqlDbType.Uuid, rows.Select(r => r.JournalId).ToArray());
        Add(command, "allocated", Array | NpgsqlDbType.Date, rows.Select(r => r.AllocatedOn).ToArray());
        Add(command, "reversed", Array | NpgsqlDbType.Date, rows.Select(r => r.ReversedOn).ToArray());
        Add(command, "version", Array | NpgsqlDbType.Integer, rows.Select(r => r.Version).ToArray());
    }

    public static void AddOpenItemArrays(DbCommand command, IReadOnlyList<OpenItemRow> rows)
    {
        const NpgsqlDbType Array = NpgsqlDbType.Array;
        Add(command, "id", Array | NpgsqlDbType.Uuid, rows.Select(r => r.Id).ToArray());
        Add(command, "unit", Array | NpgsqlDbType.Uuid, rows.Select(r => r.UnitId).ToArray());
        Add(command, "party", Array | NpgsqlDbType.Uuid, rows.Select(r => r.PartyId).ToArray());
        Add(command, "account", Array | NpgsqlDbType.Uuid, rows.Select(r => r.LedgerAccountId).ToArray());
        Add(command, "journal", Array | NpgsqlDbType.Uuid, rows.Select(r => r.JournalId).ToArray());
        Add(command, "jnum", Array | NpgsqlDbType.Text, rows.Select(r => r.JournalNumber).ToArray());
        Add(command, "kind", Array | NpgsqlDbType.Text, rows.Select(r => r.Kind).ToArray());
        Add(command, "side", Array | NpgsqlDbType.Text, rows.Select(r => r.Side).ToArray());
        Add(command, "docref", Array | NpgsqlDbType.Text, rows.Select(r => r.DocumentRef).ToArray());
        Add(command, "docdate", Array | NpgsqlDbType.Date, rows.Select(r => r.DocumentDate).ToArray());
        Add(command, "duedate", Array | NpgsqlDbType.Date, rows.Select(r => r.DueDate).ToArray());
        Add(command, "original", Array | NpgsqlDbType.Numeric, rows.Select(r => r.OriginalAmount).ToArray());
        Add(command, "open", Array | NpgsqlDbType.Numeric, rows.Select(r => r.OpenAmount).ToArray());
        Add(command, "status", Array | NpgsqlDbType.Text, rows.Select(r => r.Status).ToArray());
        Add(command, "version", Array | NpgsqlDbType.Integer, rows.Select(r => r.Version).ToArray());
    }

    /// <summary>Opens the EF connection when needed (commands outside a transaction).</summary>
    public static async Task EnsureOpenAsync(ReportingDbContext context, CancellationToken cancellationToken)
    {
        var connection = context.Database.GetDbConnection();
        if (connection.State != System.Data.ConnectionState.Open)
        {
            await context.Database.OpenConnectionAsync(cancellationToken);
        }
    }
}
