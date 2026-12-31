import type { CompanyStatus } from '../models/projectionModels';

const STATUS_COLOR: Readonly<Record<CompanyStatus, string>> = { NotLoaded: 'default', Loading: 'processing', Live: 'success', Rebuilding: 'processing', Faulted: 'error' };
const STATUS_LABEL: Readonly<Record<CompanyStatus, string>> = { NotLoaded: 'Not loaded', Loading: 'Loading', Live: 'Live', Rebuilding: 'Rebuilding', Faulted: 'Faulted' };
const RUN_COLOR: Readonly<Record<string, string>> = { Running: 'processing', Completed: 'success', Matched: 'success', Drift: 'warning', Failed: 'error', NotRun: 'default', NotApplicable: 'default' };
const LABEL: Readonly<Record<string, string>> = {
  NotRun: 'Not run', NotApplicable: 'Not applicable', InitialLoad: 'Initial load', Manual: 'Manual', Scheduled: 'Scheduled',
  // C5 run kinds (C6 F5): register columns upgrade and allocation history copy.
  Upgrade: 'Upgrade', Allocation: 'Allocation',
  // C12a operational runs and difference kinds (OperationalReports.md §1.3, §1.5).
  OperationalLoad: 'Operational load', OperationalRebuild: 'Operational rebuild', OperationalDocument: 'Operational document', OperationalOrder: 'Operational order',
  // C12b stock, karigar metal and board-rate difference kinds (OperationalReports.md §1.5).
  OperationalStock: 'Operational stock', KarigarMetal: 'Karigar metal', BoardRate: 'Board rate',
};

export const companyStatusColor = (status: CompanyStatus): string => STATUS_COLOR[status];

export const companyStatusLabel = (status: CompanyStatus): string => STATUS_LABEL[status];

/** Tag colour of a run status or reconciliation outcome. */
export const runColor = (status: string): string => RUN_COLOR[status] ?? 'default';

/** Display text of codes such as NotRun, InitialLoad, Scheduled. */
export const runLabel = (value: string): string => LABEL[value] ?? value;

/** Checksum outcome of a rebuild run. */
export function checksumLabel(matched: boolean | null, long = false): string {
  if (matched === null) return '—';
  if (matched) return long ? 'Live and rebuilt data matched' : 'Matched';
  return long ? 'Differed – rebuilt data now in use' : 'Differed';
}

/** Freshness tag: not current (stale), catching up (postings waiting) or current. */
export function freshnessTag(stale: boolean, pending: number): { readonly color: string; readonly text: string } {
  if (stale) return { color: 'warning', text: 'Not current' };
  if (pending > 0) return { color: 'processing', text: 'Catching up' };
  return { color: 'success', text: 'Current' };
}

export const count = (value: number): string => value.toLocaleString('en-US');
