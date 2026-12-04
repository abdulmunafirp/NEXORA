import { Tag } from 'antd';
import type { IdentityProvisioning } from '../models/userModels';

/** Whether the Identity Service has created the user's credential record. */
export function IdentityStatusTag({ status }: { readonly status: IdentityProvisioning }) {
  return <Tag color={status === 'Provisioned' ? 'blue' : 'warning'}>{status === 'Provisioned' ? 'Login ready' : 'Pending'}</Tag>;
}

