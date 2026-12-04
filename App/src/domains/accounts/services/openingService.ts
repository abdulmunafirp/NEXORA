import { requestData } from '@/shared/api/httpClient';
import type { JournalBranch, PostableAccount, SubmitJournalResult } from '../models/journalModels';
import type { OpeningBalances, OpeningRequest } from '../models/openingModels';
import type { PartyOption } from '../models/partyModels';

const OPENING = '/api/v1/accounts/opening-balances';
const withSignal = (signal?: AbortSignal) => (signal ? { signal } : {});

/** Opening balances API of the Accounting Engine (through the gateway); posting and reversal use the journal endpoints. */
export const openingService = {
  get: (signal?: AbortSignal) => requestData<OpeningBalances>(OPENING, withSignal(signal)),
  save: (request: OpeningRequest) => requestData<OpeningBalances>(OPENING, { method: 'PUT', body: request }),
  /** Adds the difference on the flagged account and submits for approval. */
  finalise: (rowVersion: number) => requestData<SubmitJournalResult>(`${OPENING}/finalise`, { method: 'POST', body: { rowVersion } }),
  formAccounts: (signal?: AbortSignal) => requestData<PostableAccount[]>(`${OPENING}/form/accounts`, withSignal(signal)),
  formBranches: (signal?: AbortSignal) => requestData<JournalBranch[]>(`${OPENING}/form/branches`, withSignal(signal)),
  formParties: (signal?: AbortSignal) => requestData<PartyOption[]>(`${OPENING}/form/parties`, withSignal(signal)),
};
