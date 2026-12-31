import type { LineDraft } from '../hooks/useJournalEditor';
import type { PostableAccount } from './journalModels';
import type { PartyOption } from './partyModels';
import type { VoucherType } from './voucherModels';

/**
 * Automatic control-account selection on receipt and payment vouchers (next_step.md 2026-11-25). Choosing the header
 * party fills one line with the party's default control account and the party: Receipt → receivable account of a
 * customer, Payment → payable account of a supplier. Amounts are never filled. Only the line the system filled – while
 * its account and party are still the filled values – is changed again when the party changes; lines the user entered
 * or edited are never overwritten. Contra vouchers and journals do not use this.
 *
 * Pure functions (no React, no API calls): the voucher editor keeps the state, the party options already carry the
 * accounts (`/form/parties`) and the postable accounts come from `/form/accounts`.
 */

export type PartyControlKind = 'Receivable' | 'Payable';

/** The line the system filled, with the values it set (a change by the user makes the line manual). */
export interface SystemPartyLine {
  readonly key: string;
  readonly ledgerAccountId: string;
  readonly partyId: string;
}

export interface PartyLineInput {
  readonly type: VoucherType;
  readonly lines: readonly LineDraft[];
  readonly systemLine: SystemPartyLine | null;
  /** The newly chosen header party; null when the party was cleared. */
  readonly party: PartyOption | null;
  /** Postable accounts of the voucher form (the control account must be one of them). */
  readonly accounts: readonly PostableAccount[];
  /** Creates an empty line (the editor's own factory, so keys stay unique). */
  readonly newLine: () => LineDraft;
}

export interface PartyLineResult {
  readonly lines: readonly LineDraft[];
  readonly systemLine: SystemPartyLine | null;
  /** Validation message when the party has no usable control account; null otherwise. */
  readonly notice: string | null;
  /** Whether `lines` differs from the input (the editor marks the voucher changed only then). */
  readonly changed: boolean;
}

/** Receipt lines use receivable accounts, payment lines payable accounts; contra vouchers have no lines. */
export function controlKindOf(type: VoucherType): PartyControlKind | null {
  if (type === 'Receipt') return 'Receivable';
  if (type === 'Payment') return 'Payable';
  return null;
}

const accepts = (party: PartyOption, kind: PartyControlKind) =>
  kind === 'Receivable' ? party.partyType === 'Customer' || party.partyType === 'Both' : party.partyType === 'Supplier' || party.partyType === 'Both';

/** The party's default control account of the kind, or a message saying why there is none to use. */
export function partyControlAccount(party: PartyOption, kind: PartyControlKind, accounts: readonly PostableAccount[]): { accountId: string } | { notice: string } {
  const who = `${party.code} ${party.name}`;
  const noun = kind === 'Receivable' ? 'receivable' : 'payable';
  if (!accepts(party, kind)) {
    return { notice: `${who} is not a ${kind === 'Receivable' ? 'customer' : 'supplier'}, so no ${noun} account was filled in. Choose the account on the line yourself.` };
  }
  const accountId = kind === 'Receivable' ? party.receivableAccountId : party.payableAccountId;
  if (!accountId) {
    return { notice: `${who} has no ${noun} control account. Set one in Masters › Customers or Suppliers and karigars, or choose the account on the line yourself.` };
  }
  if (!accounts.some((a) => a.id === accountId && a.controlKind === kind)) {
    return { notice: `The default ${noun} account of ${who} is inactive, does not allow postings or is no longer a ${noun} control account. Change it in Masters › Customers or Suppliers and karigars, or choose the account on the line yourself.` };
  }
  return { accountId };
}

/**
 * Accounts offered on the line grid of a receipt / payment once a header party is chosen: receivable and payable control
 * accounts are limited to the party's own assigned accounts (default first); every other account stays available for
 * split lines (income, expenses, charges). Accounts already used on a line are kept so their values still show. Without
 * a party, or on a Contra voucher, all accounts are offered.
 */
