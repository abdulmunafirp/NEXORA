# Phase 1 – Sprint 3 Execution Plan

| Item | Value |
|---|---|
| Sprint | 3 (Phase 1, `docs/sprints/Phase1_Overview.md` §2) |
| Goal | **Users end to end:** an administrator creates a user, assigns organisations, sets a temporary password; the user signs in through the React login form, changes the password and works in the application. Deactivation, unlock and session revocation work from the UI |
| Status | **Approved 2026-11-17** – all proposed defaults S3-Q1..Q4 accepted. C1 done (81/81). C2 done (88/88). C3 done (89/89). C4 done (89/89). C5 done (89/89, browser checklist B1–B15 passed). **Sprint 3 complete 2026-11-18**, awaiting final review |
| Sprint files | `UserManagement.md` (all except roles/data-scope tabs), `IdentityAndAuthentication.md` §1.9 (admin endpoints), §1.10 (login-history queries), §1.12 (organisation switch API), §1.13 (frontend login, change password, session handling), `OrganizationManagement.md` §1.4 (UI) – all approved 2026-11-17 |
| Builds on | Sprint 2 (`Phase1_Sprint2_Plan.md`, complete 2026-11-17, 71/71) |
| Execution rules | `next_step.md` v4: zip snapshot before each checkpoint; after each checkpoint full rebuild + complete runtime suite (`-IncludeOutageTests`) + report; wait for review before the next checkpoint; no skipped tests, no weakened security, no workarounds. Docker work stays deferred (user, 2026-11-17) |
| Date | 2026-11-17 |

---

## 1. Scope

### In Sprint 3
| Area | Delivered | Sprint file sections |
|---|---|---|
| User API (User Administration) | `POST/GET /api/v1/users`, `GET/PUT /api/v1/users/{id}`, `GET/PUT /api/v1/users/{id}/organizations`, `POST /api/v1/users/{id}/deactivate` and `/reactivate`; search (username/name/email), status and organisation filters, paging; row-version concurrency; events `UserCreatedV1`, `UserUpdatedV1`, `UserDeactivatedV1`, `UserReactivatedV1` and audit records in the same transaction | UserManagement §1.1–§1.3, §1.6 |
| Own profile API | `GET /api/v1/me` (profile, assigned organisations with names, active organisation from the token) and `PUT /api/v1/me` (names and phone only) | UserManagement §1.1 step 5 |
| Identity admin API | `POST /api/v1/identity/users/{id}/temporary-password` (generated or typed, returned **once**), `/unlock`, `/sessions/revoke`, `GET …/status`; `409 USER_NOT_PROVISIONED`; audit `auth.password.reset`, `auth.account.unlocked`, `auth.sessions.revoked` | IdentityAndAuthentication §1.9 · UserManagement §1.4 |
| Login history API | `GET /api/v1/identity/login-history` (`admin.login-history.view`, filters, paged) and `GET /api/v1/me/login-history` (own, last 90 days) | IdentityAndAuthentication §1.10 |
| Organisation switch API | `POST /api/auth/switch-organization` (bearer + cookie + CSRF): new token with the new `org`, rotated refresh token, audit `auth.organization.switched`; 403 when not assigned | IdentityAndAuthentication §1.12 |
| Gateway | Routes `/api/v1/users*`, `/api/v1/me`, `/api/v1/me/login-history` (to Identity, higher priority) | Phase1_Overview §4.2 |
| Frontend – authentication | `domains/authentication`: `AuthService` interface + `JwtFormAuthService` (access token in memory only, silent refresh on page load, proactive refresh 60 s before `exp` serialised across tabs with `navigator.locks`, one refresh + one retry after a 401, never after a 403); pages `/login` and `/change-password` (forced flow); route guards; access-denied page; header user menu with *Change password* (voluntary) and *Logout* | IdentityAndAuthentication §1.13 |
| Frontend – administration | **Administration → Users**: searchable table (username, name, email, status, identity status, last login), create/edit drawer, organisation assignment tab, actions *Deactivate / Reactivate*, *Set temporary password* (copy-once dialog), *Unlock*, *Revoke sessions*. **Administration → Organisations**: tree + detail form, create child, deactivate/reactivate, unit-type tab | UserManagement §1.6 · OrganizationManagement §1.4 |
| Runtime tests | New `Users.Tests.ps1`; Identity suite extended (admin endpoints, login history, organisation switch, full new-user flow); static frontend rule check | each sprint file §2 |

