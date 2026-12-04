import { Collapse, Drawer, Typography } from 'antd';
import type { ReactNode } from 'react';
import { Link } from 'react-router';
import { useDrawerSize } from '@/shared/layout/useViewport';
import type { HelpItem, HelpTask, ScreenHelp } from '../models/helpModels';

const DRAWER_WIDTH = 560;

function Section({ title, children }: { readonly title: string; readonly children: ReactNode }) {
  return (
    <section className="mb-6">
      <Typography.Title level={5} className="mb-2!">{title}</Typography.Title>
      {children}
    </section>
  );
}

function ItemList({ items }: { readonly items: readonly HelpItem[] }) {
  return (
    <ul className="m-0 flex list-disc flex-col gap-2 pl-5">
      {items.map((item) => (
        <li key={item.title}><Typography.Text strong>{item.title}</Typography.Text> – {item.description}</li>
      ))}
    </ul>
  );
}

/** How-to tasks as collapsible panels with numbered steps (the first one open). */
function TaskList({ tasks }: { readonly tasks: readonly HelpTask[] }) {
  const items = tasks.map((task) => ({
    key: task.title,
    label: task.title,
    children: <ol className="m-0 flex list-decimal flex-col gap-1 pl-5">{task.steps.map((step) => <li key={step}>{step}</li>)}</ol>,
  }));
  return <Collapse size="small" items={items} defaultActiveKey={tasks[0] ? [tasks[0].title] : []} />;
}

function HelpBody({ help, onNavigate }: { readonly help: ScreenHelp; readonly onNavigate: () => void }) {
  return (
    <>
      <Section title="Purpose">{help.purpose.map((p) => <Typography.Paragraph key={p}>{p}</Typography.Paragraph>)}</Section>
      <Section title="Features and actions"><ItemList items={help.features} /></Section>
      <Section title="How to use this screen"><TaskList tasks={help.tasks} /></Section>
      <Section title="Business workflows"><ItemList items={help.workflows} /></Section>
      <Section title="Reports, insights and analysis"><ItemList items={help.insights} /></Section>
      <Section title="Permissions"><ItemList items={help.permissions} /></Section>
      {help.tips.length > 0 && <Section title="Tips"><ul className="m-0 flex list-disc flex-col gap-1 pl-5">{help.tips.map((t) => <li key={t}>{t}</li>)}</ul></Section>}
      {help.related.length > 0 && (
        <Section title="Related screens">
          <div className="flex flex-wrap gap-x-4 gap-y-1">{help.related.map((r) => <Link key={r.path} to={r.path} onClick={onNavigate}>{r.label}</Link>)}</div>
        </Section>
      )}
    </>
  );
}

interface ScreenHelpDrawerProps {
  readonly help: ScreenHelp;
  readonly open: boolean;
  readonly onClose: () => void;
}

/** The help of one menu screen, presented the same way for every screen; full width on phones. */
export function ScreenHelpDrawer({ help, open, onClose }: ScreenHelpDrawerProps) {
  const size = useDrawerSize(DRAWER_WIDTH);
  return (
    <Drawer open={open} onClose={onClose} size={size} title={`Help: ${help.screen}`} destroyOnHidden>
      <Typography.Paragraph type="secondary" className="text-base!">{help.summary}</Typography.Paragraph>
      <HelpBody help={help} onNavigate={onClose} />
    </Drawer>
  );
}
