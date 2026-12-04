This file defines **Role and Permission Management** requirements for this project.
Claude must follow these requirement specifications when generating application.

| Item | Value |
|---|---|
| Work packages | 1.4 Role and permission management · 1.5 Authorization runtime (frontend part of 1.9) |
| Services | User Administration (owner), every service (catalogue registration, permission evaluation through `Nexora.BuildingBlocks.Security`) |
| Status | **Approved 2026-11-17** (all proposed defaults Q1–Q13 accepted; revised for `next_step.md` the same day) |
| Depends on | `UserManagement.md`, `OrganizationManagement.md`, `AuditTrail.md` |
| Decisions | **Role-based authorization** (`next_step.md` item 7): users are granted roles per organisation, roles grant permissions, endpoints require a permission. Evaluation is server-side; tokens carry no roles or permissions (Q13, plan §6.2) |
| Requirements | `BaseWorkflow.md` §5.2 (RBAC), §5.3 (granularity), §5.4 (configurable hierarchy), §5.5 (server-side enforcement, audited denials); plan WP 1.4, 1.5 |

---

## 1. Role and Permission Management

**Authorization model (role-based):** `User —(per organisation)→ Role → Permission ← [HasPermission] endpoint`. A request is allowed when one of the user's active roles in the token's `org` grants the endpoint's permission. Roles are administered at runtime (no code change); permissions are declared by the services. Role checks are never hard-coded in endpoints (`[Authorize(Roles=…)]` is not used), so a role's rights can be changed by configuration alone. Data scopes (`DataAccessScopes.md`) are applied in addition.

### 1.1 Permission catalogue registration
Each service owns the list of permissions it enforces. User Administration collects them so administrators can grant them.

#### Key Entities
- **Permission**: `{module}.{resource}.{action}` key (e.g. `admin.user.deactivate`), description, owning service, action, active flag.
- **Permission catalogue** (per service, in code): static list declared next to the `[HasPermission]` usages; the building block adds `platform.dead-letter.view` / `.replay` to every service automatically.

#### Workflow / Process
1. On startup each service publishes `PermissionCatalogRegisteredV1` `{ ServiceName, CatalogHash, Permissions[{ Key, Description }] }` (only when the hash differs from the last published hash, stored locally).
2. User Administration upserts the permissions of that service: new keys are added as active; keys missing from the latest catalogue of that service are marked **inactive** (never deleted, so role history stays readable).
3. User Administration's own catalogue is registered in-process at startup.

#### Business Rules
- Key format: lower-case, three dot-separated segments, `[a-z][a-z0-9-]*` each, max 150 characters; the action segment should use the BaseWorkflow §5.3 vocabulary (`view`, `create`, `edit`, `delete`, `submit`, `approve`, `reject`, `cancel`, `post`, `reverse`, `export`, `print`, `configure`) or a documented specific verb (e.g. `deactivate`, `reset-password`, `replay`).
- A key is owned by exactly one service; a second service registering the same key is rejected and logged (error).
- Inactive permissions are ignored at evaluation time even if still mapped to roles.

#### Table Design

TableName :permissions

| Field | Purpose | Data Type | Mandatory | Default | Reference Table |
|---|---|---|---|---|---|
| id | Primary key | uuid | Yes | | |
| key | Permission key `{module}.{resource}.{action}` (unique) | varchar(150) | Yes | | |
| module | First key segment | varchar(50) | Yes | | |
| resource | Second key segment | varchar(50) | Yes | | |
| action | Third key segment | varchar(50) | Yes | | |
| description | Human-readable description | varchar(300) | Yes | | |
| owner_service | Service that declares the permission | varchar(100) | Yes | | |
| active | Present in the owner's latest catalogue | boolean | Yes | true | |
| registered_at | Last time the owner registered it | timestamptz | Yes | | |

TableName :permission_catalog_registrations

| Field | Purpose | Data Type | Mandatory | Default | Reference Table |
|---|---|---|---|---|---|
| service_name | Registering service (primary key) | varchar(100) | Yes | | |
| catalog_hash | Hash of the last registered catalogue | varchar(64) | Yes | | |
| permission_count | Number of keys in the catalogue | integer | Yes | | |
| registered_at | Last registration time | timestamptz | Yes | | |

### 1.2 Configurable permission hierarchy and menu metadata
BaseWorkflow §5.4 requires the Module → Feature → Permission hierarchy and menus to be configurable without code changes.

