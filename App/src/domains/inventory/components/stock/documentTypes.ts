import { StockPermissions, type StockDocumentType } from '../../models/stockModels';

/** How the line grid of a document type works (StockManagement.md §1.5–§1.11). */
export type LineMode = 'receipt' | 'tagging' | 'transfer' | 'adjustment' | 'melt' | 'count';

export interface StockDocumentConfig {
  readonly type: StockDocumentType;
  readonly route: string;
  readonly title: string;
  readonly subtitle: string;
  readonly noun: string;
  readonly createPermission: string;
  /** The action that ends the draft: post, dispatch (transfers) or submit (to Workflow). */
  readonly action: { readonly key: 'post' | 'dispatch' | 'submit'; readonly label: string; readonly permission: string } | null;
  readonly lineMode: LineMode;
  readonly reasonRequired: boolean;
}

export const STOCK_DOCUMENT_CONFIGS: Readonly<Record<StockDocumentType, StockDocumentConfig>> = {
  Receipt: {
    type: 'Receipt', route: '/inventory/receipts', title: 'Opening stock', noun: 'receipt', lineMode: 'receipt', reasonRequired: false,
    subtitle: 'Stock on hand when NEXORA starts: tagged pieces and lots with their cost. No journal is posted (the opening balances carry the value).',
    createPermission: StockPermissions.receiptCreate, action: { key: 'post', label: 'Post', permission: StockPermissions.receiptCreate },
  },
  Tagging: {
    type: 'Tagging', route: '/inventory/taggings', title: 'Tagging', noun: 'tagging', lineMode: 'tagging', reasonRequired: false,
    subtitle: 'Pieces made from an untagged jewellery lot: each piece gets its tag number and its share of the lot cost.',
    createPermission: StockPermissions.tagCreate, action: { key: 'post', label: 'Post', permission: StockPermissions.tagCreate },
  },
  Transfer: {
    type: 'Transfer', route: '/inventory/transfers', title: 'Transfers', noun: 'transfer', lineMode: 'transfer', reasonRequired: false,
    subtitle: 'Moves within a branch post at once; transfers to another branch are dispatched (in transit) and received there.',
    createPermission: StockPermissions.transferCreate, action: { key: 'dispatch', label: 'Dispatch', permission: StockPermissions.transferCreate },
  },
  Adjustment: {
    type: 'Adjustment', route: '/inventory/adjustments', title: 'Adjustments', noun: 'adjustment', lineMode: 'adjustment', reasonRequired: true,
    subtitle: 'Write-offs and found stock. Submitted for approval (Approval rules, type Stock adjustment); the approved adjustment posts its journal.',
    createPermission: StockPermissions.adjustmentCreate, action: { key: 'submit', label: 'Submit', permission: StockPermissions.adjustmentPost },
  },
  Melt: {
    type: 'Melt', route: '/inventory/melting', title: 'Melting', noun: 'melt', lineMode: 'melt', reasonRequired: true,
    subtitle: 'Pieces and lot weights melted into a new metal lot at the measured purity; the loss is valued and posted after approval.',
    createPermission: StockPermissions.meltCreate, action: { key: 'submit', label: 'Submit', permission: StockPermissions.meltPost },
  },
  Count: {
    type: 'Count', route: '/inventory/counts', title: 'Stock counts', noun: 'count', lineMode: 'count', reasonRequired: false,
    subtitle: 'Scan the pieces of one location and weigh its lots; closing lists what is missing or misplaced and drafts an adjustment.',
    createPermission: StockPermissions.countManage, action: null,
  },
};
