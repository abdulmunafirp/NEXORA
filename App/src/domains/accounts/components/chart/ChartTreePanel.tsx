import { Card, Input, Skeleton } from 'antd';
import { useState } from 'react';
import { LoadError } from '@/shared/components/LoadError';
import { insetCardHeaderStyles } from '@/shared/theme/theme';
import type { useChartProfile, useChartTree } from '../../hooks/useChartData';
import type { AccountType, ChartTemplate, ChartTreeNode, StatementClassification } from '../../models/chartModels';
import type { ChartEditor } from './chartEditor';
import { ChartTreeView } from './ChartTreeView';
import { EmptyChart } from './EmptyChart';
import { NodeDetailsPanel } from './NodeDetailsPanel';

interface ChartTreePanelProps {
  readonly tree: ReturnType<typeof useChartTree>;
  readonly profile: ReturnType<typeof useChartProfile>;
  readonly types: readonly AccountType[];
  readonly classifications: readonly StatementClassification[];
  readonly templates: readonly ChartTemplate[];
  readonly canChange: boolean;
  readonly selected: ChartTreeNode | null;
  readonly onSelect: (node: ChartTreeNode | null) => void;
  readonly onEdit: (editor: ChartEditor) => void;
  readonly onChanged: () => void;
  /** Changes after every save; remounts the details panel so it shows the saved state. */
  readonly version: number;
}

/** Tree on the left (search filters it), details of the selected node on the right; stacked on phones and tablets. */
export function ChartTreePanel(props: ChartTreePanelProps) {
  const { tree, canChange, selected, onSelect, onEdit, onChanged } = props;
  const [search, setSearch] = useState('');
  if (tree.state.phase === 'failed' && !tree.state.data) return <LoadError error={tree.state.error} onRetry={() => void tree.reload()} />;
  const chart = tree.state.data;
  if (!chart) return <Skeleton active paragraph={{ rows: 8 }} />;
  if (chart.isEmpty) {
    const { profile } = props;
    if (profile.state.phase === 'failed' && !profile.state.data) return <LoadError error={profile.state.error} onRetry={() => void profile.reload()} />;
    if (!profile.state.data) return <Skeleton active paragraph={{ rows: 4 }} />;
    return (
      <Card>
        <EmptyChart templates={props.templates} profile={profile.state.data} canChange={canChange} onApplied={onChanged}
          onAddRoot={() => onEdit({ kind: 'group', group: null, parent: null, typeCode: null })} />
      </Card>
    );
  }
  return (
    <div className="grid grid-cols-1 gap-6 lg:grid-cols-[minmax(320px,2fr)_3fr]">
      <Card title={`Chart (${chart.groupCount} groups, ${chart.accountCount} accounts)`} styles={insetCardHeaderStyles}>
        <Input.Search allowClear placeholder="Filter by code or name" className="mb-3" onChange={(e) => setSearch(e.target.value)} />
        <ChartTreeView nodes={chart.nodes} search={search} selectedKey={selected?.key ?? null} onSelect={onSelect} />
      </Card>
      <Card title="Details" styles={insetCardHeaderStyles}>
        <NodeDetailsPanel key={`${selected?.key ?? 'none'}:${props.version}`} node={selected} types={props.types} classifications={props.classifications} canChange={canChange} onEdit={onEdit} onChanged={onChanged} />
      </Card>
    </div>
  );
}
