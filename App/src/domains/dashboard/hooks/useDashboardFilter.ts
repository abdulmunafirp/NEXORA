import { useCallback, useMemo } from 'react';
import { useSearchParams } from 'react-router';
import type { ReportForm } from '@/domains/reports/models/reportModels';
import type { DashboardFilter } from '../models/dashboardModels';
import { availablePresets, DEFAULT_PRESET, isPreset, resolvePreset, todayIso, type DateRange, type RangePreset } from '../models/dateRangePresets';

/**
 * Preset from the URL, else the default; a preset the calendar cannot answer falls back to Today. The choice lives in the
 * URL only – the frontend rules allow no browser storage, so a new visit starts with the default (This financial year).
 */
function pickPreset(search: URLSearchParams, presets: readonly RangePreset[]): RangePreset {
  const asked = search.get('range');
  const candidate = isPreset(asked) ? asked : DEFAULT_PRESET;
  return presets.includes(candidate) ? candidate : 'today';
}

function customRange(search: URLSearchParams): DateRange | null {
  const from = search.get('from');
  const to = search.get('to');
  return from && to && from <= to && to <= todayIso() ? { from, to } : null;
}

/**
 * Dashboard filter kept in the URL (`range`, `from` / `to` for Custom, `unitIds`) so a link opens the same view
 * (ManagementDashboard.md §1.1).
 */
export function useDashboardFilter(form: ReportForm) {
  const [search, setSearch] = useSearchParams();
  const presets = useMemo(() => availablePresets(form.years), [form.years]);
  const preset = pickPreset(search, presets);
  const custom = preset === 'custom' ? customRange(search) : null;
  const dates = custom ?? resolvePreset(preset === 'custom' ? DEFAULT_PRESET : preset, form.years) ?? { from: todayIso(), to: todayIso() };
  const unitIds = search.getAll('unitIds');
  const unitKey = unitIds.join(',');
  const filter: DashboardFilter = useMemo(() => ({ from: dates.from, to: dates.to, unitIds: unitKey ? unitKey.split(',') : [] }), [dates.from, dates.to, unitKey]);

  const update = useCallback((change: (next: URLSearchParams) => void) => {
    const next = new URLSearchParams(search);
    change(next);
    setSearch(next, { replace: true });
  }, [search, setSearch]);

  const setPreset = useCallback((value: RangePreset) => {
    update((next) => {
      next.set('range', value);
      if (value === 'custom') { next.set('from', filter.from); next.set('to', filter.to); } else { next.delete('from'); next.delete('to'); }
    });
  }, [update, filter.from, filter.to]);

  const setCustom = useCallback((range: DateRange) => update((next) => { next.set('range', 'custom'); next.set('from', range.from); next.set('to', range.to); }), [update]);
  const setUnits = useCallback((ids: readonly string[]) => update((next) => { next.delete('unitIds'); ids.forEach((id) => next.append('unitIds', id)); }), [update]);
  return { preset, presets, filter, setPreset, setCustom, setUnits };
}
