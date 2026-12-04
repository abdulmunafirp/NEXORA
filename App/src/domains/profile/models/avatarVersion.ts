import { useSyncExternalStore } from 'react';

/**
 * Version of the signed-in user's picture: bumped after an upload or removal so every place that shows it (header,
 * profile page) loads it again. In memory only.
 */
let version = 0;
const listeners = new Set<() => void>();

export function bumpAvatarVersion(): void {
  version += 1;
  listeners.forEach((listener) => listener());
}

function subscribe(listener: () => void): () => void {
  listeners.add(listener);
  return () => listeners.delete(listener);
}

export function useAvatarVersion(): number {
  return useSyncExternalStore(subscribe, () => version);
}
