import { requestData, type RequestOptions } from '@/shared/api/httpClient';

/** Phase 3 C8 self-service password reset (PasswordSelfServiceReset.md §1.2–§1.3). Anonymous: no token, no cookie. */
function publicPost(body: unknown): RequestOptions {
  return { method: 'POST', authenticate: false, body };
}

/** Always resolves the same way whether or not the account exists (202). */
export function requestPasswordReset(usernameOrEmail: string): Promise<null> {
  return requestData<null>('/api/auth/password/forgot', publicPost({ usernameOrEmail }));
}

export function resetPassword(token: string, newPassword: string, confirmPassword: string): Promise<null> {
  return requestData<null>('/api/auth/password/reset', publicPost({ token, newPassword, confirmPassword }));
}