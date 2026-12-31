// NEXORA demo data - shared helpers: credentials, API client, resumable state, the back-dated Sales instance.
// Author: admin@nexroa.com - Copyright (c) 2026 NEXORA
import { execFileSync, spawn } from 'node:child_process';
import { randomBytes } from 'node:crypto';
import { existsSync, mkdirSync, openSync, readFileSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

export const REPO = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..', '..');
const STATE_DIR = path.join(process.env.LOCALAPPDATA ?? '', 'Nexora', 'local-dev');
const STATE_FILE = path.join(STATE_DIR, 'demo-data-state.json');
const WORK_DIR = path.join(tmpdir(), 'nexora-demo-data');
const SALES_PROJECT = path.join(REPO, 'Api', 'src', 'Services', 'Sales', 'Nexora.Sales.Api');

// Local development ports (docs/implementation/Local_Development_Setup.md); loopback only.
const host = (port) => `http://localhost:${port}`;
const HISTORY_PORT = 7243;
export const URLS = {
  identity: host(7111), users: host(7121), config: host(7141), accounts: host(7151), engine: host(7161), workflow: host(7171),
  reports: host(7181), documents: host(7201), parties: host(7211), inventory: host(7221), purchasing: host(7231), sales: host(7241),
};

export const sleep = (ms) => new Promise((resolve) => setTimeout(resolve, ms));
export const round2 = (value) => Math.round((value + Number.EPSILON) * 100) / 100;
export const log = (text) => console.log(`${new Date().toISOString().slice(11, 19)}  ${text}`);

// ---- State: what was already created, so an interrupted run continues --------------------------------------------------
export const state = existsSync(STATE_FILE) ? JSON.parse(readFileSync(STATE_FILE, 'utf8')) : { done: {} };
export const saveState = () => { mkdirSync(STATE_DIR, { recursive: true }); writeFileSync(STATE_FILE, JSON.stringify(state, null, 1)); };

/** Runs a named step once; a later run skips it. */
export async function step(name, action) {
  if (state.done[name]) return;
  const started = Date.now();
  await action();
  state.done[name] = true;
  saveState();
  log(`${name} (${((Date.now() - started) / 1000).toFixed(1)} s)`);
}

// ---- Sign-in: the administrator creates the company and the demo manager; the demo manager does the rest ---------------------
const CREDENTIALS_FILE = path.join(STATE_DIR, 'credentials.json');
const PASSWORD_KEYS = { admin: 'BootstrapAdminPassword', 'nxj.manager': 'DemoManagerPassword' };
const session = { token: null, issued: 0, username: null };
const readCredentials = () => JSON.parse(readFileSync(CREDENTIALS_FILE, 'utf8').replace(/^\uFEFF/, ''));

async function authPost(route, body) {
  const response = await fetch(`${URLS.identity}/api/auth/${route}`, { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(body) });
  const json = await response.json().catch(() => null);
  if (!response.ok) throw new Error(`auth ${route}: ${response.status} ${json?.errors?.[0]?.code ?? ''}`);
  return json.data;
}

export async function signIn(username = session.username) {
  const password = readCredentials()[PASSWORD_KEYS[username]];
  if (!password) throw new Error(`${PASSWORD_KEYS[username]} is not in the local credential store (${CREDENTIALS_FILE}).`);
  const data = await authPost('login', { username, password });
  Object.assign(session, { token: data.accessToken, issued: Date.now(), username });
}

/** Replaces a temporary password with a generated one, kept in the local credential store like the other local passwords. */
export async function firstPassword(username, temporary) {
  const password = `${randomBytes(12).toString('base64url').replace(/[-_]/g, 'k')}aZ7!`;
  writeFileSync(CREDENTIALS_FILE, JSON.stringify({ ...readCredentials(), [PASSWORD_KEYS[username]]: password }, null, 4));
  await authPost('change-password', { username, currentPassword: temporary, newPassword: password, confirmPassword: password });
}

// ---- API client ------------------------------------------------------------------------------------------------------
const TOKEN_LIFE_MS = 10 * 60 * 1000;

/** Calls a service; returns `data`. Any answer outside 2xx is an error naming the call. 503 / 429 are retried. */
export async function api(service, method, route, body) {
  if (Date.now() - session.issued > TOKEN_LIFE_MS) await signIn();
  for (let attempt = 1; ; attempt += 1) {
    const isForm = body instanceof FormData;
    const response = await fetch(`${URLS[service]}/api/v1/${route}`, {
      method,
      headers: { Authorization: `Bearer ${session.token}`, ...(body && !isForm ? { 'Content-Type': 'application/json' } : {}) },
      body: isForm ? body : body && JSON.stringify(body),
      signal: AbortSignal.timeout(30_000),
    });
    const text = await response.text();
    if (response.ok) return text ? JSON.parse(text).data : null;
    if ((response.status === 503 || response.status === 429) && attempt < 15) { await sleep(1500); continue; }
    throw new Error(`${method} ${service}/${route}: ${response.status} ${text.slice(0, 700)}`);
  }
}

export async function waitFor(what, test, seconds = 120) {
  const deadline = Date.now() + seconds * 1000;
  let last;
  while (Date.now() < deadline) {
    last = await test();
    if (last) return last;
    await sleep(400);
  }
  throw new Error(`Timed out after ${seconds} s waiting for ${what}`);
}

/** Runs the action for every item with a small number of parallel workers; keeps the order of the results. */
export async function each(items, action, workers = 4) {
  const results = [];
  let next = 0;
  await Promise.all(Array.from({ length: Math.min(workers, items.length) }, async () => {
    while (next < items.length) { const i = next; next += 1; results[i] = await action(items[i], i); }
  }));
  return results;
}

// ---- Dates (company time zone Asia/Kolkata) ----------------------------------------------------------------------------
export const today = () => new Intl.DateTimeFormat('en-CA', { timeZone: 'Asia/Kolkata' }).format(new Date());
export const dayNumber = (date) => Date.parse(`${date}T00:00:00Z`) / 86_400_000;
export const addDays = (date, days) => new Date((dayNumber(date) + days) * 86_400_000).toISOString().slice(0, 10);

/** Seeded generator: the same demo data on every machine. */
export function createRandom(seed) {
  let s = seed;
  const next = () => { s = (s * 1664525 + 1013904223) % 4294967296; return s / 4294967296; };
  return { next, between: (a, b) => a + next() * (b - a), int: (a, b) => Math.floor(a + next() * (b - a + 1)), pick: (list) => list[Math.floor(next() * list.length)] };
}

/** A well-formed, invented GSTIN of a state (check character computed). */
export function gstin(stateCode, pan) {
  const alphabet = '0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ';
  const first = `${stateCode}${pan}1Z`;
  const sum = [...first].reduce((total, c, i) => { const p = alphabet.indexOf(c) * (i % 2 === 0 ? 1 : 2); return total + Math.floor(p / 36) + (p % 36); }, 0);
  return first + alphabet[(36 - (sum % 36)) % 36];
}

// ---- Back-dated Sales instance ------------------------------------------------------------------------------------------
/** Builds the Sales service into a separate folder, so running services and their files are not touched. */
export function buildSales() {
  mkdirSync(WORK_DIR, { recursive: true });
  execFileSync('dotnet', ['build', SALES_PROJECT, '-nologo', '-v', 'q', '--artifacts-path', path.join(WORK_DIR, 'build')], { stdio: 'inherit' });
}

/**
 * Runs `action` against a second Sales instance whose business date is `date` (Development-only Sales:Testing:ClockOffsetDays);
 * for today the running Sales service is used. The instance is always stopped again.
 */
export async function onBusinessDate(date, action) {
  const offset = dayNumber(date) - dayNumber(today());
  if (offset === 0) return action();
  const regular = URLS.sales;
  const out = openSync(path.join(WORK_DIR, 'sales-history.log'), 'a');
  const child = spawn(path.join(WORK_DIR, 'build', 'bin', 'Nexora.Sales.Api', 'debug', 'Nexora.Sales.Api.exe'), ['--contentRoot', SALES_PROJECT], {
    cwd: SALES_PROJECT, windowsHide: true, stdio: ['ignore', out, out],
    env: { ...process.env, ASPNETCORE_ENVIRONMENT: 'Development', Kestrel__Endpoints__Http__Url: host(HISTORY_PORT), Kestrel__Endpoints__Grpc__Url: host(HISTORY_PORT + 1), Sales__Testing__ClockOffsetDays: String(offset) },
  });
  try {
    await waitFor(`the Sales instance of ${date}`, async () => {
      if (child.exitCode !== null) throw new Error(`The Sales instance stopped (exit ${child.exitCode}); see ${WORK_DIR}\\sales-history.log`);
      return fetch(`${host(HISTORY_PORT)}/health/ready`).then((r) => r.ok, () => false);
    }, 90);
    URLS.sales = host(HISTORY_PORT);
    return await action();
  } finally {
    URLS.sales = regular;
    child.kill();
    await waitFor('the Sales instance to stop', async () => child.exitCode !== null || child.signalCode !== null, 20);
  }
}
