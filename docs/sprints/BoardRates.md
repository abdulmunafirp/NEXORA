This file defines **Board Rates** requirements for this project.
Claude must follow these requirement specifications when generating application.

| Item | Value |
|---|---|
| Phase / checkpoint | 4 – C3 (Sprint 18) |
| Service | Inventory (`inventory` schema, 7221 / 7222) – board rates, rate locks, `RateService` gRPC, REST, screen; Workflow (configuration only); App |
| Depends on | `InventoryMasters.md` §1.2 (metals, purities, basis, rate mode), `Phase4_Overview.md` §4.2 (precision), Configuration setting `general.time-zone`, Workflow approvals (Phase 2A pattern) |
| Decisions | P4-Q3 (rates in Inventory), P4-Q4 (daily basis entry, other karats derived unless entered, optional approval), P4-Q9 (lock coverage – applied by Sales, C8) |
| Status | Written 2026-12-18 – **approved 2026-12-18** (G1-C3). Physical design: `Phase4_Database_Design.md` §8 |

---

## 1. Board Rates

### 1.1 Daily board rate
The rate per gram at which the business buys and sells each metal and purity on a day. The counter screens default every line to
it (client screen: *"Rates default to today's board rate by karat"*; the bill screen hints *"24K board rate today ₹14,462/g"*).

