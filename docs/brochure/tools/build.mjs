// NEXORA product brochure - makes the PDF from src/brochure.html:  node tools/build.mjs
// Author: admin@nexroa.com - Copyright (c) 2026 NEXORA
import { writeFileSync } from 'node:fs';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';
import { launch } from './browser.mjs';

const ROOT = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const OUT = path.join(ROOT, 'NEXORA_Product_Brochure.pdf');
const browser = await launch();
try {
  const page = await browser.newPage({ width: 900, height: 1200, scale: 1 });
  await page.goto(pathToFileURL(path.join(ROOT, 'src', 'brochure.html')).href);
  const pages = await page.eval('window.READY');
  console.log('Free space above the footer (mm):', pages.map((p) => `${p.page}:${p.freeMm}`).join('  '));
  const tooLong = pages.filter((p) => p.freeMm < 0);
  if (tooLong.length > 0) { console.error(`Text runs over on page ${tooLong.map((p) => p.page).join(', ')}.`); process.exitCode = 1; }
  const { data } = await page.s('Page.printToPDF', { printBackground: true, preferCSSPageSize: true, generateTaggedPDF: true, generateDocumentOutline: true });
  // Document properties: the browser name is replaced in place (same length, so the file structure stays valid).
  const pdf = Buffer.from(data, 'base64').toString('latin1');
  const named = pdf.replace(/\/Creator \((?:[^()\\]|\\.)*\)/, (old) => '/Author (admin@nexroa.com) /Creator (NEXORA)'.padEnd(old.length, ' '));
  if (named.length !== pdf.length || named === pdf) throw new Error('The document properties could not be set.');
  writeFileSync(OUT, Buffer.from(named, 'latin1'));
  console.log(OUT);
} finally { await browser.close(); }
