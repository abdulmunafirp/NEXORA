# Notifications

| Item | Value |
|---|---|
| Phase / checkpoint | 3 – **C7** (Sprint 15: Notification service, email, in-app inbox, templates, preferences, approval and posting-exception notifications, UI) |
| Status | **Approved 2026-11-28 (G1-C7); built and closed 2026-11-28 (G3-C7 approved)** (with `docs/implementation/Phase3_C7_Task_Plan.md` §7 decisions N1–N14 and cross-service items E-C7-1..4) |
| Services | **Notification (new)**; User Administration (`UserDirectory` gRPC, E-C7-2); Workflow (additive approval contract, E-C7-1); Identity (service client, E-C7-3); App |
| Depends on | `ApprovalWorkflow.md` (rules, levels by role, independence rule), `PostingEngine.md` / `AccountingEventMapping.md` (posting exceptions), `UserManagement.md` (user events), `RolePermissionManagement.md` (roles per organisation, System Administrator grants all) |
| Decisions | P3-Q11 (polling, 60 s), P3-Q12 (MailKit SMTP; Pickup directory in Development), P3-Q13 (seeded templates, organisation override, email opt-out except mandatory), P3-Q14 (recipients resolved by User Administration, submitter excluded), P3-Q19 (7191 / 7192, `nexora_notification`) |
| Author | admin@nexroa.com |
| Copyright | © 2026 NEXORA |

---

## 1. Notification service

Cloned from the Sample template like Reporting (C1): Clean Architecture, outbox / inbox, retry + database dead letters,
migrations and seed at start-up under the advisory lock, health, OpenAPI, OpenTelemetry. HTTP 7191, gRPC 7192 (no gRPC
service in C7), database `nexora_notification`, schema `notification`, gateway route `/api/v1/notifications/{everything}`,
service client `nexora-notification`. Ports, connection strings, SMTP endpoint and the Pickup folder come from
configuration – none hardcoded.

### 1.1 Notification types (catalogue)

Seeded from `Catalog/notification-types.json` (like the event catalogue); the file is the source, the table a copy
refreshed at start-up. A type has: code, category, title, channels allowed (`InApp`, `Email`), **mandatory** flag
(preferences cannot switch it off), allowed placeholders, default link.

| Code | Category | Channels | Mandatory | Raised by | In C7 |
|---|---|---|---|---|---|
| `approval.requested` | Approvals | InApp, Email | no | Workflow `ApprovalLevelOpenedV1` (E-C7-1) | **yes** |
| `approval.completed` | Approvals | InApp, Email | no | Workflow `ApprovalCompletedV1` | **yes** |
| `approval.rejected` | Approvals | InApp, Email | no | Workflow `ApprovalRejectedV1` | **yes** |
| `posting.exception` | Accounting | InApp, Email | no | Engine `AccountingPostingFailedV1` | **yes** |
| `report.ready` | Reports | InApp, Email | no | `NotificationRequestedV1` (Reporting, C10) | catalogue + templates only |
| `projection.drift` | Reports | InApp, Email | no | `NotificationRequestedV1` (Reporting, later) | catalogue + templates only |
| `identity.password-reset` | Security | Email | **yes** | `NotificationRequestedV1` (Identity, C8) | catalogue + templates only |

### 1.2 Templates

- One seeded **global** template per type × channel, locale `en` (`Catalog/templates/*.json`): subject (email),
  title (in-app), plain body, HTML body (email).
- `{{placeholder}}` substitution from the request's model; only the type's allowed placeholders; values are
  **HTML-encoded** in the HTML body; a missing value renders empty and is logged once.
- **Organisation override:** editing a template in a company stores an override for that company (N4); the override
  wins over the global template for that company's notifications; **Reset to standard** deletes the override.
  Global templates change only through the seed files.
- Save validates: unknown placeholder, empty subject / title / body, length limits (subject 200, title 200, body
  8 000) → 400 `notification.template_invalid` with the field.
- **Preview** renders a template (saved or the draft in the request) with the type's sample model and returns
  subject, title, plain and HTML text; nothing is sent.
- Customise and reset are audited (category `Configuration`, entity `NotificationTemplate`).

### 1.3 Recipients

| Type | Recipients | Excluded |
|---|---|---|
| `approval.requested` | Active holders of the **level's approver role** in the company (`UserDirectory.ListRoleHolders`) | The submitter; with the independence rule also every user who decided an earlier level (Workflow sends the list) |
| `approval.completed` / `.rejected` | The submitter | Not sent when auto-approved (N7) or when the submitter rejected / withdrew it themselves |
| `posting.exception` | Active holders of `accounts.posting-exception.view` in the company (`UserDirectory.ListUsersWithPermission`) | Discards (`ReasonCode` = discarded) raise nothing |
| `NotificationRequestedV1` | The listed user ids, **or** the holders of a permission in the request's company | Inactive users; users not assigned to the company |

System Administrators are holders of every permission (`GrantsAll`) and are included. Roles are assigned per company,
not per branch, so recipients match exactly the users Workflow lets decide (`ApproverCheck.GetRoleHolders`). A
recipient must be an **active contact** (`user_contacts`) assigned to the company; others are skipped and logged.

