# Phase 3 – Checkpoint C8 Execution Task Plan: Self-Service Password Reset

| Item | Value |
|---|---|
| Checkpoint | Phase 3, Sprint 15, **C8** |
| Status | **G1-C8 APPROVED 2026-11-28** ("C8 approved all recommendations": R1–R12 as recommended, E-C8-1..4 approved) – implemented 2026-11-28 (§10), **G3-C8 APPROVED 2026-11-28 – C8 closed** (deviations D-C8-1..4 accepted). Gates: **G1-C8** (this plan, `docs/sprints/PasswordSelfServiceReset.md`, decisions R1–R12 of §7 and the cross-service items E-C8-1..4), **G3-C8** (review of the result) |
| Specification | `docs/sprints/PasswordSelfServiceReset.md` (new, draft) |
| Depends on | C7 (Notification service, type `identity.password-reset`, `UserDirectory.ListContacts`); Phase 1 Identity (credentials, policy, history, lockout, sessions, audit, gateway rate limits) |
| Scope | Identity: email projection and backfill, `password_reset_tokens`, `POST /api/auth/password/forgot` and `/reset`, audit, login history; App: `/forgot-password`, `/reset-password`, link on the login page; runtime suite `PasswordReset.Tests.ps1`. **Not in C8:** administrator temporary passwords (unchanged), MFA, other channels than email |
| Author | admin@nexroa.com · © 2026 NEXORA |

---

## 0. Starting point (verified 2026-11-28, read-only)

| # | Fact | Consequence |
|---|---|---|
| F1 | `identity_users` has no email; `UserCreatedV1` / `UserUpdatedV1` carry it; the resync event `UserDirectoryEntriesV1` does not | Email column fed by the two events; existing users need a backfill (R4) |
| F2 | User Administration keeps email addresses unique (`user.email_duplicate`) | An address finds at most one user |
| F3 | `AuthenticationService` already has the policy check, the "last N passwords" rule, `StoreNewPasswordAsync`, session revocation, `login_attempts` and audit (`AuthAuditActions`); session revoke reason `PasswordReset` already exists in the schema | Reset reuses them; no change to login or change-password behaviour |
| F4 | Identity has **no settings provider** and answers these endpoints anonymously (no bearer to forward to Configuration) | Token lifetime and limits as technical settings, not Configuration settings (R2) |
| F5 | Gateway route `/api/auth/{everything}` (POST) already forwards to Identity; per-path limits exist for `/api/auth/login` and `/change-password` (`Gateway:RateLimiting:Routes`) | Two new limit entries, no new route |
| F6 | Notification (C7) has the mandatory, email-only type `identity.password-reset` (model `userName`, `resetLink`, `expiresMinutes`), resolves the address from its contacts and stores rendered bodies in `email_messages` | No new sender; the stored body would contain the link until redacted (R10) |
| F7 | Identity issues service tokens itself (`ServiceTokenIssuer`); it has no client of its own | The backfill uses a token issued in-process for a new client `nexora-identity` (R4, E-C8-3) |

## 1. Deliverables

1. Identity: migration `PasswordReset` (`identity_users.email` + index, `password_reset_tokens`), email projection,
   `ContactBackfillWorker`, `PasswordResetService` (forgot, reset), endpoints, audit / login history, options.
2. Notification (E-C8-1, E-C8-2): type `identity.password-changed` and body redaction of sent security emails.
3. Identity client `nexora-identity` (E-C8-3); gateway limits (E-C8-4).
4. App: forgot / reset pages, login link, service calls, help text on the login page.
5. `PasswordReset.Tests.ps1` (PR-00..), docs (sprint §5 as built, database design §7, overview, context).

## 2. Design

### 2.1 Data (`nexora_identity`, schema `identity`)

| Change | Content |
|---|---|
| `identity_users.email` | `varchar(320)`, nullable, lower-cased; index `ix_identity_users_email` (not unique – User Administration owns uniqueness; a second match is treated as no match) |
| `password_reset_tokens` (new) | `id` (UUID v7), `user_id`, `token_hash` (`char(64)`, SHA-256 hex, unique), `created_at`, `expires_at`, `used_at`, `invalidated_at`, `client_ip` (hashed like login history) – index (`user_id`, `created_at`) for the hourly cap; rows older than 7 days removed by `IdentityCleanupService` |

### 2.2 Forgot

