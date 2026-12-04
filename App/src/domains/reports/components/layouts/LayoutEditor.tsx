import { ArrowDownOutlined, ArrowLeftOutlined, ArrowRightOutlined, ArrowUpOutlined, DeleteOutlined, PlusOutlined, SubnodeOutlined } from '@ant-design/icons';
import { Alert, App, Button, Card, Empty, Space, Tooltip } from 'antd';
import { useState } from 'react';
import { AppError } from '@/shared/errors/AppError';
import { useAction } from '@/shared/hooks/useAction';
import type { LayoutIssue, LayoutKind, LayoutLine, StatementLayout } from '../../models/layoutModels';
import { addLine, deleteLine, indentLine, moveLine, outdentLine, subtreeCodes, updateLine } from '../../models/layoutTree';
import type { ReportForm } from '../../models/reportModels';
import { layoutService } from '../../services/layoutService';
import { LayoutLinesTable } from './LayoutLinesTable';
import { LineEditor } from './LineEditor';

interface LayoutEditorProps {
  readonly layout: StatementLayout;
  readonly form: ReportForm;
  readonly onSaved: (layout: StatementLayout) => void;
  readonly onCancel: () => void;
  /** 409: the layout was changed elsewhere (or is no longer a company copy) – reload it. */
  readonly onStale: () => void;
}

/** Server validation errors of a refused save, by line code (field = line code, else 'lines'). */
function issuesOf(error: unknown): LayoutIssue[] {
  if (!(error instanceof AppError) || error.status !== 400) return [];
  return error.errors.map((e) => ({ code: e.code, lineCode: e.field && e.field !== 'lines' ? e.field : null, message: e.message }));
}

interface ToolbarProps {
  readonly selected: string | null;
  readonly lines: readonly LayoutLine[];
  readonly change: (next: LayoutLine[], select?: string | null) => void;
}

function Toolbar({ selected, lines, change }: ToolbarProps) {
  const { modal } = App.useApp();
  const remove = (code: string) => {
    const count = subtreeCodes(lines, code).size;
    if (count === 1) change(deleteLine(lines, code), null);
    else void modal.confirm({ title: `Delete ${code} and the ${count - 1} lines below it?`, okButtonProps: { danger: true }, onOk: () => change(deleteLine(lines, code), null) });
  };
  const add = (asChild: boolean) => { const result = addLine(lines, selected, asChild); change(result.lines, result.code); };
  const on = (work: (code: string) => void) => () => { if (selected) work(selected); };
  return (
    <Space wrap>
      <Button icon={<PlusOutlined />} onClick={() => add(false)}>Add line</Button>
      <Button icon={<SubnodeOutlined />} disabled={!selected} onClick={() => add(true)}>Add child</Button>
      <Tooltip title="Move up"><Button icon={<ArrowUpOutlined />} aria-label="Move up" disabled={!selected} onClick={on((c) => change(moveLine(lines, c, -1)))} /></Tooltip>
      <Tooltip title="Move down"><Button icon={<ArrowDownOutlined />} aria-label="Move down" disabled={!selected} onClick={on((c) => change(moveLine(lines, c, 1)))} /></Tooltip>
      <Tooltip title="Outdent"><Button icon={<ArrowLeftOutlined />} aria-label="Outdent" disabled={!selected} onClick={on((c) => change(outdentLine(lines, c)))} /></Tooltip>
      <Tooltip title="Indent under the line above"><Button icon={<ArrowRightOutlined />} aria-label="Indent" disabled={!selected} onClick={on((c) => change(indentLine(lines, c)))} /></Tooltip>
      <Button danger icon={<DeleteOutlined />} disabled={!selected} onClick={on(remove)}>Delete</Button>
    </Space>
  );
}

function useSave(layout: StatementLayout, lines: readonly LayoutLine[], props: Pick<LayoutEditorProps, 'onSaved' | 'onStale'>) {
  const { run, busy } = useAction();
  const [issues, setIssues] = useState<LayoutIssue[]>([]);
  const save = () => void run(async () => {
    const saved = await layoutService.update(layout.id, lines, layout.rowVersion);
    setIssues([]);
    props.onSaved(saved);
  }, {
    success: 'Layout saved.',
    onError: (error) => {
      if (error instanceof AppError && error.status === 409) { props.onStale(); return true; }
      setIssues(issuesOf(error));
      return issuesOf(error).length > 0;
    },
  });
  return { save, busy, issues };
}

/** Tree editor of a company layout (W11): add / move / indent / delete lines, the selected line's fields, save. */
export function LayoutEditor({ layout, form, onSaved, onCancel, onStale }: LayoutEditorProps) {
  const [lines, setLines] = useState<LayoutLine[]>([...layout.lines]);
  const [selected, setSelected] = useState<string | null>(null);
  const { save, busy, issues } = useSave(layout, lines, { onSaved, onStale });
  const change = (next: LayoutLine[], select?: string | null) => { setLines(next); if (select !== undefined) setSelected(select); };
  const line = lines.find((l) => l.code === selected);
  const edit = (patch: Partial<LayoutLine>) => change(updateLine(lines, line?.code ?? '', patch), patch.code ?? line?.code ?? null);
  return (
    <div className="flex flex-col gap-4">
      <div className="flex flex-wrap justify-between gap-2">
        <Toolbar selected={selected} lines={lines} change={change} />
        <Space><Button onClick={onCancel}>Cancel</Button><Button type="primary" loading={busy} onClick={save}>Save</Button></Space>
      </div>
      {issues.length > 0 && <Alert type="error" showIcon message="The layout was not saved" description={<ul className="m-0 pl-4">{issues.map((i) => <li key={`${i.lineCode ?? ''}-${i.message}`}>{i.message}</li>)}</ul>} />}
      <div className="grid gap-4 xl:grid-cols-[3fr_2fr]">
        <LayoutLinesTable lines={lines} form={form} issues={issues} selected={selected} onSelect={setSelected} />
        <Card size="small" title={line ? `Line ${line.code}` : 'Line'}>
          {line ? <LineEditor kind={layout.kind as LayoutKind} line={line} lines={lines} form={form} onChange={edit} /> : <Empty description="Select a line to edit it." />}
        </Card>
      </div>
    </div>
  );
}
