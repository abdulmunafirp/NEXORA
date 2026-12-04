import { ScreenHelpButton } from '@/domains/help/components/ScreenHelpButton';
import { Card, Tabs } from 'antd';
import { useSearchParams } from 'react-router';
import { LayoutTab } from '../components/layouts/LayoutTab';
import { ReportShell } from '../components/viewer/ReportShell';
import { LAYOUT_KINDS, type LayoutKind } from '../models/layoutModels';
import type { ReportForm } from '../models/reportModels';

function Screen({ form }: { readonly form: ReportForm }) {
  const [search, setSearch] = useSearchParams();
  const kind = (LAYOUT_KINDS.find((k) => k.kind === search.get('kind'))?.kind ?? 'BS') as LayoutKind;
  return (
    <Card>
      <Tabs activeKey={kind} onChange={(k) => setSearch({ kind: k })} destroyOnHidden
        items={LAYOUT_KINDS.map((k) => ({ key: k.kind, label: k.label, children: <LayoutTab kind={k.kind} form={form} /> }))} />
    </Card>
  );
}

/** Reports → Statement layouts (FinancialReports.md §1.1; C6 plan §2.3). */
export default function StatementLayoutsPage() {
  return (
    <ReportShell help={<ScreenHelpButton />} report="layouts" title="Statement layouts" subtitle="lines of the balance sheet, profit and loss and cash flow, and which accounts each line takes.">
      {(form) => <Screen form={form} />}
    </ReportShell>
  );
}
