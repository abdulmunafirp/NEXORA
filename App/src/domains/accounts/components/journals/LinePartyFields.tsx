import { DatePicker, Input, Select } from 'antd';
import dayjs from 'dayjs';
import { datePattern } from '@/shared/formatting/dateFormat';
import type { JournalEditor, LineDraft } from '../../hooks/useJournalEditor';
import type { PartyOption } from '../../models/partyModels';

interface LinePartyFieldsProps {
  readonly line: LineDraft;
  readonly index: number;
  readonly controlKind: string;
  readonly parties: readonly PartyOption[];
  readonly editor: JournalEditor;
}

const DOCUMENT_REF_MAX = 50;

/** Customers for receivable lines, suppliers for payable lines (ReceivablesPayables.md §1.2). */
function partyOptions(parties: readonly PartyOption[], controlKind: string) {
  const wanted = controlKind === 'Receivable' ? ['Customer', 'Both'] : ['Supplier', 'Both'];
  return parties.filter((p) => wanted.includes(p.partyType)).map((p) => ({ value: p.id, label: `${p.code} ${p.name}` }));
}

/** Party, document reference and due date of a line on a receivable / payable control account. */
export function LinePartyFields({ line, index, controlKind, parties, editor }: LinePartyFieldsProps) {
  const who = controlKind === 'Receivable' ? 'Customer' : 'Supplier';
  return (
    <div className="grid grid-cols-1 gap-2 md:col-span-full md:grid-cols-[32px_2fr_1fr_1fr_32px]">
      <span />
      <Select showSearch optionFilterProp="label" value={line.partyId} placeholder={`${who} (required)`} aria-label={`${who} of line ${index + 1}`}
        status={line.partyId ? '' : 'warning'} options={partyOptions(parties, controlKind)} notFoundContent={`No active ${who.toLowerCase()} – create one in Masters › ${who === 'Customer' ? 'Customers' : 'Suppliers and karigars'}`}
        onChange={(value: string) => editor.setLine(line.key, { partyId: value })} />
      <Input value={line.documentRef} maxLength={DOCUMENT_REF_MAX} placeholder="Invoice / document no." aria-label={`Document reference of line ${index + 1}`}
        onChange={(e) => editor.setLine(line.key, { documentRef: e.target.value })} />
      <DatePicker value={line.dueDate ? dayjs(line.dueDate) : null} format={datePattern()} placeholder="Due date" aria-label={`Due date of line ${index + 1}`} className="w-full"
        onChange={(d) => editor.setLine(line.key, { dueDate: d ? d.format('YYYY-MM-DD') : null })} />
      <span />
    </div>
  );
}
