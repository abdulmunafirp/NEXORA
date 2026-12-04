import { LINE_CODE_PATTERN, newLine, UNCLASSIFIED, type LayoutLine } from './layoutModels';
import type { ReportForm } from './reportModels';

/** A line with its depth in display order (parents before children, siblings by sort order). */
export interface OrderedLine {
  readonly line: LayoutLine;
  readonly depth: number;
}

const childrenOf = (lines: readonly LayoutLine[], parent: string | null) =>
  lines.filter((l) => (l.parentCode ?? null) === parent).sort((a, b) => a.sortOrder - b.sortOrder);

/** Depth-first display order; lines whose parent is missing are shown at the top level. */
export function orderedLines(lines: readonly LayoutLine[]): OrderedLine[] {
  const codes = new Set(lines.map((l) => l.code));
  const result: OrderedLine[] = [];
  const visit = (parent: string | null, depth: number, seen: Set<string>) => {
    for (const line of childrenOf(lines, parent)) {
      if (seen.has(line.code)) continue;
      seen.add(line.code);
      result.push({ line, depth });
      visit(line.code, depth + 1, seen);
    }
  };
  const seen = new Set<string>();
  visit(null, 1, seen);
  for (const orphan of lines.filter((l) => l.parentCode && !codes.has(l.parentCode) && !seen.has(l.code))) {
    seen.add(orphan.code);
    result.push({ line: orphan, depth: 1 });
    visit(orphan.code, 2, seen);
  }
  return result;
}

/** Sort orders 10, 20, 30 … per parent, in the current order. */
function renumber(lines: readonly LayoutLine[]): LayoutLine[] {
  const order = new Map(orderedLines(lines).map((o, i) => [o.line.code, i]));
  const counters = new Map<string, number>();
  return [...lines].sort((a, b) => (order.get(a.code) ?? 0) - (order.get(b.code) ?? 0)).map((l) => {
    const key = l.parentCode ?? '';
    const next = (counters.get(key) ?? 0) + 10;
    counters.set(key, next);
    return { ...l, sortOrder: next };
  });
}

const replace = (lines: readonly LayoutLine[], code: string, change: Partial<LayoutLine>) => lines.map((l) => (l.code === code ? { ...l, ...change } : l));

/** Moves a line one place up (-1) or down (+1) among its siblings. */
export function moveLine(lines: readonly LayoutLine[], code: string, direction: -1 | 1): LayoutLine[] {
  const line = lines.find((l) => l.code === code);
  if (!line) return [...lines];
  const siblings = childrenOf(lines, line.parentCode ?? null);
  const other = siblings[siblings.indexOf(line) + direction];
  if (!other) return [...lines];
  return renumber(replace(replace(lines, code, { sortOrder: other.sortOrder }), other.code, { sortOrder: line.sortOrder }));
}

/** Makes the line the last child of its previous sibling. */
export function indentLine(lines: readonly LayoutLine[], code: string): LayoutLine[] {
  const line = lines.find((l) => l.code === code);
  if (!line) return [...lines];
  const siblings = childrenOf(lines, line.parentCode ?? null);
  const previous = siblings[siblings.indexOf(line) - 1];
  if (!previous) return [...lines];
  return renumber(replace(lines, code, { parentCode: previous.code, sortOrder: Number.MAX_SAFE_INTEGER }));
}

/** Moves the line one level up, right after its former parent. */
export function outdentLine(lines: readonly LayoutLine[], code: string): LayoutLine[] {
  const line = lines.find((l) => l.code === code);
  const parent = line?.parentCode ? lines.find((l) => l.code === line.parentCode) : undefined;
  if (!line || !parent) return [...lines];
  return renumber(replace(lines, code, { parentCode: parent.parentCode, sortOrder: parent.sortOrder + 5 }));
}

/** Codes of a line and every line below it. */
export function subtreeCodes(lines: readonly LayoutLine[], code: string): Set<string> {
  const result = new Set([code]);
  for (let grew = true; grew;) {
    grew = false;
    for (const l of lines) if (l.parentCode && result.has(l.parentCode) && !result.has(l.code)) { result.add(l.code); grew = true; }
  }
  return result;
}

