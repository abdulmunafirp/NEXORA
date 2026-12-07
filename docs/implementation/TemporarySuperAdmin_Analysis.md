# Temporary Super Admin (first-time setup account): analysis report

> Status: **analysis only, awaiting approval.** No code has been changed.
> Author: admin@nexroa.com · © 2026 NEXORA · Prepared 2026-12-05

## 1. Summary

On a brand-new production database NEXORA has no organisation, and every sign-in and permission check depends on
one. The existing bootstrap administrator (UserManagement.md §1.5) therefore cannot be created outside Development.

Proposal: a **temporary setup account** that

1. is created once, at first start, only when the database has **no organisation and no user**;
2. can sign in **without an organisation**, but then reaches **only** a new, narrow Setup API (create the first
   organisation);
3. once that organisation exists, is assigned to it with the System Administrator role, so it uses the **existing**
   Users, Roles, Organisations and Settings screens unchanged to create the permanent Super Admin and other users;
4. is **removed automatically at the next start** after a permanent System Administrator exists and has signed in;
5. is **never recreated** (a persisted "setup completed" marker).

Every other user, sign-in, token, permission, API and screen keeps its current behaviour: the new paths are only
reachable by the setup account and only while setup is open.

## 2. What the code does today (findings)

| Area | Current behaviour | Where |
|---|---|---|
| Bootstrap admin | Created once at User Administration start from `Bootstrap:AdminUsername/AdminEmail/AdminOrganizationCode`; the organisation must already exist and be an active financial entity, else startup logs an error and skips | `UserAdmin.Application/Users/UserProvisioning.cs`, `UserAdmin.Infrastructure/Startup/UserAdminStartupInitializer.cs` |
| Sample organisations | Seeded **only in Development** (NEXORA-GROUP … NEXORA-TRADING), before the bootstrap admin | `UserAdminStartupInitializer.cs` line 89 |
| Organisation types | Seeded everywhere: ENTERPRISE (root, not financial) → LEGAL_ENTITY → COMPANY (financial entity) → … ; currencies seeded | `OrganizationReferenceDataSeeder.cs` |
| Users and organisations | Domain rule: an active user needs ≥ 1 organisation and a default | `UserAdmin.Domain/Users/User.cs` `Create` |
| Sign-in | Identity issues a session only for a user with an assigned organisation; otherwise `NoOrganization` failure. The session's organisation becomes the token claim `org` | `Identity.Application/Authentication/AuthenticationService.cs` `CompleteSignInAsync`, `JwtAccessTokenIssuer.cs` |
| Initial password | Identity sets it from `Bootstrap:AdminInitialPassword` when `UserCreatedV1.IsBootstrap` is true; must be changed at first sign-in | `Identity.Application/Provisioning/ProvisioningHandlers.cs` |
| Permissions | Every service evaluates permissions per (user, `org` claim); no `org` claim → **denied** (fail closed). Effective permissions come from roles held in that organisation | `BuildingBlocks.Security/Authorization/PermissionEvaluation.cs`, `UserAdmin.Application/Authorization/EffectivePermissions.cs` |
| Data scopes | Also keyed on the `org` claim | `BuildingBlocks.Security/Authorization/DataScopeEvaluation.cs` |
| System Administrator safety net | At start, if nobody holds System Administrator, the bootstrap (`system_defined`) user gets it | `UserRoleCommands.cs` `EnsureSystemAdministratorHolder` |
| Create organisation | `POST /api/v1/organizations`, permission `admin.organization.create` (needs an `org` claim); one active root only | `OrganizationsController.cs`, `OrganizationUnitCommands.cs` |
| User copies in other services | Identity (credentials, sessions), Audit (`user_directory`, for names in the audit log), Notification (contacts). There is **no "user removed" event** today | `ProvisioningHandlers.cs`, `Audit.Application/Users/UserDirectory.cs`, `Notification.Application/Contacts.cs` |
| Audit trail | Append-only, hash-chained; UPDATE/DELETE blocked by triggers | Phase1_Audit_Service.md |
| Tests | Runtime suites assume exactly **one** `system_defined` user = the bootstrap `admin` (OR-01, ID-01, AZ-01, DM-02, …) | `tests/runtime/*.Tests.ps1` |

