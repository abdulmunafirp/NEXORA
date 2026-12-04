# NEXORA — Phase 1 Manual Browser Checklist (full flow)

| Item | Value |
|---|---|
| Purpose | Manual, end-to-end functional check of every Phase 1 screen and flow in the browser, before Phase 1 sign-off |
| Replaces / combines | `Phase1_Sprint3_Browser_Checklist.md` (B1–B15), `Phase1_Sprint4_Browser_Checklist.md` (P1–P15), `Phase1_Sprint5_Browser_Checklist.md` (S1–S25), plus full-flow steps that join them |
| How to start the app | `docs/step.md` |
| Browser | Current Edge or Chrome with DevTools (F12); one **normal** window and one **private/incognito** window |
| Author | admin@nexroa.com |
| Copyright | © 2026 NEXORA |

## How to use this checklist

- Work from top to bottom. Later sections use the users, units and roles created in earlier sections.
- Tick each box (`[x]`) only when the **Expected** result is exactly what you see.
- If a step fails, leave it unticked, write the item number in the **Defect log** at the end and continue where possible.
- Test names use the suffix `01`. If a name already exists from an earlier run, use `02`, `03`, … everywhere instead.
- **Never** paste passwords into this file, tickets or chats. Temporary passwords are shown once on screen; type them in yourself.

---

## 0. Preparation

- [ ] **0.1** RabbitMQ, Redis, all six back-end processes (Identity, Audit, User Administration, Sample, Configuration, Gateway) and the frontend are running (`docs/step.md`, Part B).
  **Expected:** each terminal shows `Now listening on…`; the frontend terminal shows the local URL.
- [ ] **0.2** Open `%LOCALAPPDATA%\Nexora\local-dev\credentials.json` yourself and note where `BootstrapAdminPassword` is (the `admin` password).
  **Expected:** the value is present.
- [ ] **0.3** Open a normal window and a private window side by side. Open DevTools (F12) in the normal window.
  **Expected:** both windows ready.

---

## 1. Sign-in and session security

- [ ] **1.1** Normal window: open <http://localhost:7001>.
  **Expected:** redirected to the **Sign in** page (`/login?returnUrl=%2F`).
- [ ] **1.2** Sign in as `admin` with a **wrong** password.
  **Expected:** exactly **"Invalid username or password."**; no cookie is set (DevTools → Application → Cookies).
- [ ] **1.3** Sign in with an **unknown** username (e.g. `nobody.01`) and any password.
  **Expected:** exactly the same message as 1.2 (no hint that the user does not exist).
- [ ] **1.4** Sign in as `admin` with the right password.
  **Expected:** the **Overview** page; the header shows the organisation switcher (*NEXORA-TRADING*) and the user menu with the admin's name.
- [ ] **1.5** Side menu.
  **Expected:** **Overview** and **Administration** with **Organisations, Users, Roles, Audit log, Settings, Menu configuration**.
- [ ] **1.6** DevTools → **Application → Cookies** (`http://localhost:7001` and `http://localhost:17000`).
  **Expected:** one cookie `__Secure-nexora_rt` with **HttpOnly ✓, Secure ✓, SameSite Strict, Path `/api/auth`**, no Domain.
- [ ] **1.7** DevTools → Application → **Local storage** and **Session storage** for `http://localhost:7001`.
  **Expected:** both **empty** (no token anywhere).
- [ ] **1.8** DevTools → **Network** → the `login` request → **Response**.
  **Expected:** `accessToken`, `tokenType`, `expiresIn` only; **no refresh token** in the body.
- [ ] **1.9** Press **F5**.
  **Expected:** still signed in, no password asked; Network shows `POST /api/auth/refresh` → 200 with request header `X-NEXORA-CSRF: 1`.
- [ ] **1.10** Open a **second tab** with <http://localhost:7001/administration/users>.
  **Expected:** signed in without a password; the user list is shown.
- [ ] **1.11** Close the second tab.
  **Expected:** —

---

## 2. Organisation structure

- [ ] **2.1** **Administration → Organisations** → tab **Hierarchy**.
  **Expected:** tree with *NEXORA-GROUP → NEXORA-HOLDINGS → NEXORA-TRADING* and its units (HQ, DXB, …).
- [ ] **2.2** Select *NEXORA-TRADING*.
  **Expected:** **Details** shows the form (name, legal name, registration number, **Base currency**, address) with **Save changes**, **Add child unit** and **Deactivate**.