### Not in Sprint 3 (unchanged plan, Phase1_Overview §2)
| Sprint | Items |
|---|---|
| Sprint 4 | Roles and permissions, permission evaluator (403 + audit, menus from effective permissions), roles tab on the user screen, **"last active System Administrator cannot be deactivated"** rule (needs roles), System Administrator role for the bootstrap admin, 403 for still-valid tokens of deactivated users |
| Sprint 5 | Data scopes (data-scope tab, data-scoped login history), Configuration, audit viewer, **profile page** (own details, own login history UI), **organisation switcher in the header** (the API arrives in Sprint 3), Docker items (deferred) |

Until Sprint 4 every protected endpoint keeps the **Development-only grant-all evaluator** (outside Development: deny-all, fail closed). The UI therefore shows every administration action in Development; hiding actions by permission comes with Sprint 4.

## 2. Existing code that will be modified

This is what needs your go-ahead.

| # | File(s) | Change |
|---|---|---|
| M1 | `UserAdmin.Domain/Users/User.cs` | Add `UpdateProfile`, `UpdateOwnProfile` (names, phone), `ReplaceOrganizations(ids, default)`, `Deactivate(reason, at)`, `Reactivate()` with the rules of UserManagement §1.1–§1.3; `Create` keeps its signature |
| M2 | `UserAdmin.Application/Users/Users.cs` | Split into `Users/UserCommands.cs`, `Users/UserQueries.cs`, `Users/UserDtos.cs`, `Users/UserPorts.cs` (no behaviour change for the existing bootstrap, provisioning and re-announce handlers); new commands/queries with FluentValidation |
| M3 | `UserAdmin.Infrastructure/Persistence/UserRepository.cs` | Search (paged, filters), username/email uniqueness ignoring the current user, assignment validation through `IOrganizationLookup` (active financial entities only) |
| M4 | `UserAdmin.Api` | New `UsersController`, `MeController`; `Program.cs` unchanged |
| M5 | `Identity.Application/Authentication/AuthenticationService*.cs` | `SwitchOrganizationAsync`; shared sign-in helper reused (no behaviour change for login/refresh/logout/change-password) |
| M6 | `Identity.Application` (new `Administration/`, `LoginHistory/`), `Identity.Api` (new `IdentityUsersController`, `LoginHistoryController`; `AuthController` gets `switch-organization`), `IIdentityStore` (+ queries for status and history) | New features; existing endpoints unchanged |
| M7 | Gateway `ocelot.Development.json`, `ocelot.Docker.json` | New routes (route files only; Docker itself is not checked) |
| M8 | Frontend `shared/api/httpClient.ts`, `app/App.tsx`, `app/router/AppRouter.tsx`, `app/router/routeConfig.tsx`, `shared/layout/AppHeader.tsx`, `shared/layout/SideNavigation.tsx`, `shared/errors/AppError.ts` | 401 → one refresh → one retry (the auth calls themselves use `credentials: 'include'`; every other call keeps `credentials: 'omit'`); auth bootstrap before routing; guarded routes and an `/access-denied` page; navigation groups (*Administration*); header user menu; `AppError` gains the auth error codes |
| M9 | `tests/runtime/RuntimeTestKit.ps1`, `Invoke-RuntimeTests.ps1`, `Identity.Tests.ps1` | New helpers (create user through the API, set temporary password, forced change), new `Users` suite, Identity cases ID-17 onwards |
| M10 | Docs: `Local_Development_Setup.md` (UI login), `Phase1_Sprint3_Plan.md` log, `context.md` | Close-out |