**Consequence:** "an account that can log in without an organisation" cannot use any existing API (they are all
permission-checked per organisation). It needs either a separate, narrow setup path, or a change to the permission
system used by every service. This report recommends the narrow path (§3); the alternative is in §8.

## 3. Proposed design

### 3.1 Lifecycle

| Phase | Trigger | Result |
|---|---|---|
| A. Create | User Administration start: **no organisation unit and no user exist** and no setup marker | Setup account `setup-admin` created (new flag `temporary_setup`, **not** `system_defined`), no organisation. Identity provisions it with an initial password from a new secret `Bootstrap:SetupAccountInitialPassword`; password change forced at first sign-in |
| B. Sign in | Setup account signs in while it has no organisation | Identity issues a **setup session**: token without `org`, with claim `nexora_setup = true`. All existing APIs deny it (no `org`) |
| C. First organisation | `POST /api/v1/setup/organization` (setup claim required, only while no organisation exists) | Creates the ENTERPRISE root and its first COMPANY (financial entity) through the existing organisation rules; assigns the setup account to the company as default; grants System Administrator there; audited |
| D. Normal setup | Setup account signs in again | Normal session with `org` → uses the existing screens to complete organisation details, create the permanent Super Admin (System Administrator role) and other users |
| E. Retire | User Administration start, all true: setup account exists · ≥ 1 active financial entity · another active user holds System Administrator in an active organisation · that user's identity is provisioned **and has signed in at least once** | Setup account deleted from User Administration and Identity (new event `UserRemovedV1`); setup marker written; audited |
| F. Never again | Any later start | Marker present → phase A never runs again |

The "has signed in at least once" check prevents lock-out when the permanent admin never received or changed their
password.

### 3.2 Why existing behaviour is protected

- Phase A runs **after** the Development sample hierarchy is seeded and only when **no organisation and no user** exist.
  Development, the runtime suite and every existing database already have both, so the new code never runs there.
- The setup account is **not** `system_defined`: `BootstrapUserExistsAsync`, `GetBootstrapUserAsync`,
  `EnsureSystemAdministratorHolder` and the tests that count `system_defined` users are untouched.
- The setup token carries no `org` claim, so the existing permission and data-scope evaluators deny it everywhere
  (fail closed). Only the new Setup API accepts it.
- The setup branch in Identity is taken only for a user flagged `temporary_setup` **and** with no organisation;
  the normal sign-in path is unchanged for everyone else.
- New contract fields and events are **additive** (`UserCreatedV1.IsTemporarySetup` defaults to `false`;
  `UserRemovedV1` is new), so older consumers keep working.
- After phase C the setup account is a normal System Administrator: no special permission code is added to the
  existing screens or APIs.

## 4. Affected files and services