- [ ] **2.3** Change the address of *NEXORA-TRADING* → **Save changes**; then change it back.
  **Expected:** "saved" message both times; the value persists after F5.
- [ ] **2.4** On *NEXORA-TRADING* → **Add child unit**.
  **Expected:** the type list offers only the types allowed below a company (e.g. Branch, Department, Warehouse).
- [ ] **2.5** Create a branch: type *Branch*, code `QA-BR01`, name `QA Branch 01` → **Create**.
  **Expected:** `QA-BR01` appears below NEXORA-TRADING (code stored upper-case).
- [ ] **2.6** Select `QA-BR01` → **Add child unit**: type *Department*, code `QA-DP01`, name `QA Department 01` → **Create**.
  **Expected:** `QA-DP01` appears below `QA-BR01`.
- [ ] **2.7** Select `QA-BR01` → **Deactivate** → confirm.
  **Expected:** refused with a message that the unit still has active children; the branch stays *Active*.
- [ ] **2.8** Select `QA-DP01` → **Deactivate** → confirm; then `QA-DP01` → **Reactivate** → confirm.
  **Expected:** *Inactive* tag, then *Active* again.
- [ ] **2.9** Select *NEXORA-HOLDINGS* → **Add child unit**: type *Company*, code `QA-CO01`, name `QA Company 01`, base currency **USD** → **Create**.
  **Expected:** `QA-CO01` appears below NEXORA-HOLDINGS.
- [ ] **2.10** Tab **Unit types**.
  **Expected:** the unit types are listed with **Edit** and **Deactivate** icon buttons in the *Actions* column (hovering shows the name); **New type** is shown.
- [ ] **2.11** Open one type with **Edit**, then close the drawer without saving.
  **Expected:** the drawer shows name, financial-entity switch, sort order and allowed parents; nothing changes.

---

## 3. User onboarding and account administration

- [ ] **3.1** **Administration → Users** → search for `admin`.
  **Expected:** the list filters; `admin` is *Active*, identity *Provisioned*, with a last-login time.
- [ ] **3.2** **New user**: username `qa.user01`, an email, first/last name, organisation *NEXORA-TRADING* (default) → **Create user**.
  **Expected:** the user opens; *Login account* becomes **Ready** within a few seconds (re-open the user if it says *Being created…*).
- [ ] **3.3** Try **New user** again with the same username `qa.user01`.
  **Expected:** refused as a duplicate; no second user.
- [ ] **3.4** `qa.user01` → **Details**: change the phone → **Save changes**.
  **Expected:** saved; the username field is not editable.
- [ ] **3.5** `qa.user01` → **Organisations** tab: assign *NEXORA-TRADING* **and** *QA-CO01* (default NEXORA-TRADING) → **Save assignments**.
  **Expected:** saved; both listed.
- [ ] **3.6** `qa.user01` → **Security** → **Set temporary password** → confirm.
  **Expected:** the password is shown **once** with a copy button and a warning; after **I have copied it** it cannot be shown again.
- [ ] **3.7** **Private window**: open <http://localhost:7001> → sign in as `qa.user01` with the temporary password.
  **Expected:** the **Change your password** page.
- [ ] **3.8** Enter a weak new password (e.g. `abc`).
  **Expected:** the missing rules are listed (12+ characters, upper, lower, digit, special); nothing is saved.
- [ ] **3.9** Enter a valid new password twice → submit.
  **Expected:** signed in; the **Overview** page; the menu shows **Overview** only (no role yet).
- [ ] **3.10** Private window: type <http://localhost:7001/administration/users>.
  **Expected:** **Access denied** page with a way back to Overview.
- [ ] **3.11** Private window: user menu → **Sign out**. Then sign in 5 times as `qa.user01` with a **wrong** password.
  **Expected:** each time "Invalid username or password."
- [ ] **3.12** Now sign in as `qa.user01` with the **right** password.
  **Expected:** still "Invalid username or password." (the account is locked; no hint is given).
- [ ] **3.13** Normal window: `qa.user01` → **Security** (re-open the user).
  **Expected:** *Locked until* shows a time; **Unlock** is enabled.
- [ ] **3.14** **Unlock**. Private window: sign in as `qa.user01` with the right password.
  **Expected:** "Account unlocked." in the normal window; the private window signs in.
- [ ] **3.15** Normal window: `qa.user01` → **Security** → **Revoke sessions** → confirm. Private window: press **F5**.
  **Expected:** "All sessions were revoked."; the private window shows the **Sign in** page.
