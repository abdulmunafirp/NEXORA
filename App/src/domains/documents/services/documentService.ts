import { requestBlob, requestData } from '@/shared/api/httpClient';
import type { AttachedDocument, Thumbnails } from '../models/documentModels';

const BASE = '/api/v1/documents';
const withSignal = (signal?: AbortSignal) => (signal ? { signal } : {});

/** Document service through the gateway (Phase 3 C9). */
export const documentService = {
  list: (ownerType: string, ownerId: string, signal?: AbortSignal) =>
    requestData<AttachedDocument[]>(`${BASE}?ownerType=${encodeURIComponent(ownerType)}&ownerId=${encodeURIComponent(ownerId)}`, withSignal(signal)),
  upload: (ownerType: string, ownerId: string, file: File) => {
    const form = new FormData();
    form.append('ownerType', ownerType);
    form.append('ownerId', ownerId);
    form.append('file', file, file.name);
    return requestData<AttachedDocument>(BASE, { method: 'POST', body: form, timeoutMs: 120_000 });
  },
  /** The newest image of each record, or every image of one record (`latestOnly` false). */
  thumbnails: (ownerType: string, ownerIds: readonly string[], latestOnly: boolean, signal?: AbortSignal) => {
    const params = new URLSearchParams({ ownerType, latestOnly: String(latestOnly) });
    ownerIds.forEach((id) => params.append('ownerIds', id));
    return requestData<Thumbnails>(`${BASE}/thumbnails?${params.toString()}`, withSignal(signal));
  },
  download: (id: string) => requestBlob(`${BASE}/${encodeURIComponent(id)}/content`),
  remove: (id: string, reason: string) => requestData<null>(`${BASE}/${encodeURIComponent(id)}`, { method: 'DELETE', body: { reason } }),
};