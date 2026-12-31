import { useEffect, useRef } from 'react';
import { useNavigate } from 'react-router';
import { HOME_LINKS, SLIDE_MS, type HomeView } from '../models/homeContent';

type Direction = 1 | -1;

/** A pause this long between two wheel events starts a new turn; a touchpad keeps sending events after the fingers left it. */
const WHEEL_PAUSE_MS = 150;
const SWIPE_PX = 60;
/** Distance of one arrow key press on a page longer than the screen. */
const ARROW_PX = 80;
const KEYS: Readonly<Record<string, Direction>> = { ArrowDown: 1, PageDown: 1, ArrowUp: -1, PageUp: -1 };

/** Whether something under the pointer still has content to scroll to; the page then stays until its end is reached. */
function canScroll(target: EventTarget | null, direction: Direction): boolean {
  for (let node = target instanceof Element ? target : null; node; node = node.parentElement) {
    const room = direction > 0 ? node.scrollHeight - node.clientHeight - node.scrollTop : node.scrollTop;
    if (room > 1 && /auto|scroll/.test(getComputedStyle(node).overflowY)) return true;
  }
  return false;
}

/** Over the header or without focus the browser does not scroll the page by itself. Returns whether it was scrolled here. */
function scrollFromOutside(root: HTMLElement, target: EventTarget | null, distance: number): boolean {
  const page = root.querySelector('.home-slide[data-shown="true"]');
  if (!page || (target instanceof Node && page.contains(target)) || !canScroll(page, distance > 0 ? 1 : -1)) return false;
  page.scrollBy({ top: distance });
  return true;
}

function listenToWheel(root: HTMLElement, step: (direction: Direction) => void, signal: AbortSignal) {
  let last = -Infinity;
  root.addEventListener('wheel', (event) => {
    const isNewTurn = event.timeStamp - last > WHEEL_PAUSE_MS;
    last = event.timeStamp;
    if (event.ctrlKey || Math.abs(event.deltaY) <= Math.abs(event.deltaX)) return;
    if (scrollFromOutside(root, event.target, event.deltaY) || !isNewTurn) return;
    const direction = event.deltaY > 0 ? 1 : -1;
    if (!canScroll(event.target, direction)) step(direction);
    // Not passive: the browser then waits for this check before it scrolls, so a long page is not left too early.
  }, { passive: false, signal });
}

function listenToSwipe(root: HTMLElement, step: (direction: Direction) => void, signal: AbortSignal) {
  let start: { x: number; y: number; down: boolean; up: boolean } | undefined;
  root.addEventListener('touchstart', ({ touches, target }) => {
    const touch = touches.length === 1 ? touches[0] : undefined;
    start = touch && { x: touch.clientX, y: touch.clientY, down: !canScroll(target, 1), up: !canScroll(target, -1) };
  }, { passive: true, signal });
  root.addEventListener('touchend', ({ changedTouches }) => {
    const touch = changedTouches[0];
    if (!start || !touch) return;
    const moved = start.y - touch.clientY;
    if (Math.abs(moved) < SWIPE_PX || Math.abs(moved) <= Math.abs(start.x - touch.clientX)) return;
    if (moved > 0 ? start.down : start.up) step(moved > 0 ? 1 : -1);
  }, { passive: true, signal });
}

function listenToKeys(root: HTMLElement, step: (direction: Direction) => void, signal: AbortSignal) {
  window.addEventListener('keydown', (event) => {
    const direction = KEYS[event.key];
    // In a form the keys move the cursor.
    if (event.target instanceof Element && event.target.closest('input, textarea')) return;
    if (!direction || event.defaultPrevented || event.ctrlKey || event.altKey || event.metaKey || event.shiftKey) return;
    const distance = event.key.startsWith('Page') ? root.clientHeight * 0.75 : ARROW_PX;
    if (scrollFromOutside(root, event.target, direction * distance) || canScroll(event.target, direction)) return;
    step(direction);
  }, { signal });
}

/** Mouse wheel, touchpad, swipe and arrow keys move one page at a time, in the order of the navigation. */
export function usePageScroll(view: HomeView) {
  const root = useRef<HTMLDivElement>(null);
  const movedAt = useRef(-Infinity);
  const navigate = useNavigate();
  useEffect(() => {
    if (!root.current) return undefined;
    const controller = new AbortController();
    const step = (direction: Direction) => {
      const next = HOME_LINKS[HOME_LINKS.findIndex((link) => link.view === view) + direction];
      if (!next || performance.now() - movedAt.current < SLIDE_MS) return;
      movedAt.current = performance.now();
      // Scrolling adds nothing to the browser history: Back leaves the page as visitors expect.
      void navigate({ pathname: '/', hash: next.hash }, { replace: true });
    };
    listenToWheel(root.current, step, controller.signal);
    listenToSwipe(root.current, step, controller.signal);
    listenToKeys(root.current, step, controller.signal);
    return () => controller.abort();
  }, [view, navigate]);
  return root;
}
