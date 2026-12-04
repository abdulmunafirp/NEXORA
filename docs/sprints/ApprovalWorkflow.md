This file defines **Approval Workflow** requirements for this project.
Claude must follow these requirement specifications when generating application.

| Item | Value |
|---|---|
| Work package | 2.4 Workflow Service MVP (frontend part of 2.7) |
| Service | Workflow (`nexora_workflow`, schema `workflow`, 7171/7172); `ApproverCheck` gRPC in User Administration |
| Status | Decisions accepted 2026-11-21 (P2A-Q6, Q7, Q8) · **awaiting review** |
| Depends on | `Phase2A_Overview.md`, `JournalManagement.md` (approval messages), `RolePermissionManagement.md` (roles per organisation), `DataAccessScopes.md` |
| Decisions | Approval is separate from business permissions (BaseWorkflow §5.7); notifications are Phase 3 (no email / in-app alerts in 2A) |
| Requirements | `BaseWorkflow.md` §5.7 (configurable rules: type, amount, organisation, branch, role, level; segregation of duties); plan WP 2.4, §6.4 |

---

## 1. Approval Workflow

### 1.1 Service skeleton (C7)
The Workflow Service is cloned from the Sample template. It is generic: it approves "transactions" identified by a type and an id; in 2A the only type is `accounts.journal`. Later modules (purchase orders, payments) reuse it with new types.

#### Workflow / Process
1. Create the service (overview §3), database `nexora_workflow`, schema `workflow`; organisation projection as in `ChartOfAccounts.md` §1.1 (used for branch ancestry).
2. Register the permission catalogue (§1.6) and the setting `accounts.journal.approval-required`.
3. Consume `ApprovalRequestedV1` and `ApprovalWithdrawnV1`; publish `ApprovalStartedV1`, `ApprovalCompletedV1`, `ApprovalRejectedV1`.

#### Business Rules
- Transaction types are registered in configuration (`Workflow:TransactionTypes`, 2A: `accounts.journal` with display name "Journal"); an unknown type in a request → the request is rejected with `ApprovalRejectedV1` reason `workflow.unknown_type` and logged.

#### Table Design
See §1.2 and §1.3.

### 1.2 Approval rules (P2A-Q6)

#### Key Entities
- **ApprovalRule**: for one transaction type and company, optionally one branch, an amount range, ordered levels with an approver role each, and the independence flag.

#### Workflow / Process
1. Create / edit / deactivate rules (`workflow.rule.configure`) → audit (category `Configuration`, previous/new values).
2. Rule selection when a request arrives:
   1. active rules of the company and transaction type;
   2. matching branch: a rule with `organization_unit_id` matches when the request's branch is that unit or below it; rules without a unit match every request;
   3. matching amount: `amount_from ≤ amount` and (`amount_to` is null or `amount < amount_to`);
   4. most specific branch first (deepest unit, then company-wide), then lowest `priority`, then oldest `created_at`.
3. A rule matches → instance created (§1.3), `ApprovalStartedV1`.
4. No rule matches → if the company setting `accounts.journal.approval-required` is **false** (default): auto-approve → `ApprovalCompletedV1 { AutoApproved = true }`, an instance is still stored with status `AutoApproved` for the trail; if **true**: `ApprovalRejectedV1` with reason `workflow.no_rule` ("No approval rule applies – contact your administrator").

#### Business Rules
- `amount_from` ≥ 0; `amount_to` > `amount_from` when set; amounts in the company's base currency.
- 1 to `Workflow:MaxLevels` (default 5) levels, numbered 1..n without gaps; each level has one role of the company; the same role may appear on several levels (then different users must approve, see §1.3).
- Two active rules of the same company, type and unit with overlapping amount ranges **and** the same priority → 409 `workflow.rule_ambiguous` (selection stays deterministic).
- The rules screen warns when a level's role has no active holder (via `ApproverCheck.GetRoleHolders`); requests matching such a rule still create an instance and wait (the initiator can withdraw).
- Changes never affect running instances (each keeps a rule snapshot).
- No physical delete; rules are deactivated.

#### Table Design

TableName :approval_rules

