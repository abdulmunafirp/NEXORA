# Phase 3 – Checkpoint C7 Execution Task Plan: Notification Service

| Item | Value |
|---|---|
| Checkpoint | Phase 3, Sprint 15, **C7** |
| Status | **G1-C7 APPROVED 2026-11-28** ("C7 approved all recommendations": N1–N14 as recommended, E-C7-1..4 approved) – implemented 2026-11-28 (§10), **G3-C7 APPROVED 2026-11-28 – C7 closed** (deviations D-C7-1..8 accepted, incl. D-C7-3). Gates: **G1-C7** (this plan, `docs/sprints/Notifications.md`, the decisions N1–N14 of §7 and the cross-service items E-C7-1..4), **G3-C7** (review of the result) |
| Specification | `docs/sprints/Notifications.md` (new, draft) |
| Depends on | Phase 2A / 2B Workflow (approval rules, levels by role), Engine auto-posting (posting exceptions), User Administration (users, roles per company); no Reporting dependency |
| Scope | New Notification service (catalogue, templates, email SMTP / Pickup, in-app inbox, preferences, contacts projection), approval and posting-exception notifications, `NotificationRequestedV1` contract (consumer only), User Administration `UserDirectory` gRPC, UI (bell, Notifications page, templates, email delivery log). **Not in C7:** password-reset email (C8), report-ready producer (C10), projection-drift producer (later), Docker (deferred) |
| Author | admin@nexroa.com · © 2026 NEXORA |

---

## 0. Starting point (verified 2026-11-28, read-only)

| # | Fact | Consequence |
|---|---|---|
| F1 | No notification, email, MailKit or SMTP code or package exists anywhere (Api, App, `Directory.Packages.props`) | Everything is new; MailKit (MIT) is added centrally (E-C7-4) |
| F2 | `ApprovalStartedV1` carries submission, type, transaction, instance, rule, level count, organisation – **no approver role, unit, submitter or reference**; no event exists when a non-final level is approved (only an audit record) | Approvers of level 1 and of later levels cannot be resolved from existing events → additive Workflow event (N1, E-C7-1) |
| F3 | `ApprovalCompletedV1` / `ApprovalRejectedV1` carry no submitter (`UserId` not set; Workflow sets only `OrganizationId`); the submitter and summary are in `ApprovalRequestedV1` (Engine) | Additive optional fields on both events (N2, E-C7-1) instead of correlating across queues |
| F4 | Approvers are **User Administration roles per level** (`ApprovalRuleLevel.ApproverRoleId`); role assignments are **per company**, not per branch; Workflow checks eligibility with `ApproverCheck.GetRoleHolders` (user tokens only) | Recipients = active holders of the role in the company, the same set Workflow lets decide; new service-token RPCs (N3, E-C7-2) |
| F5 | No User Administration RPC returns e-mail addresses or permission holders; the resync event `UserDirectoryEntriesV1` has no e-mail | `UserDirectory` gRPC with `ListRoleHolders`, `ListUsersWithPermission`, `ListContacts` (N3, N10) |
| F6 | User events carry e-mail, display name and the complete company list | `user_contacts` projection from events, backfilled once by `ListContacts` |
| F7 | `AccountingPostingFailedV1` (Engine) has organisation, source event / document, reason, message – no unit; it is also published on **discard** (`ReasonCode` discarded) | Recipients by `accounts.posting-exception.view` per company; discards ignored; coalescing against bursts (N9) |
| F8 | Messaging: one fan-out exchange per event type, queue `{service}.{type}`, retries 100 ms…600 s, database dead letters; idempotency via `IProcessedEventStore` | Standard consumers; outage of User Administration = retries, nothing lost |
| F9 | Reporting C1 wiring touched: solution, `ocelot.Development.json` (route + OpenAPI), gateway Swagger list, Identity `ServiceTokens:Clients`, `common.ps1`, `configure-secrets.ps1`, `start-all.bat`, `stop-all.bat`, `RuntimeTestKit.ps1`, `Invoke-RuntimeTests.ps1`, `ForeignMenuPermissions` | Same checklist for Notification (S1) |
| F10 | No generic setting reader for ordinary users on the frontend | `unread-count` returns `pollSeconds` (spec §1.7) |
| F11 | Approvals / posting-exception screens read no query parameters | Links open the plain routes (`/accounts/approvals`, `/accounts/posting-exceptions`) |
| F12 | Help registry accepts only menu routes; the profile page is a shell page without help | `/notifications` as a shell page (N12); help for the two administration screens |

