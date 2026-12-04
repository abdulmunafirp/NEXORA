import { useState } from 'react';
import { JournalViewDrawer } from '@/domains/accounts/components/journals/JournalViewDrawer';
import { ScreenHelpButton } from '@/domains/help/components/ScreenHelpButton';
import { voucherRegisterExport } from '../components/registers/registerExport';
import { MultiSelectField, SelectField } from '../components/registers/registerFields';
import { VoucherRegisterTable, VoucherTotals } from '../components/registers/voucherRegisterTable';
import { ExportMenu } from '../components/viewer/ExportMenu';
import { BranchField, DateRangeFields } from '../components/viewer/ParamFields';
import { PartyField } from '../components/viewer/PartyField';
import { ReportShell } from '../components/viewer/ReportShell';
import { ReportViewer } from '../components/viewer/ReportViewer';
import { allPages, usePagedReportScreen, useScreenExport } from '../hooks/usePagedReport';
import { defaultDates } from '../models/drillDown';
import { VOUCHER_MODES, VOUCHER_TYPES, type VoucherRegister, type VoucherRow } from '../models/registerModels';
import { accountName, bankCashOptions, listText, valueOptions } from '../models/registerOptions';
import type { ReportForm } from '../models/reportModels';
import { single, type ReportParams } from '../models/reportParams';

const SPEC = {
  report: 'voucher-register' as const,
  keys: ['from', 'to', 'voucherTypes', 'bankAccountIds', 'mode', 'partyId', 'unitIds'],
  complete: (p: ReportParams) => single(p, 'from') !== undefined && single(p, 'to') !== undefined,
  defaults: defaultDates,
};

interface FieldsProps {
  readonly form: ReportForm;
  readonly params: ReportParams;
  readonly onChange: (p: ReportParams) => void;
  readonly data: VoucherRegister | null;
}

/** Name of the filtered party from the answer (the search list may not contain it). */
const partyLabel = (data: VoucherRegister | null, partyId: string | undefined) => data?.vouchers.items.find((v) => v.partyId === partyId)?.partyName ?? undefined;

function Fields({ form, params, onChange, data }: FieldsProps) {
  return (
    <>
      <DateRangeFields params={params} onChange={onChange} />
      <MultiSelectField name="voucherTypes" label="Voucher types" options={valueOptions(VOUCHER_TYPES)} params={params} onChange={onChange} />
      <MultiSelectField name="bankAccountIds" label="Bank / cash accounts" options={bankCashOptions(form)} params={params} onChange={onChange} />
      <SelectField name="mode" label="Mode" options={valueOptions(VOUCHER_MODES)} placeholder="Bank and cash" params={params} onChange={onChange} />
      <PartyField report="voucher-register" params={params} onChange={onChange} chosenLabel={partyLabel(data, single(params, 'partyId'))} />
      <BranchField form={form} params={params} onChange={onChange} />
    </>
  );
}

const extrasOf = (form: ReportForm, p: ReportParams, data: VoucherRegister | null) => [listText(p, 'voucherTypes', 'Types'), listText(p, 'bankAccountIds', 'Accounts', accountName(form)),
  single(p, 'mode') ? `Mode: ${single(p, 'mode')}` : '', single(p, 'partyId') ? `Party: ${partyLabel(data, single(p, 'partyId')) ?? 'chosen party'}` : ''].filter((t) => t !== '');

function Screen({ form }: { readonly form: ReportForm }) {
  const { screen, paging, data } = usePagedReportScreen<VoucherRegister>(SPEC, form);
  const [journalId, setJournalId] = useState<string | null>(null);
  const control = useScreenExport({
    form, report: SPEC.report, screen, data, extras: extrasOf(form, screen.applied, data),
    build: async (d) => voucherRegisterExport(d, await allPages<VoucherRegister, VoucherRow>(SPEC.report, screen.applied, d.vouchers.totalCount, (a) => a.vouchers.items)),
  });
  return (
    <ReportViewer form={form} screen={screen} fields={<Fields form={form} params={screen.draft} onChange={screen.setDraft} data={data} />} actions={<ExportMenu control={control} />} meta={(d) => d.meta}>
      {(register) => (
        <>
          <VoucherTotals register={register} />
          <VoucherRegisterTable register={register} loading={screen.data.state.phase === 'loading'} page={paging.page} onPage={paging.setPage} onOpen={setJournalId} />
          {journalId && <JournalViewDrawer journalId={journalId} onClose={() => setJournalId(null)} onOpen={setJournalId} />}
        </>
      )}
    </ReportViewer>
  );
}

/** Reports → Voucher register (RegistersAndSubledgerReports.md §1.2; C6 plan §2.5). */
export default function VoucherRegisterPage() {
  return (
    <ReportShell help={<ScreenHelpButton />} report="voucher-register" title="Voucher register" subtitle="receipts, payments and contra vouchers with bank / cash account, instrument and party.">
      {(form) => <Screen form={form} />}
    </ReportShell>
  );
}