| Field | Purpose | Data Type | Mandatory | Default | Reference Table |
|---|---|---|---|---|---|
| id | Primary key | uuid | Yes | | |
| organization_id | Company | uuid | Yes | | organizations |
| organization_unit_id | Branch (null = company-wide) | uuid | No | | organizations |
| transaction_type | e.g. `accounts.journal` | varchar(100) | Yes | | |
| name | Display name | varchar(200) | Yes | | |
| amount_from | Lower bound (inclusive) | numeric(19,4) | Yes | 0 | |
| amount_to | Upper bound (exclusive; null = no limit) | numeric(19,4) | No | | |
| require_independent_approver | Initiator may not approve; one user decides at most one level | boolean | Yes | true | |
| priority | Tie-breaker (lower first) | integer | Yes | 100 | |
| active | Whether the rule is used | boolean | Yes | true | |

Indexes: (`organization_id`, `transaction_type`, `active`).

TableName :approval_rule_levels

| Field | Purpose | Data Type | Mandatory | Default | Reference Table |
|---|---|---|---|---|---|
| id | Primary key | uuid | Yes | | |
| rule_id | Rule (cascade) | uuid | Yes | | approval_rules |
| level | 1..n | smallint | Yes | | |
| approver_role_id | Role in User Administration | uuid | Yes | | (User Administration roles) |
| approver_role_name | Role name at the time of saving (display) | varchar(200) | Yes | | |

Unique (`rule_id`, `level`). Changes audited through the rule.

### 1.3 Approval instances, decisions and segregation of duties (P2A-Q8)

#### Key Entities
- **ApprovalInstance**: one approval of one submission, with the chosen rule's snapshot and the current level.
- **ApprovalStep**: one decision per level.

#### Workflow / Process
1. Request arrives (idempotent on `SubmissionId`) → rule selection (§1.2) → instance `Pending`, `current_level = 1`, snapshot of rule and levels → `ApprovalStartedV1`.
2. **Approve** `POST /api/v1/workflow/approvals/{instanceId}/approve { comment?, rowVersion }`:
   - instance `Pending`; caller holds the current level's role in the company (`ApproverCheck.HoldsRole`, always fresh, never cached); segregation checks below; caller's data scope covers the instance's branch.
   - step recorded; if it was the last level → instance `Approved` → `ApprovalCompletedV1 { ApprovedBy[] }`; otherwise `current_level + 1`.
3. **Reject** `POST /…/{instanceId}/reject { comment, rowVersion }`: same checks; comment 5–1000 characters required → instance `Rejected` → `ApprovalRejectedV1`.
4. **Withdraw** (`ApprovalWithdrawnV1` from the Engine) → a `Pending` instance becomes `Withdrawn`; other statuses unchanged (logged).
5. Every decision: audit (category `Transaction`, action `workflow.approval.approved|rejected`, instance, level, role, comment) in the same transaction as the outbox message.

#### Business Rules
- **Segregation of duties** when `require_independent_approver` (default true):
  - the initiator can never approve or reject their own submission → 403 `workflow.initiator_cannot_decide`;
  - one user decides at most one level of an instance → 403 `workflow.already_decided`.
- When the flag is false, the initiator may approve if they hold the role (small companies); the Engine still records who approved.
- Concurrent decisions on the same level: `xmin` row version → the second gets 409 `concurrency_conflict`.
- Role membership is checked at decision time (a user who lost the role cannot decide; a new holder can).
- `ApprovalCompletedV1` carries `RequireIndependentApprover` and `ApprovedBy[]`, so the Engine can re-check at posting (`PostingEngine.md` §1.2, second line of defence).
- Instances are never deleted.
- **System Administrator** (next_step 2026-11-24, `Phase2A_NextStep_Plan.md` NS4-1/NS4-2): a holder of the system-defined System Administrator role (data-scope flag from User Administration, checked in the API) may decide the current level of any pending instance of the company without holding the level's role and regardless of branch data scope; *My approvals* lists every pending instance they may decide. Segregation of duties still applies (own submission → 403 `workflow.initiator_cannot_decide`; one user one level → 403 `workflow.already_decided`). Such steps carry `system_override = true` and the audit record has `override = true`.
- **Bulk approval** `POST /api/v1/workflow/approvals/bulk-approve { items: [{ instanceId, rowVersion }], comment? }` (`workflow.approval.decide`): 1..`Workflow:BulkApprovalMaxItems` (default 100) distinct items, else 400 `workflow.bulk_invalid`; each item runs the single approval in its own transaction (same checks, audit, outbox); answer 200 `{ requested, approvedCount, failedCount, items: [{ instanceId, approved, status, code, message }] }` with the code a single approval would return (e.g. `workflow.not_approver`, `workflow.not_pending`, `concurrency_conflict`, `not_found`).

