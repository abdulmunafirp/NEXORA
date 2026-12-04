import type { PagedResult } from '@/shared/api/apiTypes';
import { requestBlob, requestData } from '@/shared/api/httpClient';
import { toCriteriaParams, toListParams, type ExportResult, type TableQuery } from '@/shared/components/data-table';
import type { LoginAttempt, MyProfile, MyProfileValues } from '../models/profileModels';

const ME = '/api/v1/me';
const MY_LOGIN_HISTORY = '/api/v1/me/login-history';

/**
 * The signed-in user's own data: profile and assignments (User Administration) and login history of the last 90 days
 * (Identity). Any signed-in user; no permission needed.
 */
export const profileService = {
  get: (signal?: AbortSignal) => requestData<MyProfile>(ME, signal ? { signal } : {}),
  update: (profile: MyProfile, values: MyProfileValues) =>
    requestData<MyProfile>(ME, { method: 'PUT', body: { ...values, phone: values.phone || null, rowVersion: profile.rowVersion } }),
  /** Own profile picture, or null when none. */
  avatar: (signal?: AbortSignal) => requestBlob(`${ME}/avatar`, signal ? { signal } : {}),
  /** Sets the own picture: a PNG, JPEG or WebP file as base64 (checked again by the server). */
  setAvatar: (contentType: string, data: string) =>
    requestData<{ contentType: string; size: number; updatedAt: string }>(`${ME}/avatar`, { method: 'PUT', body: { contentType, data } }),
  removeAvatar: () => requestData<unknown>(`${ME}/avatar`, { method: 'DELETE' }),
  /** One page of the own history: result filter, search (IP address, browser) and sort. */
  loginHistory: (query: TableQuery, signal?: AbortSignal) =>
    requestData<PagedResult<LoginAttempt>>(`${MY_LOGIN_HISTORY}?${toListParams(query)}`, signal ? { signal } : {}),
  /** The whole own history with the same criteria (own rows only; audited by the server). */
  exportLoginHistory: (query: TableQuery) =>
    requestData<ExportResult<LoginAttempt>>(`${MY_LOGIN_HISTORY}/export?${toCriteriaParams(query)}`),
};
