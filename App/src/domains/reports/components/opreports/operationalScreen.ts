import { formatDateTime } from '@/shared/formatting/dateFormat';
import type { OperationalReportMeta } from '../../models/operationalReportModels';

/** Export criteria of an operational report: the time of the newest owner event applied (the ledger "data as of" is printed anyway). */
export function operationalExtras(meta: OperationalReportMeta | undefined): string[] {
  if (!meta) return [];
  return [meta.operationalDataAsOf ? `Operational data as of ${formatDateTime(meta.operationalDataAsOf)}` : 'No operational documents yet'];
}
