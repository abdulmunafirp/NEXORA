import type { FormInstance } from 'antd';
import { AppError, toUserMessage } from './AppError';

const CONCURRENCY_CONFLICT = 'concurrency_conflict';

/** True when the server refused a save because the record changed since it was loaded (HTTP 409). */
export function isConcurrencyConflict(error: unknown): boolean {
  return error instanceof AppError && error.errors.some((e) => e.code === CONCURRENCY_CONFLICT);
}

/**
 * A user-facing description: the server's validation/conflict messages when present (they are written for users),
 * otherwise the generic message for the error kind.
 */
export function describeError(error: unknown): string {
  if (error instanceof AppError && (error.kind === 'validation' || error.kind === 'conflict') && error.errors.length > 0) {
    return [...new Set(error.errors.map((e) => e.message))].join(' ');
  }
  return toUserMessage(error);
}

function toFieldName(field: string): string {
  const first = field.split('.')[0] ?? field;
  return first.charAt(0).toLowerCase() + first.slice(1);
}

/**
 * Error handler for saving a loaded record: on a concurrency conflict the latest version is reloaded (the generic
 * message asks the user to repeat the change); validation errors are shown next to the fields. Returns true when the
 * error was fully shown in the form.
 */
export function saveErrorHandler(form: FormInstance, reload: () => void) {
  return (error: unknown): boolean => {
    if (isConcurrencyConflict(error)) {
      reload();
      return false;
    }
    return applyFieldErrors(form, error);
  };
}

/** Shows server validation errors next to the matching form fields. Returns true when at least one field matched. */
export function applyFieldErrors(form: FormInstance, error: unknown): boolean {
  if (!(error instanceof AppError) || error.kind !== 'validation') {
    return false;
  }
  const known = new Set(Object.keys(form.getFieldsValue(true) as Record<string, unknown>));
  const fields = error.errors
    .filter((e) => e.field && known.has(toFieldName(e.field)))
    .map((e) => ({ name: toFieldName(e.field ?? ''), errors: [e.message] }));
  form.setFields(fields);
  return fields.length > 0;
}
