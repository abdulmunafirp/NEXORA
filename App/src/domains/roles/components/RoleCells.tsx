import { Tag } from 'antd';
import type { RoleSummary } from '../models/roleModels';

/** Role name with a "System" marker for protected roles. */
export function RoleName({ role }: { readonly role: RoleSummary }) {
  return <>{role.name} {role.isSystem && <Tag color="gold">System</Tag>}</>;
}
