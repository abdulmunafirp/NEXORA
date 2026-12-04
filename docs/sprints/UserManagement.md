This file defines **User Management** requirements for this project.
Claude must follow these requirement specifications when generating application.

| Item | Value |
|---|---|
| Work package | 1.3 User management (frontend part of 1.9) |
| Services | User Administration (owner of the user record), Identity (credentials and sessions, see `IdentityAndAuthentication.md` §1.9) |
| Status | **Approved 2026-11-17** (all proposed defaults Q1–Q13 accepted; revised for `next_step.md` the same day) |
| Depends on | `OrganizationManagement.md` (assignments), `IdentityAndAuthentication.md` (provisioning), `AuditTrail.md` |
| Decisions | D1 (revised): credentials (password hashes, lockout, sessions) live only in the Identity Service database `nexora_identity`; User Administration stores the business profile. The user id is the same in both services and is the token `sub` |
| Requirements | `BaseWorkflow.md` §2.1 (user creation, activation/deactivation, organisation access, auditing); plan WP 1.3, §6.2 (bootstrap admin) |

---

## 1. User Management

### 1.1 User profile
#### Key Entities
- **User**: business identity of a person using NEXORA: username, email, names, contact, status, provisioning state, default organisation.

#### Workflow / Process
1. Create (`POST /api/v1/users`, `admin.user.create`): validate → save with `active = true`, `identity_status = Pending` → in the same transaction publish `UserCreatedV1` and `AuditRecordedV1` (`admin.user.created`).
2. Identity creates its local credential record (no password yet) and replies with `UserIdentityProvisionedV1` → `identity_status = Provisioned`. Processing failures follow the normal retry → dead letter → replay path (F7); there is no separate "failed" state.
3. Edit (`PUT /api/v1/users/{id}`, `admin.user.edit`): email, names, phone, default organisation → `UserUpdatedV1` + audit with previous/new values.
4. Read: `GET /api/v1/users` (search by username/name/email, filter by `active` (`true`/`false`) and organisation, paged), `GET /api/v1/users/{id}`.
5. Own profile: `GET /api/v1/me` (profile, assigned organisations, active organisation) and `PUT /api/v1/me` (names and phone only).

#### Business Rules
- `username`: 3–100 characters, letters, digits, `.`, `_`, `-`; stored lower-case; unique (case-insensitive); **immutable** after creation (Q8).
- `email`: valid address, unique (case-insensitive).
- A user cannot log in until `identity_status = Provisioned` and a password is set (§1.4).
- `last_login_at` is a projection updated from `UserLoginRecordedV1` (Identity).
- No passwords, password hashes or tokens are ever stored or returned by User Administration.

#### Table Design

TableName :users

