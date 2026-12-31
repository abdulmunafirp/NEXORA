import { Alert, Modal, Select, Skeleton, Statistic, Table, Tabs, Tag, Typography } from 'antd';
import { useState } from 'react';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { describeError } from '@/shared/errors/errorDetails';
import { formatDateTime } from '@/shared/formatting/dateFormat';
import { useAction } from '@/shared/hooks/useAction';
import { useAsyncData } from '@/shared/hooks/useAsyncData';
import { AccountsPermissions } from '../../models/accountsPermissions';
import type { MappingSetAccountPlan, MappingSetAction, MappingSetApplication, MappingSetPlan, MappingSetRulePlan, MappingSetTemplate } from '../../models/eventModels';
import { eventService } from '../../services/eventService';

interface ApplyMappingSetModalProps {
  readonly canChange: boolean;
  readonly onClose: () => void;
  readonly onApplied: () => void;
}

const ACTION_COLOR: Readonly<Record<MappingSetAction, string>> = { Create: 'blue', Use: 'default', Add: 'green', Keep: 'default', Conflict: 'error' };
const ACTION_LABEL: Readonly<Record<MappingSetAction, string>> = { Create: 'Create', Use: 'Use existing', Add: 'Add', Keep: 'Keep yours', Conflict: 'Conflict' };

const actionTag = (action: MappingSetAction, problem: string | null) => <Tag color={ACTION_COLOR[action]} title={problem ?? undefined}>{ACTION_LABEL[action]}</Tag>;

/** Conflicts first, then the order of the set. */
const conflictsFirst = <T extends { readonly action: MappingSetAction }>(items: readonly T[]) =>
  [...items].sort((a, b) => Number(b.action === 'Conflict') - Number(a.action === 'Conflict'));

const ACCOUNT_COLUMNS = [
  { key: 'code', title: 'Code', dataIndex: 'code', width: 90 },
  { key: 'name', title: 'Account', dataIndex: 'name' },
  { key: 'group', title: 'Group', dataIndex: 'groupCode', width: 90 },
  { key: 'action', title: 'Action', width: 130, render: (_: unknown, a: MappingSetAccountPlan) => actionTag(a.action, a.problem) },
  { key: 'problem', title: 'Problem', render: (_: unknown, a: MappingSetAccountPlan) => a.problem ?? '' },
];

const RULE_COLUMNS = [
  { key: 'event', title: 'Event', dataIndex: 'eventCode' },
  { key: 'component', title: 'Amount', width: 150, render: (_: unknown, r: MappingSetRulePlan) => `${r.component} ${r.side}` },
  { key: 'target', title: 'Account', dataIndex: 'target', width: 150 },
  { key: 'action', title: 'Action', width: 120, render: (_: unknown, r: MappingSetRulePlan) => actionTag(r.action, r.problem) },
  { key: 'detail', title: 'Detail', render: (_: unknown, r: MappingSetRulePlan) => r.problem ?? (r.existingTarget ? `Your rule: ${r.existingTarget}` : '') },
];

const HISTORY_COLUMNS = [
  { key: 'at', title: 'Applied', width: 170, render: (_: unknown, a: MappingSetApplication) => formatDateTime(a.appliedAt) },
  { key: 'by', title: 'By', render: (_: unknown, a: MappingSetApplication) => a.appliedBy ?? '' },
  { key: 'set', title: 'Set', render: (_: unknown, a: MappingSetApplication) => `${a.templateCode} v${a.templateVersion}` },
  { key: 'accounts', title: 'Accounts created / used', width: 170, render: (_: unknown, a: MappingSetApplication) => `${a.accountsCreated} / ${a.accountsUsed}` },
  { key: 'rules', title: 'Rules added / kept', width: 150, render: (_: unknown, a: MappingSetApplication) => `${a.rulesAdded} / ${a.rulesKept}` },
];

function PlanSummary({ plan }: { readonly plan: MappingSetPlan }) {
  return (
    <div className="grid grid-cols-2 gap-3 sm:grid-cols-5">
      <Statistic title="Accounts to create" value={plan.accountsToCreate} />
      <Statistic title="Accounts used" value={plan.accountsUsed} />
      <Statistic title="Rules to add" value={plan.rulesToAdd} />
      <Statistic title="Rules kept" value={plan.rulesKept} />
      <Statistic title="Conflicts" value={plan.conflicts} {...(plan.conflicts > 0 ? { styles: { content: { color: 'var(--ant-color-error)' } } } : {})} />
    </div>
  );
}

