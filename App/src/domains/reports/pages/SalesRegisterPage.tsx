import { ScreenHelpButton } from '@/domains/help/components/ScreenHelpButton';
import { CategoryFields } from '../components/opreports/categoryFields';
import { salesDocumentsExport, salesLinesExport } from '../components/opreports/operationalExport';
import { operationalExtras } from '../components/opreports/operationalScreen';
import { SalesRegisterTable } from '../components/opreports/salesRegisterTables';
import { MultiSelectField, SelectField } from '../components/registers/registerFields';
import { ExportMenu } from '../components/viewer/ExportMenu';
import { BranchField, DateRangeFields } from '../components/viewer/ParamFields';
import { PartyField } from '../components/viewer/PartyField';
import { ReportShell } from '../components/viewer/ReportShell';
import { ReportViewer } from '../components/viewer/ReportViewer';
import { allPages, usePagedReportScreen, useScreenExport } from '../hooks/usePagedReport';
import { categoryTexts } from '../models/categoryOptions';
import { defaultOperationalDates } from '../models/drillDown';
import { REGISTER_LEVELS, SALES_DOCUMENT_TYPES, type SalesDocumentRow, type SalesLineRow, type SalesRegister } from '../models/operationalReportModels';
import { listText, valueOptions } from '../models/registerOptions';
import type { ReportForm } from '../models/reportModels';
import { single, type ReportParams } from '../models/reportParams';

const SPEC = {
  report: 'sales-register' as const,
  keys: ['from', 'to', 'types', 'customerId', 'mainCategoryIds', 'categoryIds', 'level', 'unitIds'],
  complete: (p: ReportParams) => single(p, 'from') !== undefined && single(p, 'to') !== undefined,
  defaults: defaultOperationalDates,
  autoRun: true,
};

function Fields({ form, params, onChange }: { readonly form: ReportForm; readonly params: ReportParams; readonly onChange: (p: ReportParams) => void }) {
  return (
    <>
      <DateRangeFields params={params} onChange={onChange} />
      <MultiSelectField name="types" label="Document types" options={valueOptions(SALES_DOCUMENT_TYPES)} params={params} onChange={onChange} />
      <PartyField report="sales-register" name="customerId" label="Customer" placeholder="All customers" params={params} onChange={onChange} />
      <CategoryFields form={form} params={params} onChange={onChange} />
      <SelectField name="level" label="Show" options={REGISTER_LEVELS} placeholder="Documents" params={params} onChange={onChange} />
      <BranchField form={form} params={params} onChange={onChange} />
    </>
  );
}

const exportOf = async (screen: ReportParams, d: SalesRegister) => (d.level === 'line'
  ? salesLinesExport(d, await allPages<SalesRegister, SalesLineRow>(SPEC.report, screen, d.lines?.totalCount ?? 0, (a) => a.lines?.items ?? []))
  : salesDocumentsExport(d, await allPages<SalesRegister, SalesDocumentRow>(SPEC.report, screen, d.documents?.totalCount ?? 0, (a) => a.documents?.items ?? [])));

function Screen({ form }: { readonly form: ReportForm }) {
  const { screen, paging, data } = usePagedReportScreen<SalesRegister>(SPEC, form);
  const control = useScreenExport({
    form, report: SPEC.report, screen, data, extras: [listText(screen.applied, 'types', 'Types'), ...categoryTexts(form, screen.applied), ...operationalExtras(data?.meta)].filter((t) => t !== ''),
    build: (d) => exportOf(screen.applied, d),
  });
  return (
    <ReportViewer form={form} screen={screen} fields={<Fields form={form} params={screen.draft} onChange={screen.setDraft} />} actions={<ExportMenu control={control} />} meta={(d) => d.meta}>
      {(register) => <SalesRegisterTable register={register} loading={screen.data.state.phase === 'loading'} page={paging.page} onPage={paging.setPage} />}
    </ReportViewer>
  );
}

/** Reports → Sales register (OperationalReports.md §2.1; C12 plan E-C12-7). */
export default function SalesRegisterPage() {
  return (
    <ReportShell help={<ScreenHelpButton />} report="sales-register" title="Sales register" subtitle="posted sales invoices and returns with weights, components, tax and tenders.">
      {(form) => <Screen form={form} />}
    </ReportShell>
  );
}