## 3. New code (no existing behaviour affected)
- `UserAdmin.Api/Controllers/UsersController.cs`, `MeController.cs`
- `Identity.Application/Administration/*`, `Identity.Application/LoginHistory/*`, `Identity.Api/Controllers/IdentityUsersController.cs`, `LoginHistoryController.cs`
- `App/src/domains/authentication/*` (models, `AuthService`, `JwtFormAuthService`, `authApi`, `AuthProvider`, `useAuth`, pages `LoginPage`, `ChangePasswordPage`, components `ChangePasswordDialog`, `RequireAuth`)
- `App/src/domains/users/*` (models, services, hooks, pages `UsersPage`, components `UserDrawer`, `UserOrganizationsTab`, `TemporaryPasswordDialog`, `DeactivateUserDialog`)
- `App/src/domains/organizations/*` (models, services, hooks, pages `OrganizationsPage`, components `OrganizationTree`, `OrganizationForm`, `UnitTypesTab`)
- `App/src/shared/pages/AccessDeniedPage.tsx`
- `tests/runtime/Users.Tests.ps1`, `tests/frontend/Check-FrontendRules.ps1`

## 4. Technical approach for the tricky parts
| Topic | Approach |
|---|---|
| Create → provisioned → first login | `POST /users` publishes `UserCreatedV1` (outbox) → Identity provisions (no password, Sprint 2 consumer) → `UserIdentityProvisionedV1` → `identity_status = Provisioned`. The admin then calls *Set temporary password*; the user gets `PASSWORD_CHANGE_REQUIRED` and changes it (Sprint 2 flow). The Sprint 2 re-announce of `Pending` users covers lost events |
| Temporary password | Identity generates 16 characters from `RandomNumberGenerator` guaranteed to satisfy the policy (upper, lower, digit, special, no username) or validates a typed one against the policy. Stored hash only, `must_change_password = true`, lockout cleared, all sessions revoked (`PasswordReset`). The response body carries the password once; it is never logged, audited or put into an event. The admin endpoint is excluded from request-body logging like `/api/auth/*` (bodies are not logged anywhere today; the runtime test checks the logs) |
| Self-deactivation | `409 user.self_deactivation` when the token `sub` equals the target id |
| Last System Administrator | Deferred to Sprint 4 (roles do not exist yet); recorded in the checkpoint log |
| Assignments | `PUT /users/{id}/organizations { organizationIds, defaultOrganizationId, rowVersion }` replaces the set; every id must be an active financial entity (`IOrganizationLookup`, same module boundary as C3); exactly one default; publishes one `UserUpdatedV1` with the complete set and an audit record with previous/new sets |
| Concurrency | Every user update sends `rowVersion` (`xmin`); stale → 409 `concurrency_conflict` (existing `EfOutbox` mapping) |
| Organisation switch | Identity checks the organisation against its local `identity_users.organization_ids` (no remote call), sets `user_sessions.active_organization_id` for the **current session only** (Q4), rotates the refresh token with the same reuse protection as refresh, returns a new access token. Bearer `sid` and cookie session must match, otherwise 401 |
| Login history scope until Sprint 5 | `GET /api/v1/identity/login-history` returns attempts of users assigned to the caller's active organisation (`org` claim); how attempts with an unknown username (no user, no organisation) are shown is **open question S3-Q1** |
| Gateway routes for `/me` | `/api/v1/me/login-history` → Identity (Ocelot `Priority` higher than `/api/v1/me`), `/api/v1/me` → User Administration |
| SPA token handling | The access token lives in a module-level variable inside `JwtFormAuthService`; nothing is written to `localStorage`, `sessionStorage` or readable cookies. Refresh: `navigator.locks.request('nexora-refresh', …)`; inside the lock the service first checks whether another tab already refreshed (the new token is broadcast with `BroadcastChannel`, which carries the access token in memory only, never the refresh token) so two tabs never present the same refresh token |
| 401 / 403 in the SPA | `httpClient` calls the registered `onUnauthorized` hook once per request (refresh, then retry); a second 401 or a failed refresh → `onSessionExpired` → `/login?returnUrl=…` with "Your session has expired."; 403 → access-denied page, no retry |
| Cross-port cookie in local development | SPA `http://localhost:7001` and gateway `http://localhost:17000` are the same site (ports do not split sites), so the `SameSite=Strict` host-only cookie is sent on `credentials: 'include'` requests to `/api/auth/*`; the gateway CORS policy already allows credentials for `http://localhost:7001` (C4) |
| Frontend verification without a browser robot | `npm run lint`, `npm run build` (type check) and `tests/frontend/Check-FrontendRules.ps1`: fails on `localStorage`, `sessionStorage`, `document.cookie`, on `/api/auth` used outside `domains/authentication`, on `console.` outside `shared/logging`, on functions over 30 lines (frontend Baseline). Browser behaviour (cookie attributes in DevTools, no token in storage, multi-tab refresh, redirect on expiry) is a **manual checklist** you run once at C5 — see **S3-Q2** |

