/** Chart of Accounts models (ChartOfAccounts.md §1.6) as returned by the Accounting Configuration service. */

export type AccountTypeCode = 'ASSET' | 'LIABILITY' | 'EQUITY' | 'INCOME' | 'EXPENSE';
export type NormalBalance = 'Debit' | 'Credit';

export interface AccountType {
  readonly code: AccountTypeCode;
  readonly name: string;
  readonly normalBalance: NormalBalance;
  readonly statement: 'BS' | 'PL';
  readonly sortOrder: number;
}

export interface StatementClassification {
  readonly code: string;
  readonly name: string;
  readonly accountTypeCode: AccountTypeCode;
  readonly sortOrder: number;
}

export interface AccountGroup {
  readonly id: string;
  readonly parentId: string | null;
  readonly accountTypeCode: AccountTypeCode;
  readonly code: string;
  readonly name: string;
  readonly sortOrder: number;
  readonly path: string;
  readonly depth: number;
  readonly active: boolean;
  readonly rowVersion: number;
}

export interface LedgerAccount {
  readonly id: string;
  readonly groupId: string;
  readonly groupCode: string;
  readonly groupName: string;
  readonly accountTypeCode: AccountTypeCode;
  readonly code: string;
  readonly name: string;
  readonly description: string | null;
  readonly normalBalance: NormalBalance;
  readonly isContra: boolean;
  readonly statementClassificationCode: string;
  readonly cashFlowCategory: string;
  readonly isPostingAllowed: boolean;
  readonly controlKind: string | null;
  readonly currencyCode: string;
  readonly sortOrder: number;
  readonly active: boolean;
  readonly rowVersion: number;
  /** Receives the opening-balance difference (one per company). */
  readonly isOpeningDifference: boolean;
  /** Receives the year-end result (one per company). */
  readonly isRetainedEarnings: boolean;
}

export type ChartNodeKind = 'Type' | 'Group' | 'Account';

export interface ChartTreeNode {
  readonly kind: ChartNodeKind;
  readonly key: string;
  readonly id: string | null;
  readonly code: string;
  readonly name: string;
  readonly accountTypeCode: AccountTypeCode;
  readonly active: boolean;
  readonly isPostingAllowed: boolean | null;
  readonly controlKind: string | null;
  readonly normalBalance: NormalBalance | null;
  readonly isContra: boolean | null;
  readonly children: readonly ChartTreeNode[];
}

export interface ChartTree {
  readonly organizationId: string;
  readonly isEmpty: boolean;
  readonly groupCount: number;
  readonly accountCount: number;
  readonly nodes: readonly ChartTreeNode[];
}

export interface ChartTemplate {
  readonly code: string;
  readonly version: number;
  readonly name: string;
  readonly description: string | null;
  readonly groupCount: number;
  readonly accountCount: number;
  readonly accountingStandard: AccountingStandardCode;
}

export type AccountingStandardCode = 'IFRS' | 'IND_AS';

/** Short labels of the accounting standards (the server sends the long names in the profile). */
export const ACCOUNTING_STANDARD_LABEL: Readonly<Record<AccountingStandardCode, string>> = { IFRS: 'IFRS', IND_AS: 'Ind AS' };

export type ChartProfileSource = 'Template' | 'Manual' | 'Declared';

/** The company's accounting standard (`GET /chart/profile`); standard fields are null while none is recorded. */
export interface ChartProfile {
  readonly organizationId: string;
  readonly accountingStandard: AccountingStandardCode | null;
  readonly accountingStandardName: string | null;
  readonly source: ChartProfileSource | null;
  readonly templateCode: string | null;
  readonly templateVersion: number | null;
  readonly recordedAt: string | null;
  readonly recordedByName: string | null;
  readonly rowVersion: number | null;
  /** Global default (`accounts.coa.default-standard`) that pre-selects the empty-chart screen. */
  readonly defaultStandard: AccountingStandardCode;
  readonly chartIsEmpty: boolean;
  readonly standards: readonly { readonly code: AccountingStandardCode; readonly name: string }[];
}

/** Accounting facts of the active organisation (`GET /chart/context`). */
export interface AccountingContext {
  readonly organizationId: string;
  readonly code: string;
  readonly name: string;
  readonly isFinancialEntity: boolean;
  readonly baseCurrencyCode: string | null;
  readonly active: boolean;
  readonly canHoldAccounts: boolean;
}

/** Body of a root group (with type) or child group (with parent). */
export interface GroupRequest {
  readonly parentId?: string | null;
  readonly accountTypeCode?: AccountTypeCode | null;
  readonly code: string;
  readonly name: string;
  readonly sortOrder: number;
}

/** Editable attributes of a ledger account. */
export interface AccountRequest {
  readonly groupId: string;
  readonly code: string;
  readonly name: string;
  readonly description: string | null;
  readonly isContra: boolean;
  readonly statementClassificationCode: string;
  readonly cashFlowCategory: string | null;
  readonly isPostingAllowed: boolean;
  readonly controlKind: string | null;
  readonly sortOrder: number;
  readonly isOpeningDifference: boolean;
  readonly isRetainedEarnings: boolean;
}

/** Same rules as the server (Phase2A_Overview.md §4.1): letters, digits, '.', '-', '_'; 1-30. */
export const CHART_CODE_PATTERN = /^[A-Za-z0-9._-]{1,30}$/;

export const ChartLimits = { code: 30, name: 200, description: 1000 } as const;

export const CASH_FLOW_CATEGORIES = ['Operating', 'Investing', 'Financing', 'Cash', 'None'] as const;

export const CONTROL_KINDS = ['Cash', 'Bank', 'Receivable', 'Payable'] as const;

/** Tag colour per account type (antd preset colours, chosen by meaning). */
export const ACCOUNT_TYPE_COLORS: Readonly<Record<AccountTypeCode, string>> = {
  ASSET: 'blue',
  LIABILITY: 'orange',
  EQUITY: 'purple',
  INCOME: 'green',
  EXPENSE: 'red',
};
