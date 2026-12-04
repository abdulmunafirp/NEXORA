import { useState } from 'react';
import { useAction } from '@/shared/hooks/useAction';
import type { Decision } from '../components/approvals/DecisionDialog';
import type { ApprovalInstance, BulkApprovalResult } from '../models/approvalModels';
import { approvalService } from '../services/approvalService';

/** A finished bulk approval with the rows it was asked for (to name the failed items). */
export interface BulkApprovalReport {
  readonly result: BulkApprovalResult;
  readonly instances: readonly ApprovalInstance[];
}

/**
 * Decisions of the My approvals screen: one approval (row icon or details drawer) or many (bulk). The API checks every
 * item again; after any decision `onDecided` reloads the list.
 */
export function useApprovalDecisions(onDecided: () => void) {
  const [deciding, setDeciding] = useState<{ instance: ApprovalInstance; decision: Decision } | null>(null);
  const [bulk, setBulk] = useState<readonly ApprovalInstance[] | null>(null);
  const [report, setReport] = useState<BulkApprovalReport | null>(null);
  const { run, busy } = useAction();

  const decide = (comment: string | null) => {
    if (!deciding) return;
    const { instance, decision } = deciding;
    const work = () => (decision === 'approve' ? approvalService.approve(instance, comment) : approvalService.reject(instance, comment ?? ''));
    void run(work, { success: decision === 'approve' ? 'Approved.' : 'Rejected.' }).then((done) => {
      setDeciding(null);
      if (done) onDecided();
    });
  };

  const approveBulk = (comment: string | null) => {
    if (!bulk) return;
    const instances = bulk;
    void run(() => approvalService.bulkApprove(instances, comment)).then((result) => {
      setBulk(null);
      if (result) setReport({ result, instances });
      onDecided();
    });
  };

  return { deciding, setDeciding, decide, bulk, setBulk, approveBulk, report, closeReport: () => setReport(null), busy };
}
