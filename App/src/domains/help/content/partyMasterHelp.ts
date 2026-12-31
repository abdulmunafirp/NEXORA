import type { HelpItem, ScreenHelp } from '../models/helpModels';

/** Help of Masters → Customers, Masters → Suppliers and karigars and Administration → Party migration (PartyMaster.md §1.10). */

const formFeatures: readonly HelpItem[] = [
  { title: 'Details', description: 'Code (generated as C-00001 / S-00001 when the company numbers parties automatically, or typed), name, display name printed on documents, type, category, email, mobile, notes and an optional branch restriction.' },
  { title: 'Tax', description: 'Registration type, GSTIN, PAN, state (place of supply) and other tax id. Typing a valid GSTIN fills the state (first two digits) and the PAN (characters 3–12). Registered and composition parties need a GSTIN and a BILLING address.' },
  { title: 'Masked tax ids', description: 'Lists, exports and the form show GSTIN, PAN and other tax id as ••••1234. "Show full tax details to edit" loads them into the form (recorded in the audit log); a party that holds tax ids can only be saved after that, because saving replaces them.' },
  { title: 'Addresses & contacts', description: 'One address per type (billing, shipping, registered) and up to 10 contact persons, one of them primary.' },
  { title: 'Terms & accounts', description: 'Credit days and limit (empty = unlimited), default payment mode, early-payment discount (% within days), and the receivable / payable control accounts with one default per kind.' },
  { title: 'KYC', description: 'Identity documents with masked numbers; Aadhaar keeps the last 4 digits only. A new record replaces the current one of its type (kept as history); records can be verified and their numbers shown (audited).' },
  { title: 'Ledger, open items, allocations', description: 'With accounts.party.view: the party ledger, open invoices / advances and allocations from the Accounting Engine, as before.' },
];

const formPermissions: readonly HelpItem[] = [
  { title: 'Show tax ids (parties.taxid.reveal)', description: 'Show the full GSTIN, PAN and other tax id; needed to change them.' },
  { title: 'KYC (parties.kyc.view, .edit)', description: 'See KYC records; add, verify and show KYC numbers.' },
  { title: 'Ledger (accounts.party.view)', description: 'Ledger, open items and allocations tabs; allocating needs accounts.allocation.manage.' },
];

const commonTips: readonly string[] = [
  'A party that is both customer and supplier appears on both screens; creating or editing it needs the permissions of both.',
  'The code cannot change once the party is used on a journal or document.',
  'Until the party migration of the company completes, the screen is read-only and customers and suppliers are still maintained in Phase 2B.',
];

export const customersHelp: ScreenHelp = {
  screen: 'Customers',
  summary: 'Keep the company’s customers with their tax details, addresses, terms, control accounts and KYC.',
  purpose: [
    'Customers are the parties the company sells to. Sales documents, receipts and the receivable open items refer to them.',
    'The list shows customers and parties that are both customer and supplier.',
  ],
  permissions: [
    { title: 'View (parties.customer.view)', description: 'Open the list and the customer drawer.' },
    { title: 'Create / edit (parties.customer.create, .edit)', description: 'Add customers, create walk-in customers and change customers.' },
    { title: 'Deactivate (parties.customer.deactivate)', description: 'Deactivate and reactivate customers.' },
    { title: 'Export (parties.customer.export)', description: 'Export the list (tax ids always masked).' },
    ...formPermissions,
  ],
  features: [
    ...formFeatures,
    { title: 'Walk-in customer', description: '"Create walk-in customer" adds the default customer of counter sales for the company (WALKIN) or a branch (WALKIN-branch): a consumer without credit, KYC or GSTIN that cannot be deactivated.' },
  ],
  tasks: [
    { title: 'Add a customer', steps: ['Click New customer, enter the name (and the code when the company types codes by hand).', 'On Tax choose the registration type and type the GSTIN; state and PAN are filled in.', 'Add the billing address, then on Terms & accounts choose the receivable control account and the credit days.', 'Click Create.'] },
    { title: 'Change a GSTIN', steps: ['Open the customer → Tax → Show full tax details to edit.', 'Change the GSTIN and click Save.'] },
  ],
  workflows: [
    { title: 'Customer to receipt', description: 'Create the customer → invoices and receipts post to its receivable account → the open items and the ledger tabs show what is still due.' },
  ],
  insights: [
    { title: 'KYC status', description: 'The KYC tab shows whether a verified identity document is on file, which invoices above the KYC threshold require.' },
  ],
  tips: commonTips,
  related: [
    { path: '/masters/suppliers', label: 'Suppliers and karigars' },
    { path: '/reports/customer-statement', label: 'Customer statement' },
    { path: '/reports/receivable-ageing', label: 'Receivable ageing' },
  ],
};

