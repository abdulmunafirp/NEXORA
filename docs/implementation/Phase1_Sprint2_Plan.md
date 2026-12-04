# Phase 1 – Sprint 2 Execution Plan

| Item | Value |
|---|---|
| Sprint | 2 (Phase 1, `docs/sprints/Phase1_Overview.md` §2) |
| Goal | Audit foundation, organisations, token issuance; the bootstrap admin can log in through the Identity Service and call protected APIs with the JWT |
| Status | **Complete 2026-11-17** (all checkpoints C1–C5 done; awaiting final review). C1 30/30, C2 43/43, C3 55/55, C4 71/71, C5 71/71. Docker items (M11) deferred by the user |
| Sprint files | `AuditTrail.md`, `OrganizationManagement.md`, `IdentityAndAuthentication.md`, `UserManagement.md` (bootstrap subset) – all approved 2026-11-17 |
| Date | 2026-11-17 |

---

## 1. Scope

### In Sprint 2
| Area | Delivered | Sprint file sections |
|---|---|---|
| Audit contract | `AuditRecordedV1`, `IAuditPublisher` (same outbox transaction), value masking, 32 KB truncation | AuditTrail §1.1 |
| Audit Service | New service `Nexora.Audit.*`: sequential consumer with advisory lock + SHA-256 hash chain, partitioned `audit_records`, `audit_chain_checkpoints`, runtime role with INSERT/SELECT only + UPDATE/DELETE trigger, owner connection for migrations, query API, integrity check, partition maintenance job | AuditTrail §1.2–§1.4 |
| Organisations | New service `Nexora.UserAdmin.*` with the Organisation module: unit types, units (tree, path/depth), currencies, create/edit/deactivate/reactivate, tree/search API, gRPC `OrganizationService`, events + audit, dev sample hierarchy | OrganizationManagement §1.1–§1.4 (UI in Sprint 3) |
| Users (bootstrap subset) | `users`, `user_organizations` tables; bootstrap-admin seeder publishing `UserCreatedV1`; consumers for `UserIdentityProvisionedV1` and `UserLoginRecordedV1` | UserManagement §1.1 (tables), §1.5 |
| Identity Service | New service `Nexora.Identity.*`: `identity_users`, `user_credentials`, `password_history`, `user_sessions`, `refresh_tokens`, `login_attempts`; password hashing, password policy, lockout; RS256 JWT issuance with `kid`; login, refresh (rotation and reuse detection), logout, change password (forced and voluntary); secure cookie and CSRF checks; provisioning consumers (`UserCreated/Updated/Deactivated/ReactivatedV1`); bootstrap password; security audit records; daily cleanup job | IdentityAndAuthentication §1.1–§1.8, §1.9 (consumers + bootstrap), §1.10 (recording), §1.11 |
| Token validation | Security building block switched to `Issuer` + configured public keys (gateway, Sample and new services); `TOKEN_EXPIRED` / `UNAUTHENTICATED` 401 bodies | IdentityAndAuthentication §1.3, §1.7 |
| Gateway | Routes for Identity, User Administration and Audit; per-route rate limits (Q11); `X-Forwarded-For` to downstream so login history and audit see the client IP (closes the Phase 0 open note) | IdentityAndAuthentication §1.11 |
| Local dev, CI, Compose | New databases and audit role; `setup-jwt-keys.ps1`; secrets; Compose services, image entries | Phase1_Overview §3 |
| Runtime tests | `Audit`, `Organization`, `Identity` suites; the existing suites log in through Identity instead of using `dotnet user-jwts` | each sprint file §2 |

### Moved into Sprint 2 (needed for "bootstrap admin can log in")
- Forced and voluntary **change password** (planned for Sprint 3). The bootstrap admin starts with a temporary password, so login is impossible without it.
- The **`users` / `user_organizations` tables and the bootstrap seeder** (the rest of UserManagement stays in Sprint 3).

### Not in Sprint 2 (unchanged plan)
| Sprint | Items |
|---|---|
| Sprint 3 | User APIs and screens, Identity admin endpoints (temporary password, unlock, revoke, status), login-history queries, organisation switch, frontend login and change password, organisation screens |
| Sprint 4 | Roles and permissions, the real permission evaluator, 403 auditing, System Administrator role for the bootstrap admin, audit data-scope filter |
| Sprint 5 | Data scopes, Configuration, audit viewer UI |

