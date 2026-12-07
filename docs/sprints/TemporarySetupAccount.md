# Temporary Setup Account (first-time Super Admin)

| Item | Value |
|---|---|
| Type | Feature (installation bootstrap) |
| Status | **C1–C4 implemented 2026-12-05 – awaiting the user's final review** (analysis approved 2026-12-05 with decisions D1–D6; C1–C3 approved 2026-12-05) |
| Analysis | `docs/implementation/TemporarySuperAdmin_Analysis.md` (findings, design A–F, risks R1–R9, regression RG-01..RG-14, new-feature SU-01..SU-10, decisions D1–D6) |
| Services | User Administration (account, marker, setup API, retirement); Identity (setup session, removal); Notification (contact removal); Gateway (setup route); App (`/setup`); BuildingBlocks.Security (opt-in setup-session scheme) |
| Author | admin@nexroa.com |
| Copyright | © 2026 NEXORA |

---

## 1. Behaviour

1. **Create** (User Administration start-up). When no organisation unit and no user exist, no marker `setup_state` row
   exists and `Bootstrap:AdminUsername` is empty (D2), the account `Bootstrap:SetupAccountUsername` (default
   `setup-admin`) is created with `users.temporary_setup = true`, no organisation, **not** `system_defined`; marker
   row written; `UserCreatedV1 { IsTemporarySetup = true }`; audited (`admin.setup.account-created`).
2. **Provision** (Identity). The account gets the temporary password from the secret
   `Bootstrap:SetupAccountInitialPassword`; it must be changed at the first sign-in.
3. **Sign in.** While it has no organisation the account gets a **setup session**: session organisation
   `Guid.Empty`, access token without `org`, with `nexora_setup = "true"`; login audited with `setupSession = true`.
4. **Set up.** `/setup` (App) → `POST /api/v1/setup/organization` creates the root enterprise and its first company
   (with base currency, D5), assigns the account to the company with System Administrator. The user signs in again
   and works as System Administrator (creates the permanent administrator and other users).
5. **Retire** (User Administration start-up). When a permanent administrator is ready (D3: another active,
   provisioned user who has signed in once and holds active System Administrator in an active, assigned
   organisation), the account is **hard-deleted** (D1) in User Administration, Identity and Notification
   (`UserRemovedV1`), the marker is completed and the removal audited. The audit trail and Audit's user-directory name
   are kept. A completed marker prevents re-creation for good.

## 2. Security model

- **Every existing endpoint is unchanged.** The default bearer scheme still requires `sub`, `sid`, `org` and `jti`:
  a setup-session token is refused with **401** by every service API and every gateway route except the setup route.
- **Setup endpoints only:** an opt-in second scheme `NexoraSetupSession` (same signature, issuer, audience, lifetime,
  token-type and algorithm checks; required claims `sub`, `sid`, `jti`) is registered in User Administration and the
  gateway. Policy `nexora-setup-session` = that scheme + authenticated + claim `nexora_setup = "true"`. A normal token
  authenticates there but has no claim → **403**; anonymous → **401**.
- The setup handlers also check the caller **is** the setup account and that it still has no organisation
  (`setup.forbidden` 403, `setup.closed` 409).
- The App reads `nexora_setup` only to route the session to `/setup`; it loads no permissions, menu or settings for a
  setup session (they would be refused).

## 3. Deviations from the analysis

| Id | Analysis said | As built | Why |
|---|---|---|---|
| D-TSA-1 | Setup token is denied by all existing APIs with 403 (no `org` → permission check fails closed) | Refused earlier, at authentication: **401** (`RequiredClaims` in `SecurityServiceCollectionExtensions` requires `org`) | Found by SA-RG07 in the C1 run. The existing control is kept unchanged; RG-07 / SA-C2-04 expect 401 |
| D-TSA-2 | Setup endpoint accepts the token through a policy on the claim | Policy **plus** the opt-in scheme `NexoraSetupSession` (User Administration and gateway route `setup-by-path` only) | Without it the default scheme refuses the token before the policy runs. Additive; the default scheme and its required claims are untouched |
| D-TSA-3 | Gateway route in the Ocelot profiles | Added to `ocelot.Development.json` only | Docker work is deferred (standing instruction); `ocelot.Docker.json` needs the same route (with `NexoraSetupSession`) when Docker resumes |
| D-TSA-4 | — | Setup-account defaults moved into `appsettings.json` (`Bootstrap:SetupAccount*`) and `Bootstrap:SetupAccountInitialPassword` (empty) added to Identity `appsettings.json` | No hard-coded configuration (CLAUDE.md) |

