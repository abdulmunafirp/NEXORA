# NEXORA ERP — Implementation Plan

| Item | Value |
|---|---|
| Project | NEXORA — Enterprise Resource Planning platform |
| Document | Implementation Plan (v1.4, 2026-12-14: Phase 4 detailed for the client's jewellery business from `docs/Customer/` — Party, Inventory, Purchasing, Sales services; decisions P4-Q1..Q26 accepted, see `Phase4_Implementation_Plan.md`. v1.3, 2026-11-17: D1 revised — forms login + JWT bearer in the NEXORA Identity Service; Keycloak, external IdP and OIDC/OAuth login removed per `docs/requirements/next_step.md`) |
| Date | 2026-11-14 |
| Author | NEXORA@nexora.com |
| Copyright | © 2026 NEXORA. All rights reserved. |
| Sources | `docs/requirements/BaseWorkflow.md`, `docs/document.md`, `.claude/skills/architecture/SKILL.md`, `.claude/skills/backend/SKILL.md`, `.claude/skills/frontend/SKILL.md`, `.claude/skills/deployment/SKILL.md` |

---

## 0. How to Read This Plan

This plan turns the business and architecture requirements into a phased delivery plan. It defines:

1. The decisions still open, which must be settled before or during Phase 0 (Section 1).
2. The solution and repository layout (Section 3).
3. The service catalogue and which domain each service owns (Section 4).
4. The shared building blocks that every service reuses (Section 5).
5. Security, accounting and messaging designs that affect many services (Sections 6–8).
6. Phase-by-phase work packages, with deliverables and exit criteria (Section 9).
7. Testing, deployment, risks and the Definition of Done (Sections 10–13).

> **Sprint specifications:** `docs/sprints/Feature_Name.md` is still an unfilled template. Each work package in Section 9 must get its own sprint file (for example, `docs/sprints/ChartOfAccounts.md`) with entities, workflows, business rules and table designs **before code is generated**, as `CLAUDE.md` §5 requires. Section 14 lists the sprint files needed. The entity outlines in this plan are the starting point for them. They are not final table designs.

---

## 1. Open Decisions and Assumptions

`BaseWorkflow.md` §10.6 says decisions that materially affect architecture, security or financial correctness must be confirmed rather than assumed. Each item below has a recommendation and a **Decisions** column. Where the Decisions column is filled, it is final and the rest of this plan follows it.

| # | Topic | Options | Recommendation (used in this plan) | Needed by | Decisions |
|---|---|---|---|---|---|
| D1 | Authentication mechanism and login style | (a) Forms login + JWT bearer in our own ASP.NET Core Identity Service; (b) Keycloak; (c) OpenIddict / Duende IdentityServer (OIDC server) | **✅ Decided (revised 2026-11-17, `next_step.md`): (a) forms login + JWT bearer** (Section 6.1). The React login form posts to the NEXORA Identity Service, which validates the credentials against the NEXORA user database and issues a short-lived RS256 JWT plus a rotating refresh token in a secure HttpOnly cookie. The gateway and services validate the JWT; authorization is role-based. **Excluded:** Keycloak, external identity providers, OpenID Connect, OAuth-based/external login. *Supersedes the earlier "Keycloak, two-stage" decision* | Phase 1 |Forms login + JWT bearer (ASP.NET Core); no Keycloak / external IdP / OIDC|
| D2 | Where Organization management lives | (a) Bounded context inside the User Administration Service; (b) a separate Organization Service | **(a)** for now, with an internal module boundary so it can be extracted later | Phase 1 |For now administration service|
| D3 | Where Financial Years and Periods live | (a) Accounting Configuration Service; (b) Accounting Engine Service | **✅ Decided: (a) Accounting Configuration Service.** The Engine checks period status through gRPC at posting time; period close uses a soft-close step to prevent postings into a closing period (Section 7.5) | Phase 2 | Accounting Configuration Service|
| D4 | How the Engine knows the Chart of Accounts | (a) gRPC call per posting; (b) local replica kept up to date by events | **✅ Decided: (a) gRPC call only (for now).** No local replica; the Engine validates accounts through `AccountLookup` gRPC (batched per journal). Posting therefore depends on Accounting Configuration availability (Section 12) | Phase 2 | For now gRPC callback only|
| D5 | Reporting read store | (a) separate PostgreSQL database with denormalised projections; (b) a columnar store (ClickHouse) | **(a)** first. Revisit (b) when operational modules increase data volume | Phase 3 |separate PostgreSQL database with denormalised projections|
| D6 | API Gateway technology | YARP / Ocelot / an external gateway (Kong, OpenShift Route) | **✅ Decided: Ocelot** (implemented in Phase 0) | Phase 0 |Ocelot|
| D7 | Deployment target | Docker Compose (dev), Kubernetes / OpenShift (prod) | **✅ Decided: Docker is the final production deployment** (Docker Compose for now; images stay OpenShift-compatible, `BaseWorkflow.md` principle 13). **Local development runs without Docker** on native services (`tools/local-dev/`, `Local_Development_Setup.md`) | Phase 0 |Docker Compose for now (production); native services for local development|
| D8 | Frontend component library and icons | `frontend/Baseline.md` placeholders are unfilled | Proposal: **Ant Design** + Tailwind CSS, `@ant-design/icons`, font 'Inter', 8px grid. Needs confirmation | Phase 1 (UI) |nt Design** + Tailwind CSS + `@ant-design/icons`|
| D9 | Client logo | `docs/reference/` does not exist | Following `CLAUDE.md` §8, create a NEXORA logo from the project requirements and store it in `docs/reference/` unless the client supplies one | Phase 1 (UI) |Will add later|
| D10 | Money precision and currency | — | `numeric(19,4)` for amounts and `numeric(19,8)` for exchange rates. Each organisation has one base currency. Transaction currency and exchange rate columns are added now (single currency at first) so multi-currency can come later without a migration redesign | Phase 2 |Money - numeric(19,4), currency - numeric(19,8)|
| D11 | Voucher / journal numbering | Gapless or gaps allowed | **Gapless per organisation + voucher type + financial year**, assigned at **posting** (drafts get a temporary reference) | Phase 2 |Gapless per organisation + voucher type + financial year|
| D12 | Test framework | — | **✅ Decided: automated testing is not required at this stage** (`CLAUDE.md` §8). When it is introduced: MSTest (architecture skill) plus Testcontainers for integration tests | Later | will implement later|

---

## 2. Technical Baseline (Binding)

| Area | Decision |
|---|---|
| Backend | C# / .NET (current LTS), ASP.NET Core, Clean Architecture per service |
| External API | REST + OpenAPI (Swagger), through the API Gateway on port **7000** |
| Internal synchronous calls | gRPC (versioned `.proto` contracts) |
| Asynchronous messaging | Wolverine over RabbitMQ: transactional **outbox**, **inbox** (idempotency), retry with backoff, **DLQ** |
| Database | PostgreSQL, **one database per service**, EF Core migrations **applied automatically at startup**, with seed data |
| Cache | Redis (permissions, reference data, configuration). Never the system of record |
| Security | Forms login + JWT bearer (RS256) issued by the NEXORA Identity Service, rotating refresh token in an HttpOnly cookie (Section 6.1). Plus role-based authorization (roles → permission policies) and data-level scopes. No external identity provider, OIDC or OAuth login |
| Observability | OpenTelemetry (traces, metrics, logs) and Serilog. Trace context is propagated across REST, gRPC and RabbitMQ |
| Frontend | React + TypeScript + Vite + Tailwind CSS, on port **7001** |
| Packaging | One container image per service, each deployed independently |
| Testing | Not required at this stage (D12, `CLAUDE.md` §8). Section 10 describes the strategy for when testing is introduced |
| Metadata | Authors `NEXORA@nexora.com`, Copyright `© 2026 NEXORA`, set centrally in `Directory.Build.props` and `package.json` |

---

## 3. Solution and Repository Structure

```
D:\YOA
├── Api/                                   # Backend root (architecture skill: "Api")
│   ├── Directory.Build.props              # Authors, Copyright, nullable, analyzers, TreatWarningsAsErrors
│   ├── Directory.Packages.props           # Central package version management
│   ├── Nexora.sln
│   ├── src/
│   │   ├── BuildingBlocks/
│   │   │   ├── Nexora.BuildingBlocks.Domain/          # Entity, AggregateRoot, ValueObject, DomainEvent, Result
│   │   │   ├── Nexora.BuildingBlocks.Application/     # CQRS abstractions, validation pipeline, paging, ApiResponse
│   │   │   ├── Nexora.BuildingBlocks.Infrastructure/  # EF Core base DbContext, auditing interceptor, migration runner, Redis cache
│   │   │   ├── Nexora.BuildingBlocks.Messaging/       # Wolverine + RabbitMQ setup, outbox/inbox, retry/DLQ conventions
│   │   │   ├── Nexora.BuildingBlocks.Security/        # JWT validation, permission policy provider, data-scope filters
│   │   │   ├── Nexora.BuildingBlocks.Observability/   # OpenTelemetry + Serilog, correlation-ID middleware
│   │   │   └── Nexora.BuildingBlocks.Web/             # Global exception handler, security headers, health checks, OpenAPI
│   │   ├── Contracts/
│   │   │   ├── Nexora.Contracts.IntegrationEvents/    # Versioned event records (e.g. JournalPostedV1)
│   │   │   └── Nexora.Contracts.Protos/               # .proto files + generated gRPC clients
│   │   ├── Gateway/
│   │   │   └── Nexora.Gateway/                        # Ocelot API gateway (port 7000), decision D6
│   │   └── Services/
│   │       ├── Identity/
│   │       │   ├── Nexora.Identity.Api/
│   │       │   ├── Nexora.Identity.Application/
│   │       │   ├── Nexora.Identity.Domain/
│   │       │   └── Nexora.Identity.Infrastructure/
│   │       ├── UserAdministration/        (same 4-project layout)
│   │       ├── Audit/
│   │       ├── AccountingConfiguration/
│   │       ├── AccountingEngine/
│   │       ├── Workflow/
│   │       ├── Reporting/
│   │       ├── Configuration/
│   │       ├── Notification/
│   │       └── Document/
│   └── tests/
│       ├── Nexora.<Service>.UnitTests/
│       ├── Nexora.<Service>.IntegrationTests/       # Testcontainers: PostgreSQL, RabbitMQ, Redis
│       └── Nexora.ArchitectureTests/                # NetArchTest: enforce layer dependencies
├── App/                                   # Frontend root (architecture skill: "App")
│   ├── package.json                       # author: NEXORA@nexora.com
│   └── src/
│       ├── app/            # bootstrapping, router, providers
│       ├── config/         # env-driven configuration
│       ├── shared/         # UI kit wrappers, http client, auth, permission guard
│       └── domains/
│           ├── authentication/
│           ├── administration/   # users, roles, permissions, organisations
│           ├── accounts/         # COA, periods, journals, vouchers, parties
│           ├── approvals/
│           └── reports/
├── deploy/
│   ├── docker-compose.yml                 # Local stack: PostgreSQL, RabbitMQ, Redis, Jaeger/OTel collector, services
│   ├── docker-compose.override.yml
│   └── k8s/                               # Helm charts / manifests per service (OpenShift-compatible)
└── docs/
    ├── implementation/                    # This plan + per-phase technical designs
    ├── reference/                         # Client logo / brand assets (D9)
    ├── requirements/
    └── sprints/
```

**Layer dependency rules** (enforced by architecture tests):
`Api → Application → Domain`, and `Infrastructure → Application/Domain`. Domain references only BuildingBlocks.Domain. Controllers contain no business logic and never reference `DbContext`.

---

## 4. Service Catalogue

| Service | Owns (bounded context) | Database | Exposes | Phase |
|---|---|---|---|---|
| **API Gateway** | Routing, token validation, rate limiting, CORS | — | REST :7000 | 0 |
| **Identity** (D1) | Credentials (password hashes, history, lockout), login, JWT signing, sessions and refresh tokens (rotation, revocation), change/reset password, login history, session revocation | `nexora_identity` | `/api/auth/*`, `/api/v1/identity/*` | 1 |
| **User Administration** | Users, roles, permission catalogue/hierarchy, role-permission mapping, user data scopes, organisation hierarchy (D2) | `nexora_useradmin` | REST, gRPC `PermissionService`, `OrganizationService` | 1 |
| **Audit** | Append-only audit trail for all services | `nexora_audit` | REST (query), consumes `AuditRecordedV1` | 1 |
| **Configuration** | Central application settings (feature flags, numbering formats, org settings) | `nexora_config` | REST, gRPC | 1 |
| **Accounting Configuration** | Account types, account groups, ledger accounts, financial statement classification, financial years and periods (D3), accounting event definitions, event-to-ledger mappings | `nexora_acctconfig` | REST, gRPC `AccountLookup`, `PeriodService`, `MappingResolver` | 2 |
| **Accounting Engine** | Journals, vouchers, posting, GL entries, balances, party sub-ledgers (AR/AP), opening balances, year-end close | `nexora_acctengine` | REST, consumes accounting events | 2 |
| **Workflow** | Approval rules, approval instances, steps, segregation-of-duties checks | `nexora_workflow` | REST, gRPC, events | 2 |
| **Reporting** | Read-optimised projections: balances, GL lines, registers, AR/AP ageing | `nexora_reporting` (D5) | REST (reports, export) | 3 |
| **Notification** | Email and in-app notifications, templates | `nexora_notification` | consumes `NotificationRequestedV1` | 3 |
| **Document** | File storage metadata, attachments | `nexora_document` + object storage | REST | 3 |
| **Party** | Customers, suppliers, karigars (job workers), tax details, terms, KYC, control accounts; master of the parties formerly in the Engine (P4-Q1) | `nexora_party` | REST, gRPC `PartyLookup`, events | 4 |
| **Inventory** | Metals, purities, item categories, designs, locations, **board rates** (P4-Q3), tagged pieces, metal lots, stock movements, valuation | `nexora_inventory` | REST, gRPC `RateService`, `StockService`, accounting events | 4 |
| **Purchasing** | Supplier bills, purchase returns, supplier payments (money / fine-gold weight), karigar job work and metal account | `nexora_purchasing` | REST, gRPC `MetalAccount`, accounting events | 4 |
| **Sales** | Sales orders (rate-fixed / unfixed), sales invoices with tenders, returns, customer receipts | `nexora_sales` | REST, accounting events | 4 |
| **Payment Integration** | Payment gateway integration | `nexora_payment` | REST, events | 5 |
| Payroll / Manufacturing | Operational modules | One database each | REST, publish accounting events | 5 |

Internal service ports, connection strings, broker and Redis endpoints all come from **environment variables / appsettings**. None are hardcoded.

---

## 5. Cross-Cutting Building Blocks (Phase 0)

Every service gets the following from the BuildingBlocks packages:

| Concern | Implementation |
|---|---|
| API response envelope | `ApiResponse<T> { success, statusCode, data, message, errors[] }` (backend skill) |
| Error handling | Global `IExceptionHandler` that maps domain/validation/authorization exceptions to RFC 7807 inside the envelope. No stack traces or internal details are returned |
| Validation | FluentValidation in a Wolverine/mediator pipeline. Every command and query is validated |
| Persistence | EF Core (Npgsql). `AuditableEntity` (CreatedBy/At, ModifiedBy/At), `OrganizationId` on tenant-scoped entities, optimistic concurrency (`xmin` row version) |
| Migrations and seed | `MigrationHostedService` runs `Database.MigrateAsync()` and then the idempotent `ISeeder`s at startup (architecture skill). It uses an advisory lock so only one replica migrates |
| Messaging | Wolverine with PostgreSQL message persistence: durable **outbox** (same transaction as business data), durable **inbox** (idempotent consumers), exponential retry (e.g. 3 local, then 5 scheduled), then a **DLQ** per queue |
| Integration events | Records in `Nexora.Contracts.IntegrationEvents`, with a version suffix (`V1`). Each event carries `EventId`, `OccurredAt`, `CorrelationId`, `CausationId`, `OrganizationId`, `UserId` |
| Caching | `IDistributedCache` (Redis) behind an `ICacheService` with key conventions and TTLs. Entries are invalidated by events |
| Security | JWT bearer validation, a `[HasPermission("…")]` policy provider, `ICurrentUser`, `IDataScope` (EF global query filters for organisation/branch) |
| Observability | OpenTelemetry tracing for ASP.NET Core, HttpClient, gRPC, Npgsql and Wolverine; metrics; Serilog to console (JSON) plus an OTel exporter; `X-Correlation-ID` middleware |
| Web hardening | Security headers (CSP, X-Content-Type-Options, X-Frame-Options, Referrer-Policy, HSTS), HTTPS, CORS from configuration, rate limiting at the gateway |
| Health | `/health/live` and `/health/ready` (PostgreSQL, RabbitMQ, Redis checks) |
| API docs | OpenAPI document per service, aggregated at the gateway in development, with sample requests and responses |
| Container | Multi-stage `Dockerfile` per service, non-root user, read-only filesystem compatible (OpenShift arbitrary UID) |

---

## 6. Security and Authorization Design (Phase 1)

### 6.1 Authentication: forms login + JWT bearer (`BaseWorkflow.md` §5.5, decision D1 revised 2026-11-17)

**Decision D1 (revised, `docs/requirements/next_step.md`):** authentication is implemented in ASP.NET Core by the NEXORA **Identity Service**.
- Users sign in with a username/password form in the React app.
- Credentials are validated against the NEXORA user database (`nexora_identity`).
- The Identity Service issues a short-lived **RS256 JWT access token** and a rotating, opaque **refresh token** in a secure HttpOnly cookie.
- The API Gateway and every service validate the JWT (bearer authentication).
- Authorization is **role-based**: roles → permissions, enforced server-side (6.2).

**Explicit exclusions:** no Keycloak, no external identity provider, no OpenID Connect, no OAuth-based or external login, and no extra authentication infrastructure. Detailed requirements: `docs/sprints/IdentityAndAuthentication.md`.

**Responsibilities**

| Component | Owns |
|---|---|
| **NEXORA Identity Service** | Credential store (password hashes with ASP.NET Core `PasswordHasher`, password history), password policy, lockout, login, JWT signing (private key from the secret store), sessions, refresh-token generation, storage (hash only), rotation, reuse detection and revocation, change and reset password, login history and security audit records |
| **API Gateway** | Routes `/api/auth/*` to Identity (anonymous), validates the bearer JWT on every other route, per-IP rate limits on the login endpoints, CORS with credentials for the SPA origin only |
| **Every service** | Validates the bearer JWT again (`Nexora.BuildingBlocks.Security`; the gateway is not trusted on its own); `[HasPermission]` role-based authorization; data scopes |
| **User Administration** | Business user profile, organisation assignments, roles, permissions, data scopes. Never sees passwords or tokens |

#### 6.1.1 Flows

```
React SPA (:7001)                    API Gateway (:7000)                 Identity Service                  nexora_identity
/login form
  │ POST /api/auth/login {username,password} ─▶ anonymous, rate-limited ─▶ verify PasswordHasher hash ──▶ identity_users, user_credentials
  │                                                                     lockout / active / must-change
  │                                                                     create session + refresh token ──▶ user_sessions, refresh_tokens
  │                                                                     sign JWT (RS256, kid)             login_attempts + audit (outbox)
  │ ◀── 200 { accessToken, expiresIn } + Set-Cookie: __Secure-nexora_rt (HttpOnly; Secure; SameSite=Strict; Path=/api/auth)
  │
  │ API call: Authorization: Bearer <JWT> ─▶ validate JWT (public key) ─▶ service validates JWT again → [HasPermission] → roles → permissions
  │
  │ 60 s before exp, or on 401: POST /api/auth/refresh (cookie + X-NEXORA-CSRF) ─▶ rotate refresh token → new JWT + new cookie
  │                                                                     reused token → revoke whole session → 401 SESSION_EXPIRED
  │ logout: POST /api/auth/logout (cookie + X-NEXORA-CSRF) ─▶ revoke session + its refresh tokens, clear cookie → 204
```

**Identity Service API**

| Endpoint | Purpose |
|---|---|
| `POST /api/auth/login` | Validates the credentials; returns the access token and sets the refresh cookie |
| `POST /api/auth/refresh` | Rotates the refresh token (one-time use) and returns a new access token; reuse revokes the session |
| `POST /api/auth/logout` | Revokes the session and its refresh tokens and clears the cookie (always 204) |
| `POST /api/auth/change-password` | Forced change after a temporary password (unauthenticated, with username), or voluntary change (bearer). The voluntary change revokes the user's other sessions |
| `POST /api/auth/switch-organization` | Changes the session's active organisation (`org` claim) |
| `/api/v1/identity/users/{id}/…` | Admin: temporary password, revoke sessions, unlock, status |

**Login rules**
- **Password policy** (Q2): 12–128 characters, upper, lower, digit, special, not the username, last 5 not reused, no expiry.
- **Lockout:** 5 consecutive failures → locked for 15 min; admin unlock.
- **Generic errors:** unknown user, wrong password, and locked, disabled or password-less accounts all return the same `401 AUTH_FAILED`. A dummy hash is verified for unknown users so response timing is equal. The specific reason is only in login history and audit.
- **Forced password change** (first login or after an admin reset): `403 PASSWORD_CHANGE_REQUIRED`; the React app shows the change-password screen.
- **Inactive users:** deactivation in User Administration (`UserDeactivatedV1`) marks the Identity account inactive and revokes all its sessions.
- **Login history:** every attempt is recorded with result, IP, user agent and timestamp, and published as `AuditRecordedV1` (category `Security`).
- Login and change-password are rate limited per IP at the gateway (Q11).

**Access token (JWT)**
- **Format and claims:** JWS, `alg=RS256`, `typ=at+jwt`, `kid`. Claims:
  - `iss` = `Jwt:Issuer`, `aud` = `nexora-api`
  - `sub` = NEXORA user id, `sid` = session id, `org` = active organisation, `name`
  - `jti`, `iat`, `nbf`, `exp` (15 min)
- **No roles or permissions in the token.**
- **Signing key management:**
  - RSA 3072-bit key pairs identified by `kid`
  - the private key is held only by Identity (Docker secret in production; user-level key file locally, created by `tools/local-dev/setup-jwt-keys.ps1`) and is never committed or stored in a database
  - validators get the public keys from configuration (`Authentication:SigningKeys`, Q10)
  - **rotation:** add the new public key to validators → switch `Jwt:ActiveKeyId` → remove the old key after ≥ 16 min; on compromise, remove it at once
- **Validation (gateway and services, identical):**
  - issuer and audience
  - lifetime with an expiry required; clock skew 30 s
  - signed tokens only, signing key resolved by `kid`
  - algorithms limited to RS256 (`none` and `HS*` rejected); type `at+jwt`
  - required claims `sub`, `sid`, `org`, `jti`
  - outside Development, a service will not start without an issuer, an audience and a public key

**Refresh token and cookie**
- **Token:** opaque, 32 random bytes; only the SHA-256 hash is stored (`refresh_tokens`). Each token is single-use and rotated on every refresh. A reused token revokes the whole session.
- **Lifetimes:** session idle 30 min, absolute 10 h (Q3).
- **Revoked on:** logout, reuse, deactivation, admin temporary password, admin revoke, and voluntary password change (other sessions).
- **Cookie:** `__Secure-nexora_rt`, `HttpOnly; Secure; SameSite=Strict; Path=/api/auth`, no `Domain`, `Max-Age` = the token's remaining lifetime. Refresh, logout and switch-organization also check `Origin` and require `X-NEXORA-CSRF: 1`. The refresh token never appears in a response body.

**Token expiry and unauthorized requests**
- **401:** missing or invalid token → `UNAUTHENTICATED`; expired token → `TOKEN_EXPIRED` with `WWW-Authenticate: Bearer error="invalid_token"`. The SPA refreshes once and retries once. When the refresh itself fails with `SESSION_EXPIRED`, it goes to `/login`.
- **403:** a missing permission returns `FORBIDDEN` and is audited. The SPA shows "Access denied" and never refreshes on a 403.
- **429:** rate-limited login attempts return `RATE_LIMITED` with `Retry-After`.
- **Logout:** an access token stays valid for at most 15 min after logout, and permission evaluation treats inactive users as having no permissions immediately.

**Frontend**
- React login page and forced change-password screen in `domains/authentication`. All login and token logic sits behind the `AuthService` interface (`JwtFormAuthService`).
- The access token is kept **in memory only**. On page reload the app silently calls `/api/auth/refresh`, and refreshes are serialised across tabs (Web Locks). **Nothing is stored in `localStorage` or `sessionStorage`.**
- The HTTP client attaches the bearer token (via `setAccessTokenProvider`, already in place).

#### 6.1.2 Design rules
1. Only the Identity Service handles passwords and signs tokens; the gateway and the services only validate tokens.
2. No service parses tokens by hand or calls login endpoints; validation is done only by `Nexora.BuildingBlocks.Security`.
3. Tokens carry no roles or permissions (Q13); authorization is resolved per request.
4. Frontend login code is isolated behind `AuthService`; no screen calls `/api/auth/*` directly.
5. Session revocation is event-driven (`UserDeactivatedV1`) or an Identity API action; refresh tokens are the only revocable credential.
6. Adding an external identity provider, OIDC or OAuth login later would need a new decision. It is out of scope for this plan.

### 6.2 Permission model (role-based authorization + policies)

- **Role-based:** users receive roles per organisation; roles grant permissions; each endpoint requires a permission (`[HasPermission]`). Role names are never hard-coded in endpoints and are not carried in the token (Q13 in `Phase1_Overview.md`).

- **Permission key** format: `{module}.{resource}.{action}`, for example `accounts.journal.post` or `admin.user.deactivate`.
- **Actions**: View, Create, Edit, Delete, Submit, Approve, Reject, Cancel, Post, Reverse, Export, Print, Configure (§5.3).
- **Catalogue ownership:** each service declares its permissions in code (a static catalogue) and **registers them at startup** with User Administration through the `PermissionCatalogRegisteredV1` event. User Administration owns the **configurable hierarchy** (Module → Feature → Permission) and the menu/screen metadata, so adding a screen needs no code change in User Administration (§5.4).
- **Resolution:** services check permissions through `HasPermission` → `IPermissionEvaluator`. That evaluator reads from Redis (`perm:{userId}:{orgId}`) and falls back to the gRPC call `UserAdministration.GetEffectivePermissions`. The cache is invalidated by `RolePermissionsChangedV1` and `UserRolesChangedV1`.
- **Super-admin bootstrap:** the seeder creates a System Administrator role and the initial admin user. The initial password comes from a **secret or environment variable** and must be changed on first login.

### 6.3 Data-level authorization (§5.6)

- `UserDataScope` (in User Administration) grants a user access to specific organisations, branches, departments or warehouses, or limits them to own-record or assigned-record access.
- Services apply the scopes through **EF Core global query filters** using `IDataScope` (resolved and cached like permissions). Writes check that the target record's organisation and branch are within scope.
- Having permission for an operation does **not** grant access to every record. Both checks are always applied.

### 6.4 Segregation of duties (§5.7)

- Enforced by the Workflow Service's approval rules. The `RequireIndependentApprover` flag rejects approval when `approverId == initiatorId`.
- The Accounting Engine checks this rule again before posting, as a second line of defence.

### 6.5 Security auditing

Successful and failed logins, lockouts, logouts, permission denials (403), user, role and permission changes, and data-scope changes all publish `AuditRecordedV1`.

---

## 7. Accounting Design (Phase 2)

### 7.1 Core rules (`BaseWorkflow.md` §2.2)

| Rule | Enforcement |
|---|---|
| Double entry; debits = credits | `Journal` aggregate invariant, checked on Submit and again inside the posting transaction. A database `CHECK` and a balance check in the posting procedure guard the line totals |
| Organisation and period context | Every journal has `OrganizationId`, `BranchId?`, `FinancialPeriodId`. Posting is rejected unless `PeriodService` (Accounting Configuration, D3) reports the period **Open**, checked immediately before the posting transaction commits |
| Posted entries immutable | No update or delete on posted `Journal`, `JournalLine` or `GLEntry`. The repository refuses it, and a DB trigger raises an exception on UPDATE/DELETE of posted rows |
| Corrections | Only by **reversal** (a mirror journal linked through `ReversalOfJournalId`) or an adjustment journal |
| Source traceability | `SourceModule`, `SourceDocumentType`, `SourceDocumentId`, `SourceEventId` on every journal |
| Engine independence | Operational modules publish events only. Only the Engine writes GL |

### 7.2 Key entities (outline for sprint files)

**Accounting Configuration Service**
- `AccountType`: Asset, Liability, Equity, Income, Expense (seeded, fixed), each with a `NormalBalance` (Dr/Cr).
- `AccountGroup`: hierarchical (`ParentGroupId`, materialised path), `AccountTypeId`, `OrganizationId`.
- `LedgerAccount`: code, name, `AccountGroupId`, `IsPostingAllowed`, `IsControlAccount` (AR/AP/Bank/Cash), `StatementClassification` (BS/PL line), `CashFlowCategory` (Operating/Investing/Financing/Cash, needed for the cash flow statement), `Status`, currency.
- `FinancialStatementLine`: configurable report layout tree, independent of the account hierarchy (§2.2 "designed independently").
- `AccountingEventDefinition`: central catalogue (`SALES_INVOICE_POSTED`, `CUSTOMER_ADVANCE_RECEIVED`, …) with the payload schema and amount components (e.g. `NetAmount`, `TaxAmount`, `Discount`).
- `FinancialYear`, `FinancialPeriod` (status: Future → Open → SoftClosed → Closed), D3.
- `AccountingEventMapping` + `MappingRule`: for an event and amount component, the debit/credit ledger account, resolved by dimensions (organisation, branch, item category, party category, warehouse, tax code) with a **specificity-based priority** (most specific match wins).

**Accounting Engine Service**
- `Journal` (header): number, date, type (General, Receipt, Payment, Contra, Sales, Purchase, Opening, Reversal, Closing), status (Draft → Submitted → UnderApproval → Approved → Posted; Rejected; Cancelled; Reversed), source reference, narration, currency, exchange rate.
- `JournalLine`: ledger account, party (optional), debit, credit, base-currency amounts, dimensions (branch, cost centre, …).
- `GLEntry`: immutable posted line (the ledger of record).
- `AccountBalance`: per org + account + period, updated **in the same transaction** as posting (running debit/credit).
- `Party` (customer/supplier sub-ledger accounts) and `OpenItem` (invoice/advance open balances) with `Allocation` (receipt-to-invoice matching), which supports AR/AP and ageing.
- `NumberSequence`: gapless numbering (D11) under a row lock.
- `ProcessedAccountingEvent`: idempotency key (`SourceEventId` unique), together with the Wolverine inbox.
- No copy of the Chart of Accounts (D4): ledger accounts and periods are validated through gRPC (`AccountLookup`, `PeriodService`), one batched call per journal.

### 7.3 Manual journal lifecycle

```
Draft ──Submit──▶ Submitted ──(Workflow starts)──▶ UnderApproval ──Approve(all levels)──▶ Approved ──Post──▶ Posted ──Reverse──▶ Reversed
  │                    │                                   │
  └──Cancel──▶ Cancelled   └──────────Reject──────────────┴──▶ Rejected (→ editable as Draft copy)
```
- Edit is allowed only in Draft. Submit validates balance, period and account status.
- If no approval rule applies, Submit moves the journal directly to Approved (configurable).
- Post: in one transaction it assigns the gapless number, writes GL entries, updates balances and writes the outbox event `JournalPostedV1`.

### 7.4 Automatic posting flow (§6.1)

1. An operational service commits its document and writes `XxxPostedV1` to its **outbox** in the same transaction.
2. Wolverine delivers the event to the Engine's queue.
3. The Engine's **inbox** and its `ProcessedAccountingEvent` check drop duplicates.
4. The Engine resolves mappings through the gRPC call `MappingResolver.Resolve`, builds the lines, and validates balance, period (`PeriodService`) and accounts (`AccountLookup`). If Accounting Configuration is unavailable, the message is retried (it is never lost).
5. It posts according to the event's policy (auto-post, or create Draft for review).
6. It publishes `AccountingPostingCompletedV1 { SourceDocumentId, JournalId, JournalNumber }`. The source module stores this accounting reference.
7. On failure (missing mapping, closed period, unbalanced), the Engine records `AccountingPostingFailed` in a **Posting Exception queue** (UI screen) and publishes `AccountingPostingFailedV1`. Transient errors are retried and then sent to the DLQ. After the mapping is fixed, an operator can **reprocess** the event.
8. A **reconciliation job** compares source documents with accounting references and flags any gaps (§6.3).

### 7.5 Period close and year-end

- **Period close (owned by Accounting Configuration, D3):**
  1. The period moves to **SoftClosed**; from then on the Engine's `PeriodService` check rejects new postings for it.
  2. Accounting Configuration asks the Engine (gRPC `PostingStatus.GetPendingForPeriod`) whether any Draft/Submitted/Approved journals or unprocessed accounting events remain.
  3. Only when none remain does the period become **Closed** and `FinancialPeriodStatusChangedV1` is published.
  Re-opening needs the `accounts.period.reopen` permission and is audited.
- **Year-end close:** generates a closing journal that moves Income/Expense balances to Retained Earnings (the ledger comes from configuration) and creates the next year's opening balances for Balance Sheet accounts.

---

## 8. Messaging Contracts (initial)

| Event | Publisher | Consumers |
|---|---|---|
| `UserCreatedV1`, `UserDeactivatedV1`, `UserRolesChangedV1` | UserAdmin | Identity, Audit, Reporting |
| `RolePermissionsChangedV1`, `UserDataScopeChangedV1` | UserAdmin | All services (cache invalidation) |
| `PermissionCatalogRegisteredV1` | Every service | UserAdmin |
| `OrganizationCreatedV1/UpdatedV1` | UserAdmin | AcctConfig, Engine, Reporting |
| `UserIdentityProvisionedV1`, `UserLoginRecordedV1` | Identity | UserAdmin |
| Security events (login success/failure, lock, logout, refresh reuse, password change/reset, session revocation) | Identity | Audit — published as `AuditRecordedV1` with category `Security` (approved 2026-11-17; replaces `UserLoggedInV1`, `LoginFailedV1`, `AccountLockedV1`) |
| `AuditRecordedV1` | Every service | Audit |
| `LedgerAccountCreatedV1/UpdatedV1/StatusChangedV1` | AcctConfig | Reporting, Audit |
| `AccountingMappingChangedV1` | AcctConfig | Audit |
| `ApprovalRequestedV1` (command) / `ApprovalCompletedV1`, `ApprovalRejectedV1` | Engine → Workflow / Workflow → Engine | Engine, Notification |
| `JournalPostedV1`, `JournalReversedV1` | Engine | Reporting, Audit |
| `FinancialPeriodStatusChangedV1` | AcctConfig | Engine, Reporting, operational modules |
| `AccountingPostingCompletedV1/FailedV1` | Engine | Source modules |
| `NotificationRequestedV1` (command) | Any | Notification |
| `PartyCreatedV1/UpdatedV1/StatusChangedV1` (publisher moves from the Engine to Party in Phase 4), `PartySnapshotV1` | Party | Engine (sub-ledger projection), Sales, Purchasing, Reporting |
| `BoardRateChangedV1` | Inventory | Reporting, Sales, Purchasing |
| `SalesOrderConfirmedV1`, `SalesInvoicePostedV1`, `SalesReturnPostedV1` (operational) | Sales | Purchasing (job order), Inventory (stock issue / return), Reporting |
| `PurchaseBillPostedV1`, `JobWorkReceiptPostedV1`, `MetalSettlementPostedV1` (operational) | Purchasing | Inventory, Reporting |
| Accounting events `SALES_INVOICE_POSTED` v2, `CUSTOMER_RECEIPT_RECEIVED`, `SALES_RETURN_POSTED`, `PURCHASE_BILL_POSTED` v2, `SUPPLIER_PAYMENT_MADE`, `PURCHASE_RETURN_POSTED`, `JOBWORK_METAL_RECEIVED`, `METAL_SETTLEMENT_POSTED`, `STOCK_ISSUED_FOR_SALE`, `STOCK_ADJUSTMENT_POSTED`, `METAL_LOSS_POSTED` (+ existing advance events) | Sales, Purchasing, Inventory (Phase 4, `Phase4_Implementation_Plan.md` §8) | Engine |
| `PayrollProcessedV1`, … | Operational modules (Phase 5) | Engine |

Conventions: commands go to a single queue per handler and events are fanned out through exchanges. Contracts are versioned, so breaking changes create a `V2` and both versions are consumed during the transition. Every message carries `CorrelationId`.

---

## 9. Phased Delivery Plan

Durations assume 2-week sprints and a squad of about 4 backend, 2 frontend and 1 QA developer. They are **estimates for planning only**.

### Phase 0 — Platform Foundation (Sprints 0–1, ~3–4 weeks) — ✅ Implemented 2026-11-14 (see `Phase0_Platform_Foundation.md`)

| WP | Work package | Deliverables |
|---|---|---|
| 0.1 | Repository and solution skeleton | Structure from Section 3, `Directory.Build.props` (author/copyright), central package management, `.editorconfig`, analyzers |
| 0.2 | BuildingBlocks | All Section 5 libraries |
| 0.3 | Contracts | Event and proto projects, versioning conventions |
| 0.4 | API Gateway | Ocelot routes from configuration (D6) (`/api/auth/*` to the Identity Service in Phase 1; the gateway and services validate the Identity-issued JWT with the configured public key), JWT validation, CORS, rate limiting (stricter on login endpoints), correlation ID |
| 0.5 | Local infrastructure | `docker-compose` with PostgreSQL, RabbitMQ (management UI), Redis, OTel Collector + Jaeger, Seq/Grafana (optional) |
| 0.6 | Service template | A "Sample" service that proves outbox → RabbitMQ → inbox, retry → DLQ, migrations and seed at startup, health, OpenAPI, OTel. Later services are cloned from it |
| 0.7 | CI pipeline | Build (warnings as errors), frontend lint, container build per service, dependency vulnerability scan. Tests are not part of the current stage (D12) |
| 0.8 | Frontend shell | Vite + React + TS + Tailwind + Ant Design + `@ant-design/icons` (D8), routing, env config, HTTP client, error boundary, layout shell, theming |
| 0.9 | Fill in project templates | Complete `deployment/SKILL.md` and `frontend/Baseline.md` placeholders (D7, D8) |

**Exit criteria:** `docker compose up` starts the stack; the sample service completes the outbox → RabbitMQ → inbox round trip (the item becomes `Acknowledged`) and ignores a redelivered event; CI is green; traces show up across HTTP → service → RabbitMQ. These criteria are verified manually (see `Phase0_Platform_Foundation.md`).

### Phase 1 — Identity, User Administration and Audit (Sprints 2–5, ~8 weeks)

| WP | Work package | Key items |
|---|---|---|
| 1.1 | Identity Service: forms login + JWT bearer (Section 6.1) | Credential store in `nexora_identity` (`PasswordHasher` hashes, password history, policy, lockout); login/refresh/logout/change-password/switch-organization API; RS256 JWT issuance with `kid`-based signing-key management (secret store, rotation procedure); sessions and opaque refresh tokens (hash-only storage, rotation, reuse detection, revocation); secure refresh cookie + CSRF checks; provisioning from User Administration events, temporary password, unlock, session revocation; login history + security audit; anti-enumeration. Security building block and gateway validate issuer, audience, lifetime, RS256 and configured public keys; 401/403 handling. Follows the design rules (6.1.2) |
| 1.2 | Organisation management | Configurable hierarchy (Enterprise → Legal Entity → Company → Business Unit → Branch → Department/Warehouse), base currency per company, active/inactive |
| 1.3 | User management | Create, edit, activate/deactivate users, provisioning (`UserCreatedV1` → Identity Service creates the credential record; the user id is the token `sub`), user–organisation assignments |
| 1.4 | Role and permission management | Role CRUD, permission catalogue registration, configurable hierarchy/menu metadata, role–permission assignment, user–role mapping |
| 1.5 | Authorization runtime | `PermissionService` gRPC, Redis permission cache + invalidation, `HasPermission` policies, data-scope query filters, effective-permissions endpoint for the UI (menu rendering) |
| 1.6 | Data-level access | `UserDataScope` management (organisation/branch/department/own/assigned) |
| 1.7 | Audit Service | Append-only store, hash-chained records for tamper evidence, DB role without UPDATE/DELETE, query API with filters, retention configuration |
| 1.8 | Configuration Service (MVP) | Organisation-level settings (numbering formats, policies) with Redis caching |
| 1.9 | Frontend | **Login:** React login page and forced change-password screen, `AuthService` interface with the `JwtFormAuthService` implementation, in-memory access token, silent refresh on reload and before expiry (serialised across tabs), 401 interceptor (one refresh, one retry), 403 access-denied page, logout, route guards. Profile screen with change password, organisation switcher, users, roles, permission matrix, data scopes, organisations, audit log viewer, login history. Menus are driven by effective permissions, while the server still enforces every check |

**Seed data:** System Administrator role, the initial admin (credentials from secret/env), the permission catalogue, a sample organisation hierarchy (dev only).

**Exit criteria:** a user can log in through the React login form and receives an RS256 JWT issued by the NEXORA Identity Service that the gateway and every service validate with the configured public key (issuer, audience, lifetime, algorithm); locked or deactivated users are refused with a generic message; a user whose password was reset is forced to change it; refresh tokens rotate and reusing an already-used refresh token revokes the session; logout revokes the refresh tokens; expired or invalid tokens get 401 and the SPA renews or returns to login; no token is stored in browser storage and the refresh cookie is `HttpOnly; Secure; SameSite=Strict`; menus and APIs respect permissions; a user without permission gets 403, which is audited; branch-scoped users see only their branch's data; all security events are present in Audit.

### Phase 2A — Accounting Foundation: COA, Periods, Journals, GL (Sprints 6–9, ~8 weeks)

| WP | Work package | Key items |
|---|---|---|
| 2.1 | Chart of Accounts | Account types (seeded), group hierarchy, ledger accounts, normal balance, statement classification, cash-flow category, validation (no posting to group accounts, no deleting accounts that have postings, only deactivation), standard COA template seed per organisation |
| 2.2 | Financial years and periods (Accounting Configuration, D3) | Year creation that generates monthly periods, open/soft-close/close/re-open with permissions and audit, `PeriodService` gRPC |
| 2.3 | Journal management | Draft CRUD, multi-line entry, dimension fields, attachments (Document service later), Submit/Cancel, balance and period validation |
| 2.4 | Workflow Service (MVP) | Approval rules (transaction type, amount range, organisation/branch, levels, approver role), instance tracking, approve/reject with comments, segregation-of-duties enforcement, "My Approvals" inbox |
| 2.5 | Posting engine | Account and period validation through gRPC (`AccountLookup`, `PeriodService`, D4), posting transaction (number, GL entries, balances, outbox), `PostingStatus` gRPC for period close, reversal, posted-row immutability triggers, idempotency |
| 2.6 | General Ledger / Trial Balance (operational) | Account ledger and Trial Balance queries from engine balances (later served by Reporting in Phase 3) |
| 2.7 | Frontend | COA tree editor, ledger account forms, years/periods, journal entry grid (keyboard friendly, running Dr/Cr totals), approval inbox, journal view and reversal |

**Exit criteria:** a full manual journal cycle (Draft → Approve → Post → Reverse) works with segregation of duties enforced; unbalanced or closed-period postings are rejected; posted rows cannot be modified even with direct SQL from the app role; the trial balance always balances.

### Phase 2B — Vouchers, Cash/Bank, AR/AP, Accounting Events (Sprints 10–12, ~6 weeks)

| WP | Work package | Key items |
|---|---|---|
| 2.8 | Vouchers | Receipt, Payment, Contra and Journal vouchers as typed journals with their own numbering and print templates |
| 2.9 | Cash and bank management | Bank/cash accounts as control ledgers, bank details, bank reconciliation (statement import is a later item) |
| 2.10 | Party sub-ledger (AR/AP) | Customer/supplier accounts (lightweight parties until Sales/Purchasing exist), open items, advance handling, allocation of receipts and payments to invoices |
| 2.11 | Opening balances | Opening balance journal per organisation/year; the cut-over must balance (difference goes to an Opening Balance Difference account, flagged) |
| 2.12 | Accounting event definitions and mappings | Event catalogue, mapping rules with dimension priority, mapping test tool ("simulate posting"), `MappingResolver` gRPC |
| 2.13 | Automatic posting pipeline | Event consumer, idempotency, posting exceptions queue + UI, reprocess, `AccountingPostingCompleted/Failed` events, reconciliation job. Tested with a **test-harness publisher** that stands in for the future Sales/Purchasing services |
| 2.14 | Period and year-end close | Close checklist validation, closing journal to Retained Earnings, opening balance carry-forward |

**Exit criteria:** sending the same `CustomerAdvanceReceivedV1` event 3 times produces exactly one journal; a missing mapping produces a posting exception that can be reprocessed after the mapping is fixed; year-end close produces correct opening balances.

### Phase 3 — Reporting, Notifications, Documents (Sprints 13–16, ~8 weeks)

| WP | Work package | Key items |
|---|---|---|
| 3.1 | Reporting projections | Consumers for `JournalPostedV1`/`JournalReversedV1`/COA events, then denormalised tables (GL lines, balances by org/branch/account/period, party balances, open items). Includes a projection rebuild (replay) capability |
| 3.2 | Financial statements | Trial Balance, P&L, Balance Sheet (driven by statement-line configuration, never hardcoded positions), Cash Flow (indirect method using the cash-flow categories), General Ledger, Account Ledger |
| 3.3 | Registers and sub-ledger reports | Journal register, voucher register, AR/AP ageing, party statements, transaction summaries |
| 3.4 | Report security | Every report applies permission checks and data scopes (org/branch) |
| 3.5 | Export and print | Excel/CSV/PDF export (permissions `*.export`/`*.print`), background generation for large reports with Notification when ready |
| 3.6 | Notification Service | Email (SMTP settings from configuration), in-app notifications, templates; approval notifications |
| 3.7 | Document Service | Attachments for journals and vouchers (object storage, virus scan hook, size and type validation) |
| 3.8 | Dashboards | Management dashboard: cash/bank position, receivables/payables summary, period P&L trend |
| 3.9 | Frontend | Report viewer with filters, drill-down (TB → ledger → journal), export, dashboard |
| 3.10 | **Self-service password reset by email** (replaces the withdrawn "Keycloak redirect login" WP, D1 revised) | "Forgot password" on the React login page: Identity issues a single-use, short-lived reset token (hash stored), Notification Service sends the link, reset honours the password policy and revokes sessions; audited. Estimate: < 1 sprint |

**Exit criteria:** report totals reconcile with Engine balances (an automated reconciliation test); reports respect branch scope; a rebuilt projection matches the live projection.

### Phase 4 — Operational Modules (Sprints 17–24, ~16 weeks) — decisions accepted 2026-12-14 (see `Phase4_Implementation_Plan.md`) — **Closed 2026-12-27** (G3-C14b approved; checkpoint log `Phase4_Implementation_Plan.md` §19)

Detailed for the client's business (`docs/Customer/`): a **gold jewellery retailer that has custom pieces made by karigars**.
Board rates by metal and karat, tagged pieces with HUID, metal by weight and purity, wastage and making charges, GST
(CGST / SGST / IGST), custom orders with a locked or open gold rate, karigar job work with a fine-weight metal account, and
supplier payments in money or fine-gold weight. Work packages 4.1–4.13, checkpoints C1–C13 (+ optional C14 old-gold
exchange), exit criteria X1–X11: `Phase4_Implementation_Plan.md` §1.2, §13, §14; sprint plan `docs/sprints/Phase4_Overview.md`.

Order: **Customer/Supplier master (Party service) + tax configuration → Inventory → Purchasing (incl. job work) → Sales → reports**. Each module:
- is a new service built from the service template, with its own DB, permissions catalogue and approval rules in Workflow;
- publishes accounting events (`PurchaseInvoicePostedV1`, `SalesInvoicePostedV1`, `StockReceiptPostedV1`, …) and **never** writes GL;
- consumes `AccountingPostingCompletedV1` to store accounting references;
- adds Reporting projections for its operational reports.

The Phase 2B party sub-ledger is migrated so it links to the full Customer/Supplier masters through events. This is a planned migration step.

### Phase 5 — Advanced Enterprise Modules

Payroll, Manufacturing, Fixed Assets (depreciation events), advanced costing, multi-currency activation (revaluation), intercompany accounting, consolidated reporting, Payment Integration Service, advanced workflow designer.

### Indicative timeline

| Phase | Sprints | Cumulative (weeks) |
|---|---|---|
| 0 Foundation | 0–1 | ~4 |
| 1 Identity / UserAdmin / Audit | 2–5 | ~12 |
| 2A Accounting core | 6–9 | ~20 |
| 2B Vouchers / AR-AP / Events | 10–12 | ~26 |
| 3 Reporting | 13–16 | ~34 |
| 4 Operational modules (Party, Inventory, Purchasing, Sales) | 17–24 | ~50 |
| 5 Advanced modules | per module | — |

---

## 10. Testing Strategy

> **Current stage:** automated testing is not required (D12, `CLAUDE.md` §8). The strategy below applies when testing is introduced in a later stage.

| Level | Scope | Tooling |
|---|---|---|
| Unit | Domain invariants (journal balance, status transitions, mapping resolution priority, SoD rule), application handlers, validators | MSTest, FluentAssertions, NSubstitute |
| Architecture | Layer dependencies, no `DbContext` in Api, no cross-service project references | NetArchTest |
| Integration | API + DB + messaging per service: outbox/inbox, duplicate delivery, retry → DLQ, migrations from an empty DB, seed idempotency, query filters for data scope | MSTest + `WebApplicationFactory` + Testcontainers |
| Contract | Event and gRPC contract compatibility between publisher and consumer | Shared contract tests / snapshot of schemas |
| End-to-end | Critical flows: login → create journal → approve → post → trial balance; automatic posting via test event | Playwright (UI) + API tests |
| Accounting correctness | Property-based tests: any sequence of postings and reversals keeps TB balanced and balances equal to the sum of GL entries | FsCheck (or equivalent) |
| Security | Permission matrix tests per endpoint (403 for every missing permission), OWASP ZAP baseline scan, dependency scanning | CI |
| Frontend | Component and hook tests, ≥ 80% coverage | Vitest + React Testing Library |

**Quality gates (current stage):** build has zero errors and warnings; lint is clean; no critical or high vulnerabilities. Test and coverage gates are added when testing is introduced.

---

## 11. Deployment and Operations

- **Images:** one per service and gateway, plus the frontend (static build served by nginx-unprivileged). Tagged with semantic version + commit SHA.
- **Configuration:** `appsettings.json` defaults, overridden by environment variables. Secrets (DB passwords, the JWT signing private key, SMTP, admin bootstrap password) come from Kubernetes/OpenShift Secrets or a vault. Nothing is committed.
- **Environments:** Dev (docker-compose), Test, UAT and Prod (Kubernetes/OpenShift), each with its own databases, broker vhost and Redis.
- **Migrations:** applied automatically at startup (architecture skill) under an advisory lock. Migrations must be **backward-compatible** (expand/contract) so rolling deployments work.
- **Scaling:** stateless services scale horizontally. Wolverine durable agents coordinate through PostgreSQL. Reporting consumers scale per queue.
- **Monitoring:** OTel Collector feeds tracing (Jaeger/Tempo), metrics (Prometheus/Grafana) and logs (Loki/Seq/ELK). Alerts cover DLQ depth, posting exception count, outbox backlog, error rate, p95 latency and failed logins.
- **Backups:** PostgreSQL PITR per service DB. Audit and Engine DBs have the strictest retention.
- **Per-service pipeline:** build → test → scan → image → deploy to Test → (approval) → UAT → Prod.

---

## 12. Key Risks and Mitigations

| Risk | Impact | Mitigation |
|---|---|---|
| Duplicate or lost financial postings | Wrong books | Outbox + inbox + `SourceEventId` unique constraint; reconciliation job; posting exception queue |
| Race between period close and posting | Postings into closed period | Periods owned by Accounting Configuration (D3): two-step close (SoftClosed blocks new postings, then the Engine confirms nothing is pending before Closed); the Engine checks period status immediately before commit |
| Stale permission cache | Unauthorised access after revocation | Event-driven invalidation + short TTL (e.g. 5 min) + token lifetime ≤ 15 min |
| Accounting Configuration unavailable (D4: gRPC only) | Postings cannot be validated, so posting pauses | Run at least 2 replicas; gRPC deadlines and retries; automatic postings wait in the queue and retry (no loss); manual posting shows a clear error. Revisit a local replica if availability is not sufficient |
| Reporting drift from ledger | Incorrect statements | Automated TB-vs-Engine reconciliation; projection rebuild |
| Too many microservices for the team size | Delivery slows | Service template, shared BuildingBlocks, phase-gated introduction of services (Notification/Document only in Phase 3) |
| NEXORA owns password storage (D1 revised) | Credential leak if hashes or keys are exposed | `PasswordHasher` PBKDF2-HMAC-SHA512 with rehash on login; refresh tokens stored as hashes only; private signing key only in Identity, from the secret store; rate limiting, lockout, anti-enumeration; no secrets in logs, events or audit |
| Signing key compromised or lost | Forged or unverifiable tokens | `kid`-based rotation procedure; emergency rotation removes the old public key at once (users recover through refresh); keys backed up in the secret store |
| Access token valid after logout/deactivation | Up to 15 min of residual access | Short lifetime; inactive users get no permissions immediately; refresh tokens revoked |
| No MFA/SSO (external IdP excluded) | Weaker authentication for high-privilege users | Strong password policy and lockout now; MFA would need a new decision (would be added inside the Identity Service) |
| Refresh cookie abused (CSRF) | Unwanted token refresh | `SameSite=Strict`, path-scoped cookie, `Origin` check + required custom header, refresh reuse detection |
| Unfilled templates (sprints, Baseline, deployment) | Generated code based on guesses | Phase 0 WP 0.9; sprint files written before each WP (Section 14) |
| Gapless numbering contention | Posting throughput | Number assigned only at post time, short lock scope per org/type/year |

---

## 13. Definition of Done (every work package)

- [ ] Sprint file in `docs/sprints/` approved (entities, workflows, rules, table design)
- [ ] Clean Architecture layers respected (architecture tests pass)
- [ ] Validation on all commands and queries; standard response envelope; global error handling
- [ ] Permissions declared, registered and enforced server-side; data scopes applied
- [ ] Audit events emitted for create, modify, approve, post and configuration changes
- [ ] Integration events through the outbox; idempotent consumers; retry + DLQ configured
- [ ] EF migration + idempotent seed data, applied automatically at startup
- [ ] OpenAPI documented with sample request/response; health checks; OTel instrumentation
- [ ] Build has zero errors and warnings (automated tests are not required at this stage, D12)
- [ ] No hardcoded configuration or secrets
- [ ] Dockerfile builds and the service runs in docker-compose
- [ ] Documentation updated (`docs/implementation/` technical design, API contracts)

---

## 14. Sprint Specification Files to Create

Create these from `docs/sprints/Feature_Name.md` (PascalCase names) before each work package starts:

| Phase | Sprint file |
|---|---|
| 0 | `PlatformFoundation.md` |
| 1 | `Phase1_Overview.md` (sprint order, conventions, open questions), `IdentityAndAuthentication.md` (forms login + JWT bearer, Identity Service; revised 2026-11-17), `OrganizationManagement.md`, `UserManagement.md`, `RolePermissionManagement.md`, `DataAccessScopes.md`, `AuditTrail.md`, `ConfigurationSettings.md` (WP 1.8) — drafted 2026-11-17, awaiting approval |
| 2A | `ChartOfAccounts.md`, `FinancialPeriods.md`, `JournalManagement.md`, `ApprovalWorkflow.md`, `PostingEngine.md` |
| 2B | `VoucherManagement.md`, `CashAndBank.md`, `ReceivablesPayables.md`, `OpeningBalances.md`, `AccountingEventMapping.md`, `YearEndClosing.md` |
| 3 | `Phase3_Overview.md` (sprint order, conventions, decisions P3-Q1..Q21; plan `Phase3_Implementation_Plan.md` – drafted 2026-11-26, awaiting review), `ReportingProjections.md` (added 2026-11-26), `FinancialReports.md`, `RegistersAndSubledgerReports.md`, `ReportExport.md`, `Notifications.md`, `DocumentManagement.md`, `ManagementDashboard.md`, `PasswordSelfServiceReset.md` |
| 4 | `Phase4_Overview.md` (sprint order, conventions, decisions P4-Q1..Q26; plan `Phase4_Implementation_Plan.md` – accepted 2026-12-14), `PartyMaster.md`, `TaxConfiguration.md` (Sprint 17, written 2026-12-14, awaiting review), then sprint by sprint: `InventoryMasters.md`, `BoardRates.md`, `StockManagement.md`, `SupplierBills.md`, `SupplierPayments.md`, `KarigarJobWork.md`, `SalesOrders.md`, `SalesInvoices.md`, `SalesReturnsAndReceipts.md`, `OperationalAccountingEvents.md`, `OperationalReports.md`, (optional) `OldGoldExchange.md` |

---

## 15. Immediate Next Steps

1. Decisions D1–D12 are recorded in the Decisions column (Section 1) and applied throughout this plan.
2. Fill in `deployment/SKILL.md` and `frontend/Baseline.md`; add the client logo to `docs/reference/` or approve a generated one.
3. Write `PlatformFoundation.md` and the Phase 1 sprint files.
4. Start Phase 0 (repository skeleton, BuildingBlocks, service template, CI, local infrastructure).

---

© 2026 NEXORA. All rights reserved.
