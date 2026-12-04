import { many, single, type ReportParams } from './reportParams';
import { ReportViewerPermissions, type ReportForm, type ReportKey } from './reportModels';
import { AGEING_BASES, AGEING_GROUPS, SUMMARY_DIMENSIONS, type SubledgerLedger } from './registerModels';

export type Option = { readonly value: string; readonly label: string };

/** Plain options from a list of values. */
export const valueOptions = (values: readonly string[]): Option[] => values.map((v) => ({ value: v, label: v }));

/** Bank and cash ledger accounts of the company (control kind Bank / Cash) for the voucher register. */
export const bankCashOptions = (form: ReportForm): Option[] =>
  form.accounts.filter((a) => a.controlKind === 'Bank' || a.controlKind === 'Cash').map((a) => ({ value: a.id, label: `${a.code} ${a.name}` }));

const labelOf = (options: readonly Option[], value: string | undefined) => options.find((o) => o.value === value)?.label ?? value ?? '';

/** "Label: a, b" for a list parameter, '' when it is empty. */
export function listText(params: ReportParams, key: string, label: string, names?: (value: string) => string): string {
  const values = many(params, key);
  return values.length === 0 ? '' : `${label}: ${values.map((v) => (names ? names(v) : v)).join(', ')}`;
}

export const accountName = (form: ReportForm) => (id: string) => {
  const account = form.accounts.find((a) => a.id === id);
  return account ? `${account.code} ${account.name}` : id;
};

/** Grouping of the transaction summary in words. */
export function summaryGroupingText(params: ReportParams): string {
  const first = labelOf(SUMMARY_DIMENSIONS, single(params, 'groupBy'));
  const then = single(params, 'thenBy');
  return then ? `Grouped by ${first}, then ${labelOf(SUMMARY_DIMENSIONS, then)}` : `Grouped by ${first}`;
}

/** Ageing parameters in words (basis as answered, grouping). */
export function ageingText(params: ReportParams, basis: string | undefined): string[] {
  const chosen = single(params, 'basis');
  const basisText = `Basis: ${labelOf(AGEING_BASES, basis ?? chosen)}${chosen ? '' : ' (company default)'}`;
  return [basisText, `Grouped by ${labelOf(AGEING_GROUPS, single(params, 'groupBy') ?? 'party').toLowerCase()}`, listText(params, 'categories', 'Categories')].filter((t) => t !== '');
}

/** The two sides of the sub-ledger screens (receivable / payable): report keys, routes and words. */
export interface LedgerConfig {
  readonly ledger: SubledgerLedger;
  readonly ageing: ReportKey;
  readonly statement: ReportKey;
  readonly statementRoute: string;
  readonly party: string;
  readonly unallocated: string;
  /** The other ledger's statement (offered for a party of type Both). */
  readonly other: { readonly route: string; readonly permission: string; readonly label: string };
}

export const LEDGERS: Readonly<Record<SubledgerLedger, LedgerConfig>> = {
  receivable: {
    ledger: 'receivable', ageing: 'receivable-ageing', statement: 'receivable-statement', statementRoute: '/reports/customer-statement', party: 'Customer',
    unallocated: 'Unallocated credits',
    other: { route: '/reports/supplier-statement', permission: ReportViewerPermissions.payablesView, label: 'Supplier statement of this party' },
  },
  payable: {
    ledger: 'payable', ageing: 'payable-ageing', statement: 'payable-statement', statementRoute: '/reports/supplier-statement', party: 'Supplier',
    unallocated: 'Unallocated debits',
    other: { route: '/reports/customer-statement', permission: ReportViewerPermissions.receivablesView, label: 'Customer statement of this party' },
  },
};
