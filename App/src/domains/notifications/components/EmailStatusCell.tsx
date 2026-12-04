import { Tag, Tooltip } from 'antd';
import { SUPPRESS_REASON_LABELS, type EmailMessage, type EmailStatus } from '../models/notificationModels';

const STATUS_COLORS: Readonly<Record<EmailStatus, string>> = { Queued: 'gold', Sent: 'green', Failed: 'red', Suppressed: 'default' };

/** Status tag of an email; the suppress reason or the last error as tooltip. */
export function EmailStatusCell({ message }: { readonly message: EmailMessage }) {
  const tag = <Tag color={STATUS_COLORS[message.status]}>{message.status}</Tag>;
  const hint = message.suppressReason ? SUPPRESS_REASON_LABELS[message.suppressReason] ?? message.suppressReason : message.lastError;
  return hint ? <Tooltip title={hint}>{tag}</Tooltip> : tag;
}
