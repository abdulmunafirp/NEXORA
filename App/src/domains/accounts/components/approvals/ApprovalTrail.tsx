import { Tag, Timeline, Typography } from 'antd';
import { formatDateTime } from '@/shared/formatting/dateFormat';
import { APPROVAL_STATUS_VIEW, type ApprovalInstance, type ApprovalStep } from '../../models/approvalModels';

function stepText(step: ApprovalStep, instance: ApprovalInstance): string {
  const role = instance.levels.find((l) => l.level === step.level)?.approverRoleName ?? '';
  const verb = step.decision === 'Approved' ? 'approved' : 'rejected';
  const override = step.override ? ' (System Administrator override)' : '';
  return `Level ${step.level} (${role}) ${verb} by ${step.decidedByName}${override}`;
}

/** One submission: rule, status and every decision with its comment and time. */
function InstanceTrail({ instance, index }: { readonly instance: ApprovalInstance; readonly index: number }) {
  const view = APPROVAL_STATUS_VIEW[instance.status];
  return (
    <div className="flex flex-col gap-2">
      <span>
        Submission {index + 1} · {instance.ruleName ?? 'no rule applied'} · <Tag color={view.color}>{view.label}</Tag>
        <Typography.Text type="secondary">{formatDateTime(instance.createdAt)}</Typography.Text>
      </span>
      <Timeline items={instance.steps.map((s) => ({
        key: `${s.level}-${s.decidedAt}`,
        color: s.decision === 'Approved' ? 'green' : 'red',
        children: <span>{stepText(s, instance)} · <Typography.Text type="secondary">{formatDateTime(s.decidedAt)}</Typography.Text>{s.comment ? ` – ${s.comment}` : ''}</span>,
      }))} />
      {instance.status === 'Pending' && <Typography.Text type="secondary">Waiting for level {instance.currentLevel} of {instance.levelCount} ({instance.pendingRoleName}).</Typography.Text>}
    </div>
  );
}

/** The approval trail of a journal (ApprovalWorkflow.md §1.5): every submission, oldest first. */
export function ApprovalTrail({ instances }: { readonly instances: readonly ApprovalInstance[] }) {
  if (instances.length === 0) return null;
  return (
    <div className="flex flex-col gap-3">
      <Typography.Title level={5} className="mb-0!">Approval trail</Typography.Title>
      {instances.map((instance, index) => <InstanceTrail key={instance.id} instance={instance} index={index} />)}
    </div>
  );
}
