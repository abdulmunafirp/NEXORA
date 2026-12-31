This file defines **Identity and Authentication** requirements for this project.
Claude must follow these requirement specifications when generating application.

| Item | Value |
|---|---|
| Work packages | 1.1 Identity Service (forms login + JWT bearer) · 1.9 frontend login, change password, session handling, profile |
| Services | Identity Service (`nexora_identity`, schema `identity`, 7111/7112), API Gateway, every service (JWT validation through `Nexora.BuildingBlocks.Security`), React app |
| Status | **Approved 2026-11-17** (all proposed defaults Q1–Q13 accepted; revised for `next_step.md` the same day) |
| Depends on | `Phase1_Overview.md` (conventions), `AuditTrail.md` (audit contract), `UserManagement.md` (user lifecycle events) |
| Decisions | **D1 (revised 2026-11-17):** forms-based login and JWT bearer authentication implemented in ASP.NET Core by the NEXORA Identity Service. Credentials are validated against the NEXORA user database (`nexora_identity`). The Identity Service issues the access tokens and the refresh tokens. **Out of scope:** Keycloak, any external identity provider, OpenID Connect, and OAuth-based or external login |
| Requirements | `BaseWorkflow.md` §2.1 (authentication, password policies, login history), §5.1, §5.5; plan §6.1 |

---

## 1. Identity and Authentication

### 1.1 Architecture
The Identity Service is the only component that handles passwords and signs tokens. The API Gateway and every service validate the access token on their own, using the Identity Service's public signing key. They never call the Identity Service to validate a token.

```
React SPA (:7001)                API Gateway (:7000, local 17000)          Identity Service (:7111)            nexora_identity
─────────────────                ────────────────────────────────          ────────────────────────            ───────────────
/login form ── POST /api/auth/login {username,password} ──────────────────▶ verify password hash ───────────▶ identity_users
                                  (anonymous route, rate-limited per IP)    lockout / active / must-change      user_credentials
                                                                            create session + refresh token ──▶ user_sessions
                                                                            sign access token (RS256, kid)      refresh_tokens
             ◀── 200 { accessToken, expiresIn } + Set-Cookie: __Secure-nexora_rt (HttpOnly) ──  record attempt + audit (outbox)
access token kept in memory only

API call ── Authorization: Bearer <JWT> ──▶ Gateway validates the JWT (public key) ──▶ Service validates the JWT again (public key)
                                                                                         └─ [HasPermission] → roles → permissions (User Administration)

near expiry / 401 ── POST /api/auth/refresh (cookie + X-NEXORA-CSRF) ─────▶ rotate refresh token, new access token
logout ──────────── POST /api/auth/logout  (cookie + X-NEXORA-CSRF) ──────▶ revoke session + all its refresh tokens, clear cookie
```

| Component | Responsibility |
|---|---|
| **Identity Service** | Credential store (password hashes, password history, lockout), login, access-token signing, refresh-token issuance, rotation and revocation, sessions, change and reset password, login history, security audit records |
| **API Gateway** | Routes `/api/auth/*` anonymously to Identity; validates the bearer token on every other route; per-IP rate limits; CORS with credentials for the frontend origin only |
| **Every service** | Validates the bearer token again (defence in depth, the gateway is not trusted on its own); role-based authorization through `[HasPermission]` (`RolePermissionManagement.md`) |
| **User Administration** | Owns the user profile, organisation assignments, roles and permissions. It never sees a password or a token secret |

**Explicit exclusions:** no Keycloak, no external identity provider, no OpenID Connect (no discovery document, ID tokens or `/authorize` endpoint), no OAuth grants or external/social login, and no extra authentication infrastructure (no token-introspection service, no separate session store). Identity's own PostgreSQL database holds the sessions.

### 1.2 Credentials and password policy
#### Key Entities
- **IdentityUser**: the Identity Service's local copy of a NEXORA user, built from User Administration events: username, active flag, default organisation, assigned organisations.
- **UserCredential**: the password hash and login security state of one user.
- **PasswordHistory**: previous password hashes, used for the "no reuse" rule.

