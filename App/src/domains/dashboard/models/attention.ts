import type { ApprovalInstance } from '@/domains/accounts/models/approvalModels';
import type { PostingException } from '@/domains/accounts/models/postingExceptionModels';
import type { PagedResult } from '@/shared/api/apiTypes';

/** Needs attention data: each part null when the user lacks its permission (ManagementDashboard.md §2.4). */
export interface AttentionData {
  readonly approvals: PagedResult<ApprovalInstance> | null;
  readonly exceptions: PagedResult<PostingException> | null;
}

export const OLDEST_SHOWN = 5;

/** "3 d" / "5 h" / "just now" since a moment. */
export function waitingTime(since: string, now: number = Date.now()): string {
  const hours = Math.floor((now - new Date(since).getTime()) / 3_600_000);
  if (hours >= 24) return `${Math.floor(hours / 24)} d`;
  return hours >= 1 ? `${hours} h` : 'just now';
}

/** Pending approvals per transaction type, by name. */
export function countsByType(items: readonly ApprovalInstance[]): [string, number][] {
  const counts = new Map<string, number>();
  items.forEach((i) => counts.set(i.transactionTypeName, (counts.get(i.transactionTypeName) ?? 0) + 1));
  return [...counts.entries()].sort((a, b) => a[0].localeCompare(b[0]));
}

/** The oldest pending approvals first. */
export function oldestApprovals(items: readonly ApprovalInstance[]): ApprovalInstance[] {
  return [...items].sort((a, b) => a.createdAt.localeCompare(b.createdAt)).slice(0, OLDEST_SHOWN);
}

/** The creation time of the oldest exception on the page, or null. */
export function oldestException(items: readonly PostingException[]): string | null {
  return items.reduce<string | null>((min, e) => (min === null || e.createdAt < min ? e.createdAt : min), null);
}