## 5. Execution order and checkpoints
Each checkpoint ends with a full rebuild (0 warnings), the complete runtime suite with outage tests and a report; the next checkpoint starts after your review.

| CP | Tasks | Verification |
|---|---|---|
| **C1 User API** | M1–M4, M7 (users and `/me` routes), `Users.Tests.ps1` | US-xx: create → Identity provisioned within one round trip; duplicate username/email in any case → 409; username immutable; invalid/inactive/non-financial assignment → 400; stale row version → 409; deactivate → Identity sessions revoked, login refused; self-deactivation → 409; reactivate restores login; `/me` read/update; every action audited with previous/new values and no password |
| **C2 Identity admin + switch** | M5, M6, M7 (`/me/login-history`), Identity cases ID-17+ | Temporary password: returned once, works only for the forced change, sessions revoked, lockout cleared, audited without the value, not in any log; unlock; revoke sessions; status; `USER_NOT_PROVISIONED` 409; login-history filters, paging, 90-day own history; switch organisation: new `org`, other sessions unaffected, not-assigned → 403, CSRF → 403; **end-to-end new-user flow** (create → temporary password → forced change → API call with the new token) |
| **C3 Frontend authentication** | M8 (auth parts), authentication domain, login / change-password / access-denied pages, header user menu | `npm run lint`, `npm run build`, `Check-FrontendRules.ps1`; backend suite unchanged |
| **C4 Frontend administration** | Users and Organisations screens, navigation group | Same checks as C3 |
| **C5 Close-out** | M10 docs, `context.md`; **user step:** the manual browser checklist (S3-Q2) | Full suite; checklist results recorded |

