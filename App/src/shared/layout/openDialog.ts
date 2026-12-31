/** An open dialog or drawer keeps the keyboard, so unsaved entries in it are not left by accident. */
export const isDialogOpen = (): boolean =>
  [...document.querySelectorAll('[role="dialog"]')].some((dialog) => dialog.getClientRects().length > 0);
