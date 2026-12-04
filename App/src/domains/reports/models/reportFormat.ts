import { formatAmount } from '@/domains/accounts/models/amountFormat';
import { formatAccountingDate } from '@/shared/formatting/dateFormat';
import type { ReportForm, ReportFormPeriod } from './reportModels';

/** A statement amount: thousands separators, negative in parentheses, '' for no amount (plan §2.1). */
export function formatStatementAmount(value: number | null | undefined): string {
  if (value === null || value === undefined) return '';
  return value < 0 ? `(${formatAmount(-value)})` : formatAmount(value);
}

/** A debit / credit column: blank for zero. */
export function formatSideAmount(value: number): string {
  return value === 0 ? '' : formatAmount(value);
}

/** A debit-positive balance on its side: `1,250.00 Dr`, `300.00 Cr`, `0.00`. */
export function formatBalance(value: number): string {
  if (value === 0) return formatAmount(0);
  return `${formatAmount(Math.abs(value))} ${value > 0 ? 'Dr' : 'Cr'}`;
}

/** Variance in % of the comparative; '' when the comparative is 0 or missing. */
export function formatVariancePercent(variance: number | null, comparative: number | null): string {
  if (variance === null || comparative === null || comparative === 0) return '';
  const percent = (variance / Math.abs(comparative)) * 100;
  return `${percent.toFixed(1)}%`;
}

/** "m:ss" of a lag in seconds. */
export function formatLag(seconds: number): string {
  const minutes = Math.floor(seconds / 60);
  return `${minutes}:${String(seconds % 60).padStart(2, '0')}`;
}

export function periodName(form: ReportForm, id: string | undefined): string {
  const period = form.periods.find((p) => p.id === id);
  if (!period) return '';
  const year = form.years.find((y) => y.id === period.yearId);
  return year ? `${period.name} (${year.code})` : period.name;
}

export function periodById(form: ReportForm, id: string | undefined): ReportFormPeriod | undefined {
  return form.periods.find((p) => p.id === id);
}

/** "Periods Apr 2026 – Jun 2026" / "As of 30 Jun 2026" / "1 Apr 2026 – 30 Jun 2026". */
export function describeRange(form: ReportForm, values: { readonly periodFrom?: string | undefined; readonly periodTo?: string | undefined; readonly asOf?: string | undefined; readonly from?: string | undefined; readonly to?: string | undefined }): string {
  if (values.asOf) return `As of ${formatAccountingDate(values.asOf)}`;
  if (values.periodFrom && values.periodTo) {
    return values.periodFrom === values.periodTo ? `Period ${periodName(form, values.periodFrom)}` : `Periods ${periodName(form, values.periodFrom)} – ${periodName(form, values.periodTo)}`;
  }
  if (values.from && values.to) return `${formatAccountingDate(values.from)} – ${formatAccountingDate(values.to)}`;
  return '';
}

/** "All branches" or the codes of the chosen branches. */
export function describeBranches(form: ReportForm, unitIds: readonly string[]): string {
  if (unitIds.length === 0) return form.companyWide ? 'All branches' : 'All my branches';
  const codes = unitIds.map((id) => form.branches.find((b) => b.id === id)?.code ?? id);
  return `Branches ${codes.join(', ')}`;
}
