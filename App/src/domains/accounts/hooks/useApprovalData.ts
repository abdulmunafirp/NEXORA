import { useAuth } from '@/domains/authentication/hooks/authContext';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { applyQueryToExport, describeCriteria, useClientTable, useTableExport, useTableQuery, type DataColumn, type TableQuery } from '@/shared/components/data-table';
import { useAsyncData } from '@/shared/hooks/useAsyncData';
import { RULE_COLUMNS } from '../components/rules/ruleColumns';
import { AccountsPermissions } from '../models/accountsPermissions';
import { transactionTypeOf, type ApprovalInstance } from '../models/approvalModels';
import { approvalService } from '../services/approvalService';
import { journalService } from '../services/journalService';

/** My approvals: pending items the caller may decide, or the approvals they decided; the table query runs in the browser. */
export function useApprovalList(tab: 'pending' | 'decided') {
  const list = useAsyncData((signal) => (tab === 'pending' ? approvalService.mine(signal) : approvalService.history(signal)), [tab]);
  const { query, setQuery, reset } = useTableQuery();
  return { list, query, setQuery, reset, items: list.state.data?.items };
}

/** Client paging of approval rows with the given columns. */
export function useApprovalPage(items: readonly ApprovalInstance[] | undefined, columns: readonly DataColumn<ApprovalInstance>[], query: TableQuery) {
  return useClientTable(items, columns, query).page;
}

/** The approval trail of a journal or voucher under its transaction type (only with `workflow.approval.view`; empty otherwise). */
export function useJournalApprovalTrail(journalId: string | null, journalType: string) {
  const allowed = usePermissions().has(AccountsPermissions.approvalView);
  const transactionType = transactionTypeOf(journalType);
  return useAsyncData(
    (signal) => (allowed && journalId ? approvalService.trail(transactionType, journalId, signal) : Promise.resolve([])),
    [allowed, journalId, transactionType],
  );
}

/** Approval rules (whole list), the table query in the browser and the CSV / PDF export (`workflow.rules`, view right). */
export function useApprovalRulesTable() {
  const list = useAsyncData((signal) => approvalService.rules(signal), []);
  const { query, setQuery, reset } = useTableQuery();
  const { page, matching } = useClientTable(list.state.data, RULE_COLUMNS, query);
  const exporter = useTableExport({
    title: 'Approval rules',
    fileName: 'workflow.rules',
    columns: RULE_COLUMNS,
    fetchRows: async () => applyQueryToExport({ rows: matching, totalCount: matching.length, truncated: false, maxRows: matching.length }, RULE_COLUMNS, query),
    criteria: describeCriteria(query, RULE_COLUMNS),
    generatedBy: useAuth().session?.claims.displayName ?? '',
    enabled: usePermissions().has(AccountsPermissions.ruleView),
  });
  return { list, page, query, setQuery, reset, exporter };
}

/** Roles for the level editor and branches for the rule's branch (branches need `accounts.journal.view`; empty without it). */
export function useRuleFormData() {
  const canSeeBranches = usePermissions().has(AccountsPermissions.journalView);
  return useAsyncData(async (signal) => {
    const [roles, branches] = await Promise.all([approvalService.roles(signal), canSeeBranches ? journalService.formBranches(signal) : Promise.resolve([])]);
    return { roles, branches };
  }, [canSeeBranches]);
}
