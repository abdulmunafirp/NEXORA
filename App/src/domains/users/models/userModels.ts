export type IdentityProvisioning = 'Pending' | 'Provisioned';

/** Row of the user list (UserManagement.md §1.6). */
export interface UserListItem {
  readonly id: string;
  readonly username: string;
  readonly displayName: string;
  readonly email: string;
  readonly active: boolean;
  readonly identityStatus: IdentityProvisioning;
  readonly defaultOrganizationId: string | null;
  readonly lastLoginAt: string | null;
  /** Row version of this read: lets a row deactivate/reactivate the user (409 when someone changed it meanwhile). */
  readonly rowVersion: number;
}

/** What a status change needs: the user and the row version of the last read (a list row or a loaded user). */
export type UserVersion = Pick<UserListItem, 'id' | 'username' | 'rowVersion'>;

export interface UserOrganization {
  readonly organizationId: string;
  readonly code: string;
  readonly name: string;
  readonly active: boolean;
  readonly isDefault: boolean;
}

/** A user with assignments. `rowVersion` must be sent back on every change. Never contains credentials. */
export interface UserDetail {
  readonly id: string;
  readonly username: string;
  readonly email: string;
  readonly firstName: string;
  readonly lastName: string;
  readonly displayName: string;
  readonly phone: string | null;
  readonly active: boolean;
  readonly identityStatus: IdentityProvisioning;
  readonly defaultOrganizationId: string | null;
  readonly systemDefined: boolean;
  readonly deactivatedAt: string | null;
  readonly deactivatedReason: string | null;
  readonly lastLoginAt: string | null;
  readonly organizations: readonly UserOrganization[];
  readonly rowVersion: number;
}

/** Credential state from the Identity Service (no hash, no token). */
export interface IdentityUserStatus {
  readonly userId: string;
  readonly provisioned: boolean;
  readonly active: boolean;
  readonly passwordSet: boolean;
  readonly mustChangePassword: boolean;
  readonly lockedUntil: string | null;
  readonly failedLoginCount: number;
  readonly activeSessionCount: number;
  readonly lastLoginAt: string | null;
}

export interface UserProfileValues {
  readonly email: string;
  readonly firstName: string;
  readonly lastName: string;
  readonly phone?: string | null;
}

export interface UserAssignmentValues {
  readonly organizationIds: readonly string[];
  readonly defaultOrganizationId: string;
}

export interface CreateUserValues extends UserProfileValues, UserAssignmentValues {
  readonly username: string;
}

/** Field limits and rules of the API (checked on the server as well). */
/** Re-reading the credential state while a new user's login account is being created (asynchronous provisioning). */
export const IdentityProvisioningPolling = { intervalMs: 2000, maxWaitMs: 30000 } as const;

export const UserLimits ={ username: 100, email: 256, name: 100, phone: 30, reasonMin: 10, reasonMax: 500 } as const;
export const USERNAME_PATTERN = /^[a-zA-Z0-9._-]{3,100}$/;
