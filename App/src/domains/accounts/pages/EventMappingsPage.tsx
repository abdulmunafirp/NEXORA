import { AppstoreAddOutlined, PlusOutlined } from '@ant-design/icons';
import { Button, Card, Empty, Skeleton, Table, Tabs, Tag, Typography } from 'antd';
import { useState } from 'react';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { ScreenHelpButton } from '@/domains/help/components/ScreenHelpButton';
import { LoadError } from '@/shared/components/LoadError';
import { PageHeader } from '@/shared/components/PageHeader';
import { AccountingContextNotice } from '../components/AccountingContextNotice';
import { ApplyMappingSetModal } from '../components/events/ApplyMappingSetModal';
import { MAPPING_RULE_COLUMNS } from '../components/events/eventColumns';
import { MappingRuleDrawer } from '../components/events/MappingRuleDrawer';
import { SimulatePanel } from '../components/events/SimulatePanel';
import { useAccountingContext } from '../hooks/useChartData';
import { useEventMappingForm, useEventRules, type EventMappingForm } from '../hooks/useEventMappingData';
import { AccountsPermissions } from '../models/accountsPermissions';
import type { EventDefinition, MappingRule } from '../models/eventModels';

/** Accounts → Accounting event mappings (AccountingEventMapping.md §1.8). */
export default function EventMappingsPage() {
  const context = useAccountingContext();
  const form = useEventMappingForm();
  const [applying, setApplying] = useState(false);
  const [applied, setApplied] = useState(0);
  const ready = context.state.data?.isFinancialEntity === true && form.state.data !== undefined;
  const body = () => {
    const failed = [context.state, form.state].find((s) => s.phase === 'failed');
    if (failed && 'error' in failed) return <LoadError error={failed.error} onRetry={() => { void context.reload(); void form.reload(); }} />;
    if (!context.state.data || !form.state.data) return <Skeleton active paragraph={{ rows: 10 }} />;
    if (!context.state.data.isFinancialEntity) return <AccountingContextNotice context={context.state.data} />;
    return <MappingsWorkspace key={applied} form={form.state.data} canChange={context.state.data.canHoldAccounts} onChanged={() => void form.reload()} />;
  };
  return (
    <div className="flex flex-col gap-6">
      <PageHeader title="Accounting event mappings" titleExtra={<ScreenHelpButton />} subtitle="Which ledger accounts the automatic postings of other modules use."
        actions={ready && <Button icon={<AppstoreAddOutlined />} onClick={() => setApplying(true)}>Apply mapping set</Button>} />
      {body()}
      {applying && <ApplyMappingSetModal canChange={context.state.data?.canHoldAccounts === true} onClose={() => setApplying(false)}
        onApplied={() => { setApplying(false); setApplied((n) => n + 1); void form.reload(); }} />}
    </div>
  );
}

const EVENT_COLUMNS = [
  { key: 'name', title: 'Event', render: (_: unknown, d: EventDefinition) => <span><b>{d.name}</b><br /><span className="text-xs text-ink-muted">{d.code} · {d.sourceModule}</span></span> },
  { key: 'complete', title: 'Mapping', width: 120, render: (_: unknown, d: EventDefinition) => (d.complete ? <Tag color="success">Complete</Tag> : <Tag color="warning" title={d.gaps.join(', ')}>Incomplete</Tag>) },
];

function MappingsWorkspace({ form, canChange, onChanged }: { readonly form: EventMappingForm; readonly canChange: boolean; readonly onChanged: () => void }) {
  const [selected, setSelected] = useState<string | null>(form.definitions[0]?.code ?? null);
  const definition = form.definitions.find((d) => d.code === selected) ?? null;
  return (
    <div className="grid gap-4 lg:grid-cols-[minmax(280px,1fr)_2fr]">
      <Card size="small" title="Event catalogue">
        <Table<EventDefinition> rowKey="code" size="small" pagination={false} columns={EVENT_COLUMNS} dataSource={[...form.definitions]}
          onRow={(d) => ({ onClick: () => setSelected(d.code), className: d.code === selected ? 'cursor-pointer bg-blue-50 dark:bg-blue-950' : 'cursor-pointer' })} />
      </Card>
      {definition ? <EventDetail key={definition.code} definition={definition} form={form} canChange={canChange} onChanged={onChanged} /> : <Empty description="Choose an event." />}
    </div>
  );
}

function EventDetail({ definition, form, canChange, onChanged }: { readonly definition: EventDefinition; readonly form: EventMappingForm; readonly canChange: boolean; readonly onChanged: () => void }) {
  const { has } = usePermissions();
  const rules = useEventRules(definition.code);
  const [opened, setOpened] = useState<MappingRule | null | undefined>(undefined);
  const canConfigure = canChange && has(AccountsPermissions.eventConfigure);
  const saved = () => { setOpened(undefined); void rules.reload(); onChanged(); };
  const rulesTab = (
    <div className="flex flex-col gap-3">
      {!definition.complete && <Typography.Text type="warning">Missing company-wide rules: {definition.gaps.join(', ')}.</Typography.Text>}
      {canConfigure && <Button type="primary" icon={<PlusOutlined />} className="self-start" onClick={() => setOpened(null)}>New rule</Button>}
      {rules.state.phase === 'failed' ? <LoadError error={rules.state.error} onRetry={() => void rules.reload()} />
        : <Table<MappingRule> rowKey="id" size="small" pagination={false} loading={rules.state.phase === 'loading'} columns={MAPPING_RULE_COLUMNS} dataSource={[...(rules.state.data ?? [])]}
            onRow={(r) => ({ onClick: () => setOpened(r), className: 'cursor-pointer' })} scroll={{ x: 720 }} locale={{ emptyText: 'No rules yet.' }} />}
    </div>
  );
  return (
    <Card size="small" title={definition.name} extra={<Tag>v{definition.version}</Tag>}>
      {definition.description && <Typography.Paragraph type="secondary">{definition.description}</Typography.Paragraph>}
      <Tabs items={[
        { key: 'rules', label: 'Rules', children: rulesTab },
        ...(has(AccountsPermissions.eventSimulate) ? [{ key: 'simulate', label: 'Simulate', children: <SimulatePanel definition={definition} form={form} /> }] : []),
      ]} />
      {opened !== undefined && <MappingRuleDrawer definition={definition} rule={opened} form={form} canConfigure={canConfigure} onClose={() => setOpened(undefined)} onSaved={saved} />}
    </Card>
  );
}
