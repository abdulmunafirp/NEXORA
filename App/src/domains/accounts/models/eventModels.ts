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
  /** Item category condition (Inventory events, W2). */
  readonly itemCategory: string | null;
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
  readonly itemCategory: string | null;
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
  readonly itemCategory: string | null;
}

export interface ResolutionResult {
  readonly eventKnown: boolean;
  readonly version: number;
  readonly lines: readonly ResolvedLine[];
  readonly unresolved: readonly { readonly component: string; readonly side: MappingSide; readonly itemCategory: string | null }[];
  readonly problem: string | null;
  readonly message: string | null;
}

export interface SimulateRequest {
  readonly eventCode: string;
  readonly components: Readonly<Record<string, number>>;
  readonly branchId: string | null;
  readonly partyCategory: string | null;
  readonly paymentMethod: string | null;
  /** Amounts with an item category (events with the itemCategory dimension). */
  readonly lines?: readonly SimulateLine[];
}

export interface SimulateLine {
  readonly component: string;
  readonly amount: number;
  readonly itemCategory: string | null;
}

/** Dimension of events whose component amounts may carry an item category (W2). */
export const ITEM_CATEGORY_DIMENSION = 'itemCategory';

export const ROLE_LABEL: Readonly<Record<string, string>> = { PartyControl: 'Customer / supplier control account', BankAccount: 'Bank / cash account of the event' };

export const MappingLimits = { dimension: 30 } as const;

/** A seeded mapping set on offer (OperationalAccountingEvents.md §2). */
export interface MappingSetTemplate {
  readonly code: string;
  readonly version: number;
  readonly name: string;
  readonly description: string | null;
  readonly accountingStandard: string;
  readonly chartTemplateCode: string;
  readonly accountCount: number;
  readonly newAccountCount: number;
  readonly ruleCount: number;
  readonly eventCount: number;
}

/** One apply of a mapping set to the company (append-only history). */
export interface MappingSetApplication {
  readonly id: string;
  readonly templateCode: string;
  readonly templateVersion: number;
  readonly accountsCreated: number;
  readonly accountsUsed: number;
  readonly rulesAdded: number;
  readonly rulesKept: number;
  readonly appliedAt: string;
  readonly appliedBy: string | null;
}

export interface MappingSets {
  readonly companyStandard: string | null;
  readonly templates: readonly MappingSetTemplate[];
  readonly applications: readonly MappingSetApplication[];
}

/** What the apply does with an account or a rule. */
export type MappingSetAction = 'Create' | 'Use' | 'Add' | 'Keep' | 'Conflict';

export interface MappingSetAccountPlan {
  readonly code: string;
  readonly name: string;
  readonly groupCode: string;
  readonly action: MappingSetAction;
  readonly problem: string | null;
  readonly ledgerAccountId: string | null;
}

export interface MappingSetRulePlan {
  readonly eventCode: string;
  readonly component: string;
  readonly side: MappingSide;
  readonly target: string;
  readonly action: MappingSetAction;
  readonly problem: string | null;
  readonly existingTarget: string | null;
}

/** The preview (or the result) of applying a mapping set. */
export interface MappingSetPlan {
  readonly templateCode: string;
  readonly version: number;
  readonly name: string;
  readonly accountingStandard: string;
  readonly companyStandard: string | null;
  readonly canApply: boolean;
  readonly accountsToCreate: number;
  readonly accountsUsed: number;
  readonly rulesToAdd: number;
  readonly rulesKept: number;
  readonly conflicts: number;
  readonly accounts: readonly MappingSetAccountPlan[];
  readonly rules: readonly MappingSetRulePlan[];
  readonly notes: readonly string[];
}

export interface ApplyMappingSetResult {
  readonly applicationId: string;
  readonly plan: MappingSetPlan;
}
