# Phase 1 – Sprint 3 Browser Checklist (S3-Q2)

| Item | Value |
|---|---|
| Purpose | Manual check of the browser behaviour that the runtime suite cannot see: cookie attributes, nothing in browser storage, silent session restore, tabs, sign-out, forced password change, admin screens |
| Sprint files | `IdentityAndAuthentication.md` §1.5, §1.7, §1.13, §2 "Browser and cookie" · `UserManagement.md` §1.4, §1.6 · `OrganizationManagement.md` §1.4 |
| Browser | A current Chromium-based browser (Edge or Chrome) with DevTools |
| Author | admin@nexroa.com |
| Copyright | © 2026 NEXORA |

## Before you start

The services, the gateway and the frontend dev server are started for you (or see `Local_Development_Setup.md` §5).

- Frontend: <http://localhost:7001>
- Administrator: username `admin`; the password is the value of `BootstrapAdminPassword` in `%LOCALAPPDATA%\Nexora\local-dev\credentials.json` (set by the runtime test runner). Open the file yourself; do not paste the password anywhere else.

## Steps

| # | Step | Expected result | Result |
|---|---|---|---|
| B1 | Open <http://localhost:7001> | Redirected to the **Sign in** page (`/login?returnUrl=%2F`) | |
| B2 | Sign in with `admin` and a wrong password; then with an unknown username | Both times exactly **"Invalid username or password."**; no cookie is set | |
| B3 | Sign in as `admin` with the right password | The **Overview** page; the header shows *System Administrator* with a user menu | |
| B4 | DevTools → **Application** → Cookies → `http://localhost:7001` **and** `http://localhost:17000` | One cookie `__Secure-nexora_rt` (on localhost) with **HttpOnly ✓**, **Secure ✓**, **SameSite Strict**, **Path `/api/auth`**, no Domain | |
| B5 | DevTools → Application → **Local storage** and **Session storage** for `http://localhost:7001`; DevTools → **Network** → the `login` request → Response | Both storages are **empty**; the response body has `accessToken`, `tokenType`, `expiresIn` and **no refresh token** | |
| B6 | Press **F5** | Still signed in (no password asked). Network shows `POST /api/auth/refresh` → 200 with the request header `X-NEXORA-CSRF: 1` | |
| B7 | Open a **second tab** with <http://localhost:7001/administration/users> | Signed in without a password; the user list is shown | |
| B8 | **Administration → Users → New user**: e.g. username `qa.browser`, your test email, names, organisation *NEXORA-TRADING* as default → **Create user** | The user opens; *Login account* becomes **Ready** (reload the drawer after a few seconds if it says *Being created…*) | |
| B9 | In that user's **Security** tab → **Set temporary password** → confirm | The password is shown **once** with a copy button and the warning; after **I have copied it** it cannot be shown again | |
| B10 | Open a **private/incognito window** → <http://localhost:7001> → sign in as `qa.browser` with the temporary password | The **Change your password** page. A weak new password lists the missing rules; a valid one (12+ characters, upper, lower, digit, special) signs you in to Overview | |
| B11 | Main window: **Administration → Organisations** → select *NEXORA-TRADING* in the tree; open the **Unit types** tab | Details form with *Base currency*; **Add child unit** offers only the allowed types; the unit types are listed | |
| B12 | User menu → **Change password** → enter a wrong current password | "The current password is not correct." (do not change the admin password here, or update `credentials.json` yourself) | |
| B13 | User menu → **Sign out** | Sign-in page. The **second tab** also shows the sign-in page on its next action or reload; F5 does not restore the session | |
| B14 | Sign in again, delete `__Secure-nexora_rt` in DevTools (Application → Cookies), press **F5** | Sign-in page (the session cannot be restored without the cookie) | |
| B15 | Open <http://localhost:7001/access-denied> | The **Access denied** page (real permission checks arrive in Sprint 4) | |

## Results

**2026-11-18: all steps B1–B15 passed** (run by the user; recorded in `Phase1_Sprint3_Plan.md` §5a, C5).

---

© 2026 NEXORA