Until Sprint 4, protected endpoints use the existing **Development-only grant-all evaluator**. Outside Development they deny everything (fail closed), which is the Phase 0 behaviour.

## 2. Existing code that will be modified

This is what needs your go-ahead.

| # | File(s) | Change |
|---|---|---|
| M1 | `Nexora.BuildingBlocks.Security/SecurityServiceCollectionExtensions.cs`, `NexoraClaimTypes.cs`, `HttpCurrentUser.cs` | `JwtAuthenticationOptions`: remove `Authority`/`RequireHttpsMetadata`, add `Issuer`, `SigningKeys[] {KeyId, PublicKeyPath \| PublicKeyPem}`. Validation: RS256 only, `ValidTypes at+jwt`, `RequireSignedTokens`, key by `kid`, required claims `sub`/`sid`/`org`/`jti`. `OnChallenge` → `TOKEN_EXPIRED` / `UNAUTHENTICATED` envelope. Startup check outside Development. The Development user-jwts fallback is removed at checkpoint C4 |
| M2 | `Nexora.BuildingBlocks.Application/Abstractions/Abstractions.cs` (+ new `Auditing/` folder) | New `IAuditPublisher`, `AuditEntry`, `AuditCategory`/`AuditOutcome` constants, `AuditValueMasker`. Existing interfaces unchanged |
| M3 | `Nexora.BuildingBlocks.Messaging` (`MessagingServiceCollectionExtensions.cs`, new `Auditing/OutboxAuditPublisher.cs`) | Registers `IAuditPublisher` → `AuditRecordedV1` via the existing `IIntegrationEventPublisher` (same outbox transaction). Adds `SourceService`, client IP and user agent from the current request |
| M4 | `Nexora.BuildingBlocks.Infrastructure` (`InfrastructureServiceCollectionExtensions.cs`, `DatabaseMigrationHostedService.cs`) | Optional `ConnectionStrings:DatabaseOwner`: when set, migrations and seeders run on a context built with the owner connection; the runtime context keeps `Database`. Default behaviour unchanged for Sample |
| M5 | `Nexora.Contracts.IntegrationEvents` | New records: `Audit/AuditRecordedV1`; `Organizations/OrganizationCreatedV1`, `OrganizationUpdatedV1`, `OrganizationStatusChangedV1`; `Users/UserCreatedV1`, `UserUpdatedV1`, `UserDeactivatedV1`, `UserReactivatedV1`; `Identity/UserIdentityProvisionedV1`, `UserLoginRecordedV1` |
| M6 | `Nexora.Contracts.Protos` | New `useradmin/v1/organization.proto` (`OrganizationService`: `GetOrganization`, `GetDescendants`, `IsUserAssigned`) |
| M7 | `Gateway`: `ocelot.Development.json`, `ocelot.Docker.json`, `appsettings*.json`, `RateLimiting/GatewayRateLimiting.cs` | Routes: `/api/auth/*` (anonymous), `/api/v1/identity/*`, `/api/v1/organizations*`, `/api/v1/organization-unit-types*`, `/api/v1/audit/*` (bearer); `X-Forwarded-For` header transform; `Authentication:Issuer`/`SigningKeys`; per-route limits (`Gateway:RateLimiting:Routes`, 10/min/IP on login and change-password) |
| M8 | `Services/Sample/Nexora.Sample.Api/appsettings*.json` | `Authentication:Authority` → `Issuer` + `SigningKeys` (no code change) |
| M9 | `Api/Nexora.slnx`, `Api/Directory.Packages.props` | 12 new projects; packages `Microsoft.Extensions.Identity.Core` 10.0.15 (`PasswordHasher` only) and `Microsoft.IdentityModel.JsonWebTokens` (version aligned with JwtBearer 10.0.15) |
| M10 | `tools/local-dev/common.ps1`, `setup-postgres.ps1`, `configure-secrets.ps1` | Databases `nexora_identity`, `nexora_useradmin`, `nexora_audit`; role `nexora_audit_app` (LOGIN only); connection strings, key paths, bootstrap settings and the user secrets of the new services; drop the user-jwts key reset |
| M11 | `deploy/docker-compose.yml`, `deploy/postgres/*`, `.github/workflows/ci.yml` | Three services, databases, audit role, signing-key secrets, image entries |
| M12 | `tests/runtime/RuntimeTestKit.ps1`, `Invoke-RuntimeTests.ps1`, `Regression.Tests.ps1`, `DeadLetterReplay.Tests.ps1`, `ForwardedHeaders.Tests.ps1` | Token from `POST /api/auth/login` (bootstrap admin; the first run performs the forced password change and stores the new password in `credentials.json`); start the new services; new suites |
| M13 | Docs: `Phase0_Platform_Foundation.md` (§3 checklist note), `Local_Development_Setup.md`, `context.md` | New scripts, ports and the steps below |

