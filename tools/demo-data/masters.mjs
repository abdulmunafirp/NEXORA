// NEXORA demo data - company, users, accounting set-up, parties and inventory masters. All names and numbers are invented.
// Author: admin@nexroa.com - Copyright (c) 2026 NEXORA
import { api, each, firstPassword, gstin, signIn, state, step, today, waitFor } from './lib.mjs';

export const FY_START = (() => { const [y, m] = today().split('-').map(Number); return `${m >= 4 ? y : y - 1}-04-01`; })();
const COMPANY = { code: 'NXJ', name: 'NEXORA Jewellers (Demo)' };
export const BRANCHES = [{ key: 'KOC', name: 'Kochi Showroom', city: 'Kochi', postalCode: '682001' }, { key: 'TVM', name: 'Trivandrum Showroom', city: 'Thiruvananthapuram', postalCode: '695001' }];

const address = (line1, city, region, postalCode) => ({ addressTypeCode: 'BILLING', line1, city, region, postalCode, countryCode: 'IN' });

async function createUnit(typeCode, parentId, code, name, extra = {}) {
  const types = await api('users', 'GET', 'organization-unit-types');
  return (await api('users', 'POST', 'organizations', { typeId: types.find((t) => t.code === typeCode).id, parentId, code, name, ...extra })).id;
}

async function createCompany() {
  const tree = await api('users', 'GET', 'organizations/tree');
  const root = Array.isArray(tree) ? tree[0] : tree;
  state.company = await createUnit('COMPANY', root.id, COMPANY.code, COMPANY.name, { baseCurrencyCode: 'INR', legalName: COMPANY.name, addresses: [address('MG Road 12', 'Kochi', 'Kerala', '682001')] });
  state.units = {};
  for (const b of BRANCHES) state.units[b.key] = await createUnit('BRANCH', state.company, `NXJ-${b.key}`, b.name, { addresses: [address('Main Street 1', b.city, 'Kerala', b.postalCode)] });
  for (const [code, name] of [['ACC', 'Accounts'], ['SAL', 'Sales Counter'], ['WRK', 'Workshop']]) await createUnit('DEPARTMENT', state.units.KOC, `NXJ-KOC-${code}`, name);
}

const MANAGER = 'nxj.manager';

/** The demo manager: every business permission, in the demo company only. The administrator's own access is not changed. */
async function createManager() {
  const permissions = await api('users', 'GET', 'permissions');
  const services = ['reporting.feed', 'accounting.reconcile'];
  const keys = (permissions.items ?? permissions).map((p) => p.key)
    .filter((k) => /^(accounts|sales|purchasing|inventory|parties|reports|workflow|config|documents?|notifications?)\./.test(k) && !services.some((s) => k.endsWith(s)));
  const role = await api('users', 'POST', 'roles', { code: 'NXJ_MANAGER', name: 'Demo Manager' });
  await api('users', 'PUT', `roles/${role.id}/permissions`, { permissionKeys: keys, rowVersion: role.rowVersion });
  state.managerRole = role.id;
  const user = await api('users', 'POST', 'users', { username: MANAGER, email: `${MANAGER}@example.com`, firstName: 'Demo', lastName: 'Manager', phone: null, organizationIds: [state.company], defaultOrganizationId: state.company });
  state.manager = user.id;
  await api('users', 'PUT', `users/${user.id}/roles`, { organizationId: state.company, roleIds: [role.id] });
}

/** First sign-in of the demo manager: temporary password from the administrator, then the forced change. */
async function activateManager() {
  const issued = await waitFor('the login account of the demo manager', () => api('identity', 'POST', `identity/users/${state.manager}/temporary-password`).catch(() => null), 60);
  await firstPassword(MANAGER, issued.temporaryPassword);
}