| Service / area | Change | Kind |
|---|---|---|
| Contracts | `UserCreatedV1` + `IsTemporarySetup` (default false); new `UserRemovedV1(TargetUserId)` | additive |
| User Administration · Domain | `User.CreateTemporarySetupAccount(...)` (only factory allowed without organisation); `TemporarySetup` flag | new method |
| User Administration · Infrastructure | Migration: `users.temporary_setup boolean not null default false`; new table `setup_state` (marker: created / completed timestamps) | migration |
| User Administration · Startup | `UserAdminStartupInitializer`: phase A (after sample seeding, before bootstrap) and phase E (retire) | new steps |
| User Administration · Application | `CreateTemporarySetupAccount`, `CompleteSetupOrganization` (reuses `CreateOrganizationUnit` rules), `RetireTemporarySetupAccount` handlers with audit records `admin.setup.*` | new |
| User Administration · Api | `SetupController`: `GET /api/v1/setup/status`, `POST /api/v1/setup/organization`; policy `SetupAccount` (claim `nexora_setup` + setup still open) | new |
| Identity · Domain/Infrastructure | `IdentityUser.TemporarySetup`; migration `users.temporary_setup`; setup session uses `Guid.Empty` as organisation (no schema change to sessions) | migration |
| Identity · Application | Provisioning: setup password from `Bootstrap:SetupAccountInitialPassword`; `CompleteSignInAsync` setup branch; consumer for `UserRemovedV1` (delete user, credential, sessions, refresh tokens, reset tokens) | change + new |
| Identity · Security | `JwtAccessTokenIssuer`: omit `org` and add `nexora_setup` only for a setup session | change |
| Notification | Consumer for `UserRemovedV1` (remove contact) | new |
| Audit | No change: `user_directory` keeps the name so the audit log still shows who did the setup | none |
| Gateway | Route `/api/v1/setup/{everything}` → User Administration in `ocelot.Development.json`, `ocelot.Docker.json` (+ any Production profile) | config |
| Frontend (`App/`) | Login: setup session → new `/setup` page outside the normal shell (shell needs `/me/permissions`); setup form (enterprise + company: code, name, currency); then sign out and sign in again; route registry (`routes.json` both copies) | new page |
| Configuration | `Bootstrap:SetupAccountUsername` (default `setup-admin`), `Bootstrap:SetupAccountEmail`, `Bootstrap:SetupAccountInitialPassword` (secret); local-dev `configure-secrets.ps1`; IIS guide Script 6 | config |
| Docs | New `docs/sprints/TemporarySetupAccount.md`; UserManagement.md §1.5 note; IIS guide "known gap" replaced | docs |

## 5. Risks and mitigations

| # | Risk | Mitigation |
|---|---|---|
| R1 | A token without `org` opens an API by mistake | Evaluators already deny without `org`; Setup API checks the claim **and** "no organisation yet"; regression checks RG-07/08 |
| R2 | Setup account recreated later (e.g. all organisations deactivated) | Creation needs **no organisation unit at all** (active or not) and **no user**, plus the marker |
| R3 | Lock-out: setup account removed before the permanent admin can sign in | Retire only after the permanent admin has signed in at least once and holds System Administrator in an active organisation |
| R4 | Hard delete breaks references (`created_by` columns, audit records, user-name look-ups) | Audit records stay (cannot be deleted by design) and Audit keeps the name; other tables keep the id; name look-ups for an unknown id must show a neutral placeholder: verify all `UserNames` resolvers (open check) |
| R5 | Both the setup account and the configured `Bootstrap:*` admin appear | Phase A only when `Bootstrap:AdminUsername` is empty (decision D2) |
| R6 | Messages lost before Identity's queue exists (first deployment) | Reuse the existing re-announce of Pending identities (`RepublishPendingIdentities`) for the setup account |
| R7 | Leaked setup password | Forced change at first sign-in; account is temporary; secret never logged (as `AdminInitialPassword` today) |
| R8 | Data-scope write check refuses the setup request (no `org`) | Setup handler runs with `IgnoreDataScope("first-time setup")`, as seeders do |
| R9 | Fresh-install path cannot be tested on the dev databases (they already hold data) | Separate throw-away databases for the new suite (decision D4) |

## 6. Regression test scenarios

Existing behaviour (run the **complete** runtime suite with `-IncludeOutageTests`, as every checkpoint):

