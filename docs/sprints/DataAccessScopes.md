This file defines **Data Access Scopes** requirements for this project.
Claude must follow these requirement specifications when generating application.

| Item | Value |
|---|---|
| Work packages | 1.6 Data-level access · data-scope part of 1.5 (query filters) · frontend part of 1.9 |
| Services | User Administration (owner of scopes), every service (enforcement through `Nexora.BuildingBlocks.Security` + EF Core query filters); Sample service adopts it as the reference implementation |
| Status | **Approved 2026-11-17** (all proposed defaults Q1–Q13 accepted; revised for `next_step.md` the same day) |
| Depends on | `OrganizationManagement.md`, `UserManagement.md`, `RolePermissionManagement.md` (runtime pattern), `AuditTrail.md` |
| Requirements | `BaseWorkflow.md` §5.6 (organisation, branch, department, warehouse, own-record, assigned-record access; permission does not grant all records), §7 (organisation-level isolation); plan §6.3, WP 1.6 |

---

## 1. Data Access Scopes

### 1.1 Scope definition (User Administration)
#### Key Entities
- **UserDataScope**: restricts which records a user may see and change **within one assigned organisation** (company).
- **Scope types**:

| Type | Meaning |
|---|---|
| `Unit` | Records belonging to the given organisation unit (branch, department, warehouse, business unit) and, when `include_descendants`, to all units below it |
| `OwnRecords` | Only records the user created |
| `AssignedRecords` | Only records explicitly assigned to the user (module-specific assignment field) |

#### Workflow / Process
1. `GET /api/v1/users/{id}/data-scopes?organizationId=` (`admin.data-scope.view`), `PUT` the same path (`admin.data-scope.edit`) replaces the set for that organisation.
2. Publishes `UserDataScopeChangedV1` `{ UserId, OrganizationId }` and an audit record with previous/new scopes; User Administration evicts `scope:{userId}:{organizationId}`.

#### Business Rules
- **No scope rows** for an assigned organisation → access to the whole organisation (all units below the company) (Q7).
- Several `Unit` rows are combined with OR (user sees branch A **or** branch B).
- `OwnRecords` / `AssignedRecords` further restrict the unit result (AND); if both are present they combine with OR (own or assigned).
- `Unit` rows must reference an active unit inside the organisation's subtree.
- A user cannot change their own scopes.

#### Table Design

TableName :user_data_scopes

| Field | Purpose | Data Type | Mandatory | Default | Reference Table |
|---|---|---|---|---|---|
| id | Primary key | uuid | Yes | | |
| user_id | User | uuid | Yes | | users |
| organization_id | Assigned organisation (company) the scope applies to | uuid | Yes | | organization_units |
| scope_type | `Unit`, `OwnRecords`, `AssignedRecords` | varchar(30) | Yes | | |
| unit_id | Unit for `Unit` scopes (null otherwise) | uuid | No | | organization_units |
| include_descendants | Include all units below `unit_id` | boolean | Yes | true | |

Unique (`user_id`, `organization_id`, `scope_type`, `unit_id`).

### 1.2 Scope evaluation and query filters (every service)
#### Key Entities
- **Effective data scope** for (user, organisation): `OrganizationId`, `AllUnits` flag or the expanded set of allowed unit ids, `OwnOnly`, `AssignedOnly`.
- **Scope cache**: Redis `scope:{userId}:{organizationId}`, TTL as permissions; fallback gRPC `PermissionService.GetDataScope`.
- **Entity markers** (Domain building block):

| Interface | Column | Filter |
|---|---|---|
| `IOrganizationScoped` (exists) | `organization_id` | Always: `organization_id = active org` |
| `IUnitScoped` (new) | `organization_unit_id` | When not `AllUnits`: `organization_unit_id IN allowed units` |
| `IOwnedRecord` (new) | `created_by` (existing audit field) | When `OwnOnly`: `created_by = current user` |
| `IAssignedRecord` (new) | `assigned_to_user_id` | When `AssignedOnly`: `assigned_to_user_id = current user` |

#### Workflow / Process
1. `IDataScope` (Security building block) resolves the effective scope once per request from Redis/gRPC.
2. Infrastructure building block registers **EF Core global query filters** for every entity implementing the markers, using `IDataScope`.
3. Writes: before saving an `IUnitScoped` / `IOrganizationScoped` entity, the unit of work checks that the target organisation and unit are inside the scope; otherwise `ForbiddenAccessException` (`data_scope.denied`, 403) and an audit record `authz.data-scope.denied`.
4. Lookups by id that are filtered out return **404** (not 403), so records outside scope are not disclosed.

#### Business Rules
- Permission and scope are both required (§5.6): `HasPermission` passes **and** the record is inside scope.
- Filters can only be bypassed by explicitly marked system operations (`IgnoreDataScope()` in infrastructure code, e.g. consumers and seeders); never from API controllers. Every bypass is code-reviewed.
- Message consumers run without a user: they use the organisation from the event and no unit filter.
- Inactive units in the scope are ignored.

#### Table Design
Each scoped entity in a service adds (where applicable):

| Field | Purpose | Data Type | Mandatory | Default | Reference Table |
|---|---|---|---|---|---|
| organization_id | Owning organisation (company) | uuid | Yes | | User Administration `organization_units` (by id, no FK across databases) |
| organization_unit_id | Owning unit (branch/department/warehouse) | uuid | Depends on entity | | User Administration `organization_units` (by id) |
| assigned_to_user_id | Assigned user (entities that support assignment) | uuid | No | | User Administration `users` (by id) |

Indexes: (`organization_id`, `organization_unit_id`) on every scoped table.

### 1.3 Reference implementation in the Sample service
#### Workflow / Process
- `SampleItem` becomes `IOrganizationScoped` + `IUnitScoped` + `IOwnedRecord`: new migration adds `organization_id` and `organization_unit_id` (create request takes the unit; organisation from the active `org` claim).
- Development seed creates sample items in two branches to demonstrate filtering.
- `docs/implementation` "Adding a new service" gains the rule: every business entity decides its scope markers.

#### Business Rules
- Creating an item in a unit outside the user's scope → 403 and audited.

#### Table Design

TableName :sample.sample_items (additional columns)

| Field | Purpose | Data Type | Mandatory | Default | Reference Table |
|---|---|---|---|---|---|
| organization_id | Owning organisation | uuid | Yes | | organization_units (by id) |
| organization_unit_id | Owning unit | uuid | Yes | | organization_units (by id) |

Existing rows (Development only) are assigned to the sample company/HQ branch by the migration's seed step.

### 1.4 Permissions, events and UI
- Permissions: `admin.data-scope.view`, `admin.data-scope.edit`.
- Event: `UserDataScopeChangedV1` `{ UserId, OrganizationId }`.
- UI: user screen → *Data access* tab per organisation: radio "Whole organisation" / "Selected units" (organisation tree with checkboxes, include-descendants toggle), checkboxes "Own records only", "Assigned records only"; summary of effective access.

---

## 2. Acceptance criteria
- A user scoped to branch `HQ` sees only `HQ` sample items in lists; reading a `DXB` item by id returns 404.
- Creating an item in `DXB` as that user returns 403 and produces an `authz.data-scope.denied` audit record.
- A user with no scope rows sees all items of the active organisation and none of another organisation.
- `OwnRecords` shows only the user's own items.
- Changing scopes takes effect on the next request without logout.

## CLAUDE **Important**
- Claude **must** show the execution task plans before directly modifying the existing code for any changes
- Never filter scope in controllers or the frontend only; enforcement lives in the query filters and the unit of work
- Any `IgnoreDataScope()` use must be justified in a code comment
