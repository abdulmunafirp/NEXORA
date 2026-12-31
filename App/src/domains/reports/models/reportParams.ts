/**
 * Report parameters kept in the URL query (W2): shareable, the back button works and a drill-down returns to them. The
 * names are the API's query names, so the applied parameters are sent to the report API unchanged.
 */
export type ParamValue = string | readonly string[];
export type ReportParams = Readonly<Record<string, ParamValue | undefined>>;

/** Parameters that can repeat (`unitIds=a&unitIds=b`) on every screen that has them. */
const MULTI = new Set(['unitIds', 'accountIds', 'types', 'sourceModules', 'voucherTypes', 'bankAccountIds', 'partyIds', 'categories',
  'mainCategoryIds', 'categoryIds', 'locationIds', 'purityIds', 'metalIds', 'statuses', 'kinds']);

/** `multi`: keys that repeat on this screen only (`groupBy` takes several values on stock summary, one elsewhere). */
export function paramsFromSearch(search: URLSearchParams, keys: readonly string[], multi?: readonly string[]): ReportParams {
  const result: Record<string, ParamValue> = {};
  for (const key of keys) {
    if (MULTI.has(key) || multi?.includes(key)) {
      const values = search.getAll(key).filter((v) => v !== '');
      if (values.length > 0) result[key] = values;
    } else {
      const value = search.get(key);
      if (value) result[key] = value;
    }
  }
  return result;
}

export function toSearch(params: ReportParams): URLSearchParams {
  const search = new URLSearchParams();
  for (const [key, value] of Object.entries(params)) {
    if (value === undefined || value === '') continue;
    if (typeof value === 'string') search.set(key, value);
    else value.forEach((v) => search.append(key, v));
  }
  return search;
}

export function single(params: ReportParams, key: string): string | undefined {
  const value = params[key];
  return typeof value === 'string' ? value : undefined;
}

export function many(params: ReportParams, key: string): readonly string[] {
  const value = params[key];
  if (value === undefined) return [];
  return typeof value === 'string' ? [value] : value;
}

/** The parameters with one key changed (undefined / empty removes it). */
export function withParam(params: ReportParams, key: string, value: ParamValue | undefined | null): ReportParams {
  const next: Record<string, ParamValue | undefined> = { ...params };
  if (value === null || value === undefined || value === '' || (typeof value !== 'string' && value.length === 0)) delete next[key];
  else next[key] = value;
  return next;
}

/** The parameters for the audit entry of an export (`export-log`): lists joined with commas. */
export function toLogParameters(params: ReportParams): Record<string, string | null> {
  const result: Record<string, string | null> = {};
  for (const [key, value] of Object.entries(params)) {
    if (value !== undefined) result[key] = typeof value === 'string' ? value : value.join(',');
  }
  return result;
}
