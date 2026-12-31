using NpgsqlTypes;
using Nexora.Contracts.IntegrationEvents.Inventory;
using Nexora.Contracts.IntegrationEvents.Purchasing;
using Nexora.Contracts.IntegrationEvents.Reporting;
using Nexora.Reporting.Domain.Companies;

namespace Nexora.Reporting.Infrastructure.Persistence;

/// <summary>
/// C12b set-based SQL (Phase4_Database_Design.md §26.6–§26.9): stock movements and karigar entries (immutable records, one feed record per
/// document, expanded by <c>jsonb_to_recordset</c>), board rates and the Inventory reference copies. Every statement writes only rows of the
/// record's company and stamps the run's mark. Author: admin@nexroa.com · © 2026 NEXORA.
/// </summary>
public sealed partial class OperationalProjectionWriter
{
    private sealed partial class Scope
    {
        // Immutable movements: a re-read rewrites a damaged row (E-C12 as built: ON CONFLICT DO UPDATE instead of DO NOTHING, so a repair works).
        private const string MovementsSql = """
            INSERT INTO reporting.stock_movements AS m (movement_id, organization_id, unit_id, document_id, document_type, document_number, line_no, movement_type,
                   business_date, occurred_at, piece_id, tag_number, lot_id, lot_number, metal_id, category_id, purity_id, from_location_id, to_location_id, pieces,
                   gross_weight, net_weight, fine_weight, cost_value, valuation_method, seen_run_id, applied_at)
            SELECT x."movementId", @org, COALESCE(x."unitId", @unit), @doc, @type, @number, x."lineNo", x."movementType", @date, COALESCE(x."occurredAt", @occurred),
                   x."pieceId", x."tagNumber", x."lotId", x."lotNumber", x."metalId", x."categoryId", x."purityId", x."fromLocationId", x."toLocationId", x.pieces,
                   x."grossWeight", x."netWeight", x."fineWeight", x."costValue", COALESCE(x."valuationMethod", 'Specific'), @run, now()
            FROM jsonb_to_recordset(@lines) AS x("movementId" uuid, "unitId" uuid, "lineNo" int, "movementType" text, "occurredAt" timestamptz, "pieceId" uuid,
                   "tagNumber" text, "lotId" uuid, "lotNumber" text, "metalId" uuid, "categoryId" uuid, "purityId" uuid, "fromLocationId" uuid, "toLocationId" uuid,
                   pieces int, "grossWeight" numeric, "netWeight" numeric, "fineWeight" numeric, "costValue" numeric, "valuationMethod" text)
            WHERE x."movementId" IS NOT NULL
            ON CONFLICT (movement_id) DO UPDATE SET unit_id = EXCLUDED.unit_id, document_id = EXCLUDED.document_id, document_type = EXCLUDED.document_type,
                   document_number = EXCLUDED.document_number, line_no = EXCLUDED.line_no, movement_type = EXCLUDED.movement_type, business_date = EXCLUDED.business_date,
                   occurred_at = EXCLUDED.occurred_at, piece_id = EXCLUDED.piece_id, tag_number = EXCLUDED.tag_number, lot_id = EXCLUDED.lot_id,
                   lot_number = EXCLUDED.lot_number, metal_id = EXCLUDED.metal_id, category_id = EXCLUDED.category_id, purity_id = EXCLUDED.purity_id,
                   from_location_id = EXCLUDED.from_location_id, to_location_id = EXCLUDED.to_location_id, pieces = EXCLUDED.pieces,
                   gross_weight = EXCLUDED.gross_weight, net_weight = EXCLUDED.net_weight, fine_weight = EXCLUDED.fine_weight, cost_value = EXCLUDED.cost_value,
                   valuation_method = EXCLUDED.valuation_method, seen_run_id = EXCLUDED.seen_run_id, applied_at = now()
            WHERE m.organization_id = EXCLUDED.organization_id;
            SELECT EXISTS (
              SELECT 1 FROM reporting.stock_movements m
              WHERE m.document_id = @doc AND m.organization_id = @org
                AND (NOT EXISTS (SELECT 1 FROM reporting.inventory_categories c WHERE c.id = m.category_id AND c.organization_id = @org)
                  OR NOT EXISTS (SELECT 1 FROM reporting.inventory_purities p WHERE p.id = m.purity_id AND p.organization_id = @org)
                  OR (m.metal_id IS NOT NULL AND NOT EXISTS (SELECT 1 FROM reporting.inventory_metals x WHERE x.id = m.metal_id AND x.organization_id = @org))
                  OR (m.from_location_id IS NOT NULL AND NOT EXISTS (SELECT 1 FROM reporting.inventory_locations l WHERE l.id = m.from_location_id AND l.organization_id = @org))
                  OR (m.to_location_id IS NOT NULL AND NOT EXISTS (SELECT 1 FROM reporting.inventory_locations l WHERE l.id = m.to_location_id AND l.organization_id = @org))));
            """;

