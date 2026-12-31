// NEXORA demo data - one business day of the showrooms: invoices, receipts, returns, old gold and orders.
// Author: admin@nexroa.com - Copyright (c) 2026 NEXORA
import { addDays, api, createRandom, dayNumber, each, round2, saveState, state, today, waitFor } from './lib.mjs';
import { FY_START } from './masters.mjs';

/** Business days with their number of invoices: the wedding and festival months are the busy ones. */
const HISTORY = [[9, 4], [23, 5], [37, 6], [51, 5], [65, 3], [79, 3], [100, 4], [114, 4], [128, 6], [142, 7], [156, 5], [170, 4], [191, 5], [205, 7], [219, 9], [233, 5]];
const RECENT = [[25, 4], [19, 3], [14, 5], [11, 4], [7, 4], [5, 6], [4, 5], [3, 4], [2, 3], [1, 4], [0, 4]];

function plan() {
  const recentFrom = addDays(today(), -RECENT[0][0]);
  const history = HISTORY.map(([days, count]) => [addDays(FY_START, days), count]).filter(([d]) => d < recentFrom);
  return [...history, ...RECENT.map(([ago, count]) => [addDays(today(), -ago), count]).filter(([d]) => d > FY_START)];
}
export const sessionDates = () => plan().map(([date]) => date);

const sales = (method, route, body) => api('sales', method, `sales/${route}`, body);
const settled = (route, id, test) => waitFor(`${route} ${id}`, async () => {
  const d = await sales('GET', `${route}/${id}`);
  if (d.status === 'Rejected') throw new Error(`${route} ${id} was rejected: ${d.rejectionReason}`);
  return test(d) && d;
}, 120);

// ---- Invoices ---------------------------------------------------------------------------------------------------------
const tender = (mode, amount) => ({ mode, amount: round2(amount), bankAccountId: mode === 'Credit' ? null : mode === 'Cash' ? state.cash : state.bank, reference: mode === 'Credit' || mode === 'Cash' ? null : `${mode.toUpperCase()}-${Math.round(amount) % 100000}`, advanceNumber: null });

/** How the customer pays: small amounts partly in cash, named customers often on credit. */
function tendersFor(total, credit, random) {
  if (credit) { const paid = random.next() < 0.5 ? 0 : round2(total * 0.4); return paid ? [tender('BankTransfer', paid), tender('Credit', total - paid)] : [tender('Credit', total)]; }
  const cash = random.next() < 0.45 ? Math.min(round2(total * 0.35), 90000) : 0;
  const rest = tender(random.pick(['Card', 'Upi', 'BankTransfer']), total - cash);
  return cash ? [tender('Cash', cash), rest] : [rest];
}

const WALK_INS = ['Anjali S', 'Biju P', 'Neethu R', 'George K', 'Sana M', 'Arun V', 'Hema L', 'Ravi T'];

async function planInvoices(count, random) {
  return Array.from({ length: count }, () => {
    const branch = random.next() < 0.62 ? 'KOC' : 'TVM';
    const customer = random.next() < 0.68 ? random.pick(state.customers) : null;
    const lines = Array.from({ length: random.next() < 0.4 ? 2 : 1 }, () => state.tags[branch].pop()).filter(Boolean);
    return { branch, customer, lines, credit: Boolean(customer) && random.next() < 0.6, name: random.pick(WALK_INS), seed: random.int(1, 1e6) };
  }).filter((p) => p.lines.length > 0);
}

async function postInvoice(p) {
  const invoice = {
    unitId: state.units[p.branch], customerId: p.customer?.id ?? null, walkInName: p.customer ? null : p.name, walkInMobile: p.customer ? null : '9000000099',
    lines: p.lines.map((tagNo) => ({ tagNo, rate: null, discount: null, stoneValue: null, description: null })), tenders: [],
  };
  const { total } = await sales('POST', 'invoices/preview', { invoice, invoiceId: null });
  const draft = await sales('POST', 'invoices', { ...invoice, tenders: tendersFor(Number(total), p.credit, createRandom(p.seed)) });
  await sales('POST', `invoices/${draft.id}/post`, { rowVersion: draft.rowVersion });
  return settled('invoices', draft.id, (d) => d.status === 'Posted' && d.stockStatus === 'Issued' && d.accountingStatus === 'Posted');
}

/** Credit sales nobody has paid yet, posted after the last receipts: they fill the overdue ageing buckets. */
export const LATE_PAYERS = [{ daysAgo: 148, customer: 0 }, { daysAgo: 112, customer: 6 }, { daysAgo: 78, customer: 9 }, { daysAgo: 52, customer: 3 }];

export async function creditSale({ customer, daysAgo }) {
  await postInvoice({ branch: customer % 2 ? 'TVM' : 'KOC', customer: state.customers[customer], lines: [state.tags[customer % 2 ? 'TVM' : 'KOC'].pop()], credit: true, seed: daysAgo });
}

