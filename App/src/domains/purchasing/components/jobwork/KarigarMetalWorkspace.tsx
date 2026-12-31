import { PlusOutlined } from '@ant-design/icons';
import { Button, Card, Descriptions, Drawer, Select, Switch, Tabs } from 'antd';
import { useState } from 'react';
import { useAuth } from '@/domains/authentication/hooks/authContext';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { DataTable, applyQueryToExport, describeCriteria, useClientTable, useTableExport, useTableQuery } from '@/shared/components/data-table';
import { LoadError } from '@/shared/components/LoadError';
import { useAsyncData } from '@/shared/hooks/useAsyncData';
import { useDrawerSize } from '@/shared/layout/useViewport';
import { useJobWorkTable } from '../../hooks/useJobWorkTable';
import { JobWorkPermissions, formatFine, type KarigarBalance, type KarigarLedgerRow, type MetalSettlementSummary } from '../../models/jobWorkModels';
import { formatMoney } from '../../models/purchasingModels';
import { jobWorkFormService, karigarMetalService, metalSettlementService } from '../../services/jobWorkService';
import { BALANCE_COLUMNS, LEDGER_COLUMNS, SETTLEMENT_COLUMNS } from './jobWorkColumns';
import { MetalSettlementDrawer } from './MetalSettlementDrawer';

/** One karigar's ledger of one metal in one branch, with the opening and closing fine balance; exported through the audited endpoint. */
function LedgerDrawer({ balance, onClose }: { readonly balance: KarigarBalance; readonly onClose: () => void }) {
  const ledger = useAsyncData((signal) => karigarMetalService.ledger(balance.partyId, balance.unitId, balance.metalId, signal),
    [balance.partyId, balance.unitId, balance.metalId]);
  const { query, setQuery, reset } = useTableQuery({ pageSize: 50 });
  const { page } = useClientTable(ledger.state.data?.rows, LEDGER_COLUMNS, query);
  const exporter = useTableExport({
    title: `Karigar metal ledger ${balance.partyName} (${balance.metalCode ?? ''})`, fileName: 'purchasing-karigar-ledger', columns: LEDGER_COLUMNS,
    criteria: describeCriteria(query, LEDGER_COLUMNS),
    fetchRows: async () => applyQueryToExport(await karigarMetalService.exportLedger(balance.partyId, balance.unitId, balance.metalId), LEDGER_COLUMNS, query),
    generatedBy: useAuth().session?.claims.displayName ?? '', enabled: usePermissions().has(JobWorkPermissions.metalExport),
  });
  const l = ledger.state.data;
  return (
    <Drawer open title={`${balance.partyName} · ${balance.metalCode ?? ''} metal ledger`} onClose={onClose} size={useDrawerSize(1100)} destroyOnHidden>
      {ledger.state.phase === 'failed' && !l
        ? <LoadError error={ledger.state.error} onRetry={() => void ledger.reload()} />
        : (
          <div className="flex flex-col gap-4">
            <Descriptions size="small" bordered column={{ xs: 1, md: 3 }}>
              <Descriptions.Item label="Opening">{l ? formatFine(l.openingBalance) : '—'}</Descriptions.Item>
              <Descriptions.Item label="Closing">{l ? formatFine(l.closingBalance) : '—'}</Descriptions.Item>
              <Descriptions.Item label="Owed value">{balance.owedValue > 0 ? formatMoney(balance.owedValue) : '—'}</Descriptions.Item>
            </Descriptions>
            <DataTable<KarigarLedgerRow> rowKey={(r) => r.id} columns={LEDGER_COLUMNS} page={page} loading={ledger.state.phase === 'loading'} query={query}
              onQueryChange={setQuery} onReset={reset} exporter={exporter} searchPlaceholder="Search document" scrollX={1000} emptyText="No movements." />
          </div>
        )}
    </Drawer>
  );
}

/** The balances of the chosen branch (all when none), searched and sorted in the browser; exported through the audited endpoint. */
function useBalancesTable(unitId: string | null, includeZero: boolean, version: number) {
  const balances = useAsyncData((signal) => karigarMetalService.balances(unitId, includeZero, signal), [unitId, includeZero, version]);
  const { query, setQuery, reset } = useTableQuery({ pageSize: 50 });
  const { page } = useClientTable(balances.state.data, BALANCE_COLUMNS, query);
  const exporter = useTableExport({
    title: 'Karigar metal balances', fileName: 'purchasing-karigar-metal-balances', columns: BALANCE_COLUMNS, criteria: describeCriteria(query, BALANCE_COLUMNS),
    fetchRows: async () => applyQueryToExport(await karigarMetalService.exportBalances(unitId, includeZero), BALANCE_COLUMNS, query),
    generatedBy: useAuth().session?.claims.displayName ?? '', enabled: usePermissions().has(JobWorkPermissions.metalExport),
  });
  return { balances, query, setQuery, reset, page, exporter };
}

