
/** A role in the role list (GET /api/v1/roles). */
export interface RoleSummary {
  readonly id: string;
  readonly code: string;
  readonly name: string;
  readonly description: string | null;
  readonly isSystem: boolean;
  /** System Administrator: holds every active permission; its permission set cannot be edited. */
  readonly grantsAll: boolean;
  readonly active: boolean;
  readonly permissionCount: number;
  readonly holderCount: number;
  readonly rowVersion: number;
}

/** A role with its granted permission keys (empty for a grants-all role). */
export interface Role {
  readonly id: string;
  readonly code: string;
  readonly name: string;
  readonly description: string | null;
  readonly isSystem: boolean;
  readonly grantsAll: boolean;
  readonly active: boolean;
  readonly permissionKeys: readonly string[];
  readonly rowVersion: number;
}

/** A permission of the catalogue registered by the services (RolePermissionManagement.md §1.1). */
export interface Permission {
  readonly id: string;
  readonly key: string;
  readonly module: string;
  readonly resource: string;
  readonly action: string;
  readonly description: string;
  readonly ownerService: string;
  /** Inactive: no longer declared by its service; it can be removed from roles but not added. */
  readonly active: boolean;
  /** Menu path the permission controls, e.g. "Administration › Users". */
  readonly menuPath: string | null;
}

/** One role of a user in one organisation (GET /api/v1/users/{id}/roles). */
export interface UserRole {
  readonly organizationId: string;
  readonly organizationCode: string;
  readonly organizationName: string;
  readonly roleId: string;
  readonly roleCode: string;
  readonly roleName: string;
  readonly roleActive: boolean;
  readonly grantsAll: boolean;
}

export interface CreateRoleValues {
  readonly code: string;
  readonly name: string;
  readonly description?: string;
}

export interface RoleDetailsValues {
  readonly name: string;
  readonly description?: string;
}

export interface CopyRoleValues {
  readonly code: string;
  readonly name: string;
}

/** Field limits of roles (same as the server, RolePermissionManagement.md §1.3). */
export const RoleLimits = { code: 50, name: 200, description: 500 } as const;

/** Role code: starts with a letter; letters, digits, '-' and '_'; stored as typed, unique ignoring case. */
export const ROLE_CODE_PATTERN = /^[A-Za-z][A-Za-z0-9_-]{1,49}$/;
