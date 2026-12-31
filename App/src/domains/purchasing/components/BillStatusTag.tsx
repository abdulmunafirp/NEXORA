import { Tag } from 'antd';
import { STATUS_COLORS } from '../models/purchasingModels';

const LABELS: Readonly<Record<string, string>> = { NotRequired: 'Not required', Pending: 'Pending' };

/** A bill, accounting or stock status as a coloured tag. */
export function BillStatusTag({ status }: { readonly status: string }) {
  return <Tag color={STATUS_COLORS[status] ?? 'default'}>{LABELS[status] ?? status}</Tag>;
}
