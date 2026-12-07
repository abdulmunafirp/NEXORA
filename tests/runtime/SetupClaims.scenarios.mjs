/*
 * Scenario checks of how the web application reads access tokens (App/src/domains/authentication/models/accessToken.ts)
 * for the temporary setup account (TemporarySetupAccount.md, checkpoint C3). Run by Setup.Tests.ps1 (SA-C3-*): the
 * shipped module is compiled with the App's own TypeScript and given the real tokens of this run (the admin's and a
 * setup session's, from a JSON file { admin, setup }) plus crafted ones. Prints one JSON object { results: [{ id, ok, message }] }.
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
const tokens = JSON.parse(readFileSync(process.argv[3], 'utf8'));
const ts = createRequire(join(appRoot, 'package.json'))('typescript');
const source = readFileSync(join(appRoot, 'src', 'domains', 'authentication', 'models', 'accessToken.ts'), 'utf8');
const js = ts.transpileModule(source, { compilerOptions: { module: ts.ModuleKind.ESNext, target: ts.ScriptTarget.ES2022, verbatimModuleSyntax: false } }).outputText;
const dir = mkdtempSync(join(tmpdir(), 'nexora-sc-'));
const file = join(dir, 'accessToken.mjs');
writeFileSync(file, js);
const { readClaims, toSession } = await import(pathToFileURL(file).href);
rmSync(dir, { recursive: true, force: true });

const results = [];
function scenario(id, body) {
  try {
    body();
    results.push({ id, ok: true, message: 'ok' });
  } catch (error) {
    results.push({ id, ok: false, message: String(error?.message ?? error) });
  }
}

// Unsigned token with the given payload: the UI never checks signatures (the services do).
const b64 = (value) => Buffer.from(JSON.stringify(value)).toString('base64url');
const crafted = (payload) => `${b64({ alg: 'RS256', typ: 'at+jwt' })}.${b64(payload)}.signature`;
const base = { sub: '0198a7f0-0000-7000-8000-000000000001', sid: '0198a7f0-0000-7000-8000-000000000002', name: 'Setup RT', exp: Math.floor(Date.now() / 1000) + 600 };

scenario('SC-01', () => {
  // A normal token is read exactly as before: organisation present, not a setup session.
  const claims = readClaims(tokens.admin);
  assert.ok(claims, 'admin token readable');
  assert.ok(claims.organizationId.length > 0, 'organisation present');
  assert.equal(claims.setupSession, false, 'not a setup session');
});

scenario('SC-02', () => {
  // The real setup-session token of this run: readable, no organisation, setup session.
  const claims = readClaims(tokens.setup);
  assert.ok(claims, 'setup token readable');
  assert.equal(claims.organizationId, '', 'no organisation');
  assert.equal(claims.setupSession, true, 'setup session');
  assert.ok(toSession({ accessToken: tokens.setup, tokenType: 'Bearer', expiresIn: 900 }), 'a session is built from it');
});

scenario('SC-03', () => {
  // Unchanged rule: a token without 'org' and without the setup claim is unreadable (no session).
  assert.equal(readClaims(crafted(base)), null, 'no org, no setup claim');
  assert.equal(readClaims(crafted({ ...base, nexora_setup: 'false' })), null, 'setup claim not "true"');
  assert.equal(readClaims(crafted({ ...base, nexora_setup: true })), null, 'setup claim not a string');
});

scenario('SC-04', () => {
  // A token with an organisation is a normal session even if it also carried the setup claim.
  const claims = readClaims(crafted({ ...base, org: '0198a7f0-0000-7000-8000-000000000003', nexora_setup: 'true' }));
  assert.ok(claims, 'readable');
  assert.equal(claims.setupSession, false, 'organisation wins');
  assert.equal(readClaims(crafted({ ...base, nexora_setup: 'true', sub: undefined })), null, 'sub still required');
});

process.stdout.write(JSON.stringify({ results }));
