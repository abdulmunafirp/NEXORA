import { useAsyncData } from '@/shared/hooks/useAsyncData';
import type { AccountGroup, ChartTreeNode, LedgerAccount } from '../models/chartModels';
import { chartService } from '../services/chartService';

/** Fresh details of a selected group or account. */
export type ChartNodeDetails =
  | { readonly kind: 'Group'; readonly group: AccountGroup }
  | { readonly kind: 'Account'; readonly account: LedgerAccount };

/** Accounting facts of the active organisation (company or not, active, base currency). */
export function useAccountingContext() {
  return useAsyncData((signal) => chartService.context(signal), []);
}

/** Account types, statement classifications, active groups and templates, needed by the forms. */
export function useChartReference() {
  return useAsyncData(async (signal) => {
    const [types, classifications, groups, templates] = await Promise.all([
      chartService.types(signal), chartService.classifications(signal), chartService.groups(signal), chartService.templates(signal),
    ]);
    return { types, classifications, groups, templates };
  }, []);
}

/** The company's accounting standard and the default standard of the empty-chart screen. */
export function useChartProfile(enabled: boolean) {
  return useAsyncData((signal) => (enabled ? chartService.profile(signal) : Promise.resolve(null)), [enabled]);
}

/** The chart as a tree; with `includeInactive` deactivated groups and accounts are shown too. */
export function useChartTree(includeInactive: boolean, enabled: boolean) {
  return useAsyncData((signal) => (enabled ? chartService.tree(includeInactive, signal) : Promise.resolve(null)), [includeInactive, enabled]);
}

/** Fresh details (with row version) of the selected group or account; nothing for a type node. */
export function useChartNode(node: ChartTreeNode | null) {
  const key = node?.key ?? null;
  return useAsyncData(async (signal): Promise<ChartNodeDetails | null> => {
    if (!node?.id || node.kind === 'Type') return null;
    return node.kind === 'Group'
      ? { kind: 'Group' as const, group: await chartService.group(node.id, signal) }
      : { kind: 'Account' as const, account: await chartService.account(node.id, signal) };
  }, [key]);
}
