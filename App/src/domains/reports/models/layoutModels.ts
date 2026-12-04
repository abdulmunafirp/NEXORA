/** Statement layouts (FinancialReports.md §1.1; API /api/v1/reports/layouts). */

export type LayoutKind = 'BS' | 'PL' | 'CF';

export const LAYOUT_KINDS: readonly { readonly kind: LayoutKind; readonly label: string }[] = [
  { kind: 'BS', label: 'Balance sheet' },
  { kind: 'PL', label: 'Profit and loss' },
  { kind: 'CF', label: 'Cash flow' },
];

export const LINE_KINDS = ['Heading', 'Accounts', 'Total', 'CurrentProfit', 'Check', 'NetProfit', 'CashMovement'] as const;
export type LineKind = (typeof LINE_KINDS)[number];

export const LINE_KIND_LABELS: Readonly<Record<string, string>> = {
  Heading: 'Heading',
  Accounts: 'Accounts',
  Total: 'Total (formula)',
  CurrentProfit: 'Current profit',
  Check: 'Check (formula)',
  NetProfit: 'Net profit',
  CashMovement: 'Cash movement',
};

/** Line kinds a statement may use (§1.1.2). */
export const KINDS_OF_STATEMENT: Readonly<Record<LayoutKind, readonly LineKind[]>> = {
  BS: ['Heading', 'Accounts', 'Total', 'CurrentProfit', 'Check'],
  PL: ['Heading', 'Accounts', 'Total'],
  CF: ['Heading', 'Accounts', 'Total', 'NetProfit', 'CashMovement', 'Check'],
};

/** Account types a statement's Accounts lines select from. */
export const ACCOUNT_TYPES_OF_STATEMENT: Readonly<Record<LayoutKind, readonly string[]>> = {
  BS: ['ASSET', 'LIABILITY', 'EQUITY'],
  PL: ['INCOME', 'EXPENSE'],
  CF: ['ASSET', 'LIABILITY', 'EQUITY'],
};

export const CASH_FLOW_CATEGORIES = ['Operating', 'Investing', 'Financing'] as const;
export const CASH_FLOW_SECTIONS = ['Operating', 'Investing', 'Financing'] as const;
export const LINE_SIGNS = ['AsIs', 'Reverse'] as const;
export const UNCLASSIFIED = 'UNCLASSIFIED';
export const MAX_LAYOUT_DEPTH = 6;
export const LINE_CODE_PATTERN = /^[A-Z][A-Z0-9_]{0,49}$/;

/** One layout line as the API reads and writes it (parent by code). */
export interface LayoutLine {
  readonly code: string;
  readonly parentCode: string | null;
  readonly sortOrder: number;
  readonly lineKind: string;
  readonly label: string;
  readonly classificationCodes: readonly string[] | null;
  readonly accountGroupIds: readonly string[] | null;
  readonly accountIds: readonly string[] | null;
  readonly excludeAccountIds: readonly string[] | null;
  readonly cashFlowCategories: readonly string[] | null;
  readonly sign: string | null;
  readonly formula: string | null;
  readonly cashFlowSection: string | null;
  readonly nonCash: boolean;
  readonly showWhenZero: boolean;
  /** null = any account, true = contra accounts only, false = non-contra accounts only. */
  readonly contra: boolean | null;
}

export interface LayoutIssue {
  readonly code: string;
  readonly lineCode: string | null;
  readonly message: string;
}

export interface LayoutValidation {
  readonly valid: boolean;
  readonly errors: readonly LayoutIssue[];
  readonly warnings: readonly LayoutIssue[];
}

export interface StatementLayout {
  readonly id: string;
  readonly kind: LayoutKind;
  readonly standard: string;
  readonly name: string;
  readonly version: number;
  readonly isStandard: boolean;
  readonly sourceLayoutId: string | null;
  readonly rowVersion: number;
  readonly modifiedAt: string | null;
  readonly lines: readonly LayoutLine[];
  readonly validation: LayoutValidation;
}

export interface LayoutReset {
  readonly resetLayoutId: string;
  readonly effective: StatementLayout | null;
}

/** An empty line of a kind (new lines in the editor). */
export function newLine(code: string, parentCode: string | null, sortOrder: number, lineKind: LineKind = 'Accounts'): LayoutLine {
  return {
    code, parentCode, sortOrder, lineKind, label: 'New line', classificationCodes: null, accountGroupIds: null, accountIds: null, excludeAccountIds: null,
    cashFlowCategories: null, sign: 'AsIs', formula: null, cashFlowSection: null, nonCash: false, showWhenZero: true, contra: null,
  };
}
