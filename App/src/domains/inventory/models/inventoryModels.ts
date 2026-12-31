/**
 * Inventory masters and board rates (InventoryMasters.md, BoardRates.md): the API shapes of the Inventory service. The
 * value lists below are the service's fixed vocabularies (kinds, bases, modes, types), not business data: metals, purities,
 * categories and rates always come from the server.
 */

/** Permission keys of the Inventory screens. UI hints only; the API enforces them. */
export const InventoryPermissions = {
  masterView: 'inventory.master.view',
  masterConfigure: 'inventory.master.configure',
  rateView: 'inventory.rate.view',
  rateConfigure: 'inventory.rate.configure',
} as const;

export interface Option<T extends string = string> {
  readonly value: T;
  readonly label: string;
}

export type RateMode = 'Derived' | 'Manual';
export const RATE_MODES: readonly Option<RateMode>[] = [
  { value: 'Derived', label: 'Derived from the basis' },
  { value: 'Manual', label: 'Entered by hand' },
];

export type CategoryKind = 'Jewellery' | 'Metal' | 'Stone' | 'Service';
export const CATEGORY_KINDS: readonly Option<CategoryKind>[] = [
  { value: 'Jewellery', label: 'Jewellery' },
  { value: 'Metal', label: 'Metal (bullion / old gold)' },
  { value: 'Stone', label: 'Stone' },
  { value: 'Service', label: 'Service' },
];

export type MakingBasis = 'PerGram' | 'PercentOfMetal' | 'Fixed';
export const MAKING_BASES: readonly Option<MakingBasis>[] = [
  { value: 'PerGram', label: 'Per gram' },
  { value: 'PercentOfMetal', label: '% of metal value' },
  { value: 'Fixed', label: 'Fixed per piece' },
];

export type LocationType = 'Showroom' | 'Counter' | 'Safe' | 'Karigar' | 'InTransit' | 'Melting';
export const LOCATION_TYPES: readonly Option<LocationType>[] = [
  { value: 'Showroom', label: 'Showroom' },
  { value: 'Counter', label: 'Counter' },
  { value: 'Safe', label: 'Safe / vault' },
  { value: 'Karigar', label: 'Karigar (job worker)' },
  { value: 'Melting', label: 'Melting' },
  { value: 'InTransit', label: 'In transit' },
];
/** Types a user may create; the TRANSIT location comes with its warehouse. */
export const CREATABLE_LOCATION_TYPES = LOCATION_TYPES.filter((t) => t.value !== 'InTransit');

/** Field lengths of the Inventory service (InventoryRules, Designs, BoardRates). */
/** Owner types of the images kept in the Document service. */
export const DESIGN_IMAGES = 'inventory.design';
export const CATEGORY_IMAGES = 'inventory.category';
export const MAIN_CATEGORY_IMAGES = 'inventory.main-category';

export const InventoryLimits = { code: 30, name: 100, designNotes: 500, rateNote: 300 } as const;

export const labelOf = (options: readonly Option[], value: string | null | undefined) => options.find((o) => o.value === value)?.label ?? value ?? '';

export interface Purity {
  readonly id: string;
  readonly metalId: string;
  readonly metalCode: string;
  readonly code: string;
  readonly name: string;
  readonly purityPercent: number;
  readonly isRateBasis: boolean;
  readonly rateMode: RateMode;
  readonly sortOrder: number;
  readonly active: boolean;
  readonly rowVersion: number;
}

export interface Metal {
  readonly id: string;
  readonly code: string;
  readonly name: string;
  readonly weightUnit: string;
  readonly active: boolean;
  readonly rowVersion: number;
  readonly purities: readonly Purity[];
}

export interface PurityInput {
  readonly code: string;
  readonly name: string;
  readonly purityPercent: number;
  readonly isRateBasis: boolean;
  readonly rateMode: RateMode;
  readonly sortOrder: number;
}

export interface CategoryInput {
  readonly code: string;
  readonly name: string;
  readonly kind: CategoryKind;
  readonly metalId: string | null;
  readonly purityId: string | null;
  readonly makingBasis: MakingBasis;
  readonly makingValue: number;
  readonly wastagePercent: number;
  readonly hallmarkCharge: number;
  readonly huidRequired: boolean;
  readonly hsnCode: string | null;
  readonly taxCodeId: string | null;
  readonly sortOrder: number;
  /** Null: not grouped. */
  readonly mainCategoryId: string | null;
}

export interface MainCategoryInput {
  readonly code: string;
  readonly name: string;
  readonly sortOrder: number;
}

/** A main category (Gold, Diamond…): the item categories below it are its subcategories. */
export interface MainCategory extends MainCategoryInput {
  readonly id: string;
  readonly subcategories: number;
  readonly active: boolean;
  readonly rowVersion: number;
}

export interface Category extends CategoryInput {
  readonly id: string;
  readonly metalCode: string | null;
  readonly purityCode: string | null;
  readonly purityPercent: number | null;
  readonly mainCategoryCode: string | null;
  readonly mainCategoryName: string | null;
  readonly active: boolean;
  readonly rowVersion: number;
}

