import { Descriptions, Empty, Skeleton, Tag } from 'antd';
import type { ReactNode } from 'react';
import { ActiveTag } from '@/shared/components/ActiveTag';
import { LoadError } from '@/shared/components/LoadError';
import { useChartNode, type ChartNodeDetails as Details } from '../../hooks/useChartData';
import { ACCOUNT_TYPE_COLORS, type AccountType, type ChartTreeNode, type LedgerAccount, type StatementClassification } from '../../models/chartModels';
import type { ChartEditor } from './chartEditor';
import { NodeActions } from './NodeActions';

interface NodeDetailsPanelProps {
  readonly node: ChartTreeNode | null;
  readonly types: readonly AccountType[];
  readonly classifications: readonly StatementClassification[];
  readonly canChange: boolean;
  readonly onEdit: (editor: ChartEditor) => void;
  readonly onChanged: () => void;
}

/** Details of the selected type, group or account, with the actions the user may take (ChartOfAccounts.md §1.7). */
export function NodeDetailsPanel({ node, types, classifications, canChange, onEdit, onChanged }: NodeDetailsPanelProps) {
  const { state, reload } = useChartNode(node);
  if (!node) return <Empty description="Select a type, group or account in the tree." />;
  if (state.phase === 'failed') return <LoadError error={state.error} onRetry={() => void reload()} />;
  if (node.kind !== 'Type' && !state.data) return <Skeleton active />;
  const refresh = () => { void reload(); onChanged(); };
  const type = types.find((t) => t.code === node.accountTypeCode);
  return (
    <div className="flex flex-col gap-4">
      <NodeActions node={node} details={state.data ?? null} canChange={canChange} onEdit={onEdit} onChanged={refresh} />
      <NodeFacts node={node} details={state.data ?? null} typeName={type?.name ?? node.accountTypeCode} classifications={classifications} />
    </div>
  );
}

interface NodeFactsProps {
  readonly node: ChartTreeNode;
  readonly details: Details | null;
  readonly typeName: string;
  readonly classifications: readonly StatementClassification[];
}

function NodeFacts({ node, details, typeName, classifications }: NodeFactsProps) {
  const typeTag = <Tag color={ACCOUNT_TYPE_COLORS[node.accountTypeCode]}>{typeName}</Tag>;
  if (!details) {
    return <Descriptions size="small" bordered column={1} items={[{ label: 'Type', children: typeTag }, { label: 'Normal balance', children: node.normalBalance }]} />;
  }
  if (details.kind === 'Group') {
    const g = details.group;
    return (
      <Descriptions size="small" bordered column={{ xs: 1, md: 2 }} items={[
        { label: 'Code', children: g.code }, { label: 'Name', children: g.name }, { label: 'Type', children: typeTag },
        { label: 'Level', children: g.depth }, { label: 'Status', children: <ActiveTag active={g.active} /> }, { label: 'Display order', children: g.sortOrder },
      ]} />
    );
  }
  return <AccountFacts account={details.account} typeTag={typeTag} classifications={classifications} />;
}

interface AccountFactsProps {
  readonly account: LedgerAccount;
  readonly typeTag: ReactNode;
  readonly classifications: readonly StatementClassification[];
}

function AccountFacts({ account: a, typeTag, classifications }: AccountFactsProps) {
  const classification = classifications.find((c) => c.code === a.statementClassificationCode)?.name ?? a.statementClassificationCode;
  return (
    <Descriptions size="small" bordered column={{ xs: 1, md: 2 }} items={[
      { label: 'Code', children: a.code }, { label: 'Name', children: a.name }, { label: 'Type', children: typeTag },
      { label: 'Group', children: `${a.groupCode} ${a.groupName}` }, { label: 'Normal balance', children: a.isContra ? `${a.normalBalance} (contra)` : a.normalBalance },
      { label: 'Classification', children: classification }, { label: 'Cash flow', children: a.cashFlowCategory }, { label: 'Control', children: a.controlKind ?? '—' },
      { label: 'Posting allowed', children: a.isPostingAllowed ? 'Yes' : 'No' }, { label: 'Currency', children: a.currencyCode },
      { label: 'Status', children: <ActiveTag active={a.active} /> }, { label: 'Notes', children: a.description ?? '—' },
    ]} />
  );
}
