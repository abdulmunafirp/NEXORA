/** Approval models of the Workflow service (ApprovalWorkflow.md §1.5). */

export type ApprovalStatus = 'Pending' | 'Approved' | 'Rejected' | 'Withdrawn' | 'AutoApproved';

export interface ApprovalSummary {
  readonly reference: string;
  readonly date: string;
  readonly description: string;
  readonly lineCount: number;
}

export interface ApprovalLevel {
  readonly level: number;
  readonly approverRoleId: string;
  readonly approverRoleName: string;
}

export interface ApprovalStep {
  readonly level: number;
  readonly approverRoleId: string;
  readonly decidedByUserId: string;
  readonly decidedByName: string;
  readonly decision: 'Approved' | 'Rejected';
  readonly comment: string | null;
  readonly decidedAt: string;
  /** Decided by a System Administrator who did not hold the level's role. */
  readonly override: boolean;
}

/** Outcome of one item of a bulk approval (the code is the one a single approval would answer with). */
export interface BulkApprovalOutcome {
  readonly instanceId: string;
  readonly approved: boolean;
  readonly status: ApprovalStatus | null;
  readonly code: string | null;
  readonly message: string | null;
}

export interface BulkApprovalResult {
  readonly requested: number;
  readonly approvedCount: number;
  readonly failedCount: number;
  readonly items: readonly BulkApprovalOutcome[];
}

export interface ApprovalInstance {
  readonly id: string;
  readonly submissionId: string;
  readonly transactionType: string;
  readonly transactionTypeName: string;
  readonly transactionId: string;
  readonly organizationUnitId: string;
  readonly unitCode: string | null;
  readonly amount: number;
  readonly currencyCode: string;
  readonly initiatorUserId: string;
  /** Display name of the submitter (null when User Administration does not know the user in this company). */
  readonly initiatorName: string | null;
  readonly summary: ApprovalSummary;
  readonly status: ApprovalStatus;
  readonly currentLevel: number;
  readonly levelCount: number;
  readonly pendingRoleName: string | null;
  readonly requireIndependentApprover: boolean;
  readonly ruleName: string | null;
  readonly createdAt: string;
  readonly completedAt: string | null;
  readonly rowVersion: number;
  readonly levels: readonly ApprovalLevel[];
  readonly steps: readonly ApprovalStep[];
}

export interface ApprovalRuleLevel {
  readonly level: number;
  readonly approverRoleId: string;
  readonly approverRoleName: string;
  readonly activeHolders: number;
}

export interface ApprovalRule {
  readonly id: string;
  readonly transactionType: string;
  readonly name: string;
  readonly organizationUnitId: string | null;
  readonly unitCode: string | null;
  readonly amountFrom: number;
  readonly amountTo: number | null;
  readonly requireIndependentApprover: boolean;
  readonly priority: number;
  readonly active: boolean;
  readonly rowVersion: number;
  readonly levels: readonly ApprovalRuleLevel[];
  readonly warnings: readonly string[];
}

export interface ApproverRole {
  readonly id: string;
  readonly code: string;
  readonly name: string;
}

/** Body of create / edit of a rule; level role names are read by the server. */
export interface ApprovalRuleRequest {
  readonly transactionType: string;
  readonly name: string;
  readonly organizationUnitId: string | null;
  readonly amountFrom: number;
  readonly amountTo: number | null;
  readonly requireIndependentApprover: boolean;
  readonly priority: number;
  readonly levels: readonly { readonly level: number; readonly approverRoleId: string }[];
}

export const APPROVAL_STATUS_VIEW: Readonly<Record<ApprovalStatus, { readonly color: string; readonly label: string }>> = {
  Pending: { color: 'processing', label: 'Pending' },
  Approved: { color: 'success', label: 'Approved' },
  Rejected: { color: 'error', label: 'Rejected' },
  Withdrawn: { color: 'default', label: 'Withdrawn' },
  AutoApproved: { color: 'cyan', label: 'Approved automatically' },
};

/** Workflow transaction type of general journals. */
export const JOURNAL_TRANSACTION_TYPE = 'accounts.journal';

/** Transaction types an approval rule can be written for (the Workflow service's registered accounting types). */
export const RULE_TRANSACTION_TYPES = [
  { value: JOURNAL_TRANSACTION_TYPE, label: 'Journal' },
  { value: 'accounts.voucher.receipt', label: 'Receipt voucher' },
  { value: 'accounts.voucher.payment', label: 'Payment voucher' },
  { value: 'accounts.voucher.contra', label: 'Contra voucher' },
] as const;

const TRANSACTION_TYPE_BY_JOURNAL: Readonly<Record<string, string>> = {
  Receipt: 'accounts.voucher.receipt',
  Payment: 'accounts.voucher.payment',
  Contra: 'accounts.voucher.contra',
  Opening: 'accounts.opening',
};

/** The Workflow transaction type a journal of the given type is submitted under (mirrors the engine). */
export function transactionTypeOf(journalType: string): string {
  return TRANSACTION_TYPE_BY_JOURNAL[journalType] ?? JOURNAL_TRANSACTION_TYPE;
}

/** Display name of a rule's transaction type. */
export function transactionTypeLabel(type: string): string {
  return RULE_TRANSACTION_TYPES.find((t) => t.value === type)?.label ?? type;
}

/** `bulkMax` mirrors the server default `Workflow:BulkApprovalMaxItems`; the server enforces its configured value. */
export const ApprovalLimits = { name: 200, comment: 1000, commentMin: 5, maxLevels: 5, bulkMax: 100 } as const;
