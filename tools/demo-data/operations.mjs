// NEXORA demo data - opening balances, stock, purchasing, vouchers, job work and items waiting for approval.
// Author: admin@nexroa.com - Copyright (c) 2026 NEXORA
import { crc32, deflateSync } from 'node:zlib';
import { addDays, api, buildSales, createRandom, each, onBusinessDate, round2, saveState, signIn, state, step, today, waitFor } from './lib.mjs';
import { FY_START } from './masters.mjs';
import { creditSale, LATE_PAYERS, salesSession, sessionDates } from './sales.mjs';

const random = createRandom(20260401);
const acc = (code) => state.accounts[code];
const unit = (key) => state.units[key];

/** First days of the months from the year start to the current month. */
const months = () => { const list = []; for (let d = FY_START; d <= today(); d = addDays(`${d.slice(0, 8)}01`, 32).slice(0, 8) + '01') list.push(d); return list; };
const inMonth = (month, day) => { const d = `${month.slice(0, 8)}${String(day).padStart(2, '0')}`; return d <= today() ? d : null; };

// ---- Stock ------------------------------------------------------------------------------------------------------------
const PIECES = [['CHAIN', '22K', 6, 14, 50], ['NECKLACE', '22K', 18, 38, 34], ['RING', '22K', 3, 7, 44], ['RING', '18K', 3, 6, 24], ['BANGLE', '22K', 9, 18, 40], ['EARRING', '22K', 4, 9, 34], ['EARRING', '18K', 3, 7, 18]];
const COST_PER_GRAM = { '22K': 12150, '18K': 9950 };

function pieceLines() {
  let serial = 0;
  return PIECES.flatMap(([category, purity, min, max, count]) => Array.from({ length: count }, () => {
    const grossWeight = Math.round(random.between(min, max) * 1000) / 1000;
    serial += 1;
    return {
      kind: 'Piece', direction: 'In', categoryId: state.categories[category], purityId: state.purities[purity], description: `${purity} ${category.toLowerCase()}`, grossWeight, stoneWeight: 0,
      huid: `NX${serial.toString(36).toUpperCase().padStart(4, '0')}`, costMetal: round2(grossWeight * COST_PER_GRAM[purity]), costMaking: round2(grossWeight * 320), branch: serial % 5 < 3 ? 'KOC' : 'TVM',
    };
  }));
}

async function postStock(route, document, action = 'post') {
  const draft = await api('inventory', 'POST', `inventory/stock/${route}`, document);
  return api('inventory', 'POST', `inventory/stock/${route}/${draft.id}/${action}`, { rowVersion: draft.rowVersion });
}

async function receiveStock() {
  const lines = pieceLines();
  state.openingStock = round2(lines.reduce((sum, l) => sum + l.costMetal + l.costMaking, 0));
  const batches = ['KOC', 'TVM'].flatMap((branch) => {
    const own = lines.filter((l) => l.branch === branch).map(({ branch: _, ...l }) => ({ ...l, locationId: state.locations[`${branch}-Showroom`] }));
    return Array.from({ length: Math.ceil(own.length / 25) }, (_, i) => ({ branch, lines: own.slice(i * 25, (i + 1) * 25) }));
  });
  await each(batches, (b) => postStock('receipts', { unitId: unit(b.branch), documentDate: FY_START, note: 'Opening stock of tagged jewellery', lines: b.lines }), 2);
  await readTags();
}

async function readTags() {
  state.tags = { KOC: [], TVM: [] };
  for (let page = 1, pages = 1; page <= pages; page += 1) {
    const { items, totalPages } = await api('inventory', 'GET', `inventory/stock/pieces?pageNumber=${page}&pageSize=100`);
    pages = totalPages;
    for (const p of items) state.tags[p.unitId === unit('KOC') ? 'KOC' : 'TVM'].push(p.tagNo);
  }
  // A fixed shuffle, so every invoice draws from a mix of categories.
  for (const list of Object.values(state.tags)) for (let i = list.length - 1; i > 0; i -= 1) { const j = random.int(0, i); [list[i], list[j]] = [list[j], list[i]]; }
}

// ---- Ledger -----------------------------------------------------------------------------------------------------------
const line = (code, debit, credit, extra = {}) => ({ ledgerAccountId: acc(code), organizationUnitId: unit('KOC'), debit, credit, description: null, ...extra });

async function approveAndPost(route, id, rowVersion) {
  await api('engine', 'POST', `accounts/${route}/${id}/submit`, { rowVersion });
  const status = async () => { const d = await api('engine', 'GET', `accounts/${route}/${id}`); return (d.journal ?? d).status === 'Approved'; };
  await waitFor(`the approval of ${route}/${id}`, status, 60);
  await api('engine', 'POST', `accounts/${route}/${id}/post`);
}

