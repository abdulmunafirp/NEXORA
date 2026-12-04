/** Journal models (JournalManagement.md §1.5) as returned by the Accounting Engine. Dates are `yyyy-MM-dd` without time zone. */

export type JournalStatus = 'Draft' | 'Submitted' | 'UnderApproval' | 'Approved' | 'Rejected' | 'Cancelled' | 'Posted' | 'Reversed';

export interface JournalListItem {
  readonly id: string;
  readonly draftNumber: string;
  readonly number: string | null;
  readonly journalType: string;
  readonly status: JournalStatus;
  readonly journalDate: string;
  readonly periodId: string | null;
  readonly organizationUnitId: string;
  readonly unitCode: string | null;
  readonly narration: string;
  readonly totalDebit: number;
  readonly currencyCode: string;
  readonly createdBy: string | null;
  /** Display name of the creator (User Administration; "System" for background actions). */
  readonly createdByName: string | null;
  readonly createdAt: string;
  readonly rowVersion: number;
  /** Phase 3 C9: active attachments (Document service events). */
  readonly attachmentCount?: number;
}

export interface JournalLine {
  readonly lineNo: number;
  readonly ledgerAccountId: string;
  readonly accountCode: string | null;
  readonly accountName: string | null;
  readonly organizationUnitId: string;
  readonly unitCode: string | null;
  readonly debit: number;
  readonly credit: number;
  readonly description: string | null;
  readonly partyId: string | null;
  readonly partyCode: string | null;
  readonly partyName: string | null;
  readonly documentRef: string | null;
  readonly documentDate: string | null;
  readonly dueDate: string | null;
  /** Line created by the Engine (voucher bank line); not editable. */
  readonly isGenerated: boolean;
}

export interface JournalStatusChange {
  readonly fromStatus: JournalStatus | null;
  readonly toStatus: JournalStatus;
  readonly comment: string | null;
  readonly changedAt: string;
  readonly changedBy: string;
  readonly changedByName: string | null;
}

export interface Journal {
  readonly id: string;
  readonly draftNumber: string;
  readonly number: string | null;
  readonly journalType: string;
  readonly status: JournalStatus;
  readonly journalDate: string;
  readonly periodId: string | null;
  readonly organizationUnitId: string;
  readonly unitCode: string | null;
  readonly unitName: string | null;
  readonly narration: string;
  readonly currencyCode: string;
  readonly totalDebit: number;
  readonly totalCredit: number;
  readonly hasControlAccountWarning: boolean;
  readonly copiedFromJournalId: string | null;
  readonly cancelReason: string | null;
  readonly rejectionComment: string | null;
  readonly createdBy: string | null;
  readonly createdAt: string;
  readonly rowVersion: number;
  readonly lines: readonly JournalLine[];
  readonly history: readonly JournalStatusChange[];
  readonly accountNamesAvailable: boolean;
  /** User who submitted the current submission (only they may withdraw it). */
  readonly submittedByUserId: string | null;
  readonly approvalInstanceId: string | null;
  readonly reversalOfJournalId: string | null;
  readonly reversedByJournalId: string | null;
  readonly postedBy: string | null;
  readonly postedAt: string | null;
  readonly createdByName: string | null;
  readonly submittedByName: string | null;
  readonly postedByName: string | null;
}

export interface JournalWarning {
  readonly code: string;
  readonly message: string;
  readonly lineNumbers: readonly number[];
}

export interface SubmitJournalResult {
  readonly journal: Journal;
  readonly warnings: readonly JournalWarning[];
}

export interface PostableAccount {
  readonly id: string;
  readonly code: string;
  readonly name: string;
  readonly accountTypeCode: string;
  readonly normalBalance: string;
  readonly controlKind: string | null;
}

export interface JournalBranch {
  readonly id: string;
  readonly code: string;
  readonly name: string;
  readonly isCompany: boolean;
}

export interface JournalPeriod {
  readonly found: boolean;
  readonly periodId: string | null;
  readonly name: string | null;
  readonly yearCode: string | null;
  readonly status: string | null;
}

/** One line of a save request; party fields only on receivable / payable control-account lines. */
export interface JournalLineRequest {
  readonly ledgerAccountId: string;
  readonly organizationUnitId: string | null;
  readonly debit: number;
  readonly credit: number;
  readonly description: string | null;
  readonly partyId?: string | null;
  readonly documentRef?: string | null;
  readonly dueDate?: string | null;
}

/** Control kinds that need a customer / supplier on the line (ReceivablesPayables.md §1.2). */
export const PARTY_CONTROL_KINDS: readonly string[] = ['Receivable', 'Payable'];

/** Body of create / edit (no account or period checks until submit). */
export interface JournalRequest {
  readonly journalDate: string;
  readonly organizationUnitId: string | null;
  readonly narration: string;
  readonly lines: readonly JournalLineRequest[];
}

export const JOURNAL_STATUS_VIEW: Readonly<Record<JournalStatus, { readonly color: string; readonly label: string }>> = {
  Draft: { color: 'default', label: 'Draft' },
  Submitted: { color: 'processing', label: 'Submitted' },
  UnderApproval: { color: 'processing', label: 'Under approval' },
  Approved: { color: 'cyan', label: 'Approved' },
  Rejected: { color: 'error', label: 'Rejected' },
  Cancelled: { color: 'default', label: 'Cancelled' },
  Posted: { color: 'success', label: 'Posted' },
  Reversed: { color: 'warning', label: 'Reversed' },
};

/** Result of post / reverse (also the stored answer of a repeat). */
export interface PostingResult {
  readonly journalId: string;
  readonly number: string;
  readonly status: JournalStatus;
  readonly reversalJournalId: string | null;
  readonly reversalNumber: string | null;
}

/** Defaults of the reverse dialog (company setting accounts.reversal.default-date). */
export interface ReversalDefaults {
  readonly reversalDate: string;
  readonly dateRule: 'original' | 'today';
  readonly narration: string;
  readonly periodFound: boolean;
  readonly periodName: string | null;
  readonly periodStatus: string | null;
}

/** One general ledger row of a posted journal. */
export interface GlEntry {
  readonly lineNo: number;
  readonly journalNumber: string;
  readonly ledgerAccountId: string;
  readonly organizationUnitId: string;
  readonly periodId: string;
  readonly postingDate: string;
  readonly debit: number;
  readonly credit: number;
  readonly baseDebit: number;
  readonly baseCredit: number;
  readonly description: string;
  readonly createdAt: string;
  readonly createdBy: string;
  readonly createdByName: string | null;
}

export const JournalLimits = { narration: 500, lineDescription: 500, reason: 500, maxAmount: 999_999_999_999_999 } as const;