        private const string KarigarSql = """
            INSERT INTO reporting.karigar_metal_entries AS e (entry_id, organization_id, unit_id, party_id, metal_id, entry_date, document_type, document_id,
                   document_number, debit_weight, credit_weight, owed_value_change, created_at, seen_run_id, applied_at)
            SELECT x."entryId", @org, x."unitId", x."partyId", x."metalId", x."entryDate", @type, @doc, @number, x."debitWeight", x."creditWeight",
                   x."owedValueChange", x."createdAt", @run, now()
            FROM jsonb_to_recordset(@entries) AS x("entryId" uuid, "unitId" uuid, "partyId" uuid, "metalId" uuid, "entryDate" date, "debitWeight" numeric,
                   "creditWeight" numeric, "owedValueChange" numeric, "createdAt" timestamptz)
            ON CONFLICT (entry_id) DO UPDATE SET unit_id = EXCLUDED.unit_id, party_id = EXCLUDED.party_id, metal_id = EXCLUDED.metal_id,
                   entry_date = EXCLUDED.entry_date, document_type = EXCLUDED.document_type, document_id = EXCLUDED.document_id,
                   document_number = EXCLUDED.document_number, debit_weight = EXCLUDED.debit_weight, credit_weight = EXCLUDED.credit_weight,
                   owed_value_change = EXCLUDED.owed_value_change, created_at = EXCLUDED.created_at, seen_run_id = EXCLUDED.seen_run_id, applied_at = now()
            WHERE e.organization_id = EXCLUDED.organization_id
            """;

        private const string BoardRateSql = """
            INSERT INTO reporting.board_rates AS r (rate_id, organization_id, metal_id, purity_id, purity_code, rate_date, effective_at, rate_per_gram, source,
                   approved_by, last_event_at, seen_run_id, applied_at)
            VALUES (@id, @org, @metal, @purity, @code, @date, @effective, @rate, @source, @approved, @occurred, @run, now())
            ON CONFLICT (rate_id) DO UPDATE SET metal_id = EXCLUDED.metal_id, purity_id = EXCLUDED.purity_id, purity_code = EXCLUDED.purity_code,
                   rate_date = EXCLUDED.rate_date, effective_at = EXCLUDED.effective_at, rate_per_gram = EXCLUDED.rate_per_gram, source = EXCLUDED.source,
                   approved_by = EXCLUDED.approved_by, last_event_at = GREATEST(r.last_event_at, EXCLUDED.last_event_at), seen_run_id = EXCLUDED.seen_run_id,
                   applied_at = now()
            WHERE r.organization_id = EXCLUDED.organization_id
            """;

