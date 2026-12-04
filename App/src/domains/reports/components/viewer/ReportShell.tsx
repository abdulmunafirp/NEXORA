import { Skeleton } from 'antd';
import type { ReactNode } from 'react';
import { LoadError } from '@/shared/components/LoadError';
import { PageHeader } from '@/shared/components/PageHeader';
import { useReportForm } from '../../hooks/useReportData';
import type { ReportForm, ReportKey } from '../../models/reportModels';

interface ReportShellProps {
  readonly report: ReportKey | 'layouts';
  readonly title: string;
  readonly subtitle: string;
  /** The screen's help icon (`<ScreenHelpButton />`, required on menu screens by Check-FrontendRules). */
  readonly help: ReactNode;
  readonly children: (form: ReportForm) => ReactNode;
}

/** Page frame of a report screen: header with help, the parameter lists loaded once, then the screen body. */
export function ReportShell({ report, title, subtitle, help, children }: ReportShellProps) {
  const { state, reload } = useReportForm(report);
  const form = state.data;
  const body = () => {
    if (state.phase === 'failed' && !form) return <LoadError error={state.error} onRetry={() => void reload()} />;
    if (!form) return <Skeleton active paragraph={{ rows: 8 }} />;
    return children(form);
  };
  const company = form ? `${form.company.code} – ${form.company.name}: ` : '';
  return (
    <div className="flex flex-col gap-6">
      <PageHeader title={title} titleExtra={help} subtitle={`${company}${subtitle}`} />
      {body()}
    </div>
  );
}
