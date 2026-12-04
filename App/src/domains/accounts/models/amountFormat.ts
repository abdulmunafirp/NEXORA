const AMOUNT = new Intl.NumberFormat('en-US', { minimumFractionDigits: 2, maximumFractionDigits: 4 });

/** An amount with thousands separators and 2–4 decimals (Phase2A_Overview.md §4.7); '' for no amount. */
export function formatAmount(value: number | null | undefined): string {
  return value === null || value === undefined ? '' : AMOUNT.format(value);
}
