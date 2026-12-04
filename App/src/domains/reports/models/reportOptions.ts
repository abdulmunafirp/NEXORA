import { describeBranches, describeRange } from './reportFormat';
import type { ReportForm } from './reportModels';
import { many, single, type ReportParams } from './reportParams';

/** Choices of the parameter bars (API values and their labels). */
export const LEVEL_OPTIONS = [{ value: 'line', label: 'Lines' }, { value: 'account', label: 'Lines with accounts' }];
export const COLUMN_OPTIONS = [{ value: 'total', label: 'Total' }, { value: 'branch', label: 'Per branch' }];
export const COMPARATIVE_OPTIONS = [{ value: 'none', label: 'None' }, { value: 'previousPeriod', label: 'Previous period' }, { value: 'previousYear', label: 'Previous year' }];
export const STATEMENT_KEYS = ['periodFrom', 'periodTo', 'unitIds', 'level', 'columns', 'comparative', 'includeZero'] as const;

export const hasPeriods = (p: ReportParams) => single(p, 'periodFrom') !== undefined && single(p, 'periodTo') !== undefined;

/** Exactly one pair: periodFrom + periodTo, or from + to. */
export const hasLedgerRange = (p: ReportParams) => hasPeriods(p) || (single(p, 'from') !== undefined && single(p, 'to') !== undefined);

/** Periods grouped by financial year (newest year first). */
export function periodOptions(form: ReportForm) {
  return [...form.years].reverse().map((year) => ({
    label: year.code,
    title: year.code,
    options: form.periods.filter((p) => p.yearId === year.id).map((p) => ({ value: p.id, label: `${p.name} (${year.code})` })),
  }));
}

const LEVELS: Readonly<Record<string, string>> = { line: 'Lines', account: 'Lines with accounts' };
const COMPARATIVES: Readonly<Record<string, string>> = { previousPeriod: 'Previous period', previousYear: 'Previous year' };

/** Statement detail in words (level line / account). */
export const statementLevelText = (level: string | undefined) => LEVELS[level ?? 'line'] ?? '';

/** Trial balance level in words (account / group:n). */
export const trialBalanceLevelText = (level: string | undefined) => (level?.startsWith('group:') ? `Groups, level ${level.slice(6)}` : 'Accounts');

/** Parameters in words for the export (range, branches, level, columns, comparative). */
export function describeParams(form: ReportForm, params: ReportParams, levelText: (level: string | undefined) => string = statementLevelText): string[] {
  const value = (key: string) => single(params, key);
  const range = describeRange(form, { periodFrom: value('periodFrom'), periodTo: value('periodTo'), asOf: value('asOf'), from: value('from'), to: value('to') });
  const comparative = COMPARATIVES[value('comparative') ?? ''];
  const extras = [levelText(value('level')), value('columns') === 'branch' ? 'Branch columns' : '', comparative ? `Comparative: ${comparative}` : ''].filter((x) => x !== '');
  return [range, describeBranches(form, many(params, 'unitIds')), extras.join(' · ')].filter((x) => x !== '');
}