const ROLES = [
  { code: 'NXJ_ACCOUNTANT', name: 'Demo Accountant', prefix: ['accounts.', 'reports.'] },
  { code: 'NXJ_SALES', name: 'Demo Sales Executive', prefix: ['sales.', 'parties.customer.', 'inventory.stock.view'] },
  { code: 'NXJ_STORE', name: 'Demo Storekeeper', prefix: ['inventory.', 'purchasing.'] },
];
const USERS = [['anita.demo', 'Anita', 'Menon', 0], ['rahul.demo', 'Rahul', 'Nair', 1], ['deepa.demo', 'Deepa', 'Pillai', 1], ['vivek.demo', 'Vivek', 'Kurian', 2]];

async function createUsers() {
  const permissions = await api('users', 'GET', 'permissions');
  const keys = (permissions.items ?? permissions).map((p) => p.key ?? p.permissionKey).filter(Boolean);
  const services = ['reporting.feed', 'accounting.reconcile'];
  const roles = [];
  for (const r of ROLES) {
    const role = await api('users', 'POST', 'roles', { code: r.code, name: r.name });
    const granted = keys.filter((k) => r.prefix.some((p) => k.startsWith(p)) && !services.some((s) => k.endsWith(s)));
    if (granted.length) await api('users', 'PUT', `roles/${role.id}/permissions`, { permissionKeys: granted, rowVersion: role.rowVersion });
    roles.push(role.id);
  }
  for (const [username, firstName, lastName, role] of USERS) {
    const user = await api('users', 'POST', 'users', { username, email: `${username}@example.com`, firstName, lastName, phone: null, organizationIds: [state.company], defaultOrganizationId: state.company });
    await api('users', 'PUT', `users/${user.id}/roles`, { organizationId: state.company, roleIds: [roles[role]] });
  }
}

const setting = (key, value) => api('config', 'PUT', `settings/${key}`, { scope: 'Organization', value });

async function setUpAccounting() {
  await waitFor('the company in Accounting Configuration', () => api('accounts', 'GET', 'accounts/chart/context').then(() => true, () => false));
  await api('accounts', 'POST', 'accounts/chart/apply-template', { templateCode: 'STANDARD-IND-AS' });
  await api('accounts', 'POST', 'accounts/events/mapping-sets/JEWELLERY-RETAIL-IND-AS/apply', { version: null });
  const year = await api('accounts', 'POST', 'accounts/years', { code: `FY${FY_START.slice(0, 4)}`, startDate: FY_START });
  for (const p of (await api('accounts', 'GET', `accounts/years/${year.id}/periods`)).filter((x) => x.status !== 'Open' && x.startDate <= today())) {
    await api('accounts', 'POST', `accounts/periods/${p.id}/open`, { rowVersion: p.rowVersion });
  }
  await api('accounts', 'POST', 'accounts/tax/codes/apply-template');
  await api('accounts', 'POST', 'accounts/tax/registrations', { unitId: state.company, gstin: gstin('32', 'AAKCN4821Q'), registrationType: 'Regular', legalName: COMPANY.name, tradeName: 'NEXORA Jewellers', effectiveFrom: '2017-07-01', effectiveTo: null });
}

async function readAccounts() {
  state.accounts = {};
  for (let page = 1, pages = 1; page <= pages; page += 1) {
    const { items, totalPages } = await api('accounts', 'GET', `accounts/chart/accounts?pageNumber=${page}&pageSize=100`);
    pages = totalPages;
    for (const a of items) state.accounts[a.code] = a.id;
  }
}

async function setUpBanks() {
  const add = (body) => api('engine', 'POST', 'accounts/bank-accounts', body).then((b) => b.id);
  state.bank = await add({ kind: 'Bank', ledgerAccountId: state.accounts['1142'], name: 'Demo Bank - Current Account', bankName: 'Demo Bank', branchName: 'Kochi', accountNumber: '001122334455', routingCode: 'DEMO0001122' });
  state.cash = await add({ kind: 'Cash', ledgerAccountId: state.accounts['1141'], name: 'Showroom Cash' });
}

