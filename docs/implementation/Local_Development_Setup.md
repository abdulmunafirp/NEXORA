# NEXORA — Local Development Setup (native services)

| Item | Value |
|---|---|
| Status | Active from 2026-11-17; updated for Phase 1 Sprint 2 (Identity, User Administration, Audit) |
| Decision | D7: **Docker is the production deployment**; local development runs on native Windows services, without Docker |
| Scripts | `tools/local-dev/` |
| Author | admin@nexroa.com |
| Copyright | © 2026 NEXORA |

---

## 1. Isolation rules

This machine also runs **Lighthouse Nexus**, which owns the installed `RabbitMQ` Windows service. NEXORA local services must never modify or interrupt existing services, configuration, databases or ports.

| Rule | How the scripts enforce it |
|---|---|
| No existing Windows service is changed, stopped or restarted | NEXORA RabbitMQ and Garnet run as background user processes, never as Windows services |
| No existing port is reused | Every script checks its ports first and stops if another process owns them |
| No existing database or role is changed | `setup-postgres.ps1` only creates objects and stops if `nexora` or a NEXORA database already exists without NEXORA ownership |
| No shared Erlang state | Own node name, own epmd port, own data directory, own Erlang cookie (the user's `%USERPROFILE%\.erlang.cookie` and `%APPDATA%\RabbitMQ` are never read or written) |
| Loopback only | All NEXORA listeners bind to `127.0.0.1` / `localhost` |
| No secrets in the repository | Generated passwords and the JWT signing keys live in `%LOCALAPPDATA%\Nexora\local-dev\`; services get them through .NET user secrets (key **paths** only, never key material); the PostgreSQL admin password is typed at a prompt and never stored |

## 2. Port map

| Component | NEXORA (local) | Existing on this machine (do not touch) |
|---|---|---|
| PostgreSQL 18 | 5432, shared service `postgresql-x64-18`; own roles `nexora` (owner) and `nexora_audit_app` (Audit runtime), own databases `nexora_sample`, `nexora_identity`, `nexora_useradmin`, `nexora_audit`, `nexora_config` | Same service, other databases |
| RabbitMQ AMQP | `127.0.0.1:5673` | Lighthouse Nexus: 5671 (TLS) |
| RabbitMQ management | `http://127.0.0.1:15673` | Not enabled |
| Erlang distribution | `127.0.0.1:25673`, node `nexora@localhost` | 25672, node `rabbit@<COMPUTERNAME>` |
| epmd | private, `127.0.0.1:4370` | shared epmd on 4369 |
| Redis protocol (Garnet) | `127.0.0.1:6379`, password required | — |
| Gateway | `http://localhost:17000` | 7000 is reserved by Windows HTTP.sys |
| Frontend | 7001 | — |
| Sample service | 7101 (HTTP) / 7102 (gRPC) | — |
| Identity service | 7111 (HTTP) | — |
| User Administration | 7121 (HTTP) / 7122 (gRPC) | — |
| Audit service | 7131 (HTTP) | — |
| Configuration service | 7141 (HTTP) / 7142 (gRPC) | — |
| Accounting Configuration (Phase 2A) | 7151 (HTTP) / 7152 (gRPC) | Database `nexora_acct_config`. `setup-postgres.ps1` also creates `nexora_acct_engine`, `nexora_workflow` and the Engine runtime role `nexora_engine_app` for the later Phase 2A services – run it again once (it only creates what is missing), then `configure-secrets.ps1` |
| Accounting Engine (Phase 2A) | 7161 (HTTP) / 7162 (gRPC) | Database `nexora_acct_engine`; connects as the runtime role `nexora_engine_app` (no UPDATE / DELETE on GL rows), migrations as the owner (`ConnectionStrings:DatabaseOwner`) |
| Workflow (Phase 2A) | 7171 (HTTP) | Database `nexora_workflow` (approval rules and approvals) |
| Document (Phase 3 C9) | 7201 (HTTP) / 7202 (gRPC) | Database `nexora_document` (owner role). After pulling C9 run `setup-postgres.ps1` once and `configure-secrets.ps1` (connection strings; no service client). Files are stored under `%LOCALAPPDATA%\Nexora\documents` (`Documents:Storage:Root`). Development uses `Documents:Scanner` = `Development` (every file Clean except one containing the EICAR test marker; refused outside Development); other environments need ClamAV (`Documents:ClamAV:Host` / `Port`) |
| Notification (Phase 3 C7) | 7191 (HTTP) / 7192 (gRPC) | Database `nexora_notification` (owner role). After pulling C7 run `setup-postgres.ps1` once and `configure-secrets.ps1` (connection strings and the service client secret `NotificationServiceClientSecret`, also given to Identity as `ServiceTokens:Clients:nexora-notification:Secret`). Development sends no mail: `Notification:Email:Mode` = `Pickup` writes `.eml` files to `%LOCALAPPDATA%\Nexora\local-dev\mail-pickup` (refused outside Development). For a real SMTP server set `Notification:Email:Mode` = `Smtp`, `Host`, `Port`, `Security`, `UserName`, `SenderAddress` in configuration and put the password in `credentials.json` as `NotificationSmtpPassword` before running `configure-secrets.ps1` |
| Reporting (Phase 3) | 7181 (HTTP) / 7182 (gRPC) | Database `nexora_reporting` (rebuildable read store, owner role). After pulling Phase 3 run `setup-postgres.ps1` once (creates the database) and `configure-secrets.ps1` (connection strings and the service client secret `ReportingServiceClientSecret`, also given to Identity as `ServiceTokens:Clients:nexora-reporting:Secret`) |

## 3. Prerequisites

| Tool | Notes |
|---|---|
| .NET SDK 10 | `dotnet --version`; also used by `setup-jwt-keys.ps1` (single-file program, because Windows PowerShell 5.1 cannot export PEM keys) |
| Node.js + npm | For `App/` |
| PostgreSQL 18 | Already installed as a Windows service |
| RabbitMQ 4.1.x + Erlang/OTP 27 | Already installed (Lighthouse Nexus); NEXORA reuses the **binaries only** |
| Garnet | `start-redis.ps1` installs it on first run: `dotnet tool install -g garnet-server` (user-level) |

## 4. First-time setup

Run from the repository root in PowerShell (`-ExecutionPolicy Bypass` only affects that one process):

```powershell
# 1. PostgreSQL roles + databases (interactive: asks for the 'postgres' admin password)
powershell -ExecutionPolicy Bypass -File tools\local-dev\setup-postgres.ps1

# 2. JWT signing key pair for the Identity Service (RSA 3072, kid nexora-<date>-<random>; idempotent)
powershell -ExecutionPolicy Bypass -File tools\local-dev\setup-jwt-keys.ps1

# 3. Message broker and cache
powershell -ExecutionPolicy Bypass -File tools\local-dev\start-rabbitmq.ps1
powershell -ExecutionPolicy Bypass -File tools\local-dev\start-redis.ps1

# 4. Connection strings, signing-key paths, bootstrap password, gateway port, frontend API URL
powershell -ExecutionPolicy Bypass -File tools\local-dev\configure-secrets.ps1
```

`configure-secrets.ps1` writes:

| Target | Values |
|---|---|
| Sample user secrets | `ConnectionStrings:Database`, `ConnectionStrings:RabbitMq` (`amqp://nexora:…@127.0.0.1:5673/nexora`), `ConnectionStrings:Redis` (`127.0.0.1:6379,…`). `127.0.0.1`, not `localhost`: the listeners are IPv4 loopback only and `localhost` tries `::1` first (2–5 s readiness probes) |
| Audit user secrets | `ConnectionStrings:Database` (runtime role `nexora_audit_app`), `ConnectionStrings:DatabaseOwner` (`nexora`, migrations and partition maintenance), `ConnectionStrings:RabbitMq`, `ConnectionStrings:Redis` |
| User Administration user secrets | `ConnectionStrings:Database`, `ConnectionStrings:RabbitMq`, `ConnectionStrings:Redis` |
| Identity user secrets | `ConnectionStrings:Database`, `ConnectionStrings:RabbitMq`, `ConnectionStrings:Redis`, `Jwt:ActiveKeyId`, `Jwt:SigningKeys:<kid>:PrivateKeyPath`, `Bootstrap:AdminInitialPassword` (generated once, kept in `credentials.json` as `IdentityBootstrapAdminPassword`) |
| Gateway and every service | `Authentication:SigningKeys:<n>:{KeyId,PublicKeyPath}` for every key in `keys\keys.json` (old dev-token keys `Authentication:Schemes:Bearer:*` are removed); gateway also `Kestrel:Endpoints:Http:Url = http://localhost:17000` |
| `App/.env.local` (git-ignored) | `VITE_API_BASE_URL=http://localhost:17000` |

`Authentication:Issuer` / `Jwt:Issuer` (`nexora-identity`) and the audience (`nexora-api`) are not secret and come from `appsettings.Development.json`, as does `Authorization:PermissionServiceAddress` (`http://localhost:7122`, User Administration's gRPC port) in Sample, Audit and Identity.

Every service needs Redis since Sprint 4: it holds the shared permission cache (`nexora:perm:{userId}:{orgId}`, 10 minutes). Without Redis the services still decide through gRPC; if User Administration is also unreachable, protected calls answer 503 `AUTHORIZATION_UNAVAILABLE`.

## 5. Daily use

One step: double-click `tools\local-dev\start-all.bat` (add `nofrontend` to skip the frontend). It starts RabbitMQ and Redis, builds the solution once, starts Identity and waits for it, then opens every other service, the gateway and the frontend in their own windows titled `NEXORA <name>`. `tools\local-dev\stop-all.bat` closes them (`stop-all.bat infra` also stops RabbitMQ and Redis).

The same steps by hand:

```powershell
powershell -ExecutionPolicy Bypass -File tools\local-dev\start-rabbitmq.ps1
powershell -ExecutionPolicy Bypass -File tools\local-dev\start-redis.ps1

cd Api
# Identity first: its queues must exist before User Administration announces users.
dotnet run --project src\Services\Identity\Nexora.Identity.Api           # 7111
dotnet run --project src\Services\Audit\Nexora.Audit.Api                 # 7131
dotnet run --project src\Services\UserAdmin\Nexora.UserAdmin.Api         # 7121 / 7122
dotnet run --project src\Services\Sample\Nexora.Sample.Api               # 7101 / 7102
dotnet run --project src\Services\Configuration\Nexora.Configuration.Api # 7141 / 7142
dotnet run --project src\Services\AccountingConfig\Nexora.AccountingConfig.Api # 7151 / 7152
dotnet run --project src\Services\AccountingEngine\Nexora.AccountingEngine.Api # 7161 / 7162
dotnet run --project src\Services\Workflow\Nexora.Workflow.Api             # 7171
dotnet run --project src\Gateway\Nexora.Gateway                          # 17000

cd ..\App
npm run dev                                                              # 7001
```

### Signing in (IdentityAndAuthentication.md)

Tokens come only from the Identity Service; `dotnet user-jwts` tokens are rejected everywhere.

1. User Administration seeds the bootstrap administrator `admin` (assigned to `NEXORA-TRADING`) and Identity provisions it with the temporary password from `credentials.json` (`IdentityBootstrapAdminPassword`).
2. The first login answers 403 `PASSWORD_CHANGE_REQUIRED`. Change it once (the runtime test runner does this automatically and stores the new password as `BootstrapAdminPassword` in `credentials.json`):

```powershell
# body: {"username":"admin","currentPassword":"<temporary>","newPassword":"<new>","confirmPassword":"<new>"}
curl.exe -s -X POST http://localhost:17000/api/auth/change-password -H "Content-Type: application/json" --data-binary "@change.json"
```

3. Afterwards: `POST /api/auth/login` with `{"username":"admin","password":"…"}` returns `{ accessToken, tokenType, expiresIn }` (15 minutes) and the refresh cookie `__Secure-nexora_rt` (HttpOnly, Secure, SameSite=Strict, Path=/api/auth). Use the token as `Authorization: Bearer <token>` on the gateway or on a service directly.
4. `POST /api/auth/refresh` and `/logout` need the cookie, the header `X-NEXORA-CSRF: 1` and `Origin: http://localhost:7001`.

Keep request bodies with passwords in short-lived files and delete them; never paste passwords into scripts, logs or tickets.

### Permissions (Sprint 4)

Permissions come from roles in Development too. The bootstrap administrator `admin` holds the protected **System Administrator** role (every active permission); other users get nothing until a role is assigned to them in an organisation (**Administration → Roles**, then the user's **Roles** tab). A missing permission answers 403 `FORBIDDEN` and is recorded in the audit trail as `authz.permission.denied`. Role and assignment changes apply on the next request (the cache entry is evicted), without signing in again.

### Data scopes and settings (Sprint 5)

- **Data scopes:** inside an organisation a user can be limited to units, to the records they created, or to records assigned to them (**Administration → Users** → user → **Data access** tab). Without scope rows the user sees the whole organisation. Services filter every query of a marked entity (`IUnitScoped`, `IOwnedRecord`, `IAssignedRecord`) and check every write; a write outside the scope answers 403 `data_scope.denied` and is audited as `authz.data-scope.denied`. Scopes are cached in Redis as `nexora:scope:{user}:{org}` and evicted on scope, assignment and unit-tree changes.
- **Organisation switch:** the header switcher changes the organisation of the current browser session only; permissions, menu, data scope, audit records and settings follow it.
- **Settings:** business settings live in the Configuration service (`nexora_config`, **Administration → Settings**). Value = organisation → global → default. Other services read them through `ISettingsProvider` (Redis `nexora:cfg:*`, gRPC fallback). See `Phase1_Configuration_Service.md`.
- **Menu:** **Administration → Menu configuration** edits the navigation tree (drag-and-drop or explicit controls); routes must be in `App/src/app/routes.json`.

### Data tables (common features)

Every list (Users, Audit log, own login history, Roles, Unit types, Settings) uses the shared `DataTable` (`App/src/shared/components/data-table/`, `Phase1_DataTable_Plan.md`): header fixed while the page scrolls, pagination (10/20/50/100), column sorting, column search, single-choice column filters, debounced table search, *Clear filters* and **Export → CSV / PDF**.

- **Server tables** (Users, Audit log, own login history) send `search`, one parameter per column search/filter (named after the column), `sortBy` and `sortDirection` (`asc`/`desc`). Sort fields are whitelisted per endpoint (unknown → 400 `sort_invalid`); a unique tie-breaker keeps paging stable. **Client tables** (Roles, Unit types, Settings) load the whole list and apply the same features in the browser.
- **Export** always goes through a dedicated, audited endpoint: `GET /api/v1/users/export`, `/api/v1/audit/records/export`, `/api/v1/me/login-history/export` (own rows, no permission), `/api/v1/roles/export`, `/api/v1/organization-unit-types/export`, `/api/v1/settings/export`. They return `{ rows, totalCount, truncated, maxRows }` for all rows matching the criteria, capped by `Export:MaxRows` (appsettings, default 10 000, 1–100 000, checked at startup). The browser writes the file: CSV (UTF-8 with BOM, RFC 4180, cells starting with `= + - @` neutralised) or PDF (pdfmake, loaded on demand; company header, paper size, orientation and margins from `App/public/config/pdf-settings.json` – see `docs/implementation/Pdf_Export_Configuration.md`).
- **Permissions:** `admin.user.export`, `admin.role.export`, `admin.organization.export` (unit types), `audit.record.export`, `config.setting.export`; the export button is only shown with them and the server answers 403 without. System Administrator holds them automatically. Audit actions: `admin.user.exported`, `admin.role.exported`, `admin.organization-unit-type.exported`, `audit.records.exported`, `auth.login-history.exported`, `config.settings.exported` (filters and row counts in metadata; rows are never written to the audit trail).

### UI refinements (next_step.md)

- **Row actions:** Deactivate / Reactivate are icon buttons in the rows of Users, Roles and Unit types (tooltips name the action). The user list returns each row's `rowVersion`, so a stale row is refused with 409. Organisation units and menu items keep their buttons in the detail panel.
- **Display preferences:** `GET /api/v1/settings/display` (any signed-in user) returns the active organisation's resolved `general.date-format` and `general.time-zone`. The frontend loads it after sign-in and on every organisation switch, reloads it after a settings change, and formats every date/time on screen, in date pickers and in CSV/PDF exports with it (`App/src/shared/formatting/dateFormat.ts`).
- **Profile pictures:** `PUT/GET/DELETE /api/v1/me/avatar` (own) and `GET /api/v1/users/{id}/avatar` (`admin.user.view`), stored in `useradmin.user_avatars`. PNG, JPEG or WebP only, checked by file signature; at most `Profile:MaxAvatarBytes` (User Administration appsettings, default 204 800, checked at startup). The browser crops to 256 × 256 JPEG before upload (drops EXIF). Changes are audited without image data (`admin.user.avatar-changed` / `-removed`). Images are shown as `data:` URLs (the production CSP allows `img-src data:`, not `blob:`).
- **Audit user names:** the Audit service keeps `audit.user_directory` from `UserCreatedV1` / `UserUpdatedV1` (newest data wins). When it is empty at start-up it publishes `UserDirectoryResyncRequestedV1`; User Administration answers with `UserDirectoryEntriesV1` batches. Search, detail and export return `username` / `userDisplayName`; `sortBy=user`; the table search matches usernames. The runtime role `nexora_audit_app` may SELECT/INSERT/UPDATE the directory, never DELETE. Audit records and their hash chain are unchanged.

`Security:DevelopmentGrantAll` (default `false`; any environment other than Development refuses to start with it on) is a local escape hatch if every administrator has been locked out: set it to `true` in the service's user secrets, restart, fix the roles, and set it back. The services log a warning on every start while it is on. Never use it to make tests pass.

### Signing in with the browser (Sprint 3)

1. Start the services and the gateway (above) and `npm run dev` in `App/`; open <http://localhost:7001>.
2. Sign in as `admin`. On a fresh database the first sign-in asks for a new password (forced change page); afterwards the password is the one you chose, or `BootstrapAdminPassword` in `credentials.json` when the runtime test runner did the first change.
3. **Administration → Users**: create users, assign organisations, set a temporary password (shown once; the user must change it at the first sign-in), unlock, revoke sessions, deactivate/reactivate. **Administration → Organisations**: hierarchy, unit details, child units, unit types. **Administration → Roles** (Sprint 4): roles, copy, deactivate/reactivate, permission matrix. The menu and the action buttons show only what the signed-in user's permissions allow; a page opened without permission shows **Access denied**.
4. The access token lives only in the page's memory; a reload restores the session silently through the HttpOnly refresh cookie (`POST /api/auth/refresh`). Nothing is written to local or session storage.

The one-time browser checklists are `docs/implementation/Phase1_Sprint3_Browser_Checklist.md` and `Phase1_Sprint4_Browser_Checklist.md` (permissions).

Stop:

```powershell
powershell -ExecutionPolicy Bypass -File tools\local-dev\stop-rabbitmq.ps1
powershell -ExecutionPolicy Bypass -File tools\local-dev\stop-redis.ps1
```

RabbitMQ CLI against the NEXORA node only:

```powershell
powershell -ExecutionPolicy Bypass -File tools\local-dev\rabbitmqctl.ps1 list_queues -p nexora name messages consumers
```

## 6. Scripts

| Script | Purpose |
|---|---|
| `common.ps1` | Ports, names, paths, credential helpers, NEXORA RabbitMQ environment (applied per call and restored) |
| `setup-postgres.ps1` | Creates role `nexora`, runtime roles `nexora_audit_app` / `nexora_engine_app` and databases `nexora_*`; revokes `CONNECT` from `PUBLIC` on them (create-only, idempotent). `-Environment Qa\|Staging\|Prod` creates a separate set (`nexora_identity_qa`, owner `nexora_qa`, runtime logins `nexora_qa_audit_app` / `nexora_qa_engine_app`, credentials `Qa.PostgresPassword`, ...; no `_setuptest` databases); those runtime logins join `nexora_audit_app` / `nexora_engine_app` for the migrations' table rights. Production next to another environment, or Dev next to another environment, needs a typed `SHARE` (with Dev on the same server the other environments' runtime logins can also open the Dev audit and engine databases). `-Port` selects another PostgreSQL instance. Default `Dev`: unchanged |
| `setup-jwt-keys.ps1` (+ `jwt-keygen/JwtKeyGen.cs`) | Creates the RSA 3072 signing key pair and `keys\keys.json`; `-Rotate` adds a new active key and keeps the old public key listed |
| `start-rabbitmq.ps1` / `stop-rabbitmq.ps1` | Starts/stops node `nexora@localhost`; on start ensures vhost `nexora`, user `nexora` (administrator tag), removes `guest` |
| `rabbitmqctl.ps1` | `rabbitmqctl` bound to the NEXORA node |
| `start-redis.ps1` / `stop-redis.ps1` | Garnet on 127.0.0.1:6379 with password auth; start records the PID in `garnet.pid` (also for an already running Garnet); stop uses that PID, or, when the file is missing or stale, the process on port 6379 only if it is garnet-server started with NEXORA's own `garnet.conf` – never any other process |
| `configure-secrets.ps1` | User secrets of every service and the gateway, and `App/.env.local` (see §4; written without a byte order mark so Vite reads it) |
| `start-all.bat` / `stop-all.bat` | Start RabbitMQ, Redis, one backend build, Identity (waits for it), the other services, the gateway and the frontend in windows titled `NEXORA <name>` (`nofrontend` skips the frontend); stop everything listening on the NEXORA ports (`infra` also stops RabbitMQ and Redis). Services started from an administrator prompt can only be stopped from one |
| `clean-test-data.ps1` | Dry run by default: rows that runtime tests and manual checks left behind. `-Apply` (services stopped) backs up every database with `pg_dump` to `%LOCALAPPDATA%\Nexora\local-dev\backups\<timestamp>` and resets them to the seeded state, **including wiping the audit trail** (the OR-01 runtime test then fails until the databases are seeded again from scratch) |

### Key rotation (local)

1. `setup-jwt-keys.ps1 -Rotate` (new active key; the old public key stays in the manifest).
2. `configure-secrets.ps1` (every validator gets both public keys; Identity signs with the new one).
3. Restart the services. After at least 16 minutes, remove the old key from `keys.json` and run `configure-secrets.ps1` again.

## 6a. Runtime test suite

`tests/runtime/` holds automated runtime (integration) tests that run against this local stack. They are not unit tests.

```powershell
dotnet build Api\Nexora.slnx
powershell -ExecutionPolicy Bypass -File tests\runtime\Invoke-RuntimeTests.ps1 [-Suite All|Regression|DeadLetterReplay|ForwardedHeaders|Audit|Organization|Users|Identity|Authorization|DataScopes|Configuration|DataTable|UiRefinements|DataModel|AccountingConfig|Journals|Workflow|Posting|Ledger|AccountsNextStep|Parties|Vouchers|Bank|Allocations|OpeningBalances|EventMapping|AutoPosting|YearEnd|Phase2BExit|Phase2AExit|Phase1Exit] [-IncludeOutageTests]
```

Frontend checks (no unit tests, CLAUDE.md):

```powershell
cd App; npm run lint; npm run build; cd ..
powershell -ExecutionPolicy Bypass -File tests\frontend\Check-FrontendRules.ps1
```

`Check-FrontendRules.ps1` fails on browser storage or `document.cookie`, unsafe HTML or dynamic code, `/api/auth` outside the authentication service, `fetch` or `credentials: 'include'` outside the HTTP client, and on route-registry drift (`App/src/app/routes.json` differs from User Administration's embedded copy, or a page and the registry disagree on path or permission). ESLint enforces the 30-line function limit and the console ban.

The runner needs PostgreSQL, the NEXORA broker and Garnet running, and ports 7101/7102, 7111, 7121/7122, 7131, 7141/7142, 7151/7152, 7161/7162, 7171 and 17000 free. It starts its own Identity, Sample, Audit, User Administration, Configuration, Accounting Configuration, Accounting Engine and Workflow services (scheduled retries shortened to 1 s) and the gateway, signs in as `admin` through the Identity Service (`Connect-TestAdmin`; the first run on a fresh database performs the forced password change), renews the token before it expires, runs the suites, stops what it started and exits with the number of failed tests. Helpers: `GrpcProbe` (gRPC calls) and `TokenForge` (crafted tokens for the rejection tests, signed with the local development key).

If the runner stops with `Bootstrap admin login failed: 401 AUTH_FAILED`, the `admin` password was changed in the UI and `BootstrapAdminPassword` in `credentials.json` no longer matches: store the current password there (it is never printed), or reset it. Do not retry repeatedly – five failures lock the account for 15 minutes.

`-IncludeOutageTests` adds R1 (stops/starts the NEXORA broker), R4 (stops/starts Garnet) AZ-15 (stops Garnet, then also User Administration, to check the gRPC fallback and the 503; both are restarted) DS-13 (stops Garnet: the data scope is loaded through gRPC and still enforced), JR-11 / PE-11 (stop Accounting Configuration: drafts still save, submit and post answer 503 and nothing changes), WF-14 (stops User Administration, then the Engine: decisions and period closes answer 503) – every stopped service is restarted. Phase 2A suites: `AccountingConfig` (AC), `Journals` (JR), `Workflow` (WF), `Posting` (PE), `Ledger` (GL) and `Phase2AExit` (P2A-EX-01..P2A-EX-10, one test per Phase 2A exit criterion, own company). Each Phase 2A suite creates its own company, so runs do not depend on each other. Test scripts that contain non-ASCII characters must be saved with a UTF-8 BOM (Windows PowerShell 5.1 reads BOM-less files in the ANSI code page). The `Phase1Exit` suite (EX-01..EX-10, one test per Phase 1 exit criterion) runs last and creates its own users, branch, role and items; it waits a minute when the Identity suite has used up the gateway login allowance. Failures are injected by temporarily revoking `INSERT` on `sample.processed_integration_events`; the runner always restores it. The Identity suite ends with the gateway login rate-limit test, which uses up the client's login allowance for one minute. Phase 2B suites (each with its own company): `Parties` (PT), `Vouchers` (VO), `Bank` (BK), `Allocations` (AL), `OpeningBalances` (OB), `EventMapping` (EM), `AutoPosting` (AP; AP-09 with `-IncludeOutageTests` stops Accounting Configuration and replays the dead-lettered event), `YearEnd` (YE; YE-10 with `-IncludeOutageTests` stops the Engine during a year re-open) and `Phase2BExit` (P2B-EX-00..P2B-EX-10, one test per Phase 2B exit criterion). The Engine's service identity (P2B-Q17) needs `EngineServiceClientSecret` in `credentials.json`: run `configure-secrets.ps1` once after pulling Phase 2B (the secret goes to user secrets only and is never printed). The Sample service's accounting-event harness (`POST /api/v1/dev/accounting-events`) is enabled only in Development (`Harness:Enabled`). Phase 3 suites: `ReportingProjections` (RP-00..RP-14; RP-09 with `-IncludeOutageTests` stops the Engine while a company is loading) and `ReportingRebuild` (RB-00..RB-05, RB-09, RB-10..RB-12, RB-14; RB-06..RB-08 and RB-13 with `-IncludeOutageTests` stop the Engine during a rebuild / reconciliation / the swap verification and Reporting while journals are posted; RB-12 unbinds the Reporting ledger queue from its exchange for a moment and binds it again in `finally`; RB-14 holds a test company in `Loading` by setting its `next_attempt_at` an hour ahead, then releases it) and `ReportingReferenceSync` (RS-00..RS-14, C2 follow-up X13, Plan 2 lock order and Plan 3 organisation re-sync – RS-13 calls User Administration gRPC 7122 through `GrpcProbe organization` with the Reporting and Engine service tokens; RS-14 with `-IncludeOutageTests` stops User Administration – RS-09 also uses the sync pause; RS-10 sends its load to Accounting Configuration directly because the gateway rate limit would answer 429: RS-02 restarts Reporting with the Development-only `Reporting:Testing:SyncPauseSeconds` 10 and restores the normal settings in `finally`; RS-04 creates and drops a test-only trigger on `reporting.account_groups`; RS-07 starts a Production instance on 7189 / 7190 that must refuse to start; RS-08 replays every Reporting dead letter older than the run through the dead-letter endpoint and requests full re-reads of the affected companies) and `ReportingReferenceReconcile` (RR-00..RR-07, X13 Plan 1: reference-data reconciliation; RR-03 unbinds the Reporting group-event queue for a moment and binds it again in `finally`; RR-05 with `-IncludeOutageTests` stops Accounting Configuration) and `FinancialReports` (FR-xx, C3 G1 scope: Trial Balance, ledgers and layout APIs compared with the Engine; the runner sets `Reporting:InteractiveMaxRows` = 60; FR-02 inserts a test company layout copy and removes it; FR-23 creates a test-only trigger and replays its dead letter) – the runner also starts the Reporting service (port 7181) with test settings: sync interval 2 s, load retry 5 s, **`Reporting:Testing:RebuildPauseSeconds` 20** (8 before the C2 remediation) (manual rebuilds wait before the swap – Development only; any other environment refuses to start with it), reconciliation grace 3 s, freshness probe 2 s, run polling 1 s, scheduled reconciliation every 600 min (effectively off during a run). RB-09 starts a second Reporting instance in Production on ports 7189 / 7190 for a moment (it must refuse to start). Needs `ReportingServiceClientSecret`. `Notifications` (NT-00..NT-14; NT-15..NT-17 with `-IncludeOutageTests`: SMTP unreachable – the Notification service is restarted in `Smtp` mode against the closed port 2 –, Notification stopped, User Administration stopped): the runner starts Notification (7191) with the run's Pickup folder `%TEMP%\nexora-runtime-tests\mail-pickup`, email poll 1 s, email retries 2 s and message retries 1 / 3 / 10 / 30 s; NT-02 calls `UserDirectory` (7122) through `GrpcProbe directory`; NT-07 publishes test `NotificationRequestedV1` messages with the properties of a captured `UserUpdatedV1`. Needs `NotificationServiceClientSecret`. `PasswordReset` (PR-00..PR-09; PR-10 / PR-11 with `-IncludeOutageTests`: Notification stopped during a forgot request, User Administration stopped while Identity starts – Identity is restarted with `Identity:PasswordReset:BackfillRetrySeconds` 3): requests go to Identity (7111) directly, PR-07 also to the gateway (limit 5 forgot requests a minute per client); reset links are read from the `.eml` files in the run's Pickup folder. Self-service reset in Development: `http://localhost:7001/forgot-password`; the link points to `Identity:PasswordReset:ResetUrl` (`http://localhost:7001/reset-password`). RB-04 lowers the global setting `reports.freshness.warn-seconds` to 10 s and deletes the override afterwards. Logs: `%TEMP%\nexora-runtime-tests`.

## 7. Local state (outside the repository)

`%LOCALAPPDATA%\Nexora\local-dev\`

| Path | Content |
|---|---|
| `credentials.json` | Generated passwords: `nexora` on PostgreSQL, RabbitMQ and Garnet; `AuditAppPostgresPassword`; `IdentityBootstrapAdminPassword` (temporary); `BootstrapAdminPassword` (after the first forced change by the test runner) |
| `keys\keys.json`, `keys\<kid>.private.pem`, `keys\<kid>.public.pem` | JWT signing keys (private key: Identity Service only) |
| `rabbitmq\` | Node config, data (`db\`), logs (`log\`), private Erlang cookie (`home\`) |
| `garnet.conf`, `garnet.log`, `garnet.pid` | Garnet config (holds the password), log and PID |

`%LOCALAPPDATA%\Nexora\snapshots\` holds the zip snapshots taken before each implementation checkpoint (the folder is not a Git repository).

Reset: stop both services, delete the `local-dev` folder, drop the `nexora_*` databases and the `nexora` / `nexora_audit_app` roles, and run the first-time setup again.

## 8. Adding a service database

Add the name to `$NexoraDatabases` in `tools/local-dev/common.ps1` (Qa / Staging / Prod pick it up with their suffix), run `setup-postgres.ps1` again (and with `-Environment` for every other environment in use), and set the service's connection strings and public signing keys in its user secrets (extend `configure-secrets.ps1`; add the project to the public-key targets). For the container path also add it to `NEXORA_DATABASES` in `deploy/` (Docker work is deferred for now).

## 9. Troubleshooting

| Symptom | Cause / fix |
|---|---|
| `rabbitmqctl` "unable to perform an operation on node" | Use `tools\local-dev\rabbitmqctl.ps1`; the plain `rabbitmqctl` targets the Lighthouse node with a different cookie |
| Port already in use | The scripts print the owning process; never stop a process you did not start |
| Gateway fails to bind 7000 | Run `configure-secrets.ps1` (sets port 17000) |
| A service refuses to start: "Authentication:Issuer … must be configured" / "At least one public key" | Run `setup-jwt-keys.ps1`, then `configure-secrets.ps1` |
| Identity refuses to start: "Jwt:ActiveKeyId must name a key" / key file missing | Same as above; the private key path in user secrets points to `keys\<kid>.private.pem` |
| 401 `UNAUTHENTICATED` with a token that used to work | Tokens from `dotnet user-jwts` are no longer accepted; tokens from another key (after a rotation without restarting the validators) are rejected; log in again |
| 401 `TOKEN_EXPIRED` | Access tokens live 15 minutes; call `/api/auth/refresh` or log in again |
| Login of `admin` returns 401 although the password is right | Locked after 5 failures (15 minutes) or not provisioned yet: check `identity.user_credentials.lockout_end` and `identity.identity_users` in `nexora_identity`. User Administration re-announces pending users at startup and every 10 minutes |
| 403 `FORBIDDEN` on an API call, or **Access denied** / missing menu items in the browser | The user has no role granting that permission in the active organisation. Assign one (Roles tab of the user); it applies on the next request. A new user starts with no roles |
| 503 `AUTHORIZATION_UNAVAILABLE` | Permissions could not be determined: Redis is down **and** User Administration (gRPC 7122) is unreachable. Start them; nothing is cached or audited for these calls |
| A service's permission keys are missing in the matrix | Catalogues are published at start and every 60 minutes; start User Administration, then restart the service (or wait). Keys owned by another service are rejected and logged as an error in User Administration |
| 409 `role.last_system_administrator` | Deactivating that user or removing their System Administrator role would leave no active System Administrator; give the role to another active user first |
| 403 `CSRF_REJECTED` on refresh/logout | Send `X-NEXORA-CSRF: 1` and an `Origin` listed in `Cors:AllowedOrigins` |
| 429 `RATE_LIMITED` on `/api/auth/login` through the gateway | 10 logins per minute per client IP; wait for `Retry-After` |
| Browser: sign-in works but a reload asks for the password again | The refresh cookie is missing or was deleted, or the gateway is not on `http://localhost:17000` (`App/.env.local`); the SPA must run on `http://localhost:7001` (allowed CORS origin) |
| Browser: "changed by someone else" when saving a user | Another change (or the user's own sign-in, which updates the last-login time) changed the record; the screen reloads it, repeat the change |
| Find and replay a failed message | Dead letters are in the service database (`wolverine.wolverine_dead_letters`), not in RabbitMQ. List: `GET http://localhost:7101/api/v1/admin/dead-letters`; replay with the original id: `POST …/admin/dead-letters/{id}/replay` (login token). See Phase 0 doc "Dead letters and replay" |
| Service fails at startup with `PRECONDITION_FAILED - inequivalent arg 'x-dead-letter-exchange'` | The queue was declared before dead letters moved to database storage. One-time fix on the NEXORA broker: `tools\local-dev\rabbitmqctl.ps1 delete_queue -p nexora <queue> --if-empty` for each `nexora-*` queue (and the old `wolverine-dead-letter-queue`), then restart the service |
| Test Static code generation locally | Run `codegen write` (see the Sample Dockerfile), start with `Messaging__CodeGeneration=Static`, then delete `Internal/Generated/` |