export function deleteLine(lines: readonly LayoutLine[], code: string): LayoutLine[] {
  const removed = subtreeCodes(lines, code);
  return renumber(lines.filter((l) => !removed.has(l.code)));
}

/** A free code like NEW_1, NEW_2 … */
export function freeCode(lines: readonly LayoutLine[]): string {
  const codes = new Set(lines.map((l) => l.code));
  let n = 1;
  while (codes.has(`NEW_${n}`)) n += 1;
  return `NEW_${n}`;
}

/** Adds a new line after `afterCode` (same parent) or, with `asChild`, as the last child of it; null = at the end. */
export function addLine(lines: readonly LayoutLine[], afterCode: string | null, asChild: boolean): { readonly lines: LayoutLine[]; readonly code: string } {
  const code = freeCode(lines);
  const anchor = lines.find((l) => l.code === afterCode);
  const parent = asChild ? (anchor?.code ?? null) : (anchor?.parentCode ?? null);
  const sortOrder = !asChild && anchor ? anchor.sortOrder + 5 : Number.MAX_SAFE_INTEGER;
  return { lines: renumber([...lines, newLine(code, parent, sortOrder)]), code };
}

/** Changes a line; a new code is carried to its children (formulas keep their text – validation reports stale references). */
export function updateLine(lines: readonly LayoutLine[], code: string, change: Partial<LayoutLine>): LayoutLine[] {
  const renamed = change.code !== undefined && change.code !== code ? change.code : null;
  return lines.map((l) => {
    if (l.code === code) return { ...l, ...change };
    return renamed && l.parentCode === code ? { ...l, parentCode: renamed } : l;
  });
}

const FORMULA = /^\s*([+-]\s*[A-Z][A-Z0-9_]*\s*)+$/;
const TERM = /([+-])\s*([A-Z][A-Z0-9_]*)/g;

/** Live check of a Total / Check formula ('+CODE -CODE'): syntax and unknown codes; null when it is fine. */
export function formulaProblem(formula: string | null, codes: readonly string[]): string | null {
  if (!formula || !FORMULA.test(formula)) return "The formula must be terms like '+CODE -CODE'.";
  const unknown = [...formula.matchAll(TERM)].map((m) => m[2] ?? '').filter((t) => t !== UNCLASSIFIED && !codes.includes(t));
  return unknown.length > 0 ? `Unknown line codes: ${unknown.join(', ')}.` : null;
}

/** Problem of a line code: pattern, the reserved UNCLASSIFIED, or used by one of the `others`. */
export function codeProblem(code: string, others: readonly LayoutLine[]): string | null {
  if (!LINE_CODE_PATTERN.test(code) || code === UNCLASSIFIED) return 'Use A-Z, 0-9 and _, starting with a capital letter (max 50); not UNCLASSIFIED.';
  return others.some((l) => l.code === code) ? 'Another line has this code.' : null;
}

/** "Classes: CA, NCA · Groups: 2 · Accounts: 3 · Excluded: 1 · Contra only" for the line tree. */
export function selectorSummary(line: LayoutLine, form: ReportForm | null): string {
  const groupName = (id: string) => form?.groups.find((g) => g.id === id)?.code ?? '?';
  const parts = [
    line.classificationCodes?.length ? `Classes: ${line.classificationCodes.join(', ')}` : '',
    line.cashFlowCategories?.length ? `Categories: ${line.cashFlowCategories.join(', ')}` : '',
    line.accountGroupIds?.length ? `Groups: ${line.accountGroupIds.map(groupName).join(', ')}` : '',
    line.accountIds?.length ? `Accounts: ${line.accountIds.length}` : '',
    line.excludeAccountIds?.length ? `Excluded: ${line.excludeAccountIds.length}` : '',
    line.contra === true ? 'Contra only' : '',
    line.contra === false ? 'Non-contra only' : '',
    line.cashFlowSection ? `Section: ${line.cashFlowSection}${line.nonCash ? ' (non-cash)' : ''}` : '',
  ];
  return parts.filter((p) => p !== '').join(' · ');
}