const CATEGORIES = {
  CHAIN: { makingValue: 450, wastagePercent: 5, hallmarkCharge: 45 }, NECKLACE: { makingValue: 650, wastagePercent: 7, hallmarkCharge: 45 }, RING: { makingValue: 520, wastagePercent: 5, hallmarkCharge: 45 },
  BANGLE: { makingValue: 480, wastagePercent: 5, hallmarkCharge: 45 }, EARRING: { makingValue: 600, wastagePercent: 6, hallmarkCharge: 45 }, SILVER: { makingValue: 25, wastagePercent: 3, hallmarkCharge: 0 }, BULLION: {}, OLDGOLD: {}, JOBWORK: {}, REPAIR: {},
};
const DESIGNS = [['Temple Lakshmi Necklace', 'NECKLACE'], ['Kasu Mala', 'NECKLACE'], ['Rope Chain', 'CHAIN'], ['Box Chain', 'CHAIN'], ['Solitaire Band', 'RING'], ['Floral Ring', 'RING'], ['Kada Bangle', 'BANGLE'], ['Jhumka', 'EARRING'], ['Stud Pearl', 'EARRING']];

async function setUpInventory() {
  await waitFor('the company in Inventory', () => api('inventory', 'POST', 'inventory/apply-template').then(() => true, () => false), 60);
  const gst3 = (await api('accounts', 'GET', 'accounts/tax/codes')).find((c) => c.code === 'GST3').id;
  const gst18 = (await api('accounts', 'GET', 'accounts/tax/codes')).find((c) => c.code === 'GST18')?.id ?? gst3;
  state.categories = {};
  for (const c of await api('inventory', 'GET', 'inventory/categories')) {
    state.categories[c.code] = c.id;
    if (!CATEGORIES[c.code]) continue;
    const { id, rowVersion, code, name, kind, metalId, purityId, makingBasis, makingValue, wastagePercent, hallmarkCharge, huidRequired, hsnCode, sortOrder, mainCategoryId } = c;
    const taxCodeId = ['JOBWORK', 'REPAIR'].includes(code) ? gst18 : gst3;
    await api('inventory', 'PUT', `inventory/categories/${id}`, { category: { code, name, kind, metalId, purityId, makingBasis, makingValue, wastagePercent, hallmarkCharge, huidRequired, hsnCode, sortOrder, mainCategoryId, ...CATEGORIES[code], taxCodeId }, rowVersion });
  }
  const metals = await api('inventory', 'GET', 'inventory/metals');
  state.metals = Object.fromEntries(metals.map((m) => [m.code, m.id]));
  state.purities = Object.fromEntries((await api('inventory', 'GET', 'inventory/purities')).map((p) => [p.code, p.id]));
  for (const [name, category] of DESIGNS) await api('inventory', 'POST', 'inventory/designs', { code: null, name, categoryId: state.categories[category], estNetWeightMin: 4, estNetWeightMax: 40, makingValue: null, wastagePercent: null, notes: null });
  state.locations = {};
  for (const b of BRANCHES) {
    const w = await api('inventory', 'POST', 'inventory/warehouses', { unitId: state.units[b.key], code: `WH-${b.key}`, name: `${b.name} store` });
    for (const [type, name] of [['Showroom', 'Showroom'], ['Safe', 'Strong room']]) {
      state.locations[`${b.key}-${type}`] = (await api('inventory', 'POST', 'inventory/locations', { warehouseId: w.id, code: type.toUpperCase(), name, type, partyId: null })).id;
    }
  }
}

/** Gold only: the dashboard shows the first metal (by code) that has a rate, and the demo stock is gold. */
export const enterRates = async () => {
  for (const [metal, purity, ratePerGram] of [['XAU', '24K', 14462]]) {
    await api('inventory', 'POST', 'inventory/board-rates', { metalId: state.metals[metal], effectiveAt: null, entries: [{ purityId: state.purities[purity], ratePerGram }], note: 'Demo opening rate of the day' });
  }
};

