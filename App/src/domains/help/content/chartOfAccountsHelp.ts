import type { ScreenHelp } from '../models/helpModels';

/** Help of Accounts → Chart of accounts (ChartOfAccounts.md §1.7). */
export const chartOfAccountsHelp: ScreenHelp = {
  screen: 'Chart of accounts',
  summary: 'Set up and maintain the account groups and ledger accounts of the active company, organised under the five account types.',
  purpose: [
    'The Chart of Accounts is the list of every account the company can post to. Journals, the general ledger, the trial balance and later the financial statements all use it.',
    'Each company has its own chart. The five account types – Asset, Liability, Equity, Income and Expense – are fixed; below them you build groups (folders) and ledger accounts (the accounts that receive postings).',
    'Financial statements are built from each account’s statement classification and cash-flow category, not from its position in the tree, so you can organise groups the way your team works.',
  ],
  permissions: [
    { title: 'View (accounts.coa.view)', description: 'Open the screen, browse the tree and the list, see details.' },
    { title: 'Create (accounts.coa.create)', description: 'Add root groups, child groups and accounts.' },
    { title: 'Edit (accounts.coa.edit)', description: 'Change codes, names, classifications, flags and move accounts between groups of the same type.' },
    { title: 'Deactivate (accounts.coa.deactivate)', description: 'Deactivate and reactivate groups and accounts.' },
    { title: 'Export (accounts.coa.export)', description: 'Export the account list as CSV or PDF.' },
    { title: 'Apply template (accounts.coa.apply-template)', description: 'Create the whole standard chart at once while the company has none.' },
    { title: 'Accounting standard', description: 'Start from scratch with a standard needs accounts.coa.create; recording the standard of an older chart once needs accounts.coa.edit.' },
  ],
  features: [
    { title: 'Tree view', description: 'The five types on top (coloured tags), groups as folders and accounts as leaves. The filter box finds groups and accounts by code or name; "Show inactive" includes deactivated ones (greyed).' },
    { title: 'Details panel', description: 'Everything about the selected group or account – type, normal balance, classification, cash-flow category, control kind, posting flag, currency, status – with the actions you may take.' },
    { title: 'List view', description: 'All ledger accounts in a table with search, filters (type, control kind, posting, status), sorting, paging and CSV / PDF export.' },
    { title: 'Standard templates', description: 'An empty company can apply a standard chart and edit it afterwards: the IFRS-style chart, or the Ind AS chart grouped after Schedule III Division II (property, plant and equipment, financial assets, inventories, GST input and output – CGST / SGST / IGST – TDS, borrowings, MSME and other trade payables, revenue from operations and the profit and loss expense heads).' },
    { title: 'Accounting standard', description: 'Each company records the standard its chart follows (IFRS or Ind AS) when a template is applied or the chart is started from scratch. The empty-chart screen pre-selects the default from Settings (accounts.coa.default-standard); the tag next to the view switch shows the company’s standard. Changing the default never changes companies that already recorded theirs.' },
    { title: 'Contra accounts', description: 'An account whose normal balance is the opposite of its type, such as accumulated depreciation under assets (credit balance).' },
    { title: 'Control accounts', description: 'Cash, bank, receivable and payable accounts are marked as control accounts. Manual journals to them show a warning until the sub-ledgers arrive.' },
  ],
  tasks: [
    { title: 'Start a new company’s chart', steps: ['Open the screen with the company active (switch company in the header if needed).', 'Check the Accounting standard (IFRS or Ind AS; pre-selected from Settings) and change it if this company follows another one.', 'Click Apply standard template – the list shows the templates of that standard (switch on "Show all templates" for the others) – check the template and its size, and Apply. Or click Start from scratch to record the standard and add your first root group.', 'Review the groups and accounts; rename, add or deactivate what you do not need.'] },
    { title: 'Record the standard of an older chart', steps: ['Charts set up before standards were recorded show "Accounting standard: not recorded".', 'Click Set (needs accounts.coa.edit), choose the standard and Record. This is possible once and changes no group or account.'] },
    { title: 'Add a root group', steps: ['Select one of the five types in the tree.', 'Click Add root group, enter a code (letters, digits, ".", "-", "_"; kept as typed, unique ignoring letter case) and a name.', 'Save. Every group and account below it has this type.'] },
    { title: 'Add a ledger account', steps: ['Select the group the account belongs to and click Add account.', 'Enter code and name; choose the statement classification (only those of the type are offered).', 'Set the contra switch, cash-flow category and control kind if needed; keep "Posting allowed" on for accounts that receive postings; Save.'] },
    { title: 'Move an account', steps: ['Select the account and click Edit.', 'Choose another group – only active groups of the same type are offered – and Save.'] },
    { title: 'Deactivate a group', steps: ['Deactivate the active accounts and groups below it first.', 'Select the group and click Deactivate. To bring an account back, reactivate its group first.'] },
  ],
  workflows: [
    { title: 'Company set-up', description: 'Create the company in Organisations (with its base currency) → apply or build the chart here → create the financial year in Years and periods → journals can be entered.' },
    { title: 'Journal entry', description: 'Journals use active accounts that allow posting; inactive or non-posting accounts are refused when a journal is submitted.' },
    { title: 'Financial statements (later)', description: 'Statement classification and cash-flow category decide where each account appears in the balance sheet, profit and loss and cash-flow statement.' },
  ],
  insights: [
    { title: 'Structure at a glance', description: 'The card title counts groups and accounts; type tags make it easy to see where each account reports.' },
    { title: 'Change history', description: 'Every create, edit, deactivation and template application is recorded with previous and new values in the Audit log (category MasterData).' },
  ],
  tips: [
    'Accounts are never deleted – deactivate them, so history and reports stay complete.',
    'An account’s code cannot change after its first posting; choose codes carefully before entering journals.',
    'Group codes and account codes share one list per company: the same code cannot be both a group and an account.',
    'Groups can be nested up to the depth set in Settings (accounts.coa.max-depth, default 6).',
    'Accounts use the company’s base currency.',
  ],
  related: [
    { path: '/accounts/periods', label: 'Years and periods' },
    { path: '/administration/organizations', label: 'Organisations' },
    { path: '/administration/settings', label: 'Settings' },
    { path: '/administration/audit-log', label: 'Audit log' },
  ],
};
