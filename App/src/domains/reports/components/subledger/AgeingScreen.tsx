import { Typography } from 'antd';
import { formatAccountingDate } from '@/shared/formatting/dateFormat';
import { loadedData, useScreenExport } from '../../hooks/usePagedReport';
import { useReportScreen } from '../../hooks/useReportScreen';
import { defaultToday, partyStatementUrl } from '../../models/drillDown';
import { AGEING_BASES, AGEING_GROUPS, type Ageing } from '../../models/registerModels';
import { ageingText, valueOptions, type LedgerConfig } from '../../models/registerOptions';
import type { ReportForm } from '../../models/reportModels';
import { single, type ReportParams } from '../../models/reportParams';
import { MultiSelectField, SelectField, SwitchField } from '../registers/registerFields';
import { ExportMenu } from '../viewer/ExportMenu';
import { AsOfField, BranchField, ChoiceField } from '../viewer/ParamFields';
import { PartiesField } from '../viewer/PartyField';
import { ReportViewer } from '../viewer/ReportViewer';
import { AgeingChecks } from './AgeingChecks';
import { AgeingTable } from './ageingTable';
import { ageingExport } from './subledgerExport';

const KEYS = ['asOf', 'basis', 'groupBy', 'partyIds', 'categories', 'unitIds', 'includeItems'];
const complete = (p: ReportParams) => single(p, 'asOf') !== undefined;

interface FieldsProps {
  readonly config: LedgerConfig;
  readonly form: ReportForm;
  readonly params: ReportParams;
  readonly onChange: (p: ReportParams) => void;
  readonly data: Ageing | null;
}

function Fields({ config, form, params, onChange, data }: FieldsProps) {
  const names = (id: string) => data?.rows.find((r) => r.key === id)?.label;
  return (
    <>
      <AsOfField params={params} onChange={onChange} />
      <SelectField name="basis" label="Basis" options={AGEING_BASES} placeholder="Company default" params={params} onChange={onChange} />
      <ChoiceField name="groupBy" label="Group by" options={AGEING_GROUPS} fallback="party" params={params} onChange={onChange} />
      <PartiesField report={config.ageing} label={`${config.party}s`} names={names} params={params} onChange={onChange} />
      <MultiSelectField name="categories" label="Categories" options={valueOptions(form.partyCategories)} params={params} onChange={onChange} />
      <BranchField form={form} params={params} onChange={onChange} />
      <SwitchField name="includeItems" label="Open items" on="Shown" off="Hidden" params={params} onChange={onChange} />
    </>
  );
}

/** Receivable / payable ageing (RegistersAndSubledgerReports.md §1.3; C6 plan §2.5) of one ledger. */
export function AgeingScreen({ config, form }: { readonly config: LedgerConfig; readonly form: ReportForm }) {
  const screen = useReportScreen<Ageing>({ report: config.ageing, keys: KEYS, complete, defaults: defaultToday }, form);
  const data = loadedData(screen);
  const control = useScreenExport({
    form, report: config.ageing, screen, data, extras: ageingText(screen.applied, data?.basis), build: (d) => ageingExport(d, config.unallocated),
  });
  return (
    <ReportViewer form={form} screen={screen} fields={<Fields config={config} form={form} params={screen.draft} onChange={screen.setDraft} data={data} />}
      actions={<ExportMenu control={control} />} meta={(d) => d.meta}>
      {(ageing) => (
        <>
          <Typography.Text type="secondary">{`As of ${formatAccountingDate(ageing.asOf)} · ${ageingText(screen.applied, ageing.basis).join(' · ')}`}</Typography.Text>
          <AgeingTable ageing={ageing} unallocatedLabel={config.unallocated}
            statement={ageing.groupBy === 'party' ? (partyId) => partyStatementUrl(form, config.statementRoute, partyId, ageing.asOf, screen.unitIds) : null} />
          <AgeingChecks ageing={ageing} />
        </>
      )}
    </ReportViewer>
  );
}
