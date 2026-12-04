import { Card, Skeleton, Typography } from 'antd';
import type { ReactNode } from 'react';
import type { ReportScreen } from '../../hooks/useReportScreen';
import type { ReportForm, ReportMeta } from '../../models/reportModels';
import { ParameterBar } from './ParameterBar';
import { ReportError } from './ReportError';
import { StatusStrip } from './StatusStrip';

interface ReportViewerProps<T> {
  readonly form: ReportForm;
  readonly screen: ReportScreen<T>;
  /** The parameter fields (they edit `screen.draft`). */
  readonly fields: ReactNode;
  readonly actions?: ReactNode;
  readonly meta: (data: T) => ReportMeta;
  readonly children: (data: T) => ReactNode;
}

function Body<T>({ form, screen, meta, children }: Omit<ReportViewerProps<T>, 'fields' | 'actions'>) {
  const { state, waiting, tries, reload } = screen.data;
  if (!screen.ready) return <Typography.Text type="secondary">Choose the parameters and click Run.</Typography.Text>;
  if (state.phase === 'failed') return <ReportError error={state.error} waiting={waiting} tries={tries} onRetry={reload} />;
  const data = state.data;
  if (data === undefined || data === null) return <Skeleton active paragraph={{ rows: 8 }} />;
  return (
    <>
      <StatusStrip meta={meta(data)} form={form} />
      {children(data)}
    </>
  );
}

/** The shared report viewer (plan §2.1): parameter bar, errors with retry, status strip and the report body. */
export function ReportViewer<T>({ form, screen, fields, actions, meta, children }: ReportViewerProps<T>) {
  return (
    <Card>
      <div className="flex flex-col gap-4">
        <ParameterBar canRun={screen.canRun} running={screen.data.state.phase === 'loading' && screen.ready} onRun={screen.run} actions={actions}>
          {fields}
        </ParameterBar>
        <Body form={form} screen={screen} meta={meta}>{children}</Body>
      </div>
    </Card>
  );
}
