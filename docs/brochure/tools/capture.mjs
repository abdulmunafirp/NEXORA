// NEXORA product brochure - takes the screenshots of the running application into screenshots/.
//   node tools/capture.mjs                 all shots
//   node tools/capture.mjs dashboard stock only the shots whose name starts with one of these words
// To show a new module, add a line to SHOTS. Author: admin@nexroa.com - Copyright (c) 2026 NEXORA
import { mkdirSync, writeFileSync } from 'node:fs';
import path from 'node:path';
import { openPages, ROOT } from './session.mjs';
import { sleep } from './browser.mjs';

const OUT = path.join(ROOT, 'screenshots');
const row = (text) => ['tbody tr.ant-table-row', text];
const RUN = ['button', '^Run$'];

/** name, route, width x height of the window, what to click first, and the area: page | main (without menu) | drawer | card */
const SHOTS = [
  { name: 'dashboard', route: '/', w: 1440, h: 900 },
  { name: 'dashboard-full', route: '/', w: 1440, h: 3600, area: 'main' },
  { name: 'dashboard-phone', route: '/', w: 390, h: 844, phone: true },
  { name: 'board-rates', route: '/inventory/board-rates', w: 1240, h: 560, area: 'main' },
  { name: 'categories', route: '/inventory/categories', w: 1700, h: 900, area: 'main' },
  { name: 'stock', route: '/inventory/stock', w: 1800, h: 900 },
  { name: 'stock-summary-tab', route: '/inventory/stock', press: [['[role=tab]', '^Summary$']], w: 1440, h: 900, area: 'main' },
  { name: 'customers', route: '/masters/customers', w: 1440, h: 820 },
  { name: 'orders', route: '/sales/orders', w: 1500, h: 700, area: 'main' },
  { name: 'order-card', route: '/sales/orders', press: [row('Joseph|Priya')], w: 1440, h: 1300, area: 'drawer' },
  { name: 'invoices', route: '/sales/invoices', w: 1760, h: 900 },
  { name: 'invoice-card', route: '/sales/invoices', press: [row('Joseph')], w: 1440, h: 1000, area: 'drawer' },
  { name: 'receipts', route: '/sales/receipts', w: 1440, h: 900, area: 'main' },
  { name: 'old-gold', route: '/sales/old-gold', w: 1500, h: 640, area: 'main' },
  { name: 'old-gold-card', route: '/sales/old-gold', press: [row('Joseph')], w: 1440, h: 1000, area: 'drawer' },
  { name: 'bills', route: '/purchasing/bills', w: 1720, h: 860 },
  { name: 'bill-card', route: '/purchasing/bills', press: [row('')], w: 1440, h: 1000, area: 'drawer' },
  { name: 'job-work', route: '/purchasing/job-work', w: 1440, h: 620, area: 'main' },
  { name: 'karigar-metal', route: '/purchasing/karigar-metal', w: 1300, h: 560, area: 'main' },
  { name: 'chart-of-accounts', route: '/accounts/chart', press: [['.ant-tree-title', '^1012']], w: 1440, h: 900 },
  { name: 'approvals', route: '/accounts/approvals', w: 1440, h: 560, area: 'main' },
  { name: 'periods', route: '/accounts/periods', w: 1300, h: 900, area: 'main' },
  { name: 'tax-codes', route: '/accounts/tax-codes', w: 1300, h: 760, area: 'main' },
  { name: 'bank-accounts', route: '/accounts/bank-accounts', w: 1500, h: 520, area: 'main' },
  { name: 'trial-balance', route: '/reports/trial-balance', press: [RUN], w: 1440, h: 900 },
  { name: 'profit-and-loss', route: '/reports/profit-and-loss', press: [RUN], w: 1300, h: 1000, area: 'main' },
  { name: 'balance-sheet', route: '/reports/balance-sheet', press: [RUN], w: 1300, h: 1100, area: 'main' },
  { name: 'cash-flow', route: '/reports/cash-flow', press: [RUN], w: 1300, h: 1000, area: 'main' },
  { name: 'receivable-ageing', route: '/reports/receivable-ageing', press: [RUN], w: 1700, h: 900, area: 'main' },
  { name: 'sales-register', route: '/reports/sales-register', press: [RUN], w: 1700, h: 960, area: 'main' },
  { name: 'gst-summary', route: '/reports/gst-summary', press: [RUN], w: 1440, h: 1000, area: 'main' },
  { name: 'order-book', route: '/reports/order-book', press: [RUN], w: 1560, h: 780, area: 'main' },
  { name: 'stock-summary', route: '/reports/stock-summary', press: [RUN], w: 1600, h: 900, area: 'main' },
  { name: 'templates', route: '/administration/notification-templates', w: 1440, h: 860, area: 'main' },
];

const AREAS = {
  main: '(() => { const m = document.querySelector("main") ?? document.body; const r = m.getBoundingClientRect(); return { x: r.x, y: Math.max(r.y, 0), width: r.width, height: innerHeight - Math.max(r.y, 0) - 34 }; })()',
  drawer: '(() => { const r = [...document.querySelectorAll(".ant-drawer-content-wrapper, .ant-drawer-section")].map((e) => e.getBoundingClientRect()).filter((b) => b.width > 100 && b.x < innerWidth - 100).at(-1); return r && { x: r.x, y: r.y, width: r.width, height: Math.min(r.height, innerHeight) }; })()',
};

const wanted = process.argv.slice(2);
const queue = SHOTS.filter((s) => wanted.length === 0 || wanted.some((w) => s.name.startsWith(w)));
mkdirSync(OUT, { recursive: true });
const { pages, close } = await openPages(Math.min(5, queue.length), { scale: 2 });
const failed = [];
await Promise.all(pages.map(async (page) => {
  for (let shot = queue.shift(); shot; shot = queue.shift()) {
    try {
      await page.size(shot.w, shot.h, shot.phone ? 3 : 2, Boolean(shot.phone));
      await page.open('/profile'); await page.open(shot.route);
      if (!await page.until('!/^My profile/m.test(document.querySelector("main")?.innerText ?? "My profile")', 15000)) throw new Error('page did not open');
      await page.settle();
      for (const [selector, text] of shot.press ?? []) {
        if (!await page.until(`[...document.querySelectorAll(${JSON.stringify(selector)})].some((n) => n.offsetParent && new RegExp(${JSON.stringify(text)}, 'i').test(n.innerText))`, 10000)) throw new Error(`"${text}" not found`);
        await sleep(500); await page.press(selector, text); await page.settle();
      }
      await page.eval('document.activeElement?.blur()'); await page.s('Input.dispatchMouseEvent', { type: 'mouseMoved', x: 5, y: 5 });
      await sleep(900); // charts finish drawing
      const clip = AREAS[shot.area] ? await page.eval(AREAS[shot.area]) : undefined;
      if (AREAS[shot.area] && !clip) throw new Error(`no ${shot.area} on the page`);
      const { data } = await page.s('Page.captureScreenshot', { format: 'jpeg', quality: 92, ...(clip ? { clip: { ...clip, scale: 1 } } : {}) });
      writeFileSync(path.join(OUT, `${shot.name}.jpg`), Buffer.from(data, 'base64'));
    } catch (error) { failed.push(`${shot.name}: ${error.message}`); }
  }
}));
await close();
console.log(failed.length ? `Failed:\n${failed.join('\n')}` : 'All shots taken.');
process.exitCode = failed.length ? 1 : 0;
