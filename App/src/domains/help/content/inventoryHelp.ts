import type { ScreenHelp } from '../models/helpModels';

const viewMasters = { title: 'View (inventory.master.view)', description: 'Open the inventory masters and export the lists.' };
const configureMasters = { title: 'Configure (inventory.master.configure)', description: 'Create, change, deactivate and reactivate records and apply the inventory template.' };

/** Help of Inventory → Board rates (BoardRates.md §1.1–§1.3). */
export const boardRatesHelp: ScreenHelp = {
  screen: 'Board rates',
  summary: 'The day’s gold and silver rates per gram, entered once and used by every sale and purchase.',
  purpose: [
    'Each morning the basis rate of each metal (for example gold 24K) is entered. The other purities marked "derived" follow it automatically: rate × purity ÷ basis purity, rounded to the step in the setting inventory.rate.rounding.',
    'A rate is in force from its time until the next entry of the same day. A day without an entry has no rate: yesterday’s rate is never carried forward.',
    'Sales and purchases always take their rate from here and lock it on the document, so a later entry never changes a saved bill.',
  ],
  permissions: [
    { title: 'View (inventory.rate.view)', description: 'See today’s rates, the history, the chart and the preview.' },
    { title: 'Enter (inventory.rate.configure)', description: 'Enter new rates.' },
    { title: 'Approve (inventory.rate.approve)', description: 'Used in Approval rules for the transaction type Board rate when rates need approval.' },
  ],
  features: [
    { title: 'Today', description: 'Every active purity with the rate in force now, its time and whether it was entered or derived. Missing rates are shown in red.' },
    { title: 'Enter rates', description: 'Type the basis rate and, if needed, an override for any purity. Preview shows exactly what will be stored, calculated by the server.' },
    { title: 'History', description: 'All entries by metal, purity and dates, with a chart of the basis rate and CSV / PDF export.' },
    { title: 'Approval', description: 'When the setting inventory.rate.approval-required is on, new rates wait for approval and are not used until approved.' },
  ],
  tasks: [
    { title: 'Enter the morning rate', steps: ['Click Enter rates and choose the metal.', 'Type the basis rate per gram (e.g. 24K).', 'Click Preview and check the derived purities.', 'Click Save rates.'] },
    { title: 'Correct a rate during the day', steps: ['Enter the rate again with the correct value.', 'The new entry is in force from its time; bills already saved keep their locked rate.'] },
    { title: 'Keep a hand-set rate for one purity', steps: ['In Enter rates, type a value for that purity as well.', 'It holds for the rest of the day even when the basis changes; the next day it is derived again.'] },
  ],
  workflows: [
    { title: 'Daily rate', description: 'Enter the basis → (approval if switched on) → rates in force → sales and purchases lock the rate of their time.' },
  ],
  insights: [
    { title: 'Rate trend', description: 'The History chart shows how the basis rate moved over the chosen period.' },
  ],
  tips: [
    'Rates are never changed or deleted: a correction is a new entry.',
    'The time zone of the company (setting general.time-zone) decides which day an entry belongs to.',
  ],
  related: [
    { path: '/inventory/metals', label: 'Metals and purities' },
    { path: '/accounts/approval-rules', label: 'Approval rules' },
    { path: '/administration/settings', label: 'Settings' },
  ],
};

/** Help of Inventory → Metals and purities (InventoryMasters.md §1.2). */
export const metalsHelp: ScreenHelp = {
  screen: 'Metals and purities',
  summary: 'The metals the company trades and their purities: which purity carries the daily rate and which follow it.',
  purpose: [
    'A metal (gold, silver) has purities such as 24K, 22K and 18K with their purity %. One active purity per metal is the rate basis: its rate is entered every day.',
    'A derived purity gets its rate from the basis; a manual purity is always entered by hand.',
  ],
  permissions: [viewMasters, configureMasters],
  features: [
    { title: 'Inventory template', description: 'Adds gold and silver with the usual purities and the standard item categories. Codes that already exist are kept unchanged.' },
    { title: 'Purities', description: 'Open a metal to see and edit its purities, the basis flag and the rate mode.' },
  ],
  tasks: [
    { title: 'Start inventory for a new company', steps: ['Click Apply inventory template.', 'Check the purities and the categories.', 'Enter the first board rates.'] },
    { title: 'Add a purity', steps: ['Open the metal, click New purity.', 'Enter the code, name and purity %, choose Derived or Manual, Save.'] },
    { title: 'Change the basis purity', steps: ['Open the purity that should become the basis.', 'Tick Rate basis and Save: the old basis loses the flag.'] },
  ],
  workflows: [
    { title: 'Rates', description: 'Purities set here appear in Board rates; derived purities follow the basis rate.' },
  ],
  insights: [],
  tips: [
    'The purity % of a purity already used by a board rate cannot change: create a new purity instead.',
    'The basis purity cannot be deactivated or set to Manual.',
  ],
  related: [
    { path: '/inventory/board-rates', label: 'Board rates' },
    { path: '/inventory/categories', label: 'Item categories' },
  ],
};

