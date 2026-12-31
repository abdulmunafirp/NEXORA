import type { ScreenHelp } from '../models/helpModels';
import { REPORT_EXPORT_TASK, REPORT_VIEWER_FEATURES } from './reportViewerHelp';

const OPERATIONAL_DATA = {
  title: 'Operational data',
  description: 'These reports read copies of the stock movements, board rates and karigar metal entries kept by the Reporting service. They are loaded the first time an '
    + 'operational report is opened (the screen waits and retries meanwhile) and then kept current as movements are posted and rates approved. Reporting data status '
    + 'shows the state and lets a user with the rebuild permission rebuild them.',
};

const COST = {
  title: 'Cost and value',
  description: 'Values are shown only to users who hold inventory.cost.view; for others the value columns are hidden and the report says so. Pieces are valued at their '
    + 'cost; average-cost lots at the pool\'s average rate per gram of fine metal.',
};

const TIPS = [
  'Weights are in grams with three decimals; amounts in the company\'s base currency.',
  'Stock is counted at the location that holds it, and a location belongs to one branch.',
];

const RELATED = [{ path: '/reports/stock-summary', label: 'Stock summary' }, { path: '/reports/stock-ledger', label: 'Stock ledger' },
  { path: '/reports/karigar-metal', label: 'Karigar metal balances' }, { path: '/reports/board-rate-history', label: 'Board-rate history' },
  { path: '/reports/projections', label: 'Reporting data status' }];

const stockPermissions = (screens: string) => [
  { title: 'View (reports.stock.view)', description: `Open the ${screens}.` },
  { title: 'Export (reports.stock.export)', description: 'Download the report as CSV.' },
  { title: 'Print (reports.stock.print)', description: 'Download the report as PDF or print it.' },
];

const STOCK_SCREENS = 'Stock summary, Stock ledger and Board-rate history';

/** Help of Reports → Stock summary (OperationalReports.md §2.5). */
export const stockSummaryHelp: ScreenHelp = {
  screen: 'Stock summary',
  summary: 'On-hand pieces, gross, net and fine weight and value as of a date, by branch, location, main category, subcategory and purity.',
  purpose: ['Shows what stock is held where at any date, built from the posted stock movements so that it can be checked against a physical count.'],
  permissions: stockPermissions(STOCK_SCREENS),
  features: [
    OPERATIONAL_DATA,
    COST,
    { title: 'Grouping', description: 'Group by any of branch, location, main category, subcategory and purity, in the order chosen; sub-totals follow the first grouping. Choose main category first for the stock of Gold, Diamond and the others.' },
    { title: 'Zero rows', description: 'Groups that net to nothing are left out unless Include zero is switched on.' },
    ...REPORT_VIEWER_FEATURES,
  ],
  tasks: [{ title: 'Stock of a branch at month end', steps: ['Choose the as-of date.', 'Pick the branch.', 'Click Run.'] }, REPORT_EXPORT_TASK],
  workflows: [{ title: 'Summary to ledger', description: 'Stock summary → Stock ledger: the ledger of a location, category and purity ends at the summary\'s figures for the same date.' }],
  insights: [{ title: 'Lots', description: 'A lot has no stone weight, so its net weight equals its gross weight.' }],
  tips: TIPS,
  related: RELATED,
};

/** Help of Reports → Stock ledger (OperationalReports.md §2.6). */
export const stockLedgerHelp: ScreenHelp = {
  screen: 'Stock ledger',
  summary: 'Every stock movement of a date range with opening balance, receipts, issues, running balance and closing balance.',
  purpose: ['Explains how the stock of a location, category, purity, tag or lot came to be what it is.'],
  permissions: stockPermissions(STOCK_SCREENS),
  features: [
    OPERATIONAL_DATA,
    COST,
    { title: 'Filters', description: 'Locations, main categories, subcategories, purities and branches, or one tag number or one lot number (not both).' },
    { title: 'Balances', description: 'The opening balance is the stock before the first date; the running balance follows each movement; the closing balance is the stock at the last date.' },
    ...REPORT_VIEWER_FEATURES,
  ],
  tasks: [{ title: 'Trace a piece', steps: ['Choose the dates.', 'Enter the tag number.', 'Click Run.'] }, REPORT_EXPORT_TASK],
  workflows: [{ title: 'Transfers', description: 'A transfer between locations shows as an issue at one and a receipt at the other; for the company as a whole it nets to nothing.' }],
  insights: [{ title: 'Order of movements', description: 'Movements of a day are listed in the order they were posted.' }],
  tips: TIPS,
  related: RELATED,
};

/** Help of Reports → Karigar metal balances (OperationalReports.md §2.7). */
export const karigarMetalReportHelp: ScreenHelp = {
  screen: 'Karigar metal balances',
  summary: 'Fine metal held by each karigar per metal, metal owed to karigars, the value owed and the age of open issues.',
  purpose: ['Shows how much metal is out with each karigar and for how long, so that it can be followed up and settled.'],
  permissions: [{ title: 'View (reports.purchases.view)', description: 'Open the Purchase register and Karigar metal balances.' },
    { title: 'Export (reports.purchases.export)', description: 'Download the report as CSV.' },
    { title: 'Print (reports.purchases.print)', description: 'Download the report as PDF or print it.' }],
  features: [
    OPERATIONAL_DATA,
    { title: 'Balances', description: 'With karigar is the fine metal issued and not yet returned; owed to karigar is metal the company owes, counted branch by branch.' },
    { title: 'Ageing', description: 'Open issues are aged oldest first from their issue date into the buckets set in the ageing settings.' },
    { title: 'Entries', description: 'Click a karigar to see every issue and receipt with opening, running and closing balance per metal.' },
    ...REPORT_VIEWER_FEATURES,
  ],
  tasks: [{ title: 'Find old metal with karigars', steps: ['Keep the as-of date of today.', 'Click Run.', 'Sort by oldest open days.'] }, REPORT_EXPORT_TASK],
  workflows: [{ title: 'Issue to receipt', description: 'Metal issued against a job order raises the karigar\'s balance; finished goods and metal returned reduce it.' }],
  insights: [{ title: 'Branches', description: 'A karigar may hold metal from one branch and be owed by another; the two are not netted.' }],
  tips: TIPS,
  related: RELATED,
};

/** Help of Reports → Board-rate history (OperationalReports.md §2.8). */
export const boardRateHistoryHelp: ScreenHelp = {
  screen: 'Board-rate history',
  summary: 'The board rate per gram in force at the end of each day of a range, for each purity of a metal, with every approved rate change.',
  purpose: ['Shows how the rates of a metal moved, which rate applied on any day and who approved each change.'],
  permissions: stockPermissions(STOCK_SCREENS),
  features: [
    OPERATIONAL_DATA,
    { title: 'Chart and table', description: 'The chart shows up to three purities, the basis purity first; switch to the table to see every purity day by day.' },
    { title: 'Carried days', description: 'A day without a new rate carries the previous day\'s rate and is marked carried in the table.' },
    { title: 'Range', description: 'Up to one year at a time.' },
    ...REPORT_VIEWER_FEATURES,
  ],
  tasks: [{ title: 'Check the rate of a day', steps: ['Choose the metal and dates.', 'Click Run.', 'Switch to the table and find the day.'] }, REPORT_EXPORT_TASK],
  workflows: [{ title: 'Rate approval', description: 'A rate appears here once it has been approved in Inventory.' }],
  insights: [{ title: 'Several changes a day', description: 'The chart and table show the last rate of the day; the changes list shows each one.' }],
  tips: TIPS,
  related: RELATED,
};
