import { Typography } from 'antd';
import { useAsyncData } from '@/shared/hooks/useAsyncData';
import type { CreditLimitAction } from '../../models/receiptModels';
import { formatMoney } from '../../models/salesModels';
import { customerMoneyFormService } from '../../services/receiptService';

const ACTION_TEXT: Readonly<Record<CreditLimitAction, string>> = {
  Warn: 'above the limit the invoice is posted with a warning',
  Block: 'above the limit credit is refused',
  Approve: 'above the limit the invoice needs approval',
};

/** The registered customer's credit position (SalesReturnsAndReceipts.md §4.1): limit, exposure, what is left and the company's action. */
export function CreditStatusLine({ customerId }: { readonly customerId: string | null | undefined }) {
  const { state } = useAsyncData((signal) => (customerId ? customerMoneyFormService.creditStatus(customerId, signal) : Promise.resolve(null)), [customerId]);
  const s = state.data;
  if (!customerId || !s) return null;
  if (s.creditLimit === null) return <Typography.Text type="secondary">Credit: no limit · balance {formatMoney(s.balance)}</Typography.Text>;
  const over = (s.available ?? 0) < 0;
  return (
    <Typography.Text type={over ? 'danger' : 'secondary'}>
      Credit limit {formatMoney(s.creditLimit)} · exposure {formatMoney(s.exposure)}{s.pendingCredit > 0 && ` (incl. ${formatMoney(s.pendingCredit)} not yet in the accounts)`}
      {' · '}available {formatMoney(s.available)} · {ACTION_TEXT[s.action]}
    </Typography.Text>
  );
}
