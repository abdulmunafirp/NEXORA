# UI Refinements (next_step.md, 2026-11-19) – Execution Plan

| Item | Value |
|---|---|
| Source | `docs/requirements/next_step.md` (five requests; the audit-username item is listed twice) |
| Status | Approved 2026-11-19 · **C1–C3 done 2026-11-19** (awaiting final review) |
| Author | admin@nexroa.com |
| Copyright | © 2026 NEXORA |

## 1. Findings

| # | Request | Finding |
|---|---|---|
| R1 | Activate/Deactivate/Reactivate as row icons | Today in forms: **Users** (drawer → Security panel; deactivation needs a reason dialog), **Roles** (drawer → Details tab; system roles cannot be changed), **Unit types** (already in the row, but as text buttons), Organisation units and Menu items (tree + detail panel, no data table) |
| R2 | Profile picture + edit own details under "Change Profile" | `/profile` has tabs *Details* (own first/last name and phone), *Change password*, *Login history*. No picture support anywhere (no column, endpoint or UI) |
| R3 | Audit log User column | **Shows a shortened user ID** (`01a1e818…`). Audit records store only the user id; the Audit service has no user names |
| R4 | Settings: icon-only Edit Organisation / Edit Global | Text link buttons in the Actions column (plus *Reset organisation* / *Reset global*) |
| R5 | Date format not applied | **Root cause: nothing reads `general.date-format`.** Every screen, export and the PDF format dates with the browser locale (`toLocaleString()`), and no backend output uses it. `general.time-zone` is ignored the same way. The effective-settings API also needs `config.setting.view`, so ordinary users could not read the setting |

## 2. Decisions (user, 2026-11-19)

| # | Topic | Decision |
|---|---|---|
| NS-1 | Row icons | Data tables only: **Users, Roles, Unit types**. Organisation units and Menu items (trees) keep their buttons in the detail panel |
| NS-2 | Audit username | The **Audit service keeps its own user directory** (projection of user events, one-time backfill) |
| NS-3 | Picture storage | **Database** (User Administration), size limit from configuration |
| NS-4 | Date fix scope | **Date format and time zone**, everywhere (screens, date pickers, CSV/PDF), updated immediately after a change or an organisation switch |
| NS-5 (proposed) | Settings reset actions | *Reset organisation* / *Reset global* become icon buttons too (consistent row actions); tooltips name the action |

## 3. Backend (checkpoint C1)

**R1 – User list row version.** `UserListItemDto` gains `RowVersion`, so a row can deactivate/reactivate without opening the user (same optimistic-concurrency rules as today; a stale version → 409).

**R2 – Profile picture (User Administration).**
- `users` gains `avatar` (bytea), `avatar_content_type`, `avatar_updated_at` (EF migration); never loaded by list queries.
- `PUT /api/v1/me/avatar` (body `{ contentType, data }`, base64) and `DELETE /api/v1/me/avatar` – any signed-in user, own picture only. `GET /api/v1/me/avatar` and `GET /api/v1/users/{id}/avatar` (`admin.user.view`) return the image with `Cache-Control: private` and `X-Content-Type-Options: nosniff`; 404 when none.
- Validation: PNG, JPEG or WebP only, checked by **file signature** (not by the declared type); at most `Profile:MaxAvatarBytes` (default 200 KB, validated at startup). Changes are audited (`admin.user.avatar-changed` / `-removed`, no image data in the audit trail).
- Gateway: route `/api/v1/me/avatar` (Development + Docker profile).

**R3 – Audit user directory (Audit service).**
- Table `audit.user_directory` (`user_id`, `username`, `display_name`, `updated_at`), filled by consumers of `UserCreatedV1` / `UserUpdatedV1` (idempotent, ordered like the other consumers).
- **Backfill:** new gRPC method `UserDirectoryService.ListUsers` (paged) in `useradmin/v1`; the Audit service calls it at startup when the directory is empty (and retries until User Administration answers).
- `AuditRecordSummaryDto` / `AuditRecordDto` gain `username` and `userDisplayName` (left join; null for system or unknown ids). Search: the table search also matches usernames; sort field `user` added. The hash chain and stored records are unchanged.

**R5 – Display preferences (Configuration).** `GET /api/v1/settings/display` – any signed-in user – returns the resolved `general.date-format` and `general.time-zone` of the active organisation (same resolution and inactive-organisation rule as today).

