/** Tells the header bell that notifications changed elsewhere (read, archived), so it refreshes without waiting for the next poll. */
const EVENT = 'nexora:notifications-changed';

export function announceNotificationsChanged(): void {
  window.dispatchEvent(new Event(EVENT));
}

export function onNotificationsChanged(listener: () => void): () => void {
  window.addEventListener(EVENT, listener);
  return () => window.removeEventListener(EVENT, listener);
}