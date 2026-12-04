# Common Data Table Features – Execution Plan

| Item | Value |
|---|---|
| Scope | Pagination, column sorting, column search, column filters, table search, export (CSV + PDF) and a fixed header for every data table in the React application |
| Status | Approved 2026-11-19 · **C1–C4 done 2026-11-19** (awaiting final review) |
| Author | admin@nexroa.com |
| Copyright | © 2026 NEXORA |

## 1. Decisions (user, 2026-11-19)

| # | Topic | Decision |
|---|---|---|
| DT-1 | Server-paged tables (Users, Audit log, My login history) | Sorting, column search, column filters and table search run **on the server** (correct across all rows) |
| DT-2 | Export scope | **All rows matching** the current search, filters and sort, up to a configured cap (`Export:MaxRows`, default 10 000). The file states when it was cut off |
| DT-3 | Export permission | A separate **`{module}.{resource}.export`** permission (BaseWorkflow §5.3), **enforced by the server** on dedicated export endpoints; export buttons appear only with it. Every export is audited |
| DT-4 | PDF | **pdfmake**, lazy-loaded only when a PDF is exported. Its built-in table engine sizes columns automatically and repeats the header row on every page (jsPDF-AutoTable is a jsPDF plugin and is not needed) |

## 2. Tables in scope

| Table | Screen | Mode | Export permission (new) |
|---|---|---|---|
| Users | Administration → Users | server | `admin.user.export` |
| Audit records | Administration → Audit log | server | `audit.record.export` |
| My login history | Profile | server | none – own data, any signed-in user |
| Roles | Administration → Roles | client (whole list loaded) | `admin.role.export` |
| Unit types | Organisations → Unit types | client | `admin.organization.export` |
| Settings | Administration → Settings (one table per module) | client | `config.setting.export` |

Out of scope: the value-change table inside the audit record drawer (a handful of rows, part of a detail view), tree views and the permission matrix (not data tables).

## 3. Backend (checkpoint C1)

### 3.1 Shared building blocks (`Nexora.BuildingBlocks.Application`)
- `ListQuery` values: `search`, `sortBy`, `sortDirection` (`asc`/`desc`). Each endpoint declares a **whitelist** of sortable fields mapped to EF Core expressions; an unknown field or direction → 400 `invalid_request`. A stable tie-breaker (id) is always appended so paging never repeats or skips rows.
- `ExportLimits` from configuration section `Export` (`MaxRows`, default 10 000; no hardcoded values) and an `ExportResult<T>` = `{ rows, totalCount, truncated, maxRows }`.

### 3.2 Endpoint changes

| Service | Endpoint | New parameters |
|---|---|---|
| User Administration | `GET /api/v1/users` | `sortBy` (username, displayName, email, status, identityStatus, lastLoginAt), `sortDirection`; column search `username`, `displayName`, `email` (contains, case-insensitive); column filter `identityStatus` (existing: `search`, `status`) |
| Audit | `GET /api/v1/audit/records` | `sortBy` (occurredAt, action, outcome, category, entityType), `sortDirection`; `search` (contains in summary, action, entity id). Existing exact filters stay; the date range stays mandatory, which keeps sorting fast |
| Identity | `GET /api/v1/me/login-history` | `sortBy` (occurredAt, result, clientIp), `sortDirection`; column filter `result`; `search` (IP address, browser) |

Defaults are unchanged (users by username, audit and login history newest first), so existing callers keep working.

### 3.3 Export endpoints
Same filters and sort as the list endpoint, no paging, capped by `Export:MaxRows`, `[HasPermission(…export)]`, audited (`{resource}.exported` with the filters and the row count, in the same unit of work):

| Endpoint | Permission |
|---|---|
| `GET /api/v1/users/export` | `admin.user.export` |
| `GET /api/v1/audit/records/export` | `audit.record.export` (the audit data-scope rules apply as for search) |
| `GET /api/v1/me/login-history/export` | signed-in user, own rows only |
| `GET /api/v1/roles/export` | `admin.role.export` |
| `GET /api/v1/organization-unit-types/export` | `admin.organization.export` |
| `GET /api/v1/settings/export` | `config.setting.export` |

The new permissions are added to each service's permission catalogue (published at start-up) and so appear in the role matrix; `SYSTEM_ADMINISTRATOR` (grants all) has them automatically. Gateway routes are checked in `ocelot.Development.json` (and `ocelot.Docker.json`, inspection only – Docker deferred).

### 3.4 Runtime tests
New suite `tests/runtime/DataTable.Tests.ps1` (runtime tests are allowed; no unit tests): sort order and tie-breaker, unknown sort field → 400, column search, export without permission → 403, export cap and `truncated`, export audited, own-login-history export returns only own rows.

## 4. Frontend

### 4.1 Shared data table (checkpoint C2) – `App/src/shared/components/data-table/`