export const suppliersHelp: ScreenHelp = {
  screen: 'Suppliers and karigars',
  summary: 'Keep the company’s suppliers, bullion dealers, service providers and karigars.',
  purpose: [
    'Suppliers are the parties the company buys from. Each supplier has a supplier type; job workers are the karigars offered on orders, bills and payments.',
    'The list shows suppliers and parties that are both customer and supplier.',
  ],
  permissions: [
    { title: 'View (parties.supplier.view)', description: 'Open the list and the supplier drawer.' },
    { title: 'Create / edit (parties.supplier.create, .edit)', description: 'Add and change suppliers and karigars.' },
    { title: 'Deactivate (parties.supplier.deactivate)', description: 'Deactivate and reactivate suppliers.' },
    { title: 'Export (parties.supplier.export)', description: 'Export the list (tax ids always masked).' },
    ...formPermissions,
  ],
  features: [
    { title: 'Supplier type', description: 'Trade, Bullion dealer, Job worker (karigar) or Service. Filter the list by it in the column header, or click Karigars to see job workers only.' },
    ...formFeatures,
  ],
  tasks: [
    { title: 'Add a karigar', steps: ['Click New supplier, enter the name and choose supplier type Job worker.', 'Fill in the tax details and the address.', 'On Terms & accounts choose the payable control account and click Create.'] },
    { title: 'Find all karigars', steps: ['Click Karigars above the list; All suppliers shows everyone again.'] },
  ],
  workflows: [
    { title: 'Supplier to payment', description: 'Create the supplier → bills and payments post to its payable account → the open items and the ledger tabs show what the company still owes.' },
  ],
  insights: [
    { title: 'Supplier balance', description: 'The Open items tab shows the unpaid bills and advances of the supplier.' },
  ],
  tips: commonTips,
  related: [
    { path: '/masters/customers', label: 'Customers' },
    { path: '/reports/supplier-statement', label: 'Supplier statement' },
    { path: '/reports/payable-ageing', label: 'Payable ageing' },
  ],
};

export const partyMigrationHelp: ScreenHelp = {
  screen: 'Party migration',
  summary: 'Move each company’s Phase 2B customers and suppliers from the Accounting Engine to the Party service.',
  purpose: [
    'Customers and suppliers are now kept by the Party service. The import copies every 2B party with the same id, so journals, open items, allocations and reports stay valid.',
    'Until a company is Migrated, its parties are still maintained in Phase 2B and the Masters screens are read-only for it.',
  ],
  permissions: [{ title: 'Run (parties.migration.run)', description: 'See the migration state and run the import.' }],
  features: [
    { title: 'State', description: 'Pending (not run), Running, Migrated (checksum matched, the Engine switched), Failed (counts or checksum differ; the 2B screens stay active).' },
    { title: 'Counts and checksum', description: 'Parties imported against parties in the Engine export, and whether ids, codes and control accounts match.' },
    { title: 'Differences', description: 'A failed company expands to show what differed.' },
  ],
  tasks: [
    { title: 'Migrate every company', steps: ['Click Run migration and confirm.', 'Check that every company shows Migrated with a matching checksum.'] },
    { title: 'Rerun one company', steps: ['Click the run icon in its row; the import is idempotent, so rerunning changes nothing that is already equal.'] },
  ],
  workflows: [
    { title: 'Switch-over', description: 'Import → counts and checksum compared → company Migrated → the Engine stops accepting 2B party changes and keeps its parties as a copy for journals and open items.' },
  ],
  insights: [{ title: 'Attempts', description: 'How often the company was run; the started and completed times show the last run.' }],
  tips: ['New companies created after the switch are Migrated from the start.', 'The import also runs when the Party service starts.'],
  related: [
    { path: '/masters/customers', label: 'Customers' },
    { path: '/masters/suppliers', label: 'Suppliers and karigars' },
  ],
};
