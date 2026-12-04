/** Characters that make spreadsheet programs treat a cell as a formula (OWASP "CSV injection"). */
const FORMULA_PREFIX = /^[=+\-@\t\r]/;
const NEEDS_QUOTES = /[",\r\n]/;
const BYTE_ORDER_MARK = '﻿';

/**
 * One CSV cell: a leading formula character is neutralised with an apostrophe, and the cell is quoted (inner quotes
 * doubled) when it contains a comma, quote or line break (RFC 4180).
 */
export function csvCell(value: string): string {
  const safe = FORMULA_PREFIX.test(value) ? `'${value}` : value;
  return NEEDS_QUOTES.test(safe) ? `"${safe.replaceAll('"', '""')}"` : safe;
}

/**
 * A CSV file: header row plus data rows, CRLF line endings and a UTF-8 byte order mark so Excel shows accented and
 * non-Latin characters correctly.
 */
export function toCsv(headers: readonly string[], rows: readonly (readonly string[])[]): Blob {
  const lines = [headers, ...rows].map((cells) => cells.map(csvCell).join(','));
  return new Blob([BYTE_ORDER_MARK + lines.join('\r\n') + '\r\n'], { type: 'text/csv;charset=utf-8' });
}