## 1. Deliverables

1. Notification service (Domain / Application / Infrastructure / Api) per spec §1–§3, migration `InitialCreate`, seed
   catalogue and templates, permission and setting catalogues.
2. Contracts: `NotificationRequestedV1`; Workflow `ApprovalLevelOpenedV1` + optional fields (E-C7-1).
3. User Administration `UserDirectory` gRPC + `admin.directory.resolve`; Identity client `nexora-notification`.
4. App: header bell, `/notifications`, `/administration/notification-templates`, `/administration/email-log`, help.
5. Wiring: solution, gateway, local-dev scripts, runner / kit (Pickup folder per run).
6. Runtime suite `Notifications.Tests.ps1` NT-00..; updates of catalogue / menu assertions in existing suites.
7. Docs: sprint file §6 as built, `Phase3_Database_Design.md` §6 `nexora_notification`, `Local_Development_Setup.md`
   (port, database, secrets, Pickup folder), plan §17, Overview change log, `context.md`.

## 2. Design

### 2.1 Tables (`nexora_notification`, schema `notification`)

| Table | Key columns | Notes |
|---|---|---|
| `notification_types` | code (PK), category, title, channels, mandatory, placeholders (jsonb), default link, sample model (jsonb) | Refreshed from `Catalog/notification-types.json` at start-up |
| `notification_templates` | id, type code, channel, locale, organization id (null = global), subject, title, body text, body html, row version, updated at / by | Unique (type, channel, locale, organization); global rows from seed files |
| `notifications` | id, recipient user id, organization id (null = company-less), type code, title, body, link, source key, count, created at, read at, archived at | Index (recipient, organization, archived, created desc); unique (source key, recipient) for idempotency |
| `email_messages` | id, notification id, organization id, type code, to address, to masked, subject, body text, body html, status, suppress reason, attempts, next attempt at, last error, sent at, created at | Index (status, next attempt at); (organization, created desc) for the log |
| `user_preferences` | user id, category, email enabled | PK (user, category) |
| `user_contacts` | user id (PK), username, display name, email, active, organization ids (uuid[]), source occurred at | Newest `OccurredAt` wins |
| `contact_sync_state` | singleton: last full load at, status | Backfill via `ListContacts` |
| platform | processed events, outbox / inbox, Wolverine dead letters | From the template |

### 2.2 Consumers

| Message | Handler | Result |
|---|---|---|
| `ApprovalLevelOpenedV1` (new, Workflow) | `ApprovalLevelOpenedHandler` | `ListRoleHolders(company, role)` minus `ExcludedUserIds` → `approval.requested` |
| `ApprovalCompletedV1` | `ApprovalCompletedHandler` | `approval.completed` to `InitiatorUserId` unless `AutoApproved` or the field is missing (events from before the Workflow change – logged, skipped) |
| `ApprovalRejectedV1` | `ApprovalRejectedHandler` | `approval.rejected` to `InitiatorUserId` unless `RejectedBy` = initiator |
| `AccountingPostingFailedV1` | `PostingFailedHandler` | Holders of `accounts.posting-exception.view` → `posting.exception` (coalesced); discards ignored |
| `NotificationRequestedV1` | `NotificationRequestedHandler` | User ids or permission holders → the requested type |
| `UserCreatedV1` / `UpdatedV1` / `DeactivatedV1` / `ReactivatedV1` | contact handlers | `user_contacts` |

All handlers: idempotent (`IProcessedEventStore` + unique source key), one transaction per message, gRPC failures →
retry. `ContactSyncWorker` runs the `ListContacts` backfill when `contact_sync_state` is empty, and the consumers
request a re-read when a recipient id has no contact row (then retry).

### 2.3 Rendering and email

`TemplateRenderer` (placeholder regex `\{\{([a-zA-Z][a-zA-Z0-9]*)\}\}`, HTML encoding for the HTML body, allowed
placeholders from the type), `EmailDispatchWorker` (claim with `SKIP LOCKED`, back-off, `Failed`), `IEmailTransport` with
`SmtpEmailTransport` (MailKit) and `PickupEmailTransport` (MimeKit `.eml`; refused outside Development by options
validation). `EmailAddressMask` for every list answer and log line.

### 2.4 User Administration `UserDirectory` (E-C7-2)

