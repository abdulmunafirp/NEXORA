import { CheckCircleFilled, CloseCircleFilled } from '@ant-design/icons';
import { Alert, Button, Modal, Skeleton, Typography } from 'antd';
import { Link } from 'react-router';
import { LoadError } from '@/shared/components/LoadError';
import { useYearCloseChecklist } from '../../hooks/useCalendarData';
import type { FinancialYear, YearCloseCheckItem, YearCloseChecklist } from '../../models/calendarModels';

interface YearCloseDialogProps {
  readonly year: FinancialYear;
  readonly busy: boolean;
  readonly onCancel: () => void;
  readonly onConfirm: (year: FinancialYear) => void;
}

/** Where a failing item can be fixed; periods and the next year are handled on this page (closing the dialog). */
function FixLinks({ item, onStay }: { readonly item: YearCloseCheckItem; readonly onStay: () => void }) {
  switch (item.key) {
    case 'periods':
      return <Button type="link" size="small" className="px-0" onClick={onStay}>Go to the periods</Button>;
    case 'pending':
      return <span className="flex gap-3"><Link to="/accounts/journals">Journals</Link><Link to="/accounts/posting-exceptions">Posting exceptions</Link></span>;
    case 'retained_earnings':
      return <Link to="/accounts/chart">Chart of accounts</Link>;
    case 'next_year':
      return <Typography.Text type="secondary">Create the next year with Create year on this page.</Typography.Text>;
    default:
      return null;
  }
}

function CheckRow({ item, onStay }: { readonly item: YearCloseCheckItem; readonly onStay: () => void }) {
  return (
    <li className="flex items-start gap-3 py-2">
      <Typography.Text type={item.passed ? 'success' : 'danger'} className="pt-0.5" aria-label={item.passed ? 'Passed' : 'Failed'}>
        {item.passed ? <CheckCircleFilled /> : <CloseCircleFilled />}
      </Typography.Text>
      <div className="flex flex-col gap-0.5">
        <Typography.Text strong>{item.label}</Typography.Text>
        <Typography.Text type="secondary">{item.message}</Typography.Text>
        {!item.passed && <FixLinks item={item} onStay={onStay} />}
      </div>
    </li>
  );
}

function ChecklistBody({ checklist, onStay }: { readonly checklist: YearCloseChecklist; readonly onStay: () => void }) {
  return (
    <>
      <ul className="m-0 list-none p-0">
        {checklist.items.map((item) => <CheckRow key={item.key} item={item} onStay={onStay} />)}
      </ul>
      {checklist.canClose
        ? <Alert type="info" showIcon className="mt-3" message="Closing posts the closing journal (CL-...) that moves the income and expense balances to Retained earnings, then closes the last period and the year." />
        : <Alert type="warning" showIcon className="mt-3" message="Fix the failing items before the year can be closed." />}
    </>
  );
}

/** Close year (YearEndClosing.md §1.5): the checklist with pass / fail per item; Close is enabled when every item passes. */
export function YearCloseDialog({ year, busy, onCancel, onConfirm }: YearCloseDialogProps) {
  const { state, reload } = useYearCloseChecklist(year.id);
  const body = () => {
    if (state.phase === 'failed' && !state.data) return <LoadError error={state.error} onRetry={() => void reload()} />;
    if (!state.data) return <Skeleton active paragraph={{ rows: 6 }} />;
    return <ChecklistBody checklist={state.data} onStay={onCancel} />;
  };
  return (
    <Modal open title={`Close year ${year.code}`} okText="Close year" onOk={() => onConfirm(year)} onCancel={onCancel} confirmLoading={busy}
      okButtonProps={{ danger: true, disabled: !state.data?.canClose }} destroyOnHidden>
      {body()}
    </Modal>
  );
}
