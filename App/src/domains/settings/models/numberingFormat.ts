/**
 * Numbering formats (ConfigurationSettings.md §1.1), the same rules as the Configuration service's NumberingFormat:
 * tokens {TYPE} {FY} {FY:yy-yy} {YYYY} {MM} {BRANCH} and exactly one {SEQ:n} (n = 3–10); literals only letters, digits, '-', '/'
 * and '_'. The server checks again; this gives the user immediate feedback and the live preview.
 */
export const NUMBERING_FORMAT_MAX_LENGTH = 100;
const TOKENS = new Set(['TYPE', 'FY', 'FY:yy-yy', 'YYYY', 'MM', 'BRANCH']);
const LITERAL = /^[A-Za-z0-9/_-]+$/;
const SEQUENCE = /^SEQ:([0-9]{1,2})$/;

interface Part {
  readonly text: string;
  readonly token: string | null;
}

function split(format: string): Part[] {
  const parts: Part[] = [];
  let position = 0;
  while (position < format.length) {
    const open = format.indexOf('{', position);
    const close = open < 0 ? -1 : format.indexOf('}', open);
    if (open < 0 || close < 0) {
      parts.push({ text: format.slice(position), token: null });
      break;
    }
    if (open > position) parts.push({ text: format.slice(position, open), token: null });
    parts.push({ text: format.slice(open, close + 1), token: format.slice(open + 1, close) });
    position = close + 1;
  }
  return parts;
}

function checkPart(part: Part): string | 'sequence' | null {
  if (part.token === null) {
    return LITERAL.test(part.text) ? null : `'${part.text}' contains characters other than letters, digits, '-', '/' and '_'`;
  }
  const sequence = SEQUENCE.exec(part.token);
  if (sequence) {
    const digits = Number(sequence[1]);
    return digits >= 3 && digits <= 10 ? 'sequence' : '{SEQ:n} needs n between 3 and 10';
  }
  return TOKENS.has(part.token) ? null : `unknown token {${part.token}}`;
}

/** The first broken rule, or null when the format is valid. */
export function checkNumberingFormat(format: string): string | null {
  if (!format.trim() || format.length > NUMBERING_FORMAT_MAX_LENGTH) return `the format must have 1-${NUMBERING_FORMAT_MAX_LENGTH} characters`;
  let sequences = 0;
  for (const part of split(format)) {
    const result = checkPart(part);
    if (result === 'sequence') sequences++;
    else if (result) return result;
  }
  return sequences === 1 ? null : 'exactly one {SEQ:n} token is required';
}

const EXAMPLE = { TYPE: 'JV', FY: '2026', 'FY:yy-yy': '26-27', YYYY: '2026', MM: '01', BRANCH: 'HQ' } as const;

/** An example number for a valid format (same example values as the server: JV, 2026, 26-27, 01, HQ, sequence 1). */
export function previewNumberingFormat(format: string): string {
  return split(format).map((part) => {
    if (part.token === null) return part.text;
    const digits = SEQUENCE.exec(part.token)?.[1];
    return digits ? '1'.padStart(Number(digits), '0') : EXAMPLE[part.token as keyof typeof EXAMPLE];
  }).join('');
}
