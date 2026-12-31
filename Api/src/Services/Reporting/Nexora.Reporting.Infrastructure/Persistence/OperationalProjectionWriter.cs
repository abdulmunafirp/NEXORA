using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using NpgsqlTypes;
using Nexora.Contracts.IntegrationEvents.Purchasing;
using Nexora.Contracts.IntegrationEvents.Reporting;
using Nexora.Contracts.IntegrationEvents.Sales;
using Nexora.Reporting.Application.OperationalData;
using Nexora.Reporting.Domain.Operational;

namespace Nexora.Reporting.Infrastructure.Persistence;

/// <summary>
/// Set-based SQL of the C12a operational projections (Phase4_Database_Design.md §26). Lines and tenders are passed as the camelCase
/// JSON of the record (<see cref="ReportingFeedJson"/>) and expanded by <c>jsonb_to_recordset</c>; each record is written by one
/// multi-statement command on the EF connection inside the scope's transaction.
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed partial class OperationalProjectionWriter(ReportingDbContext context) : IOperationalProjectionWriter
{
    public async Task<IOperationalWriteScope> BeginAsync(Guid organizationId, bool exclusive, CancellationToken cancellationToken)
    {
        await LedgerSql.EnsureOpenAsync(context, cancellationToken);
        var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            await (exclusive ? OperationalLocks.ExclusiveAsync(context, organizationId, cancellationToken) : OperationalLocks.SharedAsync(context, organizationId, cancellationToken));
            return new Scope(context, transaction);
        }
        catch
        {
            await transaction.DisposeAsync();
            throw;
        }
    }

    private sealed partial class Scope(ReportingDbContext context, IDbContextTransaction transaction) : IOperationalWriteScope
    {
        private const string SalesDocumentColumns = """
            document_id, organization_id, unit_id, document_type, document_number, document_date, posted_at, party_id, party_name, is_walk_in, b2b, inter_state,
            registration_type, state_code, order_number, original_document_id, original_document_number, metal_value, value_addition, making, discount, stones,
            hallmarking, service_charges, taxable, cgst, sgst, utgst, igst, cess, round_off, total, gross_weight, net_weight, fine_weight, pieces, tender_summary,
            seen_run_id, applied_at
            """;

        // Posted documents are immutable (OP-R1): the record replaces header, lines and tenders. Another company's row is never touched.
        private const string SalesDocumentSql = $"""
            INSERT INTO reporting.sales_documents AS d ({SalesDocumentColumns})
            VALUES (@id, @org, @unit, @type, @number, @date, @posted, @party, @pname, @walkin, @b2b, @inter, @regtype, @state, @order, @origid, @orignum,
                    @metal, @va, @making, @discount, @stones, @hallmark, @service, @taxable, @cgst, @sgst, @utgst, @igst, @cess, @round, @total,
                    @gross, @net, @fine, @pieces, @tenders_text, @run, now())
            ON CONFLICT (document_id) DO UPDATE SET unit_id = EXCLUDED.unit_id, document_type = EXCLUDED.document_type, document_number = EXCLUDED.document_number,
                   document_date = EXCLUDED.document_date, posted_at = EXCLUDED.posted_at, party_id = EXCLUDED.party_id, party_name = EXCLUDED.party_name,
                   is_walk_in = EXCLUDED.is_walk_in, b2b = EXCLUDED.b2b, inter_state = EXCLUDED.inter_state, registration_type = EXCLUDED.registration_type,
                   state_code = EXCLUDED.state_code, order_number = EXCLUDED.order_number, original_document_id = EXCLUDED.original_document_id,
                   original_document_number = EXCLUDED.original_document_number, metal_value = EXCLUDED.metal_value, value_addition = EXCLUDED.value_addition,
                   making = EXCLUDED.making, discount = EXCLUDED.discount, stones = EXCLUDED.stones, hallmarking = EXCLUDED.hallmarking,
                   service_charges = EXCLUDED.service_charges, taxable = EXCLUDED.taxable, cgst = EXCLUDED.cgst, sgst = EXCLUDED.sgst, utgst = EXCLUDED.utgst,
                   igst = EXCLUDED.igst, cess = EXCLUDED.cess, round_off = EXCLUDED.round_off, total = EXCLUDED.total, gross_weight = EXCLUDED.gross_weight,
                   net_weight = EXCLUDED.net_weight, fine_weight = EXCLUDED.fine_weight, pieces = EXCLUDED.pieces, tender_summary = EXCLUDED.tender_summary,
                   seen_run_id = EXCLUDED.seen_run_id, applied_at = now()
            WHERE d.organization_id = EXCLUDED.organization_id;
            DELETE FROM reporting.sales_document_lines WHERE document_id = @id;
            INSERT INTO reporting.sales_document_lines (document_id, line_no, line_kind, tag_number, description, category_id, category_code, purity_id, purity_code,
                   hsn_code, tax_code, tax_rate_percent, pieces, gross_weight, stone_weight, net_weight, fine_weight, rate_per_gram, metal_value, value_addition, making,
                   stones, hallmarking, service_charge, discount, taxable, cgst, sgst, utgst, igst, cess, line_value)
            SELECT @id, x."lineNo", x.kind, x."tagNumber", x.description, x."categoryId", x."categoryCode", x."purityId", x."purityCode", x."hsnCode", x."taxCode",
                   x."taxRatePercent", x.pieces, x."grossWeight", x."stoneWeight", x."netWeight", x."fineWeight", x."ratePerGram", x."metalValue", x."valueAddition",
                   x.making, x.stones, x.hallmarking, x."serviceCharge", x.discount, x.taxable, x.cgst, x.sgst, x.utgst, x.igst, x.cess, x."lineValue"
            FROM jsonb_to_recordset(@lines) AS x("lineNo" int, kind text, "tagNumber" text, description text, "categoryId" uuid, "categoryCode" text, "purityId" uuid,
                   "purityCode" text, "hsnCode" text, "taxCode" text, "taxRatePercent" numeric, pieces int, "grossWeight" numeric, "stoneWeight" numeric,
                   "netWeight" numeric, "fineWeight" numeric, "ratePerGram" numeric, "metalValue" numeric, "valueAddition" numeric, making numeric, stones numeric,
                   hallmarking numeric, "serviceCharge" numeric, discount numeric, taxable numeric, cgst numeric, sgst numeric, utgst numeric, igst numeric,
                   cess numeric, "lineValue" numeric)
            WHERE EXISTS (SELECT 1 FROM reporting.sales_documents s WHERE s.document_id = @id AND s.organization_id = @org);
            DELETE FROM reporting.sales_document_tenders WHERE document_id = @id;
            INSERT INTO reporting.sales_document_tenders (document_id, seq, mode, amount, bank_account_name, advance_number, due_date)
            SELECT @id, x."lineNo", x.mode, x.amount, x."bankAccountName", x."advanceNumber", x."dueDate"
            FROM jsonb_to_recordset(@tenders) AS x("lineNo" int, mode text, amount numeric, "bankAccountName" text, "advanceNumber" text, "dueDate" date)
            WHERE EXISTS (SELECT 1 FROM reporting.sales_documents s WHERE s.document_id = @id AND s.organization_id = @org);
            """;

        private const string PurchaseDocumentSql = """
            INSERT INTO reporting.purchase_documents AS d (document_id, organization_id, unit_id, document_type, document_number, supplier_bill_no, document_date, due_date,
                   posted_at, party_id, party_name, b2b, inter_state, registration_type, state_code, tax_treatment, original_document_id, original_document_number,
                   taxable, tax, cgst, sgst, utgst, igst, cess, round_off, total, gross_weight, net_weight, fine_weight, seen_run_id, applied_at)
            VALUES (@id, @org, @unit, @type, @number, @billno, @date, @due, @posted, @party, @pname, @b2b, @inter, @regtype, @state, @treatment, @origid, @orignum,
                    @taxable, @tax, @cgst, @sgst, @utgst, @igst, @cess, @round, @total, @gross, @net, @fine, @run, now())
            ON CONFLICT (document_id) DO UPDATE SET unit_id = EXCLUDED.unit_id, document_type = EXCLUDED.document_type, document_number = EXCLUDED.document_number,
                   supplier_bill_no = EXCLUDED.supplier_bill_no, document_date = EXCLUDED.document_date, due_date = EXCLUDED.due_date, posted_at = EXCLUDED.posted_at,
                   party_id = EXCLUDED.party_id, party_name = EXCLUDED.party_name, b2b = EXCLUDED.b2b, inter_state = EXCLUDED.inter_state,
                   registration_type = EXCLUDED.registration_type, state_code = EXCLUDED.state_code, tax_treatment = EXCLUDED.tax_treatment,
                   original_document_id = EXCLUDED.original_document_id, original_document_number = EXCLUDED.original_document_number, taxable = EXCLUDED.taxable,
                   tax = EXCLUDED.tax, cgst = EXCLUDED.cgst, sgst = EXCLUDED.sgst, utgst = EXCLUDED.utgst, igst = EXCLUDED.igst, cess = EXCLUDED.cess,
                   round_off = EXCLUDED.round_off, total = EXCLUDED.total, gross_weight = EXCLUDED.gross_weight, net_weight = EXCLUDED.net_weight,
                   fine_weight = EXCLUDED.fine_weight, seen_run_id = EXCLUDED.seen_run_id, applied_at = now()
            WHERE d.organization_id = EXCLUDED.organization_id;
            DELETE FROM reporting.purchase_document_lines WHERE document_id = @id;
            INSERT INTO reporting.purchase_document_lines (document_id, line_no, line_kind, description, category_id, category_code, metal_id, purity_id, purity_percent,
                   hsn_code, tax_code, tax_rate_percent, gross_weight, stone_weight, net_weight, fine_weight, amount, cgst, sgst, utgst, igst, cess)
            SELECT @id, x."lineNo", x.kind, x.description, x."categoryId", x."categoryCode", x."metalId", x."purityId", x."purityPercent", x."hsnCode", x."taxCode",
                   x."taxRatePercent", x."grossWeight", x."stoneWeight", x."netWeight", x."fineWeight", x.amount, x.cgst, x.sgst, x.utgst, x.igst, x.cess
            FROM jsonb_to_recordset(@lines) AS x("lineNo" int, kind text, description text, "categoryId" uuid, "categoryCode" text, "metalId" uuid, "purityId" uuid,
                   "purityPercent" numeric, "hsnCode" text, "taxCode" text, "taxRatePercent" numeric, "grossWeight" numeric, "stoneWeight" numeric, "netWeight" numeric,
                   "fineWeight" numeric, amount numeric, cgst numeric, sgst numeric, utgst numeric, igst numeric, cess numeric)
            WHERE EXISTS (SELECT 1 FROM reporting.purchase_documents s WHERE s.document_id = @id AND s.organization_id = @org);
            """;

        private const string OrderUpsert = """
            INSERT INTO reporting.sales_orders AS o (order_id, organization_id, unit_id, snapshot_version, order_number, order_type, status, booking_date, promised_date,
                   ready_at, party_id, party_name, karigar_id, karigar_name, job_order_number, job_order_status, rate_option, locked_net_weight, invoiced_weight,
                   est_net_weight, est_total, advance_held, seen_run_id, applied_at)
            VALUES (@id, @org, @unit, @version, @number, @otype, @status, @booking, @promised, @ready, @party, @pname, @karigar, @kname, @jnum, @jstatus, @rate,
                    @locked, @invoiced, @estnet, @esttotal, @advance, @run, now())
            ON CONFLICT (order_id) DO UPDATE SET unit_id = EXCLUDED.unit_id, snapshot_version = EXCLUDED.snapshot_version, order_number = EXCLUDED.order_number,
                   order_type = EXCLUDED.order_type, status = EXCLUDED.status, booking_date = EXCLUDED.booking_date, promised_date = EXCLUDED.promised_date,
                   ready_at = EXCLUDED.ready_at, party_id = EXCLUDED.party_id, party_name = EXCLUDED.party_name, karigar_id = EXCLUDED.karigar_id,
                   karigar_name = EXCLUDED.karigar_name, job_order_number = EXCLUDED.job_order_number, job_order_status = EXCLUDED.job_order_status,
                   rate_option = EXCLUDED.rate_option, locked_net_weight = EXCLUDED.locked_net_weight, invoiced_weight = EXCLUDED.invoiced_weight,
                   est_net_weight = EXCLUDED.est_net_weight, est_total = EXCLUDED.est_total, advance_held = EXCLUDED.advance_held,
                   seen_run_id = EXCLUDED.seen_run_id, applied_at = now()
            WHERE o.organization_id = EXCLUDED.organization_id
            """;

        // Newest wins (OP-R2): a consumer writes only a higher version; a re-read (force) also rewrites an equal one.
        private const string OrderNewerSql = $"{OrderUpsert} AND o.snapshot_version < EXCLUDED.snapshot_version RETURNING 1";

        private const string OrderForceSql = $"{OrderUpsert} AND o.snapshot_version <= EXCLUDED.snapshot_version RETURNING 1";

        private const string OrderChildrenSql = """
            DELETE FROM reporting.sales_order_lines WHERE order_id = @id;
            INSERT INTO reporting.sales_order_lines (order_id, line_no, description, category_code, category_id, purity_code, est_net_weight, invoiced)
            SELECT @id, x."lineNo", x.description, x."categoryCode", x."categoryId", x."purityCode", x."estNetWeight", x.invoiced
            FROM jsonb_to_recordset(@lines) AS x("lineNo" int, description text, "categoryCode" text, "categoryId" uuid, "purityCode" text, "estNetWeight" numeric,
                 invoiced boolean);
            DELETE FROM reporting.sales_order_rate_locks WHERE order_id = @id;
            INSERT INTO reporting.sales_order_rate_locks (order_id, purity_code, rate_per_gram, locked_net_weight, invoiced_weight, tolerance_percent)
            SELECT @id, x."purityCode", x."ratePerGram", x."lockedNetWeight", x."invoicedWeight", x."tolerancePercent"
            FROM jsonb_to_recordset(@locks) AS x("purityCode" text, "ratePerGram" numeric, "lockedNetWeight" numeric, "invoicedWeight" numeric, "tolerancePercent" numeric);
            """;

        // A row the run did not see and that was written before the run started is held only in Reporting (OperationalReports.md §1.5);
        // rows written by consumers while the run read the feeds are newer than its start and stay. Lines and tenders cascade.
        private const string SweepSql = """
            WITH a AS (DELETE FROM reporting.sales_documents WHERE organization_id = @org AND seen_run_id IS DISTINCT FROM @run AND applied_at < @started RETURNING 1),
                 b AS (DELETE FROM reporting.purchase_documents WHERE organization_id = @org AND seen_run_id IS DISTINCT FROM @run AND applied_at < @started RETURNING 1),
                 c AS (DELETE FROM reporting.sales_orders WHERE organization_id = @org AND seen_run_id IS DISTINCT FROM @run AND applied_at < @started RETURNING 1),
                 d AS (DELETE FROM reporting.stock_movements WHERE organization_id = @org AND seen_run_id IS DISTINCT FROM @run AND applied_at < @started RETURNING 1),
                 e AS (DELETE FROM reporting.karigar_metal_entries WHERE organization_id = @org AND seen_run_id IS DISTINCT FROM @run AND applied_at < @started RETURNING 1),
                 f AS (DELETE FROM reporting.board_rates WHERE organization_id = @org AND seen_run_id IS DISTINCT FROM @run AND applied_at < @started RETURNING 1),
                 g AS (DELETE FROM reporting.inventory_metals WHERE organization_id = @org AND seen_run_id IS DISTINCT FROM @run AND applied_at < @started RETURNING 1),
                 h AS (DELETE FROM reporting.inventory_purities WHERE organization_id = @org AND seen_run_id IS DISTINCT FROM @run AND applied_at < @started RETURNING 1),
                 i AS (DELETE FROM reporting.inventory_categories WHERE organization_id = @org AND seen_run_id IS DISTINCT FROM @run AND applied_at < @started RETURNING 1),
                 j AS (DELETE FROM reporting.inventory_locations WHERE organization_id = @org AND seen_run_id IS DISTINCT FROM @run AND applied_at < @started RETURNING 1)
            SELECT ((SELECT count(*) FROM a) + (SELECT count(*) FROM b) + (SELECT count(*) FROM c) + (SELECT count(*) FROM d) + (SELECT count(*) FROM e)
                    + (SELECT count(*) FROM f) + (SELECT count(*) FROM g) + (SELECT count(*) FROM h) + (SELECT count(*) FROM i) + (SELECT count(*) FROM j))::int
            """;

        private const string TouchSql = """
            UPDATE reporting.reporting_companies
            SET operational_last_event_at = GREATEST(operational_last_event_at, @occurred),
                operational_status = CASE WHEN operational_status = 'NotLoaded' THEN 'Loading' ELSE operational_status END
            WHERE organization_id = @org
            """;

        private const string TaxRegionsSql = """
            DELETE FROM reporting.tax_regions WHERE organization_id = @org;
            INSERT INTO reporting.tax_regions (organization_id, state_code, name, applied_at)
            SELECT @org, t.c, t.n, now() FROM unnest(@codes, @names) AS t(c, n)
            ON CONFLICT (organization_id, state_code) DO NOTHING;
            """;

        private static readonly CultureInfo Indian = CultureInfo.GetCultureInfo("en-IN");

        public async Task UpsertSalesDocumentAsync(Guid organizationId, SalesDocumentRecordedV1 r, Guid? runId, CancellationToken cancellationToken)
        {
            await using var command = LedgerSql.Command(context, SalesDocumentSql, transaction);
            Common(command, r.DocumentId, organizationId, r.UnitId, r.DocumentType, r.DocumentNumber, r.DocumentDate, r.PostedAt, runId);
            Add(command, "party", NpgsqlDbType.Uuid, r.PartyId);
            Add(command, "pname", NpgsqlDbType.Text, r.PartyName);
            Add(command, "walkin", NpgsqlDbType.Boolean, r.IsWalkIn);
            Add(command, "b2b", NpgsqlDbType.Boolean, r.B2b);
            Add(command, "inter", NpgsqlDbType.Boolean, r.InterState);
            Add(command, "regtype", NpgsqlDbType.Text, r.RegistrationType);
            Add(command, "state", NpgsqlDbType.Text, r.StateCode);
            Add(command, "order", NpgsqlDbType.Text, r.OrderNumber);
            Add(command, "origid", NpgsqlDbType.Uuid, r.OriginalDocumentId);
            Add(command, "orignum", NpgsqlDbType.Text, r.OriginalDocumentNumber);
            Amounts(command, ("metal", r.MetalValue), ("va", r.ValueAddition), ("making", r.Making), ("discount", r.Discount), ("stones", r.Stones),
                ("hallmark", r.Hallmarking), ("service", r.ServiceCharges), ("taxable", r.Taxable), ("cgst", r.Cgst), ("sgst", r.Sgst), ("utgst", r.Utgst),
                ("igst", r.Igst), ("cess", r.Cess), ("round", r.RoundOff), ("total", r.Total), ("gross", r.Lines.Sum(l => l.GrossWeight)),
                ("net", r.Lines.Sum(l => l.NetWeight)), ("fine", r.Lines.Sum(l => l.FineWeight)));
            Add(command, "pieces", NpgsqlDbType.Integer, r.Lines.Sum(l => l.Pieces));
            Add(command, "tenders_text", NpgsqlDbType.Text, TenderSummary(r.Tenders));
            Add(command, "lines", NpgsqlDbType.Jsonb, ReportingFeedJson.Write(r.Lines));
            Add(command, "tenders", NpgsqlDbType.Jsonb, ReportingFeedJson.Write(r.Tenders));
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        public async Task UpsertPurchaseDocumentAsync(Guid organizationId, PurchaseDocumentRecordedV1 r, Guid? runId, CancellationToken cancellationToken)
        {
            await using var command = LedgerSql.Command(context, PurchaseDocumentSql, transaction);
            Common(command, r.DocumentId, organizationId, r.UnitId, r.DocumentType, r.DocumentNumber, r.DocumentDate, r.PostedAt, runId);
            Add(command, "billno", NpgsqlDbType.Text, r.SupplierBillNo);
            Add(command, "due", NpgsqlDbType.Date, r.DueDate);
            Add(command, "party", NpgsqlDbType.Uuid, r.PartyId);
            Add(command, "pname", NpgsqlDbType.Text, r.PartyName);
            Add(command, "b2b", NpgsqlDbType.Boolean, r.B2b);
            Add(command, "inter", NpgsqlDbType.Boolean, r.InterState);
            Add(command, "regtype", NpgsqlDbType.Text, r.RegistrationType);
            Add(command, "state", NpgsqlDbType.Text, r.StateCode);
            Add(command, "treatment", NpgsqlDbType.Text, r.TaxTreatment);
            Add(command, "origid", NpgsqlDbType.Uuid, r.OriginalDocumentId);
            Add(command, "orignum", NpgsqlDbType.Text, r.OriginalDocumentNumber);
            Amounts(command, ("taxable", r.Taxable), ("tax", r.Tax), ("cgst", r.Lines.Sum(l => l.Cgst)), ("sgst", r.Lines.Sum(l => l.Sgst)), ("utgst", r.Lines.Sum(l => l.Utgst)),
                ("igst", r.Lines.Sum(l => l.Igst)), ("cess", r.Lines.Sum(l => l.Cess)), ("round", r.RoundOff), ("total", r.Total),
                ("gross", r.Lines.Sum(l => l.GrossWeight ?? 0m)), ("net", r.Lines.Sum(l => l.NetWeight ?? 0m)), ("fine", r.Lines.Sum(l => l.FineWeight ?? 0m)));
            Add(command, "lines", NpgsqlDbType.Jsonb, ReportingFeedJson.Write(r.Lines));
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        public async Task<bool> UpsertSalesOrderAsync(Guid organizationId, SalesOrderSnapshotV1 r, Guid? runId, bool force, CancellationToken cancellationToken)
        {
            bool written;
            await using (var command = LedgerSql.Command(context, force ? OrderForceSql : OrderNewerSql, transaction))
            {
                Add(command, "id", NpgsqlDbType.Uuid, r.OrderId);
                Add(command, "org", NpgsqlDbType.Uuid, organizationId);
                Add(command, "unit", NpgsqlDbType.Uuid, r.UnitId);
                Add(command, "version", NpgsqlDbType.Bigint, r.SnapshotVersion);
                Add(command, "number", NpgsqlDbType.Text, r.OrderNumber);
                Add(command, "otype", NpgsqlDbType.Text, r.OrderType);
                Add(command, "status", NpgsqlDbType.Text, r.Status);
                Add(command, "booking", NpgsqlDbType.Date, r.BookingDate);
                Add(command, "promised", NpgsqlDbType.Date, r.PromisedDate);
                Add(command, "ready", NpgsqlDbType.TimestampTz, r.ReadyAt?.ToUniversalTime());
                Add(command, "party", NpgsqlDbType.Uuid, r.PartyId);
                Add(command, "pname", NpgsqlDbType.Text, r.PartyName);
                Add(command, "karigar", NpgsqlDbType.Uuid, r.KarigarId);
                Add(command, "kname", NpgsqlDbType.Text, r.KarigarName);
                Add(command, "jnum", NpgsqlDbType.Text, r.JobOrderNumber);
                Add(command, "jstatus", NpgsqlDbType.Text, r.JobOrderStatus);
                Add(command, "rate", NpgsqlDbType.Text, r.RateOption);
                Add(command, "locked", NpgsqlDbType.Numeric, r.RateLocks.Count == 0 ? null : r.RateLocks.Sum(l => l.LockedNetWeight));
                Add(command, "invoiced", NpgsqlDbType.Numeric, r.RateLocks.Count == 0 ? null : r.RateLocks.Sum(l => l.InvoicedWeight));
                Amounts(command, ("estnet", r.EstNetWeight), ("esttotal", r.EstTotal), ("advance", r.AdvanceHeld));
                Add(command, "run", NpgsqlDbType.Uuid, runId);
                written = await command.ExecuteScalarAsync(cancellationToken) is not null;
            }

            if (written)
            {
                await using var children = LedgerSql.Command(context, OrderChildrenSql, transaction);
                Add(children, "id", NpgsqlDbType.Uuid, r.OrderId);
                Add(children, "lines", NpgsqlDbType.Jsonb, ReportingFeedJson.Write(r.Lines));
                Add(children, "locks", NpgsqlDbType.Jsonb, ReportingFeedJson.Write(r.RateLocks));
                await children.ExecuteNonQueryAsync(cancellationToken);
            }
            else if (runId is { } run)
            {
                // The stored order is newer than the page read: it exists at the owner, so the run marks it seen.
                await context.Database.ExecuteSqlAsync(
                    $"UPDATE reporting.sales_orders SET seen_run_id = {run} WHERE order_id = {r.OrderId} AND organization_id = {organizationId}", cancellationToken);
            }

            return written;
        }

        public async Task TouchAsync(Guid organizationId, DateTimeOffset occurredAt, CancellationToken cancellationToken)
        {
            await using var command = LedgerSql.Command(context, TouchSql, transaction);
            Add(command, "org", NpgsqlDbType.Uuid, organizationId);
            Add(command, "occurred", NpgsqlDbType.TimestampTz, occurredAt.ToUniversalTime());
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        public async Task<int> SweepAsync(Guid organizationId, Guid runId, DateTimeOffset startedAt, CancellationToken cancellationToken)
        {
            await using var command = LedgerSql.Command(context, SweepSql, transaction);
            Add(command, "org", NpgsqlDbType.Uuid, organizationId);
            Add(command, "run", NpgsqlDbType.Uuid, runId);
            Add(command, "started", NpgsqlDbType.TimestampTz, startedAt.ToUniversalTime());
            return Convert.ToInt32(await command.ExecuteScalarAsync(cancellationToken), CultureInfo.InvariantCulture);
        }

        public async Task ReplaceTaxRegionsAsync(Guid organizationId, IReadOnlyList<TaxRegionFact> regions, CancellationToken cancellationToken)
        {
            await using var command = LedgerSql.Command(context, TaxRegionsSql, transaction);
            Add(command, "org", NpgsqlDbType.Uuid, organizationId);
            Add(command, "codes", NpgsqlDbType.Array | NpgsqlDbType.Text, regions.Select(r => r.Code).ToArray());
            Add(command, "names", NpgsqlDbType.Array | NpgsqlDbType.Text, regions.Select(r => r.Name).ToArray());
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        /// <summary>The caller's outbox unit of work commits the open transaction when it flushes; commit here only if it is still open.</summary>
        public async Task CommitAsync(CancellationToken cancellationToken)
        {
            if (context.Database.CurrentTransaction is not null)
            {
                await transaction.CommitAsync(cancellationToken);
            }
        }

        public ValueTask DisposeAsync() => transaction.DisposeAsync();

        /// <summary>"Cash 10,000.00; Card 1,73,664.66" – the tender summary of a register row (Indian digit grouping), cut to the column size.</summary>
        private static string? TenderSummary(IReadOnlyList<SalesDocumentTender> tenders)
        {
            if (tenders.Count == 0)
            {
                return null;
            }

            var text = string.Join("; ", tenders.OrderBy(t => t.LineNo).Select(t => $"{t.Mode} {t.Amount.ToString("N2", Indian)}"));
            return text.Length <= ProjectedSalesDocument.TenderSummaryMaxLength ? text : text[..ProjectedSalesDocument.TenderSummaryMaxLength];
        }

        private static void Common(System.Data.Common.DbCommand command, Guid id, Guid org, Guid unit, string type, string number, DateOnly date, DateTimeOffset posted, Guid? runId)
        {
            Add(command, "id", NpgsqlDbType.Uuid, id);
            Add(command, "org", NpgsqlDbType.Uuid, org);
            Add(command, "unit", NpgsqlDbType.Uuid, unit);
            Add(command, "type", NpgsqlDbType.Text, type);
            Add(command, "number", NpgsqlDbType.Text, number);
            Add(command, "date", NpgsqlDbType.Date, date);
            Add(command, "posted", NpgsqlDbType.TimestampTz, posted.ToUniversalTime());
            Add(command, "run", NpgsqlDbType.Uuid, runId);
        }

        private static void Amounts(System.Data.Common.DbCommand command, params (string Name, decimal Value)[] values)
        {
            foreach (var (name, value) in values)
            {
                Add(command, name, NpgsqlDbType.Numeric, value);
            }
        }

        private static void Add(System.Data.Common.DbCommand command, string name, NpgsqlDbType type, object? value) => LedgerSql.Add(command, name, type, value);
    }
}

/// <summary>
/// The company's operational advisory lock (transaction-scoped; OP-R6): consumers take it shared, the operational loader exclusive.
/// Key <c>hashtextextended('reporting-operational:' || company id, 0)</c> – independent of the ledger lock.
/// </summary>
internal static class OperationalLocks
{
    public static Task SharedAsync(ReportingDbContext context, Guid organizationId, CancellationToken cancellationToken) =>
        context.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock_shared(hashtextextended('reporting-operational:' || {organizationId}::text, 0))", cancellationToken);

    public static Task ExclusiveAsync(ReportingDbContext context, Guid organizationId, CancellationToken cancellationToken) =>
        context.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended('reporting-operational:' || {organizationId}::text, 0))", cancellationToken);
}
