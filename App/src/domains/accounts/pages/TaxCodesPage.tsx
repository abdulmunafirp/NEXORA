import { ImportOutlined, PlusOutlined } from '@ant-design/icons';
import { App, Button, Card, Popconfirm, Skeleton, Space, Tabs } from 'antd';
import { useState, type ReactNode } from 'react';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { ScreenHelpButton } from '@/domains/help/components/ScreenHelpButton';
import { DataTable, type DataColumn } from '@/shared/components/data-table';
import { LoadError } from '@/shared/components/LoadError';
import { PageHeader } from '@/shared/components/PageHeader';
import { useAction } from '@/shared/hooks/useAction';
import type { AsyncData } from '@/shared/hooks/useAsyncData';
import { AccountingContextNotice } from '../components/AccountingContextNotice';
import { HsnCodeDrawer } from '../components/tax/HsnCodeDrawer';
import { HSN_COLUMNS, REGION_COLUMNS, TAX_CODE_COLUMNS } from '../components/tax/taxColumns';
import { TaxCodeDrawer } from '../components/tax/TaxCodeDrawer';
import { TaxTestPanel } from '../components/tax/TaxTestPanel';
import { useAccountingContext } from '../hooks/useChartData';
import { useClientList, useTaxCatalogue, useTaxReference } from '../hooks/useTaxData';
import { AccountsPermissions } from '../models/accountsPermissions';
import type { AccountingContext } from '../models/chartModels';
import type { HsnCode, TaxCode, TaxRegion } from '../models/taxModels';
import { taxService } from '../services/taxService';

/** Accounts → Tax codes: codes with rate history, HSN / SAC codes, states and the test panel (TaxConfiguration.md §1.2–§1.5). */
export default function TaxCodesPage() {
  const { state, reload } = useAccountingContext();
  const body = () => {
    if (state.phase === 'failed' && !state.data) return <LoadError error={state.error} onRetry={() => void reload()} />;
    if (!state.data) return <Skeleton active paragraph={{ rows: 8 }} />;
    return <TaxCodesWorkspace context={state.data} />;
  };
  return (
    <div className="flex flex-col gap-6">
      <PageHeader title="Tax codes" titleExtra={<ScreenHelpButton />} subtitle="GST rates with their history, HSN / SAC codes and states. Rates are data: change them here when the law changes." />
      {body()}
    </div>
  );
}

interface ListTableProps<T> {
  readonly rows: readonly T[] | undefined;
  readonly state: AsyncData<unknown>;
  readonly onRetry: () => void;
  readonly columns: readonly DataColumn<T>[];
  readonly title: string;
  readonly fileName: string;
  readonly onRowClick?: ((row: T) => void) | undefined;
  readonly toolbarExtra?: ReactNode;
  readonly emptyText: string;
}

function ListTable<T extends { readonly id: string }>({ rows, state, onRetry, columns, title, fileName, onRowClick, toolbarExtra, emptyText }: ListTableProps<T>) {
  const table = useClientList({ rows, columns, title, fileName });
  if (state.phase === 'failed' && !rows) return <LoadError error={state.error} onRetry={onRetry} />;
  return (
    <DataTable<T> rowKey={(r) => r.id} columns={columns} page={table.page} loading={state.phase === 'loading'} query={table.query} onQueryChange={table.setQuery}
      onReset={table.reset} exporter={table.exporter} {...(onRowClick ? { onRowClick } : {})} toolbarExtra={toolbarExtra} scrollX={900} emptyText={emptyText} />
  );
}

/** Copies the GST template; existing codes are skipped. The accountant must check the rates afterwards. */
function ApplyTemplateButton({ onApplied }: { readonly onApplied: () => void }) {
  const { run, busy } = useAction();
  const { modal } = App.useApp();
  const done = (r: { codesCreated: number; hsnCreated: number; codesSkipped: readonly string[]; hsnSkipped: readonly string[] }) => {
    void modal.success({ title: 'GST template applied', content: `${r.codesCreated} tax codes and ${r.hsnCreated} HSN / SAC codes added; ${r.codesSkipped.length + r.hsnSkipped.length} existing codes kept unchanged. Ask your accountant to check every rate against the current GST notifications.` });
    onApplied();
  };
  return (
    <Popconfirm title="Apply the GST template?" description="Adds the standard codes that do not exist yet. Existing codes are never changed." onConfirm={() => void run(() => taxService.applyTemplate()).then((r) => r && done(r))}>
      <Button icon={<ImportOutlined />} loading={busy}>Apply GST template</Button>
    </Popconfirm>
  );
}

