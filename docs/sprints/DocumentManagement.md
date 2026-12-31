# Document Management (Attachments)

| Item | Value |
|---|---|
| Phase / checkpoint | 3 – **C9** (Sprint 15: Document service, attachments on journals and vouchers; work package 3.7) |
| Status | **Closed 2026-11-30 (G3-C9 approved)**; approved 2026-11-28 (G1-C9) (with `docs/implementation/Phase3_C9_Task_Plan.md` §7 decisions M1–M14 and cross-service items E-C9-1..5) |
| Services | **Document (new)** – 7201 / 7202, `nexora_document`; Accounting Engine (`DocumentOwner` gRPC, attachment counts, `accounts.journal.attach`); Notification (type `document.infected`); App (attachments panel) |
| Depends on | `JournalManagement.md`, `VoucherManagement.md` (journal / voucher statuses, permissions, data scope), `Notifications.md` (`NotificationRequestedV1`) |
| Decisions | P3-Q15 (FileSystem store locally, S3 adapter; ClamAV adapter, Development scanner; downloads only when Clean), P3-Q16 (owner check by gRPC; attach any time – after posting with `accounts.journal.attach`; remove only while Draft; 10 MB; `pdf,png,jpg,jpeg,xlsx,csv,docx`; signature check; 20 per entity), P3-Q19 |
| Author | admin@nexroa.com |
| Copyright | © 2026 NEXORA |

---

## 1. Document service

Cloned from the Sample template like Notification (C7). Database `nexora_document`, schema `document`; files outside
the database in an `IFileStore`. Gateway route `/api/v1/documents` + `/{everything}`. Ports, storage root and limits
come from configuration.

### 1.1 Documents

| Column | Meaning |
|---|---|
| `id`, `organization_id`, `unit_id` | Company and branch of the owner (from the owner check) |
| `owner_type`, `owner_id` | `accounts.journal` and the journal id (vouchers are journals) |
| `file_name` (sanitised), `content_type`, `size_bytes`, `sha256` | Facts of the upload; content is immutable |
| `storage_key` | Opaque key in the file store – **never returned** |
| `scan_status` | `Pending` → `Clean` / `Infected` / `ScanFailed` |
| `uploaded_by`, `uploaded_at`, `removed_by`, `removed_at`, `removal_reason` | Removal is a flag; the stored file is deleted after commit |

`document_access_log` (document, user, action `Download`, at) – every download; audit category `Document`.

### 1.2 Owner check – `DocumentOwner.CheckAccess` (Engine gRPC, user token forwarded)

Request: owner type, owner id, action (`View`, `Attach`, `Remove`). The Engine loads the journal **in the caller's data
scope** and answers allowed / denied with the company, branch and status. Rules:

| Action | Journal statuses | Permission (by journal type: vouchers use `accounts.voucher.*`) |
|---|---|---|
| View / download | any | `accounts.journal.view` / `accounts.voucher.view` |
| Attach | Draft, Submitted, UnderApproval, Approved, Rejected | `accounts.journal.edit` / `accounts.voucher.edit` |
| Attach | Posted, Reversed | **`accounts.journal.attach`** (new, also for vouchers) |
| Attach | Cancelled | never |
| Remove | **Draft only** | edit permission; posted journals' attachments are append-only |

Engine unavailable → 503 `dependency_unavailable`, nothing stored or changed.

### 1.3 Upload – `POST /api/v1/documents` (multipart: `ownerType`, `ownerId`, `file`)

1. Owner check (`Attach`).
2. Size ≤ `document.max-size-mb` (10); extension in `document.allowed-types` (`pdf,png,jpg,jpeg,xlsx,csv,docx`) **and**
   the file signature matches the extension (PDF `%PDF`, PNG, JPEG, ZIP-based `xlsx` / `docx`, CSV plain text without
   NUL bytes); at most `Documents:MaxPerEntity` (20) active documents per owner → otherwise 400 `document.invalid` with
   the reason.
