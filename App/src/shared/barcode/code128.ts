/**
 * Code 128 barcode (ISO/IEC 15417) as SVG for pdfmake and the screen (StockManagement.md §1.11, P4-Q21: no barcode
 * library, W14). Code set C is used for an even run of 4+ digits only (the whole text), code set B otherwise; the text
 * must be printable ASCII. Bars are drawn with whole modules; a quiet zone of 10 modules surrounds the symbol.
 */

/** Bar / space widths (in modules) of the symbol values 0–106; 106 is the stop pattern. */
const PATTERNS = [
  '212222', '222122', '222221', '121223', '121322', '131222', '122213', '122312', '132212', '221213', '221312', '231212', '112232', '122132', '122231', '113222',
  '123122', '123221', '223211', '221132', '221231', '213212', '223112', '312131', '311222', '321122', '321221', '312212', '322112', '322211', '212123', '212321',
  '232121', '111323', '131123', '131321', '112313', '132113', '132311', '211313', '231113', '231311', '112133', '112331', '132131', '113123', '113321', '133121',
  '313121', '211331', '231131', '213113', '213311', '213131', '311123', '311321', '331121', '312113', '312311', '332111', '314111', '221411', '431111', '111224',
  '111422', '121124', '121421', '141122', '141221', '112214', '112412', '122114', '122411', '142112', '142211', '241211', '221114', '413111', '241112', '134111',
  '111242', '121142', '121241', '114212', '124112', '124211', '411212', '421112', '421211', '212141', '214121', '412121', '111143', '111341', '131141', '114113',
  '114311', '411113', '411311', '113141', '114131', '311141', '411131', '211412', '211214', '211232', '2331112',
] as const;

const START_B = 104;
const START_C = 105;
const STOP = 106;
const QUIET_ZONE = 10;

/** The symbol values of the text: start code, data, check symbol, stop. */
export function code128Values(text: string): number[] {
  if (!text || ![...text].every((c) => c.charCodeAt(0) >= 32 && c.charCodeAt(0) <= 126)) {
    throw new Error('Code 128 B / C encodes printable ASCII text only.');
  }
  const numeric = /^\d+$/.test(text) && text.length >= 4 && text.length % 2 === 0;
  const data = numeric
    ? Array.from({ length: text.length / 2 }, (_, i) => Number(text.slice(i * 2, i * 2 + 2)))
    : [...text].map((c) => c.charCodeAt(0) - 32);
  const start = numeric ? START_C : START_B;
  const check = data.reduce((sum, value, i) => sum + value * (i + 1), start) % 103;
  return [start, ...data, check, STOP];
}

/** Module widths alternating bar, space, bar, …; the total is 11 per symbol plus 13 for the stop. */
export function code128Modules(text: string): number[] {
  return code128Values(text).flatMap((value) => [...PATTERNS[value]!].map(Number));
}

/** An SVG of the barcode, `height` units high, one unit per module (scale it with the SVG node's width). */
export function code128Svg(text: string, height = 40): string {
  const modules = code128Modules(text);
  let x = QUIET_ZONE;
  const bars: string[] = [];
  modules.forEach((width, i) => {
    if (i % 2 === 0) bars.push(`<rect x="${x}" y="0" width="${width}" height="${height}"/>`);
    x += width;
  });
  const total = x + QUIET_ZONE;
  return `<svg xmlns="http://www.w3.org/2000/svg" width="${total}" height="${height}" viewBox="0 0 ${total} ${height}" shape-rendering="crispEdges"><g fill="#000">${bars.join('')}</g></svg>`;
}
