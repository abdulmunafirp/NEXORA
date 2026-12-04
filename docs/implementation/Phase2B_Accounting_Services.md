# Accounting services – Technical overview (Phase 2B)

Addendum to `Phase2A_Accounting_Services.md`: everything Phase 2A describes still applies; this file lists what Phase 2B
(Sprints 10–12, checkpoints C1–C10) adds. Business rules: `docs/sprints/Phase2B_Overview.md` and the sprint files;
physical design: `Phase2B_Database_Design.md`; checkpoint log and deviations: `Phase2B_Implementation_Plan.md` §17.

Author: admin@nexroa.com · Copyright © 2026 NEXORA

## 1. What Phase 2B adds

| Area | Service | Sprint file |
|---|---|---|
| Customers and suppliers, control-account rule, open items, party ledger | Accounting Engine | `ReceivablesPayables.md` |
| Bank and cash accounts, Receipt / Payment / Contra vouchers (own gapless numbers per type and year) | Accounting Engine | `VoucherManagement.md`, `CashAndBank.md` |
| Bank reconciliation | Accounting Engine | `CashAndBank.md` |
| Allocations (invoice ↔ receipt / advance), voucher allocation proposals | Accounting Engine | `ReceivablesPayables.md` |
| Opening balances (opening journal, difference on the flagged account) | Accounting Engine + Accounting Configuration (flags) | `OpeningBalances.md` |
| Service identity for consumers (P2B-Q17) | Identity + BuildingBlocks | `Phase2B_Overview.md` |
| Accounting event mappings, automatic posting, posting exceptions, reconciliation | Accounting Configuration + Accounting Engine | `AccountingEventMapping.md` |
| Year-end close, opening snapshot, re-open | Accounting Configuration + Accounting Engine | `YearEndClosing.md` |

## 2. HTTP endpoints (through the gateway)

### Accounting Configuration (`/api/v1/accounts`)
| Endpoint | Permission |
|---|---|
| `GET events/definitions`, `GET events/mappings`, `GET events/form/accounts` | `accounts.event.view` |
| `POST events/mappings`, `PUT events/mappings/{id}`, `POST …/{id}/deactivate`, `POST …/{id}/reactivate` | `accounts.event.configure` |
| `POST events/simulate` | `accounts.event.simulate` |
| `GET years/{id}/close-checklist` | `accounts.year.view` |
| `POST years/{id}/close` `{ rowVersion }` | `accounts.year.close` |
| `POST years/{id}/reopen` `{ rowVersion, reason }` | `accounts.year.reopen` |
| Chart account form: `isOpeningDifference`, `isRetainedEarnings` | `accounts.coa.edit` |

### Accounting Engine (`/api/v1/accounts`)
| Resource | Endpoints |
|---|---|
| Parties | `parties` (list, export, detail, create, edit, deactivate / reactivate, `tax-id` reveal, `ledger`, `open-items`), `open-items`, `open-items/verify` |
| Bank accounts | `bank-accounts` (list, detail, create, edit, deactivate / reactivate, `account-number` reveal, `transactions`) |
| Vouchers | `vouchers` (list, export, detail, create, edit, submit, withdraw, cancel, copy, post, reverse, `print-data`, form lookups) |
| Bank reconciliation | `bank-reconciliations` (list, detail, start, `items`, `complete`, `cancel`, `reopen`) |
| Allocations | `allocations` (list, `suggest`, create, `reverse`) |
| Opening balances | `opening-balances` (GET, PUT draft, `finalise`, form lookups) |
| Posting exceptions | `posting-exceptions` (list, detail, `reprocess`, bulk `reprocess`, `discard`), `posting-reconciliation` |
| Trial balance | `trial-balance/opening-check?yearId=` (snapshot vs trial balance) |

Permissions per endpoint: the `[HasPermission]` attributes and `EnginePermissions` (37 Engine keys), plan §9.

### Others
- Identity `POST /api/auth/service-token` – client credentials of registered service clients (`ServiceTokens:Clients`); the
  secret lives only in user secrets (`configure-secrets.ps1`).
- Sample `POST /api/v1/dev/accounting-events` – test harness that publishes accounting source events; only in Development
  with `Harness:Enabled` and permission `sample.harness.publish` (404 otherwise).

## 3. gRPC and messaging
- `MappingResolver.Resolve` (Accounting Configuration) – the Engine resolves an event to ledger lines with its service token.
- `AccountLookup` gained the account flags and `GetFlaggedAccounts`; `PostingStatus.GetPendingForPeriod` reports open
  posting exceptions (`open_exceptions`).
- Events: `CustomerAdvanceReceivedV1`, `SupplierAdvancePaidV1`, `SalesInvoicePostedV1`, `PurchaseInvoicePostedV1` (sources) →
  `AccountingPostingCompletedV1` / `AccountingPostingFailedV1`; `AccountingMappingChangedV1`; year-end saga
  `YearCloseRequestedV1` → `YearClosingPostedV1` / `YearClosingFailedV1`, `YearReopenRequestedV1` → `YearReopenedV1` /
  `YearReopenFailedV1`; `FinancialYearStatusChangedV1`.
- Consumers without a user run with the data scope off, the ambient `SystemActor` (`system:accounting-events`,
  `system:year-close`) for audit columns, and a `ConsumerScope` so gRPC callers use the Engine's service token.
  Wolverine handlers never take `IServiceProvider` in a constructor (code generation refuses service location).

## 4. Posting rules added
- Typed journals: General, Reversal, Receipt, Payment, Contra, Opening, Closing, Auto – each type has its own gapless
  sequence per company and year (`{TYPE}` token: RCV, PAY, CON, OB, CL, AJ).
- Control-account lines need a party (`accounts.control-account.manual-lines` = Block / Warn); open items are written in
  the posting transaction; allocations change open items only, never the GL.
- Automatic postings: idempotent by source event id (`processed_accounting_events`, `ux_journals_source_event_id`);
  business failures become posting exceptions; open exceptions block a period close.
- Year-end: only the Closing journal and its reversal post into the SoftClosed last period; the closing journal cannot be
  reversed by hand; the snapshot `year_opening_balances` is verification only (no carry-forward journal, P2B-Q12).

## 5. Frontend (`App/src/domains/accounts`)
New screens: Vouchers, Customers and suppliers, Bank and cash accounts, Bank reconciliation, Opening balances,
Accounting event mappings, Posting exceptions; Years and periods gained the year-end close (checklist, Closing status,
re-open). Every screen has help content (`domains/help/content`).

## 6. Tests
Runtime suites (PowerShell, `tests/runtime`): Parties, Vouchers, Bank, Allocations, OpeningBalances, EventMapping,
AutoPosting, YearEnd and the exit suite **Phase2BExit** (P2B-EX-00..10, one test per exit criterion X1–X10). Run all with
`tests\runtime\Invoke-RuntimeTests.ps1 -IncludeOutageTests`.
