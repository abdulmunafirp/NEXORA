import { Alert, Table, Typography } from 'antd';
import type { ColumnsType } from 'antd/es/table';
import { formatStatementAmount } from '../../models/reportFormat';
import type { Ageing, AgeingReconciliation } from '../../models/registerModels';

const money = (value: number) => <span className="tabular-nums">{formatStatementAmount(value)}</span>;

const columns: ColumnsType<AgeingReconciliation> = [
  { key: 'account', title: 'Control account', render: (_: unknown, r) => [r.accountCode, r.accountName].filter((x) => x).join(' ') || 'Account not yet synchronised' },
  { key: 'open', title: 'Open items', align: 'right', render: (_: unknown, r) => money(r.openItems) },
  { key: 'ledger', title: 'Ledger balance', align: 'right', render: (_: unknown, r) => money(r.ledgerBalance) },
  { key: 'difference', title: 'Difference', align: 'right', render: (_: unknown, r) => <span className={r.flagged ? 'font-semibold text-red-600' : ''}>{money(r.difference)}</span> },
];

/** Open items against the ledger per control account (Z7): differences flagged red, never plugged. */
function Reconciliation({ ageing }: { readonly ageing: Ageing }) {
  if (ageing.reconciliation.length === 0) {
    return <Typography.Text type="secondary">The reconciliation with the control accounts is shown only without party or category filters.</Typography.Text>;
  }
  const flagged = ageing.reconciliation.filter((r) => r.flagged).length;
  return (
    <div className="flex flex-col gap-2">
      {flagged > 0
        ? <Alert type="error" showIcon message={`${flagged} control accounts differ from their open items – the difference is shown, not adjusted.`} />
        : <Alert type="success" showIcon message="The open items agree with the control-account balances." />}
      <Table<AgeingReconciliation> rowKey={(r) => r.ledgerAccountId} size="small" pagination={false} columns={columns} dataSource={ageing.reconciliation}
        rowClassName={(r) => (r.flagged ? 'bg-red-50' : '')} scroll={{ x: 'max-content' }} />
    </div>
  );
}

/** Notes of an ageing answer: settings fallback, consistency of today's open items, the reconciliation panel. */
export function AgeingChecks({ ageing }: { readonly ageing: Ageing }) {
  return (
    <div className="flex flex-col gap-2">
      {ageing.settingsFallback && <Alert type="warning" showIcon message="The company's ageing settings could not be read; the default basis and buckets are used." />}
      {ageing.openItemsConsistent === true && <Typography.Text type="secondary">Open items are consistent with the allocations of today.</Typography.Text>}
      {ageing.openItemsConsistent === false && <Alert type="warning" showIcon message="Some open items differ from the allocation history; check Reporting data status." />}
      <Typography.Text strong>Reconciliation with the control accounts</Typography.Text>
      <Reconciliation ageing={ageing} />
    </div>
  );
}
