import { Alert, Tag } from 'antd';
import type { EffectiveDataScope } from '../models/dataScopeModels';

function recordsText(effective: EffectiveDataScope): string {
  if (effective.ownOnly && effective.assignedOnly) return 'Only records they created or that are assigned to them.';
  if (effective.ownOnly) return 'Only records they created.';
  if (effective.assignedOnly) return 'Only records assigned to them.';
  return 'All records of these units.';
}

function UnitsPart({ effective }: { readonly effective: EffectiveDataScope }) {
  if (effective.allUnits) {
    return <p className="m-0">Units: the whole organisation.</p>;
  }
  if (effective.units.length === 0) {
    return <p className="m-0">Units: none – every selected unit is inactive, so the user sees no records here.</p>;
  }
  return (
    <div className="flex flex-wrap items-center gap-1">
      <span>Units:</span>
      {effective.units.map((unit) => <Tag key={unit.id} className="m-0">{unit.code}</Tag>)}
    </div>
  );
}

/** The effective access the stored rows give (computed by the server; DataAccessScopes.md §1.4 "summary"). */
export function DataScopeSummary({ effective }: { readonly effective: EffectiveDataScope }) {
  const nothing = !effective.allUnits && effective.units.length === 0;
  return (
    <Alert
      type={nothing ? 'warning' : 'info'}
      showIcon
      message="Effective access in this organisation"
      description={(
        <div className="flex flex-col gap-1">
          <UnitsPart effective={effective} />
          <p className="m-0">Records: {recordsText(effective)}</p>
        </div>
      )}
    />
  );
}