`useradmin/v1/user_directory.proto`: `ListRoleHolders(organization_id, role_id)`, `ListUsersWithPermission(organization_id,
permission_key)` → active user ids assigned to the company (System Administrators included for permissions);
`ListContacts(after_user_id, limit ≤ 500)` → user id, username, display name, e-mail, active, company ids. Service
tokens only, permission `admin.directory.resolve` (`ServiceIdentity.EnsureServicePermission`); user tokens refused.

### 2.5 Workflow contract (E-C7-1)

- New `ApprovalLevelOpenedV1(Guid SubmissionId, Guid InstanceId, string TransactionType, Guid TransactionId, int Level,
  int LevelCount, Guid ApproverRoleId, string ApproverRoleName, Guid UnitId, Guid InitiatorUserId, string Reference,
  DateOnly Date, decimal Amount, string CurrencyCode, IReadOnlyList<Guid> ExcludedUserIds)`, published by Workflow when
  an instance starts (level 1) and when a non-final level is approved (next level), in the same transaction (outbox).
  `ExcludedUserIds` = submitter, plus earlier deciders when the rule requires an independent approver.
- `ApprovalCompletedV1` / `ApprovalRejectedV1`: **optional init properties** `Guid? InitiatorUserId`, `string? Reference`
  (not positional – existing constructors and consumers unchanged). Workflow fills them in every publishing path
  (`ApprovalAnswers`, `ApprovalDecisions`).
- `ApprovalStartedV1` unchanged.

### 2.6 Frontend

Domain `App/src/domains/notifications` (models, services, hooks, components, pages): `NotificationBell` in
`shared/layout/AppHeader.tsx` (`useUnreadCount` polling with `pollSeconds`, paused while the tab is hidden),
`NotificationsPage` (shell route, tabs Inbox / Preferences), `NotificationTemplatesPage`, `EmailLogPage` (DataTable
conventions), help content for the two administration screens, menu items 70 / 80, both `routes.json` copies. The
HTML preview renders in a sandboxed `iframe` (`sandbox=""`, `srcDoc`) – no script execution.

## 3. Code affected

### 3.1 Within C7 (new code)

`Api/src/Services/Notification/*` (4 projects), `Api/src/Contracts/.../Notifications/NotificationEvents.cs`,
`App/src/domains/notifications/*`, `tests/runtime/Notifications.Tests.ps1`, docs.

### 3.2 Changes outside C7 – **each needs its own approval** (§7)

| Item | Where | Change |
|---|---|---|
| **E-C7-1** | Contracts `Workflow/ApprovalEvents.cs`; Workflow Application (`ApprovalRequests.cs`, `ApprovalDecisions.cs`) | New `ApprovalLevelOpenedV1`; optional `InitiatorUserId` / `Reference` on Completed / Rejected; published in the existing transactions. Workflow suite (WF) must stay green |
| **E-C7-2** | User Administration: new proto + `UserDirectoryGrpcService`, catalogue key `admin.directory.resolve`, menu seed (2 items + `ForeignMenuPermissions` × 4 `nexora-notification`), `Navigation/routes.json` | Additive; service-token authentication already exists (X13 Plan 3) |
| **E-C7-3** | Identity `appsettings.json` `ServiceTokens:Clients:nexora-notification` (`admin.directory.resolve`) | Secret through `configure-secrets.ps1` |
| **E-C7-4** | `Directory.Packages.props` (MailKit), `Nexora.slnx`, gateway `ocelot.Development.json` + Swagger list, `tools/local-dev` (`common.ps1`, `configure-secrets.ps1`, `start-all.bat`, `stop-all.bat`), runner + kit, App `shared/layout/AppHeader.tsx`, existing suites asserting the exact permission / menu / setting catalogues (e.g. Authorization, RG-20 menu rows, Configuration catalogue counts) | Wiring and assertion updates only |

**User action before S1 runs:** `tools\local-dev\setup-postgres.ps1` (creates `nexora_notification`) and
`configure-secrets.ps1` (new credential `NotificationServiceClientSecret`; SMTP password optional – not needed in Pickup
mode), as for Reporting in C1.

## 4. Implementation sequence