interface FiltersProps {
  readonly unitId: string | null;
  readonly onUnit: (unitId: string | null) => void;
  readonly includeZero: boolean;
  readonly onIncludeZero: (value: boolean) => void;
}

/** Branch (all when none) and whether settled karigars are listed. */
function BalanceFilters({ unitId, onUnit, includeZero, onIncludeZero }: FiltersProps) {
  const options = useAsyncData((signal) => jobWorkFormService.options(signal), []);
  return (
    <span className="flex flex-wrap items-center gap-3">
      <Select allowClear placeholder="All branches" style={{ width: 220 }} value={unitId ?? undefined} onChange={(v) => onUnit(v ?? null)}
        options={(options.state.data?.branches ?? []).map((b) => ({ value: b.id, label: `${b.code} · ${b.name}` }))} />
      <span className="flex items-center gap-2"><Switch size="small" checked={includeZero} onChange={onIncludeZero} /> Show settled karigars</span>
    </span>
  );
}

/** Karigar metal balances (KarigarJobWork.md §2.4): Dr = metal with the karigar, Cr = metal owed to the karigar (valued); a row opens the ledger. */
function BalancesTab({ version }: { readonly version: number }) {
  const [unitId, setUnitId] = useState<string | null>(null);
  const [includeZero, setIncludeZero] = useState(false);
  const [opened, setOpened] = useState<KarigarBalance | null>(null);
  const { balances, query, setQuery, reset, page, exporter } = useBalancesTable(unitId, includeZero, version);
  const toolbar = <BalanceFilters unitId={unitId} onUnit={setUnitId} includeZero={includeZero} onIncludeZero={setIncludeZero} />;
  return (
    <>
      {balances.state.phase === 'failed' && !balances.state.data
        ? <LoadError error={balances.state.error} onRetry={() => void balances.reload()} />
        : <DataTable<KarigarBalance> rowKey={(r) => `${r.unitId}:${r.partyId}:${r.metalId}`} columns={BALANCE_COLUMNS} page={page}
            loading={balances.state.phase === 'loading'} query={query} onQueryChange={setQuery} onReset={reset} exporter={exporter} onRowClick={setOpened}
            toolbarExtra={toolbar} searchPlaceholder="Search karigar" scrollX={900} emptyText="No metal with karigars." />}
      {opened && <LedgerDrawer balance={opened} onClose={() => setOpened(null)} />}
    </>
  );
}

/** Fine-gold settlements (KarigarJobWork.md §2.1): owed metal paid with metal from stock; new ones also from the payment modal. */
function SettlementsTab({ version, onChanged }: { readonly version: number; readonly onChanged: () => void }) {
  const [opened, setOpened] = useState<{ readonly id: string | null } | null>(null);
  const table = useJobWorkTable<MetalSettlementSummary>({ title: 'Fine-gold settlements', fileName: 'purchasing-metal-settlements', columns: SETTLEMENT_COLUMNS,
    ...metalSettlementService }, JobWorkPermissions.metalExport, version);
  const toolbar = usePermissions().has(JobWorkPermissions.metalSettle)
    ? <Button type="primary" icon={<PlusOutlined />} onClick={() => setOpened({ id: null })}>New settlement</Button> : null;
  return (
    <>
      {table.list.state.phase === 'failed' && !table.list.state.data
        ? <LoadError error={table.list.state.error} onRetry={() => void table.list.reload()} />
        : <DataTable<MetalSettlementSummary> rowKey={(r) => r.id} columns={SETTLEMENT_COLUMNS} page={table.list.state.data} loading={table.list.state.phase === 'loading'}
            query={table.query} onQueryChange={table.setQuery} onReset={table.reset} exporter={table.exporter} onRowClick={(r) => setOpened({ id: r.id })}
            toolbarExtra={toolbar} searchPlaceholder="Search settlement or karigar" scrollX={1300} emptyText="No settlements." />}
      {opened && <MetalSettlementDrawer key={opened.id ?? 'new'} settlementId={opened.id} onClose={() => setOpened(null)} onChanged={onChanged}
        onOpen={(id) => setOpened({ id })} />}
    </>
  );
}

/** Karigar metal: the balances with their ledgers, and the fine-gold settlements; a settlement reloads both. */
export function KarigarMetalWorkspace() {
  const [version, setVersion] = useState(0);
  const items = [
    { key: 'balances', label: 'Balances', children: <BalancesTab version={version} /> },
    { key: 'settlements', label: 'Settlements', children: <SettlementsTab version={version} onChanged={() => setVersion((v) => v + 1)} /> },
  ];
  return <Card><Tabs items={items} /></Card>;
}