#### Key Entities
- **Board rate:** company, metal, purity, **rate per gram** (`numeric(19,4)`), **rate date** (the company's local business date),
  **effective at** (time it applies from), **source** (`Manual` / `Derived`), basis rate (for derived rows), status
  (`PendingApproval` / `Active` / `Rejected`), entered by, approved by, approval submission, note.

#### Workflow / Process
1. `POST /api/v1/inventory/board-rates` (`inventory.rate.configure`) with metal, optional effective time (default now), and
   entries `[{ purityId, ratePerGram }]`. Usually one entry: the **basis purity** (24K / 999).
2. In one transaction the service stores the entered rows (`Manual`) and, when the basis purity is among them, a **derived** row for
   every other active purity of the metal whose rate mode is `Derived` and which has no `Manual` row of its own in this request or
   earlier on the same rate date: `derived = basis rate × purity % / basis purity %`, rounded to the nearest multiple of the setting
   `inventory.rate.rounding` (default 1 = whole rupee), `MidpointRounding.AwayFromZero`.
   **Worked example (test BR-02):** 24K ₹14,462 (99.9 %) → 22K = 14,462 × 91.6 / 99.9 = 13,260.45 → **₹13,260** (the client
   screens); 18K = 14,462 × 75 / 99.9 = 10,857.36 → **₹10,857**.
3. `POST /api/v1/inventory/board-rates/preview` (`inventory.rate.view`) returns the rows that an entry would create, without saving
   (the screen shows the derived karats before the user confirms).
4. Setting `inventory.rate.approval-required` (Boolean, default `false`): when `true`, the rows are stored `PendingApproval` and
   `ApprovalRequestedV1` (transaction type `inventory.board-rate`, amount = basis rate, the metal and date in the summary) goes to
   Workflow. `ApprovalCompletedV1` makes them `Active` (approver recorded); `ApprovalRejectedV1` makes them `Rejected`. Pending
   rows are never served. Segregation of duties follows the Workflow rule (`RequireIndependentApprover`).
5. Every activation → `BoardRateChangedV1` (company, metal, purity, rate id, rate per gram, rate date, effective at, source) and
   audit (`Configuration`, `inventory.rate.entered` / `.approved` / `.rejected`).
6. `GET /api/v1/inventory/board-rates/today?date=` (`inventory.rate.view`): the grid metal × purity with the rate in force now (or at
   the end of the given date), its time and source, and "missing" for purities without a rate that day.
   `GET /api/v1/inventory/board-rates?metalId=&purityId=&from=&to=` lists the history (shared list conventions, export).

#### Business Rules
- Rates are **daily**: a rate serves only its own rate date. A request for a time on a day without an active rate for that purity
  answers `rate.missing` (Sales refuses to price the line and links to *Board rates*). Yesterday's rate is never carried forward.
- Within a day, the rate in force at time *t* is the `Active` row with the latest `effective_at` ≤ *t* (several entries per day
  are allowed; the rows are never changed).
- A `Manual` entry for a non-basis purity overrides the derived rate for the rest of that day: later basis entries of the same day
  do not derive that purity again. The next day starts from derivation again.
- Purities with rate mode `Manual` are never derived; they must be entered every day they are used.
- Effective time: not before the time of entry (the past is never rewritten – documents may already be priced) and on the same
  rate date → 400 `rate.effective_invalid`. The rate date is the company's local date (`general.time-zone`, as `TaxConfiguration`).
- Rate per gram > 0 with at most 4 decimals → 400 `rate.invalid`; inactive metal / purity, or purity of another metal → 400
  `rate.purity_invalid`. An entry without the basis purity is allowed (manual purities only).
- Board rates are append-only: no update or delete (repository + trigger `board_rates_guard`, only the status change
  `PendingApproval` → `Active` / `Rejected` is allowed) → 409 `record_immutable`.
- Data to be confirmed by the client: the rounding step and whether approval is required.

#### Table Design

TableName :board_rates

| Field | Purpose | Data Type | Mandatory | Default | Reference Table |
|---|---|---|---|---|---|
| id | Primary key | uuid | Yes | | |
| organization_id | Company | uuid | Yes | | organizations (projection) |
| metal_id | Metal | uuid | Yes | | metals |
| purity_id | Purity | uuid | Yes | | purities |
| rate_per_gram | Rate per gram | numeric(19,4) | Yes | | |
| rate_date | Company local business date | date | Yes | | |
| effective_at | Applies from | timestamptz | Yes | | |
| source | `Manual` / `Derived` (check) | varchar(10) | Yes | | |
| basis_rate_id | Basis row a derived rate came from | uuid | No | | board_rates |
| entry_id | Rows entered together (one request) | uuid | Yes | | |
| status | `PendingApproval` / `Active` / `Rejected` (check) | varchar(20) | Yes | `Active` | |
| approval_submission_id | Workflow submission | uuid | No | | |
| approved_by / approved_at | Approver | varchar(100) / timestamptz | No | | |
| note | Reason / source of the rate | varchar(300) | No | | |
| created_by / created_at | Audit | | Yes | | |

### 1.2 Rate service and rate locks
Sales and Purchasing read rates only through `RateService`. A rate-fixed custom order keeps the booking-day rate through a
**rate lock** (client screen *"22K rate on 07 Dec 2026: ₹13,260/g — will be locked for this order"*).

#### Key Entities
- **Rate lock:** company, metal, purity, board rate, **rate per gram** (copied), locked at, owner type (`sales.order`), owner id,
  created by. Immutable.

#### Workflow / Process
1. gRPC `RateService` (`Protos/inventory/v1/rate_service.proto`):
   - `GetRate(org, purityId, at)` → rate, board rate id, rate date, effective at, source; `rate.missing` when none;
   - `GetRates(org, at)` → every purity's rate in force (screen hints, price preview);
   - `LockRate(org, purityId, at, ownerType, ownerId)` → lock id, rate, board rate id; **idempotent** per (owner type, owner id,
     purity): a repeat returns the existing lock;
   - `GetLock(org, lockId)` → the stored lock.
2. REST for the screens: `GET /api/v1/inventory/board-rates/rate?purityId=&at=` and `GET /api/v1/inventory/rate-locks/{id}`
   (`inventory.rate.view`).
3. Lock creation is audited (`inventory.rate.locked`).

#### Business Rules
- A lock is taken only on an `Active` rate in force at `at`; `at` may not be in the future (> now + clock tolerance
  `Inventory:RateClockToleranceSeconds`, default 60) → `rate.lock_time_invalid`.
- Locks are never changed or deleted (trigger `rate_locks_guard`). What the lock covers (estimated weight + tolerance, P4-Q9) is
  decided by Sales (C8); Inventory only keeps the rate.
- Permissions: `GetRate` / `GetRates` / `GetLock`: service token `inventory.rate.view` or a user token with it; `LockRate`:
  service token with `inventory.rate.lock` (service-only key; Sales client from C8).
- Inventory unavailable → callers answer 503 `dependency_unavailable`.
- Rates are cached per company and date in Redis (`nexora:inventory:rates:{org}:{date}`), removed after every committed
  activation; Redis down → database (no failure).

#### Table Design

TableName :rate_locks

| Field | Purpose | Data Type | Mandatory | Default | Reference Table |
|---|---|---|---|---|---|
| id | Primary key | uuid | Yes | | |
| organization_id | Company | uuid | Yes | | organizations (projection) |
| metal_id | Metal | uuid | Yes | | metals |
| purity_id | Purity | uuid | Yes | | purities |
| board_rate_id | Rate locked | uuid | Yes | | board_rates |
| rate_per_gram | Locked rate (copy) | numeric(19,4) | Yes | | |
| locked_at | Time the rate was read | timestamptz | Yes | | |
| owner_type | Owning document type | varchar(50) | Yes | | |
| owner_id | Owning document | uuid | Yes | | |
| created_by / created_at | Audit | | Yes | | |

### 1.3 Screen

| Route | Screen | Highlights |
|---|---|---|
| `/inventory/board-rates` | Board rates | **Today** grid (metal × purity: rate, time, source, missing marked red); *Enter rates* drawer (basis rate → derived karats previewed from the server, optional manual overrides, note); pending approvals marked; **History** tab (filters metal / purity / dates, line chart of the basis rate, export) |

- Shown under the new *Inventory* menu, help per screen. *Enter rates* only with `inventory.rate.configure`. The browser never
  derives rates; it shows `preview` results.
- Permissions: `inventory.rate.view`, `inventory.rate.configure`, `inventory.rate.approve` (shown in Workflow rules for the
  `inventory.board-rate` type), `inventory.rate.lock` (service).
- Settings: `inventory.rate.rounding` (Decimal, 1), `inventory.rate.approval-required` (Boolean, false).

### 1.4 Acceptance criteria (`BoardRates.Tests.ps1`)

| Id | Criterion |
|---|---|
| BR-00 | Tables, checks, indexes and the two guard triggers present; settings and keys registered |
| BR-01 | Entry validation: rate ≤ 0, purity of another metal, inactive purity, effective time in the past or on another day → 400 |
| BR-02 | Derivation: 24K ₹14,462 → 22K ₹13,260, 18K ₹10,857; rounding step 10 → 22K ₹13,260 (13,260.45 → 13,260), step 0.01 → ₹13,260.45; `Manual`-mode purity not derived; preview equals what is stored |
| BR-03 | Manual override of 22K holds for the rest of the day after a later 24K entry; the next day derives again |
| BR-04 | In force at a time: two entries on one day → the earlier one before the second effective time, the later one after; a day without rates → `rate.missing` (yesterday not carried forward) |
| BR-05 | Append-only: direct SQL UPDATE / DELETE as the runtime role refused; locks immutable |
| BR-06 | Approval on: rows pending and not served; Workflow approval activates them (`BoardRateChangedV1`, audit with approver); rejection leaves them `Rejected`; independent approver rule applied |
| BR-07 | `RateService` (gRPC probe): GetRate / GetRates equal the REST answers; LockRate idempotent per owner; a lock keeps its rate after a later entry; future time refused; missing rate → `rate.missing` |
| BR-08 | Permissions on every endpoint and RPC (403 / PermissionDenied audited); `LockRate` with a user token or a service token without `inventory.rate.lock` → PermissionDenied |
| BR-09 | Cache: a new entry is served at once; Redis stopped → rates still answered from the database (outage) |
| BR-10 | Time zone: with `general.time-zone` = `Asia/Kolkata`, an entry at 20:00 UTC belongs to the next local day |

## CLAUDE **Important**
- Claude **must** show the execution task plans before directly modifying the existing code for any changes
- Never hardcode board rates, purity percentages, rounding steps or approval rules; they are data and configuration
- `RateService` is the only source of rates for Sales and Purchasing; the App never derives a rate itself
