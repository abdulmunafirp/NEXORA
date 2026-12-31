import { Button } from 'antd';
import type { ColumnsType } from 'antd/es/table';
import { formatDateTime, formatDateTimeOrEmpty } from '@/shared/formatting/dateFormat';
import type { EmailMessage } from '../models/notificationModels';
import { EmailStatusCell } from './EmailStatusCell';

/** Columns of the email delivery log; the retry button only for Failed rows when the user may retry. */
export function emailLogColumns(canRetry: boolean, onRetry: (message: EmailMessage) => void): ColumnsType<EmailMessage> {
  return [
    { key: 'created', title: 'Created', width: 170, render: (_: unknown, m) => formatDateTime(m.createdAt) },
    { key: 'type', title: 'Notification', dataIndex: 'typeCode', width: 170, responsive: ['md'] },
    { key: 'to', title: 'Recipient', dataIndex: 'recipientMasked', width: 200 },
    { key: 'subject', title: 'Subject', dataIndex: 'subject', ellipsis: true, width: 280, responsive: ['lg'] },
    { key: 'status', title: 'Status', width: 120, render: (_: unknown, m) => <EmailStatusCell message={m} /> },
    { key: 'attempts', title: 'Attempts', dataIndex: 'attempts', width: 90, responsive: ['md'] },
    { key: 'sent', title: 'Sent', width: 170, responsive: ['lg'], render: (_: unknown, m) => formatDateTimeOrEmpty(m.sentAt) },
    {
      key: 'actions', title: '', width: 90,
      render: (_: unknown, m) => (canRetry && m.status === 'Failed' ? <Button size="small" onClick={() => onRetry(m)}>Retry</Button> : null),
    },
  ];
}