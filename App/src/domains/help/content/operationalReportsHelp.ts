import type { ScreenHelp } from '../models/helpModels';
import { REPORT_EXPORT_TASK, REPORT_VIEWER_FEATURES } from './reportViewerHelp';

const OPERATIONAL_DATA = {
  title: 'Operational data',
  description: 'These reports read copies of the posted Sales and Purchasing documents kept by the Reporting service. They are loaded the first time an operational report is '
    + 'opened (the screen waits and retries meanwhile) and then kept current by the documents as they are posted. Reporting data status shows the state and lets a user '
    + 'with the rebuild permission rebuild them.',
};

const CATEGORY_TOTALS = {
  title: 'Main categories and subcategories',
  description: 'Filter by main categories (Gold, Diamond), by subcategories (Chains, Bangles) or by both; the main categories narrow the subcategories. Totals by category, below '
    + 'the report, sums the matching lines per main category and subcategory. An item category belongs to the main category it has now, also in reports of earlier dates.',
};

const TIPS = [
  'Amounts are in the company\'s base currency; weights in grams with three decimals.',
  'Returns, credit notes and debit notes are shown negative so that the totals are net.',
  'GSTIN, PAN and mobile numbers never reach these reports.',
];

const RELATED = [{ path: '/reports/sales-register', label: 'Sales register' }, { path: '/reports/purchase-register', label: 'Purchase register' },
  { path: '/reports/gst-summary', label: 'GST summary' }, { path: '/reports/order-book', label: 'Order book' }, { path: '/reports/projections', label: 'Reporting data status' }];

const permissions = (family: string, screens: string) => [
  { title: `View (reports.${family}.view)`, description: `Open the ${screens}.` },
  { title: `Export (reports.${family}.export)`, description: 'Download the report as CSV.' },
  { title: `Print (reports.${family}.print)`, description: 'Download the report as PDF or print it.' },
];

/** Help of Reports → Sales register (OperationalReports.md §2.1). */
export const salesRegisterHelp: ScreenHelp = {
  screen: 'Sales register',
  summary: 'Posted sales invoices and returns of a date range with weights, value components, tax heads and tenders.',
  purpose: ['Lists every posted counter and order invoice and every sales return so that sales can be reviewed document by document or line by line.'],
  permissions: permissions('sales', 'Sales register and Order book'),
  features: [
    OPERATIONAL_DATA,
    CATEGORY_TOTALS,
    { title: 'Documents or lines', description: 'Documents show one row per invoice or return with its tenders; lines show each piece or service line with its HSN, tax rate and rate per gram.' },
    { title: 'Filters', description: 'Document types, customer, main categories, subcategories and branches. With a category filter the document rows and the totals above them still show whole documents; Totals by category counts only the matching lines.' },
    { title: 'Totals', description: 'The count, weights, taxable value, tax and total cover the whole filtered range, not only the page shown.' },
    ...REPORT_VIEWER_FEATURES,
  ],
  tasks: [{ title: 'Review the sales of a day', steps: ['Choose the dates.', 'Optionally pick a customer or categories.', 'Click Run; switch to lines to see each piece.'] }, REPORT_EXPORT_TASK],
  workflows: [{ title: 'Sales to GST', description: 'Sales register → GST summary: the output tax of the summary equals the tax of the register for the same dates and branches.' }],
  insights: [{ title: 'Walk-in sales', description: 'A walk-in invoice has no customer state; the GST summary shows it under the branch\'s own state.' }],
  tips: TIPS,
  related: RELATED,
};

/** Help of Reports → Purchase register (OperationalReports.md §2.2). */
export const purchaseRegisterHelp: ScreenHelp = {
  screen: 'Purchase register',
  summary: 'Posted supplier bills and purchase returns of a date range with the supplier\'s bill number, weights and tax.',
  purpose: ['Lists the purchases of metal, jewellery, stones and services so that they can be checked against the suppliers\' bills.'],
  permissions: permissions('purchases', 'Purchase register'),
  features: [
    OPERATIONAL_DATA,
    CATEGORY_TOTALS,
    { title: 'Documents or lines', description: 'Documents show one row per bill or return; lines show the line kind (Metal, Jewellery, Stone, Service), category, weights and amount.' },
    { title: 'Filters', description: 'Document types, supplier, line kinds and branches.' },
    ...REPORT_VIEWER_FEATURES,
  ],
  tasks: [{ title: 'Check the bills of a month', steps: ['Choose the dates.', 'Optionally pick a supplier.', 'Click Run and compare the supplier bill numbers.'] }, REPORT_EXPORT_TASK],
  workflows: [{ title: 'Purchases to GST', description: 'Purchase register → GST summary: the input tax of the summary equals the tax of the register.' }],
  insights: [{ title: 'Returns', description: 'A purchase return names its bill and is shown negative.' }],
  tips: TIPS,
  related: RELATED,
};

/** Help of Reports → GST summary (OperationalReports.md §2.3). */
export const gstSummaryHelp: ScreenHelp = {
  screen: 'GST summary',
  summary: 'Output and input tax of a date range by rate, HSN and rate, or place of supply and rate, with the B2B / B2C and intra / inter-state split.',
  purpose: ['Summarises the tax of the posted sales and purchase documents to prepare the GST returns. It is information only: it applies no set-off rules.'],
  permissions: permissions('gst', 'GST summary'),
  features: [
    OPERATIONAL_DATA,
    { title: 'Sections', description: 'Output (sales less returns), input (purchases less returns), the credit and debit notes listed on their own, and the net per tax head.' },
    { title: 'Grouping', description: 'By rate, by HSN and rate, or by place of supply and rate.' },
    ...REPORT_VIEWER_FEATURES,
  ],
  tasks: [{ title: 'Prepare the monthly summary', steps: ['Choose the month.', 'Pick the grouping your return needs.', 'Click Run and export.'] }, REPORT_EXPORT_TASK],
  workflows: [{ title: 'Check against the registers', description: 'The output total equals the sales register\'s tax, the input total the purchase register\'s tax.' }],
  insights: [{ title: 'Own state', description: 'A row without a state name is the branch\'s own state (walk-in sales carry no state).' }],
  tips: TIPS,
  related: RELATED,
};

/** Help of Reports → Order book (OperationalReports.md §2.4). */
export const orderBookHelp: ScreenHelp = {
  screen: 'Order book',
  summary: 'Confirmed sales orders at a date with locked rates, advances held, karigar and job order, and days to the promised date.',
  purpose: ['Shows the open custom and repair orders so that production and delivery can be followed and late orders found.'],
  permissions: permissions('sales', 'Sales register and Order book'),
  features: [
    OPERATIONAL_DATA,
    CATEGORY_TOTALS,
    { title: 'Statuses', description: 'Open orders by default (confirmed, in production, ready, partly invoiced, cancellation pending); invoiced and cancelled orders can be chosen.' },
    { title: 'Overdue', description: 'An open order whose promised date is before the as-of date is overdue; the days are counted from the promised date.' },
    ...REPORT_VIEWER_FEATURES,
  ],
  tasks: [{ title: 'Find late orders', steps: ['Keep the as-of date of today.', 'Switch on Only overdue.', 'Click Run.'] }, REPORT_EXPORT_TASK],
  workflows: [{ title: 'Order to invoice', description: 'An order leaves the open book when it is fully invoiced or cancelled.' }],
  insights: [{ title: 'Locked rates', description: 'A rate-fixed order shows the locked rate per gram and weight of each purity.' }],
  tips: TIPS,
  related: RELATED,
};
