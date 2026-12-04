import { useMemo } from 'react';
import { useAuth } from '@/domains/authentication/hooks/authContext';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { DataTable, applyQueryToExport, describeCriteria, useClientTable, useTableExport, useTableQuery } from '@/shared/components/data-table';
import { LoadError } from '@/shared/components/LoadError';
import { useYearPeriods } from '../../hooks/useCalendarData';
import { usePeriodActions } from '../../hooks/usePeriodActions';
import { AccountsPermissions } from '../../models/accountsPermissions';
import type { FinancialPeriod, FinancialYear } from '../../models/calendarModels';
import { periodColumns } from './periodColumns';
import { PeriodHistoryDrawer } from './PeriodHistoryDrawer';
import { ReopenDialog } from './ReopenDialog';

interface PeriodTableProps {
  readonly year: FinancialYear;
  readonly canChange: boolean;
  readonly onChanged: () => void;
}

/** The twelve periods of a year with status tags, actions per status and permission, history and export. */
export function PeriodTable({ year, canChange, onChanged }: PeriodTableProps) {
  const { state, reload } = useYearPeriods(year.id);
  const refresh = () => { void reload(); onChanged(); };
  const ops = usePeriodActions(canChange, refresh);
  const columns = useMemo(() => periodColumns(ops.actions), [ops.actions]);
  const { query, setQuery, reset } = useTableQuery({ pageSize: 20 });
  const { page, matching } = useClientTable(state.data, columns, query);
  const generatedBy = useAuth().session?.claims.displayName ?? '';
  const canExport = usePermissions().has(AccountsPermissions.yearView);
  const exporter = useTableExport({
    title: `Financial periods ${year.code}`, fileName: 'accounts-periods', columns, criteria: describeCriteria(query, columns),
    fetchRows: () => Promise.resolve(applyQueryToExport({ rows: matching, totalCount: matching.length, truncated: false, maxRows: matching.length }, columns, query)),
    generatedBy, enabled: canExport,
  });
  if (state.phase === 'failed' && !state.data) return <LoadError error={state.error} onRetry={() => void reload()} />;
  return (
    <>
      <DataTable<FinancialPeriod> rowKey={(p) => p.id} columns={columns} page={page} loading={state.phase === 'loading'} query={query}
        onQueryChange={setQuery} onReset={reset} exporter={exporter} searchPlaceholder="Search period" scrollX={860} />
      {ops.reopening && <ReopenDialog period={ops.reopening} busy={ops.busy} onCancel={() => ops.setReopening(null)} onConfirm={(reason) => ops.reopening && ops.change(ops.reopening, 'reopen', reason)} />}
      {ops.historyOf && <PeriodHistoryDrawer period={ops.historyOf} onClose={() => ops.setHistoryOf(null)} />}
    </>
  );
}
