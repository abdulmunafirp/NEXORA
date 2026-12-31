import type { AddressType, PartyAddress } from '@/domains/accounts/models/partyModels';

/** Customers, suppliers and karigars of the Party service (PartyMaster.md §1.1–§1.7). */

export type { AddressType, PartyAddress };

export type PartyType = 'Customer' | 'Supplier' | 'Both';
/** The screen a list belongs to: Customer lists customers and "both", Supplier lists suppliers and "both". */
export type PartySide = 'Customer' | 'Supplier';
export type SupplierType = 'Trade' | 'BullionDealer' | 'JobWorker' | 'Service';
export type RegistrationType = 'Registered' | 'Composition' | 'Unregistered' | 'Consumer' | 'Overseas';
/** Values of the server's `PaymentModes` (Party.cs). */
export type PaymentMode = 'Cash' | 'Card' | 'Upi' | 'BankTransfer' | 'Cheque' | 'Credit';

export const PARTY_TYPES: readonly PartyType[] = ['Customer', 'Supplier', 'Both'];

export const SUPPLIER_TYPE_LABEL: Readonly<Record<SupplierType, string>> = {
  Trade: 'Trade', BullionDealer: 'Bullion dealer', JobWorker: 'Job worker (karigar)', Service: 'Service',
};

export const REGISTRATION_TYPE_LABEL: Readonly<Record<RegistrationType, string>> = {
  Registered: 'Registered', Composition: 'Composition', Unregistered: 'Unregistered', Consumer: 'Consumer', Overseas: 'Overseas',
};

export const PAYMENT_MODE_LABEL: Readonly<Record<PaymentMode, string>> = {
  Cash: 'Cash', Card: 'Card', Upi: 'UPI', BankTransfer: 'Bank transfer', Cheque: 'Cheque', Credit: 'Credit',
};

/** Supplier type of karigars (job workers). */
export const KARIGAR_SUPPLIER_TYPE: SupplierType = 'JobWorker';

export interface PartyTerms {
  readonly creditDays: number;
  /** Null = unlimited. */
  readonly creditLimit: number | null;
  readonly defaultPaymentMode: PaymentMode | null;
  readonly earlyDiscountPercent: number | null;
  readonly earlyDiscountDays: number | null;
}

export interface PartyContact {
  readonly name: string;
  readonly role: string | null;
  readonly mobile: string | null;
  readonly email: string | null;
  readonly isPrimary: boolean;
}

export interface PartyMasterListItem {
  readonly id: string;
  readonly code: string;
  readonly name: string;
  readonly displayName: string;
  readonly partyType: PartyType;
  readonly supplierType: SupplierType | null;
  readonly category: string | null;
  readonly isWalkIn: boolean;
  readonly registrationType: RegistrationType;
  readonly stateCode: string | null;
  readonly gstinMasked: string | null;
  readonly mobile: string | null;
  readonly creditDays: number;
  readonly active: boolean;
  readonly rowVersion: number;
}

/** A party with masked tax ids (the full values only through the audited tax-details reveal). */
export interface PartyMaster {
  readonly id: string;
  readonly code: string;
  readonly name: string;
  readonly displayName: string;
  readonly partyType: PartyType;
  readonly supplierType: SupplierType | null;
  readonly category: string | null;
  readonly isWalkIn: boolean;
  readonly walkInUnitId: string | null;
  readonly email: string | null;
  readonly mobile: string | null;
  readonly notes: string | null;
  readonly registrationType: RegistrationType;
  readonly gstinMasked: string | null;
  readonly panMasked: string | null;
  readonly stateCode: string | null;
  readonly otherTaxIdMasked: string | null;
  readonly hasGstin: boolean;
  readonly terms: PartyTerms;
  readonly receivableAccountId: string | null;
  readonly payableAccountId: string | null;
  readonly receivableAccountIds: readonly string[];
  readonly payableAccountIds: readonly string[];
  readonly addresses: readonly PartyAddress[];
  readonly contacts: readonly PartyContact[];
  readonly branchUnitIds: readonly string[];
  readonly active: boolean;
  readonly snapshotVersion: number;
  readonly rowVersion: number;
  readonly warnings: readonly string[];
}

/** Body of create / edit. Tax ids are sent in full: the server stores exactly what it receives (null clears a value). */
export interface PartyInput {
  readonly code: string | null;
  readonly name: string;
  readonly partyType: PartyType;
  readonly displayName: string | null;
  readonly supplierType: SupplierType | null;
  readonly category: string | null;
  readonly email: string | null;
  readonly mobile: string | null;
  readonly notes: string | null;
  readonly registrationType: RegistrationType;
  readonly gstin: string | null;
  readonly pan: string | null;
  readonly stateCode: string | null;
  readonly otherTaxId: string | null;
  readonly terms: PartyTerms;
  readonly receivableAccountId: string | null;
  readonly payableAccountId: string | null;
  readonly receivableAccountIds: readonly string[];
  readonly payableAccountIds: readonly string[];
  readonly addresses: readonly PartyAddress[];
  readonly contacts: readonly PartyContact[];
  readonly branchUnitIds: readonly string[];
}

