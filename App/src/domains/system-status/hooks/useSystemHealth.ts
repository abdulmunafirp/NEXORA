import { useCallback, useEffect, useRef, useState } from 'react';
import { toUserMessage } from '@/shared/errors/AppError';
import type { SystemHealth } from '../models/systemHealth';
import { fetchGatewayHealth } from '../services/systemHealthService';

export type SystemHealthState =
  | { readonly phase: 'loading' }
  | { readonly phase: 'loaded'; readonly health: SystemHealth }
  | { readonly phase: 'failed'; readonly message: string };

type StateSetter = (state: SystemHealthState) => void;

async function loadHealth(controller: AbortController, setState: StateSetter): Promise<void> {
  try {
    const health = await fetchGatewayHealth(controller.signal);
    setState({ phase: 'loaded', health });
  } catch (error) {
    if (!controller.signal.aborted) {
      setState({ phase: 'failed', message: toUserMessage(error) });
    }
  }
}

/** Loads the gateway health on mount and on demand; cancels in-flight requests on unmount. */
export function useSystemHealth() {
  const [state, setState] = useState<SystemHealthState>({ phase: 'loading' });
  const controllerRef = useRef<AbortController | null>(null);

  const startLoad = useCallback(() => {
    controllerRef.current?.abort();
    const controller = new AbortController();
    controllerRef.current = controller;
    return loadHealth(controller, setState);
  }, []);

  const refresh = useCallback(() => {
    setState({ phase: 'loading' });
    return startLoad();
  }, [startLoad]);

  useEffect(() => {
    void startLoad();
    return () => controllerRef.current?.abort();
  }, [startLoad]);

  return { state, refresh };
}
