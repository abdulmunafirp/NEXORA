# Password Self-Service Reset

| Item | Value |
|---|---|
| Phase / checkpoint | 3 – **C8** (Sprint 15: forgot-password and reset-password by email; work package 3.10) |
| Status | **Approved 2026-11-28 (G1-C8); built and closed 2026-11-28 (G3-C8 approved)** (with `docs/implementation/Phase3_C8_Task_Plan.md` §7 decisions R1–R12 and cross-service items E-C8-1..4) |
| Services | **Identity** (email projection, reset tokens, endpoints); Notification (sends the email – type `identity.password-reset`, C7); User Administration (`UserDirectory.ListContacts` for the email backfill, C7); Gateway (rate limits); App (public pages) |
| Depends on | `IdentityAndAuthentication.md` (credentials, password policy and history, lockout, sessions, audit), `Notifications.md` (`NotificationRequestedV1`, mandatory security type, Pickup folder) |
| Decisions | P3-Q17 (username **or** email, always 202, 30-minute single-use hashed token, sessions revoked, Identity stores the email from user events) |
| Author | admin@nexroa.com |
| Copyright | © 2026 NEXORA |

---

## 1. Behaviour

### 1.1 Email in Identity

`identity_users.email` (lower-cased, trimmed) from `UserCreatedV1` / `UserUpdatedV1` (both carry the address). Users
provisioned before C8 are filled once from User Administration `UserDirectory.ListContacts` (R4). User Administration
keeps addresses unique, so an address identifies at most one user.

### 1.2 Forgot password – `POST /api/auth/password/forgot` (anonymous)

Body `{ "usernameOrEmail": "…" }`. The answer is **always 202** with the same message ("If the account exists, an
email with a reset link has been sent."), and never before `Identity:PasswordReset:MinimumResponseMilliseconds` (R3), so
neither the status, the body nor the timing tells whether an account exists. An email is requested only when all hold:

1. the value matches one user by username (case-insensitive) or by email;
2. the user is **active**, has a password and is **not locked** (R5);
3. the user asked fewer than `Identity:PasswordReset:MaxRequestsPerHour` (3) resets in the last hour (R6).

Then Identity creates a token (32 random bytes, base64url), stores only its **SHA-256 hash** with `expires_at = now +
Identity:PasswordReset:TokenMinutes` (30, R2), invalidates the user's earlier unused tokens, and publishes
`NotificationRequestedV1` (type `identity.password-reset`, recipient the user, no company, model `userName`,
`resetLink` = `Identity:PasswordReset:ResetUrl` + `?token=…`, `expiresMinutes`) through the outbox in the same
transaction. Every request is audited (`auth.password.reset-requested`, outcome and reason – `sent`, `unknown`,
`inactive`, `locked`, `no_password`, `throttled`; the typed value is masked) and stored in `login_attempts`.

### 1.3 Reset password – `POST /api/auth/password/reset` (anonymous)

Body `{ "token", "newPassword", "confirmPassword" }`.

- The token's hash must exist, be unused, not invalidated, not expired, and its user active → otherwise **400
  `password_reset.invalid_token`** (one message for every case; audited with the reason).
- The new password must pass the policy, the confirmation and the "not one of the last N passwords" rule → 400 with
  the same `password.*` codes as change-password; the token stays usable until it expires (R7).
- Success: the password is stored (`must_change_password = false`), lockout and failure counter cleared, the token
  marked used, **every session of the user revoked** (reason `PasswordReset`), audit `auth.password.reset`, and a
  confirmation email requested (`identity.password-changed`, R9). The user signs in on the login page – no automatic
  sign-in (R8).

### 1.4 Protection

| Threat | Measure |
|---|---|
| Account enumeration | Uniform 202, body and minimum duration; no email for unknown / inactive / locked users |
| Flooding a mailbox | Gateway limits per client (`/api/auth/password/forgot` 5 per 60 s, `/reset` 10 per 60 s, R6) and the per-account hourly cap |
| Token theft | 256-bit random token, only its SHA-256 hash stored, 30 minutes, single use, earlier tokens invalidated, all sessions revoked after use |
| Token leakage | Tokens never logged or audited; the reset email's stored body is redacted in the Notification service once sent (R10, E-C8-2) |
| Guessing | The reset endpoint is rate limited; tokens are not guessable |

---

## 2. Screens

- **Login page:** "Forgot password?" link below the password field.
- **`/forgot-password`** (public, same layout as login): username or email, Send; always shows the neutral message
  and a "Back to sign in" link.
- **`/reset-password?token=…`** (public): new password and confirmation with the policy hints of change-password;
  success → message and "Sign in"; an invalid or expired link → message with "Request a new link". The token is read
  from the URL once, kept in memory and removed from the address bar (`history.replaceState`).

---

## 3. Settings

Technical (`appsettings.json`, section `Identity:PasswordReset`, R2): `TokenMinutes` 30, `MaxRequestsPerHour` 3,
`MinimumResponseMilliseconds` 400, `ResetUrl` (absolute; `http://localhost:7001/reset-password` in Development).
Gateway `RateLimiting:Routes` for the two paths.

---

## 4. Acceptance criteria

| # | Criterion |
|---|---|
| PR-AC1 | A known active user (by username or email) receives one email with a working link; unknown, inactive and locked accounts receive nothing; every answer is the same 202 |
| PR-AC2 | The link works once, within 30 minutes; a newer request invalidates older links |
| PR-AC3 | Reset honours the password policy and history; after success the old password fails, the new one works, lockout is cleared and every session is revoked |
| PR-AC4 | Requests are limited per client and per account; tokens are stored hashed and never appear in logs, audit or the email log |
| PR-AC5 | Every request and reset is audited; the user is told by email that the password was changed |

## 5. As built in C8 (2026-11-28; `Phase3_C8_Task_Plan.md` §10)

- Implemented as specified in §1–§4. The reset token is claimed atomically before the password is saved, so of two
  concurrent resets with one link exactly one succeeds. Security emails (reset and confirmation) are company-less and
  their stored bodies are replaced by `[redacted]` once sent, failed or suppressed.
- Development: the reset page is `http://localhost:7001/reset-password`; reset emails land in the Pickup folder
  (`%LOCALAPPDATA%\Nexora\local-dev\mail-pickup`).

## CLAUDE **Important**
- Show the execution task plan (`Phase3_C8_Task_Plan.md`) before changing existing code; Notification, User
  Administration, Gateway and Contracts changes need their own approval (E-C8-1..4).
- Never log, audit or return a reset token; store only its hash. No unit tests; runtime suite `PasswordReset.Tests.ps1`.

© 2026 NEXORA. All rights reserved.
