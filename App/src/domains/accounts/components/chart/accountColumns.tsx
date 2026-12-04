import { Tag } from 'antd';
import { activeColumn, type DataColumn } from '@/shared/components/data-table';
import { ACCOUNT_TYPE_COLORS, CONTROL_KINDS, type AccountTypeCode, type LedgerAccount } from '../../models/chartModels';

const TYPE_OPTIONS: readonly { label: string; value: AccountTypeCode }[] = [
  { label: 'Asset', value: 'ASSET' },
  { label: 'Liability', value: 'LIABILITY' },
  { label: 'Equity', value: 'EQUITY' },
  { label: 'Income', value: 'INCOME' },
  { label: 'Expense', value: 'EXPENSE' },
];

const typeLabel = (code: AccountTypeCode) => TYPE_OPTIONS.find((o) => o.value === code)?.label ?? code;

/**
 * Columns of the ledger account list (screen and export). Keys are the server's sort / filter names: `code`, `name`,
 * `accountTypeCode` and `active` sort; type, control kind, posting and status filter on the server.
 */
export const ACCOUNT_COLUMNS: readonly DataColumn<LedgerAccount>[] = [
  { key: 'code', title: 'Code', value: (a) => a.code, sortable: true, width: 130 },
  { key: 'name', title: 'Name', value: (a) => a.name, sortable: true },
  {
    key: 'accountTypeCode', title: 'Type', value: (a) => a.accountTypeCode, exportValue: (a) => typeLabel(a.accountTypeCode), sortable: true, width: 130,
    render: (a) => <Tag color={ACCOUNT_TYPE_COLORS[a.accountTypeCode]}>{typeLabel(a.accountTypeCode)}</Tag>, filterOptions: TYPE_OPTIONS,
  },
  { key: 'group', title: 'Group', value: (a) => `${a.groupCode} ${a.groupName}`, responsive: ['md'] },
  { key: 'normalBalance', title: 'Normal balance', value: (a) => (a.isContra ? `${a.normalBalance} (contra)` : a.normalBalance), width: 150, responsive: ['lg'] },
  {
    key: 'controlKind', title: 'Control', value: (a) => a.controlKind ?? '', width: 120, responsive: ['lg'],
    filterOptions: CONTROL_KINDS.map((k) => ({ label: k, value: k })),
  },
  {
    key: 'isPostingAllowed', title: 'Posting', value: (a) => a.isPostingAllowed, width: 110, responsive: ['md'],
    filterOptions: [{ label: 'Allowed', value: 'true' }, { label: 'Not allowed', value: 'false' }],
  },
  activeColumn<LedgerAccount>(),
];
