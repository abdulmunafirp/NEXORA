import { Tag } from 'antd';
import { STATUS_COLORS, STATUS_LABELS } from '../../models/stockModels';

/** A status as a coloured tag (documents, pieces, lots, accounting). */
export function StatusTag({ status }: { readonly status: string }) {
  return <Tag color={STATUS_COLORS[status] ?? 'default'}>{STATUS_LABELS[status] ?? status}</Tag>;
}
