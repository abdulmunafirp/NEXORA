This file defines **Accounting Event Mapping and the Automatic Posting Pipeline** requirements for this project.
Claude must follow these requirement specifications when generating application.

| Item | Value |
|---|---|
| Phase / checkpoints | 2B – C7 (catalogue, mappings, resolver, simulate), C8 (pipeline, exceptions, reconciliation, harness) |
| Services | Accounting Configuration (catalogue, mappings, `MappingResolver`); Accounting Engine (pipeline, exceptions); Sample (Development-only harness); App |
| Depends on | `Phase2B_Overview.md` §3.1, §4, **§6.1 (P2B-Q17 – must be decided before C7)**, `PostingEngine.md`, `ReceivablesPayables.md`, `CashAndBank.md` |
| Decisions | P2B-Q7 (central catalogue from files), P2B-Q8 (most specific match), P2B-Q9 (no approval for Auto), P2B-Q10 (exceptions), P2B-Q13 (harness) · BaseWorkflow §2.2 "Automatic accounting", §6.1–§6.3 |

---

## 1. Accounting events

### 1.1 Event catalogue (central, from files)
Accounting events are defined once for the whole platform (BaseWorkflow §6.2); companies only map them to their ledger
accounts. Definitions are data files loaded at start-up like the chart templates.

#### Key Entities
- **Event definition**: code, version, name, source module, description, **components** (named amounts of the event,
  e.g. `Amount`, `GrossAmount`, `NetAmount`, `TaxAmount`, `DiscountAmount`), **dimensions** the mappings may use
  (`branch`, `partyCategory`, `paymentMethod`; reserved: `itemCategory`, `warehouse`, `taxCode`), **account roles** the
  mappings may use (`PartyControl`, `BankAccount`), posting policy (`AutoPost`; `DraftForReview` reserved), active.

#### Workflow / Process
1. `Events:DefinitionFiles` lists JSON files (`Events/accounting-events.json` in 2B); a loader validates and upserts them
   after start-up (same pattern as `ChartTemplateLoader`): an unchanged code + version is skipped, a new version is added
   and older versions retired, an invalid file is logged and skipped.
2. `GET /api/v1/accounts/events/definitions` (`accounts.event.view`) lists active definitions with components,
   dimensions and roles.

#### Business Rules
- 2B seeds four events:

| Code | Source module / contract | Components | Typical mapping |
|---|---|---|---|
| `CUSTOMER_ADVANCE_RECEIVED` | Sales / `CustomerAdvanceReceivedV1` | `Amount` | Dr `BankAccount`, Cr `PartyControl` (customer) → `Advance` open item |
| `SUPPLIER_ADVANCE_PAID` | Purchasing / `SupplierAdvancePaidV1` | `Amount` | Dr `PartyControl` (supplier), Cr `BankAccount` → `Advance` open item |
| `SALES_INVOICE_POSTED` | Sales / `SalesInvoicePostedV1` | `GrossAmount`, `NetAmount`, `TaxAmount`, `DiscountAmount` | Dr `PartyControl` Gross; Cr Revenue Net + Discount; Dr Discount allowed; Cr Tax output Tax → `Invoice` open item |
| `PURCHASE_INVOICE_POSTED` | Purchasing / `PurchaseInvoicePostedV1` | `GrossAmount`, `NetAmount`, `TaxAmount`, `DiscountAmount` | Mirror of the sales invoice |

- Definitions are not editable per company and never deleted; a mapping refers to (code) and is checked against the
  active version's components.
