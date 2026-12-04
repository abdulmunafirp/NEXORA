# Phase 3 – Checkpoint C9 Execution Task Plan: Document Service and Attachments

| Item | Value |
|---|---|
| Checkpoint | Phase 3, Sprint 15, **C9** |
| Status | **G1-C9 APPROVED 2026-11-28** ("C9 approved all recommendations": M1–M14 as recommended, E-C9-1..5 approved) – implementation in progress. Gates: **G1-C9** (this plan, `docs/sprints/DocumentManagement.md`, decisions M1–M14 of §7, cross-service items E-C9-1..5), **G3-C9** (review of the result) |
| Specification | `docs/sprints/DocumentManagement.md` (new, draft) |
| Depends on | Engine journals / vouchers (statuses, permissions, data scope), C7 Notification (`NotificationRequestedV1`) |
| Scope | New Document service (store, validation, scan, documents, access log, REST), Engine `DocumentOwner` gRPC + `accounts.journal.attach` + attachment counts, attachments panel in the journal / voucher / approval drawers. **Not in C9:** generated report files and signed links (`StoreGeneratedFile`, `GetDownloadLink` – C10), S3 / MinIO and ClamAV verification (Docker deferred), a documents admin screen |
| Author | admin@nexroa.com · © 2026 NEXORA |

---

## 0. Starting point (verified 2026-11-28, read-only)

| # | Fact | Consequence |
|---|---|---|
| F1 | Vouchers are journals (types Receipt / Payment / Contra); journals are `IUnitScoped` + `IOwnedRecord` (data scope by branch and own records) | One owner type `accounts.journal`; the Engine decides with the voucher or journal permissions by type |
| F2 | Journal statuses Draft, Submitted, UnderApproval, Approved, Rejected, Cancelled, Posted, Reversed; permissions `accounts.journal.*` / `accounts.voucher.*` (view, edit, …) exist; no attach key | New key `accounts.journal.attach` (E-C9-1) |
| F3 | The Engine hosts gRPC (`PostingStatus`, `LedgerFeed`) with user and service tokens | `DocumentOwner` is added there, user token forwarded |
| F4 | No document, file-store or scanner code exists; no S3 or ClamAV in the local environment (Docker deferred) | FileSystem store and Development scanner tested; S3 not built, ClamAV adapter built but not verified (M2, M3) |
| F5 | App drawers: `JournalDrawer`, `JournalViewDrawer`, `VoucherDrawer`, `ApprovalJournalDrawer` | One shared `AttachmentsPanel` component |
| F6 | C7 service template, wiring checklist and Wolverine rules (public types, singletons for factory clients – D-C7-5) | Reused as is |

## 1. Deliverables

1. Document service (Domain / Application / Infrastructure / Api), migration `InitialCreate`, settings catalogue.
2. Contracts: `accounts/v1/document_owner.proto`; events `DocumentAttachedV1`, `DocumentRemovedV1`.
3. Engine: `DocumentOwnerGrpcService`, `accounts.journal.attach`, `journals.attachment_count` + consumers (migration).
4. Notification: catalogue type `document.infected`.
5. App: `AttachmentsPanel` in the four drawers, paper-clip column in the journal and voucher lists.
6. Wiring: solution, gateway, `common.ps1` (`nexora_document`), `configure-secrets.ps1`, start / stop scripts, runner / kit.
7. `Documents.Tests.ps1` DM-00..; docs (sprint §5 as built, database design §8, overview, setup, context).

## 2. Design

### 2.1 Tables (`nexora_document`, schema `document`)

`documents` (§1.1 of the sprint file; indexes (`owner_type`, `owner_id`, `removed_at`), (`scan_status`) filtered
`Pending`), `document_access_log` (id, document id, user id, action, at). Files: `{root}/{yyyy}/{MM}/{id:N}` – no user
input in paths.

### 2.2 Components