async function openingBalances() {
  const capital = await api('accounts', 'GET', `accounts/chart/accounts/${acc('3100')}`);
  const { groupId, code, name, description, isContra, statementClassificationCode, cashFlowCategory, isPostingAllowed, controlKind, sortOrder } = capital;
  await api('accounts', 'PUT', `accounts/chart/accounts/${acc('3100')}`, { account: { groupId, code, name, description, isContra, statementClassificationCode, cashFlowCategory, isPostingAllowed, controlKind, sortOrder, isOpeningDifference: true }, rowVersion: capital.rowVersion });
  const assets = [['1142', 4_800_000], ['1141', 180_000], ['1114', state.openingStock], ['1014', 1_250_000], ['1016', 420_000], ['1053', 600_000]];
  const total = round2(assets.reduce((sum, [, amount]) => sum + amount, 0));
  await api('engine', 'PUT', 'accounts/opening-balances', { narration: 'Opening balances of the year', lines: [...assets.map(([c, amount]) => line(c, amount, 0)), line('3100', 0, total)] });
  const { journal } = await api('engine', 'GET', 'accounts/opening-balances');
  await api('engine', 'POST', 'accounts/opening-balances/finalise', { rowVersion: journal.rowVersion });
  await waitFor('the approval of the opening balances', async () => (await api('engine', 'GET', `accounts/journals/${journal.id}`)).status === 'Approved', 60);
  await api('engine', 'POST', `accounts/journals/${journal.id}/post`);
}

async function postVoucher(body) {
  const draft = (await api('engine', 'POST', 'accounts/vouchers', body)).journal;
  await approveAndPost('vouchers', draft.id, draft.rowVersion);
}

async function postJournal(journalDate, narration, lines) {
  const draft = await api('engine', 'POST', 'accounts/journals', { journalDate, narration, organizationUnitId: unit('KOC'), lines });
  await approveAndPost('journals', draft.id, draft.rowVersion);
  return draft.id;
}

/** Rent, salaries, power, insurance, professional fees and depreciation of one month. */
async function monthlyExpenses(month) {
  const vary = (amount) => Math.round((amount * random.between(0.9, 1.12)) / 100) * 100;
  const expenses = [[3, 'Showroom rent', '7810', 65000, 'KOC'], [3, 'Branch rent', '7810', 38000, 'TVM'], [28, 'Salaries', '6100', 128000, 'KOC'], [12, 'Electricity', '7820', vary(14500), 'KOC'], [18, 'Advertising and miscellaneous', '7895', vary(21000), 'TVM'], [22, 'Professional fees', '7870', vary(9000), 'KOC']];
  for (const [day, text, code, amount, branch] of expenses) {
    const journalDate = inMonth(month, day);
    if (journalDate) await postVoucher({ voucherType: 'Payment', journalDate, organizationUnitId: unit(branch), bankAccountId: state.bank, payee: text, narration: `${text} ${month.slice(0, 7)}`, lines: [line(code, amount, 0, { organizationUnitId: unit(branch) })] });
  }
  const last = addDays(addDays(`${month.slice(0, 8)}01`, 32).slice(0, 8) + '01', -1);
  if (last <= today()) state.attachTo = await postJournal(last, `Depreciation ${month.slice(0, 7)}`, [line('7510', 16500, 0), line('1019', 0, 16500)]);
}

// ---- Purchasing -------------------------------------------------------------------------------------------------------
const settled = (kind, id, test) => waitFor(`${kind} ${id}`, async () => { const d = await api('purchasing', 'GET', `purchasing/${kind}/${id}`); return test(d) && d; }, 120);

async function postBill(month, index) {
  const billDate = inMonth(month, 5 + (index % 4));
  if (!billDate) return;
  const grams = random.int(45, 75);
  const lines = [{ categoryId: state.categories.BULLION, purityId: state.purities['24K'], grossWeight: grams, amount: round2(grams * random.between(13850, 14300)) }];
  const draft = await api('purchasing', 'POST', 'purchasing/bills', { unitId: unit('KOC'), partyId: state.suppliers[index % 2].id, supplierBillNo: `BB-${1200 + index * 7}`, billDate, locationId: state.locations['KOC-Safe'], roundOff: 0, note: 'Fine gold for the workshop', lines });
  await api('purchasing', 'POST', `purchasing/bills/${draft.id}/post`, { rowVersion: draft.rowVersion });
  const bill = await settled('bills', draft.id, (d) => d.status === 'Posted' && d.accountingStatus === 'Posted');
  state.bills.push({ id: bill.id, number: bill.number, date: billDate, party: index % 2, total: bill.totalAmount ?? bill.total });
  saveState();
}