3. File name sanitised (path parts and control characters removed, ≤ 200 characters); SHA-256 computed while
   streaming to the store; row `Pending`; `DocumentAttachedV1`; audit `document.attached`.
4. The scan worker scans `Pending` documents: `Clean` → downloadable; `Infected` → file deleted from the store, row
   kept, uploader notified (`document.infected`), audit; scanner error → `ScanFailed` (retried by the worker up to
   `Documents:ScanAttempts`, then stays `ScanFailed`, not downloadable).

### 1.4 List, download, remove

- `GET /api/v1/documents?ownerType=&ownerId=` (owner check `View`): active documents, newest first – name, type,
  size, scan status, uploaded by / at; never the storage key.
- `GET /api/v1/documents/{id}/content` (`View`): only `Clean`; `Content-Disposition: attachment`,
  `X-Content-Type-Options: nosniff`, the stored content type; access log + audit `document.downloaded`.
- `DELETE /api/v1/documents/{id}` with a reason (`Remove`): flag, `DocumentRemovedV1`, audit `document.removed`, file
  deleted after commit (a later sweep deletes files a failed delete left behind).

### 1.5 Attachment counts

The Engine keeps `journals.attachment_count` from `DocumentAttachedV1` / `DocumentRemovedV1` (idempotent); journal
and voucher lists show a paper-clip column.

---

## 2. Screens

**Attachments panel** in the journal and voucher drawers (edit and view) and the approval drawer (view only):
drag-and-drop or Browse (type and size hint from the settings), list with name, size, uploaded by / at and scan status
("Checking…", "Blocked – infected", "Scan failed"), Download for Clean files, Remove (with reason) only while Draft
and with the edit permission. Upload after posting appears only with `accounts.journal.attach`.

---

## 3. Settings, permissions

| Setting | Type | Default | Scope |
|---|---|---|---|
| `document.max-size-mb` | Integer (1–50) | 10 | Global + organisation |
| `document.allowed-types` | String (extension list from the supported set) | `pdf,png,jpg,jpeg,xlsx,csv,docx` | Global + organisation |

Technical: `Documents:Storage:Provider` (`FileSystem`), `Documents:Storage:Root`
(`%LOCALAPPDATA%\Nexora\documents` in Development), `Documents:Scanner` (`Development` / `ClamAV`),
`Documents:ClamAV:Host` / `Port`, `Documents:MaxPerEntity` (20), `Documents:ScanAttempts` (3).

Permissions: attachments have no keys of their own (the owner decides); Engine adds `accounts.journal.attach`.

---

## 4. Acceptance criteria

| # | Criterion |
|---|---|
| DM-AC1 | Wrong type, wrong signature, too large, too many → refused with the reason; nothing stored |
| DM-AC2 | Downloads only for Clean files; infected files are removed from storage and the uploader told |
| DM-AC3 | Access follows the journal: data scope and permissions; posted journals accept attachments only with `accounts.journal.attach` and never lose one |
| DM-AC4 | Storage keys never leave the service; every upload, download and removal is audited |
| DM-AC5 | Engine unavailable → 503 and nothing changes; Document unavailable → the journal screens still work, the panel shows the error |

## 5. As built in C9 (2026-11-29)

The C9 plan (`Phase3_C9_Task_Plan.md`) is kept unchanged at the user's request; this section is the implementation
record.

- **Built:** contracts `accounts/v1/document_owner.proto`, `DocumentAttachedV1` / `DocumentRemovedV1`; Engine
  `DocumentOwnerGrpcService` (user tokens only, journal read in the caller's data scope, permissions evaluated without a
  denial audit), key `accounts.journal.attach`, attachment counts (migration `AttachmentCount`, grant to
  `nexora_engine_app`) shown as `attachmentCount` on journal and voucher list items; Notification type
  `document.infected`; Document service (migration `InitialCreate`, `FileSystemFileStore`, `DevelopmentFileScanner` /
  `ClamAvFileScanner`, `ScanWorker`, `OrphanSweepWorker`, REST upload / list / download / remove); gateway routes,
  local-dev scripts, runner / kit; App `AttachmentsPanel` (journal, voucher, view and approval drawers) and a Files column;
  runtime suite `Documents.Tests.ps1` DM-00..DM-12.
