import { useState } from 'react';
import type { ChartEditor } from '../components/chart/chartEditor';
import type { ChartTreeNode, LedgerAccount } from '../models/chartModels';
import { useChartProfile, useChartReference, useChartTree } from './useChartData';

export type ChartView = 'tree' | 'list';

/**
 * State of the Chart of accounts screen: view (tree or list), inactive switch, selected node, the drawer being edited,
 * and the reloads after a change (tree, the group list the account form offers, and – through `listVersion` – the
 * details panel and the list view, which remount).
 */
export function useChartWorkspace(enabled: boolean) {
  const [view, setView] = useState<ChartView>('tree');
  const [includeInactive, setIncludeInactive] = useState(false);
  const [selected, setSelected] = useState<ChartTreeNode | null>(null);
  const [editor, setEditor] = useState<ChartEditor | null>(null);
  const [listVersion, setListVersion] = useState(0);
  const reference = useChartReference();
  const tree = useChartTree(includeInactive, enabled);
  const profile = useChartProfile(enabled);
  const changed = () => { void tree.reload(); void reference.reload(); void profile.reload(); setListVersion((v) => v + 1); };
  const saved = () => {
    setEditor(null);
    changed();
  };
  const openAccount = (account: LedgerAccount) => setEditor({ kind: 'account', account, groupId: account.groupId, typeCode: account.accountTypeCode });
  return { view, setView, includeInactive, setIncludeInactive, selected, setSelected, editor, setEditor, reference, tree, profile, changed, saved, openAccount, listVersion };
}