#### Key Entities
- **MenuItem**: node of the navigation/permission tree (module, feature or screen) with title, icon, route, order, and the permission that controls its visibility.

#### Workflow / Process
1. Seed: Administration (Organisations, Users, Roles, Permissions, Data scopes, Login history, Audit log, Settings), Platform (Dead letters), Sample.
2. `admin.menu.configure` lets an administrator add, rename, reorder, re-parent and deactivate menu items and change the controlling permission.
3. The permissions screen shows permissions grouped by menu item (falling back to module/resource grouping for permissions not attached to a menu item).

#### Business Rules
- `route` is a frontend route that exists in the app's route registry; unknown routes are rejected (the frontend publishes its route list as static configuration `App/src/app/routes.json`, also used for validation).
- A menu item with no visible children and no route is hidden.
- Menu visibility is convenience only; every API checks permissions server-side.

#### Table Design

TableName :menu_items

| Field | Purpose | Data Type | Mandatory | Default | Reference Table |
|---|---|---|---|---|---|
| id | Primary key | uuid | Yes | | |
| parent_id | Parent node | uuid | No | | menu_items |
| code | Stable code: letters (A–Z, a–z), digits, `.`, `-`, starting with a letter; stored as typed, unique ignoring case | varchar(100) | Yes | | |
| title | Display title | varchar(200) | Yes | | |
| icon | `@ant-design/icons` name | varchar(100) | No | | |
| route | Frontend route (screens only) | varchar(300) | No | | |
| permission_key | Permission required to see the item | varchar(150) | No | | permissions (key) |
| sort_order | Order among siblings | integer | Yes | 0 | |
| active | Visible in navigation | boolean | Yes | true | |

### 1.3 Roles and role–permission mapping
#### Key Entities
- **Role**: named set of permissions (e.g. Accountant).
- **System Administrator**: seeded system role that implicitly holds every active permission (`grants_all`).
- **RolePermission**: permission granted by a role.

#### Workflow / Process
1. `POST/PUT /api/v1/roles` (`admin.role.create` / `admin.role.edit`), `GET /api/v1/roles` (`admin.role.view`), `POST /api/v1/roles/{id}/deactivate|reactivate` (`admin.role.deactivate`).
2. `PUT /api/v1/roles/{id}/permissions` (`admin.role.assign-permissions`) replaces the role's permission set (permission matrix screen).
3. Every change publishes `RolePermissionsChangedV1` `{ RoleId, AffectedUserIds }` and `AuditRecordedV1` with previous and new values (added/removed keys).
4. `POST /api/v1/roles/{id}/copy` creates a new role from an existing one.

#### Business Rules
- Role `code`: letters, digits, `-`, `_`, starting with a letter; stored as typed (only trimmed), unique ignoring letter case, immutable; `name` unique
- System roles (`is_system`) cannot be edited, deactivated or have permissions changed; System Administrator grants all active permissions without mapping rows.
- Deactivated roles grant nothing but keep their mappings.
- Only active permissions can be added to a role.

#### Table Design

TableName :roles

| Field | Purpose | Data Type | Mandatory | Default | Reference Table |
|---|---|---|---|---|---|
| id | Primary key | uuid | Yes | | |
| code | Stable role code (unique ignoring case, stored as typed) | varchar(50) | Yes | | |
| name | Display name (unique) | varchar(200) | Yes | | |
| description | Purpose of the role | varchar(500) | No | | |
| is_system | Seeded, protected role | boolean | Yes | false | |
| grants_all | Holds every active permission (System Administrator only) | boolean | Yes | false | |
| active | Whether the record is active (replaces the text `status`, next_step.md 2026-11-21) | boolean | Yes | true | |

TableName :role_permissions

| Field | Purpose | Data Type | Mandatory | Default | Reference Table |
|---|---|---|---|---|---|
| role_id | Role | uuid | Yes | | roles |
| permission_id | Granted permission | uuid | Yes | | permissions |
| granted_at | When it was granted | timestamptz | Yes | now() | |
| granted_by | Who granted it | varchar(100) | Yes | | |

Primary key (`role_id`, `permission_id`). Changes are audited through `AuditRecordedV1`.

### 1.4 User–role assignment
#### Key Entities
- **UserRole**: a role granted to a user **within one organisation** (Q6), so the same person can be Accountant in one company and Viewer in another.

#### Workflow / Process
1. `GET /api/v1/users/{id}/roles?organizationId=`, `PUT /api/v1/users/{id}/roles` `{ organizationId, roleIds[] }` (`admin.user.assign-roles`).
2. Publishes `UserRolesChangedV1` `{ UserId, OrganizationId }` and an audit record with previous/new role sets.