## 3. New code (no existing behaviour affected)
- `Api/src/Services/Audit/Nexora.Audit.{Api,Application,Domain,Infrastructure}` (7131/7132)
- `Api/src/Services/UserAdmin/Nexora.UserAdmin.{Api,Application,Domain,Infrastructure}` (7121/7122)
- `Api/src/Services/Identity/Nexora.Identity.{Api,Application,Domain,Infrastructure}` (7111/7112)
- `tools/local-dev/setup-jwt-keys.ps1`
- `tests/runtime/{Audit,Organization,Identity}.Tests.ps1`

All three services follow the Phase 0 "Adding a new service" checklist:
- `RunJasperFxCommands`, `MapNexoraDeadLetterEndpoints`
- codegen Dockerfile step
- Static/Dynamic codegen settings
- public handler dependencies

## 4. Technical approach for the tricky parts
| Topic | Approach |
|---|---|
| Audit record in the same transaction | `IAuditPublisher.RecordAsync` → `IIntegrationEventPublisher.PublishAsync(AuditRecordedV1)` → committed by `IUnitOfWork.SaveChangesAsync` with the business change. Failed logins have no business change, but they still update `user_credentials`/`login_attempts`, so the same path applies |
| Audit hash chain | RabbitMQ listener for `AuditRecordedV1` configured `.Sequential()`. The handler runs in one transaction: `pg_advisory_xact_lock(<audit key>)` → read the last `(sequence_number, record_hash)` → `record_hash = SHA-256(canonical JSON + previous_hash)` → insert. A duplicate `EventId` is ignored (inbox + unique `id`). The canonical JSON format is documented in the Audit service README section of the Phase 1 tech doc |
| Partitioned table | Created by raw SQL in the migration (`PARTITION BY RANGE (occurred_at)`, current + next 2 months). EF maps the entity normally. The maintenance job keeps 2 months ahead; drops only when `Audit:PartitionMaintenanceEnabled=true` (default false), with a checkpoint row and an `audit.partition.dropped` record |
| Database protection | Owner = existing `nexora` role (migrations, via `DatabaseOwner`). Runtime = `nexora_audit_app`: `SELECT, INSERT` on `audit_records` and `audit_chain_checkpoints`; full rights on `processed_integration_events`; owns the `wolverine` schema so Wolverine can create its own storage tables. Trigger `BEFORE UPDATE OR DELETE` raises unless the session setting `nexora.audit_maintenance = on` (set only by the drop job on the owner connection) |
| Signing keys | `setup-jwt-keys.ps1` uses .NET `RSA.Create(3072)` to export PKCS#8 private / SPKI public PEM files to `%LOCALAPPDATA%\Nexora\local-dev\keys\<kid>.{private,public}.pem`. User secrets: Identity `Jwt:ActiveKeyId` + `Jwt:SigningKeys:<kid>:PrivateKeyPath`; gateway, Sample and the new services `Authentication:SigningKeys:0:{KeyId,PublicKeyPath}` |
| Refresh rotation | `SELECT … FOR UPDATE` on the `refresh_tokens` row by `token_hash` inside the outbox transaction, so a concurrent second use sees `consumed_at` and triggers reuse handling |
| Client IP behind the gateway | Gateway adds `X-Forwarded-For: {RemoteIpAddress}` (Ocelot `UpstreamHeaderTransform`). Locally the services enable `ForwardedHeaders` with `KnownProxies = 127.0.0.1` (F14 settings, configuration only) |
| Bootstrap | UserAdmin seeder (idempotent on username): user from `Bootstrap:AdminUsername/AdminEmail`, assigned to `Bootstrap:AdminOrganizationCode` → `UserCreatedV1 { IsBootstrap = true }`. Identity consumer sets the hash of `Bootstrap:AdminInitialPassword` with `must_change_password = true`. Missing settings outside Development → error log, skip |
| Development org for bootstrap | Development seeds the sample hierarchy. The bootstrap admin is assigned to `NEXORA Trading` (`Seed:SampleBaseCurrency` set in local user secrets) |

