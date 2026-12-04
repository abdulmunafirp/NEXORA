# Phase 1 – Sprint 5 Browser Checklist (data access, settings, audit, menu, profile)

| Item | Value |
|---|---|
| Purpose | Manual check of what the runtime suite cannot see: the organisation switcher, the profile page, the user's Data access tab, the Audit log, the Settings screen and the Menu configuration screen (incl. drag-and-drop) |
| Sprint files | `DataAccessScopes.md` §1.4 · `ConfigurationSettings.md` §1.3 · `AuditTrail.md` §1.5 · `UserManagement.md` §1.6 · `IdentityAndAuthentication.md` §1.12–§1.13 · `RolePermissionManagement.md` §1.2 |
| Browser | A current Chromium-based browser (Edge or Chrome); one normal window and one private/incognito window |
| Author | admin@nexroa.com |
| Copyright | © 2026 NEXORA |

## Before you start

The services (including Configuration on 7141/7142), the gateway and the frontend dev server are started for you (or see `Local_Development_Setup.md` §5).

- Frontend: <http://localhost:7001>
- Administrator: username `admin`; the password is `BootstrapAdminPassword` in `%LOCALAPPDATA%\Nexora\local-dev\credentials.json`. Open the file yourself; do not paste the password anywhere else.
- Restricted user: `qa.browser` from the Sprint 3/4 checklists, with the password you chose there (set a temporary password again if needed, Sprint 3 B8–B10).
- The browser loads permissions at sign-in, on reload (F5) and after an organisation switch.

## Steps

| # | Step | Expected result | Result |
|---|---|---|---|
| S1 | Normal window: sign in as `admin` | Menu **Administration** now also lists **Audit log**, **Settings** and **Menu configuration**. The header shows the organisation switcher with *NEXORA-TRADING* | |
| S2 | **Administration → Organisations**: create a company `QA-CO2` (type Company, parent *NEXORA-HOLDINGS*, currency USD). **Users** → `qa.browser` → **Organisations** tab: assign *NEXORA-TRADING* and *QA-CO2* (default NEXORA-TRADING) → save | Saved; both organisations listed | |
| S3 | Open `qa.browser` → **Data access** tab, organisation *NEXORA-TRADING* | Summary "Units: the whole organisation", "Records: all records"; *Whole organisation* selected | |
| S4 | Choose **Selected units** → tick *HQ* only, leave "Include units below" on, tick **Own records only** → **Save data access** | Saved. The summary lists HQ and the units below it, and "Only records they created" | |
| S5 | Untick everything below *Selected units* and save | Error "Select at least one unit…" next to the tree; nothing saved | |
| S6 | Open your own user (`admin`) → **Data access** | Note "You cannot change your own data access"; form read-only | |
| S7 | Header: user menu → **My profile** → **Details**: change the phone number → **Save changes** | Saved. Username, email and organisations are read-only; the active organisation tag is highlighted | |
| S8 | Profile → **Login history** | Your recent sign-ins (newest first) with result, IP address and browser; paging works | |
| S9 | Profile → **Change password**: enter a wrong current password | Error message; you stay signed in. (Optionally change it for real; then update `BootstrapAdminPassword` in `credentials.json` yourself, because the test runner signs in with it) | |
| S10 | **Private window**: sign in as `qa.browser`. Use the header switcher: choose *QA-CO2* | The page reloads for *QA-CO2*; the menu shows what `qa.browser` may do there (only **Overview** unless a role was granted in QA-CO2). Switch back to *NEXORA-TRADING*: the Sprint 4 menu returns. The normal window is unaffected (per session) | |
| S11 | Normal window: **Administration → Audit log** | Records of the last 7 days of *NEXORA-TRADING*, newest first, including your data-access change from S4 | |
| S12 | Filter: category *UserAdministration*, action `admin.user.data-scope-changed` → **Search**; open the record | The drawer shows the record facts and a **Changes** table: changed fields first and highlighted (previous struck through, new in green) | |
| S13 | Choose a date range longer than 93 days → **Search** | Error "At most 93 days per search."; no request sent | |
| S14 | Filter **User**: type 2+ letters of `qa.browser`'s name, select it → **Search** | Only that user's records (e.g. the organisation switch from S10) | |
| S15 | **Verify integrity** → default range → **Verify** | "The hash chain is intact for this range." with the number of records checked | |
| S16 | **Administration → Settings** | Cards *General*, *Numbering*, *Security*. Each row: effective value with a source tag (*Default* at first), organisation and global value, actions | |
| S17 | `numbering.journal.format` → **Edit organisation**: type `JV-{FY}-{SEQ:2}` | Error "{SEQ:n} needs n between 3 and 10"; example "—". Change to `JV/{BRANCH}/{YYYY}{MM}-{SEQ:5}`: example `JV/HQ/202601-00001` → **Save** | |
| S18 | Same row after saving | Effective value is the new format with source *Organisation* and the example number; **Reset organisation** → confirm → back to the default `JV-{FY}-{SEQ:6}` with source *Default* | |
| S19 | `general.time-zone` → **Edit global** → pick `Asia/Dubai` from the list → Save | Source *Global*; a warning in the dialog said the global value applies to every organisation. Reset it afterwards | |
| S20 | **Administration → Menu configuration** | Tree with Overview and Administration (+ its six items). Select **Settings**: the form shows title, parent, icon, screen `/administration/settings`, permission `config.setting.view`, sort order | |
| S21 | **Drag** *Audit log* above *Organisations* (drop between the two). Then press **F5** | Message "Menu item moved."; after the reload the side menu shows Audit log first under Administration. Use **Move down** on *Audit log* until it is back after *Roles* | |
| S22 | Drag *Administration* onto one of its own children | The drop is refused (nothing happens) | |
| S23 | **Add item** with *Administration* selected: code `qa.reports`, title `QA reports`, screen *Users*, permission `admin.user.view` → Add. Then select it → **Deactivate** (confirm) | The item appears under Administration and in the side menu after F5; after deactivation it is struck through in the tree and gone from the side menu | |
| S24 | Private window (`qa.browser`, NEXORA-TRADING): type <http://localhost:7001/administration/audit-log>, <http://localhost:7001/administration/settings> and <http://localhost:7001/administration/menu> | **Access denied** each time (no audit, settings or menu permission) | |
| S25 | Normal window: clean-up – `qa.browser` → **Data access** → *Whole organisation*, untick Own records → save; remove *QA-CO2* from its organisations | Saved | |

## Results

**Deferred (user, 2026-11-18):** run together with the Sprint 3/4 checks after Phase 1 is complete. Until then these screens are covered by lint, build, the frontend rule check and the runtime suite (incl. `Phase1Exit`).

---

© 2026 NEXORA
