import type { PagedResult } from '@/shared/api/apiTypes';
import { requestData } from '@/shared/api/httpClient';
import { toCriteriaParams, toListParams, type ExportResult, type TableQuery } from '@/shared/components/data-table';
import type {
  AccountGroup,
  AccountingContext,
  AccountingStandardCode,
  AccountRequest,
  AccountType,
  ChartProfile,
  ChartTemplate,
  ChartTree,
  GroupRequest,
  LedgerAccount,
  StatementClassification,
} from '../models/chartModels';

const CHART = '/api/v1/accounts/chart';
const withSignal = (signal?: AbortSignal) => (signal ? { signal } : {});
const id = (value: string) => encodeURIComponent(value);

/** Chart of Accounts API of the Accounting Configuration service (through the gateway). */
export const chartService = {
  context: (signal?: AbortSignal) => requestData<AccountingContext>(`${CHART}/context`, withSignal(signal)),
  types: (signal?: AbortSignal) => requestData<AccountType[]>(`${CHART}/types`, withSignal(signal)),
  classifications: (signal?: AbortSignal) => requestData<StatementClassification[]>(`${CHART}/classifications`, withSignal(signal)),
  tree: (includeInactive: boolean, signal?: AbortSignal) => requestData<ChartTree>(`${CHART}/tree?includeInactive=${includeInactive}`, withSignal(signal)),
  groups: (signal?: AbortSignal) => requestData<AccountGroup[]>(`${CHART}/groups?includeInactive=true`, withSignal(signal)),
  group: (groupId: string, signal?: AbortSignal) => requestData<AccountGroup>(`${CHART}/groups/${id(groupId)}`, withSignal(signal)),
  createGroup: (request: GroupRequest) => requestData<AccountGroup>(`${CHART}/groups`, { method: 'POST', body: request }),
  updateGroup: (groupId: string, request: GroupRequest, rowVersion: number) =>
    requestData<AccountGroup>(`${CHART}/groups/${id(groupId)}`, { method: 'PUT', body: { code: request.code, name: request.name, sortOrder: request.sortOrder, rowVersion } }),
  setGroupStatus: (groupId: string, action: 'deactivate' | 'reactivate', rowVersion: number) =>
    requestData<AccountGroup>(`${CHART}/groups/${id(groupId)}/${action}`, { method: 'POST', body: { rowVersion } }),

  /** One page of ledger accounts: table search (code, name), filters (accountTypeCode, active, …) and sort. */
  accounts: (query: TableQuery, signal?: AbortSignal) => requestData<PagedResult<LedgerAccount>>(`${CHART}/accounts?${toListParams(query)}`, withSignal(signal)),
  /** Every account matching the same criteria (needs `accounts.coa.export`; audited by the server). */
  exportAccounts: (query: TableQuery) => requestData<ExportResult<LedgerAccount>>(`${CHART}/accounts/export?${toCriteriaParams(query)}`),
  account: (accountId: string, signal?: AbortSignal) => requestData<LedgerAccount>(`${CHART}/accounts/${id(accountId)}`, withSignal(signal)),
  createAccount: (request: AccountRequest) => requestData<LedgerAccount>(`${CHART}/accounts`, { method: 'POST', body: request }),
  updateAccount: (accountId: string, request: AccountRequest, rowVersion: number) =>
    requestData<LedgerAccount>(`${CHART}/accounts/${id(accountId)}`, { method: 'PUT', body: { account: request, rowVersion } }),
  setAccountStatus: (accountId: string, action: 'deactivate' | 'reactivate', rowVersion: number) =>
    requestData<LedgerAccount>(`${CHART}/accounts/${id(accountId)}/${action}`, { method: 'POST', body: { rowVersion } }),

  templates: (signal?: AbortSignal) => requestData<ChartTemplate[]>(`${CHART}/templates`, withSignal(signal)),
  applyTemplate: (templateCode: string) =>
    requestData<{ templateCode: string; version: number; groupCount: number; accountCount: number; accountingStandard: AccountingStandardCode }>(
      `${CHART}/apply-template`, { method: 'POST', body: { templateCode } }),

  /** The company's accounting standard, the default standard and the standards on offer. */
  profile: (signal?: AbortSignal) => requestData<ChartProfile>(`${CHART}/profile`, withSignal(signal)),
  /** Empty chart: record the standard and start without a template (`accounts.coa.create`). */
  startManual: (accountingStandard: AccountingStandardCode) => requestData<ChartProfile>(`${CHART}/start-manual`, { method: 'POST', body: { accountingStandard } }),
  /** Record the standard once for a chart built before standards were recorded (`accounts.coa.edit`). */
  declareStandard: (accountingStandard: AccountingStandardCode) => requestData<ChartProfile>(`${CHART}/profile`, { method: 'PUT', body: { accountingStandard } }),
};