`PasswordResetService.RequestAsync(value)`: start a stopwatch → find by username, else by email → checks (active,
password, not locked, hourly cap) → if allowed: invalidate open tokens, insert the new hash, publish
`NotificationRequestedV1` (outbox) → audit + `login_attempts` (`PasswordResetRequested` with the reason) → commit →
wait until `MinimumResponseMilliseconds` have passed → 202. Exceptions after the checks are logged and still answer
202 (no information leak); the outbox guarantees the email is requested if and only if the token was stored.

### 2.3 Reset

`PasswordResetService.ResetAsync(token, new, confirm)`: hash → load token with its user and credential under the row
lock (`FOR UPDATE`, so two concurrent resets cannot both succeed) → validity → policy / confirmation / history (the
current password counts as one of the last N) → `credential.ChangePassword` + `Unlock` → token `used_at` → revoke all
sessions (`PasswordReset`) → audit `auth.password.reset` → `NotificationRequestedV1` `identity.password-changed` →
commit → 200 `{ "message": "Your password was changed. Sign in with the new password." }`.

### 2.4 Email backfill (R4)

`ContactBackfillWorker` (Identity): at start-up, while any active user has no email, pages through
`UserDirectory.ListContacts` with a token from `ServiceTokenIssuer` for client `nexora-identity`
(`admin.directory.resolve`) and sets the missing addresses (an event newer than the read wins – `email_set_at`
not needed: events only arrive later than the read or carry the same address). User Administration unavailable →
retried every `Identity:PasswordReset:BackfillRetrySeconds` (60).

### 2.5 Notification (E-C8-1, E-C8-2)

