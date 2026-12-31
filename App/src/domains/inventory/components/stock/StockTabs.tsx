import { PrinterOutlined } from '@ant-design/icons';
import { Button, Descriptions } from 'antd';
import { useState } from 'react';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { DataTable } from '@/shared/components/data-table';
import { LoadError } from '@/shared/components/LoadError';
import { useAction } from '@/shared/hooks/useAction';
import { useAsyncData } from '@/shared/hooks/useAsyncData';
import { InventoryListTable } from '../InventoryList';
import { useStockServerTable } from '../../hooks/useStockTables';
import { StockPermissions, formatMoney, formatWeight, type StockLot, type StockPiece, type StockSummaryRow } from '../../models/stockModels';
import { stockService } from '../../services/stockService';
import { lotColumns, pieceColumns, summaryColumns } from './stockColumns';
import { printTagLabels } from './tagLabels';

interface TabProps {
  readonly unitId: string | null;
  readonly canSeeCost: boolean;
}

/** Pieces (server paging, filters by status, search on tag / description); selected pieces print as tag labels. */
export function PiecesTab({ unitId, canSeeCost, onOpen, version }: TabProps & { readonly onOpen: (pieceId: string) => void; readonly version: number }) {
  const columns = pieceColumns(canSeeCost);
  const table = useStockServerTable<StockPiece>({ title: 'Stock pieces', fileName: 'inventory-pieces', columns,
    load: (q, s) => stockService.pieces(q, unitId, s), exportRows: (q) => stockService.exportPieces(q, unitId), deps: [unitId, version] });
  const [selected, setSelected] = useState<string[]>([]);
  const { run, busy } = useAction();
  const canPrint = usePermissions().has(StockPermissions.tagPrint);
  const print = () => void run(async () => printTagLabels(await stockService.labels(selected)));
  const extra = canPrint && <Button icon={<PrinterOutlined />} disabled={selected.length === 0} loading={busy} onClick={print}>Print labels ({selected.length})</Button>;
  if (table.list.state.phase === 'failed' && !table.list.state.data) return <LoadError error={table.list.state.error} onRetry={() => void table.list.reload()} />;
  return (
    <DataTable<StockPiece> rowKey={(p) => p.id} columns={columns} page={table.list.state.data} loading={table.list.state.phase === 'loading'} query={table.query}
      onQueryChange={table.setQuery} onReset={table.reset} exporter={table.exporter} onRowClick={(p) => onOpen(p.id)} toolbarExtra={extra}
      selection={{ selectedKeys: selected, onChange: setSelected }} searchPlaceholder="Search tag no. or description" scrollX={1100} emptyText="No pieces." />
  );
}

/** Lots: untagged jewellery (own cost) and metal (company pool), with their open weights. */
export function LotsTab({ unitId, canSeeCost, version }: TabProps & { readonly version: number }) {
  const columns = lotColumns(canSeeCost);
  const table = useStockServerTable<StockLot>({ title: 'Stock lots', fileName: 'inventory-lots', columns,
    load: (q, s) => stockService.lots(q, unitId, s), exportRows: (q) => stockService.exportLots(q, unitId), deps: [unitId, version] });
  if (table.list.state.phase === 'failed' && !table.list.state.data) return <LoadError error={table.list.state.error} onRetry={() => void table.list.reload()} />;
  return (
    <DataTable<StockLot> rowKey={(l) => l.id} columns={columns} page={table.list.state.data} loading={table.list.state.phase === 'loading'} query={table.query}
      onQueryChange={table.setQuery} onReset={table.reset} exporter={table.exporter} searchPlaceholder="Search lot no." scrollX={1000} emptyText="No lots." />
  );
}

function useSummary(unitId: string | null, version: number) {
  return useAsyncData(async (signal) => {
    const [rows, pools] = await Promise.all([stockService.summary(unitId, signal), stockService.pools(signal)]);
    return { rows: rows.map((r, i) => ({ ...r, id: `${r.locationId}-${r.categoryCode}-${r.purityCode}-${i}` })), pools };
  }, [unitId, version]);
}

/** Stock per location, category and karat (equals the ledger) and the metal pools (average cost per fine gram). */
export function SummaryTab({ unitId, canSeeCost, version }: TabProps & { readonly version: number }) {
  const { state, reload } = useSummary(unitId, version);
  const pools = state.data?.pools ?? [];
  return (
    <div className="flex flex-col gap-4">
      {pools.length > 0 && (
        <Descriptions size="small" bordered column={1} title="Metal pools">
          {pools.map((p) => <Descriptions.Item key={p.metalId} label={p.metalCode}>{formatWeight(p.fineWeight)} fine{canSeeCost ? ` · ${formatMoney(p.value)} · ${formatMoney(p.averageRatePerFineGram)} per fine g` : ''}</Descriptions.Item>)}
        </Descriptions>
      )}
      <InventoryListTable<StockSummaryRow & { readonly id: string }> rows={state.data?.rows} state={state} onRetry={() => void reload()} columns={summaryColumns(canSeeCost)}
        title="Stock summary" fileName="inventory-stock-summary" exportRows={() => stockService.exportSummary(unitId).then((r) => ({ ...r, rows: r.rows.map((x, i) => ({ ...x, id: String(i) })) }))}
        emptyText="No stock." />
    </div>
  );
}