        private const string MetalSql = """
            INSERT INTO reporting.inventory_metals AS t (id, organization_id, code, name, active, last_event_at, seen_run_id, applied_at)
            VALUES (@id, @org, @code, @name, @active, now(), @run, now())
            ON CONFLICT (id) DO UPDATE SET code = EXCLUDED.code, name = EXCLUDED.name, active = EXCLUDED.active, last_event_at = now(),
                   seen_run_id = EXCLUDED.seen_run_id, applied_at = now()
            WHERE t.organization_id = EXCLUDED.organization_id
            """;

        private const string PuritySql = """
            INSERT INTO reporting.inventory_purities AS t (id, organization_id, metal_id, code, name, purity_percent, is_basis, sort_order, active, last_event_at,
                   seen_run_id, applied_at)
            VALUES (@id, @org, @metal, @code, @name, @percent, @basis, @sort, @active, now(), @run, now())
            ON CONFLICT (id) DO UPDATE SET metal_id = EXCLUDED.metal_id, code = EXCLUDED.code, name = EXCLUDED.name, purity_percent = EXCLUDED.purity_percent,
                   is_basis = EXCLUDED.is_basis, sort_order = EXCLUDED.sort_order, active = EXCLUDED.active, last_event_at = now(),
                   seen_run_id = EXCLUDED.seen_run_id, applied_at = now()
            WHERE t.organization_id = EXCLUDED.organization_id
            """;

        private const string CategorySql = """
            INSERT INTO reporting.inventory_categories AS t (id, organization_id, code, name, kind, hsn_code, active, main_category_id, main_category_code,
                   main_category_name, main_category_sort_order, last_event_at, seen_run_id, applied_at)
            VALUES (@id, @org, @code, @name, @kind, @hsn, @active, @main, @main_code, @main_name, @main_sort, now(), @run, now())
            ON CONFLICT (id) DO UPDATE SET code = EXCLUDED.code, name = EXCLUDED.name, kind = EXCLUDED.kind, hsn_code = EXCLUDED.hsn_code, active = EXCLUDED.active,
                   main_category_id = EXCLUDED.main_category_id, main_category_code = EXCLUDED.main_category_code, main_category_name = EXCLUDED.main_category_name,
                   main_category_sort_order = EXCLUDED.main_category_sort_order,
                   last_event_at = now(), seen_run_id = EXCLUDED.seen_run_id, applied_at = now()
            WHERE t.organization_id = EXCLUDED.organization_id
            """;

        // Newest wins: an event older than the stored row (a re-read stamps the read time) changes nothing; the name and the main category are kept (the re-read brings them).
        private const string CategoryChangeSql = """
            INSERT INTO reporting.inventory_categories AS t (id, organization_id, code, name, kind, hsn_code, active, last_event_at, seen_run_id, applied_at)
            VALUES (@id, @org, @code, @code, @kind, @hsn, @active, @occurred, NULL, now())
            ON CONFLICT (id) DO UPDATE SET code = EXCLUDED.code, kind = EXCLUDED.kind, hsn_code = EXCLUDED.hsn_code, active = EXCLUDED.active,
                   last_event_at = EXCLUDED.last_event_at, applied_at = now()
            WHERE t.organization_id = EXCLUDED.organization_id AND t.last_event_at < EXCLUDED.last_event_at
            """;

        private const string LocationSql = """
            INSERT INTO reporting.inventory_locations AS t (id, organization_id, unit_id, code, name, location_type, party_id, active, last_event_at, seen_run_id, applied_at)
            VALUES (@id, @org, @unit, @code, @name, @ltype, @party, @active, now(), @run, now())
            ON CONFLICT (id) DO UPDATE SET unit_id = EXCLUDED.unit_id, code = EXCLUDED.code, name = EXCLUDED.name, location_type = EXCLUDED.location_type,
                   party_id = EXCLUDED.party_id, active = EXCLUDED.active, last_event_at = now(), seen_run_id = EXCLUDED.seen_run_id, applied_at = now()
            WHERE t.organization_id = EXCLUDED.organization_id
            """;

