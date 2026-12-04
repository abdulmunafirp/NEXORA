import { DeleteOutlined, PlusOutlined } from '@ant-design/icons';
import { Button, Input, InputNumber, Select, Switch, Tag, type RefSelectProps } from 'antd';
import { useMemo, useRef, useState, type KeyboardEvent } from 'react';
import { IconAction } from '@/shared/components/IconAction';
import type { JournalEditor, LineDraft } from '../../hooks/useJournalEditor';
import { JournalLimits, PARTY_CONTROL_KINDS, type JournalBranch, type PostableAccount } from '../../models/journalModels';
import type { PartyOption } from '../../models/partyModels';
import { LinePartyFields } from './LinePartyFields';

/** Receipt lines are credits only, payment lines debits only; journals take both. */
export type LineSide = 'debit' | 'credit' | 'both';

interface JournalLineGridProps {
  readonly editor: JournalEditor;
  readonly accounts: readonly PostableAccount[];
  readonly branches: readonly JournalBranch[];
  readonly parties?: readonly PartyOption[];
  readonly side?: LineSide;
}

interface LineRowProps {
  readonly line: LineDraft;
  readonly index: number;
  readonly isLast: boolean;
  readonly showBranch: boolean;
  readonly side: LineSide;
  readonly accountOptions: readonly { value: string; label: string; search: string }[];
  readonly branchOptions: readonly { value: string; label: string }[];
  readonly controlKindOf: (accountId: string | null) => string | null;
  readonly parties: readonly PartyOption[];
  readonly editor: JournalEditor;
  readonly accountRef: (key: string, select: RefSelectProps | null) => void;
  readonly onAddAfterLast: () => void;
}

const amountProps = { min: 0, max: JournalLimits.maxAmount, controls: false, className: 'w-full', stringMode: false } as const;

/** One line: account search, debit, credit (one clears the other), description, optional branch; Ctrl+Delete removes it. */
function LineRow({ line, index, isLast, showBranch, side, accountOptions, branchOptions, controlKindOf, parties, editor, accountRef, onAddAfterLast }: LineRowProps) {
  const onRowKey = (e: KeyboardEvent) => { if (e.ctrlKey && e.key === 'Delete') { e.preventDefault(); editor.removeLine(line.key); } };
  const onDescriptionKey = (e: KeyboardEvent) => { if (e.key === 'Enter' && isLast) { e.preventDefault(); onAddAfterLast(); } };
  const kind = controlKindOf(line.ledgerAccountId);
  const onAccount = (value: string) => editor.setLine(line.key, { ledgerAccountId: value, ...(PARTY_CONTROL_KINDS.includes(controlKindOf(value) ?? '') ? {} : { partyId: null, documentRef: '', dueDate: null }) });
  return (
    <div role="row" onKeyDown={onRowKey} className={`grid items-start gap-2 ${showBranch ? 'md:grid-cols-[32px_2fr_1fr_1fr_1.5fr_1fr_32px]' : 'md:grid-cols-[32px_2fr_1fr_1fr_2fr_32px]'} grid-cols-1 border-b border-line py-2`}>
      <span className="pt-1 text-ink-muted tabular-nums" aria-label="Line number">{index + 1}</span>
      <Select ref={(s) => accountRef(line.key, s)} showSearch value={line.ledgerAccountId} placeholder="Account" aria-label={`Account of line ${index + 1}`}
        options={accountOptions as { value: string; label: string; search: string }[]} filterOption={(input, option) => (option?.search ?? '').includes(input.toLowerCase())} onChange={onAccount} />
      <InputNumber {...amountProps} value={line.debit} disabled={side === 'credit'} placeholder="Debit" aria-label={`Debit of line ${index + 1}`} onChange={(v) => editor.setLine(line.key, { debit: v ?? null })} />
      <InputNumber {...amountProps} value={line.credit} disabled={side === 'debit'} placeholder="Credit" aria-label={`Credit of line ${index + 1}`} onChange={(v) => editor.setLine(line.key, { credit: v ?? null })} />
      <Input value={line.description} maxLength={JournalLimits.lineDescription} placeholder="Description" aria-label={`Description of line ${index + 1}`}
        onChange={(e) => editor.setLine(line.key, { description: e.target.value })} onKeyDown={onDescriptionKey} />
      {showBranch && <Select allowClear value={line.organizationUnitId} options={branchOptions as { value: string; label: string }[]} placeholder="Header branch" aria-label={`Branch of line ${index + 1}`}
        onChange={(value: string | undefined) => editor.setLine(line.key, { organizationUnitId: value ?? null })} />}
      <IconAction title="Remove line (Ctrl+Delete)" tone="danger" icon={<DeleteOutlined />} onClick={() => editor.removeLine(line.key)} />
      {kind && PARTY_CONTROL_KINDS.includes(kind) && <LinePartyFields line={line} index={index} controlKind={kind} parties={parties} editor={editor} />}
    </div>
  );
}