- [ ] **3.16** Private window: sign in as `qa.user01` again (keep this window signed in for section 4).
  **Expected:** Overview.

---

## 4. Roles and permissions

- [ ] **4.1** Normal window: **Administration → Roles**.
  **Expected:** **System Administrator** with a *System* tag, permissions **All**, at least 1 user, *Active*; **New role** is shown.
- [ ] **4.2** Open **System Administrator**.
  **Expected:** **Details** marked protected and read-only, no **Copy**; its row in the role list has no Deactivate icon; **Permissions** says it holds every active permission (no matrix).
- [ ] **4.3** **New role**: code `QA-VIEWER01`, name `QA viewer 01` → create → **Permissions** tab.
  **Expected:** matrix grouped by module (Administration, Audit, Configuration, Platform, …), each permission with description, key and menu path; nothing ticked.
- [ ] **4.4** Tick **select all** of one module, then **Undo changes**.
  **Expected:** all ticked, then cleared; nothing saved.
- [ ] **4.5** Tick only `admin.user.view` → **Save permissions**; close and reopen the role.
  **Expected:** 1 permission in the list; only `admin.user.view` ticked.
- [ ] **4.6** **Copy** `QA-VIEWER01` as `QA-VIEWER01-COPY` / `QA viewer 01 copy`; then, in the role list, click the copy's **Deactivate** icon (tooltip *Deactivate*) → confirm, and its **Reactivate** icon → confirm.
  **Expected:** the copy has the same single permission; status *Inactive*, then *Active*.
- [ ] **4.7** **Users** → `admin` → **Roles** tab.
  **Expected:** *System Administrator* in *NEXORA-TRADING*; note that your own roles cannot be changed; read-only.
- [ ] **4.8** `qa.user01` → **Roles** tab → organisation *NEXORA-TRADING* → select **QA viewer 01** → **Save roles**.
  **Expected:** saved; the tab lists *QA viewer 01*.
- [ ] **4.9** Private window (`qa.user01`): press **F5**.
  **Expected:** menu **Overview** + **Administration → Users** only.
- [ ] **4.10** Private window: **Users** → open any user.
  **Expected:** list loads without error; no **New user**; Details/Organisations read-only; Security without actions; Roles read-only; no **Data access** tab.
- [ ] **4.11** Private window: type <http://localhost:7001/administration/roles> and <http://localhost:7001/administration/organizations>.
  **Expected:** **Access denied** both times.
- [ ] **4.12** Normal window: `QA-VIEWER01` → Permissions → also tick `admin.role.view` → save. Private window: **F5**.
  **Expected:** **Roles** appears; the Roles page lists roles without **New role**; a role's Details are read-only; Permissions lists keys only (no matrix, no save).
- [ ] **4.13** Normal window: `QA-VIEWER01` → also tick `admin.data-scope.view` → save. Private window: **F5** → Users → open `admin`.
  **Expected:** the **Data access** tab is visible and read-only.

---

## 5. Data access (data scopes)

- [ ] **5.1** Normal window: `qa.user01` → **Data access** → organisation *NEXORA-TRADING*.
  **Expected:** summary "Units: the whole organisation", "Records: All records of these units."; *Whole organisation* selected.
- [ ] **5.2** **Selected units** → tick `QA-BR01` only, keep **Include units below** on, tick **Own records only** → **Save data access**.
  **Expected:** saved; summary lists `QA-BR01` and `QA-DP01`, and "Only records they created."
- [ ] **5.3** Switch **Include units below** off → save.
  **Expected:** summary lists `QA-BR01` only. Switch it on again and save.
- [ ] **5.4** Untick every unit (still *Selected units*) → save.
  **Expected:** "Select at least one unit, or choose the whole organisation."; nothing saved.
- [ ] **5.5** Select `QA-DP01` → deactivate it on the **Organisations** page; back on `qa.user01` → **Data access**.
  **Expected:** the inactive unit is marked and no longer in the effective summary. Reactivate `QA-DP01` afterwards.
- [ ] **5.6** Open your own user `admin` → **Data access**.
  **Expected:** "You cannot change your own data access."; read-only.
- [ ] **5.7** `qa.user01` → **Data access** → choose organisation *QA-CO01*.
  **Expected:** its own summary (whole organisation); changes there are independent of NEXORA-TRADING.

> The effect of data scopes on business records is verified by the automated runtime tests (DS-08..DS-13, EX-09). Phase 1 has no business-record screen to check it in the browser.

---

## 6. Profile and organisation switch

