import { requestData } from '@/shared/api/httpClient';
import type { PartyMasterMode, PartyMigration } from '../models/partyMasterModels';

const MIGRATION = '/api/v1/parties/migration';
const withSignal = (signal?: AbortSignal) => (signal ? { signal } : {});

/** Migration of the Phase 2B parties from the Accounting Engine to the Party service (PartyMaster.md §1.8). */
export const partyMigrationService = {
  /** Per company: state, counts, checksum and the last run (`parties.migration.run`). */
  status: (signal?: AbortSignal) => requestData<PartyMigration[]>(`${MIGRATION}/status`, withSignal(signal)),
  /** Runs the import for one company, or for every company still held by the Engine (null). */
  run: (organizationId: string | null) => requestData<{ companies: PartyMigration[] }>(`${MIGRATION}/run`, { method: 'POST', body: { organizationId } }),
  /** Whether the session's company is maintained by the Party service (any signed-in user). */
  mode: (signal?: AbortSignal) => requestData<PartyMasterMode>(`${MIGRATION}/mode`, withSignal(signal)),
};
