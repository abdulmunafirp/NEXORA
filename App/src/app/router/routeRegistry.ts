import registry from '../routes.json';

/** One entry of the frontend route registry (app/routes.json, RolePermissionManagement.md §1.2, S4-Q2). */
export interface RegisteredRoute {
  readonly path: string;
  readonly title: string;
  readonly permission: string | null;
}

/** The routes menu items may point to (the server validates menu routes against its identical copy). */
export const registeredRoutes: readonly RegisteredRoute[] = registry.routes;