| ID | Scenario | Existing coverage |
|---|---|---|
| RG-01 | Development start seeds sample hierarchy + bootstrap `admin` exactly once; **no** setup account appears | OR-01 + new assertion |
| RG-02 | Bootstrap admin is the only `system_defined` user; API `systemDefined` unchanged | DM-02 |
| RG-03 | Bootstrap admin sign-in, RS256 token with `sub sid org name jti`, no `nexora_setup` claim | ID-01 + new assertion |
| RG-04 | Forced password change, lockout, refresh rotation and reuse revocation, logout | Identity, Phase1Exit EX-02..05 |
| RG-05 | Switch organisation, `/me/permissions`, menu per organisation | Users, Authorization suites |
| RG-06 | System Administrator safety net and "last System Administrator" protection | AZ-01, AZ-07, AZ-14 |
| RG-07 | Every service denies a token without `org` (403 + audit), incl. a forged `nexora_setup` token | Phase1Exit EX-06/08 + new TokenForge case |
| RG-08 | `/api/v1/setup/*` returns 403/409 on an initialised system for every normal user, even System Administrator | new |
| RG-09 | Create / edit / deactivate organisations; single root rule | Organization suite |
| RG-10 | Create users, roles, data scopes; password reset email | Users, DataScopes, PasswordReset suites |
| RG-11 | Audit log search and integrity check unaffected | Audit suite |
| RG-12 | Accounting, reporting, workflow, documents, notifications unchanged | their suites + Regression suite |
| RG-13 | Frontend checks: route registry both directions, lint, build | `Check-FrontendRules.ps1`, `npm run build` |
| RG-14 | Backend build: 0 errors, 0 warnings | full non-incremental build |

New feature (separate empty databases):

| ID | Scenario |
|---|---|
| SU-01 | Empty database → exactly one setup account, no organisation, audited; started twice → still one |
| SU-02 | Setup sign-in forces password change; then a setup token without `org` |
| SU-03 | Setup token → every existing API 403; `/api/v1/setup/status` reports "open" |
| SU-04 | Create first organisation → enterprise + company exist; setup account assigned, System Administrator; second call → 409 |
| SU-05 | Setup account signs in again → normal token with `org`; can create users, roles, organisations |
| SU-06 | Restart before a permanent admin has signed in → setup account kept |
| SU-07 | Permanent admin created, provisioned, signed in → restart → setup account gone from User Administration and Identity; sign-in with it fails generically; audit record present; audit log still shows its name |
| SU-08 | Further restarts → never recreated; marker present |
| SU-09 | `Bootstrap:AdminUsername` configured → no setup account (D2) |
| SU-10 | Setup password never in logs |

Per CLAUDE.md no unit tests are added; these are runtime tests only.

## 7. Decisions needed before implementation

| # | Question | Recommendation |
|---|---|---|
| D1 | Remove the setup account by **hard delete** (as the requirement says) or deactivate + anonymise? | Hard delete in User Administration, Identity, Notification; keep the audit trail and Audit's name entry (cannot be deleted, and they prove who did the setup) |
| D2 | Should the setup account replace the `Bootstrap:*` admin on production installs? | Create the setup account only when `Bootstrap:AdminUsername` is empty; keep the `Bootstrap:*` path unchanged (Development, tests) |
| D3 | What counts as "permanent Super Admin"? | An active, non-setup user holding the **System Administrator** role in an active organisation, who has signed in at least once |
| D4 | Testing the fresh-install path | New suite `Setup.Tests.ps1` against throw-away databases `nexora_*_setuptest`, with User Administration and Identity started on spare ports for that suite only |
| D5 | First organisation shape | Setup page asks for one ENTERPRISE (root) and one COMPANY (financial entity) with base currency; everything else via the normal Organisations screen |
| D6 | Checkpoints | C1 contracts + User Administration (create / retire, Setup API) · C2 Identity (setup session, removal) + Notification + gateway · C3 frontend `/setup` · C4 docs + `Setup.Tests.ps1` + complete suite |

## 8. Alternative considered (not recommended)

Let a no-organisation account pass the normal permission checks (special claim honoured by `CachedPermissionEvaluator`
and `DataScopeEvaluation` in every service). Rejected: it changes the shared authorisation code used by all twelve
services, every API would need review for "no organisation" handling, and the existing screens assume an active
organisation. Higher risk to existing behaviour for the same result.
