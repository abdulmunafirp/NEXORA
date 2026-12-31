import { requestData } from '@/shared/api/httpClient';
import type { ExportResult } from '@/shared/components/data-table';
import type {
  BoardRate, Category, CategoryInput, Design, DesignInput, Location, MainCategory, MainCategoryInput, Metal, Purity, PurityInput, RateEntryRequest, RateEntryResult, RateHistoryFilter,
  TemplateResult, TodayRates, UnitOption, Warehouse,
} from '../models/inventoryModels';

const INVENTORY = '/api/v1/inventory';
const withSignal = (signal?: AbortSignal) => (signal ? { signal } : {});
const id = (value: string) => encodeURIComponent(value);

interface Versioned {
  readonly id: string;
  readonly rowVersion: number;
}

/** Query string of the set values only. */
function query(values: Readonly<Record<string, string | number | undefined | null>>): string {
  const params = new URLSearchParams();
  Object.entries(values).forEach(([key, value]) => {
    if (value !== undefined && value !== null && value !== '') params.set(key, String(value));
  });
  const text = params.toString();
  return text ? `?${text}` : '';
}

const setStatus = <T,>(resource: string, item: Versioned, active: boolean) =>
  requestData<T>(`${INVENTORY}/${resource}/${id(item.id)}/status`, { method: 'PUT', body: { active, rowVersion: item.rowVersion } });

/** Masters API of the Inventory service (through the gateway, InventoryMasters.md §1.7). */
export const inventoryService = {
  applyTemplate: () => requestData<TemplateResult>(`${INVENTORY}/apply-template`, { method: 'POST' }),

  metals: (signal?: AbortSignal) => requestData<Metal[]>(`${INVENTORY}/metals`, withSignal(signal)),
  createMetal: (code: string, name: string) => requestData<Metal>(`${INVENTORY}/metals`, { method: 'POST', body: { code, name } }),
  updateMetal: (metal: Metal, code: string, name: string) =>
    requestData<Metal>(`${INVENTORY}/metals/${id(metal.id)}`, { method: 'PUT', body: { code, name, rowVersion: metal.rowVersion } }),
  setMetalStatus: (metal: Metal, active: boolean) => setStatus<Metal>('metals', metal, active),

  createPurity: (metalId: string, purity: PurityInput) => requestData<Purity>(`${INVENTORY}/purities`, { method: 'POST', body: { metalId, purity } }),
  updatePurity: (current: Purity, purity: PurityInput) =>
    requestData<Purity>(`${INVENTORY}/purities/${id(current.id)}`, { method: 'PUT', body: { purity, rowVersion: current.rowVersion } }),
  setPurityStatus: (purity: Purity, active: boolean) => setStatus<Purity>('purities', purity, active),

  mainCategories: (signal?: AbortSignal) => requestData<MainCategory[]>(`${INVENTORY}/main-categories`, withSignal(signal)),
  createMainCategory: (category: MainCategoryInput) => requestData<MainCategory>(`${INVENTORY}/main-categories`, { method: 'POST', body: category }),
  updateMainCategory: (current: MainCategory, category: MainCategoryInput) =>
    requestData<MainCategory>(`${INVENTORY}/main-categories/${id(current.id)}`, { method: 'PUT', body: { category, rowVersion: current.rowVersion } }),
  setMainCategoryStatus: (category: MainCategory, active: boolean) => setStatus<MainCategory>('main-categories', category, active),

  categories: (signal?: AbortSignal) => requestData<Category[]>(`${INVENTORY}/categories`, withSignal(signal)),
  /** Every category (audited export). */
  exportCategories: () => requestData<ExportResult<Category>>(`${INVENTORY}/categories/export`),
  createCategory: (category: CategoryInput) => requestData<Category>(`${INVENTORY}/categories`, { method: 'POST', body: category }),
  updateCategory: (current: Category, category: CategoryInput) =>
    requestData<Category>(`${INVENTORY}/categories/${id(current.id)}`, { method: 'PUT', body: { category, rowVersion: current.rowVersion } }),
  setCategoryStatus: (category: Category, active: boolean) => setStatus<Category>('categories', category, active),

  designs: (search: string, signal?: AbortSignal) => requestData<Design[]>(`${INVENTORY}/designs${query({ q: search.trim() })}`, withSignal(signal)),
  /** Every design matching the search (audited export). */
  exportDesigns: (search: string) => requestData<ExportResult<Design>>(`${INVENTORY}/designs/export${query({ q: search.trim() })}`),
  createDesign: (design: DesignInput) => requestData<Design>(`${INVENTORY}/designs`, { method: 'POST', body: design }),
  updateDesign: (current: Design, design: DesignInput) =>
    requestData<Design>(`${INVENTORY}/designs/${id(current.id)}`, { method: 'PUT', body: { design, rowVersion: current.rowVersion } }),
  setDesignStatus: (design: Design, active: boolean) => setStatus<Design>('designs', design, active),

  /** The company and the branches the user may work in (warehouse form). */
  units: (signal?: AbortSignal) => requestData<UnitOption[]>(`${INVENTORY}/form/units`, withSignal(signal)),
  warehouses: (signal?: AbortSignal) => requestData<Warehouse[]>(`${INVENTORY}/warehouses`, withSignal(signal)),
  createWarehouse: (unitId: string, code: string, name: string) =>
    requestData<Warehouse>(`${INVENTORY}/warehouses`, { method: 'POST', body: { unitId, code, name } }),
  updateWarehouse: (warehouse: Warehouse, code: string, name: string) =>
    requestData<Warehouse>(`${INVENTORY}/warehouses/${id(warehouse.id)}`, { method: 'PUT', body: { code, name, rowVersion: warehouse.rowVersion } }),
  setWarehouseStatus: (warehouse: Warehouse, active: boolean) => setStatus<Warehouse>('warehouses', warehouse, active),

  locations: (signal?: AbortSignal) => requestData<Location[]>(`${INVENTORY}/locations`, withSignal(signal)),
  createLocation: (body: { warehouseId: string; code: string; name: string; type: string; partyId: string | null }) =>
    requestData<Location>(`${INVENTORY}/locations`, { method: 'POST', body }),
  updateLocation: (location: Location, code: string, name: string, partyId: string | null) =>
    requestData<Location>(`${INVENTORY}/locations/${id(location.id)}`, { method: 'PUT', body: { code, name, partyId, rowVersion: location.rowVersion } }),
  setLocationStatus: (location: Location, active: boolean) => setStatus<Location>('locations', location, active),
};

/** Board rates API of the Inventory service (BoardRates.md §1.1–§1.3). The browser never derives a rate: it shows `preview`. */
export const boardRateService = {
  today: (signal?: AbortSignal) => requestData<TodayRates>(`${INVENTORY}/board-rates/today`, withSignal(signal)),
  /** The rows an entry would store (derived purities included); nothing is saved. */
  preview: (request: RateEntryRequest) => requestData<RateEntryResult>(`${INVENTORY}/board-rates/preview`, { method: 'POST', body: request }),
  enter: (request: RateEntryRequest) => requestData<RateEntryResult>(`${INVENTORY}/board-rates`, { method: 'POST', body: request }),
  history: (filter: RateHistoryFilter, signal?: AbortSignal) => requestData<BoardRate[]>(`${INVENTORY}/board-rates${query({ ...filter })}`, withSignal(signal)),
  /** Every rate matching the filter (audited export). */
  exportHistory: (filter: RateHistoryFilter) => requestData<ExportResult<BoardRate>>(`${INVENTORY}/board-rates/export${query({ ...filter })}`),
};