/** Bills older than about five weeks are paid (one only in part); the recent ones stay open, so the ageing has every bucket. */
async function paySuppliers() {
  for (const [i, bill] of state.bills.entries()) {
    const paymentDate = addDays(bill.date, 32);
    if (paymentDate > today()) continue;
    const share = i === 5 ? 0.5 : i === 3 ? 0.8 : 1;
    const amount = round2(Number(bill.total) * share);
    const draft = await api('purchasing', 'POST', 'purchasing/payments', { unitId: unit('KOC'), partyId: state.suppliers[bill.party].id, paymentDate, mode: 'BankTransfer', bankAccountId: state.bank, paidAmount: null, note: `Payment of ${bill.number}`, allocations: [{ documentRef: bill.number, amount, discount: null }] });
    await api('purchasing', 'POST', `purchasing/payments/${draft.id}/post`, { rowVersion: draft.rowVersion });
    await settled('payments', draft.id, (d) => d.status === 'Posted' && d.accountingStatus === 'Posted');
  }
}

// ---- Job work: gold issued to karigars, finished pieces received --------------------------------------------------------------
async function jobWork() {
  const lots = (await api('inventory', 'GET', 'inventory/stock/lots?pageSize=50')).items.filter((l) => l.categoryId === state.categories.BULLION);
  const plans = [[60, 0, 30, true], [35, 1, 24, true], [12, 2, 26, false]];
  for (const [i, [ago, karigar, grams, finished]] of plans.entries()) {
    const orderDate = addDays(today(), -ago);
    const partyId = state.suppliers[4 + karigar].id;
    const draft = await api('purchasing', 'POST', 'purchasing/job-orders', { unitId: unit('KOC'), partyId, orderDate, promisedDate: addDays(orderDate, 18), note: 'Workshop order', lines: [{ categoryId: state.categories.CHAIN, purityId: state.purities['22K'], description: 'Handmade rope chain', piecesOrdered: 2, estGrossWeight: grams, estNetWeight: grams, wastagePercent: null, makingPerGram: null }] });
    const order = await api('purchasing', 'POST', `purchasing/job-orders/${draft.id}/confirm`, { rowVersion: draft.rowVersion });
    const issue = await api('purchasing', 'POST', 'purchasing/metal-issues', { kind: 'Issue', unitId: unit('KOC'), partyId, documentDate: orderDate, jobOrderId: order.id, note: 'Fine gold for the order', lines: [{ lotId: lots[i].id, grossWeight: grams }] });
    await api('purchasing', 'POST', `purchasing/metal-issues/${issue.id}/post`, { rowVersion: issue.rowVersion });
    await settled('metal-issues', issue.id, (d) => d.stockStatus === 'Issued' || d.stockStatus === 'Posted' || d.stockStatus === 'Received');
    if (finished) await receiveJob(order, addDays(orderDate, 15), grams, i);
  }
}

async function receiveJob(order, receiptDate, grams, serial) {
  const lineId = (await api('purchasing', 'GET', `purchasing/job-orders/${order.id}`)).lines[0].id;
  const pieces = [0, 1].map((n) => ({ jobOrderLineId: lineId, grossWeight: Math.round(grams * 0.46 * 1000) / 1000, stoneWeight: 0, hallmarkCharge: 45, huid: `JW${serial}${n}A1` }));
  const draft = await api('purchasing', 'POST', 'purchasing/job-receipts', { jobOrderId: order.id, receiptDate, locationId: state.locations['KOC-Showroom'], karigarRef: `K-${100 + serial}`, note: 'Finished chains', pieces });
  await api('purchasing', 'POST', `purchasing/job-receipts/${draft.id}/post`, { rowVersion: draft.rowVersion });
}

// ---- Transfers, an adjustment, attachments, approvals ------------------------------------------------------------------------
const outLine = async (branch) => ({ direction: 'Out', pieceId: (await api('inventory', 'GET', `inventory/stock/pieces/by-tag/${encodeURIComponent(state.tags[branch].pop())}`)).piece.id });