#### Workflow / Process
1. Passwords are hashed with ASP.NET Core `PasswordHasher<TUser>` (from `Microsoft.Extensions.Identity.Core`). The format is V3: PBKDF2-HMAC-SHA512 with a 128-bit random salt. The iteration count is configurable (`Identity:PasswordHashIterations`, default **210 000**). Only the hasher is used. The ASP.NET Core Identity stores, `UserManager`, `SignInManager` and cookie authentication are not used (Q12).
2. When `VerifyHashedPassword` returns `SuccessRehashNeeded` (for example, after the iteration count was raised), the password is rehashed during the successful login.
3. **Lockout:** 5 consecutive failed logins → `lockout_end = now + 15 min` (Q2). A successful login resets the counter. An administrator can unlock the account (§1.9).

#### Business Rules
- **Password policy** (Q2, proposed):
  - minimum 12 characters (maximum 128)
  - at least one upper-case letter, one lower-case letter, one digit and one special character
  - must not contain the username
  - must not match any of the last 5 passwords
  - no expiry

  On a violation the API returns 400 `PASSWORD_POLICY`, listing the rules that failed.
- Plain-text passwords exist only in the request being processed. They are never logged, stored, cached or published.
- Usernames are compared case-insensitively (stored lower-case).

#### Table Design

TableName :identity_users

| Field | Purpose | Data Type | Mandatory | Default | Reference Table |
|---|---|---|---|---|---|
| user_id | NEXORA user id (primary key, from `UserCreatedV1`; also the `sub` claim) | uuid | Yes | | |
| username | Login name (lower-case, unique) | varchar(100) | Yes | | |
| display_name | Name for the `name` claim | varchar(200) | Yes | | |
| active | Mirrors the User Administration `active` flag | boolean | Yes | true | |
| default_organization_id | Organisation activated at login | uuid | No | | |
| organization_ids | Assigned financial-entity organisations | uuid[] | Yes | '{}' | |
| last_login_at | Last successful login | timestamptz | No | | |

TableName :user_credentials

| Field | Purpose | Data Type | Mandatory | Default | Reference Table |
|---|---|---|---|---|---|
| user_id | Primary key | uuid | Yes | | identity_users |
| password_hash | `PasswordHasher` V3 hash (null until a password is set) | varchar(512) | No | | |
| must_change_password | Temporary password, must be changed at next login | boolean | Yes | true | |
| password_changed_at | Last password change | timestamptz | No | | |
| failed_login_count | Consecutive failed logins | integer | Yes | 0 | |
| lockout_end | Locked until (UTC) | timestamptz | No | | |

TableName :password_history

| Field | Purpose | Data Type | Mandatory | Default | Reference Table |
|---|---|---|---|---|---|
| id | Primary key | uuid | Yes | | |
| user_id | User | uuid | Yes | | identity_users |
| password_hash | Previous hash | varchar(512) | Yes | | |
| created_at | When it became the previous password | timestamptz | Yes | now() | |

Only the newest 5 rows per user are kept. Older rows are deleted when a new row is added; this is credential data, not history.

### 1.3 Access tokens (JWT)
#### Key Entities
- **Access token**: a signed JWT (JWS, compact form), header `alg=RS256`, `typ=at+jwt`, `kid=<signing key id>`.

| Claim | Value |
|---|---|
| `iss` | `Jwt:Issuer` (for example `nexora-identity`), identical in Identity and all validators |
| `aud` | `nexora-api` |
| `sub` | NEXORA user id (User Administration `users.id`) |
| `sid` | Session id (`user_sessions.id`) |
| `org` | Active organisation id for this session |
| `name` | Display name |
| `jti` | Unique token id (UUID v7) |
| `iat`, `nbf`, `exp` | Issue time, not-before (= `iat`), expiry (`iat` + 15 min, Q3) |

- **Signing key**: an RSA key pair (3072-bit), identified by `kid`. Only the Identity Service holds the private key. Validators hold only the public keys.

