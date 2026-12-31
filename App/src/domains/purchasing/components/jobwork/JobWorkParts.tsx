import { Button, Descriptions, Popconfirm } from 'antd';
import type { ReactNode } from 'react';
import { Link } from 'react-router';
import { formatDateTime } from '@/shared/formatting/dateFormat';
import { userLabel } from '@/shared/formatting/userLabel';
import { STOCK_STATUS_LABELS, type ReturnStockStatus } from '../../models/returnModels';
import { BillStatusTag } from '../BillStatusTag';

interface DraftFooterProps {
  readonly summary?: ReactNode;
  readonly draftRef: string | null;
  readonly busy: boolean;
  readonly finishLabel: string;
  /** Asked before the finishing action; none = no question. */
  readonly finishQuestion?: string;
  readonly onClose: () => void;
  readonly onCancel: () => void;
  readonly onSave: () => void;
  readonly onFinish: () => void;
}

/** Totals on the left; Close, Cancel draft (saved drafts), Save draft and the finishing action on the right. */
export function DraftFooter(p: DraftFooterProps) {
  const finish = <Button type="primary" loading={p.busy} onClick={p.finishQuestion ? undefined : p.onFinish}>{p.finishLabel}</Button>;
  return (
    <div className="flex flex-wrap items-end justify-between gap-3 border-t border-line pt-4">
      <div>{p.summary}</div>
      <span className="flex flex-wrap gap-2">
        <Button onClick={p.onClose}>Close</Button>
        {p.draftRef && <Popconfirm title={`Cancel draft ${p.draftRef}?`} onConfirm={p.onCancel}><Button danger loading={p.busy}>Cancel draft</Button></Popconfirm>}
        <Button onClick={p.onSave} loading={p.busy}>Save draft</Button>
        {p.finishQuestion ? <Popconfirm title={p.finishQuestion} onConfirm={p.onFinish}>{finish}</Popconfirm> : finish}
      </span>
    </div>
  );
}

export interface AnsweredDocument {
  readonly postedAt: string | null;
  readonly postedBy: string | null;
  readonly stockStatus: ReturnStockStatus;
  readonly stockDocumentNumber: string | null;
  readonly accountingStatus: string;
  readonly journalNumber: string | null;
  readonly accountingMessage: string | null;
}

interface FollowUpProps {
  readonly value: AnsweredDocument;
  /** Stock value text shown after the stock document (only with inventory.cost.view). */
  readonly valueText: string | null;
  readonly canRetry: boolean;
  readonly busy: boolean;
  readonly onRetry: () => void;
}

/** Posting, Inventory's answer (with Retry stock when refused) and the journal. */
export function StockAndAccounts({ value: d, valueText, canRetry, busy, onRetry }: FollowUpProps) {
  return (
    <Descriptions size="small" bordered column={{ xs: 1, md: 2 }}>
      {d.postedAt && <Descriptions.Item label="Posted">{formatDateTime(d.postedAt)} · {userLabel(d.postedBy)}</Descriptions.Item>}
      <Descriptions.Item label="Stock">
        <BillStatusTag status={d.stockStatus} /> {STOCK_STATUS_LABELS[d.stockStatus] !== d.stockStatus && STOCK_STATUS_LABELS[d.stockStatus]}
        {d.stockDocumentNumber && <span> Stock document {d.stockDocumentNumber}{valueText && ` · ${valueText}`}</span>}
        {d.stockStatus === 'Failed' && canRetry && (
          <Popconfirm title="Send it to Inventory again?" onConfirm={onRetry}><Button size="small" loading={busy}>Retry stock</Button></Popconfirm>
        )}
      </Descriptions.Item>
      <Descriptions.Item label="Accounts">
        <BillStatusTag status={d.accountingStatus} />
        {d.journalNumber && <Link to="/accounts/journals">Journal {d.journalNumber}</Link>}
        {d.accountingStatus === 'Failed' && <span> {d.accountingMessage} — see <Link to="/accounts/posting-exceptions">Posting exceptions</Link></span>}
      </Descriptions.Item>
    </Descriptions>
  );
}
