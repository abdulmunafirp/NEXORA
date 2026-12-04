# Audit Service – Technical Design (Phase 1, WP 1.7)

| Item | Value |
|---|---|
| Service | `nexora-audit` (`Api/src/Services/Audit`), database `nexora_audit`, schema `audit`, local HTTP 7131 |
| Requirements | `docs/sprints/AuditTrail.md` (approved 2026-11-17) |
| Delivered | Sprint 2, checkpoint C2 (2026-11-17) |
| Author | admin@nexroa.com |
| Copyright | © 2026 NEXORA |

## 1. Flow

```
Any service: change + IAuditPublisher.RecordAsync(...) ──▶ outbox (same transaction) ──▶ RabbitMQ exchange
  Nexora.Contracts.IntegrationEvents.Audit.AuditRecordedV1 ──▶ queue nexora-audit.…AuditRecordedV1 (durable inbox)
    ──▶ AuditRecordedHandler (listener is Sequential; one message at a time per node)
        ├─ masks password/secret/token properties again (defence in depth)
        ├─ rejects unknown category/outcome and occurredAt > now + 1 day (business failure → dead letter, replayable)
        └─ AuditRecordStore.AppendAsync: BEGIN; pg_advisory_xact_lock(7131000001);
             skip if id exists; read tip (max sequence, or newest checkpoint if higher);
             insert with sequence+1, previous_hash = tip hash, record_hash = SHA-256(canonical JSON); COMMIT
```

- `IAuditPublisher` (Application building block) and `OutboxAuditPublisher` (Messaging building block) are used by every service. The record is queued in the outbox and committed only with the caller's `IUnitOfWork.SaveChangesAsync`.
- Every service registers it through `AddNexoraMessaging`. Its `SourceService` is the service name; the client IP and user agent come from the current request.
- Redelivery has two layers of protection:
  - the same message id is rejected by the Wolverine inbox;
  - the same `EventId` is ignored by the store (`id` check under the lock).

## 2. Canonical JSON and hash chain

`record_hash = lower-case hex SHA-256 over the UTF-8 bytes of the canonical JSON` below. The first record's `previous_hash` is 64 × `0`. Implementation: `Nexora.Audit.Domain.AuditRecords.AuditHashChain`.

The record is serialised as one JSON object, with no whitespace and these fields in exactly this order:

`id`, `sequenceNumber`, `occurredAt`, `recordedAt`, `sourceService`, `category`, `action`, `outcome`, `userId`, `organizationId`, `entityType`, `entityId`, `summary`, `previousValues`, `newValues`, `clientIp`, `userAgent`, `correlationId`, `metadata`, `previousHash`

| Rule | Detail |
|---|---|
| Identifiers | `id`, `organizationId`: lower-case GUID with hyphens (`D` format) |
| Numbers | `sequenceNumber` is a JSON number |
| Timestamps | UTC, `yyyy-MM-ddTHH:mm:ss.ffffffZ` (microseconds, matching PostgreSQL `timestamptz`); values are truncated to microseconds before storage |
| Missing values | `null` |
| `previousValues`, `newValues`, `metadata` | Embedded as JSON values, not as strings. Object keys are sorted ordinally (recursively). Arrays keep their order. Numbers are in invariant decimal form (`1E2` → `100`, `1.50` stays `1.50`). Strings are escaped with the .NET default JSON encoder (non-ASCII and HTML-sensitive characters as `\uXXXX`). Text that is not a JSON object is stored as `{"_value": …}` |

To recompute the chain externally, read each row and parse its `jsonb` columns. Canonicalise them as above, rebuild the object, hash it, and compare. Then check that `previous_hash` equals the preceding sequence number's `record_hash`.

## 3. Storage and protection

| Object | Detail |
|---|---|
| `audit.audit_records` | Range-partitioned by month on `occurred_at`. Partitions are named `audit_records_yYYYYmMM`. A `DEFAULT` partition catches records outside the created months, so nothing is rejected. PK (`id`, `occurred_at`); unique (`sequence_number`, `occurred_at`); indexes as in AuditTrail.md §1.2 |
| `audit.audit_chain_checkpoints` | Anchors written before a retention drop |
| Trigger `audit_records_append_only` | `BEFORE UPDATE OR DELETE … FOR EACH ROW` raises `42501 append-only` for **every** role, including the owner. It is cloned onto every partition |
| Trigger `audit_records_no_truncate` | `BEFORE TRUNCATE` on the parent table. The checkpoints table has the same two triggers |
| Runtime login `nexora_audit_app` | LOGIN only, `NOINHERIT`, CONNECT on `nexora_audit` only (PUBLIC connect revoked). `SELECT, INSERT` on `audit_records`; `SELECT` on checkpoints; `SELECT, INSERT` on `processed_integration_events`; `USAGE` on schema `audit` (no CREATE). It owns the Wolverine tables in the separate `wolverine` schema (`USAGE, CREATE` there only) |
| Owner login (`nexora`) | Used only through `ConnectionStrings:DatabaseOwner` for migrations and partition maintenance |

