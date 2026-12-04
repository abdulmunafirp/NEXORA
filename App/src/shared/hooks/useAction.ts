import { App } from 'antd';
import { useCallback, useState } from 'react';
import { describeError } from '@/shared/errors/errorDetails';
import { logger } from '@/shared/logging/logger';

export interface ActionOptions {
  /** Message shown when the action succeeds. */
  readonly success?: string;
  /** Called with the error instead of the default error message (e.g. to show it next to form fields). */
  readonly onError?: (error: unknown) => boolean | void;
}

/**
 * Runs a user action (save, deactivate, …): tracks the busy state, shows a success message and turns failures into a
 * user-facing message without internal details. Resolves undefined when the action failed.
 */
export function useAction() {
  const { message } = App.useApp();
  const [busy, setBusy] = useState(false);

  const run = useCallback(async <T,>(work: () => Promise<T>, options: ActionOptions = {}): Promise<T | undefined> => {
    setBusy(true);
    try {
      const result = await work();
      if (options.success) {
        void message.success(options.success);
      }
      return result;
    } catch (error) {
      logger.warn('User action failed.', { error: describeError(error) });
      if (options.onError?.(error) !== true) {
        void message.error(describeError(error));
      }
      return undefined;
    } finally {
      setBusy(false);
    }
  }, [message]);

  return { run, busy };
}
