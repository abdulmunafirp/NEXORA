/*
 * Scenario checks of the automatic control-account selection on receipt / payment vouchers
 * (App/src/domains/accounts/models/voucherPartyLine.ts, next_step.md 2026-11-25). Run by ControlAccounts.Tests.ps1
 * (VP-01..VP-08): the shipped module is compiled with the App's own TypeScript and driven through the same calls the
 * voucher editor makes (party chosen, changed, cleared; manual edits; several lines; a loaded voucher).
 * Prints one JSON object { results: [{ id, ok, message }] }.
 *
 * Author: admin@nexroa.com
 * Copyright: (c) 2026 NEXORA
 */
import { mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { createRequire } from 'node:module';
import { tmpdir } from 'node:os';
import { join, resolve } from 'node:path';
import { pathToFileURL } from 'node:url';
import assert from 'node:assert/strict';

const appRoot = resolve(process.argv[2] ?? join(import.meta.dirname, '..', '..', 'App'));
const ts = createRequire(join(appRoot, 'package.json'))('typescript');
const source = readFileSync(join(appRoot, 'src', 'domains', 'accounts', 'models', 'voucherPartyLine.ts'), 'utf8');
const js = ts.transpileModule(source, { compilerOptions: { module: ts.ModuleKind.ESNext, target: ts.ScriptTarget.ES2022, verbatimModuleSyntax: false } }).outputText;
const dir = mkdtempSync(join(tmpdir(), 'nexora-vp-'));
const file = join(dir, 'voucherPartyLine.mjs');
writeFileSync(file, js);
const { applyPartyToLines, controlKindOf, lineAccountsFor } = await import(pathToFileURL(file).href);
rmSync(dir, { recursive: true, force: true });

// ---- Fixtures ---------------------------------------------------------------------------------------------------------
const accounts = [
  { id: 'AR1', code: '1121', name: 'Trade receivables', controlKind: 'Receivable' },
  { id: 'AR2', code: '1129', name: 'Other receivables', controlKind: 'Receivable' },
  { id: 'AP1', code: '2111', name: 'Trade payables', controlKind: 'Payable' },
  { id: 'SALES', code: '4100', name: 'Sales', controlKind: null },
  { id: 'RENT', code: '6200', name: 'Rent', controlKind: null },
];
const party = (id, partyType, receivableAccountId, payableAccountId) =>
  ({ id, code: id, name: `Party ${id}`, partyType, receivableAccountId, payableAccountId, receivableAccountIds: receivableAccountId ? [receivableAccountId] : [], payableAccountIds: payableAccountId ? [payableAccountId] : [] });
const C1 = party('C1', 'Customer', 'AR1', null);
const C2 = { ...party('C2', 'Customer', 'AR2', null), receivableAccountIds: ['AR2', 'AR1'] };
const S1 = party('S1', 'Supplier', null, 'AP1');
const B1 = party('B1', 'Both', 'AR1', 'AP1');
const NOACC = party('C9', 'Customer', null, null);
const STALE = party('C8', 'Customer', 'GONE', null);

let seed = 0;
const newLine = () => ({ key: `n${++seed}`, ledgerAccountId: null, organizationUnitId: null, debit: null, credit: null, description: '', partyId: null, documentRef: '', dueDate: null });
const line = (values) => ({ ...newLine(), ...values });

/** Runs a sequence of editor actions like useVoucherEditor does: party choice through applyPartyToLines, edits in between. */
function editor(type, lines) {
  const state = { lines, systemLine: null, notice: null };
  return {
    state,
    choose(p) {
      const r = applyPartyToLines({ type, lines: state.lines, systemLine: state.systemLine, party: p, accounts, newLine });
      if (!r.changed) assert.equal(r.lines, state.lines, 'unchanged result keeps the same lines');
      Object.assign(state, { lines: r.lines, systemLine: r.systemLine, notice: r.notice });
      return r;
    },
    edit(key, values) { state.lines = state.lines.map((l) => (l.key === key ? { ...l, ...values } : l)); },
    add(values = {}) { const l = line(values); state.lines = [...state.lines, l]; return l.key; },
  };
}

const results = [];
function scenario(id, fn) {
  try { fn(); results.push({ id, ok: true, message: 'passed' }); } catch (e) { results.push({ id, ok: false, message: String(e?.message ?? e) }); }
}

// ---- Scenarios ----------------------------------------------------------------------------------------------------------
scenario('VP-01', () => {
  // New receipt (two empty rows): choosing a customer fills the first empty row with the default receivable account and
  // the customer; no amount is set. A new payment with a supplier fills the default payable account.
  const r = editor('Receipt', [newLine(), newLine()]);
  r.choose(C1);
  assert.equal(r.state.lines.length, 2);
  assert.deepEqual([r.state.lines[0].ledgerAccountId, r.state.lines[0].partyId, r.state.lines[0].credit, r.state.lines[0].debit], ['AR1', 'C1', null, null]);
  assert.equal(r.state.lines[1].ledgerAccountId, null);
  assert.equal(r.state.notice, null);
  const p = editor('Payment', [newLine()]);
  p.choose(S1);
  assert.deepEqual([p.state.lines[0].ledgerAccountId, p.state.lines[0].partyId, p.state.lines[0].debit], ['AP1', 'S1', null]);
  const b = editor('Payment', [newLine()]);
  b.choose(B1);
  assert.equal(b.state.lines[0].ledgerAccountId, 'AP1', 'a party that is both gets the payable account on a payment');
  assert.equal(controlKindOf('Contra'), null);
});

scenario('VP-02', () => {
  // No empty line (all rows used): a new line is added; the user's rows stay as they are.
  const r = editor('Receipt', [line({ ledgerAccountId: 'SALES', credit: 50 })]);
  const before = r.state.lines[0];
  r.choose(C1);
  assert.equal(r.state.lines.length, 2);
  assert.equal(r.state.lines[0], before, 'manual line untouched');
  assert.deepEqual([r.state.lines[1].ledgerAccountId, r.state.lines[1].partyId], ['AR1', 'C1']);
  // An empty lines array also gets one line.
  const e = editor('Receipt', []);
  e.choose(C1);
  assert.equal(e.state.lines.length, 1);
});

scenario('VP-03', () => {
  // Party change: the system-filled line follows the new party (amount, description and invoice number typed by the user
  // stay); clearing the party removes only the values the system set.
  const r = editor('Receipt', [newLine()]);
  r.choose(C1);
  const key = r.state.lines[0].key;
  r.edit(key, { credit: 120, description: 'Invoice 7', documentRef: 'INV-7' });
  r.choose(C2);
  assert.equal(r.state.lines.length, 1);
  assert.deepEqual([r.state.lines[0].key, r.state.lines[0].ledgerAccountId, r.state.lines[0].partyId, r.state.lines[0].credit, r.state.lines[0].documentRef], [key, 'AR2', 'C2', 120, 'INV-7']);
  r.choose(null);
  assert.deepEqual([r.state.lines[0].ledgerAccountId, r.state.lines[0].partyId, r.state.lines[0].credit, r.state.lines[0].description], [null, null, 120, 'Invoice 7']);
  assert.equal(r.state.systemLine, null);
});

scenario('VP-04', () => {
  // Manual entries are never overwritten: after the user changes the account (or the party) of the filled line, a party
  // change leaves it alone and fills another line instead.
  const r = editor('Receipt', [newLine()]);
  r.choose(C1);
  const key = r.state.lines[0].key;
  r.edit(key, { ledgerAccountId: 'AR2', credit: 40 });
  r.choose(C2);
  assert.deepEqual([r.state.lines[0].ledgerAccountId, r.state.lines[0].partyId, r.state.lines[0].credit], ['AR2', 'C1', 40], 'edited line kept');
  assert.equal(r.state.lines.length, 2);
  assert.deepEqual([r.state.lines[1].ledgerAccountId, r.state.lines[1].partyId], ['AR2', 'C2']);
  // Party edited on the line by the user: also manual.
  const s = editor('Payment', [newLine()]);
  s.choose(S1);
  s.edit(s.state.lines[0].key, { partyId: 'B1' });
  s.choose(null);
  assert.deepEqual([s.state.lines[0].ledgerAccountId, s.state.lines[0].partyId], ['AP1', 'B1'], 'clearing the party keeps the manual line');
  // A manual line that already carries the party's account and party is not duplicated.
  const d = editor('Receipt', [line({ ledgerAccountId: 'AR1', partyId: 'C1', credit: 10 })]);
  const res = d.choose(C1);
  assert.equal(res.changed, false);
  assert.equal(d.state.lines.length, 1);
});

scenario('VP-05', () => {
  // Multiple lines / split: the user splits the receipt over several lines (amounts entered by hand); a later party change
  // updates only the filled line, the split lines the user added stay.
  const r = editor('Receipt', [newLine(), newLine()]);
  r.choose(C1);
  const filled = r.state.lines[0].key;
  r.edit(filled, { credit: 70 });
  r.edit(r.state.lines[1].key, { ledgerAccountId: 'AR1', partyId: 'C1', credit: 30, documentRef: 'INV-2' });
  r.add({ ledgerAccountId: 'SALES', credit: 5 });
  r.choose(B1);
  assert.equal(r.state.lines.length, 3);
  assert.deepEqual(r.state.lines.map((l) => [l.ledgerAccountId, l.partyId, l.credit]), [['AR1', 'B1', 70], ['AR1', 'C1', 30], ['SALES', null, 5]]);
  // Choosing the same party again changes nothing.
  assert.equal(r.choose(B1).changed, false);
});

scenario('VP-06', () => {
  // No valid control account: a clear message; nothing is filled; a previously filled line loses the system values.
  const r = editor('Receipt', [newLine()]);
  r.choose(NOACC);
  assert.match(r.state.notice, /has no receivable control account/);
  assert.equal(r.state.lines[0].ledgerAccountId, null);
  r.choose(C1);
  assert.equal(r.state.notice, null, 'message cleared once a valid party is chosen');
  r.choose(STALE);
  assert.match(r.state.notice, /inactive, does not allow postings or is no longer a receivable control account/);
  assert.deepEqual([r.state.lines[0].ledgerAccountId, r.state.lines[0].partyId], [null, null]);
  const p = editor('Payment', [newLine()]);
  p.choose(C1);
  assert.match(p.state.notice, /is not a supplier/);
  const q = editor('Receipt', [newLine()]);
  q.choose(S1);
  assert.match(q.state.notice, /is not a customer/);
});

scenario('VP-07', () => {
  // Editing an existing voucher: its lines count as entered by the user (no system line after loading). Choosing another
  // party keeps every loaded line and fills an empty row, or adds a line.
  const loaded = [line({ ledgerAccountId: 'AR1', partyId: 'C1', credit: 90, documentRef: 'INV-1' })];
  const r = editor('Receipt', loaded);
  r.choose(C2);
  assert.equal(r.state.lines[0], loaded[0], 'loaded line untouched');
  assert.deepEqual([r.state.lines.length, r.state.lines[1].ledgerAccountId, r.state.lines[1].partyId], [2, 'AR2', 'C2']);
  r.choose(null);
  assert.equal(r.state.lines[0], loaded[0], 'clearing the party keeps the loaded line');
});

scenario('VP-08', () => {
  // Contra vouchers are not affected.
  const lines = [newLine()];
  const res = applyPartyToLines({ type: 'Contra', lines, systemLine: null, party: C1, accounts, newLine });
  assert.equal(res.changed, false);
  assert.equal(res.lines, lines);
  assert.equal(res.notice, null);
});

scenario('VP-09', () => {
  // Account dropdown: with a party chosen, receivable / payable accounts are limited to the party's own accounts (default
  // first); other accounts stay; accounts already used on a line stay; no party or Contra -> all accounts.
  const ids = (list) => list.map((a) => a.id);
  assert.deepEqual(ids(lineAccountsFor('Receipt', C1, accounts)), ['AR1', 'SALES', 'RENT'], 'customer with one account');
  assert.deepEqual(ids(lineAccountsFor('Receipt', C2, accounts)), ['AR2', 'AR1', 'SALES', 'RENT'], 'customer with two accounts, default first');
  const both = { ...B1, receivableAccountIds: ['AR1'], payableAccountIds: ['AP1'] };
  assert.deepEqual(ids(lineAccountsFor('Payment', both, accounts)), ['AR1', 'AP1', 'SALES', 'RENT'], 'a party that is both keeps both kinds');
  assert.deepEqual(ids(lineAccountsFor('Payment', S1, accounts)), ['AP1', 'SALES', 'RENT'], 'supplier');
  assert.deepEqual(ids(lineAccountsFor('Receipt', C1, accounts, ['AR2', null])), ['AR1', 'AR2', 'SALES', 'RENT'], 'account already on a line kept');
  assert.equal(lineAccountsFor('Receipt', null, accounts), accounts, 'no party: all accounts');
  assert.equal(lineAccountsFor('Contra', C1, accounts), accounts, 'contra: all accounts');
});

process.stdout.write(JSON.stringify({ results }));
