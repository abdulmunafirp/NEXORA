/** Accounting events and mappings (AccountingEventMapping.md §1.1–§1.3) as returned by Accounting Configuration. */

export type MappingSide = 'Dr' | 'Cr';
export type AccountSource = 'Fixed' | 'Role';

export interface EventComponent {
  readonly code: string;
  readonly name: string;
  readonly required: boolean;
  readonly sides: readonly MappingSide[];
}

export interface EventDefinition {
  readonly code: string;
  readonly version: number;
  readonly name: string;
  readonly sourceModule: string;
  readonly description: string | null;
  readonly components: readonly EventComponent[];
  readonly dimensions: readonly string[];
  readonly accountRoles: readonly string[];
  readonly postingPolicy: string;
  /** Every required component side has an active company-wide rule. */
  readonly complete: boolean;
  readonly gaps: readonly string[];
}

export interface MappingRule {
  readonly id: string;
  readonly eventCode: string;
  readonly component: string;
  readonly side: MappingSide;
  readonly accountSource: AccountSource;
  readonly ledgerAccountId: string | null;
  readonly accountCode: string | null;
  readonly accountName: string | null;
  readonly accountRole: string | null;
  readonly branchId: string | null;
  readonly branchCode: string | null;
  readonly partyCategory: string | null;
  readonly paymentMethod: string | null;
  readonly specificity: number;
  readonly active: boolean;
  readonly rowVersion: number;
}

export interface MappingRuleRequest {
  readonly eventCode: string;
  readonly component: string;
  readonly side: MappingSide;
  readonly accountSource: AccountSource;
  readonly ledgerAccountId: string | null;
  readonly accountRole: string | null;
  readonly branchId: string | null;
  readonly partyCategory: string | null;
  readonly paymentMethod: string | null;
}

export interface MappingAccountOption {
  readonly id: string;
  readonly code: string;
  readonly name: string;
  readonly accountTypeCode: string;
  readonly controlKind: string | null;
}

export interface ResolvedLine {
  readonly component: string;
  readonly side: MappingSide;
  readonly amount: number;
  readonly accountSource: AccountSource;
  readonly ledgerAccountId: string | null;
  readonly accountRole: string | null;
  readonly ruleId: string;
  readonly accountCode: string | null;
  readonly accountName: string | null;
}

export interface ResolutionResult {
  readonly eventKnown: boolean;
  readonly version: number;
  readonly lines: readonly ResolvedLine[];
  readonly unresolved: readonly { readonly component: string; readonly side: MappingSide }[];
  readonly problem: string | null;
  readonly message: string | null;
}

export interface SimulateRequest {
  readonly eventCode: string;
  readonly components: Readonly<Record<string, number>>;
  readonly branchId: string | null;
  readonly partyCategory: string | null;
  readonly paymentMethod: string | null;
}

export const ROLE_LABEL: Readonly<Record<string, string>> = { PartyControl: 'Customer / supplier control account', BankAccount: 'Bank / cash account of the event' };

export const MappingLimits = { dimension: 30 } as const;