function useAccountOptions(accounts: readonly PostableAccount[]) {
  return useMemo(() => accounts.map((a) => ({
    value: a.id,
    label: a.controlKind ? `${a.code} ${a.name} · ${a.controlKind} control` : `${a.code} ${a.name}`,
    search: `${a.code} ${a.name}`.toLowerCase(),
  })), [accounts]);
}

/** Focuses the account of a newly added line as soon as its select is mounted (ref callback, no effect). */
function useFocusNewLine() {
  const pending = useRef<string | null>(null);
  const accountRef = (key: string, select: RefSelectProps | null) => {
    if (select && pending.current === key) {
      pending.current = null;
      select.focus();
    }
  };
  return { accountRef, focus: (key: string) => { pending.current = key; } };
}

/**
 * Keyboard-first line grid (JournalManagement.md §1.6): Tab moves across account → debit → credit → description; Enter on
 * the last description adds a line and puts the cursor in its account; Ctrl+Delete removes the current line. Lines on a
 * receivable / payable control account get a customer / supplier row (ReceivablesPayables.md §1.2).
 */
export function JournalLineGrid({ editor, accounts, branches, parties = [], side = 'both' }: JournalLineGridProps) {
  const [showBranch, setShowBranch] = useState(() => editor.lines.some((l) => l.organizationUnitId));
  const accountOptions = useAccountOptions(accounts);
  const branchOptions = useMemo(() => branches.map((b) => ({ value: b.id, label: b.code })), [branches]);
  const kinds = useMemo(() => new Map(accounts.map((a) => [a.id, a.controlKind])), [accounts]);
  const controlKindOf = (accountId: string | null) => (accountId ? kinds.get(accountId) ?? null : null);
  const { accountRef, focus } = useFocusNewLine();
  const add = () => focus(editor.addLine());
  return (
    <div className="flex flex-col gap-2">
      <div className="flex items-center justify-between">
        <span className="text-ink-muted text-xs">Tab moves between fields · Enter on the last description adds a line · Ctrl+Delete removes a line</span>
        <label className="inline-flex items-center gap-2 text-xs"><Switch size="small" checked={showBranch} onChange={setShowBranch} />Branch per line</label>
      </div>
      <div role="table" aria-label="Journal lines">
        {editor.lines.map((line, index) => (
          <LineRow key={line.key} line={line} index={index} isLast={index === editor.lines.length - 1} showBranch={showBranch} side={side} accountOptions={accountOptions}
            branchOptions={branchOptions} controlKindOf={controlKindOf} parties={parties} editor={editor} accountRef={accountRef} onAddAfterLast={add} />
        ))}
      </div>
      <Button icon={<PlusOutlined />} onClick={add} className="self-start">Add line</Button>
      {accounts.length === 0 && <Tag color="warning">No account allows postings yet – set up the Chart of accounts first.</Tag>}
    </div>
  );
}
