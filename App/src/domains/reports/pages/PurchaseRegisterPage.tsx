import { ScreenHelpButton } from '@/domains/help/components/ScreenHelpButton';
import { CategoryFields } from '../components/opreports/categoryFields';
import { purchaseDocumentsExport, purchaseLinesExport } from '../components/opreports/operationalExport';
import { operationalExtras } from '../components/opreports/operationalScreen';
import { PurchaseRegisterTable } from '../components/opreports/purchaseRegisterTables';
import { MultiSelectField, SelectField } from '../components/registers/registerFields';
import { ExportMenu } from '../components/viewer/ExportMenu';
import { BranchField, DateRangeFields } from '../components/viewer/ParamFields';
import { PartyField } from '../components/viewer/PartyField';
import { ReportShell } from '../components/viewer/ReportShell';
import { ReportViewer } from '../components/viewer/ReportViewer';
import { allPages, usePagedReportScreen, useScreenExport } from '../hooks/usePagedReport';
import { categoryTexts } from '../models/categoryOptions';
import { defaultOperationalDates } from '../models/drillDown';
import {
  PURCHASE_DOCUMENT_TYPES, PURCHASE_LINE_KINDS, REGISTER_LEVELS, type PurchaseDocumentRow, type PurchaseLineRow, type PurchaseRegister,
} from '../models/operationalReportModels';
import { listText, valueOptions } from '../models/registerOptions';
import type { ReportForm } from '../models/reportModels';
import { single, type ReportParams } from '../models/reportParams';

const SPEC = {
  report: 'purchase-register' as const,
  keys: ['from', 'to', 'types', 'partyId', 'kinds', 'mainCategoryIds', 'categoryIds', 'level', 'unitIds'],
  complete: (p: ReportParams) => single(p, 'from') !== undefined && single(p, 'to') !== undefined,
  defaults: defaultOperationalDates,
  autoRun: true,
};

function Fields({ form, params, onChange }: { readonly form: ReportForm; readonly params: ReportParams; readonly onChange: (p: ReportParams) => void }) {
  return (
    <>
      <DateRangeFields params={params} onChange={onChange} />
      <MultiSelectField name="types" label="Document types" options={valueOptions(PURCHASE_DOCUMENT_TYPES)} params={params} onChange={onChange} />
      <PartyField report="purchase-register" label="Supplier" placeholder="All suppliers" params={params} onChange={onChange} />
      <MultiSelectField name="kinds" label="Line kinds" options={valueOptions(PURCHASE_LINE_KINDS)} params={params} onChange={onChange} />
      <CategoryFields form={form} params={params} onChange={onChange} />
      <SelectField name="level" label="Show" options={REGISTER_LEVELS} placeholder="Documents" params={params} onChange={onChange} />
      <BranchField form={form} params={params} onChange={onChange} />
    </>
  );
}

const exportOf = async (screen: ReportParams, d: PurchaseRegister) => (d.level === 'line'
  ? purchaseLinesExport(d, await allPages<PurchaseRegister, PurchaseLineRow>(SPEC.report, screen, d.lines?.totalCount ?? 0, (a) => a.lines?.items ?? []))
  : purchaseDocumentsExport(d, await allPages<PurchaseRegister, PurchaseDocumentRow>(SPEC.report, screen, d.documents?.totalCount ?? 0, (a) => a.documents?.items ?? [])));

function Screen({ form }: { readonly form: ReportForm }) {
  const { screen, paging, data } = usePagedReportScreen<PurchaseRegister>(SPEC, form);
  const extras = [listText(screen.applied, 'types', 'Types'), listText(screen.applied, 'kinds', 'Line kinds'), ...categoryTexts(form, screen.applied),
    ...operationalExtras(data?.meta)].filter((t) => t !== '');
  const control = useScreenExport({ form, report: SPEC.report, screen, data, extras, build: (d) => exportOf(screen.applied, d) });
  return (
    <ReportViewer form={form} screen={screen} fields={<Fields form={form} params={screen.draft} onChange={screen.setDraft} />} actions={<ExportMenu control={control} />} meta={(d) => d.meta}>
      {(register) => <PurchaseRegisterTable register={register} loading={screen.data.state.phase === 'loading'} page={paging.page} onPage={paging.setPage} />}
    </ReportViewer>
  );
}

/** Reports → Purchase register (OperationalReports.md §2.2; C12 plan E-C12-7). */
export default function PurchaseRegisterPage() {
  return (
    <ReportShell help={<ScreenHelpButton />} report="purchase-register" title="Purchase register" subtitle="posted supplier bills and purchase returns with weights and tax.">
      {(form) => <Screen form={form} />}
    </ReportShell>
  );
}