| Step | Content | Gate |
|---|---|---|
| S0 | Snapshot `YOA-pre-P3-C7-<timestamp>.zip`; baseline build | – |
| S1 | Service skeleton from the template, wiring (E-C7-4), Identity client (E-C7-3); health green in the runner | – |
| S2 | Domain + migration `InitialCreate`, catalogue / template seed, permission + setting catalogues | – |
| S3 | User Administration `UserDirectory` (E-C7-2); contacts projection + backfill | – |
| S4 | Rendering, recipients, in-app creation, email queueing, `EmailDispatchWorker`, transports | – |
| S5 | Consumers: `NotificationRequestedV1`, posting exceptions; Workflow contract + consumers (E-C7-1) | – |
| S6 | REST API (inbox, preferences, templates, preview, delivery log, retry), audit | – |
| S7 | App: bell, Notifications page, templates, email log, menu, routes, help | – |
| S8 | `Notifications.Tests.ps1`, catalogue assertion updates, build, frontend checks, complete suite with outage tests, docs; stop | **G3-C7** |

## 5. Test matrix (`tests/runtime/Notifications.Tests.ps1`, runtime only – no unit tests)

| Id | Case |
|---|---|
| NT-00 | Health, catalogue registration (4 permissions, 2 settings), types and global templates seeded |
| NT-01 | Contacts: create / update / deactivate / reactivate a user → `user_contacts`; backfill of pre-existing users |
| NT-02 | `UserDirectory`: service token with `admin.directory.resolve` answers; user token and token without the key refused (GrpcProbe) |
| NT-03 | Approval level 1: holders of the role notified in-app + `.eml` in the Pickup folder; submitter not notified |
| NT-04 | Two-level rule with independence: level 2 opens → level-2 role holders minus the level-1 decider |
| NT-05 | Completion → submitter notified once; auto-approval → nobody; rejection → submitter with comment |
| NT-06 | Posting exception → `accounts.posting-exception.view` holders; burst of 3 coalesced into one unread row (count 3) and one email; discard → nothing |
| NT-07 | `NotificationRequestedV1` by user ids and by permission; duplicate `EventId` → no second row; unknown type → dead letter |
| NT-08 | Preferences: email off for Approvals → `Suppressed (preference)`; mandatory type (`identity.password-reset` test request) still `Queued` |
| NT-09 | `notification.email.enabled = false` for the company → `Suppressed (disabled)`; contact without address → `Suppressed (no_address)` |
| NT-10 | Inbox: own rows only, current company only, read / read-all / archive, unread count + `pollSeconds` |
| NT-11 | Templates: list, company override wins, other company keeps the global text, reset, invalid placeholder 400, conflict 409, preview sends nothing, audit records |
| NT-12 | HTML encoding: a model value with `<script>` arrives encoded in the HTML body |
| NT-13 | Permissions: templates / log / retry refused without the keys; log masks addresses; no secret in answers |
| NT-14 | Menu rows 70 / 80 and routes; `ForeignMenuPermissions` owner `nexora-notification` |
| NT-15 (outage) | SMTP unreachable (Notification restarted in `Smtp` mode against a closed local port, short retry delays) → attempts with back-off → `Failed`; restarted in Pickup mode, Retry → `Sent` |
| NT-16 (outage) | Notification stopped while an approval is submitted → after restart the notification arrives |
| NT-17 (outage) | User Administration stopped → posting exception waits (retry) and is delivered after restart |

## 6. Verification

Build `Nexora.slnx` 0 / 0 (Release + Debug non-incremental), frontend typecheck / lint / production build /
Check-FrontendRules 0 violations, Notifications suite, Workflow suite (E-C7-1), complete runtime suite with outage tests.
No browser checklist (P3-Q20).

## 7. Decisions requiring the user's approval (all **proposed**)