## 5. Execution order and checkpoints
Each checkpoint ends with a full build (0 warnings) and the runtime suite. The result is reported before the next checkpoint starts.

| CP | Tasks | Verification |
|---|---|---|
| **C1 Foundation** | M2–M6, M9 (packages), M10, `setup-jwt-keys.ps1`; **user step**: run the extended `setup-postgres.ps1` (needs the PostgreSQL admin password) | Build; existing 30 runtime tests still pass (still on user-jwts) |
| **C2 Audit Service** | Audit service, Compose/CI entries, gateway audit routes | `Audit.Tests.ps1`: redelivery creates no duplicate; runtime-role `UPDATE` denied; owner `UPDATE` blocked by the trigger; tampering detected by integrity check; query range rules; no password/token values |
| **C3 User Administration** | Organisation module, gRPC, events + audit, `users` / `user_organizations`, bootstrap seeder | `Organization.Tests.ps1`: hierarchy rules, code rules, deactivation blocked with active children, audit records with previous/new values and correlation id |
| **C4 Identity + token switch** | Identity service, M1, M7, M8, M12 | `Identity.Tests.ps1` (IdentityAndAuthentication §2 items in Sprint 2 scope); Regression, DeadLetterReplay and ForwardedHeaders suites pass with login tokens; Development user-jwts fallback removed |
| **C5 Close-out** | M13 docs, `context.md`. M11 (Compose, Dockerfiles, CI images) **deferred by the user on 2026-11-17**: no Docker checks for now | Full suite |

## 5a. Checkpoint log
| CP | Date | Result | Notes |
|---|---|---|---|
| C1 | 2026-11-17 | Build 0 warnings / 0 errors (full rebuild); runtime suite 30/30 incl. outage tests | Snapshot `%LOCALAPPDATA%\Nexora\snapshots\YOA-pre-C1-*.zip` (no Git). Deviations: subject-user field in user/identity events is `TargetUserId` (base `UserId` = actor; UserManagement §1.6 updated); `CONNECT` revoked from `PUBLIC` on all NEXORA databases (least privilege); the `user-jwts` reset in `configure-secrets.ps1` stays until C4 (current tests use it); key generation via a .NET 10 single-file program (`tools/local-dev/jwt-keygen/JwtKeyGen.cs`) because Windows PowerShell 5.1 cannot export PEM keys |

| C2 | 2026-11-17 | Build 0 warnings / 0 errors (full rebuild); runtime suite 43/43 incl. outage tests (new Audit suite AU-01..AU-13) | Snapshot `YOA-pre-C2-*.zip`. Audit Service as designed (`docs/implementation/Phase1_Audit_Service.md`). Deviations: (1) append-only trigger has **no** maintenance bypass (retention uses DETACH+DROP; stronger than §1.2); TRUNCATE also blocked; checkpoints table protected the same way; (2) a DEFAULT partition keeps records outside created months instead of failing them; (3) the Audit consumer re-masks password/secret/token values (defence in depth); (4) the partition-drop audit record is appended directly to the chain inside the drop transaction (owner login cannot use the runtime-owned outbox tables) – still same transaction as the change; (5) `AddNexoraMessaging` overload with `NexoraMessagingSetup.SequentialListeners` (existing signature unchanged); (6) integrity-check range limited to 366 days; (7) audit data-scope filter deferred to Sprint 4 with the permission evaluator |

