import dayjs from 'dayjs';
import { ScreenHelpButton } from '@/domains/help/components/ScreenHelpButton';
import { CategoryFields } from '../components/opreports/categoryFields';
import { orderBookExport } from '../components/opreports/operationalExport';
import { operationalExtras } from '../components/opreports/operationalScreen';
import { OrderBookTable } from '../components/opreports/orderBookTable';
import { MultiSelectField, SwitchField } from '../components/registers/registerFields';
import { ExportMenu } from '../components/viewer/ExportMenu';
import { AsOfField, BranchField } from '../components/viewer/ParamFields';
import { PartyField } from '../components/viewer/PartyField';
import { ReportShell } from '../components/viewer/ReportShell';
import { ReportViewer } from '../components/viewer/ReportViewer';
import { allPages, usePagedReportScreen, useScreenExport } from '../hooks/usePagedReport';
import { categoryTexts } from '../models/categoryOptions';
import { ORDER_STATUSES, type OrderBook, type OrderBookRow } from '../models/operationalReportModels';
import { listText, valueOptions } from '../models/registerOptions';
import type { ReportForm } from '../models/reportModels';
import { single, type ReportParams } from '../models/reportParams';

const SPEC = {
  report: 'order-book' as const,
  keys: ['asOf', 'statuses', 'customerId', 'mainCategoryIds', 'categoryIds', 'overdueOnly', 'unitIds'],
  complete: (p: ReportParams) => single(p, 'asOf') !== undefined,
  defaults: (): ReportParams => ({ asOf: dayjs().format('YYYY-MM-DD') }),
  autoRun: true,
};

function Fields({ form, params, onChange }: { readonly form: ReportForm; readonly params: ReportParams; readonly onChange: (p: ReportParams) => void }) {
  return (
    <>
      <AsOfField params={params} onChange={onChange} />
      <MultiSelectField name="statuses" label="Statuses" options={valueOptions(ORDER_STATUSES)} placeholder="Open orders" params={params} onChange={onChange} />
      <PartyField report="order-book" name="customerId" label="Customer" placeholder="All customers" params={params} onChange={onChange} />
      <CategoryFields form={form} params={params} onChange={onChange} />
      <SwitchField name="overdueOnly" label="Overdue" on="Only overdue" off="All" params={params} onChange={onChange} />
      <BranchField form={form} params={params} onChange={onChange} />
    </>
  );
}

function Screen({ form }: { readonly form: ReportForm }) {
  const { screen, paging, data } = usePagedReportScreen<OrderBook>(SPEC, form);
  const extras = [listText(screen.applied, 'statuses', 'Statuses') || 'Open orders', single(screen.applied, 'overdueOnly') === 'true' ? 'Overdue only' : '',
    ...categoryTexts(form, screen.applied), ...operationalExtras(data?.meta)];
  const control = useScreenExport({
    form, report: SPEC.report, screen, data, extras: extras.filter((t) => t !== ''),
    build: async (d) => orderBookExport(d, await allPages<OrderBook, OrderBookRow>(SPEC.report, screen.applied, d.orders.totalCount, (a) => a.orders.items)),
  });
  return (
    <ReportViewer form={form} screen={screen} fields={<Fields form={form} params={screen.draft} onChange={screen.setDraft} />} actions={<ExportMenu control={control} />} meta={(d) => d.meta}>
      {(book) => <OrderBookTable book={book} loading={screen.data.state.phase === 'loading'} page={paging.page} onPage={paging.setPage} />}
    </ReportViewer>
  );
}

/** Reports → Order book (OperationalReports.md §2.4; C12 plan E-C12-7). */
export default function OrderBookPage() {
  return (
    <ReportShell help={<ScreenHelpButton />} report="order-book" title="Order book" subtitle="confirmed sales orders with locked rates, advances and days to the promised date.">
      {(form) => <Screen form={form} />}
    </ReportShell>
  );
}