| # | Question | Recommendation | Alternative |
|---|---|---|---|
| N1 | How are approvers of each level learned? | **New Workflow event `ApprovalLevelOpenedV1`** (role, submitter, summary, excluded users) at level 1 and at each next level (E-C7-1) | Notification correlates `ApprovalRequestedV1` + `ApprovalStartedV1` and asks Workflow for the rule over a new gRPC (more coupling, still no event for later levels) |
| N2 | Submitter for completion / rejection | **Optional `InitiatorUserId` / `Reference` on the existing events** | Consume `ApprovalRequestedV1` and match by submission (cross-queue ordering, unknown submissions dead-letter) |
| N3 | Recipient resolution | **User Administration `UserDirectory` gRPC** (role holders, permission holders, contacts) with service token + `admin.directory.resolve` | Project roles / permissions into Notification (duplicates the authorization model) |
| N4 | Template editing | **Company overrides only**; global templates read-only (seed files); Reset deletes the override | Also edit global templates on screen (needs a global-scope permission rule) |
| N5 | Locales | **`en` only** (column kept for later) | Several locales now |
| N6 | Inbox scope | **Current company of the token + company-less rows**; the bell counts the same | All companies of the user in one list (links may point into another company) |
| N7 | Auto-approval | **No notification** (nothing to act on) | Notify the submitter |
| N8 | Email retries | **60 s, 5 min, 15 min, then `Failed`**; manual retry resets attempts (`appsettings`) | Unlimited retries |
| N9 | Posting-exception bursts | **Coalesce unread notifications within 15 min** (one email per window) | One notification per failure |
| N10 | Contacts of existing users | **`ListContacts` backfill at start-up** | Add e-mail to `UserDirectoryEntriesV1` (changes a Phase 1 contract) |
| N11 | `NotificationDeliveredV1` / `FailedV1` (Overview §5) | **Not published in C7** (no consumer); the delivery log and the retry audit cover it | Publish both now |
| N12 | `/notifications` | **Shell page** (bell + user menu), no menu item, no permission, no help entry | Menu item under a new top-level entry |
| N13 | Sprint files of Sprint 15 | **`Notifications.md` now**; `PasswordSelfServiceReset.md` before C8, `DocumentManagement.md` before C9 | All three now |
| N14 | Retention | **No purge in C7** (rows kept; purge with a later housekeeping item) | Purge read notifications after 180 days now |

Cross-service items (each approved separately): **E-C7-1** Workflow contract and publishing, **E-C7-2** User
Administration `UserDirectory`, permission, menu seed and routes, **E-C7-3** Identity service client, **E-C7-4** shared
wiring, MailKit package, App header and existing catalogue assertions (§3.2).

## 8. Risks

| Risk | Mitigation |
|---|---|
| Notification leaks to the wrong people | Recipients from User Administration at processing time, active + assigned to the company, submitter / earlier deciders excluded; NT-03/04/10 |
| Spam from posting-exception bursts | Coalescing (N9), preferences, company e-mail switch |
| SMTP outage loses mail | Database queue + back-off + `Failed` + manual retry; NT-15 |
| Workflow change breaks approvals | Additive event and optional properties only; Workflow suite rerun |
| Template injection / XSS | Placeholders whitelisted, HTML-encoded values, sandboxed preview frame; NT-12 |
| Pickup mode left on in production | Options validation refuses Pickup outside Development |
| Existing suites assert exact catalogues | Updated in S8 as assertion-only changes (E-C7-4) |

## 9. Close-out

Stop for **G3-C7** with: build and frontend results, suite results, deviations, remaining risks. C8 is not started
without the user's go-ahead.

## 10. Implementation record (2026-11-28)

### 10.1 Built

- **Contracts:** `NotificationRequestedV1` (`Notifications/NotificationEvents.cs`); Workflow `ApprovalLevelOpenedV1` and
  optional `InitiatorUserId` / `Reference` on `ApprovalCompletedV1` / `ApprovalRejectedV1`; proto
  `useradmin/v1/user_directory.proto` (`ListRoleHolders`, `ListUsersWithPermission`, `ListContacts`).
- **Workflow (E-C7-1):** `ApprovalAnswers.LevelOpened` – published with `ApprovalStartedV1` (level 1) and on every
  non-final approval; excluded users = submitter, plus earlier deciders under the independence rule; submitter and
  reference on every completion / rejection.
- **User Administration (E-C7-2):** `UserDirectoryGrpcService` (service tokens with `admin.directory.resolve` only),
  `UserDirectory` queries and `UserDirectoryReader`; key `admin.directory.resolve` (catalogue 25 keys); menu items
  `administration.notification-templates` (70) / `administration.email-log` (80) with `ForeignMenuPermissions`; both
  `routes.json` copies.
- **Identity (E-C7-3):** client `nexora-notification` with `admin.directory.resolve` and `config.setting.view` (D-C7-3).
- **Notification service** (`Api/src/Services/Notification`, 7191 / 7192, `nexora_notification`): domain (types,
  templates, in-app notifications, email messages, preferences, contacts, contact sync state); dispatcher (recipients
  active and assigned, idempotency by source key, coalescing, company switch / preference / address suppression);
  consumers (approval level, completion, rejection, posting failure, `NotificationRequestedV1`, user events); contacts
  backfill (`ContactSyncWorker`); `EmailDispatchWorker` (`SKIP LOCKED`, back-off, Failed); transports MailKit SMTP and
  Development Pickup; REST inbox / preferences / templates / preview / email log / retry (audited); catalogue file
  `Catalog/notification-types.json` (7 types, 13 standard templates, transaction-type names and links) refreshed at
  start-up; permission catalogue (4 keys) and settings `notification.poll-seconds`, `notification.email.enabled`;
  migration `InitialCreate`.
