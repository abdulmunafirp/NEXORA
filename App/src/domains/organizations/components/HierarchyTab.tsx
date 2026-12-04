import { PlusOutlined } from '@ant-design/icons';
import { Button, Card, Skeleton } from 'antd';
import { useRef, useState } from 'react';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { LoadError } from '@/shared/components/LoadError';
import { useViewport } from '@/shared/layout/useViewport';
import { insetCardHeaderStyles } from '@/shared/theme/theme';
import { useOrganizationTree } from '../hooks/useOrganizationData';
import { OrganizationPermissions } from '../models/organizationPermissions';
import type { Currency, OrganizationUnit, OrganizationUnitType } from '../models/organizationModels';
import { CreateUnitDialog } from './CreateUnitDialog';
import { OrganizationDetailPanel } from './OrganizationDetailPanel';
import { OrganizationTree } from './OrganizationTree';

interface HierarchyTabProps {
  readonly types: readonly OrganizationUnitType[];
  readonly currencies: readonly Currency[];
}

/**
 * The selected unit. Below `lg` the details card sits under the tree, so choosing a unit scrolls it into view;
 * side by side (desktop) nothing moves.
 */
function useUnitSelection() {
  const stacked = !useViewport().isDesktop;
  const detailsRef = useRef<HTMLDivElement>(null);
  const [selectedId, setSelectedId] = useState<string | null>(null);
  const select = (id: string | null) => {
    setSelectedId(id);
    if (!stacked || !id) return;
    requestAnimationFrame(() => detailsRef.current?.scrollIntoView({ behavior: 'smooth', block: 'start' }));
  };
  return { selectedId, select, detailsRef };
}

/** Tree on the left, details of the selected unit on the right; stacked on phones and tablets (OrganizationManagement.md §1.4). */
export function HierarchyTab({ types, currencies }: HierarchyTabProps) {
  const { state, reload } = useOrganizationTree();
  const { selectedId, select: setSelectedId, detailsRef } = useUnitSelection();
  const [creatingUnder, setCreatingUnder] = useState<OrganizationUnit | null | undefined>(undefined);
  const canCreate = usePermissions().has(OrganizationPermissions.create);
  if (state.phase === 'failed' && !state.data) {
    return <LoadError error={state.error} onRetry={() => void reload()} />;
  }
  const nodes = state.data ?? [];
  const created = (unit: OrganizationUnit) => {
    setCreatingUnder(undefined);
    setSelectedId(unit.id);
    void reload();
  };

  return (
    <div className="grid grid-cols-1 gap-6 lg:grid-cols-[minmax(280px,2fr)_3fr]">
      <Card title="Hierarchy" styles={insetCardHeaderStyles} extra={nodes.length === 0 && canCreate && <Button size="small" icon={<PlusOutlined />} onClick={() => setCreatingUnder(null)}>Root unit</Button>}>
        {state.data ? <OrganizationTree nodes={nodes} selectedId={selectedId} onSelect={setSelectedId} /> : <Skeleton active />}
      </Card>
      <div ref={detailsRef} className="scroll-mt-4">
        <Card title="Details" styles={insetCardHeaderStyles}>
          <OrganizationDetailPanel unitId={selectedId} currencies={currencies} onChanged={() => void reload()} onAddChild={setCreatingUnder} />
        </Card>
      </div>
      {creatingUnder !== undefined && (
        <CreateUnitDialog parent={creatingUnder} types={types} currencies={currencies} onClose={() => setCreatingUnder(undefined)} onCreated={created} />
      )}
    </div>
  );
}