| C3 | 2026-11-17 | Build 0 warnings / 0 errors (full rebuild); runtime suite 55/55 incl. outage tests (new Organization suite OR-01..OR-12) | Snapshot `YOA-pre-C3-*.zip`. User Administration service (`Api/src/Services/UserAdmin`, ports 7121 HTTP / 7122 gRPC): organisation module, unit types, ISO 4217 currencies, `users`/`user_organizations`, gRPC `OrganizationService`, events + audit, bootstrap admin, Development sample hierarchy. Deviations: (1) domain rule violations surface as 400 `ValidationException` (domain still guards); (2) `EfOutbox` maps `DbUpdateConcurrencyException` to 409 `concurrency_conflict` (new `ConflictException(code, message, inner)` constructor); (3) seeding runs in a post-start initializer (after `ApplicationStarted`) through commands, so it is audited and publishes events; (4) extra rules: reactivation needs an active parent, a parent type in use cannot be removed, a single root type; (5) event/audit organisation context = acting user's organisation; (6) test users are inserted via SQL until the user API (Sprint 3); (7) bootstrap admin `identity_status` stays `Pending` until C4; System Administrator role assignment deferred to Sprint 4 |

| C4 | 2026-11-17 | Build 0 warnings / 0 errors (full rebuild); runtime suite 71/71 incl. outage tests (new Identity suite ID-01..ID-16; Regression, DeadLetterReplay, ForwardedHeaders, Audit and Organization now run on Identity login tokens) | Snapshot `YOA-pre-C4-*.zip`. Identity service (`Api/src/Services/Identity`, port 7111, schema `identity`): login, refresh rotation + reuse detection, logout, forced/voluntary change password, lockout, policy + history, RS256 `at+jwt` tokens with `kid`, provisioning consumers, bootstrap password, security audit, cleanup job. M1 (issuer + public keys, no user-jwts fallback in any environment), M7 (auth/identity routes, per-route login limit, `X-Forwarded-For`), M8, M12 (`Connect-TestAdmin`, token renewal, `TokenForge` helper). Deviations: (1) User Administration re-announces `Pending` users with `UserCreatedV1` (startup + every 10 min) – the C3 bootstrap event was published before Identity's queue existed; (2) refresh rotation uses an `xmin` row version instead of `SELECT … FOR UPDATE` (concurrent second use = reuse, same guarantee); (3) the auth endpoints call `AuthenticationService` directly, not through Wolverine, so passwords are never in a message object; (4) 401 codes `UNAUTHENTICATED`/`TOKEN_EXPIRED` and 429 `RATE_LIMITED` per §1.7 (were `unauthorized`/`rate_limited`); (5) CORS allows credentials for configured origins; (6) history keeps 4 previous hashes (+ current = last 5 passwords); (7) Sample/Audit/UserAdmin Dockerfiles generate a build-only public key for `codegen write` (not verifiable here, no Docker); (8) user-jwts refused in all environments, not only outside Development. Sprint 3: admin endpoints (unlock, temporary password, revoke, status), switch-organization, login-history queries, frontend; Sprint 4: 403 for deactivated users' still-valid tokens (permission evaluator) |

| C5 | 2026-11-17 | Build 0 warnings / 0 errors (full rebuild); runtime suite 71/71 incl. outage tests | Snapshot `YOA-pre-C5-*.zip`. Documentation only (M13): `Local_Development_Setup.md` rewritten for Phase 1 (ports, databases/roles, `setup-jwt-keys.ps1`, secrets written, signing in through Identity, local key rotation, runtime suites and helpers, local state, troubleshooting); `Phase0_Platform_Foundation.md` (Security building block, auth and client-IP items closed/updated, checklist note on login tokens and error codes); `context.md`. No code changes. M11 (Compose, Dockerfiles, CI images, incl. `identity-api`) **deferred by the user** – not checked |

## 6. Prerequisites and risks
| Item | Note |
|---|---|
| PostgreSQL admin password (user step in C1) | The `nexora` role cannot create databases or roles. `setup-postgres.ps1` is extended and you run it yourself, as in Phase 0; the password is never stored |
| Isolation | Nothing changes for Lighthouse Nexus: same NEXORA RabbitMQ node, Garnet and PostgreSQL databases/roles prefixed `nexora`; new local ports 7111–7132 are checked for conflicts by the start helpers |
| Wolverine storage under a restricted role (Audit) | Verified early in C2; fallback: the owner role pre-creates the Wolverine tables at startup |
| Size | ~12 projects; the checkpoint reports keep each step reviewable |

---

© 2026 NEXORA