## 4. Configuration

| Service | Key | Notes |
|---|---|---|
| User Administration | `Bootstrap:SetupAccountUsername / Email / FirstName / LastName` | Defaults `setup-admin`, `setup-admin@nexora.local`, `Setup`, `Administrator` |
| Identity | `Bootstrap:SetupAccountInitialPassword` | **Secret.** Locally generated once by `tools/local-dev/configure-secrets.ps1` and kept in `credentials.json` as `IdentitySetupAccountPassword`; production: secret store. Without it the account is provisioned without a password (logged as an error) |
| Gateway | route `setup-by-path` `/api/v1/setup/{everything}` → User Administration, `AuthenticationProviderKeys: [ "NexoraSetupSession" ]` | Development profile |

Deploy order for an existing installation: Security building block with every service → Identity (migration
`AddTemporarySetupAccount`) → Notification → User Administration (migration `AddTemporarySetupAccount`) → Gateway → App.
On an installation that already has data nothing is created (the account appears only on an empty installation).

## 5. Checkpoint log

Procedure per checkpoint: snapshot, full non-incremental build (0 warnings), complete runtime suite with outage tests,
results recorded here. User instruction 2026-12-05: C1 → C2 → C3 back to back, review after C3 (before C4).

### C1 – contracts and User Administration (2026-12-05)

- Snapshot `YOA-pre-TSA-C1-20261205-084601.zip`.
- Contracts `UserCreatedV1.IsTemporarySetup`, `UserRemovedV1`; claim `nexora_setup`; User Administration domain
  (`User.TemporarySetup`, `CreateTemporarySetupAccount`, `AssignFirstOrganization`, `SetupState`), handlers, startup
  create / retire, migration `AddTemporarySetupAccount`, `SetupController`; `RepublishPendingIdentities` keeps the flag.