        // Merges the kind into the comma list (cut to the column size) and keeps the latest request time (X13 rule).
        private static readonly string ResyncSql = $"""
            UPDATE reporting.reporting_companies
            SET operational_resync_requested = CASE
                    WHEN COALESCE(operational_resync_requested, '') = '' THEN @kind
                    WHEN @kind = ANY(string_to_array(operational_resync_requested, ',')) THEN operational_resync_requested
                    ELSE left(operational_resync_requested || ',' || @kind, {ReportingCompany.OperationalResyncMaxLength}) END,
                operational_resync_requested_at = GREATEST(operational_resync_requested_at, @at)
            WHERE organization_id = @org
            """;

        public async Task<bool> UpsertStockMovementsAsync(Guid organizationId, StockMovementRecordedV1 record, Guid? runId, CancellationToken cancellationToken)
        {
            await using var command = LedgerSql.Command(context, MovementsSql, transaction);
            Add(command, "org", NpgsqlDbType.Uuid, organizationId);
            Add(command, "unit", NpgsqlDbType.Uuid, record.UnitId);
            Add(command, "doc", NpgsqlDbType.Uuid, record.DocumentId);
            Add(command, "type", NpgsqlDbType.Text, record.DocumentType);
            Add(command, "number", NpgsqlDbType.Text, record.DocumentNumber);
            Add(command, "date", NpgsqlDbType.Date, record.BusinessDate);
            Add(command, "occurred", NpgsqlDbType.TimestampTz, record.OccurredAt.ToUniversalTime());
            Add(command, "run", NpgsqlDbType.Uuid, runId);
            Add(command, "lines", NpgsqlDbType.Jsonb, ReportingFeedJson.Write(record.Movements));
            return await command.ExecuteScalarAsync(cancellationToken) is true;
        }