const CUSTOMERS = [['Lakshmi Textiles', true, 45], ['Asha Varghese', false, 30], ['Meera Krishnan', false, 30], ['Royal Wedding Planners', true, 30], ['Joseph Mathew', false, 15], ['Fathima Rahman', false, 30], ['Coastal Exports', true, 60], ['Suresh Babu', false, 15], ['Priya Raman', false, 30], ['Malabar Events', true, 45], ['Divya Thomas', false, 30], ['Kiran Shetty', false, 30]];
const SUPPLIERS = [['Bharat Bullion Demo Traders', 'Trade', 45], ['Southern Gold Demo Refinery', 'Trade', 30], ['Silverline Demo Metals', 'Trade', 30], ['PackWell Demo Supplies', 'Trade', 30], ['Ravi Goldsmith Works', 'JobWorker', 30], ['Mohan Karigar Unit', 'JobWorker', 30], ['Sreeja Handcraft Jewels', 'JobWorker', 15]];

async function createParties() {
  const kerala = [address('Market Road 7', 'Kochi', 'Kerala', '682002')];
  const create = (body) => api('parties', 'POST', 'parties', body).then((p) => ({ id: p.id, name: body.name }));
  const pan = (letter, i) => `AAA${letter}D${String(4100 + i * 37)}K`;
  state.customers = await each(CUSTOMERS, ([name, registered, creditDays], i) => create({
    code: `C${String(i + 1).padStart(3, '0')}`, name, partyType: 'Customer', registrationType: registered ? 'Registered' : 'Unregistered', gstin: registered ? gstin('32', pan('C', i)) : null, stateCode: registered ? null : '32',
    email: `customer${i + 1}@example.com`, mobile: `90000000${String(i + 10)}`, terms: { creditDays }, receivableAccountId: state.accounts['1131'], addresses: kerala, contacts: [{ name, role: 'Owner', isPrimary: true }],
  }), 1);
  state.suppliers = await each(SUPPLIERS, ([name, supplierType, creditDays], i) => create({
    code: `S${String(i + 1).padStart(3, '0')}`, name, partyType: 'Supplier', supplierType, registrationType: supplierType === 'Trade' ? 'Registered' : 'Unregistered', gstin: supplierType === 'Trade' ? gstin('32', pan('F', i)) : null, stateCode: supplierType === 'Trade' ? null : '32',
    email: `supplier${i + 1}@example.com`, mobile: `80000000${String(i + 10)}`, terms: { creditDays }, payableAccountId: state.accounts['2122'], addresses: kerala,
  }), 1);
  await api('parties', 'POST', 'parties/walk-in', { unitId: null, receivableAccountId: state.accounts['1131'] });
}

async function addKyc() {
  const options = await api('parties', 'GET', 'parties/form-options?partyType=Customer');
  const pan = (options.kycTypes ?? options.kycDocumentTypes ?? []).find((t) => t.code === 'PAN');
  if (!pan) return;
  for (const [i, c] of state.customers.slice(1, 7).entries()) await api('parties', 'POST', `parties/${c.id}/kyc`, { kycTypeId: pan.id, number: `ZZZPD${4300 + i * 11}K`, documentId: null });
}

export async function seedMasters() {
  await signIn('admin');
  await step('company and branches', createCompany);
  await step('demo manager', createManager);
  await step('demo manager sign-in', activateManager);
  await step('roles and users', createUsers);
  await signIn(MANAGER);
  await step('settings', async () => {
    await setting('general.time-zone', 'Asia/Kolkata');
    await setting('purchasing.bill.attachment-required', false);
    await setting('sales.kyc.threshold-amount', 0);
  });
  await step('chart, calendar, tax', setUpAccounting);
  await step('account codes', readAccounts);
  await step('bank and cash accounts', setUpBanks);
  await step('inventory masters', setUpInventory);
  await step('board rates', enterRates);
  await step('customers and suppliers', createParties);
  await step('KYC records', addKyc);
}
