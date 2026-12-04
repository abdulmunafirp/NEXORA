import { CheckCircleOutlined, HistoryOutlined, LockOutlined, PauseCircleOutlined, UnlockOutlined } from '@ant-design/icons';
import { Popconfirm } from 'antd';
import { useCallback, useState, type ReactNode } from 'react';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { IconAction, RowActions } from '@/shared/components/IconAction';
import { useAction } from '@/shared/hooks/useAction';
import type { ActionTone } from '@/shared/theme/theme';
import { AccountsPermissions } from '../models/accountsPermissions';
import { ACTIONS_BY_STATUS, type FinancialPeriod, type PeriodAction } from '../models/calendarModels';
import { calendarService } from '../services/calendarService';

const ACTION_VIEW: Readonly<Record<PeriodAction, { title: string; confirm: string; tone: ActionTone; icon: ReactNode; permission: string }>> = {
  open: { title: 'Open', confirm: 'Open this period for postings?', tone: 'success', icon: <CheckCircleOutlined />, permission: AccountsPermissions.periodOpen },
  'soft-close': { title: 'Soft-close', confirm: 'Soft-close? New postings into the period are refused.', tone: 'warning', icon: <PauseCircleOutlined />, permission: AccountsPermissions.periodClose },
  close: { title: 'Close', confirm: 'Close the period? It needs every earlier period closed and no pending journals.', tone: 'danger', icon: <LockOutlined />, permission: AccountsPermissions.periodClose },
  reopen: { title: 'Re-open', confirm: '', tone: 'edit', icon: <UnlockOutlined />, permission: AccountsPermissions.periodReopen },
};

/**
 * Row actions of a period (FinancialPeriods.md §1.5): the transitions its status allows and the user may perform, plus
 * the history. Re-open asks for a reason in a dialog; the others confirm first. Failures show the server's message.
 */
export function usePeriodActions(canChange: boolean, onChanged: () => void) {
  const { run, busy } = useAction();
  const { has } = usePermissions();
  const [reopening, setReopening] = useState<FinancialPeriod | null>(null);
  const [historyOf, setHistoryOf] = useState<FinancialPeriod | null>(null);
  const change = useCallback((period: FinancialPeriod, action: PeriodAction, reason?: string) =>
    void run(() => calendarService.changeStatus(period, action, reason), { success: `${period.name}: ${ACTION_VIEW[action].title.toLowerCase()} done.` })
      .then((result) => { if (result) { setReopening(null); onChanged(); } }), [run, onChanged]);
  const actions = useCallback((period: FinancialPeriod) => (
    <RowActions>
      {canChange && ACTIONS_BY_STATUS[period.status].filter((a) => has(ACTION_VIEW[a].permission)).map((action) => (action === 'reopen'
        ? <IconAction key={action} title="Re-open" tone="edit" icon={ACTION_VIEW.reopen.icon} onClick={() => setReopening(period)} />
        : <Popconfirm key={action} title={ACTION_VIEW[action].confirm} onConfirm={() => change(period, action)}>
            <IconAction title={ACTION_VIEW[action].title} tone={ACTION_VIEW[action].tone} icon={ACTION_VIEW[action].icon} loading={busy} />
          </Popconfirm>))}
      <IconAction title="History" tone="view" icon={<HistoryOutlined />} onClick={() => setHistoryOf(period)} />
    </RowActions>
  ), [canChange, has, change, busy]);
  return { actions, change, busy, reopening, setReopening, historyOf, setHistoryOf };
}
