import { useAuth } from '@/domains/authentication/hooks/authContext';
import { applyQueryToExport, describeCriteria, useClientTable, useTableExport, useTableQuery, type DataColumn } from '@/shared/components/data-table';
import { useAsyncData } from '@/shared/hooks/useAsyncData';
import { taxService } from '../services/taxService';

interface ClientListOptions<T> {
  readonly rows: readonly T[] | undefined;
  readonly columns: readonly DataColumn<T>[];
  readonly title: string;
  readonly fileName: string;
}

/** Search, filter, sort and export of a list loaded whole (the tax lists are small: one company's codes and GSTINs). */
export function useClientList<T>({ rows, columns, title, fileName }: ClientListOptions<T>) {
  const { query, setQuery, reset } = useTableQuery();
  const { page, matching } = useClientTable(rows, columns, query);
  const exporter = useTableExport({
    title, fileName, columns,
    fetchRows: () => Promise.resolve(applyQueryToExport({ rows: matching, totalCount: matching.length, truncated: false, maxRows: matching.length }, columns, query)),
    criteria: describeCriteria(query, columns),
    generatedBy: useAuth().session?.claims.displayName ?? '', enabled: true,
  });
  return { query, setQuery, reset, page, exporter };
}

/** Tax codes and HSN / SAC codes together: the HSN form chooses a default tax code, the test panel both. */
export function useTaxCatalogue() {
  return useAsyncData(async (signal) => {
    const [codes, hsn] = await Promise.all([taxService.codes(signal), taxService.hsnCodes(signal)]);
    return { codes, hsn };
  }, []);
}

/** The company and its units, and the states (registration form and test panel). */
export function useTaxReference() {
  return useAsyncData(async (signal) => {
    const [units, regions] = await Promise.all([taxService.units(signal), taxService.regions(signal)]);
    return { units, regions };
  }, []);
}
