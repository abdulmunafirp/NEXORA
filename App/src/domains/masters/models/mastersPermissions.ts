import type { PartySide, PartyType } from './partyMasterModels';

/** Permission keys of the Masters screens (Party service, PartyMaster.md §1.11). UI hints only; the API enforces them. */
export const MastersPermissions = {
  customerView: 'parties.customer.view',
  customerCreate: 'parties.customer.create',
  customerEdit: 'parties.customer.edit',
  customerDeactivate: 'parties.customer.deactivate',
  customerExport: 'parties.customer.export',
  supplierView: 'parties.supplier.view',
  supplierCreate: 'parties.supplier.create',
  supplierEdit: 'parties.supplier.edit',
  supplierDeactivate: 'parties.supplier.deactivate',
  supplierExport: 'parties.supplier.export',
  taxIdReveal: 'parties.taxid.reveal',
  kycView: 'parties.kyc.view',
  kycEdit: 'parties.kyc.edit',
  migrationRun: 'parties.migration.run',
} as const;

export type PartyAction = 'view' | 'create' | 'edit' | 'deactivate' | 'export';

/** The permission key of an action on one side (customer / supplier). */
export function sidePermission(side: PartySide, action: PartyAction): string {
  return `parties.${side === 'Customer' ? 'customer' : 'supplier'}.${action}`;
}

/** The keys an action on a party of this type needs: its side's key, or both keys for a party that is both. */
export function typePermissions(type: PartyType, action: PartyAction): readonly string[] {
  if (type === 'Both') return [sidePermission('Customer', action), sidePermission('Supplier', action)];
  return [sidePermission(type, action)];
}
