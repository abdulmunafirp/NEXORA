/**
 * Client copy of the attachment rules (DocumentManagement.md §1.2) to show or hide the buttons; the Accounting Engine
 * decides again on every call. Vouchers use the voucher keys, the opening journal the opening keys.
 */
const BEFORE_POSTING = new Set(['Draft', 'Submitted', 'UnderApproval', 'Approved', 'Rejected']);
const AFTER_POSTING = new Set(['Posted', 'Reversed']);
export const ATTACH_AFTER_POSTING = 'accounts.journal.attach';

export function editKeyOf(journalType: string): string {
  if (journalType === 'Receipt' || journalType === 'Payment' || journalType === 'Contra') return 'accounts.voucher.edit';
  if (journalType === 'Opening') return 'accounts.opening.edit';
  return 'accounts.journal.edit';
}

export function canAttach(status: string, journalType: string, has: (key: string) => boolean): boolean {
  if (BEFORE_POSTING.has(status)) return has(editKeyOf(journalType));
  if (AFTER_POSTING.has(status)) return has(ATTACH_AFTER_POSTING);
  return false;
}

export function canRemove(status: string, journalType: string, has: (key: string) => boolean): boolean {
  return status === 'Draft' && has(editKeyOf(journalType));
}