        public async Task UpsertKarigarEntriesAsync(Guid organizationId, KarigarMetalEntriesRecordedV1 record, Guid? runId, CancellationToken cancellationToken)
        {
            await using var command = LedgerSql.Command(context, KarigarSql, transaction);
            Add(command, "org", NpgsqlDbType.Uuid, organizationId);
            Add(command, "doc", NpgsqlDbType.Uuid, record.DocumentId);
            Add(command, "type", NpgsqlDbType.Text, record.DocumentType);
            Add(command, "number", NpgsqlDbType.Text, record.DocumentNumber);
            Add(command, "run", NpgsqlDbType.Uuid, runId);
            Add(command, "entries", NpgsqlDbType.Jsonb, ReportingFeedJson.Write(record.Entries));
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        public async Task UpsertBoardRateAsync(Guid organizationId, BoardRateChangedV1 record, Guid? runId, CancellationToken cancellationToken)
        {
            await using var command = LedgerSql.Command(context, BoardRateSql, transaction);
            Add(command, "id", NpgsqlDbType.Uuid, record.RateId);
            Add(command, "org", NpgsqlDbType.Uuid, organizationId);
            Add(command, "metal", NpgsqlDbType.Uuid, record.MetalId);
            Add(command, "purity", NpgsqlDbType.Uuid, record.PurityId);
            Add(command, "code", NpgsqlDbType.Text, record.PurityCode);
            Add(command, "date", NpgsqlDbType.Date, record.RateDate);
            Add(command, "effective", NpgsqlDbType.TimestampTz, record.EffectiveAt.ToUniversalTime());
            Add(command, "rate", NpgsqlDbType.Numeric, record.RatePerGram);
            Add(command, "source", NpgsqlDbType.Text, record.Source);
            Add(command, "approved", NpgsqlDbType.Text, record.ApprovedBy);
            Add(command, "occurred", NpgsqlDbType.TimestampTz, record.OccurredAt.ToUniversalTime());
            Add(command, "run", NpgsqlDbType.Uuid, runId);
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        public async Task UpsertMetalAsync(Guid organizationId, InventoryMetalRecordV1 record, Guid? runId, CancellationToken cancellationToken)
        {
            await using var command = Reference(MetalSql, organizationId, record.Id, record.Code, record.Active, runId);
            Add(command, "name", NpgsqlDbType.Text, record.Name);
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        public async Task UpsertPurityAsync(Guid organizationId, InventoryPurityRecordV1 record, Guid? runId, CancellationToken cancellationToken)
        {
            await using var command = Reference(PuritySql, organizationId, record.Id, record.Code, record.Active, runId);
            Add(command, "name", NpgsqlDbType.Text, record.Name);
            Add(command, "metal", NpgsqlDbType.Uuid, record.MetalId);
            Add(command, "percent", NpgsqlDbType.Numeric, record.PurityPercent);
            Add(command, "basis", NpgsqlDbType.Boolean, record.IsRateBasis);
            Add(command, "sort", NpgsqlDbType.Integer, record.SortOrder);
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        public async Task UpsertCategoryAsync(Guid organizationId, InventoryCategoryRecordV1 record, Guid? runId, CancellationToken cancellationToken)
        {
            await using var command = Reference(CategorySql, organizationId, record.Id, record.Code, record.Active, runId);
            Add(command, "name", NpgsqlDbType.Text, record.Name);
            Add(command, "kind", NpgsqlDbType.Text, record.Kind);
            Add(command, "hsn", NpgsqlDbType.Text, record.HsnCode);
            Add(command, "main", NpgsqlDbType.Uuid, record.MainCategoryId);
            Add(command, "main_code", NpgsqlDbType.Text, record.MainCategoryCode);
            Add(command, "main_name", NpgsqlDbType.Text, record.MainCategoryName);
            Add(command, "main_sort", NpgsqlDbType.Integer, record.MainCategorySortOrder);
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        public async Task UpsertLocationAsync(Guid organizationId, InventoryLocationRecordV1 record, Guid? runId, CancellationToken cancellationToken)
        {
            await using var command = Reference(LocationSql, organizationId, record.Id, record.Code, record.Active, runId);
            Add(command, "name", NpgsqlDbType.Text, record.Name);
            Add(command, "unit", NpgsqlDbType.Uuid, record.UnitId);
            Add(command, "ltype", NpgsqlDbType.Text, record.LocationType);
            Add(command, "party", NpgsqlDbType.Uuid, record.PartyId);
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        public async Task ApplyCategoryChangeAsync(Guid organizationId, ItemCategoryChangedV1 change, CancellationToken cancellationToken)
        {
            await using var command = Reference(CategoryChangeSql, organizationId, change.CategoryId, change.Code, change.Active, null);
            Add(command, "kind", NpgsqlDbType.Text, change.Kind);
            Add(command, "hsn", NpgsqlDbType.Text, change.HsnCode);
            Add(command, "occurred", NpgsqlDbType.TimestampTz, change.OccurredAt.ToUniversalTime());
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        public async Task RequestResyncAsync(Guid organizationId, string kind, DateTimeOffset at, CancellationToken cancellationToken)
        {
            await using var command = LedgerSql.Command(context, ResyncSql, transaction);
            Add(command, "org", NpgsqlDbType.Uuid, organizationId);
            Add(command, "kind", NpgsqlDbType.Text, kind);
            Add(command, "at", NpgsqlDbType.TimestampTz, at.ToUniversalTime());
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        private System.Data.Common.DbCommand Reference(string sql, Guid organizationId, Guid id, string code, bool active, Guid? runId)
        {
            var command = LedgerSql.Command(context, sql, transaction);
            Add(command, "id", NpgsqlDbType.Uuid, id);
            Add(command, "org", NpgsqlDbType.Uuid, organizationId);
            Add(command, "code", NpgsqlDbType.Text, code);
            Add(command, "active", NpgsqlDbType.Boolean, active);
            Add(command, "run", NpgsqlDbType.Uuid, runId);
            return command;
        }
    }
}