- **Differences from the plan:**
  - Counts live in `journal_attachment_counts`, not on the journal row – an upload must not change the journal's row
    version while a user edits the draft.
  - Attachment audit records use the existing category `Transaction` (a new `Document` category would change the
    closed Audit service).
  - The shared HTTP client sends `FormData` bodies unchanged (file uploads).
  - Voucher-permission and branch-scope cases are not runtime-tested (same Engine rule code as journals; vouchers need a
    larger set-up).
  - The gateway's default request size (about 30 MB) caps uploads below the 50 MB maximum of `document.max-size-mb`
    (default 10 MB).
- **Defect found by the tests and fixed:** the scan worker saved without the outbox unit of work, so the infected
  notification and its audit record were not sent (DM-07); it now saves through `IUnitOfWork`.
- **Verification (2026-11-30):** builds Release / Debug 0 warnings, 0 errors; frontend typecheck, lint, build and
  `Check-FrontendRules` clean; Documents 13/13; complete suite with outage tests 498/500 – JR-01 needed the new table
  `journal_attachment_counts` in its expected list (test updated) and R5 hit a rate-limit window boundary (timing);
  Journals 12/12 and Regression 13/13 on rerun.
- **Development:** files under `%LOCALAPPDATA%\Nexora\documents`; the Development scanner marks every file Clean except
  one containing the EICAR test marker.

## 6. Images and thumbnails (2026-12-27)

Designs, item categories and main categories of Inventory carry images (`InventoryMasters.md` §1.9, §1.10).

- **Image owners:** owner types in `Documents:ImageOwnerTypes` (`inventory.design`, `inventory.category`,
  `inventory.main-category`) accept only `png`, `jpg`
  and `jpeg` (400 `document.invalid`), in addition to the company's allowed types.
- **Thumbnail:** made by the scan worker once the image is `Clean`: JPEG, longest side `Documents:Thumbnails:Size` (256 px), upright
  (EXIF orientation), without the metadata of the original. Stored beside the file (`{key}.thumb`), key in `documents.thumbnail_key`
  (migration `DocumentThumbnails`), deleted with the image and covered by the orphan sweep. Images above
  `Documents:Thumbnails:MaxSourcePixels` (60 million) or unreadable ones keep no thumbnail; the scan result is not affected.
- **`GET /api/v1/documents/thumbnails?ownerType=&ownerIds=&ownerIds=…&latestOnly=true`:** the newest image of up to
  `Documents:Thumbnails:MaxOwners` (100) records in one request, or every image of one record (`latestOnly=false`). Answer:
  `thumbnails` (owner, document, content type, base64 data) and `pendingOwnerIds` (still being checked). Records the caller may not
  view are left out. Showing a thumbnail is **not** a download: no access-log entry, no audit record.
- **Owner check:** `DocumentOwner.FilterViewable` (one call for all records), implemented by Inventory only; other owners answer
  `Unimplemented`.
- **Library:** SkiaSharp (MIT) with the Linux natives without system dependencies.
- **Runtime test:** `InventoryMasters.Tests.ps1` IM-09.

## CLAUDE **Important**
- Show the execution task plan (`Phase3_C9_Task_Plan.md`) before changing existing code; Engine, Notification,
  Contracts, gateway and App changes outside the new service need their own approval (E-C9-1..5).
- Never trust the client's content type or file name; never expose storage paths. No unit tests; runtime suite
  `Documents.Tests.ps1` DM-xx.

© 2026 NEXORA. All rights reserved.