// ---- Receipts of credit invoices, returns, old gold, orders ----------------------------------------------------------------
async function collectReceipts(date, random) {
  for (const customer of state.customers) {
    const debits = await sales('GET', `form/open-debits?customerId=${customer.id}&unitId=${state.units.KOC}`);
    const due = (debits.items ?? debits).filter((d) => d.documentDate && dayNumber(date) - dayNumber(d.documentDate) >= 21 && Number(d.openAmount) > 0);
    if (due.length === 0 || random.next() < 0.45) continue;
    const item = due[0];
    const amount = random.next() < 0.75 ? Number(item.openAmount) : round2(Number(item.openAmount) / 2);
    const draft = await sales('POST', 'receipts', { unitId: item.unitId ?? state.units.KOC, customerId: customer.id, mode: 'BankTransfer', bankAccountId: state.bank, amount, reference: `NEFT-${Math.round(amount) % 100000}`, notes: `Received for ${item.documentRef}`, allocations: [{ openItemId: item.id ?? item.openItemId, amount, discount: null }] });
    await sales('POST', `receipts/${draft.id}/post`, { rowVersion: draft.rowVersion });
    await settled('receipts', draft.id, (d) => d.status === 'Posted' && d.accountingStatus === 'Posted');
  }
}

async function returnPiece(invoice) {
  const invoiceLineIds = [invoice.lines[0].id];
  const preview = await sales('POST', 'returns/preview', { invoiceId: invoice.id, invoiceLineIds, returnId: null });
  const total = Number(preview.total ?? preview.totals?.total);
  const refund = Math.min(Number(preview.refundableMax ?? 0), total);
  const tenders = [refund > 0 && { mode: 'BankTransfer', amount: round2(refund), bankAccountId: state.bank, reference: 'REFUND' }, total - refund > 0.004 && { mode: 'Credit', amount: round2(total - refund), bankAccountId: null, reference: null }].filter(Boolean);
  const draft = await sales('POST', 'returns', { invoiceId: invoice.id, reason: 'Customer chose another design', invoiceLineIds, tenders });
  await sales('POST', `returns/${draft.id}/post`, { rowVersion: draft.rowVersion });
  await settled('returns', draft.id, (d) => d.status === 'Posted' && d.accountingStatus === 'Posted');
}

async function buyOldGold(customer, settlement, grossWeight) {
  const payOut = settlement === 'PayOut';
  const lines = [{ categoryId: state.categories.OLDGOLD, purityId: state.purities['22K'], description: 'Old chain', pieces: 1, grossWeight, lessWeight: 0.2, testedPurityPercent: 91.2, deductionPercent: 1 }];
  const draft = await sales('POST', 'old-gold', { unitId: state.units.KOC, customerId: customer.id, settlement, locationId: state.locations['KOC-Safe'], paymentMode: payOut ? 'BankTransfer' : null, bankAccountId: payOut ? state.bank : null, paymentReference: payOut ? 'OLDGOLD' : null, note: 'Exchange of old gold', lines });
  await sales('POST', `old-gold/${draft.id}/post`, { rowVersion: draft.rowVersion });
  await settled('old-gold', draft.id, (d) => d.status === 'Posted' && d.accountingStatus === 'Posted');
}

async function bookOrder(date, [customer, category, weight, days, advance]) {
  const draft = await sales('POST', 'orders', {
    unitId: state.units.KOC, customerId: state.customers[customer].id, orderType: 'Custom', bookingDate: date, promisedDate: addDays(date, days), karigarId: null, rateOption: 'Unfixed', note: 'Made to order',
    lines: [{ description: `Custom ${category.toLowerCase()}`, categoryId: state.categories[category], purityId: state.purities['22K'], estGrossWeight: weight, estNetWeight: weight, pieces: 1 }],
  });
  await sales('POST', `orders/${draft.id}/confirm`, { rowVersion: draft.rowVersion, advance: { amount: advance, mode: 'Upi', bankAccountId: state.bank, reference: 'ADVANCE' } });
}

/** Orders by position from the last business day: the first ones are overdue today. */
const ORDERS = { 11: [1, 'NECKLACE', 28, 21, 90000], 10: [4, 'BANGLE', 16, 14, 50000], 9: [8, 'NECKLACE', 34, 12, 120000], 6: [2, 'EARRING', 8, 25, 25000], 4: [6, 'NECKLACE', 42, 40, 150000], 2: [10, 'BANGLE', 22, 30, 60000], 1: [7, 'RING', 6, 18, 20000] };

/**
 * Business days (by position from the last one) on which a piece comes back. Only days inside the 30-day return window: the
 * approval answer may be handled by the regular Sales service, which checks the window against the real date.
 */
const RETURN_DAYS = [8, 2];

export async function salesSession(date) {
  const random = createRandom(dayNumber(date));
  const fromEnd = sessionDates().length - 1 - sessionDates().indexOf(date);
  const part = (name, action) => once(`${date} ${name}`, action);
  await part('invoices', async () => {
    const invoices = await planInvoices(plan().find(([d]) => d === date)[1], random);
    saveState();
    const posted = await each(invoices, postInvoice, 3);
    if (RETURN_DAYS.includes(fromEnd) && posted[0]) await returnPiece(posted[0]);
  });
  await part('receipts', () => collectReceipts(date, random));
  if (fromEnd % 9 === 3) await part('old gold paid out', () => buyOldGold(state.customers[1], 'PayOut', 12.4));
  if (fromEnd % 9 === 5) await part('old gold as credit', () => buyOldGold(state.customers[4], 'MetalCredit', 18.6));
  if (ORDERS[fromEnd]) await part('order', () => bookOrder(date, ORDERS[fromEnd]));
}

/** Runs a part of a business day once, so that a day that stopped half-way continues instead of repeating its documents. */
async function once(key, action) {
  if (state.done[key]) return;
  await action();
  state.done[key] = true;
  saveState();
}
