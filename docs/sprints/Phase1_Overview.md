This file defines the **Phase 1 – Identity, User Administration and Audit** scope, sprint order and shared conventions for this project.
Claude must follow these requirement specifications, together with the individual sprint files listed below, when generating the application.

| Item | Value |
|---|---|
| Phase | 1 (plan §9, Sprints 2–5, ~8 weeks) |
| Status | **Approved 2026-11-17** (all proposed defaults Q1–Q13 accepted; revised for `next_step.md` the same day) |
| Sources | `docs/requirements/BaseWorkflow.md` §2.1, §5, §7, §8 · `docs/requirements/next_step.md` (authentication architecture, 2026-11-17) · `docs/implementation/NEXORA_Implementation_Plan.md` §4, §6, §8, §9 · `CLAUDE.md` |
| Decisions applied | **D1 revised 2026-11-17:** forms-based login + JWT bearer, implemented in ASP.NET Core by the NEXORA Identity Service; no Keycloak, external IdP, OIDC or OAuth login · D2 organisations in User Administration · D5/D7/D8/D12 as recorded |
| Author | admin@nexroa.com |
| Copyright | © 2026 NEXORA |

---

## 1. Sprint files

| WP | Sprint file | Service(s) |
|---|---|---|
| 1.1, 1.9 (login UI) | `IdentityAndAuthentication.md` | Identity, Gateway, all services (JWT validation), Frontend |
| 1.2 | `OrganizationManagement.md` | User Administration |
| 1.3 | `UserManagement.md` | User Administration, Identity |
| 1.4, 1.5 | `RolePermissionManagement.md` | User Administration, all services (building block) |
| 1.6 | `DataAccessScopes.md` | User Administration, all services (building block) |
| 1.7 | `AuditTrail.md` | Audit, all services (building block) |
| 1.8 | `ConfigurationSettings.md` | Configuration |

`ConfigurationSettings.md` is added because WP 1.8 exists in the plan but plan §14 did not list a sprint file for it.

## 2. Sprint order and dependencies

| Sprint | Goal | Work |
|---|---|---|
| **2** | Audit foundation, organisations, token issuance; the bootstrap admin can log in | `AuditTrail` (contract, service, consumer, query API) · `OrganizationManagement` · Identity Service: credential store, password hashing and policy, lockout, signing keys and JWT issuance, sessions with refresh-token rotation and reuse detection, login/refresh/logout, bootstrap admin · Security building block switched to issuer + public-key validation (gateway and services) |
| **3** | Users end to end | `UserManagement` · Identity provisioning, deactivation (session revocation), temporary password, forced and voluntary password change, login history, unlock · frontend login, change password, users, organisations |
| **4** | Authorization runtime (role-based) | `RolePermissionManagement`: catalogue registration, roles, matrix, user roles, permission evaluator + Redis cache, 403 auditing, menus from effective permissions |
| **5** | Data scopes, configuration, completion | `DataAccessScopes` · `ConfigurationSettings` · audit viewer, profile, organisation switcher · Docker Compose entries for the Phase 1 services and signing-key secrets · Phase 1 exit-criteria runtime tests |

Audit comes first because every later work package publishes audit records. Users depend on organisations (assignments) and on the Identity Service (provisioning).

## 3. Services, databases and ports

| Service | Database / schema | Local HTTP / gRPC | Container | Notes |
|---|---|---|---|---|
| Identity | `nexora_identity` / `identity` | 7111 / 7112 | 8080 / 8081 | Credentials (hashes), sessions, refresh tokens (hashes), login history, JWT signing (private key from the secret store). No permission data |
| User Administration | `nexora_useradmin` / `useradmin` | 7121 / 7122 | 8080 / 8081 | Organisations, users, roles, permissions, data scopes |
| Audit | `nexora_audit` / `audit` | 7131 / 7132 | 8080 / 8081 | Append-only |
| Configuration | `nexora_config` / `config` | 7141 / 7142 | 8080 / 8081 | Settings only, never secrets |

There is no identity provider container: the Identity Service is an ordinary NEXORA service.

