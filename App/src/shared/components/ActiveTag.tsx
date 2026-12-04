import { Tag } from 'antd';
import { activeLabel } from '@/shared/formatting/activeLabel';

/** Green "Active" / grey "Inactive" tag for a record's `active` flag. */
export function ActiveTag({ active }: { readonly active: boolean }) {
  return <Tag color={active ? 'success' : 'default'}>{activeLabel(active)}</Tag>;
}
