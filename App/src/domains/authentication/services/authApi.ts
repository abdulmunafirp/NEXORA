import type { ApiEnvelope } from '@/shared/api/apiTypes';
import { requestData, requestJson, requestNoContent, type RequestOptions } from '@/shared/api/httpClient';
import type { ChangePasswordInput, TokenResponseDto } from '../models/authModels';

/**
 * The only module that calls /api/auth/* (IdentityAndAuthentication.md §1.13). Cookie-based calls send the refresh
 * cookie (credentials: include) and the CSRF header; the browser adds the Origin header. These calls never go through
 * the 401 recovery of the HTTP client (authenticate: false), so a failed refresh cannot recurse.
 */
const CSRF_HEADERS = { 'X-NEXORA-CSRF': '1' } as const;

function authOptions(body?: unknown, accessToken?: string | null): RequestOptions {
  return {
    method: 'POST',
    withCredentials: true,
    authenticate: false,
    headers: { ...CSRF_HEADERS, ...(accessToken ? { Authorization: `Bearer ${accessToken}` } : {}) },
    ...(body === undefined ? {} : { body }),
  };
}

export function login(username: string, password: string, rememberMe: boolean): Promise<TokenResponseDto> {
  return requestData<TokenResponseDto>('/api/auth/login', authOptions({ username, password, rememberMe }));
}

export function refresh(): Promise<TokenResponseDto> {
  return requestData<TokenResponseDto>('/api/auth/refresh', authOptions());
}

export function logout(): Promise<void> {
  return requestNoContent('/api/auth/logout', authOptions());
}

/**
 * Forced flow without a token (username in the body); voluntary flow with the current access token. Answers a new
 * token, or nothing (204) when the current session had already ended.
 */
export async function changePassword(input: ChangePasswordInput, accessToken: string | null): Promise<TokenResponseDto | null> {
  const payload = await requestJson<ApiEnvelope<TokenResponseDto> | null>('/api/auth/change-password', authOptions(input, accessToken));
  return payload?.data ?? null;
}

export function switchOrganization(organizationId: string, accessToken: string): Promise<TokenResponseDto> {
  return requestData<TokenResponseDto>('/api/auth/switch-organization', authOptions({ organizationId }, accessToken));
}
