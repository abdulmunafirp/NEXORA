import { PlusOutlined } from '@ant-design/icons';
import { Button, Card, Tabs } from 'antd';
import { useState, type ReactNode } from 'react';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { DataTable, type DataColumn } from '@/shared/components/data-table';
import { LoadError } from '@/shared/components/LoadError';
import { useJobWorkTable } from '../../hooks/useJobWorkTable';
import { JobWorkPermissions, type JobOrderSummary, type JobReceiptSummary, type MetalDocumentKind, type MetalDocumentSummary } from '../../models/jobWorkModels';
import { jobOrderService, jobReceiptService, metalDocumentService } from '../../services/jobWorkService';
import { JobOrderDrawer } from './JobOrderDrawer';
import { JobReceiptDrawer } from './JobReceiptDrawer';
import { JOB_ORDER_COLUMNS, JOB_RECEIPT_COLUMNS, METAL_DOCUMENT_COLUMNS } from './jobWorkColumns';
import { MetalDocumentDrawer } from './MetalDocumentDrawer';

type Table<T> = ReturnType<typeof useJobWorkTable<T>>;

interface ListProps<T> {
  readonly table: Table<T>;
  readonly columns: readonly DataColumn<T>[];
  readonly onOpen: (row: T) => void;
  readonly toolbar: ReactNode;
  readonly search: string;
  readonly empty: string;
}

function JobWorkList<T extends { readonly id: string }>({ table, columns, onOpen, toolbar, search, empty }: ListProps<T>) {
  if (table.list.state.phase === 'failed' && !table.list.state.data) return <LoadError error={table.list.state.error} onRetry={() => void table.list.reload()} />;
  return (
    <DataTable<T> rowKey={(r) => r.id} columns={columns} page={table.list.state.data} loading={table.list.state.phase === 'loading'} query={table.query}
      onQueryChange={table.setQuery} onReset={table.reset} exporter={table.exporter} onRowClick={onOpen} toolbarExtra={toolbar} searchPlaceholder={search}
      scrollX={1300} emptyText={empty} />
  );
}

type Opened =
  | { readonly type: 'order'; readonly id: string | null }
  | { readonly type: 'metal'; readonly id: string | null; readonly kind: MetalDocumentKind; readonly jobOrderId?: string | null }
  | { readonly type: 'receipt'; readonly id: string | null; readonly jobOrderId?: string | null }
  | null;

type Open = (opened: Opened) => void;

/** The drawer that is open, if any; each can open another (the saved document, or an issue / receipt started from an order). */
function JobWorkDrawers({ opened, open, onChanged }: { readonly opened: Opened; readonly open: Open; readonly onChanged: () => void }) {
  const close = () => open(null);
  if (opened?.type === 'order') {
    return (
      <JobOrderDrawer key={opened.id ?? 'new'} orderId={opened.id} onClose={close} onChanged={onChanged} onOpen={(id) => open({ type: 'order', id })}
        onIssue={(jobOrderId) => open({ type: 'metal', id: null, kind: 'Issue', jobOrderId })} onReceive={(jobOrderId) => open({ type: 'receipt', id: null, jobOrderId })} />
    );
  }
  if (opened?.type === 'metal') {
    return (
      <MetalDocumentDrawer key={opened.id ?? `new-${opened.kind}`} documentId={opened.id} kind={opened.kind} jobOrderId={opened.jobOrderId ?? null} onClose={close}
        onChanged={onChanged} onOpen={(id, kind) => open({ type: 'metal', id, kind })} />
    );
  }
  if (opened?.type === 'receipt') {
    return <JobReceiptDrawer key={opened.id ?? 'new'} receiptId={opened.id} jobOrderId={opened.jobOrderId ?? null} onClose={close} onChanged={onChanged}
      onOpen={(id) => open({ type: 'receipt', id })} />;
  }
  return null;
}

/** The New … buttons each tab shows to users with the matching permission. */
function useToolbars(open: Open) {
  const { has } = usePermissions();
  const order = has(JobWorkPermissions.create) ? <Button type="primary" icon={<PlusOutlined />} onClick={() => open({ type: 'order', id: null })}>New job order</Button> : null;
  const receipt = has(JobWorkPermissions.receive) ? <Button type="primary" icon={<PlusOutlined />} onClick={() => open({ type: 'receipt', id: null })}>Receive pieces</Button> : null;
  const metal = has(JobWorkPermissions.issue)
    ? (
      <span className="flex gap-2">
        <Button type="primary" icon={<PlusOutlined />} onClick={() => open({ type: 'metal', id: null, kind: 'Issue' })}>Issue metal</Button>
        <Button icon={<PlusOutlined />} onClick={() => open({ type: 'metal', id: null, kind: 'Return' })}>Metal returned</Button>
      </span>
    )
    : null;
  return { order, metal, receipt };
}

/** The three lists, reloaded together after any change (a receipt changes its order, an issue the karigar's balance). */
function useJobWorkTables(version: number) {
  const orders = useJobWorkTable<JobOrderSummary>({ title: 'Job orders', fileName: 'purchasing-job-orders', columns: JOB_ORDER_COLUMNS, ...jobOrderService },
    JobWorkPermissions.export, version);
  const metal = useJobWorkTable<MetalDocumentSummary>({ title: 'Karigar metal issues and returns', fileName: 'purchasing-karigar-metal-documents',
    columns: METAL_DOCUMENT_COLUMNS, ...metalDocumentService }, JobWorkPermissions.export, version);
  const receipts = useJobWorkTable<JobReceiptSummary>({ title: 'Job-work receipts', fileName: 'purchasing-job-receipts', columns: JOB_RECEIPT_COLUMNS,
    ...jobReceiptService }, JobWorkPermissions.export, version);
  return { orders, metal, receipts };
}

/** Job orders, metal issues and returns, and receipts of finished pieces, each with its drawer (KarigarJobWork.md §2). */
export function JobWorkWorkspace() {
  const [opened, setOpened] = useState<Opened>(null);
  const [version, setVersion] = useState(0);
  const { orders, metal, receipts } = useJobWorkTables(version);
  const toolbars = useToolbars(setOpened);
  const items = [
    { key: 'orders', label: 'Job orders', children: <JobWorkList table={orders} columns={JOB_ORDER_COLUMNS} onOpen={(r) => setOpened({ type: 'order', id: r.id })}
      toolbar={toolbars.order} search="Search job order or karigar" empty="No job orders." /> },
    { key: 'metal', label: 'Metal issues and returns', children: <JobWorkList table={metal} columns={METAL_DOCUMENT_COLUMNS}
      onOpen={(r) => setOpened({ type: 'metal', id: r.id, kind: r.kind })} toolbar={toolbars.metal} search="Search document, job order or karigar"
      empty="No metal issued or returned." /> },
    { key: 'receipts', label: 'Receipts', children: <JobWorkList table={receipts} columns={JOB_RECEIPT_COLUMNS} onOpen={(r) => setOpened({ type: 'receipt', id: r.id })}
      toolbar={toolbars.receipt} search="Search receipt, job order or karigar" empty="No pieces received." /> },
  ];
  return (
    <Card>
      <Tabs items={items} />
      <JobWorkDrawers opened={opened} open={setOpened} onChanged={() => setVersion((v) => v + 1)} />
    </Card>
  );
}