## 5a. Checkpoint log
| CP | Date | Result | Notes |
|---|---|---|---|
| C5 | 2026-11-18 | Build 0 warnings / 0 errors (full rebuild); `npm run lint`, `npm run build` clean; `Check-FrontendRules.ps1` 0 violations (75 files); runtime suite 89/89 incl. outage tests (first run). **Browser checklist B1–B15: all passed (run by the user, 2026-11-18)** | Snapshot `YOA-S3-pre-C5-*.zip`. Docs: new `Phase1_Sprint3_Browser_Checklist.md` (15 steps with expected results); `Local_Development_Setup.md` (browser sign-in, admin screens, Users suite, frontend checks, troubleshooting); `context.md`. No code changes |
| C4 | 2026-11-18 | Build 0 warnings / 0 errors (full rebuild); `npm run lint` and `npm run build` clean; `Check-FrontendRules.ps1` 0 violations (75 files); runtime suite 89/89 incl. outage tests on the second run. First run 88/89: F11 (400 answered in 2.3 s) — environmental: one rejection, logged on time by the exception handler, the 3 s passed after it (no retry), other 400s 8–61 ms, run started right after the full rebuild; no backend code changed in C4; test and threshold left unchanged | Snapshot `YOA-S3-pre-C4-*.zip`. Frontend only. **Administration → Users** (`domains/users`): search/status filter/paging table, drawer: create (username fixed), Details, Organisations (active financial entities, one default), Security (login status, temporary password shown once in a dialog with copy, unlock, revoke sessions, deactivate with reason, reactivate). **Administration → Organisations** (`domains/organizations`): tree + detail form, add child unit (only allowed types), deactivate/reactivate, base currency for financial entities; unit-types tab (create/edit, parents, financial flag, order, status). Shared: `PageHeader`, `LoadError` (403 → access denied), `useAsyncData`, `useAction`, `errorDetails` (`describeError`, field errors, `saveErrorHandler` reloading after a concurrency conflict). Navigation: route groups, *Administration* sub-menu. Deviations: (1) the UI offers a generated temporary password only (the API also accepts a typed one); (2) assignable organisations are read from the organisation search (active, first 100, filtered to financial entities) — enough for Phase 1; (3) every administration action is visible in Development (grant-all evaluator) until Sprint 4 hides actions by permission |
| C3 | 2026-11-17 | Build 0 warnings / 0 errors (full rebuild); runtime suite 89/89 incl. outage tests (new ID-24 CORS check); `npm run lint` and `npm run build` clean; `Check-FrontendRules.ps1` 0 violations (negative control: a planted file with `localStorage`, `fetch` and `/api/auth` was caught 3/3) | Snapshot `YOA-S3-pre-C3-*.zip`. Frontend: `shared/api/httpClient.ts` (auth hooks instead of the token provider; credentials only on request; 401 → one refresh → one retry; 403 never retried; `requestNoContent`), `AppError.errorCodeOf`; new `domains/authentication` (models, `authApi` – only module calling `/api/auth/*`, `AuthService` + `JwtFormAuthService` with in-memory token, silent restore, proactive refresh 60 s ahead, in-tab de-duplication, Web Locks across tabs; `AuthProvider`/`useAuth`; `LoginPage`, forced `ChangePasswordPage`, `ChangePasswordDialog`, `UserMenu`, `RequireAuth`, client policy check, safe return URL); `/access-denied` page; router split into public and protected routes; header user menu. New `tests/frontend/Check-FrontendRules.ps1`. Deviations: (1) no access-token broadcast between tabs – all tabs share the one HttpOnly cookie, so the Web Lock alone prevents two tabs presenting the same refresh token; `BroadcastChannel` only carries the logout notice (no token); (2) the forced-change username travels in router state (not URL or storage); (3) ID-24 added: gateway CORS gives exactly one `Access-Control-Allow-Origin` with credentials to the SPA origin, none to foreign origins. Browser behaviour itself is verified by the manual checklist at C5 (S3-Q2) |
| C2 | 2026-11-17 | Build 0 warnings / 0 errors (full rebuild); runtime suite 88/88 incl. outage tests (Identity suite now ID-01..ID-23) | Snapshot `YOA-S3-pre-C2-*.zip`. Identity: `IdentityAdministrationService` (temporary password generated 16 chars or typed + policy, returned once with `Cache-Control: no-store`, lockout cleared, sessions revoked `PasswordReset`; unlock; revoke sessions `AdminRevoked`; status), `LoginHistoryQueries` + `LoginHistoryReader` (admin search scoped to the active organisation, unknown usernames only with a username filter – S3-Q1; own history 90 days), `POST /api/auth/switch-organization` (bearer + cookie of the same session + CSRF; per session; rotation; `ORGANIZATION_NOT_ASSIGNED` 403). Gateway route `me-login-history`. Domain: `UserCredential.Unlock`. Deviations: (1) admin endpoints are called directly (not through Wolverine), like the auth endpoints, so a typed or generated password is never in a message; (2) if a switch loses a race on the refresh token, the reuse is recorded in a fresh DI scope so the switch audit queued in the failed transaction is never sent; (3) `GET …/status` of an unknown user answers 200 `provisioned=false` (actions answer 409 `USER_NOT_PROVISIONED`); (4) login-history range defaults to the last 30 days, max 366 days. New tests ID-17..ID-23 (incl. the end-to-end new-user flow) run before ID-16, which must stay last (it uses up the gateway login allowance) |
| C1 | 2026-11-17 | Build 0 warnings / 0 errors (full rebuild); runtime suite 81/81 incl. outage tests (new Users suite US-01..US-10) | Snapshot `YOA-S3-pre-C1-*.zip`. User API (`/api/v1/users`: search, get, create, edit, organisations get/replace, deactivate, reactivate) and own profile (`/api/v1/me` GET/PUT) in User Administration; gateway routes `users`, `users-by-path`, `me` (route files normalised to LF). `Users.cs` split into `UserPorts`, `UserDtos`, `UserCommands`, `UserQueries`, `UserProvisioning` (bootstrap/provisioning handlers unchanged). Deviations: (1) every user update checks the row version up front, so a stale request is 409 even when it changes nothing (otherwise no save → no check); the database check still catches races; (2) when only assignments change, the user row is touched so its row version is checked and bumped; (3) a login changes the user's row version (last-login projection), so clients must re-read before the next update; (4) audit action names `admin.user.created/updated/organizations-changed/deactivated/reactivated/profile-updated`; (5) "last System Administrator" rule deferred to Sprint 4 (S3-Q4). Test users log in with a SQL-set V3 hash until the temporary-password endpoint (C2) |

