import { Tag, Tooltip } from 'antd';
import type { AuditRecordSummary } from '../models/auditModels';

const OUTCOME_COLORS: Readonly<Record<string, string>> = { Succeeded: 'green', Failed: 'red', Denied: 'orange' };

export function OutcomeTag({ outcome }: { readonly outcome: string }) {
  return <Tag color={OUTCOME_COLORS[outcome] ?? 'default'}>{outcome}</Tag>;
}

/**
 * The acting user: username with the display name in the tooltip (next_step.md R3); the shortened id only for users the
 * audit service does not know (e.g. system actors).
 */
export function UserCell({ record }: { readonly record: AuditRecordSummary }) {
  if (!record.username) return <ShortId value={record.userId} />;
  return <Tooltip title={record.userDisplayName ?? record.username}><span>{record.username}</span></Tooltip>;
}

/** A long id shortened for the table; the full value is in the tooltip, the export and the detail drawer. */
export function ShortId({ value }: { readonly value: string | null }) {
  if (!value) return <>—</>;
  return value.length > 12 ? <Tooltip title={value}><span>{value.slice(0, 8)}…</span></Tooltip> : <>{value}</>;
}