| Part | Responsibility |
|---|---|
| `DataTable.tsx` | Presentation: Ant Design `Table` with a **sticky header** (fixed below the app header while the page scrolls), pagination (10/20/50/100, total count), sort indicators, column search dropdown, column filter dropdown, responsive columns, keyboard-accessible controls |
| `DataTableToolbar.tsx` | Table search box (debounced), active-filter count with *Clear all*, export menu (CSV / PDF), shown only with `canExport` |
| `columnSearch.tsx` | Reusable column-search dropdown (input + search/reset, outlined icon) |
| `useServerTable.ts` | Application: query state (page, size, sort, search, column filters) → request parameters; resets to page 1 when the query changes |
| `useClientTable.ts` | Application: the same features applied in memory for fully loaded lists |
| `exportService.ts` | Service: runs the export request, reports truncation, hands rows to the writers |
| `csvWriter.ts` | RFC 4180 CSV, UTF-8 with BOM (Excel), **formula-injection protection** (cells starting with `= + - @` tab or CR are prefixed with `'`, OWASP CSV injection) |
| `pdfWriter.ts` | pdfmake, lazy `import()`: landscape A4, title, applied filters, generated at / by, header row repeated per page, page *x of y*, `© <year> NEXORA` footer, truncation note |
| `tableModels.ts` | Types: column definition (key, title, sortable, searchable, filter options, export value formatter), query state, export result |

Column definitions are written once per table and drive both the screen and the export (same titles and formatted values). The file name is `<table>-<yyyyMMdd-HHmm>.csv|pdf`.

### 4.2 Migrating the tables (checkpoint C3)
Users, Audit log, My login history (server mode), Roles, Unit types, Settings (client mode). Domain services gain the new query parameters and `export…()` calls; permissions decide whether the export menu is shown. Existing behaviour (row click opens the drawer, audit filter bar, user status filter) stays.

### 4.3 Dependency
`pdfmake` (exact version, at least two weeks old) + `@types/pdfmake` (dev). Loaded on demand, so it is not in the main bundle. PDF text uses pdfmake's bundled Roboto font (Inter is only available as WOFF2, which pdfmake cannot embed).

## 5. Checkpoints

| Checkpoint | Content | End check |
|---|---|---|
| **C1 Backend** | §3: building blocks, list parameters, export endpoints, permissions, audit, gateway, `DataTable` runtime suite | Full non-incremental build 0 errors / 0 warnings; complete runtime suite incl. outage tests |
| **C2 Shared table** | §4.1 + pdfmake dependency | `npm run lint`, `npm run build`, `tests/frontend/Check-FrontendRules.ps1` |
| **C3 Migration** | §4.2 – all six tables | As C2 + complete runtime suite |
| **C4 Docs** | Local setup / API notes, new permissions, browser checklist items added to `docs/phase1_chk.md` | Final full build + runtime suite |

Each checkpoint: zip snapshot to `%LOCALAPPDATA%\Nexora\snapshots\YOA-pre-DT-Cn-*.zip` first, results recorded in §6, then wait for review.

## 6. Checkpoint log

| Checkpoint | Date | Result | Notes |
|---|---|---|---|
| C1 Backend | 2026-11-19 | Snapshot `YOA-pre-DT-C1-20261119-172908.zip`. Full non-incremental build **0 warnings, 0 errors**. Complete runtime suite incl. outage tests: **131 passed, 12 failed (143)**; new suite **DT-01..DT-07 all pass**; AZ-01 (24 User Administration keys) and CF-01 (4 config keys) pass with the updated counts | The 12 failures are environmental, not caused by C1: **OR-01** asserts the audit record of the bootstrap admin's creation, which was removed when the user chose to wipe the audit trail in the test-data cleanup (`tools/local-dev/clean-test-data.ps1 -Apply`, 2026-11-19); OR-01 stops before it sets the unit ids, so **OR-02..OR-12** run with empty ids (cascade). **AZ-02** expects the seeded menu order; the menu was changed by hand (Roles moved above Users, item `lkp` added). Tests were not changed. Also before the run: `BootstrapAdminPassword` in credentials.json was stale (admin password changed in the UI); reset on the user's instruction |

Changes in C1: shared `SortMap`/`ListSort`/sort+search validation, `SearchPatterns`, `ExportOptions` (validated at startup) and `ExportResult`, `ListExportAudit`; Users (`UserListCriteria`, sort whitelist, column searches, identity-status filter, `ExportUsers`), Audit (`AuditRecordCriteria`, search + sort, `ExportAuditRecords`), Identity (`MyLoginHistoryCriteria`, result/search/sort, `ExportMineAsync`), Roles/Unit types/Settings export handlers; five `*.export` permissions in the catalogues; `Export:MaxRows` in four `appsettings.json`; gateway route `me-login-history-export` (Development and Docker); `DataTable.Tests.ps1` + runner registration. Validation error field names of list queries now carry the `Criteria.` prefix (messages and codes unchanged).

Open items: the Docker route profile lacks `/api/v1/settings/{everything}` (pre-existing, Docker deferred).