type Opened<T> = T | null | undefined;

function useCodeDrawers(reload: () => void) {
  const [code, setCode] = useState<Opened<TaxCode>>(undefined);
  const [hsn, setHsn] = useState<Opened<HsnCode>>(undefined);
  const saved = () => { setCode(undefined); setHsn(undefined); reload(); };
  const changed = (updated: TaxCode) => { setCode(updated); reload(); };
  return { code, setCode, hsn, setHsn, saved, changed };
}

function TaxCodesWorkspace({ context }: { readonly context: AccountingContext }) {
  const catalogue = useTaxCatalogue();
  const reference = useTaxReference();
  const drawers = useCodeDrawers(() => void catalogue.reload());
  if (!context.isFinancialEntity) return <AccountingContextNotice context={context} />;
  const codes = catalogue.state.data?.codes;
  return (
    <>
      <AccountingContextNotice context={context} />
      <Card>
        <Tabs items={[
          { key: 'codes', label: 'Tax codes', children: <CodesTab codes={codes} catalogue={catalogue} onOpen={drawers.setCode} /> },
          { key: 'hsn', label: 'HSN / SAC', children: <HsnTab rows={catalogue.state.data?.hsn} catalogue={catalogue} onOpen={drawers.setHsn} /> },
          { key: 'states', label: 'States', children: <ListTable<TaxRegion> rows={reference.state.data?.regions} state={reference.state} onRetry={() => void reference.reload()} columns={REGION_COLUMNS} title="GST states" fileName="accounts-tax-states" emptyText="No states." /> },
          { key: 'test', label: 'Test panel', children: <TestTab catalogue={catalogue} reference={reference} /> },
        ]} />
      </Card>
      {drawers.code !== undefined && <TaxCodeDrawer code={drawers.code} onClose={() => drawers.setCode(undefined)} onSaved={drawers.saved} onChanged={drawers.changed} />}
      {drawers.hsn !== undefined && <HsnCodeDrawer hsn={drawers.hsn} taxCodes={codes ?? []} onClose={() => drawers.setHsn(undefined)} onSaved={drawers.saved} />}
    </>
  );
}

type Catalogue = ReturnType<typeof useTaxCatalogue>;

function CodesTab({ codes, catalogue, onOpen }: { readonly codes: readonly TaxCode[] | undefined; readonly catalogue: Catalogue; readonly onOpen: (code: TaxCode | null) => void }) {
  const canConfigure = usePermissions().has(AccountsPermissions.taxConfigure);
  const extra = canConfigure && (
    <Space wrap>
      <ApplyTemplateButton onApplied={() => void catalogue.reload()} />
      <Button type="primary" icon={<PlusOutlined />} onClick={() => onOpen(null)}>New tax code</Button>
    </Space>
  );
  return <ListTable<TaxCode> rows={codes} state={catalogue.state} onRetry={() => void catalogue.reload()} columns={TAX_CODE_COLUMNS} title="Tax codes" fileName="accounts-tax-codes" onRowClick={onOpen} toolbarExtra={extra} emptyText="No tax codes yet. Apply the GST template to start." />;
}

function HsnTab({ rows, catalogue, onOpen }: { readonly rows: readonly HsnCode[] | undefined; readonly catalogue: Catalogue; readonly onOpen: (hsn: HsnCode | null) => void }) {
  const extra = usePermissions().has(AccountsPermissions.taxConfigure) && <Button type="primary" icon={<PlusOutlined />} onClick={() => onOpen(null)}>New code</Button>;
  return <ListTable<HsnCode> rows={rows} state={catalogue.state} onRetry={() => void catalogue.reload()} columns={HSN_COLUMNS} title="HSN / SAC codes" fileName="accounts-tax-hsn" onRowClick={onOpen} toolbarExtra={extra} emptyText="No HSN / SAC codes yet." />;
}

function TestTab({ catalogue, reference }: { readonly catalogue: Catalogue; readonly reference: ReturnType<typeof useTaxReference> }) {
  const failed = [catalogue, reference].find((d) => d.state.phase === 'failed');
  if (failed?.state.phase === 'failed') return <LoadError error={failed.state.error} onRetry={() => void failed.reload()} />;
  if (!catalogue.state.data || !reference.state.data) return <Skeleton active />;
  return <TaxTestPanel units={reference.state.data.units} regions={reference.state.data.regions} codes={catalogue.state.data.codes} hsn={catalogue.state.data.hsn} />;
}
