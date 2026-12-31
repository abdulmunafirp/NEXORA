// NEXORA product brochure - minimal Microsoft Edge driver (DevTools protocol), no packages needed.
// Author: admin@nexroa.com - Copyright (c) 2026 NEXORA
import { spawn } from 'node:child_process';
import { existsSync, mkdtempSync, rmSync } from 'node:fs';
import { tmpdir } from 'node:os';
import path from 'node:path';

const EDGE = [process.env.BROCHURE_BROWSER, 'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe', 'C:/Program Files/Microsoft/Edge/Application/msedge.exe',
  'C:/Program Files/Google/Chrome/Application/chrome.exe'].find((p) => p && existsSync(p));
export const sleep = (ms) => new Promise((r) => setTimeout(r, ms));

export async function launch() {
  if (!EDGE) throw new Error('Edge or Chrome not found; set BROCHURE_BROWSER.');
  const profile = mkdtempSync(path.join(tmpdir(), 'nexora-brochure-'));
  const proc = spawn(EDGE, ['--headless=new', '--remote-debugging-port=0', `--user-data-dir=${profile}`, '--no-first-run', '--hide-scrollbars', '--force-color-profile=srgb', '--allow-file-access-from-files', 'about:blank'],
    { stdio: ['ignore', 'ignore', 'pipe'] });
  const endpoint = await new Promise((resolve, reject) => {
    let text = '';
    proc.stderr.on('data', (d) => { text += d; const m = /ws:\/\/\S+/.exec(text); if (m) resolve(m[0]); });
    setTimeout(() => reject(new Error('The browser did not start.')), 20000);
  });
  const ws = new WebSocket(endpoint);
  await new Promise((r, j) => { ws.onopen = r; ws.onerror = j; });
  let next = 0; const pending = new Map(); const listeners = new Set();
  ws.onmessage = ({ data }) => {
    const m = JSON.parse(data);
    if (m.id) { const p = pending.get(m.id); pending.delete(m.id); if (m.error) p.reject(new Error(`${p.method}: ${m.error.message}`)); else p.resolve(m.result); } else listeners.forEach((l) => l(m));
  };
  const send = (method, params = {}, sessionId) => new Promise((resolve, reject) => { const id = ++next; pending.set(id, { resolve, reject, method }); ws.send(JSON.stringify({ id, method, params, sessionId })); });
  const close = async () => { await send('Browser.close').catch(() => {}); ws.close(); await sleep(600); try { rmSync(profile, { recursive: true, force: true, maxRetries: 5, retryDelay: 200 }); } catch { /* temp folder */ } };

  async function newPage({ width = 1440, height = 900, scale = 2 } = {}) {
    const { targetId } = await send('Target.createTarget', { url: 'about:blank' });
    const { sessionId } = await send('Target.attachToTarget', { targetId, flatten: true });
    const s = (method, params) => send(method, params, sessionId);
    await Promise.all([s('Page.enable'), s('Runtime.enable'), s('Network.enable')]);
    const size = (w, h, k = scale, mobile = false) => s('Emulation.setDeviceMetricsOverride', { width: w, height: h, deviceScaleFactor: k, mobile });
    await size(width, height);
    const page = {
      s, size,
      on: (method, handler) => listeners.add((m) => { if (m.sessionId === sessionId && m.method === method) handler(m.params); }),
      async eval(code) { const r = await s('Runtime.evaluate', { expression: code, awaitPromise: true, returnByValue: true }); if (r.exceptionDetails) throw new Error(r.exceptionDetails.exception?.description ?? 'eval failed'); return r.result.value; },
      async goto(url) { await s('Page.navigate', { url }); await page.until('document.readyState === "complete"', 20000); },
      async until(code, ms = 15000) { const end = Date.now() + ms; while (Date.now() < end) { try { if (await page.eval(`!!(${code})`)) return true; } catch { /* navigating */ } await sleep(120); } return false; },
      async idle(quiet = 600, ms = 15000) { // no loading indicator for `quiet` ms
        const end = Date.now() + ms; let since = Date.now();
        while (Date.now() < end) { const busy = await page.eval('!!document.querySelector(".ant-skeleton-active,.ant-spin-spinning,.ant-btn-loading")').catch(() => true); if (busy) since = Date.now(); if (Date.now() - since > quiet) return true; await sleep(100); }
        return false;
      },
      async click(x, y) { for (const type of ['mousePressed', 'mouseReleased']) await s('Input.dispatchMouseEvent', { type, x, y, button: 'left', clickCount: 1 }); },
      /** Clicks the first visible element matching the selector whose text matches the pattern. */
      async press(selector, pattern = '') {
        const at = await page.eval(`(() => { const re = new RegExp(${JSON.stringify(pattern)}, 'i'); const e = [...document.querySelectorAll(${JSON.stringify(selector)})].find((n) => n.offsetParent && re.test(n.innerText ?? '')); if (!e) return null; e.scrollIntoView({ block: 'nearest' }); const r = e.getBoundingClientRect(); return [r.x + r.width / 2, r.y + r.height / 2]; })()`);
        if (!at) return false; await page.click(...at); return true;
      },
      async type(text) { await s('Input.insertText', { text }); },
      async shot(clip) { const r = await s('Page.captureScreenshot', { format: 'png', ...(clip ? { clip: { scale: 1, ...clip } } : {}) }); return Buffer.from(r.data, 'base64'); },
    };
    return page;
  }
  return { newPage, close };
}
