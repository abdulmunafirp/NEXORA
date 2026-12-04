import { Skeleton, Tabs } from 'antd';
import { LoadError } from '@/shared/components/LoadError';
import { PageHeader } from '@/shared/components/PageHeader';
import { HierarchyTab } from '../components/HierarchyTab';
import { UnitTypesTab } from '../components/UnitTypesTab';
import { useOrganizationReferenceData } from '../hooks/useOrganizationData';
import { ScreenHelpButton } from '@/domains/help/components/ScreenHelpButton';

/** Administration → Organisations (OrganizationManagement.md §1.4). */
export default function OrganizationsPage() {
  const { state, reload } = useOrganizationReferenceData();
  const body = () => {
    if (state.phase === 'failed' && !state.data) {
      return <LoadError error={state.error} onRetry={() => void reload()} />;
    }
    if (!state.data) {
      return <Skeleton active paragraph={{ rows: 8 }} />;
    }
    const { types, currencies } = state.data;
    return (
      <Tabs items={[
        { key: 'hierarchy', label: 'Hierarchy', children: <HierarchyTab types={types} currencies={currencies} /> },
        { key: 'types', label: 'Unit types', children: <UnitTypesTab types={types} onChanged={() => void reload()} /> },
      ]} />
    );
  };

  return (
    <div className="flex flex-col gap-6">
      <PageHeader title="Organisations" titleExtra={<ScreenHelpButton />} subtitle="Company structure: enterprise, legal entities, companies, branches, departments and warehouses." />
      {body()}
    </div>
  );
}
