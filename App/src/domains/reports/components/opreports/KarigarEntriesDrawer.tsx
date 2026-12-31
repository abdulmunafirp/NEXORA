import { Drawer, Skeleton, Table, Typography } from 'antd';
import type { ColumnsType } from 'antd/es/table';
import { LoadError } from '@/shared/components/LoadError';
import { useAsyncData } from '@/shared/hooks/useAsyncData';
import { formatAccountingDate } from '@/shared/formatting/dateFormat';
import { reportService } from '../../services/reportService';
import type { KarigarEntries, KarigarEntry, KarigarMetalLedger } from '../../models/stockReportModels';
import { Weight } from './stockCells';

const COLUMNS: ColumnsType<KarigarEntry> = [
  { key: 'date', title: 'Date', width: 105, render: (_: unknown, e) => formatAccountingDate(e.date) },
  { key: 'doc', title: 'Document', render: (_: unknown, e) => `${e.documentType} ${e.documentNumber}` },
  { key: 'branch', title: 'Branch', width: 90, render: (_: unknown, e) => e.unitCode },
  { key: 'dr', title: 'Debit', width: 110, align: 'right', render: (_: unknown, e) => (e.debit ? <Weight value={e.debit} /> : '') },
  { key: 'cr', title: 'Credit', width: 110, align: 'right', render: (_: unknown, e) => (e.credit ? <Weight value={e.credit} /> : '') },
  { key: 'bal', title: 'Balance', width: 120, align: 'right', render: (_: unknown, e) => <Weight value={e.balance} /> },
];

function MetalLedger({ ledger }: { readonly ledger: KarigarMetalLedger }) {
  return (
    <section className="flex flex-col gap-2">
      <Typography.Title level={5} className="mb-0!">{ledger.metalCode ?? 'Metal'}</Typography.Title>
      <Typography.Text type="secondary">Opening <Weight value={ledger.opening} /> · Closing <Weight value={ledger.closing} /></Typography.Text>
      <Table<KarigarEntry> rowKey={(e) => e.entryId} size="small" pagination={false} columns={COLUMNS} dataSource={[...ledger.entries]} scroll={{ x: 'max-content' }} />
    </section>
  );
}

interface Props {
  readonly partyId: string | null;
  readonly title: string;
  readonly query: URLSearchParams;
  readonly onClose: () => void;
}

/** A karigar's metal entries in the range with the running balance per metal (the ledger drawer of Purchasing's Karigar metal screen). */
export function KarigarEntriesDrawer({ partyId, title, query, onClose }: Props) {
  const key = `${partyId ?? ''}?${query.toString()}`;
  const { state, reload } = useAsyncData((signal) => (partyId ? reportService.karigarEntries<KarigarEntries>(partyId, query, signal) : Promise.resolve(null)), [key]);
  return (
    <Drawer open={partyId !== null} onClose={onClose} title={title} width={760} destroyOnHidden>
      {state.phase === 'loading' && <Skeleton active />}
      {state.phase === 'failed' && <LoadError error={state.error} onRetry={() => void reload()} />}
      {state.phase === 'loaded' && state.data && (
        <div className="flex flex-col gap-6">{state.data.metals.map((m) => <MetalLedger key={m.metalId} ledger={m} />)}</div>
      )}
    </Drawer>
  );
}
