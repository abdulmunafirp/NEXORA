import { BankOutlined, WalletOutlined } from '@ant-design/icons';
import { Card, Progress, Typography } from 'antd';
import { Link } from 'react-router';
import { formatAmount } from '@/domains/accounts/models/amountFormat';
import { toSearch } from '@/domains/reports/models/reportParams';
import { chartColors } from '@/shared/theme/theme';
import type { CashAccount, CashPosition, DashboardFilter } from '../models/dashboardModels';
import { SERIES } from './chartTheme';
import { Delta } from './Delta';
import { SeriesStat } from './SeriesStat';

interface Props {
  readonly cash: CashPosition;
  readonly filter: DashboardFilter;
}

function ledgerUrl(accountId: string, filter: DashboardFilter): string {
  return `/reports/account-ledger?${toSearch({ accountId, from: filter.from, to: filter.to, ...(filter.unitIds.length > 0 ? { unitIds: filter.unitIds } : {}) })}`;
}

/** One account: kind icon, name (opens its ledger), balance, change and its share of the largest balance. */
function AccountRow({ account, largest, filter }: { readonly account: CashAccount; readonly largest: number; readonly filter: DashboardFilter }) {
  const isBank = account.kind === 'Bank';
  return (
    <div className="flex items-center gap-3">
      <span className="flex size-8 shrink-0 items-center justify-center rounded-lg" style={{ background: isBank ? chartColors.tint.blue : chartColors.tint.teal, color: isBank ? SERIES.first : SERIES.third }} aria-label={account.kind}>
        {isBank ? <BankOutlined /> : <WalletOutlined />}
      </span>
      <div className="min-w-0 flex-1">
        <div className="flex justify-between gap-3">
          <Link to={ledgerUrl(account.id, filter)} className="truncate">{account.code} {account.name}</Link>
          <Typography.Text strong className="tabular-nums">{formatAmount(account.balance)}</Typography.Text>
        </div>
        <div className="flex items-center gap-3">
          <Progress className="m-0! flex-1" percent={(Math.max(account.balance, 0) / largest) * 100} showInfo={false} size="small" strokeColor={isBank ? SERIES.first : SERIES.third} aria-hidden />
          <Delta value={account.change} />
        </div>
      </div>
    </div>
  );
}

/** Cash and bank accounts (ManagementDashboard.md §2.1): balances at the end date (Trial Balance rule) and the change over the range. */
export function CashCard({ cash, filter }: Props) {
  const largest = Math.max(...cash.accounts.map((a) => a.balance), 1);
  return (
    <Card className="h-full" styles={{ body: { display: 'flex', flexDirection: 'column', gap: 16 } }}>
      <div>
        <Typography.Title level={5} className="mb-0!">Cash and bank</Typography.Title>
        <Typography.Text type="secondary" className="text-xs">Balances at the end date</Typography.Text>
      </div>
      <div className="flex flex-wrap gap-x-8 gap-y-2">
        <SeriesStat label="Bank" value={cash.bankTotal} color={SERIES.first} />
        <SeriesStat label="Cash" value={cash.cashTotal} color={SERIES.third} />
      </div>
      {cash.accounts.length === 0 && <Typography.Text type="secondary">No cash or bank accounts in the chart.</Typography.Text>}
      <div className="flex max-h-80 flex-col gap-3 overflow-y-auto pr-1">
        {cash.accounts.map((a) => <AccountRow key={a.id} account={a} largest={largest} filter={filter} />)}
      </div>
    </Card>
  );
}