### 1.4 `NotificationRequestedV1` (command, new contract)

`NotificationRequestedV1(string TypeCode, IReadOnlyList<Guid> RecipientUserIds, string? RecipientPermission,
IReadOnlyDictionary<string, string> Model, string? Link)` on the standard event base (`EventId` = request id,
`OrganizationId` = company, `CorrelationId`). Exactly one of user ids / permission; unknown type or model keys outside
the type's placeholders → dead-lettered with a logged reason (a coding error, not a retry case). Idempotent by
`EventId`. No producer in C7 (C8 / C10 publish it); the suite publishes test requests through RabbitMQ.

### 1.5 Processing

1. A consumer (one per source event) resolves the recipients (gRPC with the service token, deadline and retries; User
   Administration down → the message is retried and waits in the queue – nothing lost, nothing sent twice).
2. For each recipient, in one transaction with the processed-event mark: one **in-app notification** (always, if the
   type allows InApp) and, if the type allows Email, one **email message**:
   - `Queued` when email is enabled for the company (`notification.email.enabled`), the user has not switched email
     off for the category (ignored for mandatory types) and the contact has an email address;
   - otherwise `Suppressed` with the reason (`disabled`, `preference`, `no_address`).
3. Rendering uses the company override or the global template at processing time; the rendered subject / title /
   bodies are stored (the inbox and the log show what was sent even if the template changes later).
4. **Posting exceptions are coalesced** (N9): while a user has an **unread** `posting.exception` notification for the
   company created within `Notification:PostingExceptionCoalesceMinutes` (15), a new failure increases its count
   ("3 posting exceptions …") instead of adding a notification, and no further email is queued.

### 1.6 Email delivery

- `EmailDispatchWorker` claims due `Queued` messages (`FOR UPDATE SKIP LOCKED`, batch `Notification:Email:BatchSize`),
  sends through `IEmailTransport`, sets `Sent` (sent at) or schedules the next attempt with
  `Notification:Email:RetryDelaysSeconds` (`60,300,900`); after the last attempt → **`Failed`** with the last error
  (SMTP status text; never credentials).
- Transport by `Notification:Email:Mode`: **`Smtp`** (MailKit: host, port, `SecureSocketOptions`, user name, sender
  name / address from configuration; password in user secrets `Notification:Email:Password`) or **`Pickup`** (writes
  `<message id>.eml` to `Notification:Email:PickupDirectory`; **Development only** – refused at start-up elsewhere).
- Multipart message (plain + HTML), `Message-Id` = the email message id (a retry never creates a second message row).
- **Retry** by an administrator: `Failed` → `Queued` with attempts reset (`notification.delivery.retry`), audited.
- Email addresses are **masked** in every list (`j***@example.com`); the full address is only in the message row and
  the transport. Emails contain the template's summary and a link – no tokens (except the C8 reset link).

### 1.7 In-app inbox

- Rows of the caller only (`sub`), for the **current company** of the token plus company-less (security) rows (N6).
- Unread count with `pollSeconds` (setting `notification.poll-seconds`) in the same answer, so the bell needs no
  settings call.
- Mark read, mark all read, archive (archived rows leave the inbox, stay in the "Archived" filter); no delete.

### 1.8 Preferences

Per user and **category**: email on / off (default on). In-app is always on. Mandatory types ignore the switch. The
list shows every category with its types and whether it contains mandatory types.

### 1.9 Contacts projection

`user_contacts` (user id, username, display name, email, active, company ids) from `UserCreatedV1`, `UserUpdatedV1`,
`UserDeactivatedV1`, `UserReactivatedV1` (newest `OccurredAt` wins). Users created before the service existed are
loaded at start-up and on demand through `UserDirectory.ListContacts` (paged, service token) – the existing resync
event carries no email (N10).

---

## 2. REST API (`/api/v1/notifications`, gateway route, Bearer)

| Method / path | Permission | Notes |
|---|---|---|
| `GET /` `?status=unread\|all\|archived&pageNumber=&pageSize=` | signed in | Own rows, current company + company-less, newest first |
| `GET /unread-count` | signed in | `{ count, pollSeconds }` |
| `POST /{id}/read`, `POST /read-all`, `POST /{id}/archive` | signed in | Own rows only (others → 404) |
| `GET /preferences`, `PUT /preferences` | signed in | Categories with email on / off; mandatory shown locked |
| `GET /templates` | `notification.template.view` | Types × channels for the current company: effective text, `overridden` flag |
| `GET /templates/{type}/{channel}` | `notification.template.view` | Effective + global text, placeholders, sample model |
| `PUT /templates/{type}/{channel}` | `notification.template.configure` | Saves the company override (row version, 409 on conflict) |
| `DELETE /templates/{type}/{channel}` | `notification.template.configure` | Reset to standard (removes the override) |
| `POST /templates/{type}/{channel}/preview` | `notification.template.view` | Draft or saved text with the sample model |
| `GET /emails` `?status=&type=&from=&to=&pageNumber=&pageSize=` | `notification.delivery.view` | Current company's messages, address masked |
| `POST /emails/{id}/retry` | `notification.delivery.retry` | `Failed` only (else 409 `notification.email_not_failed`) |

