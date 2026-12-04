# Phase 3 – C2 Remediation Item 3: `LedgerFeed.GetHead` Benchmark

| Item | Value |
|---|---|
| Date | 2026-11-26 |
| Status | **Closed – benchmark only.** **User decision 2026-11-26: neither option for now** – no `(organization_id, created_at)` index, no exact counter; the current `GetHead` stays. Further optimisation is deferred until production-scale benchmarking shows a need. |
| Script | `Phase3_C2_GetHead_Benchmark.sql` (`psql -v n=<rows> -d postgres`), session-only TEMP tables; nothing created in any NEXORA database |
| Author | admin@nexroa.com · © 2026 NEXORA |

## 1. Timestamp semantics (checked before any `since` design)

| Value | Where it comes from | Clock | Relation to commit |
|---|---|---|---|
| `engine.journals.posted_at` | `Journal.Post(…, ws.Now)` (`PostingCommands.cs:59`) | Engine application clock (`TimeProvider`) | taken when the posting starts, **before** the transaction commits |
| `engine.gl_entries.created_at` | `GlEntry.For(journal, …, ws.Now)` (`PostingCommands.cs:60`) | same Engine clock | same – before commit |
| Reporting `ledger_lines.posted_at` / `reporting_companies.last_posted_at` | feed / event value `COALESCE(j.posted_at, e.created_at)` = the journal's `posted_at` | Engine clock (copied) | – |
| Current `GetHead.last_posted_at` | `max(gl_entries.created_at)` | Engine clock | – |

**They are not interchangeable.** `ws.Now` is a property (`timeProvider.GetUtcNow()` on every access,
`JournalCommands.cs:69`), so a journal's `posted_at` and its GL rows' `created_at` are two readings of the same clock.
Measured on the local data: 9 669 of 9 669 GL rows have `created_at > posted_at`, by 33 µs (min) / 0.5 ms (median) /
1.5 ms (max); never earlier. Neither value is the commit time: a posting transaction that runs long commits rows whose
timestamps are older than rows already visible. Consequences for a `since` boundary:

- a boundary taken from Reporting's `last_posted_at` and compared with Engine `created_at` counts the rows of the
  boundary journal itself as pending (their `created_at` is a little later) – a false "1 pending posting" unless a margin
  or the same column is used on both sides;
- rows of a long transaction committed after the probe with timestamps before `since` are never counted by a
  pending-only probe; this is acceptable only because the probe is an indicator and reconciliation (full count and
  balances) stays the exactness check.

## 2. Data set

Table with the `engine.gl_entries` columns (≈ 370 bytes / row on disk incl. alignment), the four existing
organisation-leading indexes (PK, `ledger`, `org+unit`, `org+period`), rows in posting order over two years,
20 companies: **large company 40 %**, small company 1 %. `VACUUM ANALYZE` before measuring. Local PostgreSQL 18.6
(Windows, `shared_buffers` 128 MB, `temp_buffers` set to 128 MB for the TEMP tables, `work_mem` 4 MB). Times are warm
runs (the second / third execution); single session, no concurrent load.

| Data set | Rows | Heap | Heap + indexes |
|---|---|---|---|
| 1M | 1 000 000 | 370 MB | 488 MB |
| 10M | 10 000 000 | 3 718 MB | 4 896 MB |

## 3. Results (EXPLAIN ANALYZE, BUFFERS)

| Query | 1M: plan / time / buffers | 10M: plan / time / buffers |
|---|---|---|
| **Current** `count(*), max(created_at)` – large company (400k / 4M rows) | Bitmap heap scan (`ix_org_unit`) · **187 ms** · 19 299 pages | **Seq Scan of the whole table** · **3.7 s** · 475 908 pages (3.7 GB) read every call |
| Current – small company (10k / 100k rows) | Index scan `ix_org_period` · 2.6 ms · 1 241 pages | Index scan · 22.5 ms · 5 653 pages |
| **C** covering index `(organization_id) INCLUDE (created_at)` – large | Index-only · 47 ms · 1 974 pages | Index-only · **675 ms** · 19 714 pages (index 387 MB) |
| C – small | Index-only · 1.6 ms | Index-only · 15 ms |
| **A** index `(organization_id, created_at)`: pending count since head − 5 min | Index-only · **0.04 ms** · 4 pages (2 rows) | Index-only · **0.09 ms** · 5 pages (20 rows) |
| A: `max(created_at)` | Backward index-only, LIMIT 1 · 0.05 ms | 0.05 ms |
| A: Reporting one day behind | 0.26 ms (548 rows) | 2.3 ms (5 479 rows) |
| A index used by the current full query | 67 ms | 630 ms (still linear) |
| **B** counter kept with the balances (`sum(entry_count)`, 2 881 balance rows of the company) | 0.7 ms · 97 pages | 1.2 ms · 97 pages |

## 4. Load at a 30-second probe interval

- **Current query:** a company with 4M GL rows costs ≈ 3.7 s of one core and ≈ 3.7 GB of page reads per probe – about
  **12 % of a core and ≈ 125 MB/s of reads continuously for that one company**, before any other company; with the
  table larger than memory this becomes disk I/O and competes with posting. Small companies (100k rows) cost ≈ 20 ms
  each (0.07 % of a core each; 100 such companies ≈ 7 %). **Not acceptable for production volumes.**
- **C:** ≈ 5× better, still linear (0.7 s per probe for the large company).
- **A:** constant in practice (≈ 0.1 ms per probe, a few pages); grows only with the number of *pending* rows.
- **B:** constant (≈ 1 ms, proportional to accounts × branches × periods, not to GL rows); no timestamp semantics.

## 5. Recommendation (for approval – nothing implemented)

1. **Option A** – Engine index `ix_gl_entries_organization_id_created_at (organization_id, created_at)` (additive
   migration; about 8 % of the table size; one more index maintained by each posting) **plus** an additive
   `GetHead(organization_id, since)` returning `pending_count = count(created_at > since)` and `max(created_at)`.
   Reporting passes `since = last_posted_at − margin` (margin ≥ the longest expected posting transaction, e.g. 10 min)
   and subtracts its own count of rows with `posted_at > since` (needs a Reporting index
   `(organization_id, posted_at)`). Keep the full count for reconciliation only (it runs every 30 min, not every 30 s).
   Optionally read `posted_at` and `created_at` from one `now` in `PostingCommands` so new rows have equal values (small
   Engine code change, no schema change).
2. **Option B** if an exact, timestamp-free head is preferred: `entry_count` (and `last_created_at`) on
   `engine.account_balances`, maintained by the existing balance upsert in the posting transaction and back-filled by
   the migration. Exact and constant, but it changes the Engine posting path.
3. Option C only as a stop-gap (still linear).

Either A or B is a schema change in the Engine and needs the user's approval before implementation.

## 6. Decision

**User decision 2026-11-26: neither option for now** – no `(organization_id, created_at)` index, no exact counter; the current `GetHead` stays. Further optimisation is deferred until production-scale benchmarking shows a need.
