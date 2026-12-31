import { Select } from 'antd';
import { useEffect, useState } from 'react';
import { useAsyncData } from '@/shared/hooks/useAsyncData';
import type { ReportKey } from '../../models/reportModels';
import { many, single, withParam, type ReportParams } from '../../models/reportParams';
import { reportService } from '../../services/reportService';
import { Field } from './ParamFields';

const SEARCH_DELAY_MS = 300;

/** The search text, applied after the user stops typing. */
function useDebounced(value: string): string {
  const [debounced, setDebounced] = useState(value);
  useEffect(() => {
    const timer = window.setTimeout(() => setDebounced(value), SEARCH_DELAY_MS);
    return () => window.clearTimeout(timer);
  }, [value]);
  return debounced;
}

/**
 * Parties of the screen's search (name or code, at most 50 answers; the receivable screens search customers and Both
 * parties, the payable screens suppliers and Both parties), with the chosen ones kept in the list.
 */
function usePartyOptions(report: ReportKey, chosen: readonly string[], chosenLabel: (id: string) => string | undefined) {
  const [search, setSearch] = useState('');
  const term = useDebounced(search);
  const { state } = useAsyncData((signal) => reportService.parties(report, term, null, signal), [report, term]);
  const options = (state.data ?? []).map((p) => ({ value: p.id, label: `${p.code} ${p.name}` }));
  for (const id of chosen) {
    if (!options.some((o) => o.value === id)) options.unshift({ value: id, label: chosenLabel(id) ?? 'Chosen party' });
  }
  return { options, loading: state.phase === 'loading', setSearch };
}

interface PartyFieldProps {
  readonly report: ReportKey;
  readonly params: ReportParams;
  readonly onChange: (params: ReportParams) => void;
  /** Label of the chosen party when it is not in the current search result (e.g. from the report answer). */
  readonly chosenLabel?: string | undefined;
  readonly label?: string;
  /** Text while nothing is chosen; a required party (statement) cannot be cleared. */
  readonly placeholder?: string;
  readonly required?: boolean;
  /** Query name of the party (default `partyId`; the sales register uses `customerId`). */
  readonly name?: string;
}

/** Customer / supplier (`partyId`) with a server search: an optional filter, or the required party of a statement. */
export function PartyField({ report, params, onChange, chosenLabel, label = 'Party', placeholder = 'All parties', required = false, name = 'partyId' }: PartyFieldProps) {
  const chosen = single(params, name);
  const { options, loading, setSearch } = usePartyOptions(report, chosen ? [chosen] : [], () => chosenLabel);
  return (
    <Field label={label}>
      <Select showSearch allowClear={!required} filterOption={false} className="min-w-56" options={options} value={chosen ?? null} placeholder={placeholder} aria-label={label}
        loading={loading} onSearch={setSearch} onChange={(v: string | undefined) => onChange(withParam(params, name, v))} />
    </Field>
  );
}

interface PartiesFieldProps {
  readonly report: ReportKey;
  readonly params: ReportParams;
  readonly onChange: (params: ReportParams) => void;
  readonly label: string;
  /** Names of chosen parties that are not in the current search result. */
  readonly names: (id: string) => string | undefined;
}

/** Several parties (`partyIds`) with a server search; empty = every party. */
export function PartiesField({ report, params, onChange, label, names }: PartiesFieldProps) {
  const chosen = many(params, 'partyIds');
  const { options, loading, setSearch } = usePartyOptions(report, chosen, names);
  return (
    <Field label={label}>
      <Select mode="multiple" showSearch allowClear filterOption={false} maxTagCount="responsive" className="w-64" options={options} value={[...chosen]}
        placeholder="All" aria-label={label} loading={loading} onSearch={setSearch} onChange={(v: string[]) => onChange(withParam(params, 'partyIds', v))} />
    </Field>
  );
}