- **Wiring (E-C7-4):** `Nexora.slnx`, `ocelot.Development.json` (`/api/v1/notifications` + `{everything}`, OpenAPI),
  gateway Swagger list, `common.ps1`, `configure-secrets.ps1` (`NotificationServiceClientSecret`, optional
  `NotificationSmtpPassword`), `start-all.bat` / `stop-all.bat`, runner and kit (`Get-NotificationTestSettings`, Pickup
  folder per run), `Directory.Packages.props` (MailKit 4.16.0; `System.Security.Cryptography.Pkcs` 10.0.13, D-C7-1).
- **App:** `domains/notifications` – header bell (`NotificationBell`, `useUnreadCount` polling with `pollSeconds`,
  paused while hidden), `/notifications` shell page (inbox, email preferences; also in the user menu), Notification
  templates (list, drawer, live preview in a sandboxed frame, save / reset), Email delivery log (filters, retry);
  menu icons `NotificationOutlined`, `MailOutlined`; help for both administration screens.
- **Tests:** `Notifications.Tests.ps1` NT-00..NT-14, NT-15..NT-17 with outage tests; GrpcProbe mode `directory`;
  AZ-01 (25 User Administration keys) and AZ-02 (Administration sub-menu incl. the two C7 items) updated.

### 10.2 Additions and deviations (for G3-C7)

| # | Item | Note |
|---|---|---|
| D-C7-1 | MimeKit 4.16 references `System.Security.Cryptography.Pkcs` 10.0.0 with two published advisories (the build treats audit warnings as errors) | Patched 10.0.13 referenced directly by Notification.Infrastructure, version pinned centrally |
| D-C7-2 | Standard templates are in the catalogue file next to their types (not a separate `Catalog/templates/*.json` folder) | One file to review; the seeder validates every template against its type before writing |
| D-C7-3 | Client `nexora-notification` also holds `config.setting.view` (E-C7-3 approved `admin.directory.resolve` only) | Found by NT-09: consumers read settings with the service token; without the key the read is refused and the message retried. Same key as the Engine client |
| D-C7-4 | Settings in consumers: a Configuration outage retries the message (the platform provider never guesses settings) | Plan §2 / spec said "defaults"; only a company-less request uses the catalogue default |
| D-C7-5 | `GrpcUserDirectory` and `NotificationSettings` are singletons opening a scope per call; `NotificationStore` / `UserDirectoryReader` public | Wolverine's generated handler code cannot construct internal types or factory-built gRPC clients (Engine `AccountingEventConsumer` pattern) |
| D-C7-6 | `EmailOptions.RetryDelaysSeconds` has no initializer; the defaults 60 / 300 / 900 are in appsettings.json | The configuration binder appends to an initialised array (found by NT-15) |
| D-C7-7 | Test-only: Notification message retries 1 / 3 / 10 / 30 s (other services 1 s); NT-17 uses a permission-addressed `NotificationRequestedV1` | The Sample harness cannot check permissions while User Administration is down |
| D-C7-8 | `NotificationDeliveredV1` / `FailedV1` not published (N11) | As approved |

### 10.3 Verification

- Snapshot `YOA-pre-P3-C7-20261128-102212.zip`. Release + Debug non-incremental 0 / 0. Frontend typecheck, lint,
  production build, Check-FrontendRules 0 violations (438 files, 36 routes, 35 help screens).
- Notifications suite with outage tests **18 / 18** (run 6). Earlier runs found the code defects D-C7-3, D-C7-5,
  D-C7-6 (internal types and factory clients in Wolverine handlers; missing `config.setting.view`; array binding) and
  test defects (posting-exception lookup with a page size above 100, NT-17 harness during the outage).
- **Complete suite with outage tests: 472 / 475.** The three failures, each passing on its own rerun:
  AZ-02 – expected Administration sub-menu without the two C7 items (assertion updated; Authorization 15 / 15);
  NT-15 – port 7191 not yet released when Notification was restarted (test now waits for the ports; Notifications
  18 / 18); RB-15 – closed-C3 run-worker fairness timed out after 240 s under load (no Reporting change in C7;
  ReportingRebuild with outage tests 16 / 16).
- No browser checklist (P3-Q20). Docker not checked (deferred).

---

© 2026 NEXORA. All rights reserved.