**C1 follow-up (2026-11-19, user instruction):** menu restored through the API (`administration.users` sort order 35 → 20, hand-made item `lkp` deactivated; both audited). Authorization suite re-run: **14/14 passed (AZ-02 green)**. OR-01..OR-12 remain environmental (wiped audit trail).

| Checkpoint | Date | Result | Notes |
|---|---|---|---|
| C2 Shared table | 2026-11-19 | Snapshot `YOA-pre-DT-C2-20261119-185614.zip`. `tsc -b` 0 errors, `npm run lint` 0 problems, `npm run build` OK, `Check-FrontendRules.ps1` 0 violations (150 files) | New `App/src/shared/components/data-table/`: `DataTable` (sticky header, pagination 10/20/50/100 with "x–y of N", controlled sort/column search/single-choice column filters, rows open on click or Enter), `DataTableToolbar` (debounced table search, "Clear filters" with active count, export menu), `ColumnSearch`, `toAntColumns`, `tableModels`, `tableQuery` (`toListParams`/`toCriteriaParams`, `describeCriteria`), `clientRows` + `useClientTable`, `useTableQuery`, `useTableExport`, `export/csvWriter` (RFC 4180, UTF-8 BOM, formula-injection guard), `export/pdfWriter` (pdfmake loaded on demand, landscape A4, NEXORA heading, criteria, generated by/at, header row per page, zebra rows, page x of y, © footer, truncation note), `export/downloadFile`. Dependencies: `pdfmake` 0.3.13 (25 Oct 2026; 0.3.14 too new), `@types/pdfmake` 0.3.3 (dev). `brandColors` gains success/warning/error (theme uses them). `npm audit --omit=dev`: 0 vulnerabilities; full audit: 7 moderate in dev-only `typescript-eslint` → `minimatch` (pre-existing, not from pdfmake). pdfmake is first bundled in C3 (no table uses it yet) |
| C3 Migration | 2026-11-19 | Snapshot `YOA-pre-DT-C3-20261119-190832.zip`. `tsc -b` 0, lint 0 problems, build OK, rule check 0 violations (163 files). Bundles: `pdfmake` (769 kB) and `vfs_fonts` (855 kB) are separate chunks loaded only on PDF export; main bundle 347 kB. Complete runtime suite incl. outage tests: **129 passed, 14 failed (143)** – OR-01..OR-12 environmental as in C1; **FH-02..FH-04** failed while a frontend build ran concurrently (timing-sensitive 1 s rate-limit windows / startup check); **re-run of the ForwardedHeaders suite on an idle machine: 4/4 passed**. Backend and gateway code unchanged since C1 | Users (server: column search username/name/email, status + identity filters, all columns sortable, default username ↑), Audit log (server: table search, sort, **category and outcome moved from the filter bar to column filters**, the filter bar keeps range/user/action/entity/correlation id and is printed on the PDF), own login history (server: result filter, IP/browser search, sort), Roles, Unit types (actions column excluded from exports, hierarchy order until sorted), Settings (client). **Deviation from §2:** Settings is now **one table** with a filterable/sortable *Module* column and a *Source* column instead of one card per module (one search and one export across all settings). Client tables export through their endpoint and apply the screen's search/filters/sort to the file (`applyQueryToExport`). New per-domain files: `userColumns.tsx`, `useUsersTable.ts`, `auditColumns.tsx`, `AuditCells.tsx`, `useAuditTable.ts`, `roleColumns.tsx`, `RoleCells.tsx`, `useRolesTable.ts`, `unitTypeColumns.tsx`, `useUnitTypesTable.ts`, `settingColumns.tsx`, `SettingCells.tsx`, `SettingsTable.tsx` (replaces `SettingsModuleTable.tsx`), `useSettingsTable.ts`; `*.export` keys in the frontend permission constants |
| C4 Docs | 2026-11-19 | Snapshot `YOA-pre-DT-C4-20261119-192050.zip`. Final non-incremental backend build **0 warnings, 0 errors**; final frontend lint/build/rule check clean. No code changed in C4, so the C3 runtime results stand | `docs/phase1_chk.md`: new section **12 Data tables** (12.1–12.12), clean-up renumbered to 13, 7.2 (category column filter) and 8.1 (single settings table) updated – 122 checkboxes. `Local_Development_Setup.md`: §5 *Data tables* (parameters, export endpoints, cap, permissions, audit actions), scripts table (`start-all.bat`, `stop-all.bat`, `clean-test-data.ps1`, BOM-free `.env.local`), `DataTable` suite, troubleshooting for a stale `BootstrapAdminPassword`. `context.md` updated |

**Open items after C4:** (1) OR-01..OR-12 pass again only on freshly seeded databases (audit trail wiped by the cleanup). (2) Docker route profile lacks `/api/v1/settings/{everything}` (pre-existing, Docker deferred). (3) Browser run of `docs/phase1_chk.md` section 12 (deferred to the Phase 1 browser run). (4) 7 moderate dev-only advisories in `typescript-eslint` → `minimatch` (pre-existing).
