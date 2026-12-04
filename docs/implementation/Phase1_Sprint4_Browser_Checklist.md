# Phase 1 – Sprint 4 Browser Checklist (permissions)

| Item | Value |
|---|---|
| Purpose | Manual check of what the runtime suite cannot see: menus and actions per role, the Access denied page for a restricted user, the Roles screen, the permission matrix and the user's Roles tab |
| Sprint files | `RolePermissionManagement.md` §1.2–§1.6 · `UserManagement.md` §1.6 · `IdentityAndAuthentication.md` §1.7 |
| Browser | A current Chromium-based browser (Edge or Chrome); one normal window and one private/incognito window |
| Author | admin@nexroa.com |
| Copyright | © 2026 NEXORA |

## Before you start

The services, the gateway and the frontend dev server are started for you (or see `Local_Development_Setup.md` §5).

- Frontend: <http://localhost:7001>
- Administrator: username `admin`; the password is `BootstrapAdminPassword` in `%LOCALAPPDATA%\Nexora\local-dev\credentials.json`. Open the file yourself; do not paste the password anywhere else.
- Restricted user: `qa.browser` from the Sprint 3 checklist (B8–B10), with the password you chose there. If it no longer exists or you forgot the password, create it again or set a temporary password as in Sprint 3 B8–B10.
- The browser loads permissions at sign-in and on reload (F5). After changing a role in the normal window, press **F5** in the private window. The API applies the change on its next request either way.

## Steps

| # | Step | Expected result | Result |
|---|---|---|---|
| P1 | Normal window: sign in as `admin` | Menu: **Overview** and **Administration** with **Organisations**, **Users** and **Roles** | |
| P2 | **Administration → Roles** | The list shows **System Administrator** with a *System* tag, permissions **All**, at least 1 user, *Active*. **New role** is shown | |
| P3 | Open **System Administrator** | **Details**: marked protected, read-only, no **Copy** and no **Deactivate**. **Permissions**: "holds every active permission", no matrix to edit | |
| P4 | **New role**: code `QA-VIEWER`, name `QA user viewer` → create; open its **Permissions** tab | The matrix is grouped by module (Administration, Audit, Platform, …), each permission with its description, key and menu path; nothing is selected | |
| P5 | Tick **select all** of one module, then **Undo changes** | All of that module's permissions are ticked, then cleared again; nothing is saved | |
| P6 | Tick only `admin.user.view` (Users – view) → **Save permissions**; close and reopen the role | The role shows 1 permission in the list; after reopening, only `admin.user.view` is ticked | |
| P7 | **Copy** `QA-VIEWER` as `QA-VIEWER-COPY` / `QA viewer copy`; then **Deactivate** the copy (confirm) and **Reactivate** it | The copy has the same single permission. Status changes to *Inactive* and back to *Active* | |
| P8 | **Administration → Users** → open `admin` → **Roles** tab | *System Administrator* in *NEXORA-TRADING*; a note that your own roles cannot be changed; nothing editable | |
| P9 | Open `qa.browser` → **Roles** tab → organisation *NEXORA-TRADING* → select **QA user viewer** → save | Saved; the tab lists *QA user viewer* | |
| P10 | **Private window**: sign in as `qa.browser` | Menu: **Overview** and **Administration** with **Users** only (no Organisations, no Roles) | |
| P11 | Private window: **Administration → Users** → open any user | The list loads without an error message. No **New user**; the Details and Organisations forms are read-only; the Security tab has no actions; the Roles tab is read-only | |
| P12 | Private window: type <http://localhost:7001/administration/roles> and then <http://localhost:7001/administration/organizations> into the address bar | **Access denied** both times, with a way back to Overview | |
| P13 | Normal window: open `QA-VIEWER` → Permissions → also tick `admin.role.view` → save. Private window: press **F5** | **Roles** appears in the menu. The Roles page lists the roles but has no **New role**. In a role, Details is read-only with no Copy/Deactivate, and the Permissions tab lists the role's permission keys (no matrix, no save: `qa.browser` may not view the permission catalogue) | |
| P14 | Normal window: `qa.browser` → Roles tab → remove **QA user viewer** → save. Private window: press **F5**, then open <http://localhost:7001/administration/users> | Only **Overview** in the menu; the Users page shows **Access denied** | |
| P15 | Normal window: **Roles** → deactivate `QA-VIEWER` and `QA-VIEWER-COPY` (clean-up) | Both *Inactive*; System Administrator unchanged | |

## Results

**Deferred (user, 2026-11-18):** run together with the other browser checks after Phase 1 is complete. Until then the Sprint 4 screens are covered by lint, build, the frontend rule check and the runtime suite only. Later sprints may change these screens; adjust the steps before the run if needed.

---

© 2026 NEXORA
