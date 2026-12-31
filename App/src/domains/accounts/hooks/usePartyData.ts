import { useAsyncData } from '@/shared/hooks/useAsyncData';
import { partyService } from '../services/partyService';

/*
 * Phase 4 C1: the party master moved to the Party service (domains/masters). The Accounting Engine keeps the party
 * ledger, the open items and the allocations under the same party ids; these hooks read them for the party drawer tabs.
 */

export function usePartyLedger(partyId: string, from: string, to: string) {
  return useAsyncData((signal) => partyService.ledger(partyId, from, to, signal), [partyId, from, to]);
}

export function usePartyOpenItems(partyId: string, status: string | null) {
  return useAsyncData((signal) => partyService.openItems(partyId, status, signal), [partyId, status]);
}
