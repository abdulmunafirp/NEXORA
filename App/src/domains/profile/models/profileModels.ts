/** An organisation the signed-in user is assigned to (UserManagement.md §1.2). */
export interface MyOrganization {
  readonly organizationId: string;
  readonly code: string;
  readonly name: string;
  readonly active: boolean;
  readonly isDefault: boolean;
}

/**
 * Response of GET /api/v1/me (UserManagement.md §1.1 step 5). `activeOrganizationId` is the organisation of the current
 * session; `rowVersion` must be sent back with a profile update.
 */
export interface MyProfile {
  readonly id: string;
  readonly username: string;
  readonly email: string;
  readonly firstName: string;
  readonly lastName: string;
  readonly displayName: string;
  readonly phone: string | null;
  readonly activeOrganizationId: string | null;
  readonly defaultOrganizationId: string | null;
  readonly organizations: readonly MyOrganization[];
  readonly rowVersion: number;
}

/** The fields a user may change on their own profile (email, username and assignments are administrator-only). */
export interface MyProfileValues {
  readonly firstName: string;
  readonly lastName: string;
  readonly phone?: string | null;
}

/** One row of the own login history (IdentityAndAuthentication.md §1.10). Never contains a password. */
export interface LoginAttempt {
  readonly id: string;
  readonly usernameAttempted: string;
  readonly result: string;
  readonly clientIp: string | null;
  readonly userAgent: string | null;
  readonly occurredAt: string;
}

/** Results of login_attempts (IdentityAndAuthentication.md §1.4), for the result filter. */
export const LOGIN_RESULTS = [
  'Succeeded', 'InvalidCredentials', 'Locked', 'Disabled', 'PasswordNotSet', 'NoOrganization',
  'PasswordChangeRequired', 'LoggedOut', 'RefreshReuseDetected',
] as const;

/** Field limits of the API (checked on the server as well). */
export const ProfileLimits = { name: 100, phone: 30 } as const;