- [ ] **6.1** Normal window: user menu → **My profile** → **Change profile**.
  **Expected:** username, email and organisations read-only (active organisation highlighted, default marked); first/last name and phone editable.
- [ ] **6.2** Change the phone → **Save changes**; press F5.
  **Expected:** saved and still shown after reload.
- [ ] **6.3** Profile → **Login history**.
  **Expected:** recent sign-ins newest first, with result (e.g. *Succeeded*), IP address and browser; paging works.
- [ ] **6.4** Profile → **Change password**: enter a **wrong** current password.
  **Expected:** "The current password is not correct."; still signed in. (Do not change the admin password here, or update `BootstrapAdminPassword` yourself afterwards.)
- [ ] **6.5** Private window (`qa.user01`): header switcher → choose *QA-CO01*.
  **Expected:** the page reloads for QA-CO01; the menu shows **Overview** only (no role there).
- [ ] **6.6** Private window: switch back to *NEXORA-TRADING*.
  **Expected:** the section-4 menu returns. The normal window is unaffected (the switch is per session).
- [ ] **6.7** Private window: user menu → **My profile** → **Change password**: change `qa.user01`'s password to a new valid one.
  **Expected:** "Your password was changed. Other sessions were signed out."; still signed in here.

---

## 7. Audit log

- [ ] **7.1** Normal window: **Administration → Audit log**.
  **Expected:** records of the last 7 days of *NEXORA-TRADING*, newest first.
- [ ] **7.2** In the table header, open the **Category** filter (funnel icon) → choose *Security* → **OK**.
  **Expected:** the sign-in events from sections 1, 3 and 6 for `qa.user01` are there: `auth.login.failed`, `auth.account.locked`, `auth.account.unlocked`, `auth.password.reset`, `auth.password.changed`, `auth.sessions.revoked`, `auth.organization.switched`, `auth.login.succeeded`. As System Administrator you also see records without an organisation (e.g. the unknown-username login from 1.3). The *Access denied* pages in 3.10 / 4.11 are decided in the browser, so they create no audit record; API refusals (`authz.permission.denied`) are verified by the automated runtime tests (AZ-11, EX-08).
- [ ] **7.3** Filter **Action** `admin.user.data-scope-changed` → **Search** → open a record.
  **Expected:** the drawer shows the facts and a **Changes** table: changed fields first, previous value struck through (red), new value green.
- [ ] **7.4** Filter **User**: type 2+ letters of `qa.user01`'s name → select → **Search**.
  **Expected:** only that user's records.
- [ ] **7.5** Choose a date range longer than 93 days → **Search**.
  **Expected:** "At most 93 days per search."; no search runs.
- [ ] **7.6** **Verify integrity** → default range → **Verify**.
  **Expected:** "The hash chain is intact for this range." with the number of records checked.
- [ ] **7.7** Look at the header switcher in the normal window (`admin` is assigned to NEXORA-TRADING only).
  **Expected:** the switcher shows *NEXORA-TRADING* and is disabled (nothing to switch to).

---

## 8. Settings

- [ ] **8.1** **Administration → Settings**.
  **Expected:** one table sorted by **Module** (*General*, *Numbering*, *Security*); each row shows the setting with its description, the effective value, a **Source** tag (*Default* at first), the organisation and global values, and actions.
- [ ] **8.2** `numbering.journal.format` → **Edit organisation** icon (pencil; hovering shows *Edit organisation*) → type `JV-{FY}-{SEQ:2}`.
  **Expected:** "Invalid format: {SEQ:n} needs n between 3 and 10."; example "—"; Save blocked.
- [ ] **8.3** Type `JV/{BRANCH}/{YYYY}{MM}-{SEQ:5}`.
  **Expected:** live example `JV/HQ/202601-00001` → **Save** → source *Organisation*, effective value and example shown.
- [ ] **8.4** Same row → **Reset organisation** icon (undo arrow) → confirm.
  **Expected:** back to `JV-{FY}-{SEQ:6}` with source *Default*.
- [ ] **8.5** `general.date-format` → **Edit organisation** → choose `yyyy-MM-dd` → Save.
  **Expected:** source *Organisation*.
- [ ] **8.6** `general.time-zone` → **Edit global** icon (globe) → pick `Asia/Dubai` → Save.
  **Expected:** the dialog warned that a global value applies to every organisation; source *Global*.
- [ ] **8.7** `security.login-history-retention-days` → **Edit global** → type `10` and click outside the field.
  **Expected:** the field corrects the value to `30` (minimum); type `400` → **Save** → source *Global*.