export interface DesignInput {
  /** Empty: the server generates the code from `numbering.design.format`. */
  readonly code: string | null;
  readonly name: string;
  readonly categoryId: string;
  readonly estNetWeightMin: number | null;
  readonly estNetWeightMax: number | null;
  readonly makingValue: number | null;
  readonly wastagePercent: number | null;
  readonly notes: string | null;
}

export interface Design extends DesignInput {
  readonly id: string;
  readonly code: string;
  readonly categoryCode: string | null;
  readonly categoryName: string | null;
  readonly mainCategoryName: string | null;
  readonly active: boolean;
  readonly rowVersion: number;
}

export interface UnitOption {
  readonly id: string;
  readonly code: string;
  readonly name: string;
  readonly parentId: string | null;
  readonly isFinancialEntity: boolean;
  readonly active: boolean;
}

export interface Warehouse {
  readonly id: string;
  readonly unitId: string;
  readonly unitCode: string | null;
  readonly unitName: string | null;
  readonly code: string;
  readonly name: string;
  readonly active: boolean;
  readonly rowVersion: number;
}

export interface Location {
  readonly id: string;
  readonly warehouseId: string;
  readonly warehouseCode: string | null;
  readonly unitId: string;
  readonly code: string;
  readonly name: string;
  readonly type: LocationType;
  readonly partyId: string | null;
  readonly partyName: string | null;
  readonly active: boolean;
  readonly rowVersion: number;
}

export interface TemplateResult {
  readonly created: readonly string[];
  readonly skipped: readonly string[];
  readonly needsHsn: readonly string[];
}

export type RateStatus = 'Active' | 'PendingApproval' | 'Rejected';
export type RateSource = 'Manual' | 'Derived';

export interface BoardRate {
  readonly id: string;
  readonly metalId: string;
  readonly metalCode: string | null;
  readonly purityId: string;
  readonly purityCode: string | null;
  readonly purityPercent: number | null;
  readonly ratePerGram: number;
  readonly rateDate: string;
  readonly effectiveAt: string;
  readonly source: RateSource;
  readonly status: RateStatus;
  readonly entryId: string;
  readonly basisRateId: string | null;
  readonly note: string | null;
  readonly createdBy: string | null;
  readonly approvedBy: string | null;
  readonly approvedAt: string | null;
}

export interface RateEntryInput {
  readonly purityId: string;
  readonly ratePerGram: number;
}

export interface RateEntryRequest {
  readonly metalId: string;
  readonly effectiveAt: string | null;
  readonly entries: readonly RateEntryInput[];
  readonly note: string | null;
}

export interface RateEntryResult {
  readonly entryId: string;
  readonly rateDate: string;
  readonly effectiveAt: string;
  readonly status: RateStatus;
  readonly rows: readonly BoardRate[];
}

export interface TodayRateRow {
  readonly metalId: string;
  readonly metalCode: string;
  readonly purityId: string;
  readonly purityCode: string;
  readonly purityPercent: number;
  readonly isRateBasis: boolean;
  readonly rateMode: RateMode;
  readonly missing: boolean;
  readonly rate: BoardRate | null;
  readonly pending: boolean;
}

export interface TodayRates {
  readonly rateDate: string;
  readonly at: string;
  readonly rows: readonly TodayRateRow[];
}

export interface RateHistoryFilter {
  readonly metalId?: string | undefined;
  readonly purityId?: string | undefined;
  readonly from?: string | undefined;
  readonly to?: string | undefined;
}

/** Per-gram rate in rupees, two decimals with Indian grouping (₹13,260.45). */
export function formatRate(value: number | null | undefined): string {
  if (value === null || value === undefined) return '—';
  return `₹${value.toLocaleString('en-IN', { minimumFractionDigits: 2, maximumFractionDigits: 2 })}`;
}

export const formatPercent = (value: number | null | undefined) => (value === null || value === undefined ? '—' : `${value.toLocaleString('en-IN', { maximumFractionDigits: 3 })}%`);

/** The active metals and purities as today's rate grid lists them (board rates need no masters permission). */
export function metalsOfToday(today: TodayRates): Metal[] {
  const metals = new Map<string, Metal>();
  today.rows.forEach((row, index) => {
    const purity: Purity = {
      id: row.purityId, metalId: row.metalId, metalCode: row.metalCode, code: row.purityCode, name: row.purityCode, purityPercent: row.purityPercent,
      isRateBasis: row.isRateBasis, rateMode: row.rateMode, sortOrder: index, active: true, rowVersion: 0,
    };
    const metal = metals.get(row.metalId) ?? { id: row.metalId, code: row.metalCode, name: row.metalCode, weightUnit: 'g', active: true, rowVersion: 0, purities: [] };
    metals.set(row.metalId, { ...metal, purities: [...metal.purities, purity] });
  });
  return [...metals.values()];
}
