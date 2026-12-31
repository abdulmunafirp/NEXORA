import type { ScreenHelp } from '../models/helpModels';

/** Help of Accounts → Tax codes (TaxConfiguration.md §1.2–§1.5). */
export const taxCodesHelp: ScreenHelp = {
  screen: 'Tax codes',
  summary: 'GST rates with their history, HSN / SAC codes and the states, and a test panel that shows how tax is worked out.',
  purpose: [
    'A tax code (for example GST3) holds a rate history: each rate version starts on a date, so an old invoice is always taxed at the rate of its own date.',
    'HSN codes (goods) and SAC codes (services) point to their default tax code. Sales and purchase lines choose an HSN / SAC code or a tax code.',
    'All GST on documents is worked out by one calculation; the test panel runs the same calculation without saving anything.',
  ],
  permissions: [
    { title: 'View (accounts.tax.view)', description: 'Open the tax codes, rate history, HSN / SAC codes, states and the test panel.' },
    { title: 'Configure (accounts.tax.configure)', description: 'Create and change codes, add future rates, apply the GST template and manage HSN / SAC codes.' },
  ],
  features: [
    { title: 'Rate history', description: 'Every version of a rate with its start date; the version in force today is marked.' },
    { title: 'Future rates only', description: 'A new rate must start after today. A rate already in force cannot be changed or removed; add a new version instead.' },
    { title: 'GST template', description: 'Copies the standard jewellery codes and HSN / SAC codes into the company. Codes that already exist are skipped, never changed.' },
    { title: 'States', description: 'The GST state codes and whether the intra-state tax is SGST or UTGST.' },
    { title: 'Test panel', description: 'Enter a seller unit, date, buyer state and lines to see CGST + SGST / UTGST or IGST, per line and in total.' },
  ],
  tasks: [
    { title: 'Start GST for a new company', steps: ['Click Apply GST template.', 'Ask your accountant to check every rate and HSN / SAC code against the current notifications.', 'Record the company GSTIN in Tax registrations.'] },
    { title: 'A rate changes from a future date', steps: ['Open the tax code.', 'Click Add rate, enter the new start date and rate, Save.', 'Documents dated before the start keep the old rate.'] },
    { title: 'Add an HSN code', steps: ['Open the HSN / SAC tab, click New code.', 'Enter the 4–8 digit code, choose HSN or SAC and the default tax code, Save.'] },
    { title: 'Check a calculation', steps: ['Open the Test panel tab.', 'Choose the seller unit, the document date and the buyer state (leave it empty for a walk-in customer).', 'Add lines with amounts and click Calculate.'] },
  ],
  workflows: [
    { title: 'GST set-up', description: 'Apply the template here → check the rates with the accountant → record GSTINs in Tax registrations → sales and purchase documents resolve tax automatically.' },
  ],
  insights: [
    { title: 'Intra-state or inter-state', description: 'Buyer in the seller’s state (or no buyer state): CGST + SGST / UTGST at half the rate each. Another state or overseas: IGST at the full rate.' },
    { title: 'Rounding', description: 'Tax is rounded to paise per document or per line, as the setting tax.rounding.level says.' },
  ],
  tips: [
    'Rates are data, never part of the program: change them here when the law changes.',
    'A tax code used by an active HSN / SAC code cannot be deactivated or change between goods and services.',
    'Exempt, nil-rated and non-GST codes always have rate 0.',
  ],
  related: [
    { path: '/accounts/tax-registrations', label: 'Tax registrations' },
    { path: '/administration/settings', label: 'Settings' },
  ],
};

/** Help of Accounts → Tax registrations (TaxConfiguration.md §1.1). */
export const taxRegistrationsHelp: ScreenHelp = {
  screen: 'Tax registrations',
  summary: 'The GSTINs of the company and its branches, each with the period it is in force.',
  purpose: [
    'A registration links a GSTIN to the company or to a branch. A branch without its own registration uses the nearest registration above it.',
    'The state of the registration decides whether a sale is intra-state (CGST + SGST / UTGST) or inter-state (IGST).',
  ],
  permissions: [
    { title: 'View (accounts.tax.view)', description: 'Open the list with masked GSTINs.' },
    { title: 'Configure (accounts.tax.configure)', description: 'Create, edit, close and deactivate registrations and see the full GSTIN (recorded in the audit log).' },
  ],
  features: [
    { title: 'Masked GSTIN', description: 'Shown as ••••1Z5; configurers can show the full GSTIN.' },
    { title: 'Validity period', description: 'From and optional to date. Two active registrations of the same unit cannot overlap.' },
    { title: 'Regular or composition', description: 'A composition dealer charges no GST on sales; the test panel shows no tax for it.' },
  ],
  tasks: [
    { title: 'Record the company GSTIN', steps: ['Click New registration.', 'Choose the company, enter the GSTIN, type, legal name and the from date, Save.'] },
    { title: 'Close a registration', steps: ['Open it, enter the to date, Save. A new registration of the unit may start the next day.'] },
  ],
  workflows: [
    { title: 'Branch registration', description: 'Create the branch in Organizations → record its GSTIN here → its sales use the branch state.' },
  ],
  insights: [
    { title: 'State from the GSTIN', description: 'The first two digits of the GSTIN are the state code; the state must be active in the States list.' },
  ],
  tips: [
    'The GSTIN and the unit cannot be changed after saving; deactivate the registration and create a new one instead.',
    'The GSTIN is checked with its check character, so a typing error is caught before saving.',
  ],
  related: [
    { path: '/accounts/tax-codes', label: 'Tax codes' },
    { path: '/administration/organizations', label: 'Organizations' },
  ],
};
