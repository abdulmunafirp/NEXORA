/** Categories of AuditRecordedV1 (AuditTrail.md §1.1). */
export const AUDIT_CATEGORIES = ['Security', 'UserAdministration', 'Organization', 'Configuration', 'MasterData', 'Transaction', 'Platform', 'Report'] as const;

/** Outcomes of AuditRecordedV1. */
export const AUDIT_OUTCOMES = ['Succeeded', 'Failed', 'Denied'] as const;
export type AuditOutcome = (typeof AUDIT_OUTCOMES)[number];

/** Maximum range of one search (AuditTrail.md §1.3) and of one integrity check (API limit). */
export const MAX_SEARCH_DAYS = 93;
export const MAX_INTEGRITY_DAYS = 366;

/** Permission keys of the audit screen (Audit catalogue). UI hints only; the API enforces them. */
export const AuditPermissions = {
  view: 'audit.record.view',
  verifyIntegrity: 'audit.integrity.verify',
  export: 'audit.record.export',
} as const;

/** Row of the search result (newest first). */
export interface AuditRecordSummary {
  readonly id: string;
  readonly sequenceNumber: number;
  readonly occurredAt: string;
  readonly sourceService: string;
  readonly category: string;
  readonly action: string;
  readonly outcome: string;
  readonly userId: string | null;
  readonly organizationId: string | null;
  readonly entityType: string | null;
  readonly entityId: string | null;
  readonly summary: string;
  readonly correlationId: string | null;
  /** From the Audit service's user directory; null for system actors and unknown users. */
  readonly username: string | null;
  readonly userDisplayName: string | null;
}

/** "Display name (username)", the username alone, the raw user id when the user is unknown, or '—'. */
export function userLabel(record: Pick<AuditRecordSummary, 'userId' | 'username' | 'userDisplayName'>): string {
  if (record.username) {
    return record.userDisplayName ? `${record.userDisplayName} (${record.username})` : record.username;
  }
  return record.userId ?? '—';
}

/** JSON objects of changed fields (secrets are masked by the publisher). */
export type AuditValues = Readonly<Record<string, unknown>> | null;

/** One record with previous/new values and the hash-chain fields. */
export interface AuditRecord extends AuditRecordSummary {
  readonly recordedAt: string;
  readonly previousValues: AuditValues;
  readonly newValues: AuditValues;
  readonly clientIp: string | null;
  readonly userAgent: string | null;
  readonly metadata: AuditValues;
  readonly previousHash: string;
  readonly recordHash: string;
}

/** Result of POST /api/v1/audit/integrity-check. */
export interface IntegrityCheckResult {
  readonly status: 'Valid' | 'Broken' | 'Empty' | string;
  readonly checked: number;
  readonly firstSequence: number | null;
  readonly lastSequence: number | null;
  readonly firstBrokenSequence: number | null;
  readonly reason: string | null;
}

/**
 * Filter-bar criteria as sent to the API (`from`/`to` ISO instants, `to` exclusive). Table search, sort and the
 * category/outcome column filters come from the table query.
 */
export interface AuditCriteria {
  readonly from: string;
  readonly to: string;
  readonly userId?: string;
  readonly action?: string;
  readonly entityType?: string;
  readonly entityId?: string;
  readonly correlationId?: string;
}

/** One field of the field-level diff. */
export interface ValueChange {
  readonly field: string;
  readonly previous: unknown;
  readonly next: unknown;
  readonly changed: boolean;
}

/** Every field of the previous and new values, changed fields first, then alphabetical. */
export function diffValues(previous: AuditValues, next: AuditValues): ValueChange[] {
  const fields = [...new Set([...Object.keys(previous ?? {}), ...Object.keys(next ?? {})])];
  return fields
    .map((field) => {
      const before = previous?.[field];
      const after = next?.[field];
      return { field, previous: before, next: after, changed: JSON.stringify(before) !== JSON.stringify(after) };
    })
    .sort((a, b) => Number(b.changed) - Number(a.changed) || a.field.localeCompare(b.field));
}

/** A value for display: text as is, other JSON compact, missing as a dash. */
export function formatValue(value: unknown): string {
  if (value === undefined || value === null) return '—';
  return typeof value === 'string' ? value : JSON.stringify(value);
}
