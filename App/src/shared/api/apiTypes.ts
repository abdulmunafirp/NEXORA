/** One error entry in the standard NEXORA response envelope. */
export interface ApiErrorItem {
  readonly code: string;
  readonly message: string;
  readonly field?: string | null;
}

/** Standard NEXORA response envelope: { success, statusCode, data, message, errors[] }. */
export interface ApiEnvelope<T> {
  readonly success: boolean;
  readonly statusCode: number;
  readonly data: T | null;
  readonly message: string;
  readonly errors: readonly ApiErrorItem[];
}

/** Paged result returned by list endpoints. */
export interface PagedResult<T> {
  readonly items: readonly T[];
  readonly pageNumber: number;
  readonly pageSize: number;
  readonly totalCount: number;
  readonly totalPages: number;
}

export function isApiEnvelope(value: unknown): value is ApiEnvelope<unknown> {
  if (typeof value !== 'object' || value === null) {
    return false;
  }
  const candidate = value as Record<string, unknown>;
  return typeof candidate.success === 'boolean' && typeof candidate.statusCode === 'number';
}
