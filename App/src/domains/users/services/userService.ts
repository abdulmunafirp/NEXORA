import type { PagedResult } from '@/shared/api/apiTypes';
import { requestBlob, requestData } from '@/shared/api/httpClient';
import { toCriteriaParams, toListParams, type ExportResult, type TableQuery } from '@/shared/components/data-table';
import type { DataScopeEntryRequest, UserDataScopes } from '../models/dataScopeModels';
import type {
  CreateUserValues,
  IdentityUserStatus,
  UserAssignmentValues,
  UserDetail,
  UserListItem,
  UserProfileValues,
  UserVersion,
} from '../models/userModels';

const USERS = '/api/v1/users';
const IDENTITY_USERS = '/api/v1/identity/users';
const userUrl = (id: string, suffix = '') => `${USERS}/${encodeURIComponent(id)}${suffix}`;
const identityUrl = (id: string, suffix: string) => `${IDENTITY_USERS}/${encodeURIComponent(id)}/${suffix}`;

/** User profile API (User Administration). Never sends or receives a password. */
export const userService = {
  /** One page; table search, column searches (username, displayName, email), filters (status, identityStatus) and sort. */
  search: (query: TableQuery, signal?: AbortSignal) =>
    requestData<PagedResult<UserListItem>>(`${USERS}?${toListParams(query)}`, signal ? { signal } : {}),
  /** Every user matching the same criteria (needs `admin.user.export`; audited by the server). */
  export: (query: TableQuery) => requestData<ExportResult<UserListItem>>(`${USERS}/export?${toCriteriaParams(query)}`),
  get: (id: string, signal?: AbortSignal) => requestData<UserDetail>(userUrl(id), signal ? { signal } : {}),
  /** A user's profile picture (needs `admin.user.view`), or null when none. */
  avatar: (id: string, signal?: AbortSignal) => requestBlob(userUrl(id, '/avatar'), signal ? { signal } : {}),
  create: (values: CreateUserValues) => requestData<UserDetail>(USERS, { method: 'POST', body: values }),
  update: (user: UserDetail, values: UserProfileValues, defaultOrganizationId: string) =>
    requestData<UserDetail>(userUrl(user.id), { method: 'PUT', body: { ...values, defaultOrganizationId, rowVersion: user.rowVersion } }),
  replaceOrganizations: (user: UserDetail, values: UserAssignmentValues) =>
    requestData<UserDetail>(userUrl(user.id, '/organizations'), { method: 'PUT', body: { ...values, rowVersion: user.rowVersion } }),
  /** Works from a list row or a loaded user: only the id and the row version of the last read are sent. */
  deactivate: (user: UserVersion, reason: string) =>
    requestData<UserDetail>(userUrl(user.id, '/deactivate'), { method: 'POST', body: { reason, rowVersion: user.rowVersion } }),
  reactivate: (user: UserVersion) => requestData<UserDetail>(userUrl(user.id, '/reactivate'), { method: 'POST', body: { rowVersion: user.rowVersion } }),
};

const dataScopeUrl = (userId: string, organizationId: string) =>
  `${userUrl(userId, '/data-scopes')}?${new URLSearchParams({ organizationId }).toString()}`;

/** Data scopes of a user per assigned organisation (DataAccessScopes.md §1.1). */
export const dataScopeService = {
  get: (userId: string, organizationId: string, signal?: AbortSignal) =>
    requestData<UserDataScopes>(dataScopeUrl(userId, organizationId), signal ? { signal } : {}),
  replace: (userId: string, organizationId: string, scopes: readonly DataScopeEntryRequest[]) =>
    requestData<UserDataScopes>(dataScopeUrl(userId, organizationId), { method: 'PUT', body: { scopes } }),
};

/** Credential and session administration (Identity Service, IdentityAndAuthentication.md §1.9). */
export const identityAdminService = {
  status: (id: string, signal?: AbortSignal) => requestData<IdentityUserStatus>(identityUrl(id, 'status'), signal ? { signal } : {}),
  /** The generated temporary password is returned once; the caller shows it and keeps it nowhere. */
  setTemporaryPassword: (id: string) =>
    requestData<{ temporaryPassword: string; mustChangePassword: boolean }>(identityUrl(id, 'temporary-password'), { method: 'POST' }),
  unlock: (id: string) => requestData<IdentityUserStatus>(identityUrl(id, 'unlock'), { method: 'POST' }),
  revokeSessions: (id: string) => requestData<IdentityUserStatus>(identityUrl(id, 'sessions/revoke'), { method: 'POST' }),
};
