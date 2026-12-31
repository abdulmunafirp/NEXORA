import { Tag, Typography } from 'antd';
import type { ColumnsType } from 'antd/es/table';
import { Link } from 'react-router';
import { formatAmount } from '@/domains/accounts/models/amountFormat';
import { DOCUMENT_SCREEN, KIND_LABEL, type OperationalDifference } from '../../models/operationalModels';

const amount = (v: number | null) => (v === null ? '' : formatAmount(v));

/** The document type and number, linked to its list screen where one exists. */
function documentCell(row: OperationalDifference) {
  const text = row.documentNumber ?? row.documentId;
  if (!text) return <>{row.sourceModule ?? ''}</>;
  const screen = row.documentType ? DOCUMENT_SCREEN[row.documentType] : undefined;
  const label = `${row.documentType ?? ''} ${text}`.trim();
  return screen ? <Link to={screen}>{label}</Link> : <>{label}</>;
}

/** Columns of the differences table; a journal number opens the journal read-only. */
export function differenceColumns(onOpenJournal: (journalId: string) => void): ColumnsType<OperationalDifference> {
  return [
    { title: 'Kind', key: 'kind', width: 170, render: (_: unknown, d) => <Tag color={d.information ? 'blue' : 'warning'}>{KIND_LABEL[d.kind] ?? d.kind}</Tag> },
    { title: 'Document', key: 'document', width: 200, render: (_: unknown, d) => documentCell(d) },
    {
      title: 'Journal', key: 'journal', width: 140,
      render: (_: unknown, d) => (d.journalId && d.journalNumber ? <Typography.Link onClick={() => onOpenJournal(d.journalId ?? '')}>{d.journalNumber}</Typography.Link> : (d.journalNumber ?? '')),
    },
    { title: 'Account', dataIndex: 'account', width: 200, render: (v: string | null) => v ?? '' },
    { title: 'Expected', dataIndex: 'expected', align: 'right', width: 130, render: amount },
    { title: 'GL / actual', dataIndex: 'actual', align: 'right', width: 130, render: amount },
    { title: 'Difference', dataIndex: 'difference', align: 'right', width: 130, render: amount },
    { title: 'Message', dataIndex: 'message', ellipsis: true },
  ];
}
