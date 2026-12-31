// NEXORA product brochure - signed-in browser pages on the running application, using the invented demo company only.
// Author: admin@nexroa.com - Copyright (c) 2026 NEXORA
import { readFileSync } from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { launch, sleep } from './browser.mjs';

export const ROOT = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const APP = process.env.BROCHURE_APP_URL ?? 'http://localhost:7001';
const USER = 'nxj.manager'; // demo company NEXORA Jewellers (Demo), tools/demo-data/README.md
const MARK = readFileSync(path.join(ROOT, 'assets', 'nexora-mark.svg')).toString('base64');

function password() {
  const file = path.join(process.env.LOCALAPPDATA, 'Nexora', 'local-dev', 'credentials.json');
  const value = JSON.parse(readFileSync(file, 'utf8').replace(/^\uFEFF/, '')).DemoManagerPassword;
  if (!value) throw new Error('DemoManagerPassword is missing: run tools/demo-data/seed-demo-data.mjs first.');
  return value;
}

/** The logo of an installation is a replaceable file; for the brochure it is answered with the NEXORA mark. */
async function brand(page) {
  await page.s('Fetch.enable', { patterns: [{ urlPattern: '*/branding/yoa-owl.webp*' }, { urlPattern: '*/branding/yoa-gold.webp*' }] });
  page.on('Fetch.requestPaused', ({ requestId }) => void page.s('Fetch.fulfillRequest', { requestId, responseCode: 200, responseHeaders: [{ name: 'Content-Type', value: 'image/svg+xml' }], body: MARK }).catch(() => {}));
}

export async function openPages(count, options) {
  const browser = await launch();
  try {
    const pages = [];
    for (let i = 0; i < count; i += 1) { // one after the other: each new page renews the shared session
      const page = await browser.newPage(options);
      await brand(page);
      const open = new Map(); let last = Date.now();
      page.on('Network.requestWillBeSent', ({ requestId, type, request }) => { if (type !== 'EventSource' && type !== 'WebSocket') { open.set(requestId, request.url); last = Date.now(); } });
      for (const event of ['Network.loadingFinished', 'Network.loadingFailed']) page.on(event, ({ requestId }) => { open.delete(requestId); last = Date.now(); });
      /** Waits until nothing was requested for a moment and no loading indicator is left. */
      page.settle = async (quiet = 450, limit = 12000) => {
        await sleep(200); const end = Date.now() + limit;
        while (Date.now() < end && (open.size > 0 || Date.now() - last < quiet)) await sleep(80);
        if (process.env.BROCHURE_DEBUG && Date.now() >= end) console.log('still waiting for', [...open.values()].slice(0, 4));
        await page.idle(300, Math.max(1000, end - Date.now()));
      };
      if (i === 0) {
        await page.goto(`${APP}/login`);
        if (!await page.until('document.querySelector("input[type=password]")', 40000)) throw new Error(`No sign-in page on ${APP}.`);
        await page.eval('document.querySelector("#username,input[type=text]").focus()'); await page.type(USER);
        await page.eval('document.querySelector("input[type=password]").focus()'); await page.type(password());
        await page.press('button', '^Sign In$');
        if (!await page.until('location.pathname !== "/login"', 30000)) throw new Error('Sign-in failed.');
      } else await page.goto(`${APP}/profile`);
      await page.until('document.querySelector("nav,aside")', 20000);
      /** Client-side navigation keeps the session of the tab. */
      page.open = async (route) => {
        await page.eval(`history.pushState({}, '', ${JSON.stringify(route)}); dispatchEvent(new PopStateEvent('popstate')); 1`);
        await page.settle();
      };
      pages.push(page);
    }
    return { pages, close: browser.close };
  } catch (error) { await browser.close(); throw error; }
}