export function lineAccountsFor(type: VoucherType, party: PartyOption | null, accounts: readonly PostableAccount[], usedIds: readonly (string | null)[] = []): readonly PostableAccount[] {
  if (!party || !controlKindOf(type)) return accounts;
  const own = [...(party.receivableAccountIds ?? []), ...(party.payableAccountIds ?? [])];
  const rank = (id: string) => { const i = own.indexOf(id); return i < 0 ? own.length : i; };
  const isControl = (a: PostableAccount) => a.controlKind === 'Receivable' || a.controlKind === 'Payable';
  const kept = accounts.filter((a) => !isControl(a) || own.includes(a.id) || usedIds.includes(a.id));
  const control = kept.filter(isControl).sort((a, b) => rank(a.id) - rank(b.id));
  return [...control, ...kept.filter((a) => !isControl(a))];
}

/** A line the user has not touched: no account, amounts, party, description or document reference. */
export function isEmptyLine(line: LineDraft): boolean {
  return !line.ledgerAccountId && !line.debit && !line.credit && !line.partyId && !line.description.trim() && !line.documentRef.trim() && !line.dueDate;
}

/** The system-filled line while it still carries exactly the values the system set; otherwise it counts as manual. */
function liveSystemLine(lines: readonly LineDraft[], systemLine: SystemPartyLine | null): LineDraft | null {
  if (!systemLine) return null;
  const line = lines.find((l) => l.key === systemLine.key);
  return line && line.ledgerAccountId === systemLine.ledgerAccountId && line.partyId === systemLine.partyId ? line : null;
}

const patch = (lines: readonly LineDraft[], key: string, values: Partial<LineDraft>) => lines.map((l) => (l.key === key ? { ...l, ...values } : l));

/**
 * Applies a header-party change to the voucher lines:
 * - party cleared, or no usable control account: the system-filled line loses the values the system set (amounts and
 *   text the user typed stay); manual lines are untouched; a message explains a missing account;
 * - system-filled line still unchanged by the user: it gets the new party's account and party;
 * - otherwise the first empty line is filled, or a new line is added – unless a line already carries that account
 *   and party (entered by the user or loaded with an existing voucher), which is then left as it is.
 */
export function applyPartyToLines({ type, lines, systemLine, party, accounts, newLine }: PartyLineInput): PartyLineResult {
  const kind = controlKindOf(type);
  if (!kind) return { lines, systemLine: null, notice: null, changed: false };
  const live = liveSystemLine(lines, systemLine);
  const withoutSystemValues = live ? patch(lines, live.key, { ledgerAccountId: null, partyId: null }) : lines;
  if (!party) return { lines: withoutSystemValues, systemLine: null, notice: null, changed: live !== null };

  const found = partyControlAccount(party, kind, accounts);
  if ('notice' in found) return { lines: withoutSystemValues, systemLine: null, notice: found.notice, changed: live !== null };

  const values = { ledgerAccountId: found.accountId, partyId: party.id };
  if (lines.some((l) => l.key !== live?.key && l.ledgerAccountId === values.ledgerAccountId && l.partyId === values.partyId)) {
    return { lines: withoutSystemValues, systemLine: null, notice: null, changed: live !== null };
  }
  if (live) {
    const unchanged = live.ledgerAccountId === values.ledgerAccountId && live.partyId === values.partyId;
    return { lines: unchanged ? lines : patch(lines, live.key, values), systemLine: { key: live.key, ...values }, notice: null, changed: !unchanged };
  }
  const empty = lines.find(isEmptyLine);
  if (empty) return { lines: patch(lines, empty.key, values), systemLine: { key: empty.key, ...values }, notice: null, changed: true };
  const added = { ...newLine(), ...values };
  return { lines: [...lines, added], systemLine: { key: added.key, ...values }, notice: null, changed: true };
}
