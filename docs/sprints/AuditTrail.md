This file defines **Audit Trail** requirements for this project.
Claude must follow these requirement specifications when generating application.

| Item | Value |
|---|---|
| Work package | 1.7 Audit Service (audit viewer in 1.9) |
| Services | Audit (`nexora_audit`, schema `audit`, 7131/7132); every service publishes through the building block |
| Status | **Approved 2026-11-17** (all proposed defaults Q1–Q13 accepted; revised for `next_step.md` the same day) |
| Depends on | `Phase1_Overview.md` (first in Sprint 2: all later work packages publish audit records) |
| Requirements | `BaseWorkflow.md` §8 (what to audit, required fields, protection against modification, traceability), §2.1 (user access auditing), §5.5 step 10 (denied attempts); plan WP 1.7, §6.5 |

---

## 1. Audit Trail

### 1.1 Audit contract and publishing (every service)
#### Key Entities
- **`AuditRecordedV1`** (integration event, `Nexora.Contracts.IntegrationEvents.Audit`):

| Field | Meaning |
|---|---|
| `EventId`, `OccurredAt`, `CorrelationId`, `OrganizationId`, `UserId` | Standard metadata (correlation stamped automatically, F8) |
| `SourceService` | Publishing service, e.g. `nexora-useradmin` |
| `Category` | `Security`, `UserAdministration`, `Organization`, `Configuration`, `MasterData`, `Transaction`, `Platform`, `Report` (Phase 3, 2026-11-26: Reporting projection runs; report export / print from C6). A new category is deployed to the Audit service **before** any publisher sends it – an unknown category is dead-lettered (replayable), never stored. |
| `Action` | Dotted verb, e.g. `admin.user.deactivated`, `auth.login.failed`, `authz.permission.denied` |
| `Outcome` | `Succeeded`, `Failed`, `Denied` |
| `EntityType`, `EntityId` | Affected entity or transaction reference (BaseWorkflow §8) |
| `Summary` | Short human-readable description (no secrets) |
| `PreviousValues`, `NewValues` | JSON objects of changed fields only |
| `ClientIp`, `UserAgent` | From the originating request when available |
| `Metadata` | Extra JSON (e.g. required permission) |

- **`IAuditPublisher`** (Application building block) with `RecordAsync(...)`; implementation in the Messaging building block publishes through the **same outbox transaction** as the business change, so an audit record exists if and only if the change was committed. Security events without a business transaction (denials, failed logins) use the durable outbox directly.

#### Workflow / Process
1. Command handler changes data → calls `IAuditPublisher.RecordAsync` with previous/new values → `SaveChangesAsync` commits both.
2. RabbitMQ delivers `AuditRecordedV1` to the Audit Service (queue `nexora-audit.…AuditRecordedV1`).

#### Business Rules
- Passwords, tokens, secrets and full request bodies must never appear in any audit field (a value-masking helper removes fields named `password`, `secret`, `token` defensively).
- `PreviousValues`/`NewValues` contain only changed fields; maximum 32 KB each (larger values are truncated with a marker).
- Mandatory audited actions in Phase 1: login success/failure/lock/unlock/logout, refresh-reuse, password change/reset, session revocation, organisation switch, permission and data-scope denials, user/role/permission/assignment/data-scope/organisation changes, settings changes, dead-letter replays.

#### Table Design
None in publishing services.

### 1.2 Audit store (Audit Service)
#### Key Entities
- **AuditRecord**: immutable stored copy of an `AuditRecordedV1` with a global sequence number and a hash chain for tamper evidence.

#### Workflow / Process
1. The consumer receives `AuditRecordedV1`; duplicates (same `EventId`) are ignored (unique index + inbox).
2. Records are written by a **single sequential consumer** (Wolverine listener with sequential processing): in one transaction take `pg_advisory_xact_lock`, read the last `record_hash`, compute `record_hash = SHA-256(canonical JSON of the record fields + previous_hash)`, insert with the next `sequence_number`.
3. Records are never updated or deleted by the service.

#### Business Rules
- **Database protection**: the runtime login role `nexora_audit_app` has `INSERT` and `SELECT` only on `audit_records` (no `UPDATE`, `DELETE`, `TRUNCATE`); a trigger rejects `UPDATE`/`DELETE` for every role except during partition maintenance (§1.4).
- Migrations run with a separate owner connection string (`ConnectionStrings:DatabaseOwner`) so the runtime role needs no DDL rights. This needs a small extension of the Infrastructure building block (migrations may use a different connection string from the runtime DbContext).
- Canonical JSON: fixed field order, UTC ISO-8601 timestamps, no insignificant whitespace; documented so an external tool can recompute the chain.

#### Table Design

TableName :audit_records (partitioned by month on `occurred_at`)