export interface PartyTaxDetails {
  readonly partyId: string;
  readonly registrationType: RegistrationType;
  readonly gstin: string | null;
  readonly pan: string | null;
  readonly stateCode: string | null;
  readonly otherTaxId: string | null;
}

export interface PartyUsage {
  readonly partyId: string;
  readonly used: boolean;
  readonly usedAsCustomer: boolean;
  readonly usedAsSupplier: boolean;
}

export interface ControlAccountOption {
  readonly id: string;
  readonly code: string;
  readonly name: string;
  readonly controlKind: string;
}

export interface KycType {
  readonly id: string;
  readonly code: string;
  readonly name: string;
  readonly numberPattern: string;
  /** False = only the last 4 characters are stored. */
  readonly storeFullNumber: boolean;
}

export interface TaxRegion {
  readonly code: string;
  readonly name: string;
  readonly intraStateComponent: string;
}

export type PartyCodeMode = 'Auto' | 'Manual';

export interface PartyFormOptions {
  readonly controlAccounts: readonly ControlAccountOption[];
  readonly addressTypes: readonly AddressType[];
  readonly kycTypes: readonly KycType[];
  readonly taxRegions: readonly TaxRegion[];
  readonly codeMode: PartyCodeMode;
}

export interface PartyKyc {
  readonly id: string;
  readonly kycTypeId: string;
  readonly typeCode: string;
  readonly typeName: string;
  readonly numberMasked: string;
  readonly documentId: string | null;
  readonly verifiedBy: string | null;
  readonly verifiedAt: string | null;
  readonly active: boolean;
  readonly createdBy: string | null;
  readonly createdAt: string;
}

export interface PartyKycStatus {
  readonly partyId: string;
  readonly hasVerifiedId: boolean;
  readonly types: readonly string[];
}

export interface PartyKycNumber {
  readonly id: string;
  readonly number: string;
  readonly isFullNumber: boolean;
}

/** Whether the session's company is maintained by the Party service (false = still Phase 2B, writes answer 409). */
export interface PartyMasterMode {
  readonly organizationId: string;
  readonly state: PartyMigrationState;
  readonly migrated: boolean;
}

export type PartyMigrationState = 'Pending' | 'Running' | 'Migrated' | 'Failed';

export interface PartyMigration {
  readonly organizationId: string;
  readonly organizationCode: string | null;
  readonly organizationName: string | null;
  readonly state: PartyMigrationState;
  readonly sourceCount: number;
  readonly importedCount: number;
  readonly checksumMatches: boolean;
  /** Mismatch details as a JSON string. */
  readonly differences: string | null;
  readonly startedAt: string | null;
  readonly completedAt: string | null;
  readonly startedBy: string | null;
  readonly attempts: number;
}

export const MIGRATION_STATE_COLOR: Readonly<Record<PartyMigrationState, string>> = {
  Pending: 'default', Running: 'processing', Migrated: 'success', Failed: 'error',
};

export const PartyMasterLimits = {
  code: 30, name: 200, category: 30, email: 256, mobile: 20, notes: 1000, otherTaxId: 50, contactName: 200, contactRole: 100,
  maxContacts: 10, maxCreditDays: 3650, maxDiscountDays: 365, maxBranches: 200,
} as const;

export const PARTY_CODE_PATTERN = /^[A-Za-z0-9._-]{1,30}$/;
export const MOBILE_PATTERN = /^[0-9+ ]*$/;
export const GSTIN_PATTERN = /^[0-9]{2}[A-Z]{5}[0-9]{4}[A-Z][1-9A-Z]Z[0-9A-Z]$/;
export const PAN_PATTERN = /^[A-Z]{5}[0-9]{4}[A-Z]$/;

/** Registration types that need a GSTIN; the others must not have one. */
export const GSTIN_REGISTRATION_TYPES: readonly RegistrationType[] = ['Registered', 'Composition'];
/** Registration types that need a state when there is no GSTIN. */
export const STATE_REGISTRATION_TYPES: readonly RegistrationType[] = ['Registered', 'Composition', 'Unregistered'];

/** State (first 2 characters) and PAN (characters 3–12) of a well-formed GSTIN; null for anything else (PartyMaster.md §1.2). */
export function gstinParts(gstin: string | null | undefined): { readonly stateCode: string; readonly pan: string } | null {
  if (!gstin || !GSTIN_PATTERN.test(gstin)) return null;
  return { stateCode: gstin.slice(0, 2), pan: gstin.slice(2, 12) };
}

export const isCustomerType = (type: PartyType) => type !== 'Supplier';
export const isSupplierType = (type: PartyType) => type !== 'Customer';

/** Whether a KYC number fits its type's pattern; a pattern the browser cannot read is left to the server. */
export function matchesKycPattern(type: KycType, number: string): boolean {
  if (!number) return false;
  try {
    return new RegExp(type.numberPattern).test(number);
  } catch {
    return true;
  }
}

/** Migration differences (a JSON string) indented for reading; text that is not JSON is shown as it is. */
export function formatDifferences(differences: string): string {
  try {
    return JSON.stringify(JSON.parse(differences), null, 2);
  } catch {
    return differences;
  }
}
