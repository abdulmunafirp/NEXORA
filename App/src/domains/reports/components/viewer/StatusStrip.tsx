import { Alert, Typography } from 'antd';
import { Link } from 'react-router';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { formatDateTime } from '@/shared/formatting/dateFormat';
import { describeBranches, formatLag } from '../../models/reportFormat';
import { ReportViewerPermissions, type ReportForm, type ReportMeta } from '../../models/reportModels';

function Drift() {
  const { has } = usePermissions();
  const link = has(ReportViewerPermissions.projectionView) ? <> – <Link to="/reports/projections">open Reporting data status</Link></> : null;
  return <Alert type="error" showIcon message={<>Reconciliation found differences between the reporting data and the Accounting Engine{link}.</>} />;
}

function notices(meta: ReportMeta, form: ReportForm): { readonly type: 'warning' | 'info'; readonly text: string }[] {
  const list: { type: 'warning' | 'info'; text: string }[] = [];
  if (meta.pendingPostings > 0 || meta.stale) list.push({ type: 'warning', text: `${meta.pendingPostings} postings not yet in reports (lag ${formatLag(meta.lagSeconds)}).` });
  if (meta.referenceDataPending) list.push({ type: 'info', text: 'Some names are not synchronised yet; they show as placeholders until the next synchronisation.' });
  const dead = meta.deadLetters ? meta.deadLetters.ledger + meta.deadLetters.reference : 0;
  if (dead > 0) list.push({ type: 'warning', text: `${dead} reporting events of this company could not be applied; an administrator has to review them.` });
  if (meta.branchFiltered) list.push({ type: 'info', text: `Filtered to ${describeBranches(form, meta.unitIds).replace(/^Branches /, 'branches ')}.` });
  return list;
}

/** Freshness and integrity of the answer (plan §2.1 status strip): data as of, lag, drift, names pending, dead letters, branch filter. */
export function StatusStrip({ meta, form }: { readonly meta: ReportMeta; readonly form: ReportForm }) {
  return (
    <div className="flex flex-col gap-2">
      <Typography.Text type="secondary">
        Data as of {meta.dataAsOf ? formatDateTime(meta.dataAsOf) : '–'} · generated {formatDateTime(meta.generatedAt)}
      </Typography.Text>
      {meta.reconciliationStatus === 'Drift' && <Drift />}
      {notices(meta, form).map((n) => <Alert key={n.text} type={n.type} showIcon message={n.text} />)}
    </div>
  );
}
