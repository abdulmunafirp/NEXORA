import type { HsnCode, TaxCode } from '@/domains/accounts/models/taxModels';
import { taxService } from '@/domains/accounts/services/taxService';
import { useAsyncData } from '@/shared/hooks/useAsyncData';
import type { CategoryKind, MainCategory, Metal } from '../models/inventoryModels';
import { inventoryService } from '../services/inventoryService';

export interface CategoryOptions {
  readonly metals: readonly Metal[];
  readonly mainCategories: readonly MainCategory[];
  /** Null when the user cannot read the tax configuration: the HSN / SAC code is typed and checked by the server. */
  readonly tax: { readonly codes: readonly TaxCode[]; readonly hsn: readonly HsnCode[] } | null;
}

async function loadTax(signal: AbortSignal): Promise<CategoryOptions['tax']> {
  try {
    const [codes, hsn] = await Promise.all([taxService.codes(signal), taxService.hsnCodes(signal)]);
    return { codes, hsn };
  } catch {
    return null;
  }
}

/** Metals with their purities, the main categories and the company's HSN / SAC and tax codes (InventoryMasters.md §1.3). */
export function useCategoryOptions() {
  return useAsyncData<CategoryOptions>(async (signal) => {
    const [metals, mainCategories, tax] = await Promise.all([inventoryService.metals(signal), inventoryService.mainCategories(signal), loadTax(signal)]);
    return { metals, mainCategories, tax };
  }, []);
}

/** Service categories take SAC codes and service tax codes; the other kinds HSN codes and goods tax codes. */
export const needsSac = (kind: CategoryKind | undefined) => kind === 'Service';
export const hasMetal = (kind: CategoryKind | undefined) => kind === 'Jewellery' || kind === 'Metal';

export function hsnOptions(tax: CategoryOptions['tax'], kind: CategoryKind | undefined, current: string | null | undefined) {
  const wanted = needsSac(kind) ? 'SAC' : 'HSN';
  return (tax?.hsn ?? []).filter((h) => h.kind === wanted && (h.active || h.code === current)).map((h) => ({ value: h.code, label: `${h.code} — ${h.description}` }));
}

export function taxCodeOptions(tax: CategoryOptions['tax'], kind: CategoryKind | undefined, current: string | null | undefined) {
  const wanted = needsSac(kind) ? 'Service' : 'Goods';
  return (tax?.codes ?? []).filter((c) => c.kind === wanted && (c.active || c.id === current)).map((c) => ({ value: c.id, label: `${c.code} — ${c.name}` }));
}

export function purityOptions(metals: readonly Metal[], metalId: string | null | undefined, current: string | null | undefined) {
  const metal = metals.find((m) => m.id === metalId);
  return (metal?.purities ?? []).filter((p) => p.active || p.id === current).map((p) => ({ value: p.id, label: `${p.code} (${p.purityPercent}%)` }));
}
