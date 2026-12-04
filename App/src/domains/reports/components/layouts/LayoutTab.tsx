import { CopyOutlined, EditOutlined, RollbackOutlined, SafetyCertificateOutlined } from '@ant-design/icons';
import { App, Button, Descriptions, Skeleton, Space, Tag } from 'antd';
import { useState } from 'react';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { LoadError } from '@/shared/components/LoadError';
import { formatDateTime } from '@/shared/formatting/dateFormat';
import { useAction } from '@/shared/hooks/useAction';
import { useAsyncData } from '@/shared/hooks/useAsyncData';
import type { LayoutKind, LayoutValidation, StatementLayout } from '../../models/layoutModels';
import { ReportViewerPermissions, type ReportForm } from '../../models/reportModels';
import { layoutService } from '../../services/layoutService';
import { LayoutEditor } from './LayoutEditor';
import { LayoutLinesTable } from './LayoutLinesTable';
import { ValidationPanel } from './ValidationPanel';

function Summary({ layout }: { readonly layout: StatementLayout }) {
  return (
    <Descriptions size="small" bordered column={{ xs: 1, md: 3 }} items={[
      { label: 'Layout', children: <>{layout.name}{layout.isStandard ? <Tag className="ml-2">Standard</Tag> : <Tag color="blue" className="ml-2">Company layout</Tag>}</> },
      { label: 'Standard / version', children: `${layout.standard} · version ${layout.version}` },
      { label: 'Last changed', children: layout.modifiedAt ? formatDateTime(layout.modifiedAt) : '–' },
    ]} />
  );
}

interface ActionsProps {
  readonly layout: StatementLayout;
  readonly canConfigure: boolean;
  readonly onChanged: () => void;
  readonly onEdit: () => void;
  readonly onValidated: (validation: LayoutValidation) => void;
}

/** Customise (standard), Edit / Reset (company copy), Validate; changes need the configure permission and company-wide scope. */
function Actions({ layout, canConfigure, onChanged, onEdit, onValidated }: ActionsProps) {
  const { modal } = App.useApp();
  const { run, busy } = useAction();
  const reset = () => void modal.confirm({
    title: 'Reset to the standard layout?', content: 'The company layout is deleted; the statements use the standard layout again.', okButtonProps: { danger: true },
    onOk: () => run(() => layoutService.reset(layout.id), { success: 'Reset to the standard layout.' }).then(onChanged),
  });
  return (
    <Space wrap>
      <Button icon={<SafetyCertificateOutlined />} loading={busy} onClick={() => void run(() => layoutService.validate(layout.id)).then((v) => v && onValidated(v))}>Validate</Button>
      {canConfigure && layout.isStandard && <Button icon={<CopyOutlined />} onClick={() => void run(() => layoutService.customise(layout.kind), { success: 'Company layout created.' }).then(onChanged)}>Customise</Button>}
      {canConfigure && !layout.isStandard && <Button type="primary" icon={<EditOutlined />} onClick={onEdit}>Edit</Button>}
      {canConfigure && !layout.isStandard && <Button danger icon={<RollbackOutlined />} onClick={reset}>Reset to standard</Button>}
    </Space>
  );
}

function useLayout(kind: LayoutKind) {
  const { state, reload } = useAsyncData((signal) => layoutService.effective(kind, signal), [kind]);
  const [validation, setValidation] = useState<{ readonly id: string; readonly result: LayoutValidation } | null>(null);
  const layout = state.data;
  const shown = layout && validation?.id === layout.id ? validation.result : layout?.validation;
  return { state, reload, layout, validation: shown, setValidation: (result: LayoutValidation) => layout && setValidation({ id: layout.id, result }) };
}

/** One statement's effective layout: summary, validation, line tree; customise, edit, validate, reset (plan §2.3). */
export function LayoutTab({ kind, form }: { readonly kind: LayoutKind; readonly form: ReportForm }) {
  const { has } = usePermissions();
  const { modal } = App.useApp();
  const { state, reload, layout, validation, setValidation } = useLayout(kind);
  const [editing, setEditing] = useState(false);
  if (state.phase === 'failed' && !layout) return <LoadError error={state.error} onRetry={() => void reload()} />;
  if (!layout || !validation) return <Skeleton active paragraph={{ rows: 8 }} />;
  const canConfigure = has(ReportViewerPermissions.layoutConfigure) && form.companyWide;
  const stale = () => void modal.warning({ title: 'The layout was changed', content: 'Someone else changed this layout, or it was reset. It is reloaded now; apply your changes again.', onOk: () => { setEditing(false); void reload(); } });
  if (editing) return <LayoutEditor layout={layout} form={form} onSaved={() => { setEditing(false); void reload(); }} onCancel={() => setEditing(false)} onStale={stale} />;
  return (
    <div className="flex flex-col gap-4">
      <div className="flex flex-wrap items-start justify-between gap-2"><Summary layout={layout} /><Actions layout={layout} canConfigure={canConfigure} onChanged={() => void reload()} onEdit={() => setEditing(true)} onValidated={setValidation} /></div>
      <ValidationPanel validation={validation} />
      <LayoutLinesTable lines={layout.lines} form={form} issues={validation.errors} />
    </div>
  );
}