- [ ] **8.8** Check that `security.login-history-retention-days` has no **Edit organisation**, and the numbering rows have no **Edit global**.
  **Expected:** those actions are not offered ("Not allowed" in the level column).
- [ ] **8.9** Reset everything changed in 8.5–8.7 (**Reset organisation** / **Reset global**).
  **Expected:** all rows back to source *Default*.

---

## 9. Menu configuration

- [ ] **9.1** **Administration → Menu configuration**.
  **Expected:** tree with Overview and Administration (+ its six items). Selecting **Settings** shows title, parent, icon, screen `/administration/settings`, permission `config.setting.view`, sort order.
- [ ] **9.2** **Drag** *Audit log* and drop it **between** *Organisations* and the item above it (above Organisations). Press **F5**.
  **Expected:** "Menu item moved."; after reload the side menu shows *Audit log* first under Administration.
- [ ] **9.3** Select *Audit log* → **Move down** until it is after *Roles* again.
  **Expected:** each click moves it one place; the side menu follows after F5.
- [ ] **9.4** Drag *Administration* onto one of its own children.
  **Expected:** the drop is not allowed (nothing changes).
- [ ] **9.5** Select *Administration* → **Add item**: code `qa.reports01`, title `QA reports 01`, icon of your choice, screen *Users*, permission `admin.user.view` → **Add item**. Press **F5**.
  **Expected:** the item is in the tree under Administration and in the side menu.
- [ ] **9.6** Private window (`qa.user01`, has `admin.user.view`): **F5**.
  **Expected:** *QA reports 01* is visible for this user too.
- [ ] **9.7** Normal window: select *QA reports 01* → change the title to `QA reports 01b` → **Save item**.
  **Expected:** saved; new title in tree and side menu after F5.
- [ ] **9.8** Select *QA reports 01b* → **Deactivate** → confirm. Press F5 in both windows.
  **Expected:** struck through as *Inactive* in the tree; gone from both side menus.

---

## 10. Restricted access and screen permissions

- [ ] **10.1** Private window (`qa.user01`): type <http://localhost:7001/administration/audit-log>, <http://localhost:7001/administration/settings> and <http://localhost:7001/administration/menu>.
  **Expected:** **Access denied** each time.
- [ ] **10.2** Normal window: `QA-VIEWER01` → Permissions → also tick `audit.record.view` and `config.setting.view` → save. Private window: **F5**.
  **Expected:** **Audit log** and **Settings** appear. Settings shows values but **no** Edit/Reset actions.
- [ ] **10.3** Private window: **Audit log**.
  **Expected:** records load; **no** *Verify integrity* button.
- [ ] **10.4** Normal window: `qa.user01` → **Roles** tab → remove *QA viewer 01* → save. Private window: **F5**, then open <http://localhost:7001/administration/users>.
  **Expected:** only **Overview** in the menu; the Users page shows **Access denied**.

---

## 11. Session end and account deactivation

- [ ] **11.1** Normal window: **Users** list → `qa.user01` row → **Deactivate** icon (tooltip *Deactivate*) → enter a reason (10+ characters) → **Deactivate**.
  **Expected:** status *Inactive*, reason shown.
- [ ] **11.2** Private window: press **F5**.
  **Expected:** the **Sign in** page (all sessions ended).
- [ ] **11.3** Private window: sign in as `qa.user01` with the right password.
  **Expected:** "Invalid username or password." (same generic message).
- [ ] **11.4** Normal window: **Users** list → `qa.user01` row → **Reactivate** icon → confirm. Private window: sign in again.
  **Expected:** "User reactivated."; sign-in works.
- [ ] **11.5** Private window: user menu → **Sign out**. Press **F5**.
  **Expected:** the Sign in page; F5 does not restore the session.
- [ ] **11.6** Normal window: open a second tab on <http://localhost:7001>, then in the first tab → user menu → **Sign out**. Click anything in the second tab (or F5).
  **Expected:** the second tab also shows the Sign in page.
- [ ] **11.7** Normal window: sign in as `admin` again, delete the cookie `__Secure-nexora_rt` (DevTools → Application → Cookies), press **F5**.
  **Expected:** the Sign in page (the session cannot be restored without the cookie).
- [ ] **11.8** Sign in as `admin` again and open <http://localhost:7001/no-such-page>.
  **Expected:** a **Not found** page inside the application frame.

---

## 12. Data tables (sorting, searching, filtering, export, fixed header)