#### Table Design

TableName :approval_instances

| Field | Purpose | Data Type | Mandatory | Default | Reference Table |
|---|---|---|---|---|---|
| id | Primary key | uuid | Yes | | |
| submission_id | Engine submission (unique; idempotency) | uuid | Yes | | |
| transaction_type | e.g. `accounts.journal` | varchar(100) | Yes | | |
| transaction_id | Journal id | uuid | Yes | | |
| organization_id | Company | uuid | Yes | | organizations |
| organization_unit_id | Branch of the transaction | uuid | No | | organizations |
| amount, currency_code | Base amount and currency | numeric(19,4), char(3) | Yes | | |
| initiator_user_id | Submitting user | uuid | Yes | | |
| summary | Display summary from the request (draft number, date, narration, line count) | jsonb | Yes | | |
| rule_id | Chosen rule (null = auto-approved) | uuid | No | | approval_rules |
| rule_snapshot | Rule and levels at selection | jsonb | No | | |
| current_level | Level waiting for a decision | smallint | Yes | 1 | |
| status | `Pending` / `Approved` / `Rejected` / `Withdrawn` / `AutoApproved` | varchar(30) | Yes | | |
| completed_at | Final decision time | timestamptz | No | | |

Indexes: unique (`submission_id`); (`organization_id`, `status`); (`transaction_type`, `transaction_id`). Implements `IOrganizationScoped` + `IUnitScoped`.

TableName :approval_steps

| Field | Purpose | Data Type | Mandatory | Default | Reference Table |
|---|---|---|---|---|---|
| id | Primary key | uuid | Yes | | |
| instance_id | Instance | uuid | Yes | | approval_instances |
| level | Level decided | smallint | Yes | | |
| approver_role_id | Role required | uuid | Yes | | |
| decided_by_user_id | User who decided | uuid | Yes | | |
| decided_by_name | Display name at the time | varchar(200) | Yes | | |
| decision | `Approved` / `Rejected` | varchar(30) | Yes | | |
| comment | Comment (required for rejection) | varchar(1000) | No | | |
| decided_at | Time | timestamptz | Yes | | |
| independent | Copy of the rule's `require_independent_approver` | boolean | Yes | | |
| system_override | Decided by a System Administrator without the level's role (migration `ApprovalStepOverride`) | boolean | Yes | false | |

Unique (`instance_id`, `level`); unique (`instance_id`, `decided_by_user_id`) where `independent` (one user, one level). Append-only.

### 1.4 ApproverCheck gRPC in User Administration

#### Workflow / Process
New proto `Protos/workflow/v1/approver_check.proto`, served by User Administration:

| Method | Request → Response | Use |
|---|---|---|
| `ApproverCheck.HoldsRole` | user id, role id, organisation id → holds (user active and role assigned in that company) | Decision check |
| `ApproverCheck.GetUserRoles` | user id, organisation id → role ids | "My approvals" query |
| `ApproverCheck.GetRoleHolders` | role id, organisation id → active users (id, display name) | Rules screen warning, approver names in the trail |
| `ApproverCheck.ListRoles` | organisation id → active roles (id, name) | Role picker on the rules screen |

#### Business Rules
- Service-to-service only (internal gRPC port; service identity required); answers come from the User Administration database, not from the permission cache, so they are current.

#### Table Design
None (User Administration data).

### 1.5 REST API, events, user interface

#### Workflow / Process

| Method and path | Permission | Notes |
|---|---|---|
| `GET /api/v1/workflow/approvals/mine` | `workflow.approval.view` | Pending instances whose current level's role the caller holds (via `GetUserRoles`), excluding ones the caller may not decide (initiator / already decided); list conventions |
| `GET /api/v1/workflow/approvals/history` | `workflow.approval.view` | Steps the caller decided |
| `GET /api/v1/workflow/approvals/{instanceId}` | `workflow.approval.view` | Instance with snapshot and steps (caller must be eligible, the initiator, or hold `workflow.rule.view`) |
| `GET /api/v1/workflow/approvals/by-transaction/{type}/{id}` | `workflow.approval.view` | Trail for the journal view |
| `POST /api/v1/workflow/approvals/{instanceId}/approve`, `/reject` | `workflow.approval.decide` | §1.3 |
| `GET /api/v1/workflow/instances` | `workflow.rule.view` | All instances of the company (administration / monitoring) |
| `GET/POST /api/v1/workflow/rules`, `GET/PUT /…/rules/{id}`, `POST /…/rules/{id}/deactivate|reactivate` | `workflow.rule.view` / `workflow.rule.configure` | §1.2 |
| `GET /api/v1/workflow/roles` | `workflow.rule.view` | Role picker (`ListRoles`) |