- The definition file is data, never code (no event logic in C#).

#### Table Design

TableName :accounting_event_definitions (Accounting Configuration)

| Field | Purpose | Data Type | Mandatory | Default | Reference Table |
|---|---|---|---|---|---|
| id | Primary key | uuid | Yes | | |
| code | Event code (`CUSTOMER_ADVANCE_RECEIVED`) | varchar(60) | Yes | | |
| version | Version from the file | integer | Yes | 1 | |
| name | Display name | varchar(200) | Yes | | |
| source_module | Publishing module | varchar(50) | Yes | | |
| description | Purpose | varchar(1000) | No | | |
| components | Component codes and names | jsonb | Yes | | |
| dimensions | Dimension codes offered | jsonb | Yes | | |
| account_roles | Roles offered | jsonb | Yes | | |
| posting_policy | `AutoPost` / `DraftForReview` | varchar(20) | Yes | AutoPost | |
| active | Current version | boolean | Yes | true | |
| loaded_at | Load time | timestamptz | Yes | | |

### 1.2 Mapping rules (per company)
A mapping rule says, for one event component and one side, which account receives the amount – a fixed ledger
account or an account role resolved from the event – optionally only for some dimension values (P2B-Q8).

#### Key Entities
- **Mapping rule**: company, event code, component, side (`Dr` / `Cr`), account source (`Fixed` → ledger account,
  `Role` → `PartyControl` / `BankAccount`), dimension conditions (branch, party category, payment method; each null =
  any), specificity, active.

#### Workflow / Process
1. `GET /api/v1/accounts/events/mappings?eventCode=` (`accounts.event.view`); `POST /events/mappings`,
   `PUT /events/mappings/{id}` (row version), `POST /…/{id}/deactivate|reactivate` (`accounts.event.configure`).
2. On save: the event and component exist in the active definition; the role is offered by the definition; a fixed
   account is active and posting allowed (`AccountLookup`-equivalent local read – the mappings live in the same service
   as the chart); dimension values are valid (branch in the company tree, codes as typed).
3. **Specificity** = number of non-null conditions, with branch weighted highest: `specificity = (branch ? 4 : 0) +
   (partyCategory ? 2 : 0) + (paymentMethod ? 1 : 0)`. Two active rules with the same event, component, side and the
   **same condition values** → 409 `mapping.duplicate`; two active rules with equal specificity that could both match
   (overlapping conditions) → 409 `mapping.ambiguous` (P2B-Q8: ties are configuration errors refused at save).
4. Each change publishes `AccountingMappingChangedV1` and an audit record (`MasterData`,
   `accounts.event-mapping.created|updated|status-changed`, previous / new values).

#### Business Rules
- A mapping set is **complete** for an event when every required component has at least one active company-wide rule
  (no conditions) on each side it needs; the screen shows completeness per event, the resolver reports gaps.
- Mappings never hold amounts or formulas; amounts come from the event payload.

#### Table Design

TableName :accounting_event_mappings (Accounting Configuration)

| Field | Purpose | Data Type | Mandatory | Default | Reference Table |
|---|---|---|---|---|---|
| id | Primary key | uuid | Yes | | |
| organization_id | Company | uuid | Yes | | organizations |
| event_code | Event | varchar(60) | Yes | | accounting_event_definitions (code, logical) |
| component | Component code | varchar(40) | Yes | | |
| side | `Dr` / `Cr` | varchar(2) | Yes | | |
| account_source | `Fixed` / `Role` | varchar(10) | Yes | | |
| ledger_account_id | Fixed account | uuid | No | | ledger_accounts |
| account_role | `PartyControl` / `BankAccount` | varchar(30) | No | | |
| branch_id | Condition: branch (null = any) | uuid | No | | organizations |
| party_category | Condition: party category | varchar(30) | No | | |
| payment_method | Condition: payment method | varchar(30) | No | | |
| specificity | Computed priority | smallint | Yes | 0 | |
| active | In use | boolean | Yes | true | |
| + audit, xmin | | | | | |

Check `ck_accounting_event_mappings_source`: `(account_source = 'Fixed') = (ledger_account_id IS NOT NULL) AND
(account_source = 'Role') = (account_role IS NOT NULL)`.

### 1.3 `MappingResolver` gRPC and simulate
#### Workflow / Process
1. `MappingResolver.Resolve(organization_id, event_code, event_version, components[{code, amount}], dimensions{branch,
   party_category, payment_method})` returns lines `{component, side, account_source, ledger_account_id | role,
   rule_id}` or `unresolved[{component, side}]`. For each component and side it picks the active rule whose conditions
   all match with the highest specificity; components with amount 0 are skipped.
2. The answer includes the fixed accounts' facts (active, posting allowed, control kind) so the Engine needs no second
   call for them.
3. `POST /api/v1/accounts/events/simulate { eventCode, payload }` (`accounts.event.simulate`) runs the same resolution
   on a sample payload and returns the journal lines that would be posted (account code / name, side, amount, matched
   rule) and any problems – **nothing is written**. Roles are shown symbolically when the payload's party / bank
   account cannot be resolved by Configuration (the Engine owns parties).

#### Business Rules
- Resolution is deterministic: same mappings + same payload → same lines.
- Every required component must resolve on both its sides; Σ Dr = Σ Cr of the resolved amounts, otherwise
  `mapping.unbalanced` (e.g. Gross ≠ Net + Tax − Discount in the payload).

### 1.4 Automatic posting pipeline (C8)
#### Workflow / Process
1. The Engine consumes `CustomerAdvanceReceivedV1`, `SupplierAdvancePaidV1`, `SalesInvoicePostedV1`,
   `PurchaseInvoicePostedV1` (contracts in `Nexora.Contracts.IntegrationEvents.Accounting`; common fields: event id,
   organization id, organization unit id, source module, source document type / id, document number, document date,
   narration, party id, bank account id, payment method, due date, component amounts).
2. **Idempotency (exit X1):** Wolverine inbox + `processed_accounting_events` with a unique `source_event_id`, written in
   the posting transaction. A duplicate is acknowledged and ignored (the earlier outcome is kept).
3. Resolve: `MappingResolver.Resolve` (gRPC, **service identity per P2B-Q17**); the Engine substitutes roles
   (`PartyControl` → the party's receivable / payable account for the event's side; `BankAccount` → the bank account's
   ledger account); checks party (exists, active, type), bank account, period (`PeriodService`, Open) and accounts.
4. Post: journal type `Auto`, status Posted in one transaction (no approval – P2B-Q9), number from the `Auto` sequence,
   `source_module` / `source_document_type` / `source_document_id` / `source_event_id` filled, party lines with document
   ref / due date → open items; `processed_accounting_events` row (outcome Posted) in the same transaction.
5. Publish `AccountingPostingCompletedV1 { sourceEventId, sourceDocumentId, journalId, journalNumber }`.
6. Business failure (§1.5 reasons) → `posting_exceptions` row (outcome Exception in `processed_accounting_events`) and
   `AccountingPostingFailedV1 { sourceEventId, reasonCode, message }`; the message is **acknowledged** (no retry storm).
   Transient failure (gRPC unavailable, deadlock, timeout) → Wolverine retries (`Posting:MaxAttempts`), then the
   dead-letter queue with the Phase 1 replay tooling; nothing half-posted.

#### Business Rules
- `ux_journals_source_event_id` (unique where not null) is the last line of defence against double postings.
- Auto journals appear in the journal list (type filter), the general ledger and the trial balance like any journal;
  they can be reversed (`accounts.journal.reverse`), which does not resend anything to the source module.
- History actor `system:accounting-events` (shown as "Accounting events" – add the label to `UserNameLabels`).

### 1.5 Posting exceptions
#### Key Entities
- **Posting exception**: company, source event id, event code, payload (frozen JSON), reason code, message, attempts,
  status (`Open` / `Reprocessed` / `Discarded`), resolved by / at, discard reason.

#### Workflow / Process
1. `GET /api/v1/accounts/posting-exceptions?status=&eventCode=&reason=` (`accounts.posting-exception.view`; payload
   shown with party / bank ids resolved to names).
2. `POST /posting-exceptions/{id}/reprocess` and `POST /posting-exceptions/reprocess { ids[] }` (bulk, max 100)
   (`accounts.posting-exception.reprocess`) re-run steps 3–6 of §1.4 with the stored payload; success → status
   `Reprocessed`, journal linked; failure → stays `Open`, attempts + 1, new reason (exit X2).
3. `POST /posting-exceptions/{id}/discard { reason }` (`accounts.posting-exception.discard`, reason ≥ 10 characters) →
   `Discarded`; the source module receives `AccountingPostingFailedV1` with reason `discarded`.
4. Audit `Transaction`: `accounts.posting-exception.created|reprocessed|discarded`.

#### Business Rules
- Reason codes: `mapping.missing`, `mapping.unbalanced`, `mapping.ambiguous`, `period.not_found`, `period.not_open`,
  `account.inactive`, `account.not_postable`, `party.unknown`, `party.inactive`, `party.type_mismatch`,
  `bank_account.unknown`, `payload.invalid`, `journal.unbalanced`.
- One `Open` exception per source event (`ux_posting_exceptions_open_event`).
- **Period close** (`PostingStatus.GetPendingForPeriod`) also counts `Open` exceptions whose document date falls in the
  period → the close is refused until they are reprocessed or discarded (P2B-Q10).
- Exceptions are branch-scoped by the event's organization unit.

#### Table Design

TableName :processed_accounting_events (Engine)

| Field | Purpose | Data Type | Mandatory | Default | Reference Table |
|---|---|---|---|---|---|
| source_event_id | Event id (PK) | uuid | Yes | | |
| organization_id | Company | uuid | Yes | | organizations |
| event_code | Event | varchar(60) | Yes | | |
| source_module, source_document_type, source_document_id | Source document | varchar(50), varchar(50), varchar(100) | Yes | | |
| document_date | Document date | date | Yes | | |
| outcome | `Posted` / `Exception` | varchar(20) | Yes | | |
| journal_id | Posted journal | uuid | No | | journals |
| received_at, processed_at | Timing | timestamptz | Yes | | |

TableName :posting_exceptions (Engine)

| Field | Purpose | Data Type | Mandatory | Default | Reference Table |
|---|---|---|---|---|---|
| id | Primary key | uuid | Yes | | |
| organization_id | Company | uuid | Yes | | organizations |
| organization_unit_id | Branch of the event (or the company id) | uuid | Yes | | |
| source_event_id | Event | uuid | Yes | | processed_accounting_events |
| event_code | Event code | varchar(60) | Yes | | |
| document_date | Document date (period-close check) | date | Yes | | |
| payload | Frozen event payload | jsonb | Yes | | |
| reason_code | Last reason | varchar(50) | Yes | | |
| message | Readable message | varchar(1000) | Yes | | |
| attempts | Processing attempts | integer | Yes | 1 | |
| status | `Open` / `Reprocessed` / `Discarded` | varchar(20) | Yes | Open | |
| journal_id | Journal after reprocess | uuid | No | | journals |
| resolved_at, resolved_by, discard_reason | Resolution | timestamptz, varchar(100), varchar(500) | No | | |
| + audit, xmin | | | | | |

### 1.6 Reconciliation job
#### Workflow / Process
1. A scheduled job (`Posting:ReconciliationCron`, Wolverine scheduled message) and
   `GET /api/v1/accounts/posting-reconciliation?from=&to=` (`accounts.posting-reconciliation.view`) compare, per source
   document: processed events, posted Auto journals (by `source_event_id`), open exceptions.
2. Differences (event Posted without journal, journal without processed event, more than one journal per source
   document, exception older than `Posting:ExceptionAgeWarningHours` (24)) are listed and logged as warnings.

### 1.7 Test-harness publisher (P2B-Q13)
#### Workflow / Process
1. Sample service, Development only: `POST /api/v1/dev/accounting-events { contract, payload, eventId? }` publishes one
   of the four contracts through the outbox (an explicit `eventId` lets tests resend the same event – X1).
2. Enabled only when `Harness:Enabled` = true **and** the environment is Development; otherwise the endpoint is not
   mapped (404). Requires the permission `sample.harness.publish` (Sample catalogue; System Administrator has it).
3. The harness logs `AccountingPostingCompletedV1` / `FailedV1` it receives (no state).

#### Business Rules
- Never enabled in production profiles; not routed through the gateway; runtime tests call it on port 7101.

### 1.8 User interface (C7, C8)
#### Workflow / Process
- `/accounts/event-mappings` **Accounting event mappings**: event list (read-only catalogue with components and a
  completeness badge per event); per event a rules table (component, side, fixed account or role, conditions,
  specificity, status) with drawer form (`accounts.event.configure`); **Simulate** panel (sample payload form generated
  from the components; result lines with matched rules).
- `/accounts/posting-exceptions` **Posting exceptions**: `DataTable` with `selection` (event, document, date, reason,
  attempts, status), payload view, **Reprocess** (single / bulk with per-item results like bulk approval), **Discard**
  with reason; tab **Reconciliation** with the job's differences.
- Help content `eventMappingsHelp.ts`, `postingExceptionsHelp.ts`.

## 2. Acceptance criteria
- The catalogue loads four definitions; an invalid definition file is skipped with an error log.
- Two equal-specificity overlapping rules → 409 `mapping.ambiguous`; the branch rule beats the company-wide rule.
- Simulate returns balanced lines for a complete mapping and reports missing components otherwise; nothing is written.
- `CustomerAdvanceReceivedV1` sent three times with the same event id → exactly one Auto journal and one `Advance` open
  item (X1).
- Without a mapping the event becomes an exception `mapping.missing`; after adding the mapping, reprocess posts it and
  the exception is `Reprocessed` (X2); discard needs a reason and notifies the source.
- A period with an open exception cannot be closed; `MappingResolver` down → the message is retried and posts after
  recovery (outage test); the trial balance still balances.
- Mapping changes, exception reprocess / discard are audited (X10); every endpoint enforces its permission (X9).

## CLAUDE **Important**
- Claude **must** show the execution task plans before directly modifying the existing code for any changes
- P2B-Q17 decided (service identity): build it first in C7 with its own execution task plan; never let an operational module (or the harness) write GL directly
