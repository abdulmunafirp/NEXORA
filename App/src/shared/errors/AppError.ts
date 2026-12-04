import type { ApiErrorItem } from '@/shared/api/apiTypes';

/** Error categories handled centrally by the UI. */
export type AppErrorKind =
  | 'network'
  | 'timeout'
  | 'validation'
  | 'unauthorized'
  | 'forbidden'
  | 'notFound'
  | 'conflict'
  | 'server'
  | 'application';

interface AppErrorDetails {
  readonly kind: AppErrorKind;
  readonly status?: number;
  readonly errors?: readonly ApiErrorItem[];
  readonly correlationId?: string;
}

/** Normalised error thrown by the service layer. Messages are safe to show to users. */
export class AppError extends Error {
  readonly kind: AppErrorKind;
  readonly status: number | undefined;
  readonly errors: readonly ApiErrorItem[];
  readonly correlationId: string | undefined;

  constructor(message: string, details: AppErrorDetails) {
    super(message);
    this.name = 'AppError';
    this.kind = details.kind;
    this.status = details.status;
    this.errors = details.errors ?? [];
    this.correlationId = details.correlationId;
  }
}

const KIND_BY_STATUS: Readonly<Record<number, AppErrorKind>> = {
  400: 'validation',
  401: 'unauthorized',
  403: 'forbidden',
  404: 'notFound',
  409: 'conflict',
  422: 'validation',
};

export function errorKindForStatus(status: number): AppErrorKind {
  if (status >= 500) {
    return 'server';
  }
  return KIND_BY_STATUS[status] ?? 'application';
}

const USER_MESSAGES: Readonly<Record<AppErrorKind, string>> = {
  network: 'The service could not be reached. Check your connection and try again.',
  timeout: 'The request took too long. Please try again.',
  validation: 'Some information is not valid. Please review and try again.',
  unauthorized: 'Your session has expired. Please sign in again.',
  forbidden: 'You do not have permission to perform this action.',
  notFound: 'The requested information was not found.',
  conflict: 'This change conflicts with existing information.',
  server: 'The service encountered a problem. Please try again later.',
  application: 'Something went wrong. Please try again.',
};

/** The first machine-readable error code of an API error (e.g. AUTH_FAILED), or undefined. */
export function errorCodeOf(error: unknown): string | undefined {
  if (!(error instanceof AppError)) {
    return undefined;
  }
  return error.errors[0]?.code;
}

/** Returns a user-facing message for any thrown value, without exposing internal details. */
export function toUserMessage(error: unknown): string {
  if (error instanceof AppError) {
    return error.kind === 'validation' || error.kind === 'conflict' ? error.message : USER_MESSAGES[error.kind];
  }
  return USER_MESSAGES.application;
}
