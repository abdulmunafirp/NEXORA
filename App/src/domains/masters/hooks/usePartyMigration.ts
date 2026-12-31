import { useAction } from '@/shared/hooks/useAction';
import { useAsyncData } from '@/shared/hooks/useAsyncData';
import { partyMigrationService } from '../services/partyMigrationService';

/** Migration state per company and the run action (one company, or every company still held by the Engine). */
export function usePartyMigration() {
  const status = useAsyncData((signal) => partyMigrationService.status(signal), []);
  const { run, busy } = useAction();
  const start = (organizationId: string | null) =>
    void run(() => partyMigrationService.run(organizationId), { success: organizationId ? 'Migration run finished.' : 'Migration run finished for every pending company.' })
      .then(() => status.reload());
  return { status, start, busy };
}
