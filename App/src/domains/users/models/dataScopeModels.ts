/** Scope types of DataAccessScopes.md §1.1. */
export type DataScopeType = 'Unit' | 'OwnRecords' | 'AssignedRecords';

/** One stored scope row with the unit's facts for display. */
export interface DataScopeEntry {
  readonly scopeType: DataScopeType;
  readonly unitId: string | null;
  readonly unitCode: string | null;
  readonly unitName: string | null;
  readonly unitActive: boolean | null;
  readonly includeDescendants: boolean;
}

export interface ScopeUnit {
  readonly id: string;
  readonly code: string;
  readonly name: string;
}

/** What the rows mean in the organisation (computed by the server). */
export interface EffectiveDataScope {
  readonly allUnits: boolean;
  readonly units: readonly ScopeUnit[];
  readonly ownOnly: boolean;
  readonly assignedOnly: boolean;
}

/** GET/PUT /api/v1/users/{id}/data-scopes?organizationId= */
export interface UserDataScopes {
  readonly userId: string;
  readonly organizationId: string;
  readonly scopes: readonly DataScopeEntry[];
  readonly effective: EffectiveDataScope;
}

/** One row of the replace request (the complete set; empty = whole organisation). */
export interface DataScopeEntryRequest {
  readonly scopeType: DataScopeType;
  readonly unitId?: string;
  readonly includeDescendants?: boolean;
}

/** The Data access form: whole organisation or selected units, plus the own/assigned restrictions. */
export interface DataScopeFormValues {
  readonly mode: 'whole' | 'units';
  readonly unitIds: readonly string[];
  readonly includeDescendants: boolean;
  readonly ownOnly: boolean;
  readonly assignedOnly: boolean;
}

const unitRows = (scopes: readonly DataScopeEntry[]) => scopes.filter((s) => s.scopeType === 'Unit' && s.unitId);

/** True when the stored unit rows disagree on "include units below" (the form has one switch for all of them). */
export function hasMixedDescendants(scopes: readonly DataScopeEntry[]): boolean {
  return new Set(unitRows(scopes).map((s) => s.includeDescendants)).size > 1;
}

export function toFormValues(scopes: readonly DataScopeEntry[]): DataScopeFormValues {
  const units = unitRows(scopes);
  return {
    mode: units.length > 0 ? 'units' : 'whole',
    unitIds: units.map((s) => s.unitId ?? ''),
    includeDescendants: units.length === 0 || units.every((s) => s.includeDescendants),
    ownOnly: scopes.some((s) => s.scopeType === 'OwnRecords'),
    assignedOnly: scopes.some((s) => s.scopeType === 'AssignedRecords'),
  };
}

export function toScopeRequest(values: DataScopeFormValues): DataScopeEntryRequest[] {
  const units: DataScopeEntryRequest[] = values.mode === 'units'
    ? values.unitIds.map((unitId) => ({ scopeType: 'Unit', unitId, includeDescendants: values.includeDescendants }))
    : [];
  return [
    ...units,
    ...(values.ownOnly ? [{ scopeType: 'OwnRecords' as const }] : []),
    ...(values.assignedOnly ? [{ scopeType: 'AssignedRecords' as const }] : []),
  ];
}