**Runtime tests:** new suite `UiRefinements` (UR-01..): list row version + 409 on a stale version, avatar upload/read/delete (signature check, size limit, another user's picture needs `admin.user.view`, audit without image data), audit username in search/detail/export + backfill + rename through `UserUpdatedV1`, sort by user, display endpoint for a user without `config.setting.view` and after a change.

## 4. Frontend (checkpoint C2)

- **R1:** an *Actions* column (not exported) with icon-only buttons and tooltips: **Deactivate** (opens the existing reason dialog for users; confirmation for roles and unit types) and **Reactivate** (confirmation). Shown only with the permission; system roles have none. Clicking an icon never opens the row. The buttons are removed from the user Security panel and the role Details tab; Unit types' text buttons become icons (Edit stays as an icon too).
- **R2:** profile tab *Details* is renamed **Change profile**: picture (upload, preview, remove; the browser crops it square and resizes it to 256 × 256 before upload, which also drops photo metadata) plus the existing own-details form. The picture appears in the header user menu and in the user drawer for administrators; initials when there is none.
- **R3:** audit *User* column shows the username (display name in the tooltip; the shortened id only for unknown/system ids), also in the drawer and in CSV/PDF; sortable.
- **R4:** Settings actions become icon-only buttons with tooltips *Edit organisation*, *Edit global*, *Reset organisation*, *Reset global*.
- **R5:** a display-preferences provider loads `/api/v1/settings/display` after sign-in and on every organisation switch and refreshes after a settings change. One shared formatter (`formatDate`, `formatDateTime`, dayjs with the bundled UTC/time-zone plugins; `dd/MM/yyyy` → `DD/MM/YYYY` etc.) replaces every `toLocaleString()`; date pickers use the same format; CSV/PDF exports and the PDF "Generated" line follow it.

## 5. Checkpoints

| Checkpoint | Content | End check |
|---|---|---|
| **C1 Backend** | §3 | Full non-incremental build 0/0; complete runtime suite incl. outage tests |
| **C2 Frontend** | §4 | lint, build, `Check-FrontendRules.ps1`; complete runtime suite |
| **C3 Docs** | Checklist items in `docs/phase1_chk.md`, setup notes, `context.md` | Final build + runtime suite |

Each checkpoint: snapshot `%LOCALAPPDATA%\Nexora\snapshots\YOA-pre-NS-Cn-*.zip`, results in §6, then review. Known environmental failures (OR-01..OR-12, wiped audit trail) are reported, not hidden.

## 6. Checkpoint log

| Checkpoint | Date | Result | Notes |
|---|---|---|---|
| C1 Backend | 2026-11-19 | Snapshot `YOA-pre-NS-C1-20261119-203739.zip`. Non-incremental build 0/0. First complete run: 135/149 – besides OR-01..OR-12 (environmental) AU-01 and DT-03 failed because they predate the intended changes (exact grant list now incl. `user_directory`; table search now also matches usernames) – both assertions updated to the new specification; **UR-03 found a defect**: `GET /api/v1/me/avatar` answered 500 because the handler class was named `GetAvatarHandlers` (Wolverine discovers only `…Handler`) – renamed | **Deviation from §3 (R3 backfill):** a broker request/response instead of a gRPC `ListUsers` call – User Administration's gRPC services accept only a forwarded *user* token and answer only for that user, so a background backfill in Audit had no identity to call with. Audit publishes `UserDirectoryResyncRequestedV1` (outbox) when its directory is empty at start-up; User Administration answers with `UserDirectoryEntriesV1` batches of 500. Avatars are in their own table `user_avatars` (not columns on `users`) so user queries never load image bytes. New: `UserAvatar`, `UserAvatars.cs` (`ProfileOptions`, validation, handlers), `UserAvatarRepository`, migration `AddUserAvatars`; `AuditUser`, `UserDirectory.cs`, `UserDirectoryStore`, `UserDirectoryStartupService`, migration `AddUserDirectory` (+ grant); `UserDirectoryResyncRequestedHandler`; contracts `UserDirectoryResyncRequestedV1`, `UserDirectoryEntriesV1`; `GetDisplayPreferences`; gateway route `me-avatar`; `UiRefinements.Tests.ps1` |
| C2 Frontend | 2026-11-19 | Snapshot `YOA-pre-NS-C2-20261119-205629.zip`. `tsc -b` 0, lint 0 problems, build OK, rule check 0 violations (175 files) | Row actions: shared `IconAction` + `RowActions` (stops clicks/keys – also from a Popconfirm portal – reaching the row); Users (`UserRowActions`, `useUserRowActions`, deactivation dialog from the row), Roles (`RoleRowActions`, `useRoleRowActions`; only Copy left in the Details tab), Unit types (Edit/Deactivate/Reactivate icons); removed from the user Security panel. Settings: icon buttons *Edit organisation* (pencil), *Edit global* (globe), *Reset organisation/global* (undo). Audit: *User* column shows the username (display name in the tooltip), sortable; drawer and exports show "Display name (username)". Date format/time zone: `shared/formatting/dateFormat.ts` + `DisplayPreferencesProvider` (loaded per user+organisation, reloaded after a settings change; the data table re-renders on change); every `toLocaleString()` replaced, date pickers and the PDF follow it. Profile: tab **Change profile** with `AvatarEditor` (browser crop/resize to 256 × 256 JPEG), picture in the header and the user drawer (`AvatarImage`, shown as `data:` URL because the production CSP allows `img-src data:` only); `requestBlob` in the HTTP client |
| C3 Docs | 2026-11-19 | Final complete runtime suite incl. outage tests: **138 passed, 11 failed (149)** – only OR-01..OR-12 (environmental: audit trail wiped by the test-data cleanup); **UiRefinements UR-01..UR-06, DataTable DT-01..DT-07, AU-01 all pass** | `docs/phase1_chk.md`: new section **13 UI refinements** (13.1–13.12), clean-up renumbered to 14, steps 2.6, 4.2, 4.6, 6.1, 8.2, 8.4, 8.6, 11.1, 11.4 and 14.2 updated for the row/settings icons and the *Change profile* tab – 134 checkboxes. `Local_Development_Setup.md`: §5 *UI refinements*, `UiRefinements` suite. `context.md` updated |

**Open items:** OR-01..OR-12 pass again only on freshly seeded databases; browser run of `docs/phase1_chk.md` sections 12–13 (deferred to the Phase 1 browser run); Docker route profile still lacks `/api/v1/settings/{everything}` (pre-existing, Docker deferred) – the display endpoint lives under that path.