- Tests: `Setup.Tests.ps1` SA-RG01, SA-RG07, SA-RG08; TokenForge case `setup-session`.
- Build 0 warnings / 0 errors.
- Complete suite with outage tests: **513 / 517**.
  - SA-RG07 failed → finding D-TSA-1/2 (fixed as described in §3; passes since).
  - RB-10, RB-11, RB-15 (Reporting rebuild timing; Reporting untouched): RB-10 / RB-11 passed in the next complete run,
    RB-15 passed on the ReportingRebuild rerun (16 / 16) – the known load-timing case (Phase 3 C7 record).
  - Environment before the run: local RabbitMQ / Garnet were stopped (started with the local-dev scripts),
    `App/node_modules` was missing (`npm ci`), and the runner must be started from PowerShell (Git Bash's curl 7.59
    sends `Expect: 100-continue`, which broke UR-03's status parsing).

### C2 – Identity, Notification, gateway (2026-12-05)

- Snapshot `YOA-pre-TSA-C2-20261205-101040.zip`.
- Identity: `IdentityUser.TemporarySetup` / `InSetup`, migration `AddTemporarySetupAccount`, setup password from
  `Bootstrap:SetupAccountInitialPassword`, setup-session branch in `CompleteSignInAsync`, token without `org` with
  `nexora_setup`, `UserRemovedHandler` (user deleted, credential / history / sessions / tokens / attempts cascade,
  audited `auth.user.removed`). Notification: `UserRemovedHandler` (contact deleted). Gateway route + scheme.
  BuildingBlocks.Security `AddNexoraSetupSessionAuthentication`. `configure-secrets.ps1` (setup-account password).
- Tests: SA-C2-01..05 (schema; gateway route; provisioning from a published `UserCreatedV1`; setup session end to end
  – forced change, claims, 401 elsewhere, status through the gateway; `UserRemovedV1` removal, idempotent).
- Build 0 warnings / 0 errors (full non-incremental solution build, TokenForge).
- Setup suite alone: 7 / 8 → test defect (`boolean || text` gives `true`, not `t`) fixed → 8 / 8.
- Complete suite with outage tests: **521 / 522** – RB-15 only (load timing, see C1; ReportingRebuild rerun 16 / 16).

### C3 – App `/setup` (2026-12-05)

- Snapshot `YOA-pre-TSA-C3-20261205-105524.zip`.
- `accessToken.ts` reads `nexora_setup` (a token without `org` is accepted only with `nexora_setup = "true"`);
  `RequireAuth` sends a setup session to `/setup`; permissions and display preferences are not loaded for it; new
  domain `domains/setup` (model, service, hook, guard `RequireSetupSession`, form, page) and public route `/setup`
  (outside the application shell and the menu route registry).
- Tests: SA-C3-01..04 (`SetupClaims.scenarios.mjs` drives the shipped `accessToken.ts` with the run's real admin and
  setup-session tokens and crafted ones).
- `npm run typecheck`, `npm run lint`, `npm run build` clean; `tests/frontend/Check-FrontendRules.ps1` 0 violations.
- Complete suite with outage tests: **526 / 526** (Setup 12 / 12: SA-RG01, SA-RG07, SA-RG08, SA-C2-01..05, SA-C3-01..04).

C1–C3 approved by the user 2026-12-05 ("kindly start C4").

### C4 – fresh installation tests and documentation (2026-12-05)

- Snapshot `YOA-pre-TSA-C4-20261205-154137.zip`.
- `Setup.Tests.ps1` SU-01..SU-10 (D4). A second Identity (7611) and User Administration (7621 / 7622) run against
  `nexora_identity_setuptest` / `nexora_useradmin_setuptest` and the RabbitMQ vhost `nexora_setuptest`. All three are
  emptied at the start of every run (the reset refuses any database not named `*_setuptest`); the main services and
  databases are not touched. Bootstrap administrator and sample hierarchy are switched off with a single-space value
  (an empty environment variable is removed on Windows). Audit is not part of the throw-away installation: SU-01 /
  SU-04 / SU-07 read the `AuditRecordedV1` messages from a capture queue in the vhost. Audit's user-directory name of
  the removed account is kept by design (no `UserRemovedV1` consumer in Audit, D1).
- `tools/local-dev/common.ps1`: the two throw-away databases are added to `$NexoraDatabases`; they are created by
  `setup-postgres.ps1` (needs the PostgreSQL administrator password, entered by the user).
- Product fix found by SU-04: the company base-currency rule had the error code `organization.currency_required` only
  on its length check, so a missing currency returned the generic `NotEmpty` code. One `Must` rule now covers both
  (`SetupCommands.cs`).
- Test fix found by SU-07: the startup initialiser runs after `/health/ready`, so a restart case could read the state
  before the initialiser had decided. `Start-SuUserAdmin` now waits for the initialiser's bootstrap log line (logged
  after the setup steps on every start) and fails if the initialiser logged a failure.
- Observed, not changed: at User Administration start the initial `UserCreatedV1` and the pending-identity republish
  can both reach Identity; the second one ends as a `ConflictException` dead letter. Existing behaviour, harmless (the
  identity is provisioned once).
- Build (`--no-incremental`): 0 warnings, 0 errors. Setup suite **22 / 22** (SA-RG01/07/08, SA-C2-01..05,
  SA-C3-01..04, SU-01..SU-10).
- Complete suite with outage tests: **535 / 536** – RB-15 only (Reporting load timing: "timed out after 240 s waiting
  for the five overdue companies reconciled afterwards", known since C1; not related to this feature). ReportingRebuild
  rerun on its own: 12 / 12.

## 6. Operator steps – first sign-in on a new installation

1. Leave `Bootstrap:AdminUsername` (User Administration) empty and set the secret
   `Bootstrap:SetupAccountInitialPassword` (Identity) before the first start.
2. Start the services. User Administration creates the account `setup-admin` (warning in its log: "Empty installation: temporary setup account setup-admin (…) created").
3. Open the web application and sign in as `setup-admin` with that password; choose a new password when asked.
4. The **First-time setup** page opens: enter the enterprise and the first company (code, name, base currency);
   choose **Create organisation**, then **Sign in again**.
5. As System Administrator, create the permanent administrator, give them **System Administrator** in the company,
   and let them sign in once.
6. Restart User Administration: `setup-admin` is removed for good (audited). Remove the
   `Bootstrap:SetupAccountInitialPassword` secret afterwards.

## 7. Open

- Docker: `ocelot.Docker.json` route and secret wiring (deferred, D-TSA-3).
- IIS hosting guide: done 2026-12-05 in the repository copy `docs/deployment/IIS_Hosting_Guide.md` (Step 9
  *First-time setup*, Script 6 switched to the setup account, Script 8 removes the setup password). The Claude Doc
  version is not reachable from the implementing session; the user copies the repository version into it.