Common features of every list (`Phase1_DataTable_Plan.md`). Signed in as `admin` (System Administrator: holds every export permission) unless stated otherwise.

- [ ] **12.1** **Administration → Users** → scroll the page down.
  **Expected:** the column header row stays fixed at the top while the rows scroll; the footer shows e.g. "1–20 of 35" and a page-size choice (10/20/50/100).
- [ ] **12.2** Click the **Username** header twice, then **Last login** once.
  **Expected:** username ascending, then descending (arrow shown); then last login ascending, users without a login last. Each sort starts on page 1.
- [ ] **12.3** **Email** header → search icon → type `qa` → **Search**. Then the **Status** header → funnel → *Active* → **OK**.
  **Expected:** only active users whose email contains `qa`; the search icon is highlighted; **Clear filters** shows a count of 2.
- [ ] **12.4** Type `user01` in the table search box above the table (do not press Enter).
  **Expected:** after a short pause the list narrows to users whose username, name or email contains `user01`. **Clear filters** resets the search box, the email search and the status filter.
- [ ] **12.5** With a filter active: **Export → Export as CSV**, open the file in Excel.
  **Expected:** file `users-<date>-<time>.csv`; same columns and the same rows (all pages, not just the visible one) as the screen; accented characters are correct; message "Export ready."
- [ ] **12.6** **Export → Export as PDF**, open the file.
  **Expected:** landscape A4 with the configured company header on page 1 (section 15), title *Users*, the active filters in words (e.g. "Email contains: qa · Status: Active"), "Generated … by System Administrator", the column header repeated on every page, "Page x of y" and the configured footer ("© 2026 YOA Jewel Designs Pvt Ltd. All rights reserved.").
- [ ] **12.7** **Administration → Audit log** → sort by **Outcome**, filter **Outcome** *Failed*, type `qa.user01` in the table search → export CSV and PDF.
  **Expected:** only failed records mentioning `qa.user01`; both files contain the same rows; the PDF criteria line starts with the date range of the filter bar.
- [ ] **12.8** Audit log: filter **Action** `admin.user.exported` (filter bar) → **Search**.
  **Expected:** one record per user export of 12.5–12.6 (and `audit.records.exported` with action filter `audit.records.exported` for 12.7); the drawer's metadata shows the filters, `rowCount`, `totalCount` and `truncated: false`.
- [ ] **12.9** **Roles**, **Organisations → Unit types** and **Settings**: sort a column, use a column filter (e.g. Status *Active*, Financial entity *Yes*, Source *Default*) and the table search, then export CSV.
  **Expected:** the screen narrows/sorts immediately; each file contains exactly the rows on screen (all pages); the unit-type and settings files have no action column.
- [ ] **12.10** Profile (user menu → **My profile**) → **Login history**: filter **Result** *Succeeded*, sort by **IP address**, export PDF.
  **Expected:** only own successful logins; the export works without any export permission and contains only own rows.
- [ ] **12.11** **Roles** → `QA-VIEWER01` (from section 4) holds `admin.user.view` but no `admin.user.export`. Private window: sign in as `qa.user01` (who holds that role) → **Users**.
  **Expected:** the list, sorting, searching and filters work; there is **no Export** button. (The API itself answers 403 to the export endpoint – checked by the runtime tests, DT-02.)
- [ ] **12.12** Keyboard only: Tab to a user row and press **Enter**; Tab to a column search icon, open it, type and press **Enter**.
  **Expected:** the user drawer opens; the column search is applied.

---

## 13. UI refinements (next_step.md)

Row actions, profile picture, audit user names, settings icons, date format and time zone (`Phase1_NextStep_Plan.md`).

- [ ] **13.1** **Users** list: hover the icons in the *Actions* column of an active and an inactive user.
  **Expected:** icon-only buttons with tooltips *Deactivate* / *Reactivate*; clicking an icon does **not** open the user drawer. The drawer's **Security** tab no longer has Deactivate/Reactivate.
- [ ] **13.2** **Roles** list and **Organisations → Unit types**: the same check.
  **Expected:** icon buttons with tooltips (*Deactivate*, *Reactivate*, *Edit* for unit types); System Administrator has no icon; the role drawer's **Details** tab only offers **Copy**.