| Field | Purpose | Data Type | Mandatory | Default | Reference Table |
|---|---|---|---|---|---|
| id | Primary key (also `identity_users.user_id` and the token `sub` claim) | uuid | Yes | | |
| username | Login name (lower-case, unique, immutable) | varchar(100) | Yes | | |
| email | Email address (unique, case-insensitive) | varchar(256) | Yes | | |
| first_name | Given name | varchar(100) | Yes | | |
| last_name | Family name | varchar(100) | Yes | | |
| display_name | Name shown in the UI (default: first + last) | varchar(200) | Yes | | |
| phone | Contact phone | varchar(30) | No | | |
| active | Whether the user is active (replaces the text `status`
| identity_status | `Pending`, `Provisioned` | varchar(30) | Yes | Pending | |
| default_organization_id | Organisation activated at login when none is active | uuid | No | | organization_units |
| system_defined | System-defined record: the seeded initial administrator (renamed from is_system_bootstrap, 2026-11-21) | boolean | Yes | false | |
| deactivated_at | When the user was last deactivated | timestamptz | No | | |
| deactivated_reason | Reason entered by the administrator | varchar(500) | No | | |
| last_login_at | Last successful login (projection from Identity) | timestamptz | No | | |

Indexes: unique (`lower(username)`), unique (`lower(email)`).

### 1.2 User–organisation assignments
A user works in one or more organisations (financial entities). The active organisation becomes the `org` claim and the context for permissions (`RolePermissionManagement.md`) and data scopes (`DataAccessScopes.md`).

#### Key Entities
- **UserOrganization**: assignment of a user to a financial-entity organisation unit (Company type, `is_financial_entity = true`).

#### Workflow / Process
1. `GET /api/v1/users/{id}/organizations`, `PUT /api/v1/users/{id}/organizations` (`admin.user.edit`) replaces the set and the default.
2. Changes publish `UserUpdatedV1` (assignments changed) and an audit record with the previous and new set.
3. Identity updates its local copy of the assignments from `UserUpdatedV1`; sessions whose active organisation was removed switch to the default organisation at their next refresh (`IdentityAndAuthentication.md` §1.9).

#### Business Rules
- Only active financial-entity units can be assigned (finer-grained branch/department access is handled by data scopes).
- An active user must have at least one assignment and exactly one default.
- Assignments to inactive units are kept but ignored at runtime.

#### Table Design

TableName :user_organizations

| Field | Purpose | Data Type | Mandatory | Default | Reference Table |
|---|---|---|---|---|---|
| id | Primary key | uuid | Yes | | |
| user_id | User | uuid | Yes | | users |
| organization_id | Assigned financial-entity unit | uuid | Yes | | organization_units |
| is_default | Default organisation of the user | boolean | Yes | false | |

Unique (`user_id`, `organization_id`); partial unique (`user_id`) where `is_default`.

### 1.3 Activation and deactivation
#### Workflow / Process
1. `POST /api/v1/users/{id}/deactivate` `{ reason }` (`admin.user.deactivate`) → `active = false` → `UserDeactivatedV1` + audit. Identity marks the account inactive and revokes all sessions and refresh tokens.
2. `POST /api/v1/users/{id}/reactivate` (`admin.user.deactivate`) → `UserReactivatedV1` + audit. Identity marks the account active again. The user keeps roles and assignments; an administrator may also force a password change (§1.4).

#### Business Rules
- A user cannot deactivate their own account.
- The last active user holding the System Administrator role cannot be deactivated (409).
- Deactivated users cannot log in (generic `AUTH_FAILED`); existing access tokens expire within 15 minutes, and permission evaluation treats inactive users as having no permissions immediately.
- Reason is mandatory (10–500 characters).

#### Table Design
Uses `users` (`active`, `deactivated_at`, `deactivated_reason`).

### 1.4 Passwords for new and reset users
#### Workflow / Process
1. After provisioning, the administrator opens the user and chooses **Set temporary password** (while the login account is being created the Security tab re-reads the Identity status every 2 s for up to 30 s and enables the button as soon as the account exists – no reload; after 30 s a *Refresh* action starts another round – next_step.md 2026-11-24) → frontend calls Identity `POST /api/v1/identity/users/{userId}/temporary-password` (`admin.user.reset-password`).
2. Identity generates a random policy-compliant password (or accepts one typed by the admin), stores only its hash with `must_change_password = true`, clears any lockout, revokes the user's sessions and returns the generated password **once**; the UI shows it in a copy-once dialog (Q1).
3. At next login the user gets `PASSWORD_CHANGE_REQUIRED` and must change it (`IdentityAndAuthentication.md` §1.8).
4. Email delivery of temporary passwords or reset links arrives with the Notification Service (Phase 3).

#### Business Rules
- The temporary password is stored only as a hash (Identity), never logged and never included in events or audit records (the audit record states only that a reset happened, by whom, for whom).
- Administrators cannot set a non-temporary password for another user.

#### Table Design
None in User Administration (Identity `user_credentials`, `password_history`).

### 1.5 Bootstrap administrator
#### Workflow / Process
1. The User Administration seeder creates, once, the user from configuration `Bootstrap:AdminUsername`, `Bootstrap:AdminEmail` (no defaults committed for production), assigns the root/company organisation chosen by `Bootstrap:AdminOrganizationCode`, and grants the System Administrator role (`RolePermissionManagement.md` §1.3).
2. `UserCreatedV1` is published with the normal flow; Identity provisions the account and sets the initial temporary password from its own secret `Bootstrap:AdminInitialPassword`.

#### Business Rules
- If `Bootstrap:*` settings are missing outside Development, startup logs an error and skips the bootstrap (no insecure defaults).
- The bootstrap user is flagged `system_defined` but follows every normal rule (must change password, can be deactivated once another System Administrator exists).

#### Table Design
Uses `users`.

### 1.6 Permissions, events and UI
#### Key Entities
| Permission | Use |
|---|---|
| `admin.user.view` | List and view users, view assignments and identity status |
| `admin.user.create` | Create users |
| `admin.user.edit` | Edit users, assignments, unlock |
| `admin.user.deactivate` | Deactivate / reactivate |
| `admin.user.reset-password` | Set temporary password (Identity endpoint) |

| Event | Payload (besides standard metadata) |
|---|---|
| `UserCreatedV1` | `TargetUserId`, `Username`, `Email`, `FirstName`, `LastName`, `DisplayName`, `DefaultOrganizationId`, `OrganizationIds`, `IsBootstrap` |
| `UserUpdatedV1` | `TargetUserId`, `Email`, `FirstName`, `LastName`, `DisplayName`, `DefaultOrganizationId`, `OrganizationIds` |
| `UserDeactivatedV1` / `UserReactivatedV1` | `TargetUserId` |

`TargetUserId` is the user the event is about; the standard metadata `UserId` is the acting user (e.g. the administrator). `DisplayName` and `OrganizationIds` on `UserCreatedV1` feed Identity's local user copy (`IdentityAndAuthentication.md` §1.2). The Identity events `UserIdentityProvisionedV1` / `UserLoginRecordedV1` use `TargetUserId` the same way.
| consumes `UserIdentityProvisionedV1` / `UserLoginRecordedV1` | from Identity |

#### Workflow / Process
- UI `Administration → Users`: searchable table (username, name, email, status tag, identity status, last login), create/edit drawer, organisation assignment tab, roles tab (`RolePermissionManagement.md`), data scope tab (`DataAccessScopes.md`), actions *Deactivate/Reactivate*, *Set temporary password*, *Unlock*, *Revoke sessions*.
- Profile page (`/profile`): own details, change password, own login history, organisation switcher.

#### Business Rules
- Actions are hidden when the user lacks the permission; the APIs still enforce it.

#### Table Design
None.

---

## 2. Acceptance criteria
- Creating a user creates the Identity credential record within one event round trip; `identity_status` becomes `Provisioned`.
- Duplicate username or email (any case) → 409.
- A newly created user cannot log in until a temporary password is set; then must change it at first login.
- Deactivation blocks login with the generic message and revokes active sessions (refresh fails); reactivation restores login.
- Self-deactivation and deactivating the last System Administrator → 409.
- Every create/edit/assignment/status/password-reset action is in the audit trail without any password value.

## CLAUDE **Important**
- Claude **must** show the execution task plans before directly modifying the existing code for any changes
- User Administration never reads or writes credentials; all credential and session operations go through Identity (events or the Identity API)
- Never store, log or publish passwords
