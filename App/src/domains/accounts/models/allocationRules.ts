import type { OpenItem } from './partyModels';

/** Rounds to the 4 decimals amounts are stored with. */
export function roundAmount(value: number): number {
  return Math.round(value * 10000) / 10000;
}

/**
 * Oldest due date first (then document date, number) until `amount` is used up – the same order as the server's
 * suggestion (ReceivablesPayables.md §1.4). Returns open item id → amount.
 */
export function suggestOldestFirst(items: readonly OpenItem[], amount: number): Map<string, number> {
  const ordered = [...items].sort((a, b) => a.dueDate.localeCompare(b.dueDate) || a.documentDate.localeCompare(b.documentDate) || a.journalNumber.localeCompare(b.journalNumber));
  const result = new Map<string, number>();
  let remaining = roundAmount(amount);
  for (const item of ordered) {
    if (remaining <= 0) break;
    const take = roundAmount(Math.min(remaining, item.openAmount));
    if (take > 0) result.set(item.id, take);
    remaining = roundAmount(remaining - take);
  }
  return result;
}

/** Σ of the amounts of an allocation draft. */
export function allocationTotal(amounts: ReadonlyMap<string, number>): number {
  return roundAmount([...amounts.values()].reduce((sum, v) => sum + v, 0));
}