- [ ] **13.3** Open the Users list in two windows; deactivate a test user in one, then click its *Deactivate*/*Reactivate* icon in the other without refreshing.
  **Expected:** the second change is refused ("changed by someone else"), the list reloads with the current status.
- [ ] **13.4** User menu → **My profile** → **Change profile** → **Upload picture** → choose a photo (JPEG/PNG/WebP).
  **Expected:** "Your profile picture was updated."; the picture appears on the page and in the header (round, square-cropped). Your name/phone form is below it.
- [ ] **13.5** Try a `.gif` or a renamed text file.
  **Expected:** "Choose a PNG, JPEG or WebP image." (or the server's "not a valid PNG, JPEG or WebP image"); the old picture stays.
- [ ] **13.6** As `admin`, open `qa.user01` in **Users**.
  **Expected:** the drawer shows the user's picture, or initials when none. **Remove** on the profile page brings the initials back in the header.
- [ ] **13.7** **Audit log** → look at the *User* column; hover a name; open a record.
  **Expected:** usernames (not ids); the tooltip shows the display name; the drawer shows "Display name (username) · id"; the CSV/PDF export contains the names. System records without a user still show "—" or the short id.
- [ ] **13.8** Audit log: sort by **User**; type a username in the table search.
  **Expected:** rows ordered by username; the search finds the records that user performed.
- [ ] **13.9** **Settings**: look at the *Actions* column.
  **Expected:** icon-only buttons with tooltips *Edit organisation* (pencil), *Edit global* (globe), *Reset organisation* / *Reset global* (undo arrow).
- [ ] **13.10** Settings → `general.date-format` → **Edit organisation** → `yyyy-MM-dd` → Save. Without reloading, open **Users** and **Audit log**.
  **Expected:** every date/time (Last login, When, the audit date-range picker, CSV/PDF exports and the PDF "Generated" line) uses `2026-11-19 14:05` style. Set it to `MM/dd/yyyy` → dates follow; reset afterwards.
- [ ] **13.11** Settings → `general.time-zone` → **Edit global** → `Asia/Dubai` → Save.
  **Expected:** times are shown in Dubai time (UTC+4) everywhere; reset to the default afterwards.
- [ ] **13.12** Private window: sign in as `qa.user01` (no settings permission) → Profile → Login history.
  **Expected:** dates follow the organisation's format too (the display preferences need no permission).

---

## 14. Data-model standardisation (next_step.md 2026-11-21)

Boolean `active` flag, system-defined user, codes stored as typed, reusable addresses (`Phase1_NextStep2_Plan.md`).

- [ ] **14.1** **Users** list → *Status* column: filter *Inactive*, then *Active*; sort by Status. In DevTools → Network, look at the list request and response.
  **Expected:** Active / Inactive tags as before and the filter works; the request uses `active=false` / `active=true`; each row has `"active": true|false` and no `status`.
- [ ] **14.2** **Roles** list and **Organisations → Unit types**: the same Status filter and sort; export the roles as CSV.
  **Expected:** the filter and sort work; the CSV *Status* column reads `Active` / `Inactive`.
- [ ] **14.3** **Organisations**: deactivate and reactivate `QA-DP01`; open the matching **Audit log** records.
  **Expected:** the Status tag changes each time; the records' previous / new values show `active` `true → false` and back (records written before 2026-11-21 still show `status`).
- [ ] **14.4** **Users** → open `admin`; check the response of the user request in DevTools.
  **Expected:** `"systemDefined": true` and no `isSystemBootstrap`.
- [ ] **14.5** **Menu configuration** → add an item under Administration with code `QA.Reports.Upper01` (with upper-case letters) → Save; then try another item with code `qa.reports.upper01`.
  **Expected:** the first is accepted and shown exactly as typed; the second is refused ("already exists").
- [ ] **14.6** **Organisations** → add a unit under `QA-CO01` with code `Qa-Mixed01`; then try `QA-MIXED01` under the same parent. **Roles** → create `Qa_Mixed01`, then try `QA_MIXED01`. **Unit types** → the code field also keeps what you type.
  **Expected:** codes are kept exactly as typed (never upper-cased); the same code in another letter case is refused ("already exists").
- [ ] **14.7** **Organisations** → select `QA-CO01` → *Addresses* → **Add address** → type *Registered*, line 1, city, country `ae` → **Save changes**; reload the page.
  **Expected:** "Organisation unit saved."; the address is still there after the reload with country `AE`.
- [ ] **14.8** Add a *Billing* address; open the type list of the new entry; then **Add address** until every type is used; remove the Billing address → Save.
  **Expected:** a type already used by another entry is disabled in the list; **Add address** is disabled when all four types are used; after saving only the Registered address remains.
- [ ] **14.9** Registered address: move the text of *Address line 2* into *City* (line 2 empty) → Save → reload.
  **Expected:** the change is saved (City filled, line 2 empty).
- [ ] **14.10** **Add unit** under `QA-CO01` and add an address in the create dialog.
  **Expected:** the new unit's details show the address.
- [ ] **14.11** Open `QA-CO01` in two windows; change the address in both; save the first, then the second.
  **Expected:** the second save is refused ("changed by someone else") and reloads the current data.
- [ ] **14.12** **Audit log** → the organisation update from 14.9.
  **Expected:** previous / new values contain `addresses` with every field (type, lines, city, region, postal code, country).

---

## 15. PDF exports (configurable, next_step.md 2026-11-21)

Company header, page layout and per-export settings from `App/public/config/pdf-settings.json` (`docs/implementation/Pdf_Export_Configuration.md`). Restore the original file after 15.6–15.8.

- [ ] **15.1** **Users** → *Export* → **Export as PDF**; open the file.
  **Expected:** A4 landscape. Page 1 starts with the full-width beige patterned band: YOA logo left, gold leaf top right, company name, address, phone and email right, `GSTIN : 32AACCY0122C1Z6` between them. Below it: *Users*, the criteria, "Generated … by …", then the table.
- [ ] **15.2** Same file, page 2 and later.
  **Expected:** no header band; the table continues at the normal top margin with the column header row repeated; footer "© 2026 YOA Jewel Designs Pvt Ltd. All rights reserved." and "Page x of y" on every page.
- [ ] **15.3** Export a PDF from **Roles**, **Organisations → Unit types**, **Audit log**, **Settings** and **My profile → Login history**.
  **Expected:** every file has the same header on page 1 only and the same layout and footer; the table content (columns, filters in the criteria line, zebra rows) is unchanged from before.
- [ ] **15.4** Export with a filter set (e.g. Users, Status *Inactive*).
  **Expected:** the criteria line shows the filter; content matches the screen.
- [ ] **15.5** Export a long list (more than one page, e.g. Audit log for 30 days).
  **Expected:** long values (emails, ids) wrap inside their cells instead of running past the page edge.
- [ ] **15.6** In `pdf-settings.json` set `"page": { "size": "A5", "orientation": "portrait", … }` and `"header": { …, "layout": "centered" }`; reload the browser; export Users.
  **Expected:** A5 portrait; logo centred at the top of the band with the details in centred lines below; the table fits the page width (smaller text, values wrap).
- [ ] **15.7** Restore the file, then add `"exports": { "roles": { "page": { "orientation": "portrait" } } }`; reload; export Roles and Users.
  **Expected:** Roles is portrait, Users stays landscape (per-export override).
- [ ] **15.8** Set `"header": { "visible": false, … }`; reload; export Users. Then rename the file temporarily (e.g. `pdf-settings.off`); reload; export again.
  **Expected:** without the header, the company name appears above the title; without the file, the PDF looks as before this feature (spaced "NEXORA" above the title, A4 landscape) and the export still works. Restore the original file and reload.

---

## 16. Clean-up

- [ ] **16.1** `qa.user01` → **Data access** (NEXORA-TRADING) → *Whole organisation*, untick Own records → save.
- [ ] **16.2** `qa.user01` → **Organisations** → remove *QA-CO01* → save; then, in the **Users** list, the **Deactivate** icon of `qa.user01` (reason "Phase 1 browser check done").
- [ ] **16.3** **Roles** → deactivate `QA-VIEWER01`, `QA-VIEWER01-COPY` and `Qa_Mixed01`.
- [ ] **16.4** **Organisations** → deactivate `Qa-Mixed01` and the unit from 14.10, then `QA-DP01`, then `QA-BR01`, then `QA-CO01`.
- [ ] **16.5** **Settings** → every row back to source *Default* (section 8.9).
- [ ] **16.6** **Menu configuration** → *QA reports 01b* and `QA.Reports.Upper01` stay inactive (deactivate the latter); the Administration order is Organisations, Users, Roles, Audit log, Settings, Menu configuration.
- [ ] **16.7** `App/public/config/pdf-settings.json` is the original file (section 15).

---

## Defect log

| Item # | What happened (actual result) | Screenshot / note | Fixed in | Re-tested |
|---|---|---|---|---|
| | | | | |

## Sign-off

| Item | Value |
|---|---|
| Tested by | |
| Date | |
| Browser and version | |
| Result | ☐ All items passed  ☐ Passed with defects listed above |

---

© 2026 NEXORA
