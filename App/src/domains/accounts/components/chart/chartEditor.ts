import type { AccountGroup, AccountTypeCode, LedgerAccount } from '../../models/chartModels';

/**
 * What the chart screen is editing in its drawer: a group (new root of a type, new child of a parent, or an existing
 * group) or an account (new under a group, or an existing account).
 */
export type ChartEditor =
  | { readonly kind: 'group'; readonly group: AccountGroup | null; readonly parent: AccountGroup | null; readonly typeCode: AccountTypeCode | null }
  | { readonly kind: 'account'; readonly account: LedgerAccount | null; readonly groupId: string; readonly typeCode: AccountTypeCode };
