import { useCallback, useState } from 'react';
import type { PostableAccount } from '../models/journalModels';
import type { PartyOption } from '../models/partyModels';
import type { Voucher, VoucherAllocation, VoucherRequest, VoucherType } from '../models/voucherModels';
import { applyPartyToLines, type SystemPartyLine } from '../models/voucherPartyLine';
import { emptyLine, toLineRequests, useJournalEditor } from './useJournalEditor';

/** The voucher header beyond date, branch and narration (VoucherManagement.md §1.1). */
export interface VoucherHeaderDraft {
  readonly bankAccountId: string | null;
  readonly counterBankAccountId: string | null;
  readonly partyId: string | null;
  readonly payee: string;
  readonly instrumentNo: string;
  readonly instrumentDate: string | null;
  /** Contra only. */
  readonly amount: number | null;
}

function headerOf(voucher: Voucher | null): VoucherHeaderDraft {
  if (!voucher) return { bankAccountId: null, counterBankAccountId: null, partyId: null, payee: '', instrumentNo: '', instrumentDate: null, amount: null };
  return {
    bankAccountId: voucher.bankAccountId, counterBankAccountId: voucher.counterBankAccountId, partyId: voucher.partyId, payee: voucher.payee ?? '',
    instrumentNo: voucher.instrumentNo ?? '', instrumentDate: voucher.instrumentDate, amount: voucher.voucherType === 'Contra' ? voucher.amount : null,
  };
}

/** Proposed allocations (open item → amount) of a receipt / payment draft. */
export type AllocationDraft = ReadonlyMap<string, number>;

function allocationsOf(voucher: Voucher | null): AllocationDraft {
  return new Map((voucher?.allocations ?? []).map((a) => [a.openItemId, a.amount]));
}

/**
 * Editing state of a voucher: date / branch / narration and the user lines through the journal editor (generated bank lines
 * are left out – the server adds them), the voucher header and the proposed allocations. Choosing the header party of a
 * receipt / payment fills the party's control account on one line (`voucherPartyLine.ts`); lines of a loaded voucher
 * always count as entered by the user.
 */
export function useVoucherEditor(type: VoucherType, voucher: Voucher | null) {
  const lines = useJournalEditor(voucher?.journal ?? null);
  const [header, setHeaderState] = useState(() => headerOf(voucher));
  const [allocations, setAllocationsState] = useState<AllocationDraft>(() => allocationsOf(voucher));
  const [headerDirty, setHeaderDirty] = useState(false);
  const [systemLine, setSystemLine] = useState<SystemPartyLine | null>(null);
  const [partyNotice, setPartyNotice] = useState<string | null>(null);
  const setHeader = useCallback((patch: Partial<VoucherHeaderDraft>) => { setHeaderState((h) => ({ ...h, ...patch })); setHeaderDirty(true); }, []);
  const setAllocations = useCallback((next: AllocationDraft) => { setAllocationsState(next); setHeaderDirty(true); }, []);
  /** Header party change: sets the party and fills / updates / clears the system line (never a line the user entered). */
  const selectParty = (party: PartyOption | null, accounts: readonly PostableAccount[]) => {
    setHeader({ partyId: party?.id ?? null });
    const result = applyPartyToLines({ type, lines: lines.lines, systemLine, party, accounts, newLine: emptyLine });
    if (result.changed) lines.replaceLines(result.lines);
    setSystemLine(result.systemLine);
    setPartyNotice(result.notice);
  };
  const reset = useCallback((next: Voucher | null) => {
    lines.reset(next?.journal ?? null); setHeaderState(headerOf(next)); setAllocationsState(allocationsOf(next)); setHeaderDirty(false); setSystemLine(null); setPartyNotice(null);
  }, [lines]);
  const toRequest = (): VoucherRequest => ({
    voucherType: type, journalDate: lines.header.journalDate, organizationUnitId: lines.header.organizationUnitId, narration: lines.header.narration,
    bankAccountId: header.bankAccountId ?? '', counterBankAccountId: type === 'Contra' ? header.counterBankAccountId : null, partyId: header.partyId,
    payee: header.payee.trim() || null, instrumentNo: header.instrumentNo.trim() || null, instrumentDate: header.instrumentDate,
    amount: type === 'Contra' ? header.amount : null, lines: type === 'Contra' ? [] : toLineRequests(lines.lines),
    allocations: type === 'Contra' ? [] : [...allocations].filter(([, amount]) => amount > 0).map(([openItemId, amount]): VoucherAllocation => ({ openItemId, amount })),
  });
  return { lines, header, setHeader, selectParty, partyNotice, allocations, setAllocations, dirty: lines.dirty || headerDirty, reset, toRequest };
}

export type VoucherEditor = ReturnType<typeof useVoucherEditor>;