Each new service is created from the Sample template (Phase 0 doc §3 "Adding a new service"). That includes:
- `MapNexoraDeadLetterEndpoints()` and `RunJasperFxCommands`
- the codegen step in the Dockerfile
- a database in `tools/local-dev/common.ps1`
- gateway routes, a Compose service and a CI image entry

### Local development additions (native, D7)
- **JWT signing keys:** a new `tools/local-dev/setup-jwt-keys.ps1` generates an RSA 3072-bit key pair (with a `kid`) under `%LOCALAPPDATA%\Nexora\local-dev\keys\`. It writes the private-key path to the Identity user secrets and the public-key path to the user secrets of the gateway and of every service, and it can be extended by `configure-secrets.ps1`. Nothing is committed, and no new runtime process is needed.
- Keycloak, its scripts and a JDK are **no longer required**; former Q10 (JDK 21) is withdrawn.

## 4. Shared conventions (apply to every Phase 1 sprint file)

### 4.1 Tables
- PostgreSQL, one database per service, one schema per service, snake_case names, plural table names.
- Primary keys: `id uuid` (UUID v7 generated by the application).
- Auditable entities add `created_at timestamptz`, `created_by varchar(100)`, `modified_at timestamptz` and `modified_by varchar(100)`, set by the audit-field interceptor. These four columns are implied in every table design below unless stated otherwise and are not repeated.
- Optimistic concurrency uses PostgreSQL `xmin` (no extra column). Updates send the row version; a stale update returns `409 concurrency_conflict`.
- Status values are stored as `varchar(30)` strings; codes are `varchar(50)`, names `varchar(200)`.
- Every service keeps the template table `processed_integration_events` (idempotent consumers) and the Wolverine `wolverine` schema.
- Nothing is physically deleted where history matters: users, roles, organisation units and settings are deactivated, not deleted.
  - **Deviation (recorded):** expired refresh tokens, ended sessions older than 7 days and password-history rows beyond the last 5 are deleted. They are credential data, not history; history is kept in `login_attempts` and Audit.

### 4.2 APIs
- REST under `/api/v1/...`, routed through the gateway. Identity's login endpoints stay at `/api/auth/*` (plan §6.1).
- Responses use `{ success, statusCode, data, message, errors[] }`. Lists use `PagedResult` (`page`, `pageSize` ≤ 100).
- Every endpoint declares `[HasPermission("{module}.{resource}.{action}")]`. The exceptions are `/api/auth/*` (anonymous, or authenticated by the token or cookie as the endpoint defines) and `GET /api/v1/me*` (authenticated user only).
- Every command is validated with FluentValidation. Business failures use the existing exceptions: validation 400, not found 404, conflict 409, forbidden 403.
- **Authentication:** every request except `/api/auth/*` carries `Authorization: Bearer <JWT>`. The gateway and the service both validate it (`IdentityAndAuthentication.md` §1.3). 401 and 403 handling follows `IdentityAndAuthentication.md` §1.7.

### 4.3 Events (additions to plan §8)
All events are records in `Nexora.Contracts.IntegrationEvents`, published through the outbox with `EventId`, `OccurredAt`, `CorrelationId` (stamped automatically, F8), `OrganizationId` and `UserId`.

| Event | Publisher | Consumers |
|---|---|---|
| `AuditRecordedV1` | Every service | Audit |
| `OrganizationCreatedV1`, `OrganizationUpdatedV1`, `OrganizationStatusChangedV1` | User Administration | Configuration (later Accounting) |
| `UserCreatedV1`, `UserUpdatedV1`, `UserDeactivatedV1`, `UserReactivatedV1` | User Administration | Identity |
| `UserIdentityProvisionedV1` | Identity | User Administration |
| `UserLoginRecordedV1` | Identity | User Administration (last-login projection) |
| `PermissionCatalogRegisteredV1` | Every service | User Administration |
| `UserRolesChangedV1`, `RolePermissionsChangedV1`, `UserDataScopeChangedV1` | User Administration | User Administration (cache eviction); future services |
| `SettingChangedV1` | Configuration | Configuration (cache eviction); future services |
| `SettingCatalogRegisteredV1` | Every service that declares settings | Configuration |

`UserIdentityProvisioningFailedV1` was dropped: provisioning is now a local database write in Identity, so failures follow the normal retry → dead letter → replay path.

**Change to plan §8 (approved 2026-11-17, applied):** security events (`UserLoggedInV1`, `LoginFailedV1`, `AccountLockedV1`) are published as `AuditRecordedV1` (category `Security`) instead of separate event types, so the Audit Service consumes one contract only.

### 4.4 Permissions (key format `{module}.{resource}.{action}`)

| Module | Keys (declared by) |
|---|---|
| `admin` | `admin.organization.*`, `admin.user.*`, `admin.role.*`, `admin.permission.view`, `admin.menu.configure`, `admin.data-scope.*`, `admin.login-history.view`, `admin.session.revoke` (User Administration / Identity) |
| `audit` | `audit.record.view`, `audit.integrity.verify` (Audit) |
| `config` | `config.setting.view`, `config.setting.configure`, `config.setting.configure-global` (Configuration) |
| `platform` | `platform.dead-letter.view`, `platform.dead-letter.replay` (every service, from the building block) |
| `sample` | `sample.item.view`, `sample.item.create` (Sample) |

Exact keys per feature are listed in each sprint file.

### 4.5 Testing (CLAUDE.md, D12)
No unit tests. Each sprint extends the runtime suite in `tests/runtime/` (live local stack) with the sprint's acceptance criteria. The Phase 1 exit criteria (§5) become a `Phase1Exit` suite. From Sprint 2 the runtime suite obtains tokens by logging in through Identity instead of `dotnet user-jwts`.

## 5. Phase 1 exit criteria → sprint file

| Exit criterion (plan §9) | Covered in |
|---|---|
| Login through the React form returns an RS256 JWT issued by the NEXORA Identity Service. The gateway and every service validate it with the configured public signing key (issuer, audience, lifetime, algorithm) | IdentityAndAuthentication §1.3, §1.4, §1.13 |
| Locked or deactivated users are refused with a generic message | IdentityAndAuthentication §1.4 · UserManagement §1.3 |
| A user whose password was reset must change it | IdentityAndAuthentication §1.8 · UserManagement §1.4 |
| Refresh tokens rotate; reusing a used refresh token revokes the session | IdentityAndAuthentication §1.5 |
| Logout revokes the refresh tokens | IdentityAndAuthentication §1.6 |
| Expired or invalid tokens get 401, missing permissions get 403, and the SPA handles both | IdentityAndAuthentication §1.7 |
| No token is stored in browser storage; the refresh cookie is `HttpOnly; Secure; SameSite=Strict` | IdentityAndAuthentication §1.5, §1.13 |
| Menus and APIs respect role-based permissions; a 403 is audited | RolePermissionManagement §1.5, §1.6 |
| Branch-scoped users see only their branch's data | DataAccessScopes §1.2 |
| All security events are present in Audit | AuditTrail §1.2 · IdentityAndAuthentication §1.10 |

## 6. Decisions (formerly open questions; **all proposed defaults accepted 2026-11-17**)

| # | Question | Proposed default | Sprint file |
|---|---|---|---|
| Q1 | How does a new user receive the first password before email exists (Notification is Phase 3)? | **The administrator generates a temporary password in the UI; it is shown once and must be changed at first login** | UserManagement §1.4 |
| Q2 | Password policy and lockout | **Min 12 characters (max 128); upper, lower, digit and special character; must not contain the username; last 5 not reused; no expiry. Lockout: 5 consecutive failures → locked 15 min; admin unlock** | IdentityAndAuthentication §1.2 |
| Q3 | Token and session lifetimes | **Access token 15 min, session idle 30 min, session max 10 h, clock skew 30 s** | IdentityAndAuthentication §1.3, §1.5 |
| Q4 | Scope of the organisation switch | **Per session:** the active organisation is stored on the Identity session, so switching affects only the current browser session (changed from the Keycloak per-user attribute) | IdentityAndAuthentication §1.12 |
| Q5 | Audit retention | **7 years, enforced by dropping whole monthly partitions with a recorded hash checkpoint** | AuditTrail §1.4 |
| Q6 | Are roles assigned per organisation (company) or globally? | **Per organisation** (matches the `perm:{userId}:{orgId}` cache design) | RolePermissionManagement §1.4 |
| Q7 | Data access when a user has no data-scope rows in an organisation | **Whole organisation (all units below the assigned company)**; scope rows narrow it | DataAccessScopes §1.1 |
| Q8 | Can a username change after creation? | **No (immutable; it is the login name)** | UserManagement §1.1 |
| Q9 | Can an organisation unit with active children be deactivated? | **No; deactivate the children first. Re-parenting is not supported in Phase 1** | OrganizationManagement §1.2 |
| Q10 | How do the gateway and services get the public signing key? | **From configuration** (`Authentication:SigningKeys`, a shared secret or config mount). There is no discovery or JWKS endpoint, so validators have no runtime dependency on Identity; rotation follows the documented add → switch → remove procedure. *Alternative:* an internal JWKS endpoint on Identity, which allows rotation without redeploying validators but adds a runtime dependency | IdentityAndAuthentication §1.3 |
| Q11 | Login rate limit at the gateway | **10 requests per minute per client IP on `/api/auth/login` and `/api/auth/change-password`** (needs per-route limits in the gateway limiter) | IdentityAndAuthentication §1.11 |
| Q12 | Password hashing component | **ASP.NET Core `PasswordHasher<TUser>` only (PBKDF2-HMAC-SHA512, 210 000 iterations, configurable).** The full ASP.NET Core Identity stack (`UserManager`, EF stores, cookie sign-in) is not used, because its user model would duplicate User Administration | IdentityAndAuthentication §1.2 |
| Q13 | Should the JWT carry role names? | **No.** Roles are per organisation, change at runtime and would go stale for up to 15 min. Role-based authorization is evaluated server-side through roles → permissions with cache eviction | RolePermissionManagement §1 |

## 7. Change log and deviations

| Date | Change | Reason |
|---|---|---|
| 2026-11-17 | First draft of the Phase 1 sprint files | Plan §14 |
| 2026-11-17 | **Keycloak removed.** Authentication is now forms login + JWT bearer in ASP.NET Core (Identity Service): own credential store, RS256 signing with a configured key pair, opaque rotating refresh tokens in an HttpOnly cookie, role-based authorization. Removed: realm as code, Keycloak Admin API provisioning, direct grant, Stage 2 redirect login (plan WP 3.10), `UserIdentityProvisioningFailedV1`, `keycloak_user_id`, the JDK 21 requirement. Q4 changed to per-session; Q10 replaced; Q12–Q13 added | `docs/requirements/next_step.md` |
| 2026-11-17 | Physical deletion of expired refresh tokens, old sessions and old password history (§4.1 deviation) | Credential data, not business history |
| 2026-11-17 | **All sprint files approved; Q1–Q13 decided as proposed.** Plan §8 updated (security events as `AuditRecordedV1`). Sprint 2 execution plan: `docs/implementation/Phase1_Sprint2_Plan.md` | User approval |

### Existing code affected (changed in Sprint 2, after approval and with an execution task plan)
- **`Nexora.BuildingBlocks.Security`:**
  - `JwtAuthenticationOptions` loses `Authority` and `RequireHttpsMetadata`, and gains `Issuer` and `SigningKeys[]`
  - OIDC metadata discovery is removed
  - validation is extended: `ValidTypes at+jwt`, `RequireSignedTokens`, required claims
  - `OnChallenge` writes `TOKEN_EXPIRED` / `UNAUTHENTICATED`
  - the `NexoraClaimTypes` comment is updated
  - the Development user-jwts fallback is removed once the runtime suite logs in through Identity
- **Gateway and Sample `appsettings.json`:** `Authentication:Authority` is replaced by `Authentication:Issuer` and `Authentication:SigningKeys`.
- **`tools/local-dev`:** new `setup-jwt-keys.ps1`; `configure-secrets.ps1` writes the key paths.
- **`deploy/`:** Docker secrets for the private key (Identity only) and the public key (gateway and services). There is no identity-provider container.

## CLAUDE **Important**
- Claude **must** show the execution task plans before directly modifying the existing code for any changes
- Do not start a work package until its sprint file and the related open questions are approved
- Apply the shared conventions in §4 in every Phase 1 sprint file; record any deviation in this file
- Do not introduce Keycloak, an external identity provider, OpenID Connect or OAuth-based login (`next_step.md`)
