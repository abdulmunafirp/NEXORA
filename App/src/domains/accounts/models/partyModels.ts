/** Customers and suppliers, open items and the party ledger (ReceivablesPayables.md) as returned by the Accounting Engine. */

export type PartyType = 'Customer' | 'Supplier' | 'Both';

export const PARTY_TYPES: readonly PartyType[] = ['Customer', 'Supplier', 'Both'];

export interface PartyAddress {
  readonly addressTypeCode: string;
  readonly line1: string;
  readonly line2: string | null;
  readonly city: string | null;
  readonly region: string | null;
  readonly postalCode: string | null;
  readonly countryCode: string | null;
}

export interface PartyListItem {
  readonly id: string;
  readonly code: string;
  readonly name: string;
  readonly partyType: PartyType;
  readonly category: string | null;
  readonly taxIdMasked: string | null;
  readonly creditDays: number;
  readonly active: boolean;
  /** Σ open items (debit positive: a customer owes us; credit negative: we owe or hold an advance). */
  readonly balance: number;
  readonly openItemCount: number;
  readonly rowVersion: number;
}

export interface Party extends PartyListItem {
  readonly hasTaxId: boolean;
  readonly email: string | null;
  readonly phone: string | null;
  /** Default receivable / payable account (used by automatic postings and pre-filled on vouchers). */
  readonly receivableAccountId: string | null;
  readonly payableAccountId: string | null;
  /** Every assigned account of the kind, the default first. */
  readonly receivableAccountIds: readonly string[];
  readonly payableAccountIds: readonly string[];
  readonly isUsed: boolean;
  readonly addresses: readonly PartyAddress[];
}

/** Body of create / edit; the tax id is sent in full (editors read it through the tax-id endpoint). */
export interface PartyRequest {
  readonly code: string;
  readonly name: string;
  readonly partyType: PartyType;
  readonly category: string | null;
  readonly taxId: string | null;
  readonly email: string | null;
  readonly phone: string | null;
  readonly creditDays: number;
  /** The default account of each kind; the server adds it to the matching list when missing. */
  readonly receivableAccountId: string | null;
  readonly payableAccountId: string | null;
  readonly receivableAccountIds: readonly string[];
  readonly payableAccountIds: readonly string[];
  readonly addresses: readonly PartyAddress[];
}

/** Most receivable (or payable) accounts one party may hold (server limit). */
export const MAX_PARTY_CONTROL_ACCOUNTS = 20;

export interface AddressType {
  readonly code: string;
  readonly name: string;
  readonly sortOrder: number;
}

/** A party offered on journal / voucher lines. */
export interface PartyOption {
  readonly id: string;
  readonly code: string;
  readonly name: string;
  readonly partyType: PartyType;
  /** Default accounts – the ones receipt / payment vouchers pre-fill. */
  readonly receivableAccountId: string | null;
  readonly payableAccountId: string | null;
  readonly receivableAccountIds: readonly string[];
  readonly payableAccountIds: readonly string[];
}

export type OpenItemKind = 'Invoice' | 'CreditNote' | 'Advance' | 'Opening';
export type OpenItemStatus = 'Open' | 'PartlyAllocated' | 'Settled' | 'Reversed';

export interface OpenItem {
  readonly id: string;
  readonly partyId: string;
  readonly partyCode: string | null;
  readonly partyName: string | null;
  readonly ledgerAccountId: string;
  readonly organizationUnitId: string;
  readonly journalId: string;
  readonly journalNumber: string;
  readonly kind: OpenItemKind;
  readonly side: 'Dr' | 'Cr';
  readonly documentRef: string | null;
  readonly documentDate: string;
  readonly dueDate: string;
  readonly originalAmount: number;
  readonly openAmount: number;
  readonly status: OpenItemStatus;
  readonly rowVersion: number;
}

/** One debit / credit pair of an allocation request or suggestion. */
export interface AllocationPair {
  readonly debitOpenItemId: string;
  readonly creditOpenItemId: string;
  readonly amount: number;
}

export interface AllocationSuggestion {
  readonly openItemId: string;
  readonly openAmount: number;
  readonly items: readonly AllocationPair[];
  readonly remaining: number;
}

/** An allocation between a debit and a credit open item (ReceivablesPayables.md §1.4); kept after reversal. */
export interface Allocation {
  readonly id: string;
  readonly partyId: string;
  readonly debitOpenItemId: string;
  readonly debitJournalNumber: string;
  readonly debitDocumentRef: string | null;
  readonly creditOpenItemId: string;
  readonly creditJournalNumber: string;
  readonly creditDocumentRef: string | null;
  readonly amount: number;
  readonly source: 'Manual' | 'Voucher';
  readonly journalId: string | null;
  readonly createdAt: string;
  readonly createdBy: string | null;
  readonly createdByName: string | null;
  readonly reversedAt: string | null;
  readonly reversedBy: string | null;
  readonly reverseReason: string | null;
}

/** Open items a receipt / payment voucher may settle, and whether the panel pre-fills the suggestion. */
export interface VoucherOpenItems {
  readonly autoSuggest: boolean;
  readonly items: readonly OpenItem[];
}

export interface PartyLedgerLine {
  readonly postingDate: string;
  readonly journalNumber: string;
  readonly journalType: string;
  readonly journalId: string;
  readonly ledgerAccountId: string;
  readonly accountCode: string | null;
  readonly documentRef: string | null;
  readonly description: string;
  readonly debit: number;
  readonly credit: number;
  readonly balance: number;
}

export interface PartyLedger {
  readonly partyId: string;
  readonly code: string;
  readonly name: string;
  readonly from: string;
  readonly to: string;
  readonly openingBalance: number;
  readonly lines: readonly PartyLedgerLine[];
  readonly closingBalance: number;
}

export const OPEN_ITEM_KIND_LABEL: Readonly<Record<OpenItemKind, string>> = { Invoice: 'Invoice', CreditNote: 'Credit note', Advance: 'Advance', Opening: 'Opening' };

export const OPEN_ITEM_STATUS_VIEW: Readonly<Record<OpenItemStatus, { readonly color: string; readonly label: string }>> = {
  Open: { color: 'processing', label: 'Open' },
  PartlyAllocated: { color: 'cyan', label: 'Partly allocated' },
  Settled: { color: 'success', label: 'Settled' },
  Reversed: { color: 'default', label: 'Reversed' },
};

export const PartyLimits = { code: 30, name: 200, category: 30, taxId: 50, email: 256, phone: 30, maxCreditDays: 3650 } as const;
export const PARTY_CODE_PATTERN = /^[A-Za-z0-9._-]{1,30}$/;