## 6. Decisions (proposed defaults **accepted 2026-11-17**)
| # | Question | Proposed default |
|---|---|---|
| S3-Q1 | Login history before data scopes (Sprint 5): which rows does `GET /api/v1/identity/login-history` return? | Attempts of users assigned to the caller's **active organisation**; attempts with an **unknown username** (no user, so no organisation) are included only when the caller filters by `username` explicitly. Sprint 5 replaces the organisation filter with data scopes |
| S3-Q2 | How is the browser behaviour verified (no browser automation installed)? | **Manual checklist** run by you once at C5 (about 10 steps: login, refresh page stays signed in, DevTools shows the cookie attributes and nothing in storage, second tab, logout, forced change, access denied). Adding Playwright would add a new tool chain and test infrastructure, so it is not proposed now |
| S3-Q3 | The organisation switcher UI and the profile page belong to Sprint 5 in the overview, but the switch API and `/me` are needed now. Keep the UI in Sprint 5? | **Yes**: Sprint 3 delivers the APIs (tested by the runtime suite); the header switcher and `/profile` page follow in Sprint 5. Voluntary change password is reachable from the header user menu in Sprint 3 |
| S3-Q4 | The rule "the last active System Administrator cannot be deactivated" needs roles (Sprint 4). | **Defer to Sprint 4**; Sprint 3 enforces self-deactivation only |

## 7. Prerequisites and risks
| Item | Note |
|---|---|
| No user step before C5 | Databases, keys and secrets from Sprint 2 are reused; no new database or secret is needed |
| Isolation | No new port or process; Lighthouse Nexus untouched (checked at every checkpoint) |
| Frontend without browser automation | Covered by lint/build, the static rule check and the manual checklist (S3-Q2) |
| Permission behaviour | Until Sprint 4 every authenticated user has every permission in Development; the runtime tests therefore cannot test 403 for missing permissions yet (Sprint 4) |
| Size | ~40 new frontend files; the C3/C4 split keeps each report reviewable |

---

© 2026 NEXORA
