/** Attachments (DocumentManagement.md, Phase 3 C9). */

export const JOURNAL_OWNER = 'accounts.journal';

export type ScanStatus = 'Pending' | 'Clean' | 'Infected' | 'ScanFailed';

export interface AttachedDocument {
  readonly id: string;
  readonly ownerType: string;
  readonly ownerId: string;
  readonly fileName: string;
  readonly contentType: string;
  readonly sizeBytes: number;
  readonly scanStatus: ScanStatus;
  readonly uploadedBy: string;
  readonly uploadedAt: string;
}

/** Accepted extensions (the server checks the company setting and the file content again). */
export const ACCEPTED_EXTENSIONS = '.pdf,.png,.jpg,.jpeg,.xlsx,.csv,.docx';

/** Accepted by records that carry images only (designs, item categories). */
export const IMAGE_EXTENSIONS = '.png,.jpg,.jpeg';

/** A small JPEG of an image, base64 encoded. */
export interface Thumbnail {
  readonly ownerId: string;
  readonly documentId: string;
  readonly contentType: string;
  readonly data: string;
}

export interface Thumbnails {
  readonly thumbnails: readonly Thumbnail[];
  /** Records with an image still being checked: ask again shortly. */
  readonly pendingOwnerIds: readonly string[];
}

export const NO_THUMBNAILS: Thumbnails = { thumbnails: [], pendingOwnerIds: [] };

/** A data URL: the Content Security Policy allows `data:` images, not `blob:`. */
export const thumbnailUrl = (thumbnail: Thumbnail | undefined) => (thumbnail ? `data:${thumbnail.contentType};base64,${thumbnail.data}` : undefined);

export const SCAN_STATUS_VIEW: Readonly<Record<ScanStatus, { readonly label: string; readonly color: string }>> = {
  Pending: { label: 'Checking…', color: 'processing' },
  Clean: { label: 'Ready', color: 'success' },
  Infected: { label: 'Blocked – infected', color: 'error' },
  ScanFailed: { label: 'Scan failed', color: 'warning' },
};

/** Poll interval while a file is still being checked. */
export const PENDING_POLL_MS = 3000;

export function formatSize(bytes: number): string {
  if (bytes < 1024) return `${bytes} B`;
  if (bytes < 1024 * 1024) return `${(bytes / 1024).toFixed(1)} KB`;
  return `${(bytes / (1024 * 1024)).toFixed(1)} MB`;
}