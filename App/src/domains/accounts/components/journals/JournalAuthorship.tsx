import { Typography } from 'antd';
import { formatDateTime } from '@/shared/formatting/dateFormat';
import { userLabel } from '@/shared/formatting/userLabel';
import type { Journal } from '../../models/journalModels';

/** "Created by … on …" and, while a submission exists, "Submitted by …" – names, never user ids (edit and read-only views). */
export function JournalAuthorship({ journal }: { readonly journal: Journal }) {
  const parts = [`Created by ${userLabel(journal.createdByName)} on ${formatDateTime(journal.createdAt)}`];
  if (journal.submittedByName) parts.push(`Submitted by ${userLabel(journal.submittedByName)}`);
  if (journal.postedByName) parts.push(`Posted by ${userLabel(journal.postedByName)}`);
  return <Typography.Text type="secondary">{parts.join(' · ')}</Typography.Text>;
}