| Event | Payload (besides standard metadata) |
|---|---|
| `ApprovalStartedV1` | `SubmissionId`, `TransactionType`, `TransactionId`, `InstanceId`, `RuleId`, `LevelCount` |
| `ApprovalCompletedV1` | `SubmissionId`, `TransactionType`, `TransactionId`, `InstanceId`, `AutoApproved`, `RequireIndependentApprover`, `ApprovedBy[]` (user ids) |
| `ApprovalRejectedV1` | `SubmissionId`, `TransactionType`, `TransactionId`, `InstanceId`, `RejectedBy`, `Comment`, `ReasonCode` (`workflow.rejected` / `workflow.no_rule` / `workflow.unknown_type`) |

UI:
- **Accounts → My approvals** (`/accounts/approvals`): tabs *Pending* and *Decided*; table with transaction (draft number → opens the journal in a drawer, read-only, lines and totals), date, branch, amount, initiator, level `n of m`, waiting since; **Approve** (optional comment) and **Reject** (comment required) buttons on the row **and in the details drawer**; row checkboxes with **Approve selected (n)** (bulk, optional common comment, result list of approved / failed items with reasons); after a decision the row leaves the list.
- **Accounts → Approval rules** (`/accounts/approval-rules`): `DataTable` of rules (organization name, amount range, levels, independent flag, priority, active); drawer form (Add and Edit) with a searchable **Organization Name** select (empty = whole company) and a level editor (add / remove / reorder levels, role picker), warning tags for roles without holders; deactivate / reactivate.
- Journal view (C9): approval trail timeline (levels, decisions, comments, times).
- Help content: `approvalsHelp.ts` for `/accounts/approvals` (what appears here, segregation of duties, comments, what happens next) and `approvalRulesHelp.ts` for `/accounts/approval-rules` (selection order, amount ranges, levels, independence, the `approval-required` setting).
- PDF export of the rules list (`createPdf`, export key `workflow.rules`).

#### Business Rules
- Message consumers idempotent (inbox + `processed_integration_events`); `ApprovalRequestedV1` duplicates return the existing instance's answer again.
- The UI never decides eligibility on its own; buttons are shown for listed items and the API checks again.

#### Table Design
None.

### 1.6 Permissions

| Permission | Use |
|---|---|
| `workflow.approval.view` | My approvals, own history, trails |
| `workflow.approval.decide` | Approve / reject (eligibility still by the rule's role) |
| `workflow.rule.view` | Rules, all instances |
| `workflow.rule.configure` | Create / edit / deactivate rules |

---

## 2. Acceptance criteria
- No active rule and `approval-required` false → the journal becomes Approved automatically and an `AutoApproved` instance exists; with `approval-required` true → Rejected with `workflow.no_rule`.
- A branch rule beats a company rule; amount ranges select the right rule; equal-priority overlapping rules → 409 on save.
- A two-level rule needs two different users holding the level roles; the same user deciding level 2 after level 1 → 403.
- The initiator approving their own journal with independence required → 403 `workflow.initiator_cannot_decide`; allowed when the flag is false and they hold the role.
- A user without the level's role gets 403 even with `workflow.approval.decide`; after the role is granted it works without re-login.
- Reject without a comment → 400; reject → journal Rejected with the comment.
- Withdraw while Pending → instance Withdrawn, journal Draft; a decision afterwards → 409.
- Duplicate `ApprovalRequestedV1` creates one instance; two simultaneous approvals on one level → one 409.
- *My approvals* lists only items the caller may decide, within their data scope.
- Every rule change and decision is audited.

## CLAUDE **Important**
- Claude **must** show the execution task plans before directly modifying the existing code for any changes
- Keep the Workflow Service generic (transaction type + id); no accounting logic inside it
- Never hardcode approval levels, roles or amounts; they are rule data
