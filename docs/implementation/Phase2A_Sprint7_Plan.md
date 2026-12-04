# Phase 2A – Sprint 7 execution plan (C5–C6)

| Item | Value |
|---|---|
| Sprint | 7 – Accounting Engine: service, journal drafts and submission (C5), journal screens (C6) |
| Specs | `docs/sprints/JournalManagement.md`, `Phase2A_Overview.md`, `docs/implementation/Phase2A_Database_Design.md` §4 |
| Procedure | context.md §2 (per checkpoint again): snapshot → change → full build 0/0 → frontend checks (C6) → complete runtime suite `-IncludeOutageTests` → checkpoint log → wait for review. No unit tests (CLAUDE.md) |
| Author | admin@nexroa.com |

---

## C5 – Accounting Engine skeleton and journals (backend)

### Tasks
| # | Change |
|---|---|
| 1 | **New service** `Api/src/Services/AccountingEngine` (Api / Application / Domain / Infrastructure), service name `nexora-engine`, 7161 / 7162, database `nexora_acct_engine`, schema `engine`. Runtime login **`nexora_engine_app`** (`ConnectionStrings:Database`); migrations and seeding as owner (`ConnectionStrings:DatabaseOwner`, existing building-block support, Audit pattern) |
| 2 | Catalogues: 12 permissions (`accounts.journal.*`, `accounts.ledger.*`, `accounts.trial-balance.*`); settings `accounts.reversal.default-date`, `numbering.reversal.format` (used from C8) |
| 3 | Organisation projection + on-demand fill (same design as Accounting Configuration C1) and `FinancialEntityGuard` |
| 4 | Domain `Journal` (lines, totals, statuses, draft / submit / approve / cancel / copy), `JournalStatusChange` (history). Company-level journals and lines carry the **company id** as `organization_unit_id` (never null), so the Phase 1 data-scope filters apply unchanged (`IOrganizationScoped` + `IUnitScoped` + `IOwnedRecord`) |
| 5 | Use cases: create / edit draft (whole document, row version), submit (≥ 2 lines, balanced, `AccountLookup` batch, `PeriodService` → Open, base currency, control-account warnings), cancel (Draft / Approved, reason from Approved), copy; list (filters incl. `pending`), get (lines with account code / name, best effort), export (audited). **Approval before C7:** `IApprovalGateway` = immediate approval (history `Submitted → Approved` by `system:auto-approval`); C7 replaces it with the Workflow messages |
| 6 | gRPC clients `AccountLookup`, `PeriodService` (Accounting Configuration 7152), caller's token, deadline `Grpc:DeadlineSeconds`; unanswered → 503 `dependency_unavailable` |
| 7 | Migration `InitialCreate`: `organizations`, `journals`, `journal_lines`, `journal_status_history`, `processed_integration_events`, sequence `journal_draft_number_seq`, partial / unique indexes, check constraints, **triggers** (`journals_guard`, `journal_lines_draft_only`, history append-only + no truncate), **grants** for `nexora_engine_app` (design §4.5–§4.6) |
| 8 | Events `JournalSubmittedV1`, `JournalCancelledV1`; audit category `Transaction` |
| 9 | Gateway routes `/api/v1/accounts/journals(/…)`, OpenAPI entry; slnx; local tools (`configure-secrets.ps1`: runtime + owner connection strings, `start-all` / `stop-all`, `clean-test-data.ps1`); runner start / readiness |
| 10 | Runtime suite `Journals.Tests.ps1` (JR-01..) incl. outage test (Accounting Configuration stopped → submit 503, save still works) |

### Not in C5
Withdraw / Workflow messages (C7), PostingStatus gRPC (C7), posting / reversal / GL (C8), screens (C6).

---

## C6 – Journal screens

