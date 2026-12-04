/** Posting exceptions and the posting reconciliation (AccountingEventMapping.md §1.5–§1.6) as returned by the Engine. */

export type ExceptionStatus = 'Open' | 'Reprocessed' | 'Discarded';

export interface PostingException {
  readonly id: string;
  readonly organizationUnitId: string;
  readonly unitCode: string | null;
  readonly sourceEventId: string;
  readonly eventCode: string;
  readonly sourceDocumentId: string;
  readonly documentDate: string;
  /** The frozen event payload (JSON text). */
  readonly payload: string;
  readonly reasonCode: string;
  readonly message: string;
  readonly attempts: number;
  readonly status: ExceptionStatus;
  readonly journalId: string | null;
  readonly journalNumber: string | null;
  readonly createdAt: string;
  readonly resolvedAt: string | null;
  readonly resolvedByName: string | null;
  readonly discardReason: string | null;
  readonly rowVersion: number;
}

export interface ReprocessOutcome {
  readonly exceptionId: string;
  readonly posted: boolean;
  readonly status: string;
  readonly reasonCode: string | null;
  readonly message: string | null;
  readonly journalId: string | null;
  readonly journalNumber: string | null;
}

export interface ReconciliationFinding {
  readonly organizationId: string;
  readonly kind: string;
  readonly sourceEventId: string | null;
  readonly sourceDocumentId: string | null;
  readonly journalId: string | null;
  readonly message: string;
}

export const EXCEPTION_STATUS_VIEW: Readonly<Record<ExceptionStatus, { readonly color: string; readonly label: string }>> = {
  Open: { color: 'error', label: 'Open' },
  Reprocessed: { color: 'success', label: 'Reprocessed' },
  Discarded: { color: 'default', label: 'Discarded' },
};

export const REASON_LABEL: Readonly<Record<string, string>> = {
  'mapping.missing': 'Mapping missing',
  'mapping.unbalanced': 'Mapping does not balance',
  'period.not_found': 'No financial year',
  'period.not_open': 'Period not open',
  'account.inactive': 'Account inactive',
  'account.not_postable': 'Account not open for postings',
  'party.unknown': 'Customer / supplier unknown',
  'party.inactive': 'Customer / supplier inactive',
  'party.type_mismatch': 'Wrong party type',
  'bank_account.unknown': 'Bank account unknown',
  'payload.invalid': 'Invalid event',
  'journal.unbalanced': 'Journal does not balance',
};

export const ExceptionLimits = { discardReasonMin: 10, discardReason: 500, bulkMax: 100 } as const;