function PlanView({ plan, applications }: { readonly plan: MappingSetPlan; readonly applications: readonly MappingSetApplication[] }) {
  return (
    <div className="flex flex-col gap-3">
      <PlanSummary plan={plan} />
      {plan.conflicts > 0 && <Alert type="error" showIcon message="The set cannot be applied yet." description="Fix the accounts or rules marked Conflict, then open this preview again. Nothing is written while a conflict remains." />}
      {plan.notes.map((note) => <Typography.Text key={note} type="secondary" className="text-xs">{note}</Typography.Text>)}
      <Tabs items={[
        { key: 'accounts', label: `Accounts (${plan.accounts.length})`, children: <Table<MappingSetAccountPlan> rowKey="code" size="small" columns={ACCOUNT_COLUMNS} dataSource={conflictsFirst(plan.accounts)} pagination={{ pageSize: 10, hideOnSinglePage: true }} /> },
        { key: 'rules', label: `Rules (${plan.rules.length})`, children: <Table<MappingSetRulePlan> rowKey={(r) => `${r.eventCode}|${r.component}|${r.side}`} size="small" columns={RULE_COLUMNS} dataSource={conflictsFirst(plan.rules)} pagination={{ pageSize: 10, hideOnSinglePage: true }} scroll={{ x: 760 }} /> },
        { key: 'history', label: `History (${applications.length})`, children: <Table<MappingSetApplication> rowKey="id" size="small" columns={HISTORY_COLUMNS} dataSource={[...applications]} pagination={false} locale={{ emptyText: 'Not applied yet.' }} scroll={{ x: 760 }} /> },
      ]} />
    </div>
  );
}

function TemplatePicker({ templates, value, onChange }: { readonly templates: readonly MappingSetTemplate[]; readonly value: string; readonly onChange: (code: string) => void }) {
  const picked = templates.find((t) => t.code === value);
  return (
    <div className="flex flex-col gap-1">
      <Select value={value} onChange={onChange} className="w-full"
        options={templates.map((t) => ({ value: t.code, label: `${t.name} (v${t.version}) – ${t.accountCount} accounts, ${t.ruleCount} rules over ${t.eventCount} events` }))} />
      {picked?.description && <Typography.Text type="secondary" className="text-xs">{picked.description}</Typography.Text>}
    </div>
  );
}

function useMappingSets() {
  return useAsyncData((signal) => eventService.mappingSets(signal), []);
}

function usePreview(template: MappingSetTemplate | undefined) {
  return useAsyncData(
    (signal) => (template ? eventService.previewMappingSet(template.code, template.version, signal) : Promise.resolve(null)),
    [template?.code, template?.version],
  );
}

/** Accounts → Accounting event mappings → Apply mapping set: preview (accounts, rules, history), then apply in one step (OperationalAccountingEvents.md §4). */
export function ApplyMappingSetModal({ canChange, onClose, onApplied }: ApplyMappingSetModalProps) {
  const { has } = usePermissions();
  const sets = useMappingSets();
  const templates = sets.state.data?.templates ?? [];
  const [code, setCode] = useState<string | null>(null);
  const template = templates.find((t) => t.code === code) ?? templates[0];
  const preview = usePreview(template);
  const { run, busy } = useAction();
  const plan = preview.state.data ?? null;
  const canApply = canChange && has(AccountsPermissions.eventApplyTemplate) && plan?.canApply === true && preview.state.phase === 'loaded';
  const apply = () => template && void run(() => eventService.applyMappingSet(template.code, template.version), { success: 'Mapping set applied.' })
    .then((result) => { if (result) onApplied(); });
  return (
    <Modal open width={960} title="Apply a mapping set" okText="Apply" onOk={apply} onCancel={onClose} confirmLoading={busy} okButtonProps={{ disabled: !canApply }} destroyOnHidden>
      <Typography.Paragraph type="secondary">
        Creates the accounts the set needs that your chart lacks and adds a company-wide rule wherever you have none. Your own rules are kept, conditional rules are not touched, and any conflict stops the whole apply.
      </Typography.Paragraph>
      <ModalBody sets={sets} templates={templates} template={template} onPick={setCode} preview={preview} plan={plan} />
    </Modal>
  );
}

interface ModalBodyProps {
  readonly sets: ReturnType<typeof useMappingSets>;
  readonly templates: readonly MappingSetTemplate[];
  readonly template: MappingSetTemplate | undefined;
  readonly onPick: (code: string) => void;
  readonly preview: ReturnType<typeof usePreview>;
  readonly plan: MappingSetPlan | null;
}

function ModalBody({ sets, templates, template, onPick, preview, plan }: ModalBodyProps) {
  if (sets.state.phase === 'failed') return <Alert type="error" showIcon message={describeError(sets.state.error)} />;
  if (!sets.state.data) return <Skeleton active paragraph={{ rows: 6 }} />;
  if (!template) return <Alert type="info" showIcon message="No mapping set is available." />;
  return (
    <div className="flex flex-col gap-4">
      <TemplatePicker templates={templates} value={template.code} onChange={onPick} />
      {preview.state.phase === 'failed' && <Alert type="warning" showIcon message={describeError(preview.state.error)} />}
      {preview.state.phase === 'loading' && !plan && <Skeleton active paragraph={{ rows: 6 }} />}
      {plan && <PlanView plan={plan} applications={sets.state.data.applications} />}
    </div>
  );
}