### Tasks
| # | Change |
|---|---|
| 1 | **Journal form support (Engine, `accounts.journal.view`)** – a clerk usually lacks `accounts.coa.view` / `accounts.year.view` / `admin.organization.view`, so the form gets its lookups from the Engine: `GET /api/v1/accounts/journals/form/accounts` (active, posting-allowed accounts with type and control kind, through `AccountLookup.GetChart`), `/form/branches` (active units of the company inside the caller's data scope; missing units filled once through `OrganizationService.GetDescendants`), `/form/period?date=` (period name and status through `PeriodService`) |
| 2 | Contract: `ChartAccount` gains `is_posting_allowed` (9) and `control_kind` (10) – additive fields |
| 3 | **Frontend** `/accounts/journals`: list (server search, filters status / pending / branch / date range, sort, paging, CSV / PDF export `accounts-journals`), **journal drawer** (wide; full screen on phones): header (date with the period name and status, branch, narration), keyboard-first line grid (account search by code or name with control-account tag, debit / credit – typing one clears the other –, description, optional line branch; Enter on the last description adds a line, Ctrl+Delete removes a line), running totals and difference, actions by status and permission: Save draft, Submit (server warnings and errors shown), Cancel (reason for approved journals), Copy; unsaved-changes guard; read-only view with status history for non-drafts |
| 4 | Routes (both `routes.json`), route config, menu item **Journals** (`FileTextOutlined`, placeholder permission for `nexora-engine`), help content `journalsHelp.ts` |
| 5 | Runtime tests JR-12 (form endpoints, data scope of branches), AC-22 updated for the third menu item |

**Deviation:** JournalManagement.md §1.6 described separate pages `/accounts/journals/new` and `/:id`; the route registry lists navigation targets only, so the entry page is a wide drawer over the list (like Users / Roles), with the same content.

---

## Checkpoint log

| Checkpoint | Date | Result |
|---|---|---|
| C5 | 2026-11-22 | **Done, awaiting review. Complete runtime suite with outage tests: 188 passed, 0 failed** (176 + JR-00..JR-11). Snapshot `YOA-pre-P2A-C5-20261122-140352.zip`. New service `Api/src/Services/AccountingEngine` (`nexora-engine`, 7161/7162): runtime login `nexora_engine_app` (`ConnectionStrings:Database`), migrations as owner (`ConnectionStrings:DatabaseOwner`); organisation projection + on-demand fill and `FinancialEntityGuard` (same design as Accounting Configuration); catalogues (12 permissions, settings `accounts.reversal.default-date`, `numbering.reversal.format`); domain `Journal` / `JournalLine` / `JournalStatusChange`; use cases create / edit (whole draft, row version) / submit (≥ 2 lines, balanced, `AccountLookup` batch, `PeriodService` Open, base currency, control-account warning; `ImmediateApprovalGateway` approves until C7) / cancel (reason from Approved) / copy, list (filters incl. `pending`, search, sort), get (account codes best effort, `accountNamesAvailable`), export (audited); events `JournalSubmittedV1`, `JournalCancelledV1`; audit `Transaction`; data scopes (`IOrganizationScoped` + `IUnitScoped` + `IOwnedRecord`; line branches checked against the scope; company-level journals carry the company id as branch); gRPC clients resolved per request (503 `dependency_unavailable`). Migration `InitialCreate` with partial unique indexes, pending-by-period index, triggers (`journals_guard`, `journal_lines_draft_only`, history append-only, no truncate) and runtime grants. Gateway routes + OpenAPI; slnx; `configure-secrets.ps1` (runtime + owner connections, run), `start-all` / `stop-all`, `clean-test-data.ps1` (journals with triggers off inside the transaction); runner + kit (`EngineUrl`, engine-role password). Runtime suite `Journals.Tests.ps1`. Fixes during the run (test side only): JR-06 bound a capture queue before the first publish created the exchange (warm-up journal when missing); JR-08 compares counts with the database; JR-07 compares amounts numerically. Full builds Release and Debug: 0 warnings, 0 errors. |
| C6 | 2026-11-22 | **Done, awaiting review. Complete runtime suite with outage tests: 189 passed, 0 failed** (188 + JR-12). Snapshot `YOA-pre-P2A-C6-20261122-144929.zip`. Engine form endpoints `GET /api/v1/accounts/journals/form/accounts`, `/form/branches`, `/form/period?date=` (`accounts.journal.view`); `ChartAccount` gains `is_posting_allowed` (9) and `control_kind` (10); `IOrganizationDirectory.DescendantsAsync` + projection `ListAsync`. Frontend `/accounts/journals`: list (search, status / pending / branch / date filters, sort, paging, CSV / PDF export), journal drawer (header with period hint, keyboard-first line grid, running totals, Save draft / Submit with warnings / Cancel with reason / Copy, unsaved-changes guard, read-only view with status history); routes (both `routes.json`), route config, menu item Journals, help `journalsHelp.ts`. AC-22 updated (3 menu items). First run 188/189: AZ-15 (Phase 1) asserted once right after User Administration's restart while Sample's gRPC channel was still in its reconnect backoff (refused at 09:40:10, succeeded at 09:40:31) – test now waits up to 90 s for recovery; rerun 189/189. Frontend typecheck / lint / build clean; rule check 0 violations (252 files, 10 routes, 9 help screens); full builds Release and Debug: 0 warnings, 0 errors. |
