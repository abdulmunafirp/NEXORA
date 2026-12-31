/** GST configuration (TaxConfiguration.md §1.1–§1.5) as returned by Accounting Configuration. Rates are data, never constants here. */

export type TaxCodeKind = 'Goods' | 'Service';
export type TaxTreatment = 'Taxable' | 'Exempt' | 'NilRated' | 'NonGst';
export type HsnKind = 'HSN' | 'SAC';
export type TaxRegistrationType = 'Regular' | 'Composition';
export type TaxDirection = 'Outward' | 'Inward';

export const TAX_TREATMENTS: readonly { value: TaxTreatment; label: string }[] = [
  { value: 'Taxable', label: 'Taxable' },
  { value: 'Exempt', label: 'Exempt' },
  { value: 'NilRated', label: 'Nil rated' },
  { value: 'NonGst', label: 'Non-GST' },
];

export const TAX_CODE_KINDS: readonly { value: TaxCodeKind; label: string }[] = [
  { value: 'Goods', label: 'Goods' },
  { value: 'Service', label: 'Service' },
];

export const HSN_KINDS: readonly { value: HsnKind; label: string }[] = [
  { value: 'HSN', label: 'HSN (goods)' },
  { value: 'SAC', label: 'SAC (services)' },
];

export const REGISTRATION_TYPES: readonly { value: TaxRegistrationType; label: string }[] = [
  { value: 'Regular', label: 'Regular' },
  { value: 'Composition', label: 'Composition' },
];

export interface TaxRegion {
  readonly id: string;
  readonly countryCode: string;
  readonly code: string;
  readonly name: string;
  readonly intraStateComponent: string;
  readonly active: boolean;
}

/** The company or a unit below it. */
export interface TaxUnit {
  readonly id: string;
  readonly parentId: string | null;
  readonly code: string;
  readonly name: string;
  readonly isCompany: boolean;
  readonly active: boolean;
}

export interface TaxRateVersion {
  readonly id: string;
  readonly effectiveFrom: string;
  readonly ratePercent: number;
  readonly cessPercent: number | null;
  /** True once the start date is on or before the company's today; it can no longer change. */
  readonly inEffect: boolean;
}

export interface TaxCode {
  readonly id: string;
  readonly code: string;
  readonly name: string;
  readonly kind: TaxCodeKind;
  readonly treatment: TaxTreatment;
  readonly active: boolean;
  readonly rowVersion: number;
  readonly currentRate: TaxRateVersion | null;
  readonly rates: readonly TaxRateVersion[];
}

export interface TaxCodeDetails {
  readonly code: string;
  readonly name: string;
  readonly kind: TaxCodeKind;
  readonly treatment: TaxTreatment;
}

export interface TaxRateInput {
  readonly effectiveFrom: string;
  readonly ratePercent: number;
  readonly cessPercent: number | null;
}

export type CreateTaxCodeRequest = TaxCodeDetails & TaxRateInput;

export interface HsnCode {
  readonly id: string;
  readonly code: string;
  readonly kind: HsnKind;
  readonly description: string;
  readonly defaultTaxCodeId: string;
  readonly defaultTaxCode: string;
  readonly active: boolean;
  readonly rowVersion: number;
}

export interface HsnCodeDetails {
  readonly code: string;
  readonly kind: HsnKind;
  readonly description: string;
  readonly defaultTaxCodeId: string;
}

export interface TaxTemplateResult {
  readonly codesCreated: number;
  readonly codesSkipped: readonly string[];
  readonly hsnCreated: number;
  readonly hsnSkipped: readonly string[];
}

export interface TaxRegistration {
  readonly id: string;
  readonly unitId: string;
  readonly unitCode: string;
  readonly unitName: string;
  /** Always masked (••••1Z5); the full GSTIN comes from the audited reveal call. */
  readonly gstinMasked: string;
  readonly stateCode: string;
  readonly stateName: string;
  readonly registrationType: TaxRegistrationType;
  readonly legalName: string;
  readonly tradeName: string | null;
  readonly effectiveFrom: string;
  readonly effectiveTo: string | null;
  readonly active: boolean;
  readonly rowVersion: number;
}

export interface TaxRegistrationDetails {
  readonly registrationType: TaxRegistrationType;
  readonly legalName: string;
  readonly tradeName: string | null;
  readonly effectiveFrom: string;
  readonly effectiveTo: string | null;
}

export interface CreateTaxRegistrationRequest extends TaxRegistrationDetails {
  readonly unitId: string;
  readonly gstin: string;
}

export interface ResolveTaxLine {
  readonly lineRef: string;
  readonly taxCodeId: string | null;
  readonly hsnCode: string | null;
  readonly taxableAmount: number;
}

export interface PreviewTaxRequest {
  readonly sellerUnitId: string;
  readonly documentDate: string;
  readonly direction: TaxDirection;
  readonly counterpartyStateCode: string | null;
  readonly counterpartyRegistrationType: string | null;
  readonly lines: readonly ResolveTaxLine[];
}

export interface TaxComponent {
  readonly component: string;
  readonly ratePercent: number;
  readonly amount: number;
}

export interface ResolvedTaxGroup {
  readonly taxCodeId: string;
  readonly taxCode: string;
  readonly treatment: TaxTreatment;
  readonly rateVersionId: string;
  readonly ratePercent: number;
  readonly cessPercent: number | null;
  readonly taxableAmount: number;
  readonly components: readonly TaxComponent[];
  readonly taxAmount: number;
}

export interface ResolvedTaxLine {
  readonly lineRef: string;
  readonly taxCodeId: string;
  readonly taxCode: string;
  readonly hsnCode: string | null;
  readonly rateVersionId: string;
  readonly taxableAmount: number;
  readonly components: readonly TaxComponent[];
  readonly taxAmount: number;
}

export interface TaxResolution {
  readonly interState: boolean;
  readonly compositionSeller: boolean;
  readonly exportTreatmentReview: boolean;
  readonly roundingLevel: string;
  readonly registration: {
    readonly id: string;
    readonly unitId: string;
    readonly gstin: string;
    readonly legalName: string;
    readonly tradeName: string | null;
    readonly stateCode: string;
    readonly stateName: string;
    readonly registrationType: string;
  };
  readonly groups: readonly ResolvedTaxGroup[];
  readonly lines: readonly ResolvedTaxLine[];
  readonly taxableAmount: number;
  readonly taxAmount: number;
  readonly totalAmount: number;
}

export const TaxLimits = { code: 30, name: 100, legalName: 200, description: 300, gstin: 15, hsn: 8 } as const;

/** Rate as text, e.g. 3 → "3%", 0.25 → "0.25%". */
export const formatRate = (value: number | null | undefined) => (value === null || value === undefined ? '' : `${Number(value.toFixed(4))}%`);

/** Buyer / supplier registration types as the party master records them; only Overseas changes the calculation (IGST). */
export const COUNTERPARTY_TYPES: readonly { value: string; label: string }[] = [
  { value: 'Registered', label: 'Registered' },
  { value: 'Unregistered', label: 'Unregistered' },
  { value: 'Consumer', label: 'Consumer' },
  { value: 'Composition', label: 'Composition' },
  { value: 'Overseas', label: 'Overseas' },
];
