const REVOKE_DELAY_MS = 10_000;

/** Offers a generated file to the user as a download (no new window, nothing stored in the browser). */
export function downloadFile(blob: Blob, fileName: string): void {
  const url = URL.createObjectURL(blob);
  const link = document.createElement('a');
  link.href = url;
  link.download = fileName;
  link.rel = 'noopener';
  link.style.display = 'none';
  document.body.appendChild(link);
  link.click();
  link.remove();
  window.setTimeout(() => URL.revokeObjectURL(url), REVOKE_DELAY_MS);
}

/** `<base>-yyyyMMdd-HHmm.<extension>` in local time, e.g. `users-20261119-1745.csv`. */
export function exportFileName(base: string, extension: string, at: Date = new Date()): string {
  const pad = (n: number) => String(n).padStart(2, '0');
  const stamp = `${at.getFullYear()}${pad(at.getMonth() + 1)}${pad(at.getDate())}-${pad(at.getHours())}${pad(at.getMinutes())}`;
  return `${base}-${stamp}.${extension}`;
}