- Catalogue: `identity.password-changed` (Security, Email only, mandatory; model `userName`, `changedAt`; text "Your
  password was changed. If this was not you, contact your administrator.").
- Types get an optional catalogue flag `redactAfterSend` (true for both identity types): when such an email is Sent
  (or Failed / Suppressed), `body_text` / `body_html` are replaced by `[redacted]` in the same update; the subject and
  status stay for the delivery log. Retry of a Failed redacted email is refused (409 `notification.email_redacted`) –
  the user requests a new link.

### 2.6 App

`domains/authentication`: `ForgotPasswordPage`, `ResetPasswordPage` (public routes in `AppRouter`, `PublicPage`
wrapper, `AuthPageLayout`), `passwordResetApi` (`requestReset`, `resetPassword`, `authenticate: false`),
`useResetPasswordForm` (policy hints from `validations/passwordPolicy.ts`), link on `LoginPage`. Public pages are not
in `routes.json` / the menu (like `/login`).

## 3. Code affected

### 3.1 Within C8 (Identity, App, tests)

Identity Domain (`PasswordResetToken`, `IdentityUser.Email`), Application (`PasswordResetService`, options, user-event
handlers set the email, audit actions), Infrastructure (configuration, migration, store methods, backfill worker,
in-process service token source, cleanup), Api (`PasswordResetController` or two actions in `AuthController`); App
pages and services; `tests/runtime/PasswordReset.Tests.ps1`, runner entry.

### 3.2 Changes outside C8 – **each needs its own approval** (§7)

| Item | Where | Change |
|---|---|---|
| **E-C8-1** | Notification (closed C7) `Catalog/notification-types.json` | Type `identity.password-changed` (8 types, 14 global templates – NT-00 / NT-11 counts updated) |
| **E-C8-2** | Notification (closed C7) domain / worker / retry | `redactAfterSend` flag and body redaction; retry refusal for redacted emails |
| **E-C8-3** | Identity `appsettings.json` `ServiceTokens:Clients:nexora-identity` (`admin.directory.resolve`) | In-process issue only – no secret, no HTTP call to itself |
| **E-C8-4** | Gateway `appsettings.json` `RateLimiting:Routes` | `/api/auth/password/forgot` 5 / 60 s, `/api/auth/password/reset` 10 / 60 s |

## 4. Implementation sequence

| Step | Content | Gate |
|---|---|---|
| S0 | Snapshot `YOA-pre-P3-C8-<timestamp>.zip`; baseline build | – |
| S1 | Identity data: email column, tokens table, migration; user-event handlers fill the email; backfill worker (E-C8-3) | – |
| S2 | Forgot and reset services, endpoints, audit, login history, cleanup; gateway limits (E-C8-4) | – |
| S3 | Notification E-C8-1 / E-C8-2 | – |
| S4 | App pages, login link | – |
| S5 | `PasswordReset.Tests.ps1`, NT count updates, build, frontend checks, complete suite with outage tests, docs; stop | **G3-C8** |

## 5. Test matrix (`tests/runtime/PasswordReset.Tests.ps1`, runtime only)

| Id | Case |
|---|---|
| PR-00 | Set-up: company, users; migration (`email` column, `password_reset_tokens`); emails projected for new users; backfill fills a cleared email |
| PR-01 | Forgot by username and by email (any case): 202, one `.eml` with the reset link in the Pickup folder, one token row (hash only, 64 hex, ≠ token) |
| PR-02 | Unknown user, inactive user, locked user, user without password: identical 202 body, no token, no email; audit reasons |
| PR-03 | Timing: the answers of PR-01 and PR-02 differ by less than 250 ms on average (minimum duration) |
| PR-04 | Reset with the link: 200; old password fails, new one works; all earlier sessions revoked (refresh 401); lockout cleared; audit `auth.password.reset`; `identity.password-changed` email |
| PR-05 | Token single use (second use 400 `password_reset.invalid_token`); expired token (expires_at moved back) 400; a newer request invalidates the older token |
| PR-06 | Policy failure (too short, mismatch, reused password) → 400 with the `password.*` code; the token still works afterwards |
| PR-07 | Per-account cap: the 4th request within an hour sends nothing (`throttled`); gateway limit: the 6th forgot request per minute answers 429 |
| PR-08 | Concurrency: two resets with the same token in parallel – exactly one 200 |
| PR-09 | Secrets: no token in Identity / Notification logs, audit records or the email log; the stored reset email body is `[redacted]` after sending; retry of a redacted email 409 |
| PR-10 (outage) | Notification stopped during a forgot request: 202 at once; the email is sent after the restart |
| PR-11 (outage) | User Administration stopped at Identity start: the backfill retries and completes after the restart |

## 6. Verification

Build 0 / 0 (Release + Debug non-incremental), frontend typecheck / lint / build / Check-FrontendRules, PasswordReset,
Identity, Notifications suites, complete suite with outage tests. No browser checklist (P3-Q20).

## 7. Decisions requiring the user's approval (all **proposed**)

| # | Question | Recommendation | Alternative |
|---|---|---|---|
| R1 | Token form and storage | **32 random bytes (base64url) in the link; SHA-256 hash stored** (enough for a 256-bit random value) | PBKDF2 / password hasher for tokens (slower, no gain for random tokens) |
| R2 | Where the lifetime and limits live | **Technical settings `Identity:PasswordReset:*`** (30 min, 3 per hour, 400 ms) – Identity has no settings provider and these endpoints are anonymous | Configuration setting `identity.password-reset.token-minutes` (Overview §4.6) – needs a settings provider and a service identity in Identity |
| R3 | Uniform answer | **Same 202 body, padded to a minimum duration** (400 ms) | Do the work in a background message (fast, but harder to audit and test) |
| R4 | Email of existing users | **Backfill from `UserDirectory.ListContacts` with an in-process service token** (client `nexora-identity`) | Add the email to `UserDirectoryEntriesV1` (changes a Phase 1 contract); or no backfill (only username works for existing users) |
| R5 | Inactive / locked / no-password users | **No email** (plan risk list); a locked user waits for the lockout end or an administrator unlock | Allow reset for locked users (reset clears the lockout) |
| R6 | Limits | **Gateway 5 / min (forgot) and 10 / min (reset) per client; 3 emails per account per hour** | Gateway limits only |
| R7 | Policy failure | **Token stays usable** until it expires | Token consumed by any attempt |
| R8 | After a successful reset | **No automatic sign-in**; the user signs in on the login page | Sign in immediately |
| R9 | Confirmation | **Email "password changed" after a reset** (new mandatory type, E-C8-1) | No confirmation |
| R10 | Link in stored emails | **Redact the body of sent security emails** in the Notification store (E-C8-2) | Keep the body (link expires in 30 min anyway) |
| R11 | Login history | **`login_attempts` rows** for reset requests and resets (result codes `PasswordResetRequested`, `PasswordReset`, `PasswordResetFailed`) next to the audit | Audit only |
| R12 | Sprint 15 sprint files | `PasswordSelfServiceReset.md` now; `DocumentManagement.md` before C9 (as for C7) | – |

## 8. Risks

| Risk | Mitigation |
|---|---|
| Account enumeration | Uniform 202 + minimum duration + no email for blocked accounts (PR-02 / PR-03) |
| Token leakage | Hash only; never logged; body redacted after sending; 30 min single use; earlier tokens invalidated |
| Mailbox flooding | Gateway and per-account limits (PR-07) |
| Takeover by a stolen link | All sessions revoked and a confirmation email after every reset |
| Notification outage | Outbox: the request waits and the email follows (PR-10); the user may request again later |
| Closed C7 changes | Additive only (catalogue entry, redaction flag); Notifications suite rerun |

## 9. Close-out

Stop for **G3-C8** with build / frontend / suite results, deviations, remaining risks. C9 is not started without the
user's go-ahead.

## 10. Implementation record (2026-11-28)

### 10.1 Built

- **Identity:** `IdentityUser.Email` (lower-cased, from `UserCreatedV1` / `UserUpdatedV1`); `PasswordResetToken`;
  `LoginResults` `PasswordResetRequested` / `PasswordReset` / `PasswordResetFailed`; audit actions
  `auth.password.reset-requested` and `auth.password.reset`; `AuthenticationService.Reset.cs` (forgot with minimum
  duration and hidden failures, reset with atomic token claim, policy / history reuse, lockout cleared, sessions revoked
  `PasswordReset`, `NotificationRequestedV1` for `identity.password-reset` and `identity.password-changed`);
  `POST /api/auth/password/forgot` (202) and `/reset` (200 / 400); options `Identity:PasswordReset:*` validated at
  start; `ContactBackfillWorker` + `GrpcDirectoryContactSource` (token from `ServiceTokenIssuer.IssueInternal`);
  token cleanup in `IdentityCleanupService`; migration `PasswordReset` (`identity_users.email` +
  `ix_identity_users_email`, `password_reset_tokens` with `ux_password_reset_tokens_hash`, `ix_password_reset_tokens_user`).
- **Notification (E-C8-1, E-C8-2):** type `identity.password-changed`; `redactAfterSend` on both identity types;
  `EmailMessage.Redact()` / `BodyRedacted` (worker after Sent / Failed, dispatcher for Suppressed); retry of a redacted
  email 409 `notification.email_redacted`; migration `RedactSecurityEmails`.
- **Identity client (E-C8-3):** `nexora-identity` with `admin.directory.resolve` (in-process only, no secret).
- **Gateway (E-C8-4):** `/api/auth/password/forgot` 5 / 60 s, `/api/auth/password/reset` 10 / 60 s.
- **App:** `ForgotPasswordPage`, `ResetPasswordPage` (token removed from the address bar), `useForgotPassword`,
  `useResetPassword`, `passwordResetApi`, "Forgot password?" on the login page.
- **Tests:** `PasswordReset.Tests.ps1` PR-00..PR-09, PR-10 / PR-11 with outage tests; NT-00 / NT-11 counts (8 types,
  2 mandatory, 14 global templates).

### 10.2 Additions and deviations (for G3-C8)

| # | Item | Note |
|---|---|---|
| D-C8-1 | `password_reset_tokens` has no `client_ip` column (plan §2.1) | The request's IP is already in `login_attempts` (`PasswordResetRequested`) and the audit record |
| D-C8-2 | A token claimed by a reset is committed before the password change (`ExecuteUpdate`) | Guarantees one winner without an explicit transaction (PR-08); if the following save failed, the user requests a new link |
| D-C8-3 | Security emails are company-less, so they never appear in a company's email delivery log; the 409 for redacted retries is a safeguard, not reachable from the screen | Shown by PR-09 through the database |
| D-C8-4 | Five `identity.password-reset` emails written by C7 test runs before C8 keep their bodies (test data with fake links) | New and future security emails are redacted; PR-09 checks this run's emails |

### 10.3 Verification

- Snapshot `YOA-pre-P3-C8-20261128-163851.zip`. Release + Debug non-incremental 0 / 0. Frontend typecheck, lint,
  production build, Check-FrontendRules 0 violations (443 files, 36 routes, 35 help screens).
- PasswordReset with outage tests **12 / 12** (run 3; earlier runs found only test defects – a duplicate `Ms` member,
  then PR-09 counting C7 test emails, D-C8-4); Notifications with outage tests 18 / 18.
- **Complete suite with outage tests: 487 / 487** at the first run.
- No browser checklist (P3-Q20). Docker not checked (deferred).

---

© 2026 NEXORA. All rights reserved.
