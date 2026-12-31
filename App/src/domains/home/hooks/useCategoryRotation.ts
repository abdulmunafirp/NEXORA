import { useEffect, useState } from 'react';
import { CATEGORIES, FIRST_CATEGORY, ROTATION_MS, type CategoryKey } from '../models/homeContent';

function nextCategory(current: CategoryKey): CategoryKey {
  const index = CATEGORIES.findIndex(({ key }) => key === current);
  return CATEGORIES[(index + 1) % CATEGORIES.length]?.key ?? FIRST_CATEGORY;
}

/**
 * The category shown: the next one after a few seconds while `running`, or the one the visitor chooses, which then stays
 * for the full time. Nothing changes while the browser tab is hidden.
 */
export function useCategoryRotation(running: boolean) {
  // An object, so that choosing the category already shown starts the time again too.
  const [shown, setShown] = useState<{ readonly key: CategoryKey }>({ key: FIRST_CATEGORY });
  useEffect(() => {
    if (!running) return undefined;
    const timer = window.setInterval(() => {
      if (!document.hidden) setShown(({ key }) => ({ key: nextCategory(key) }));
    }, ROTATION_MS);
    return () => window.clearInterval(timer);
  }, [running, shown]);
  return { category: shown.key, choose: (key: CategoryKey) => setShown({ key }) };
}
