import type { PagedResult } from '@/shared/api/apiTypes';
import { requestData } from '@/shared/api/httpClient';
import { toCriteriaParams, toListParams, type ExportResult, type TableQuery } from '@/shared/components/data-table';
import type {
  CountCloseResult, CountScanResult, StockDocument, StockDocumentInput, StockDocumentSummary, StockDocumentType, StockFormOptions, StockLabel, StockLot,
  StockPieceDetail, StockPiece, StockPool, StockPreview, StockSummaryRow,
} from '../models/stockModels';
import type { UnitOption } from '../models/inventoryModels';

const STOCK = '/api/v1/inventory/stock';
const withSignal = (signal?: AbortSignal) => (signal ? { signal } : {});
const id = (value: string) => encodeURIComponent(value);

/** Route segment of each document type (StockDocumentsController). */
export const DOCUMENT_ROUTES: Readonly<Record<StockDocumentType, string>> = {
  Receipt: 'receipts', Tagging: 'taggings', Transfer: 'transfers', Adjustment: 'adjustments', Melt: 'melts', Count: 'counts',
};

/** Extra list parameters of a server table (branch filter, incoming transfers). */
function withExtra(params: URLSearchParams, extra: Readonly<Record<string, string | boolean | null | undefined>>): string {
  Object.entries(extra).forEach(([key, value]) => {
    if (value !== null && value !== undefined && value !== '' && value !== false) params.set(key, String(value));
  });
  return params.toString();
}

/** Pieces, lots, summary, pools, labels and the line-grid options (StockManagement.md §1.2–§1.4, §1.11). */
export const stockService = {
  pieces: (query: TableQuery, unitId: string | null, signal?: AbortSignal) =>
    requestData<PagedResult<StockPiece>>(`${STOCK}/pieces?${withExtra(toListParams(query), { unitId })}`, withSignal(signal)),
  exportPieces: (query: TableQuery, unitId: string | null) => requestData<ExportResult<StockPiece>>(`${STOCK}/pieces/export?${withExtra(toCriteriaParams(query), { unitId })}`),
  piece: (pieceId: string, signal?: AbortSignal) => requestData<StockPieceDetail>(`${STOCK}/pieces/${id(pieceId)}`, withSignal(signal)),
  pieceByTag: (tagNo: string) => requestData<StockPieceDetail>(`${STOCK}/pieces/by-tag/${id(tagNo.trim())}`),
  setHuid: (piece: StockPiece, huid: string | null, hallmarkedOn: string | null) =>
    requestData<StockPiece>(`${STOCK}/pieces/${id(piece.id)}/huid`, { method: 'PUT', body: { huid, hallmarkedOn, rowVersion: piece.rowVersion } }),
  labels: (pieceIds: readonly string[]) => requestData<StockLabel[]>(`${STOCK}/pieces/labels`, { method: 'POST', body: { pieceIds } }),

  lots: (query: TableQuery, unitId: string | null, signal?: AbortSignal) =>
    requestData<PagedResult<StockLot>>(`${STOCK}/lots?${withExtra(toListParams(query), { unitId })}`, withSignal(signal)),
  exportLots: (query: TableQuery, unitId: string | null) => requestData<ExportResult<StockLot>>(`${STOCK}/lots/export?${withExtra(toCriteriaParams(query), { unitId })}`),

  summary: (unitId: string | null, signal?: AbortSignal) => requestData<StockSummaryRow[]>(`${STOCK}/summary?${withExtra(new URLSearchParams(), { unitId })}`, withSignal(signal)),
  exportSummary: (unitId: string | null) => requestData<ExportResult<StockSummaryRow>>(`${STOCK}/summary/export?${withExtra(new URLSearchParams(), { unitId })}`),
  pools: (signal?: AbortSignal) => requestData<StockPool[]>(`${STOCK}/pools`, withSignal(signal)),
  /** The company and the branches the user may work in (needs inventory.stock.view only). */
  units: (signal?: AbortSignal) => requestData<UnitOption[]>(`${STOCK}/form/units`, withSignal(signal)),
  formOptions: (unitId: string, signal?: AbortSignal) => requestData<StockFormOptions>(`${STOCK}/form/options?unitId=${id(unitId)}`, withSignal(signal)),
};

/** Stock documents of one type: drafts, preview, the type's action, counts (StockManagement.md §1.5–§1.11). */
export const stockDocumentService = {
  list: (type: StockDocumentType, query: TableQuery, incomingOnly: boolean, signal?: AbortSignal) =>
    requestData<PagedResult<StockDocumentSummary>>(`${STOCK}/${DOCUMENT_ROUTES[type]}?${withExtra(toListParams(query), { incomingOnly })}`, withSignal(signal)),
  export: (type: StockDocumentType, query: TableQuery) =>
    requestData<ExportResult<StockDocumentSummary>>(`${STOCK}/${DOCUMENT_ROUTES[type]}/export?${toCriteriaParams(query).toString()}`),
  get: (type: StockDocumentType, documentId: string, signal?: AbortSignal) => requestData<StockDocument>(`${STOCK}/${DOCUMENT_ROUTES[type]}/${id(documentId)}`, withSignal(signal)),
  create: (type: StockDocumentType, document: StockDocumentInput) => requestData<StockDocument>(`${STOCK}/${DOCUMENT_ROUTES[type]}`, { method: 'POST', body: document }),
  update: (current: StockDocument, document: StockDocumentInput) =>
    requestData<StockDocument>(`${STOCK}/${DOCUMENT_ROUTES[current.documentType]}/${id(current.id)}`, { method: 'PUT', body: { document, rowVersion: current.rowVersion } }),
  preview: (type: StockDocumentType, document: StockDocumentInput) => requestData<StockPreview>(`${STOCK}/${DOCUMENT_ROUTES[type]}/preview`, { method: 'POST', body: document }),
  /** post (receipts, taggings), dispatch / receive (transfers), submit (adjustments, melts), close / cancel (any). */
  act: (current: StockDocument, action: string) =>
    requestData<StockDocument>(`${STOCK}/${DOCUMENT_ROUTES[current.documentType]}/${id(current.id)}/${action}`, { method: 'POST', body: { rowVersion: current.rowVersion } }),

  scan: (count: StockDocument, tagNo: string) => requestData<CountScanResult>(`${STOCK}/counts/${id(count.id)}/scan`, { method: 'POST', body: { tagNo: tagNo.trim() } }),
  countLot: (count: StockDocument, lotId: string, countedGrossWeight: number) =>
    requestData<StockDocument>(`${STOCK}/counts/${id(count.id)}/lots`, { method: 'POST', body: { lotId, countedGrossWeight } }),
  closeCount: (count: StockDocument) => requestData<CountCloseResult>(`${STOCK}/counts/${id(count.id)}/close`, { method: 'POST', body: { rowVersion: count.rowVersion } }),
};