async function stockMovements() {
  await postStock('transfers', { unitId: unit('KOC'), documentDate: addDays(today(), -9), note: 'To the strong room', targetLocationId: state.locations['KOC-Safe'], lines: [await outLine('KOC'), await outLine('KOC')] }, 'dispatch');
  await postStock('transfers', { unitId: unit('KOC'), documentDate: addDays(today(), -2), note: 'Festive stock for Trivandrum', targetLocationId: state.locations['TVM-Showroom'], lines: [await outLine('KOC'), await outLine('KOC')] }, 'dispatch');
  await postStock('adjustments', { unitId: unit('TVM'), documentDate: addDays(today(), -5), reason: 'Damaged piece written off after the count', lines: [await outLine('TVM')] }, 'submit');
}

const PDF = '%PDF-1.4\n1 0 obj<</Type/Catalog/Pages 2 0 R>>endobj\n2 0 obj<</Type/Pages/Kids[3 0 R]/Count 1>>endobj\n3 0 obj<</Type/Page/Parent 2 0 R/MediaBox[0 0 300 200]>>endobj\ntrailer<</Root 1 0 R>>\n%%EOF\n';

async function attachDocument() {
  const form = new FormData();
  form.append('ownerType', 'accounts.journal');
  form.append('ownerId', state.attachTo);
  form.append('file', new Blob([PDF], { type: 'application/pdf' }), 'depreciation-working.pdf');
  await api('documents', 'POST', 'documents', form);
}

/** A plain 96 x 96 profile picture (one colour) for the demo manager. */
async function profilePicture() {
  const size = 96;
  const chunk = (type, data) => {
    const body = Buffer.concat([Buffer.from(type), data]);
    const frame = Buffer.alloc(body.length + 8);
    frame.writeUInt32BE(data.length, 0); body.copy(frame, 4); frame.writeUInt32BE(crc32(body), body.length + 4);
    return frame;
  };
  const header = Buffer.from([0, 0, 0, size, 0, 0, 0, size, 8, 2, 0, 0, 0]);
  const rows = Buffer.concat(Array.from({ length: size }, () => Buffer.from([0, ...Array(size).fill([210, 165, 82]).flat()])));
  const png = Buffer.concat([Buffer.from([137, 80, 78, 71, 13, 10, 26, 10]), chunk('IHDR', header), chunk('IDAT', deflateSync(rows)), chunk('IEND', Buffer.alloc(0))]);
  await api('users', 'PUT', 'me/avatar', { contentType: 'image/png', data: png.toString('base64') });
}

/** An approval rule for large journals of the demo company, then three journals that wait for the demo manager. */
async function pendingApprovals() {
  await api('workflow', 'POST', 'workflow/rules', { transactionType: 'accounts.journal', name: 'Journals above 2,50,000', organizationUnitId: null, amountFrom: 250000, amountTo: null, requireIndependentApprover: false, priority: 100, levels: [{ level: 1, approverRoleId: state.managerRole }] });
  for (const [ago, amount, text, code] of [[1, 385000, 'Festive season bonus provision', '6100'], [2, 312000, 'Annual insurance of stock and premises', '7840'], [4, 268500, 'Showroom interior repairs', '7830']]) {
    const draft = await api('engine', 'POST', 'accounts/journals', { journalDate: addDays(today(), -ago), narration: text, organizationUnitId: unit('KOC'), lines: [line(code, amount, 0), line('2117', 0, amount)] });
    await api('engine', 'POST', `accounts/journals/${draft.id}/submit`, { rowVersion: draft.rowVersion });
  }
}

export async function seedOperations(only) {
  await signIn('nxj.manager');
  const run = (group, name, action) => (!only || only === group ? step(name, action) : undefined);
  await run('ledger', 'opening stock', receiveStock);
  await run('ledger', 'opening balances', openingBalances);
  for (const month of months()) await run('ledger', `expenses ${month.slice(0, 7)}`, () => monthlyExpenses(month));
  state.bills ??= [];
  for (const [i, month] of months().entries()) await run('purchases', `supplier bill ${month.slice(0, 7)}`, () => postBill(month, i));
  await run('purchases', 'supplier payments', paySuppliers);
  await run('purchases', 'karigar job work', jobWork);
  if (!only || only === 'sales') {
    const open = sessionDates().filter((d) => !state.done[`sales of ${d}`]);
    if (open.some((d) => d !== today())) buildSales();
    for (const date of open) await step(`sales of ${date}`, () => onBusinessDate(date, () => salesSession(date)));
    for (const late of LATE_PAYERS) await step(`late payer ${late.daysAgo} days`, () => onBusinessDate(addDays(today(), -late.daysAgo), () => creditSale(late)));
  }
  await run('finish', 'stock transfers and adjustment', stockMovements);
  await run('finish', 'attachment', attachDocument);
  await run('finish', 'profile picture', profilePicture);
  await run('finish', 'journals waiting for approval', pendingApprovals);
}
