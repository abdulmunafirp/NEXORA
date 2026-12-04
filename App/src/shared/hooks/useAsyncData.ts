import { useCallback, useEffect, useRef, useState } from 'react';

export type AsyncData<T> =
  | { readonly phase: 'loading'; readonly data?: T }
  | { readonly phase: 'loaded'; readonly data: T }
  | { readonly phase: 'failed'; readonly error: unknown; readonly data?: T };

/**
 * Loads server data for a component: reloads when <paramref name="deps"/> change, keeps the previous data while
 * reloading, ignores answers of superseded or unmounted loads, and exposes a manual reload.
 */
export function useAsyncData<T>(load: (signal: AbortSignal) => Promise<T>, deps: readonly unknown[]) {
  const [state, setState] = useState<AsyncData<T>>({ phase: 'loading' });
  const controllerRef = useRef<AbortController | null>(null);
  // eslint-disable-next-line react-hooks/exhaustive-deps -- the caller lists the inputs of `load` in `deps`
  const stableLoad = useCallback(load, deps);

  const reload = useCallback(async () => {
    controllerRef.current?.abort();
    const controller = new AbortController();
    controllerRef.current = controller;
    setState((current) => ({ phase: 'loading', ...('data' in current && current.data !== undefined ? { data: current.data } : {}) }));
    try {
      const data = await stableLoad(controller.signal);
      if (!controller.signal.aborted) setState({ phase: 'loaded', data });
    } catch (error) {
      if (!controller.signal.aborted) setState((current) => ({ phase: 'failed', error, ...('data' in current && current.data !== undefined ? { data: current.data } : {}) }));
    }
  }, [stableLoad]);

  useEffect(() => {
    void reload();
    return () => controllerRef.current?.abort();
  }, [reload]);

  return { state, reload };
}