#### Workflow / Process
1. Identity creates tokens with `JsonWebTokenHandler` (`Microsoft.IdentityModel.JsonWebTokens`), signed with the active key (`Jwt:ActiveKeyId`).
2. **Key storage:**
   - Private keys are PEM files from the secret store: Docker secrets in production; locally `%LOCALAPPDATA%\Nexora\local-dev\keys\`, created by `tools/local-dev/setup-jwt-keys.ps1`, with the paths in user secrets.
   - Keys are never committed and never stored in a database.
3. **Key distribution (Q10):** validators load the public keys from configuration: `Authentication:SigningKeys[] { KeyId, PublicKeyPath | PublicKeyPem }`, supplied as a shared secret or config mount. There is no discovery or JWKS endpoint, so services have no runtime dependency on the Identity Service.
4. **Key rotation** (every 12 months or on suspected compromise):
   1. Generate a new key pair.
   2. Add its public key to every validator and deploy.
   3. Switch `Jwt:ActiveKeyId` in Identity.
   4. After at least access-token lifetime + clock skew (≥ 16 min), remove the old public key.

   **Emergency rotation** removes the old public key immediately. Every access token then fails with 401, and clients recover through `/api/auth/refresh`, because refresh tokens do not depend on the signing key.
5. **Validation**, identical at the gateway and in every service (`Nexora.BuildingBlocks.Security`):
   - `ValidateIssuer` and `ValidateAudience`; `ValidateLifetime` and `RequireExpirationTime`
   - `RequireSignedTokens` and `ValidateIssuerSigningKey`, with keys resolved by `kid` from the configured public keys
   - `ValidAlgorithms = [RS256]`, so `none`, `HS*` and any other algorithm are rejected; `ValidTypes = [at+jwt]`
   - `ClockSkew` = 30 s (`Authentication:ClockSkewSeconds`); `MapInboundClaims = false`
   - required claims: `sub`, `sid`, `org` and `jti`

#### Business Rules
- Tokens carry **no roles and no permissions** (Q13). Authorization is resolved per request from the user's roles (`RolePermissionManagement.md` §1.5).
- Outside Development, a service refuses to start without `Authentication:Issuer`, `Authentication:Audience` and at least one public key. Identity refuses to start without its active private key or with a key shorter than 3072 bits.
- The Phase 0 Development fallback (`dotnet user-jwts` tokens when no issuer is configured) is removed once the runtime suite logs in through Identity (Sprint 2).
- Access tokens are not stored on the server and cannot be revoked individually. Their 15-minute lifetime bounds exposure, and permission evaluation treats inactive users as having no permissions immediately.

#### Table Design
None (keys come from the secret store).

### 1.4 Login
#### Key Entities
- **Login request:** `username` (1–100 characters), `password` (1–256 characters), optional `rememberMe` (boolean, default `false`: longer session, §1.5).
- **Login response:**
  - body: `accessToken`, `tokenType` = `Bearer`, `expiresIn` (seconds)
  - refresh token: only in the cookie (§1.5)

#### Workflow / Process
1. `POST /api/auth/login`: anonymous, rate-limited per IP at the gateway (Q11).
2. Normalise the username (trim, lower-case) and load `identity_users` and `user_credentials`.
3. Decide the result. The rows are checked in order; the first that applies wins:

| Condition | HTTP | Error code | Recorded result |
|---|---|---|---|
| Unknown username (a dummy hash is still verified, so timing is equal) | 401 | `AUTH_FAILED` | `InvalidCredentials` |
| User inactive | 401 | `AUTH_FAILED` | `Disabled` |
| `lockout_end` in the future (counter not increased) | 401 | `AUTH_FAILED` | `Locked` |
| No password set yet | 401 | `AUTH_FAILED` | `PasswordNotSet` |
| Wrong password: counter + 1; on the 5th failure, lock (§1.2) | 401 | `AUTH_FAILED` | `InvalidCredentials`, or `Locked` when this attempt locks the account |
| Correct password, `must_change_password` | 403 | `PASSWORD_CHANGE_REQUIRED` | `PasswordChangeRequired` (no session is created) |
| Correct password, no assigned organisation | 401 | `AUTH_FAILED` | `NoOrganization` |
| Correct password | 200 | — | `Succeeded` |

4. **On success, in one transaction:**
   - reset the failed-login counter and rehash the password if needed
   - create a `user_sessions` row: active organisation = the default organisation, or the first assignment if there is no default
   - create the first refresh token
   - set `last_login_at`
   - write `login_attempts`
   - publish `AuditRecordedV1` (`auth.login.succeeded`) and `UserLoginRecordedV1` through the outbox

   Then sign the access token, set the cookie and return 200.
5. **On failure:** write the counter or lock change, `login_attempts` and `AuditRecordedV1` (`auth.login.failed`, or `auth.account.locked` when this attempt locks the account) in one transaction.

#### Business Rules
- **Anti-enumeration:** `AUTH_FAILED` always carries the same message ("Invalid username or password.") for unknown users, wrong passwords, and locked, disabled, password-less or organisation-less accounts. The specific reason exists only in login history and audit.
- The password is never logged, stored or put in an event. Request logging must not capture the bodies of `/api/auth/*`.

#### Table Design

TableName :login_attempts

| Field | Purpose | Data Type | Mandatory | Default | Reference Table |
|---|---|---|---|---|---|
| id | Primary key | uuid | Yes | | |
| user_id | NEXORA user (null when the username is unknown) | uuid | No | | identity_users |
| username_attempted | Username as entered (trimmed, lower-case) | varchar(100) | Yes | | |
| result | `Succeeded`, `InvalidCredentials`, `Locked`, `Disabled`, `PasswordNotSet`, `NoOrganization`, `PasswordChangeRequired`, `LoggedOut`, `RefreshReuseDetected` | varchar(30) | Yes | | |
| client_ip | Client address (after forwarded headers) | varchar(45) | No | | |
| user_agent | Browser user agent (truncated) | varchar(512) | No | | |
| session_id | Session created by a successful login | uuid | No | | user_sessions |
| correlation_id | Request correlation id | varchar(64) | No | | |
| occurred_at | When the attempt happened (UTC) | timestamptz | Yes | now() | |

- Indexes: (`user_id`, `occurred_at` desc), (`occurred_at`).
- Not auditable (no created/modified columns); rows are never updated.
- Rows older than the `security.login-history-retention-days` setting are purged by a daily job (`ConfigurationSettings.md`).

### 1.5 Sessions and refresh tokens
#### Key Entities
- **Session** (`sid`): one browser sign-in, from login until logout, revocation or expiry.
- **Refresh token**: an opaque random value, 32 bytes from `RandomNumberGenerator`, base64url-encoded. Only its SHA-256 hash is stored. Each token can be used once.
- **Refresh request:**
  - no body
  - cookie `__Secure-nexora_rt`
  - header `X-NEXORA-CSRF: 1`
  - `Origin` must be in `Cors:AllowedOrigins`

#### Workflow / Process
1. `POST /api/auth/refresh` → hash the cookie value → load the token and its session with a row lock (`SELECT … FOR UPDATE`).
2. **Valid** (token not consumed, revoked or expired; session active and within its absolute lifetime; user active):
   - mark the token consumed and insert its successor (`replaced_by_id`)
   - extend the session's idle expiry (`now + 30 min`, or the longer "Remember me" window, capped at the absolute expiry)
   - sign a new access token (the `org` comes from the session)

   Response 200 with the new cookie.
3. **Already consumed (reuse):**
   - revoke the session and every token in it, and clear the cookie
   - record `RefreshReuseDetected` and publish `AuditRecordedV1` (`auth.refresh.reuse-detected`, outcome `Denied`)

   Response 401 `SESSION_EXPIRED`.
4. **Anything else** (unknown, expired, revoked, session ended, user inactive): clear the cookie. Response 401 `SESSION_EXPIRED`.

#### Business Rules
- **Lifetimes (Q3):**
  - access token 15 min
  - session idle 30 min: each refresh token expires 30 min after issue, and refreshing extends the idle window
  - session absolute 10 h: the session cannot be refreshed past 10 h after login
  - "Remember me" sign-in (`rememberMe: true`): idle 72 h and absolute 14 days (`Identity:RememberedSessionIdleHours`, `Identity:RememberedSessionAbsoluteDays`)
    - the longer absolute lifetime of the session is the record of the choice, so every refresh keeps the longer idle window
    - the forced password change carries the choice; the setup account always gets the standard lifetimes
    - all revocation rules below apply unchanged; the login audit record has `rememberMe` in its metadata
- **Revocation:** a session and all its refresh tokens are revoked on:
  - logout
  - reuse detection
  - user deactivation
  - an administrator setting a temporary password
  - an administrator revoking sessions
  - a voluntary password change (all *other* sessions)
- **Cookie:** `__Secure-nexora_rt=<token>; HttpOnly; Secure; SameSite=Strict; Path=/api/auth; Max-Age=<seconds until the token expires>`, with no `Domain` attribute (host-only).
  - It is cleared with the same attributes and `Max-Age=0`.
  - Browsers accept `Secure` cookies on `http://localhost`, so local development needs no TLS.
  - In other environments the SPA and the gateway must be on the same site, for example `app.example.com` and `api.example.com`.
- **CSRF:** refresh, logout and switch-organization require the `X-NEXORA-CSRF: 1` header and an allowed `Origin`. Otherwise the response is 403 `CSRF_REJECTED` (audited, `auth.csrf.rejected`).
- The refresh token is never returned in a response body and is never readable by JavaScript.
- A daily job deletes refresh tokens and sessions that ended more than 7 days ago. `login_attempts` and audit keep the history.

#### Table Design

TableName :user_sessions

| Field | Purpose | Data Type | Mandatory | Default | Reference Table |
|---|---|---|---|---|---|
| id | Session id (`sid` claim) | uuid | Yes | | |
| user_id | User | uuid | Yes | | identity_users |
| active_organization_id | Organisation in the `org` claim for this session | uuid | Yes | | |
| created_at | Login time | timestamptz | Yes | now() | |
| last_refreshed_at | Last successful refresh | timestamptz | No | | |
| idle_expires_at | Session ends if not refreshed by then | timestamptz | Yes | | |
| absolute_expires_at | Hard end of the session (login + 10 h; "Remember me": + 14 days) | timestamptz | Yes | | |
| revoked_at | When the session was ended | timestamptz | No | | |
| revoked_reason | `Logout`, `RefreshReuse`, `UserDeactivated`, `PasswordReset`, `PasswordChanged`, `AdminRevoked` | varchar(30) | No | | |
| client_ip | Address at login | varchar(45) | No | | |
| user_agent | User agent at login (truncated) | varchar(512) | No | | |

- Index: (`user_id`) where `revoked_at` is null.
- Not auditable (state changes are in `login_attempts` and audit).

TableName :refresh_tokens

| Field | Purpose | Data Type | Mandatory | Default | Reference Table |
|---|---|---|---|---|---|
| id | Primary key | uuid | Yes | | |
| session_id | Owning session | uuid | Yes | | user_sessions |
| token_hash | SHA-256 of the token value (hex, unique) | char(64) | Yes | | |
| issued_at | Issue time | timestamptz | Yes | now() | |
| expires_at | Idle expiry of this token | timestamptz | Yes | | |
| consumed_at | When it was exchanged | timestamptz | No | | |
| replaced_by_id | Successor token | uuid | No | | refresh_tokens |
| revoked_at | Revoked with its session | timestamptz | No | | |

- Unique (`token_hash`), index (`session_id`).
- Not auditable.

### 1.6 Logout
#### Workflow / Process
1. `POST /api/auth/logout` (cookie + CSRF header): revoke the session and all its refresh tokens, clear the cookie, record `LoggedOut` and publish `AuditRecordedV1` (`auth.logout`).
2. The response is always 204, even when the cookie is missing or the session had already ended.
3. The SPA discards the in-memory access token and goes to `/login`.

#### Business Rules
- After logout, the old refresh token is rejected.
- The access token stays valid until it expires (at most 15 min). This is accepted and documented: no server-side deny list is introduced.

#### Table Design
No additional tables.

### 1.7 Token expiry and unauthorized requests
#### Workflow / Process
| Situation | Returned by | Response | SPA behaviour |
|---|---|---|---|
| No bearer token on a protected route | Gateway / service | 401 `UNAUTHENTICATED`, `WWW-Authenticate: Bearer` | Try one refresh; on failure go to `/login?returnUrl=` |
| Access token expired | Gateway / service | 401 `TOKEN_EXPIRED`, `WWW-Authenticate: Bearer error="invalid_token", error_description="The token expired"` | Refresh, then retry the request once |
| Bad signature, unknown `kid`, wrong issuer, audience, type or algorithm | Gateway / service | 401 `UNAUTHENTICATED` (reason logged as a warning, never returned) | As for a missing token |
| Refresh cookie missing, expired or revoked | Identity | 401 `SESSION_EXPIRED`, cookie cleared | Clear memory and go to `/login` with the message "Your session has expired." |
| Refresh token reused | Identity | 401 `SESSION_EXPIRED`, session revoked, audited | As above |
| Valid token, missing permission | Service | 403 `FORBIDDEN`, audited (`authz.permission.denied`) | "Access denied" page; **no** refresh or retry |
| Valid token, user deactivated | Service | 403 (no permissions); the next refresh fails because the sessions were revoked | As above, then login |
| Missing CSRF header or foreign `Origin` | Identity | 403 `CSRF_REJECTED`, audited | Error page (indicates a bug or an attack) |
| Too many login attempts | Gateway | 429 `RATE_LIMITED`, `Retry-After` | Show "Too many attempts, try again later." |

#### Business Rules
- 401 bodies and 403 bodies use the standard response envelope (`StatusCodeEnvelope`, Phase 0). The JWT bearer `OnChallenge` event sets `TOKEN_EXPIRED` or `UNAUTHENTICATED`, and no exception details are returned.
- **The SPA refreshes proactively** 60 s before `exp`. Refreshes are **serialised across tabs** with the Web Locks API (`navigator.locks`), so two tabs never present the same refresh token. That would trigger reuse detection.
- A request is retried at most once after a refresh, and only after a 401, never after a 403.

#### Table Design
None.

### 1.8 Change password (forced and voluntary)
#### Key Entities
- **Change-password request:** `username` (forced flow only), `currentPassword`, `newPassword`, `confirmPassword`.

#### Workflow / Process
**Forced** (after `PASSWORD_CHANGE_REQUIRED`, unauthenticated):
1. `POST /api/auth/change-password` with the username and passwords. Rate-limited like login.
2. The current password is verified exactly as in login (§1.4: same lockout, same generic `AUTH_FAILED`).
3. Policy and history check (§1.2):
   - on a violation: 400 `PASSWORD_POLICY`
   - otherwise: store the new hash, move the old hash to `password_history`, set `must_change_password = false` and `password_changed_at`
4. Sign the user in (session, tokens and cookie as in §1.4) and publish `AuditRecordedV1` (`auth.password.changed`).

**Voluntary** (profile screen, authenticated):
1. Same endpoint with a bearer token; the username is taken from the token, never from the body.
2. Same verification and update.
3. Revoke **all other sessions** of the user, and keep the current session with a rotated refresh token.

#### Business Rules
- `newPassword` must differ from `currentPassword` and must match `confirmPassword`.
- Password values never appear in logs, events or audit records.

#### Table Design
Uses `user_credentials` and `password_history`.

### 1.9 User provisioning and administrative actions
The Identity Service keeps its local user copy in step with the User Administration user lifecycle (`UserManagement.md`). Provisioning is a local database write; there is no external system.

#### Workflow / Process
| Event received | Identity Service action | Result event |
|---|---|---|
| `UserCreatedV1` | Insert `identity_users` and `user_credentials` (no password, `must_change_password = true`) | `UserIdentityProvisionedV1` |
| `UserUpdatedV1` | Update the display name, default organisation and `organization_ids`. Sessions whose active organisation was removed switch to the default organisation (effective at the next refresh) | — |
| `UserDeactivatedV1` | `active = false`, revoke all sessions | `AuditRecordedV1` `auth.sessions.revoked` |
| `UserReactivatedV1` | `active = true` | — |

Administrative actions exposed by the Identity Service:

| Endpoint | Permission | Action |
|---|---|---|
| `POST /api/v1/identity/users/{userId}/temporary-password` | `admin.user.reset-password` | Generates a random policy-compliant temporary password (or accepts one typed by the admin). Stores its hash with `must_change_password = true`, clears the lockout and revokes all sessions. Returns the generated password **once** in the response (Q1). Audited as `auth.password.reset`, without the password |
| `POST /api/v1/identity/users/{userId}/sessions/revoke` | `admin.session.revoke` | Revokes all sessions of the user. Audited |
| `GET /api/v1/identity/users/{userId}/status` | `admin.user.view` | Provisioned, password set, must change, locked until, active session count, last login |
| `POST /api/v1/identity/users/{userId}/unlock` | `admin.user.edit` | Clears `lockout_end` and the failed-login counter. Audited |

#### Business Rules
- Provisioning is idempotent: reprocessing `UserCreatedV1` finds the existing row.
- Failures follow the normal retry policy, then dead letter, then replay (F7).
- Administrative actions on a user who has not been provisioned yet return 409 `USER_NOT_PROVISIONED`.
- **Bootstrap admin:** when User Administration seeds the initial administrator, Identity provisions it and sets the initial password from its own secret `Bootstrap:AdminInitialPassword`. The password is temporary and must be changed at first login. It never appears in an event.

#### Table Design
Uses `identity_users`, `user_credentials` and `user_sessions`.

### 1.10 Login history and security events
#### Workflow / Process
- Every login, failed login, lock, unlock, logout, refresh reuse, password change or reset and session revocation writes `login_attempts` (where applicable) and publishes `AuditRecordedV1` with category `Security`.
- `GET /api/v1/identity/login-history?userId&result&from&to&page&pageSize` (`admin.login-history.view`), data-scoped by the user's organisation.
- `GET /api/v1/me/login-history`: the user's own history, for any authenticated user, last 90 days.

#### Business Rules
- **Audit actions:**
  - `auth.login.succeeded`, `auth.login.failed`, `auth.logout`
  - `auth.account.locked`, `auth.account.unlocked`
  - `auth.refresh.reuse-detected`
  - `auth.password.changed`, `auth.password.reset`
  - `auth.sessions.revoked`, `auth.organization.switched`, `auth.csrf.rejected`
- Failed-login audit records carry the attempted username and the client IP, never the password.

#### Table Design
Uses `login_attempts`.

### 1.11 Gateway
#### Workflow / Process
- **Routes:**
  - `/api/auth/{everything}` → Identity: anonymous at the gateway; Identity enforces the bearer token where it is needed
  - `/api/v1/identity/{everything}` → Identity: bearer required
  - every other route: bearer required
- The gateway validates bearer tokens with the same `Nexora.BuildingBlocks.Security` configuration as the services (§1.3: issuer, audience, public keys, RS256 only).
- **Rate limiting (Q11):** `/api/auth/login` and `/api/auth/change-password` allow 10 requests per minute per client IP. This needs per-route limits in `Gateway:RateLimiting`, a small extension of the F4 limiter.
- `Authorization` headers and cookies are passed through unchanged. CORS allows credentials for the frontend origin only.

#### Business Rules
- Behind a proxy, forwarded headers must be enabled (F14) so limits and login history see the real client IP.

#### Table Design
None.

### 1.12 Organisation switch
#### Workflow / Process
1. `POST /api/auth/switch-organization` `{ organizationId }`: bearer token, refresh cookie and CSRF header.
2. Identity checks that `organizationId` is in `identity_users.organization_ids` (local copy, no remote call). If it is not → 403.
3. Set `user_sessions.active_organization_id`, rotate the refresh token, return a new access token with the new `org` claim, and audit `auth.organization.switched`.

#### Business Rules
- The active organisation belongs to the **session** (Q4): switching in one browser does not affect the user's other sessions.
- Services always check again that the `org` claim is one of the user's assignments. Permission evaluation fails closed otherwise.

#### Table Design
Uses `user_sessions`.

### 1.13 Frontend (React)
#### Key Entities
- The `AuthService` interface (`login`, `logout`, `refresh`, `changePassword`, `switchOrganization`, `getAccessToken`, `onSessionExpired`) lives in `domains/authentication`. Its implementation is `JwtFormAuthService`.

#### Workflow / Process
- **Pages:** `/login` (Ant Design form, generic error message), `/change-password` (forced flow), and profile → change password.
- **Token handling:**
  - the access token is kept **in memory only**
  - on page load, the app calls `/api/auth/refresh` silently
  - the token is refreshed proactively before expiry, serialised across tabs (§1.7)
  - on a 401, the HTTP client tries one refresh, then redirects to `/login`
- **Route guards:** unauthenticated users go to `/login`; `PASSWORD_CHANGE_REQUIRED` goes to `/change-password`; a 403 shows the access-denied page.
- **Header:** organisation switcher (assigned organisations from `GET /api/v1/me`) and a logout action.
- Refresh and logout requests use `credentials: 'include'` and send `X-NEXORA-CSRF: 1`.

#### Business Rules
- Nothing is written to `localStorage`, `sessionStorage` or cookies that JavaScript can read.
- No screen calls `/api/auth/*` directly; only `AuthService` does.
- Functions are ≤ 30 lines, and API calls go through the service layer (frontend Baseline).

#### Table Design
None.

---

## 2. Acceptance criteria (runtime tests in `tests/runtime/`)

**Login and tokens**
- Login returns an RS256 JWT with `typ=at+jwt` and a `kid` header, issued by `Jwt:Issuer`, with `aud=nexora-api`, `sub` (the User Administration user id), `sid`, `org`, `jti` and `exp` = `iat` + 15 min. The gateway and the Sample service accept it using only the configured public key; Development user-jwts are disabled.
- Tokens are rejected with 401 when they:
  - are signed with a different key
  - use `alg=none` or `HS256`
  - carry a wrong issuer or audience
  - are expired beyond the 30 s skew

  An expired token returns `TOKEN_EXPIRED`.

**Failed logins and lockout**
- An unknown user, a wrong password, a locked user, a disabled user and a user without a password all return the identical 401 body. Login history shows the specific result.
- After 5 failures the account is locked for 15 minutes, and the lock is audited once. An administrator unlock restores login.

**Passwords**
- A user with a temporary password gets 403 `PASSWORD_CHANGE_REQUIRED`, changes the password and is signed in. Reusing one of the last 5 passwords returns 400 `PASSWORD_POLICY`.
- The database holds only `PasswordHasher` V3 hashes and SHA-256 refresh-token hashes; no plain password or token value is present.

**Refresh, logout and sessions**
- Refresh rotates the cookie. Presenting the previous refresh token again returns 401 and revokes the session, so the newest refresh token of that session is rejected as well.
- A session cannot be refreshed after 30 minutes idle or 10 hours after login ("Remember me": 72 hours idle or 14 days after login).
- Logout makes the refresh cookie unusable; the response is 204 even without a cookie.
- Refresh, logout and switch-organization without the CSRF header, or from a foreign origin, return 403.
- Deactivating a user revokes their sessions within one event round trip. Their still-valid access token gets 403 on protected endpoints.
- Changing a password voluntarily revokes the user's other sessions and keeps the current one.

**Browser and cookie**
- The cookie is `HttpOnly`, `Secure`, `SameSite=Strict` and `Path=/api/auth`. No token appears in browser storage (manual check + frontend code review).

## CLAUDE **Important**
- Claude **must** show the execution task plans before directly modifying the existing code for any changes
- Never log, persist or publish passwords, refresh-token values or private signing keys; store only hashes
- Do not add Keycloak, an external identity provider, OpenID Connect or OAuth endpoints, or token introspection
- Tokens carry no roles or permissions; authorization is resolved server-side from roles (`RolePermissionManagement.md`)
- Services and the gateway only validate tokens; only the Identity Service issues them, and only `AuthService` in the SPA knows the login mechanism
