import { FilterOutlined, PlayCircleOutlined } from '@ant-design/icons';
import { Button, Drawer, Grid, Space } from 'antd';
import { useState, type ReactNode } from 'react';

interface ParameterBarProps {
  readonly children: ReactNode;
  /** False while a required parameter is missing. */
  readonly canRun: boolean;
  readonly running: boolean;
  readonly onRun: () => void;
  /** Export menu and other actions on the right. */
  readonly actions?: ReactNode;
}

function RunButton({ canRun, running, onRun }: Pick<ParameterBarProps, 'canRun' | 'running' | 'onRun'>) {
  return <Button type="primary" icon={<PlayCircleOutlined />} disabled={!canRun} loading={running} onClick={onRun}>Run</Button>;
}

/** The report's parameters and Run (plan §2.1); collapses into a drawer below `md`. */
export function ParameterBar({ children, canRun, running, onRun, actions }: ParameterBarProps) {
  const screens = Grid.useBreakpoint();
  const [open, setOpen] = useState(false);
  if (screens.md === false) {
    return (
      <div className="flex flex-wrap items-center justify-between gap-2">
        <Space wrap>
          <Button icon={<FilterOutlined />} onClick={() => setOpen(true)}>Parameters</Button>
          <RunButton canRun={canRun} running={running} onRun={onRun} />
        </Space>
        {actions}
        <Drawer title="Parameters" placement="bottom" size="large" open={open} onClose={() => setOpen(false)}
          extra={<RunButton canRun={canRun} running={running} onRun={() => { setOpen(false); onRun(); }} />}>
          <div className="flex flex-col gap-3">{children}</div>
        </Drawer>
      </div>
    );
  }
  return (
    <div className="flex flex-wrap items-end justify-between gap-3">
      <div className="flex flex-wrap items-end gap-3">{children}<RunButton canRun={canRun} running={running} onRun={onRun} /></div>
      {actions}
    </div>
  );
}