`IFileStore` (`FileSystemFileStore`: write to a temporary file, then move; read stream; delete), `IFileScanner`
(`DevelopmentFileScanner` – Clean + warning, refused outside Development; `ClamAvFileScanner` – clamd `INSTREAM` over
TCP), `FileSignature` (magic numbers per extension; ZIP container for xlsx / docx checked for `[Content_Types].xml`),
`FileNameSanitizer`, `IDocumentOwner` (Engine gRPC with the caller's bearer token, resolved per call – D-C7-5),
`ScanWorker` (claims `Pending` with `SKIP LOCKED`), `OrphanSweep` (files without a live row).

### 2.3 Engine (E-C9-1)

`DocumentOwnerGrpcService.CheckAccess` → load the journal through the normal repository (data scope applies), map the
journal type to journal / voucher permissions, evaluate the action against the status table of the sprint file §1.2,
answer allowed + organization / unit / status / reason. `AttachmentCountHandler` for the two events (processed-event
store; count never below 0). Migration `AttachmentCount`.

### 2.4 Upload limits

Kestrel / form limits in the Document service from `Documents:MaxUploadBytes` (technical ceiling, 50 MB); the
business limit is the setting. The gateway (Ocelot) forwards multipart bodies; its request-size limit is checked and set
from configuration if needed (E-C9-4).

## 3. Code affected

### 3.1 Within C9

`Api/src/Services/Document/*`, `App/src/domains/documents/*` (panel, service, models), `tests/runtime/Documents.Tests.ps1`.

### 3.2 Changes outside C9 – **each needs its own approval** (§7)

| Item | Where | Change |
|---|---|---|
| **E-C9-1** | Accounting Engine | `DocumentOwner` gRPC, key `accounts.journal.attach` (JR-02 / catalogue counts updated), `journals.attachment_count` + event consumers (migration), list DTOs carry the count |
| **E-C9-2** | Contracts | `document_owner.proto`; `DocumentAttachedV1`, `DocumentRemovedV1` |
| **E-C9-3** | Notification (closed C7) | Catalogue type `document.infected` (Documents category, in-app + email; NT-00 / NT-11 counts) |
| **E-C9-4** | Wiring | `Nexora.slnx`, gateway routes + Swagger, `common.ps1`, `configure-secrets.ps1` (connection strings only – no service client in C9), `start-all.bat` / `stop-all.bat`, runner / kit; User Administration menu unchanged (no new screen) |
| **E-C9-5** | App (closed screens) | `AttachmentsPanel` inside `JournalDrawer`, `JournalViewDrawer`, `VoucherDrawer`, `ApprovalJournalDrawer`; paper-clip column in the journal and voucher lists |

**User action before S1 runs:** `setup-postgres.ps1` (creates `nexora_document`) and `configure-secrets.ps1`.

## 4. Implementation sequence

| Step | Content | Gate |
|---|---|---|
| S0 | Snapshot, baseline build | – |
| S1 | Service skeleton, wiring (E-C9-4), migration, settings catalogue | – |
| S2 | Contracts (E-C9-2), Engine `DocumentOwner`, attach key, counts (E-C9-1) | – |
| S3 | Store, signature, sanitizer, upload / list / download / remove, audit, access log | – |
| S4 | Scanners, scan worker, infected handling (E-C9-3), orphan sweep | – |
| S5 | App panel and list column (E-C9-5) | – |
| S6 | `Documents.Tests.ps1`, count updates, builds, frontend checks, complete suite with outage tests, docs; stop | **G3-C9** |

## 5. Test matrix (`tests/runtime/Documents.Tests.ps1`, runtime only)

| Id | Case |
|---|---|
| DM-00 | Health, tables, settings registered, `accounts.journal.attach` registered |
| DM-01 | Upload a PDF to a draft journal: 201, Pending → Clean, listed; storage key not in any answer; file under the root |
| DM-02 | Validation: wrong extension, PNG renamed to `.pdf`, too large (setting lowered for the company), 21st file → 400 `document.invalid`; nothing stored |
| DM-03 | Download: content and SHA-256 equal the upload; headers (attachment, nosniff); access log + audit |
| DM-04 | Remove while Draft with a reason: gone from the list, file deleted, audit; after posting: remove 403 |
| DM-05 | Posted journal: attach refused without `accounts.journal.attach`, allowed with it; Cancelled journal: refused |
| DM-06 | Access: user of another company 404 / 403; branch-scoped user cannot see another branch's journal attachments; user without view 403 |
| DM-07 | Vouchers use the voucher permissions (journal-only user refused on a voucher) |
| DM-08 | Infected (EICAR test string, Development scanner flags it): status Infected, file deleted, download 409, uploader notified |
| DM-09 | Attachment counts on the journal list after attach and remove (events, idempotent) |
| DM-10 | File-name sanitising (`..\..\evil.pdf`, control characters) – stored name safe, file under the root |
| DM-11 (outage) | Engine stopped: upload / list 503, nothing stored |
| DM-12 (outage) | Document stopped: journal screens and APIs work; panel API 503 |

## 6. Verification

Build 0 / 0 (Release + Debug non-incremental), frontend checks, Documents suite, Journals / Vouchers / Notifications
suites, complete suite with outage tests. No browser checklist (P3-Q20).

## 7. Decisions requiring the user's approval (all **proposed**)

| # | Question | Recommendation | Alternative |
|---|---|---|---|
| M1 | Owners in C9 | **Journals and vouchers** (one owner type `accounts.journal`) | Also parties / bank reconciliations now |
| M2 | S3 / MinIO adapter | **Not built in C9** (interface only); built and verified with the Docker work | Build it now unverified (adds AWSSDK.S3) |
| M3 | ClamAV | **Adapter built (clamd INSTREAM, no package), not verified locally**; Development scanner in tests, refused outside Development | Defer the adapter too |
| M4 | Development scanner test hook | **Flags the standard EICAR test string as Infected** (so DM-08 can test the infected path) | Always Clean |
| M5 | Scan timing | **Asynchronous worker** (same path everywhere; Pending until scanned) | Scan inside the upload request |
| M6 | Infected file | **Delete the file, keep the row, notify the uploader** (`document.infected`, E-C9-3) | Quarantine folder |
| M7 | Attach rules | **As the sprint file §1.2** (edit permission before posting, `accounts.journal.attach` after, never on Cancelled) | Attach only on drafts |
| M8 | Remove rules | **Draft only, reason required**; posted / submitted attachments stay | Remove until posting |
| M9 | Settings | **`document.max-size-mb` (1–50, default 10) and `document.allowed-types` (subset of the supported seven)**, global + organisation | Technical settings only |
| M10 | Attachment counts | **Engine column from events**, shown in the journal and voucher lists | App asks the Document service per row |
| M11 | Downloads | **Streamed through the gateway with the user token**, `attachment` + `nosniff`, no inline preview | Inline preview for PDF / images |
| M12 | Generated files / signed links | **C10** | Now |
| M13 | Admin screen (`documents.admin.view`) | **Not in C9** (no key registered) | Storage / scan status screen now |
| M14 | Sprint files | `DocumentManagement.md` now; `ReportExport.md` / `ManagementDashboard.md` before C10 / C11 | – |

## 8. Risks

| Risk | Mitigation |
|---|---|
| Malicious uploads | Extension + signature, size cap, sanitised names, store paths from ids only, scan before download, `nosniff` + attachment |
| Access leaks | Every call asks the Engine with the user's token (data scope, permissions); keys never exposed |
| Storage and database diverge | File written before commit, deleted after removal; orphan sweep |
| Unverified adapters (ClamAV) | Marked unverified; Development scanner refused outside Development; verification with the Docker work |
| Large uploads through the gateway | Limits from configuration, streamed, DM-02 |

## 9. Close-out

Stop for **G3-C9** with results, deviations and remaining risks. C10 is not started without the user's go-ahead.

---

© 2026 NEXORA. All rights reserved.