Errors follow the platform problem format (`notification.template_invalid`, `notification.not_found`,
`dependency_unavailable`).

---

## 3. Settings, permissions, menu

| Setting | Type | Default | Scope | Validation |
|---|---|---|---|---|
| `notification.poll-seconds` | Integer | 60 | Global | 15–600 |
| `notification.email.enabled` | Boolean | true | Global + organisation | – |

Technical limits stay in `appsettings.json` (`Notification:Email:*`, `Notification:PostingExceptionCoalesceMinutes`,
`Notification:Contacts:*`).

Permissions (Notification catalogue): `notification.template.view`, `notification.template.configure`,
`notification.delivery.view`, `notification.delivery.retry`. Own inbox and preferences need no key. User Administration
adds `admin.directory.resolve` (service clients only – granted to `nexora-notification`).

| Menu item | Route | Permission | Order |
|---|---|---|---|
| Administration › Notification templates | `/administration/notification-templates` | `notification.template.view` | 70 |
| Administration › Email delivery log | `/administration/email-log` | `notification.delivery.view` | 80 |

`/notifications` (inbox + preferences) is a **shell page** like the profile – reached from the header bell and the user
menu, no menu item, no permission (N12).

---

## 4. Screens

- **Header bell** (`AppHeader`, left of the organisation switcher): badge with the unread count, polled every
  `pollSeconds` while the tab is visible; the popover lists the latest 5 unread (title, time, type icon), "Mark all
  read" and "View all"; a click marks read and opens the link.
- **Notifications** (`/notifications`): tabs *Inbox* (filter Unread / All / Archived, mark read, archive, open link) and
  *Preferences* (category switches, mandatory ones locked with a note).
- **Notification templates** (`/administration/notification-templates`): DataTable of types × channels (category,
  channel, overridden); drawer with subject / title / plain / HTML fields, placeholder list (click to insert), live
  preview (plain and sanitised HTML in a sandboxed frame), Save, Reset to standard.
- **Email delivery log** (`/administration/email-log`): DataTable (created, type, recipient masked, subject, status,
  attempts, last error, sent at), filters, Retry on Failed rows.
- Help per menu screen; `ScreenHelpButton` in every page; both `routes.json` copies identical.

---

## 5. Acceptance criteria

| # | Criterion |
|---|---|
| NT-AC1 | An approval level opening notifies every active holder of the level's role in the company – in-app and email – but **never the submitter**, nor earlier deciders under the independence rule |
| NT-AC2 | Approval completion / rejection notifies the submitter once; auto-approval notifies nobody |
| NT-AC3 | A posting exception notifies the holders of `accounts.posting-exception.view`; repeated failures within the window are coalesced |
| NT-AC4 | Every message is processed once (duplicates and redelivery create nothing new); User Administration or Notification outage delays but never loses notifications |
| NT-AC5 | Email honours the company switch, preferences (except mandatory types) and missing addresses (`Suppressed`); failed sends are retried with back-off, then `Failed`, visible and retryable |
| NT-AC6 | Templates: company override wins, reset restores the global text, placeholders validated and HTML-encoded, preview sends nothing |
| NT-AC7 | Inbox: users see only their own rows of the current company; read / read-all / archive; unread count with `pollSeconds` |
| NT-AC8 | Permissions on templates and the delivery log; addresses masked; no SMTP credentials or secrets in answers or logs |

## 6. As built in C7 (2026-11-28; `Phase3_C7_Task_Plan.md` §10)

- Everything in §1–§5 is implemented as specified, with these differences: the standard templates live in the
  catalogue file next to their types (`Catalog/notification-types.json`); a Configuration outage retries a message
  instead of using setting defaults (settings are never guessed); the `nexora-notification` client also holds
  `config.setting.view`; `NotificationDeliveredV1` / `FailedV1` are not published.
- `/notifications` is also reachable from the user menu. Inbox, bell and count follow the token's company.
- Templates: global texts are read-only and refreshed from the catalogue at every start; a company's override is shown
  as "Company text" and removed by "Reset to standard".
- Development email: `Notification:Email:Mode` = `Pickup` writes `<email id>.eml` to the Pickup folder
  (`%LOCALAPPDATA%\Nexora\local-dev\mail-pickup`); any other environment must use `Smtp`.

## CLAUDE **Important**
- Show the execution task plan (`Phase3_C7_Task_Plan.md`) before changing existing code; Workflow, User Administration,
  Identity, Contracts and building-block changes need their own approval (E-C7-1..4).
- Notification never queries another service's database; recipients come from User Administration gRPC, contacts from
  user events. SMTP settings and the Pickup folder come from configuration; the SMTP password only from user secrets.
- No unit tests; runtime suite `Notifications.Tests.ps1` NT-xx.

© 2026 NEXORA. All rights reserved.