| Field | Purpose | Data Type | Mandatory | Default | Reference Table |
|---|---|---|---|---|---|
| id | Primary key part (the source `EventId`) | uuid | Yes | | |
| sequence_number | Global order of acceptance | bigint | Yes | | |
| occurred_at | When the action happened (partition key) | timestamptz | Yes | | |
| recorded_at | When the Audit Service stored it | timestamptz | Yes | now() | |
| source_service | Publishing service | varchar(100) | Yes | | |
| category | Audit category | varchar(30) | Yes | | |
| action | Dotted action name | varchar(150) | Yes | | |
| outcome | `Succeeded`, `Failed`, `Denied` | varchar(30) | Yes | | |
| user_id | Acting user (null for anonymous/system) | varchar(100) | No | | |
| organization_id | Organisation context | uuid | No | | |
| entity_type | Affected entity type | varchar(150) | No | | |
| entity_id | Affected entity / transaction reference | varchar(150) | No | | |
| summary | Human-readable summary | varchar(500) | Yes | | |
| previous_values | Changed fields before | jsonb | No | | |
| new_values | Changed fields after | jsonb | No | | |
| client_ip | Client address | varchar(45) | No | | |
| user_agent | Client user agent | varchar(512) | No | | |
| correlation_id | Correlation reference (BaseWorkflow §8) | varchar(64) | No | | |
| metadata | Extra context | jsonb | No | | |
| previous_hash | `record_hash` of the preceding record | char(64) | Yes | | |
| record_hash | SHA-256 of this record + `previous_hash` | char(64) | Yes | | |

Primary key (`id`, `occurred_at`); unique (`sequence_number`, `occurred_at`); indexes (`occurred_at`), (`user_id`, `occurred_at`), (`organization_id`, `occurred_at`), (`entity_type`, `entity_id`), (`correlation_id`). Not auditable itself (no created/modified columns).

TableName :audit_chain_checkpoints

| Field | Purpose | Data Type | Mandatory | Default | Reference Table |
|---|---|---|---|---|---|
| id | Primary key | uuid | Yes | | |
| last_sequence_number | Last record covered by the checkpoint | bigint | Yes | | |
| last_record_hash | Hash at that point (verification anchor after partitions are dropped) | char(64) | Yes | | |
| reason | `PartitionDropped`, `Manual` | varchar(30) | Yes | | |
| created_at | When it was taken | timestamptz | Yes | now() | |

### 1.3 Query and integrity verification
#### Workflow / Process
1. `GET /api/v1/audit/records?from&to&userId&organizationId&category&action&outcome&entityType&entityId&correlationId&page&pageSize` (`audit.record.view`); `from`/`to` mandatory, maximum 93 days per query; newest first.
2. `GET /api/v1/audit/records/{id}` (`audit.record.view`) with previous/new values.
3. `POST /api/v1/audit/integrity-check` `{ from, to }` (`audit.integrity.verify`): recomputes the chain over the range (starting from the nearest checkpoint) and returns `{ checked, firstBrokenSequence?, status }`.
4. Every query of the audit trail is itself audited (`audit.records.queried`, filters in metadata).

#### Business Rules
- Data scope: users see records of organisations they are assigned to; records without organisation (e.g. failed logins) require `audit.record.view` in the root organisation or the System Administrator role.
- The audit trail is read-only through the API; there is no edit or delete endpoint.

#### Table Design
Uses `audit_records`, `audit_chain_checkpoints`.

### 1.4 Retention
#### Workflow / Process
1. `Audit:RetentionMonths` (Q5, proposed 84 = 7 years) and `Audit:PartitionMaintenanceEnabled` in configuration.
2. A daily maintenance job (owner connection) creates next month's partition in advance, and, when enabled, records a checkpoint and drops whole partitions older than the retention period.

#### Business Rules
- Only whole months are dropped; nothing inside the retention period can be removed.
- Each drop is itself audited (`audit.partition.dropped`, months and record counts).
- Export/archiving before drop is out of scope for Phase 1 (Phase 3 report export).

#### Table Design
Uses `audit_chain_checkpoints`.

### 1.5 Permissions and UI
- Permissions: `audit.record.view`, `audit.integrity.verify`.
- UI `Administration → Audit log`: filter bar (date range, user, organisation, category, action, outcome, entity, correlation id), results table, detail drawer showing previous/new values as a field-level diff, *Verify integrity* action.
- Login history viewer is in Identity (`IdentityAndAuthentication.md` §1.10).

---

## 2. Acceptance criteria
- Creating, editing and deactivating a user produces audit records with correct previous/new values and the request's correlation id.
- A failed login and a 403 denial each produce one record with outcome `Failed`/`Denied`.
- `UPDATE audit.audit_records ...` as the runtime role fails (permission denied); a direct update by the owner fails because of the trigger.
- Tampering with a record in a test database makes `integrity-check` report the first broken sequence number.
- Redelivering the same `AuditRecordedV1` does not create a second record.
- No audit record contains a password or token value.

## CLAUDE **Important**
- Claude **must** show the execution task plans before directly modifying the existing code for any changes
- Audit records are published in the same outbox transaction as the change they describe; never publish audit separately after commit
- Never add update or delete endpoints, and never grant UPDATE/DELETE to the runtime role
