/** A node of the navigation tree, already filtered to the user's permissions by the server (RolePermissionManagement.md §1.2). */
export interface MenuNode {
  readonly id: string;
  readonly code: string;
  readonly title: string;
  readonly icon: string | null;
  readonly route: string | null;
  readonly permissionKey: string | null;
  readonly sortOrder: number;
  readonly children: readonly MenuNode[];
}

/** Response of GET /api/v1/me/permissions: effective permission keys and visible menu in one organisation (§1.5). */
export interface EffectivePermissionsDto {
  readonly organizationId: string;
  readonly permissions: readonly string[];
  readonly menu: readonly MenuNode[];
}

/** Loading state of the signed-in user's permissions. */
export type PermissionsStatus = 'idle' | 'loading' | 'loaded' | 'failed';
