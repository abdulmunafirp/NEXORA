import { PlusOutlined } from '@ant-design/icons';
import { Button, Card } from 'antd';
import { useState } from 'react';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { ScreenHelpButton } from '@/domains/help/components/ScreenHelpButton';
import { DataTable } from '@/shared/components/data-table';
import { LoadError } from '@/shared/components/LoadError';
import { PageHeader } from '@/shared/components/PageHeader';
import { RULE_COLUMNS } from '../components/rules/ruleColumns';
import { RuleDrawer } from '../components/rules/RuleDrawer';
import { useApprovalRulesTable, useRuleFormData } from '../hooks/useApprovalData';
import { AccountsPermissions } from '../models/accountsPermissions';
import type { ApprovalRule } from '../models/approvalModels';

/** Undefined = drawer closed, null = new rule. */
type Opened = ApprovalRule | null | undefined;

/** Accounts → Approval rules (ApprovalWorkflow.md §1.5): who approves which journals, by branch, amount and level. */
export default function ApprovalRulesPage() {
  const [opened, setOpened] = useState<Opened>(undefined);
  const { list, page, query, setQuery, reset, exporter } = useApprovalRulesTable();
  const form = useRuleFormData();
  const canConfigure = usePermissions().has(AccountsPermissions.ruleConfigure);
  const newRule = canConfigure && <Button type="primary" icon={<PlusOutlined />} onClick={() => setOpened(null)}>New rule</Button>;
  const saved = () => { setOpened(undefined); void list.reload(); };
  return (
    <div className="flex flex-col gap-6">
      <PageHeader title="Approval rules" titleExtra={<ScreenHelpButton />} subtitle="Which roles approve journals of the active company, by branch and amount, level by level." />
      <Card>
        {list.state.phase === 'failed' && !list.state.data
          ? <LoadError error={list.state.error} onRetry={() => void list.reload()} />
          : <DataTable<ApprovalRule> rowKey={(r) => r.id} columns={RULE_COLUMNS} page={page} loading={list.state.phase === 'loading'} query={query} onQueryChange={setQuery}
              onReset={reset} exporter={exporter} onRowClick={setOpened} toolbarExtra={newRule} searchPlaceholder="Search rules" scrollX={900}
              emptyText="No approval rules: submitted journals are approved automatically (or rejected when the company requires a rule)." />}
      </Card>
      {form.state.phase === 'failed' && <LoadError error={form.state.error} onRetry={() => void form.reload()} />}
      {opened !== undefined && form.state.data && (
        <RuleDrawer rule={opened} roles={form.state.data.roles} branches={form.state.data.branches} canConfigure={canConfigure} onClose={() => setOpened(undefined)} onSaved={saved} />
      )}
    </div>
  );
}