**Deviation from AuditTrail.md §1.2 (stronger):** the trigger has **no** bypass for partition maintenance. Retention removes whole partitions with `DETACH` + `DROP`, which does not fire row triggers, so no session flag that could switch the protection off is needed.

## 4. Retention and partition maintenance

`AuditPartitionMaintenanceService` runs at startup and then every `Audit:IntervalHours` (24) on the owner connection:

1. It creates the current month's partition plus the next `Audit:PartitionsAhead` (2).
2. It logs a warning when the default partition holds rows.
3. When `Audit:PartitionMaintenanceEnabled` is `true` (default `false`), every partition whose month ends on or before *first day of current month − `Audit:RetentionMonths`* (84) is dropped. Each drop is one transaction holding the chain lock:
   1. write a checkpoint with the highest sequence number and hash of that partition (reason `PartitionDropped`);
   2. detach and drop the partition;
   3. append an `audit.partition.dropped` record (category `Platform`, month and record count in metadata) to the chain.

   The default partition is never dropped.

The integrity check tolerates missing sequence numbers only at or below the latest checkpoint. Any other gap is reported as `Record missing from the chain`.

## 5. API (read-only)

| Endpoint | Permission | Notes |
|---|---|---|
| `GET /api/v1/audit/records?from&to&userId&organizationId&category&action&outcome&entityType&entityId&correlationId&pageNumber&pageSize` | `audit.record.view` | `from`/`to` mandatory, at most 93 days; newest first. The search is audited as `audit.records.queried`, with the filters in metadata |
| `GET /api/v1/audit/records/{id}` | `audit.record.view` | Values returned as JSON objects, plus the hashes. Viewing is audited |
| `POST /api/v1/audit/integrity-check` `{ from, to }` | `audit.integrity.verify` | At most 366 days. Returns `Valid` / `Broken` / `Empty`, `checked`, `firstBrokenSequence`, `reason`. The check is audited (`audit.integrity.checked`, outcome `Failed` when broken) |
| `GET/POST /api/v1/admin/dead-letters…` | `platform.dead-letter.*` | Building block (F7) |

There is no update or delete endpoint. Since Sprint 4 the permissions above come from the caller's roles (User Administration, cached in Redis; `audit.*` keys are registered by this service). Refused calls get 403 `FORBIDDEN` and are recorded as `authz.permission.denied`.

**Visibility (Sprint 5, S5-Q1):** search and get return records of the token's **active organisation** only (switch the organisation to see another; the same rule as every other service). Records **without an organisation** (failed logins with unknown usernames, system events) are visible only to users holding **System Administrator** in the active organisation. A record outside the caller's visibility answers 404 by id. The `organizationId` filter only narrows within that.

**UI (Sprint 5):** **Administration → Audit log** – filter bar (date range ≤ 93 days, user, category, action, outcome, entity type/id, correlation id), paged table, record drawer with the field-level diff of previous/new values and the metadata, and *Verify integrity* (≤ 366 days, `audit.integrity.verify`). Opening a record and each search are audited by the service.

## 6. Configuration

| Key | Local (user secrets) | Docker (`deploy/`) |
|---|---|---|
| `ConnectionStrings:Database` | `nexora_audit_app` | `nexora_audit_app` / `AUDIT_DB_PASSWORD` |
| `ConnectionStrings:DatabaseOwner` | `nexora` | `POSTGRES_USER` |
| `ConnectionStrings:RabbitMq` | NEXORA node 5673 | `rabbitmq:5672` |
| `ConnectionStrings:Redis` (Sprint 4: permission cache) | Garnet `127.0.0.1:6379` | not yet configured (Docker deferred) |
| `Authorization:PermissionServiceAddress` (Sprint 4) | `http://localhost:7122` (`appsettings.Development.json`) | not yet configured (Docker deferred) |
| `Audit:*` | defaults | defaults |

Local setup: `setup-postgres.ps1` creates the role, and `configure-secrets.ps1` writes the connection strings. In Docker, `deploy/postgres/init/02-create-audit-role.sh` creates the role on the first volume initialisation.

## 7. Runtime tests

`tests/runtime/Audit.Tests.ps1` contains AU-01 to AU-13; run it with `Invoke-RuntimeTests.ps1 -Suite Audit`. The test records stay in the local audit database, because records can't be deleted. The tamper test restores the original value, and AU-13 removes only the partition it created itself.
