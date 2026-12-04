/** Organisation unit (OrganizationManagement.md §1.2). `rowVersion` must be sent back on every change. */
export interface OrganizationUnit {
  readonly id: string;
  readonly typeId: string;
  readonly typeCode: string;
  readonly typeName: string;
  readonly isFinancialEntity: boolean;
  readonly parentId: string | null;
  readonly code: string;
  readonly name: string;
  readonly legalName: string | null;
  readonly registrationNumber: string | null;
  readonly baseCurrencyCode: string | null;
  readonly currencyLocked: boolean;
  readonly addresses: readonly Address[];
  readonly path: string;
  readonly depth: number;
  readonly active: boolean;
  readonly rowVersion: number;
  readonly createdAt: string;
  readonly createdBy: string | null;
  readonly modifiedAt: string | null;
  readonly modifiedBy: string | null;
}

/** Node of the organisation tree. */
export interface OrganizationTreeNode {
  readonly id: string;
  readonly parentId: string | null;
  readonly code: string;
  readonly name: string;
  readonly typeCode: string;
  readonly typeName: string;
  readonly isFinancialEntity: boolean;
  readonly baseCurrencyCode: string | null;
  readonly active: boolean;
  readonly children: readonly OrganizationTreeNode[];
}

/** Configurable level of the hierarchy (OrganizationManagement.md §1.1). */
export interface OrganizationUnitType {
  readonly id: string;
  readonly code: string;
  readonly name: string;
  readonly isRoot: boolean;
  readonly isFinancialEntity: boolean;
  readonly sortOrder: number;
  readonly active: boolean;
  readonly allowedParentTypeIds: readonly string[];
  readonly rowVersion: number;
}

export interface Currency {
  readonly code: string;
  readonly name: string;
  readonly minorUnits: number;
  readonly active: boolean;
}

/** Editable details of a unit (code, type and parent are fixed after creation). */
export interface OrganizationDetails {
  readonly name: string;
  readonly legalName?: string | null;
  readonly registrationNumber?: string | null;
  readonly baseCurrencyCode?: string | null;
  /** Replaces the unit's addresses (at most one per type); left out, the addresses stay as they are. */
  readonly addresses?: readonly AddressInput[];
}

/** One address of a unit, typed by purpose (next_step.md 2026-11-21: reusable address table). */
export interface AddressInput {
  readonly addressTypeCode: string;
  readonly line1: string;
  readonly line2?: string | null;
  readonly city?: string | null;
  readonly region?: string | null;
  readonly postalCode?: string | null;
  /** ISO 3166-1 alpha-2, e.g. AE. */
  readonly countryCode?: string | null;
}

export interface Address extends AddressInput {
  readonly id: string;
}

/** An address type offered for organisation units (Registered, Billing, Shipping, Correspondence). */
export interface AddressType {
  readonly code: string;
  readonly name: string;
  readonly sortOrder: number;
}

/** Field limits of an address (validated on the server as well). */
export const AddressLimits = { line: 200, city: 100, region: 100, postalCode: 20, countryCode: 2 } as const;

/** Only the fields the API accepts (drops the stored address ids). */
export function toAddressInputs(addresses: readonly AddressInput[] | undefined): AddressInput[] | undefined {
  return addresses?.map(({ addressTypeCode, line1, line2, city, region, postalCode, countryCode }) =>
    ({ addressTypeCode, line1, line2: line2 ?? null, city: city ?? null, region: region ?? null, postalCode: postalCode ?? null, countryCode: countryCode ?? null }));
}

export interface CreateOrganizationRequest extends OrganizationDetails {
  readonly typeId: string;
  readonly parentId: string | null;
  readonly code: string;
}

export interface UnitTypeRequest {
  readonly name: string;
  readonly isFinancialEntity: boolean;
  readonly sortOrder: number;
  readonly allowedParentTypeIds: readonly string[];
}

export interface CreateUnitTypeRequest extends UnitTypeRequest {
  readonly code: string;
}

/** Field limits of the API (validated on the server as well). */
export const OrganizationLimits = { code: 50, name: 200, legalName: 300, registrationNumber: 100 } as const;

/** Unit and unit-type codes: letters, digits, '-' and '_'; stored as typed, unique ignoring case (same rule as the server). */
export const ORGANIZATION_CODE_PATTERN = /^[A-Za-z0-9_-]{1,50}$/;