#### Business Rules
- The organisation must be one of the user's assignments (`UserManagement.md` §1.2).
- A user cannot change their own role assignments.
- Removing the System Administrator role from the last active holder → 409.

#### Table Design

TableName :user_roles

| Field | Purpose | Data Type | Mandatory | Default | Reference Table |
|---|---|---|---|---|---|
| id | Primary key | uuid | Yes | | |
| user_id | User | uuid | Yes | | users |
| role_id | Role | uuid | Yes | | roles |
| organization_id | Organisation in which the role applies | uuid | Yes | | organization_units |

Unique (`user_id`, `role_id`, `organization_id`).

### 1.5 Authorization runtime (every service)
Replaces the Phase 0 `DenyAllPermissionEvaluator` / `DevelopmentPermissionEvaluator` with real evaluation.

#### Key Entities
- **Effective permissions** for (user, organisation): union of active permissions of the user's active roles in that organisation; all active permissions for System Administrator; empty for inactive users.
- **Permission cache**: Redis key `perm:{userId}:{organizationId}` → set of keys, TTL 10 minutes (configurable `Authorization:CacheTtlSeconds`).

#### Workflow / Process
1. `[HasPermission("x.y.z")]` → `RemotePermissionEvaluator` (Security building block): read `sub` (NEXORA user id) and `org` claims from the validated JWT.
2. Redis hit → decide. Miss → gRPC `PermissionService.GetEffectivePermissions(userId, organizationId)` on User Administration → store in Redis → decide.
3. User Administration evicts `perm:{userId}:*` after committing `UserRolesChangedV1`, `RolePermissionsChangedV1` (affected users), user deactivation/reactivation and assignment changes.
4. `GET /api/v1/me/permissions?organizationId=` returns the effective keys and the filtered menu tree for the UI.

#### Business Rules
- **Fail closed**: missing `org` claim, organisation not assigned, inactive user → no permissions (403). If both Redis and the gRPC call fail → 503 `AUTHORIZATION_UNAVAILABLE` (not cached, not counted as a denial).
- Redis is never the system of record (plan §4.4); a cache flush only costs latency.
- `DevelopmentPermissionEvaluator` remains available only when `Security:DevelopmentGrantAll=true` **and** the environment is Development; the default becomes the real evaluator (Sample service included).
- gRPC calls carry the caller's bearer token; `PermissionService` itself requires an authenticated caller.

#### Table Design
No tables (Redis + existing tables).

### 1.6 Auditing denied access
#### Workflow / Process
- When `HasPermission` denies a request, the Security building block publishes `AuditRecordedV1` (category `Security`, action `authz.permission.denied`, outcome `Denied`, entity = HTTP method + route template, metadata = required permission, organisation, client IP) through the durable outbox.

#### Business Rules
- One audit record per denied request; no request body is recorded.
- Denials caused by an unavailable authorization service (503) are logged but not audited as denials.

#### Table Design
None (Audit Service stores the records).

### 1.7 UI
- `Administration → Roles`: role list, create/edit, copy, deactivate.
- **Permission matrix**: rows = permissions grouped by menu hierarchy/module, columns = roles (or one role with checkboxes); save replaces the role's set.
- User roles tab per organisation on the user screen.
- Navigation menu built from `GET /api/v1/me/permissions` after login and after organisation switch.

---

## 2. Acceptance criteria
- Starting a service registers its catalogue; removing a key from code marks it inactive after restart.
- A user with no roles in the active organisation gets 403 on every protected endpoint, and each 403 is in the audit trail.
- Granting a role takes effect on the next request (cache evicted), without logout.
- Deactivating a role or user removes access on the next request.
- System Administrator can call every endpoint; its role cannot be edited; the last holder cannot lose it.
- Menus show only items whose permission the user holds in the active organisation.
- With Redis stopped, authorization still works via gRPC; with User Administration also stopped, protected endpoints return 503.

## CLAUDE **Important**
- Claude **must** show the execution task plans before directly modifying the existing code for any changes
- Never put permissions or roles into tokens; never hard-code role names in endpoints (`[Authorize(Roles=…)]`); authorize only through `[HasPermission]`
- Every new endpoint in any service declares a permission from that service's catalogue
- Segregation of duties (approval rules, §5.7) belongs to the Workflow Service in Phase 2 and is out of scope here