/** Help of Inventory → Item categories (InventoryMasters.md §1.3). */
export const categoriesHelp: ScreenHelp = {
  screen: 'Item categories',
  summary: 'What the company sells and buys, with pricing defaults and the HSN / SAC code.',
  purpose: [
    'Two levels: main categories (Gold, Diamond…) group the subcategories (Chains, Necklaces, Bangles…). Designs, stock, orders and bills use the subcategory.',
    'A category (ring, chain, bullion, old gold, stone, job work…) gives every item its kind, default metal and purity, making charge, wastage, hallmark charge and HSN / SAC code.',
    'Tax is never worked out here: the HSN / SAC code and the optional tax code are handed to Accounting Configuration, which calculates GST.',
  ],
  permissions: [viewMasters, configureMasters],
  features: [
    { title: 'Main categories', description: 'Only group: code, name and order. Pricing, metal and tax stay on each subcategory, so Gold chains and Diamond chains can differ.' },
    { title: 'Kinds', description: 'Jewellery and Metal need a metal and purity; Stone and Service have none. Service categories take a SAC code, the others an HSN code.' },
    { title: 'Making charge', description: 'Per gram, a % of the metal value, or a fixed amount per piece.' },
    { title: 'HSN / SAC', description: 'Chosen from the active codes in Accounts → Tax codes. It may be left empty until tax is set up; sales and purchases need it.' },
  ],
  tasks: [
    { title: 'Add a main category', steps: ['Open the tab Main categories and click New main category.', 'Enter the code and name, e.g. DIAMOND, and Save.'] },
    { title: 'Group a category', steps: ['Open the category on the tab Subcategories.', 'Choose its Main category and Save.'] },
    { title: 'Add a category', steps: ['Click New category and choose its main category.', 'Enter the code and name, choose the kind and, for jewellery or metal, the metal and purity.', 'Set the making charge, wastage and hallmark charge.', 'Choose the HSN / SAC code and Save.'] },
    { title: 'Add images to a category', steps: ['Open the category (for a new one click Add images: it is saved first).', 'Drop PNG or JPEG images on the Images area.', 'The newest image becomes the thumbnail in the list once its virus check is done.'] },
    { title: 'Set the HSN codes after the template', steps: ['Apply the GST template in Accounts → Tax codes first.', 'Open each category and choose its HSN / SAC code.'] },
  ],
  workflows: [
    { title: 'Tax set-up', description: 'Tax codes → HSN / SAC codes → categories. A tax code or HSN code used by an active category cannot be deactivated in Tax codes.' },
  ],
  insights: [],
  tips: [
    'Codes are unique in the company: use GOLD-CHAIN and DIA-CHAIN for the chains of two main categories.',
    'A main category with active subcategories cannot be deactivated.',
    'A category with active designs cannot be deactivated.',
    'HUID is required at sale for jewellery categories.',
  ],
  related: [
    { path: '/accounts/tax-codes', label: 'Tax codes' },
    { path: '/inventory/designs', label: 'Designs' },
  ],
};

/** Help of Inventory → Designs (InventoryMasters.md §1.4). */
export const designsHelp: ScreenHelp = {
  screen: 'Designs',
  summary: 'Catalogue designs with their category, expected net weight and optional price overrides.',
  purpose: ['A design belongs to an active jewellery category. Its making value and wastage override the category’s defaults; empty overrides use the defaults.'],
  permissions: [viewMasters, configureMasters],
  features: [
    { title: 'Automatic codes', description: 'Leave the code empty to number the design from the setting numbering.design.format (e.g. YOA-D-00001); the code is shown after saving.' },
    { title: 'Search', description: 'Search by code or name; export the list as CSV or PDF.' },
  ],
  tasks: [
    { title: 'Add a design', steps: ['Click New design.', 'Enter the name, choose the main category and then the subcategory.', 'Optionally enter the weight range and overrides, then Save.'] },
    { title: 'Add images to a design', steps: ['Open the design (for a new one click Add images: it is saved first).', 'Drop PNG or JPEG images on the Images area.', 'The newest image becomes the thumbnail in the list once its virus check is done.'] },
  ],
  workflows: [{ title: 'Orders and stock', description: 'Designs are chosen on orders and stock items from later sprints.' }],
  insights: [],
  tips: ['The weight range "from" must not exceed "to".', 'A making % override is at most 100.'],
  related: [{ path: '/inventory/categories', label: 'Item categories' }],
};

/** Help of Inventory → Warehouses and locations (InventoryMasters.md §1.5). */
export const locationsHelp: ScreenHelp = {
  screen: 'Warehouses and locations',
  summary: 'Where stock is kept: warehouses of the company and its branches, and the locations inside them.',
  purpose: [
    'A warehouse belongs to the company or one branch. Users limited to a branch see only that branch’s warehouses and locations.',
    'Locations are showrooms, counters, safes, melting and karigar (job worker) places. Every warehouse has a TRANSIT location for stock on its way.',
  ],
  permissions: [viewMasters, configureMasters],
  features: [
    { title: 'TRANSIT', description: 'Created with the warehouse and closed with it.' },
    { title: 'Karigar locations', description: 'Point to an active supplier of type Job worker (karigar) from Masters → Suppliers.' },
  ],
  tasks: [
    { title: 'Set up a branch', steps: ['Open Warehouses, click New warehouse.', 'Choose the branch, enter the code and name, Save.', 'Open Locations and add its showroom, safe and counters.'] },
    { title: 'Add a karigar location', steps: ['Click New location, choose the warehouse and the type Karigar.', 'Search the karigar by name or code, Save.'] },
  ],
  workflows: [{ title: 'Stock', description: 'Stock movements between locations come in a later sprint.' }],
  insights: [],
  tips: ['Deactivating a warehouse closes its TRANSIT location as well.', 'A karigar can have one location per warehouse.'],
  related: [{ path: '/masters/suppliers', label: 'Suppliers and karigars' }],
};
