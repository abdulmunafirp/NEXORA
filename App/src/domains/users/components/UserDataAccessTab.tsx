import { Alert, Select, Skeleton } from 'antd';
import { useState } from 'react';
import { useAuth } from '@/domains/authentication/hooks/authContext';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { OrganizationPermissions } from '@/domains/organizations/models/organizationPermissions';
import { LoadError } from '@/shared/components/LoadError';
import { useOrganizationSubtree, useUserDataScopes } from '../hooks/useUserData';
import type { UserDetail } from '../models/userModels';
import { UserPermissions } from '../models/userPermissions';
import { DataScopeEditor } from './DataScopeEditor';
import { DataScopeSummary } from './DataScopeSummary';

interface ScopeAccess {
  readonly editable: boolean;
  readonly isSelf: boolean;
  readonly canViewOrganizations: boolean;
}

/** Editing needs `admin.data-scope.edit` and is never allowed on the own user (the server enforces both). */
function useScopeAccess(user: UserDetail): ScopeAccess {
  const { has } = usePermissions();
  const isSelf = useAuth().session?.claims.userId === user.id;
  return { editable: has(UserPermissions.editDataScope) && !isSelf, isSelf, canViewOrganizations: has(OrganizationPermissions.view) };
}

function OrganizationScope({ user, organizationId, access }: { readonly user: UserDetail; readonly organizationId: string; readonly access: ScopeAccess }) {
  const scopes = useUserDataScopes(user.id, organizationId);
  const subtree = useOrganizationSubtree(organizationId, access.canViewOrganizations);
  if (scopes.state.phase === 'failed') return <LoadError error={scopes.state.error} onRetry={() => void scopes.reload()} />;
  if (subtree.state.phase === 'failed') return <LoadError error={subtree.state.error} onRetry={() => void subtree.reload()} />;
  const data = scopes.state.data;
  if (!data || subtree.state.phase === 'loading') return <Skeleton active />;
  return (
    <div className="flex flex-col gap-4">
      <DataScopeSummary effective={data.effective} />
      <DataScopeEditor data={data} subtree={subtree.state.data} editable={access.editable} onSaved={() => void scopes.reload()} />
    </div>
  );
}

/** Data access per assigned organisation (UserManagement.md §1.6, DataAccessScopes.md §1.4). */
export function UserDataAccessTab({ user }: { readonly user: UserDetail }) {
  const access = useScopeAccess(user);
  const [organizationId, setOrganizationId] = useState(user.defaultOrganizationId ?? user.organizations[0]?.organizationId);
  return (
    <div className="flex flex-col gap-4">
      {access.isSelf && <Alert type="info" showIcon message="You cannot change your own data access." />}
      <Select value={organizationId} onChange={setOrganizationId} aria-label="Organisation" options={user.organizations.map((o) => ({ value: o.organizationId, label: `${o.code} – ${o.name}` }))} />
      {organizationId
        ? <OrganizationScope key={organizationId} user={user} organizationId={organizationId} access={access} />
        : <Alert type="info" message="The user has no organisation assignments." />}
    </div>
  );
}
