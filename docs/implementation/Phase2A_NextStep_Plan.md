# Phase 2A – next_step.md (2026-11-24) execution plan

| Item | Value |
|---|---|
| Source | `docs/requirements/next_step.md` (six items, 2026-11-24) |
| Specs touched | `ChartOfAccounts.md` §1.5, `JournalManagement.md`, `ApprovalWorkflow.md` §1.2–§1.5, `UserManagement` (security tab) |
| Procedure | context.md §2: snapshot → change → full build 0/0 → frontend checks → complete runtime suite `-IncludeOutageTests` → checkpoint log → wait for review. No unit tests (CLAUDE.md) |
| Status | **Approved 2026-11-24** (NS4-1 keep segregation of duties; NS4-2, NS4-4 defaults; NS4-3 leave unset) – checkpoint by checkpoint, review after each |
| Author | admin@nexroa.com |

---

## 1. Findings (current code)

| # | Requirement | What the code does today | Gap |
|---|---|---|---|
| R1 | Ind AS template + configurable default standard | Templates are data files (`AccountingConfig.Api/Templates/*.json`, `Chart:TemplateFiles`); only `standard-ifrs.json`; the empty chart offers "Apply standard template" (any template) and "Add root group" | No Ind AS file; templates have no accounting standard; no setting for the default; the company's standard is not stored |
| R2 | Names instead of user ids in journal screens | Engine returns `createdBy`, `postedBy`, status-history `changedBy` as user ids; the approval trail already shows names (`decidedByName`). Period history (`changedBy`, `statusChangedBy`) has the same problem | Engine (and Accounting Configuration) do not resolve names. User Administration already serves `ApproverCheck.GetUserNames` (gRPC) |
| R3 | Approval rules: "Branch" → "Organization Name", searchable | `RuleDrawer.tsx` plain `Select allowClear` | Label + `showSearch optionFilterProp="label"` (same pattern as the journal branch and level role pickers) |
| R4 | Approve on the details view; bulk approve | Approve / Reject icons per row only; the details drawer (`ApprovalJournalDrawer`) is read-only; `DataTable` has no row selection | Approve / Reject in the drawer; row selection in `DataTable`; a bulk endpoint |
| R5 | System Administrator: unrestricted approval access | Role `SYSTEM_ADMINISTRATOR` has `GrantsAll` (all permissions already) and the data scope carries `SystemAdministrator`; Workflow still requires the level's role (`HoldsRole`) and the branch in the data scope; *My approvals* lists only role-matched items | Bypass the role and branch checks for System Administrators, in the API |
| R6 | Reset Password enabled right after creating a user | The login account is provisioned asynchronously (User Administration → Identity event); the drawer loads the identity status once, sees `provisioned = false` ("Being created…") and never reloads | Re-read the status until provisioned |

---

## 2. Decisions (proposed defaults – NS4)

| # | Question | Proposed default |
|---|---|---|
| NS4-1 | Does the System Administrator override also bypass segregation of duties (initiator may approve own journal; one user may decide several levels)? | **No** – the System Administrator bypasses role, branch and level-role restrictions, but the initiator still cannot decide their own submission and one user still decides one level. The Accounting Engine re-checks segregation at posting; a full override would weaken the main control of the approval design |
| NS4-2 | What does a System Administrator approval do on a multi-level rule? | Decides the **current level** (like any approver); the step is marked `override = true` and the audit record says "System Administrator override" |
| NS4-3 | Existing companies that already have a chart (no stored standard) | **Decided 2026-11-24: leave unset** – no backfill; the chart page shows "Not recorded" for such companies (an administrator may set it once through the profile endpoint while it is unset); companies without a chart get their standard when the chart is created |
| NS4-4 | Starting from scratch | The empty-chart screen first asks for the **accounting standard** (pre-selected from the setting); "Start from scratch" stores that standard with source `Manual`. Any template can still be chosen manually (the list is pre-filtered to the standard, with "show all templates") |

Further fixed choices: setting `accounts.coa.default-standard` (Enum `IFRS` / `IND_AS`, default `IFRS`, global only); bulk approval limit `Workflow:BulkApprovalMaxItems` (default 100); identity-status re-read every 2 s for up to 30 s (`appConfig`).

---

## 3. Checkpoints

### C1 – Approvals: label / search, approve from details, bulk approval, System Administrator (R3, R4, R5)

| # | Change |
|---|---|
| 1 | `RuleDrawer.tsx`: label **Organization Name**, `showSearch optionFilterProp="label"`, placeholder "Whole company", help text adjusted (Add and Edit share the drawer); help `approvalRulesHelp.ts` wording |
| 2 | Workflow: `ApproverAuthority` – one place deciding "may decide": System Administrator (data scope flag) → role and branch checks skipped; everybody else unchanged. Segregation of duties per NS4-1 for everyone. `approval_steps.override` (bool, migration); audit `workflow.approval.approved` gets `override` |
| 3 | Workflow: *My approvals* for a System Administrator = every pending instance of the company the caller may decide (segregation still filters); rules endpoints already open through `GrantsAll` – verified, plus the branch scope of rule lists bypassed for System Administrators |
| 4 | Workflow: `POST /api/v1/workflow/approvals/bulk-approve { items: [{ instanceId, rowVersion }], comment? }` (`workflow.approval.decide`): 1..`Workflow:BulkApprovalMaxItems` distinct ids; each item runs the existing single-approve use case in **its own transaction** (same checks, audit, outbox); result `[{ instanceId, reference, outcome: Approved / Failed, code, message }]`; duplicates in the request rejected (400); an already-decided item fails with its normal code (409) – no double approval |
| 5 | Frontend `DataTable`: optional `selection` prop (checkbox column, selected keys, `isSelectable(row)`), reusable by other screens |
| 6 | *My approvals*: checkboxes on the Pending tab, **Approve selected (n)** button (enabled with ≥ 1 selected), confirmation with optional comment, result dialog listing approved and failed items with reasons; list reload |
| 7 | Details drawer (`ApprovalJournalDrawer`): **Approve** / **Reject** buttons for pending items the list offered (the API checks again); after a decision the drawer closes and the list and the journal status reload. Existing row icons unchanged |
| 8 | Runtime tests WF-15..WF-17 added to `Workflow.Tests.ps1` (reusing its company, rules and users): label-independent API checks – System Administrator decides without the level role / outside the branch, still blocked on own submission (NS4-1); non-admin behaviour unchanged; bulk with mixed eligible / ineligible / already decided items → per-item outcomes, one audit record per approval, no duplicate step; limit and duplicate validation |

### C2 – User names in journal screens; Reset Password after creation (R2, R6)

| # | Change |
|---|---|
| 1 | Accounting Engine: gRPC client for `ApproverCheck.GetUserNames` (service identity, like Workflow); port `IUserNames` with a short cache (`UserNames:CacheSeconds`, default 60); non-GUID values (e.g. `system`) shown as "System"; unknown ids → "Unknown user"; gRPC unavailable → ids are not shown – "Unavailable" and a logged warning (the journal still loads) |
| 2 | Engine DTOs gain `createdByName`, `postedByName`, `submittedByName`, history `changedByName` (journal list, journal detail, status history); ids kept for logic (withdraw check) |
| 3 | Accounting Configuration: same for period history `changedByName` and period `statusChangedByName` |
| 4 | Frontend: journal list column, `JournalReadOnly` history, `JournalPostingDetails`, edit drawer, period history show names; a sweep of the Accounts domain for any remaining id display |
| 5 | `UserSecurityPanel` / user drawer: while `provisioned = false`, re-read the identity status every 2 s (max 30 s, then a "Refresh" link); the Reset Password (**Set temporary password**) button enables as soon as the account is ready, no page reload; permission checks unchanged |
| 6 | Runtime tests (AN-1x): journal detail / list / history return names for creator, submitter, poster, approver; period history names; newly created user reaches `provisioned` and the temporary password call succeeds without other steps |

### C3 – Indian Accounting Standards template (R1)

| # | Change |
|---|---|
| 1 | Template file gains `accountingStandard`; `chart_templates.accounting_standard` (migration, existing rows `IFRS`); `standard-ifrs.json` gets `"accountingStandard": "IFRS"` (content unchanged) |
| 2 | New `Templates/standard-ind-as.json` (`STANDARD-IND-AS`, `IND_AS`), structured after Schedule III Division II (Ind AS): property, plant and equipment, capital work-in-progress, right-of-use assets, intangible assets, financial assets (investments, trade receivables, loans, cash and cash equivalents, other bank balances), inventories, current tax assets, GST input credit (CGST / SGST / IGST), TDS receivable; equity share capital, other equity (securities premium, general reserve, retained earnings, OCI reserve); borrowings, lease liabilities, trade payables (MSME / others), GST output (CGST / SGST / IGST), TDS payable, provisions, deferred tax liabilities; revenue from operations, other income; cost of materials consumed, purchases of stock-in-trade, changes in inventories, employee benefits expense, finance costs, depreciation and amortisation, other expenses, current and deferred tax. Validated by the existing template validator at start-up; added to `Chart:TemplateFiles` |
| 3 | Setting `accounts.coa.default-standard` (Enum `IFRS` / `IND_AS`, default `IFRS`, global) in the service's setting catalogue |
| 4 | Table `acctcfg.company_chart_profiles` (organization_id PK, accounting_standard, source `Template` / `Manual`, template_code, template_version, recorded_at, recorded_by); written when a template is applied or the company starts from scratch (and, as a fallback, when the first root group is created manually – with the default standard); never changed by the setting; existing companies stay unset (NS4-3) – `PUT /chart/profile` sets it once while unset |
| 5 | API: `GET /api/v1/accounts/chart/profile` (standard, source, template, default standard, available standards); `POST /chart/start-manual { accountingStandard }`; templates list returns `accountingStandard`; apply stores the profile. Audited |
| 6 | Frontend empty chart: **Accounting standard** select (pre-selected from the setting) → "Apply template" (list filtered to the standard, "show all templates" toggle) or "Start from scratch"; the chart page shows the company's standard as a tag. IFRS and manual flows otherwise unchanged; help `chartOfAccountsHelp.ts` |
| 7 | Runtime tests (AN-2x): Ind AS template listed and valid; default setting IFRS → profile pre-select; apply Ind AS to a new company → groups / accounts / profile; start from scratch stores `Manual`; changing the global default leaves existing profiles and charts unchanged; IFRS apply unchanged |

### Not in this round
Docker images (deferred). Any change to approval rule selection or the posting engine's segregation re-check.

---

## 4. Checkpoint log

| Checkpoint | Date | Result |
|---|---|---|
| C1 | 2026-11-24 | **Done, awaiting review. Complete runtime suite with outage tests: 238 passed, 2 failed (240)** – the two failures are AZ-07 / AZ-14 stopping on their new precondition (user `abdul` also holds System Administrator; accepted by the user 2026-11-24). Workflow suite alone after the last test fix: 18/18. Snapshot `YOA-pre-NS4-C1-20261124-081531.zip`. Workflow: System Administrator override in `ApprovalWorkspace` (role and branch bypass via the data-scope flag, segregation of duties kept), `approval_steps.system_override` (migration `ApprovalStepOverride`), audit `override`, My approvals / details / trail / history widened for System Administrators; `POST /approvals/bulk-approve` (`BulkApprovalCoordinator` + `IApprovalCommandSender` over the bus, one transaction per item, `Workflow:BulkApprovalMaxItems` 100, 400 `workflow.bulk_invalid`). Frontend: `DataTable` `selection` prop; My approvals checkboxes + Approve selected + result dialog; Approve / Reject in the details drawer; override shown in the trail; rule drawer "Organization Name" searchable (list column renamed too); help texts. Tests WF-15..WF-17. Test fixes found during the runs: AZ-07 had **removed the admin's System Administrator role** because `abdul` was a second holder (all later tests 403; role restored from the audit record) – AZ-07 / AZ-14 now check the precondition before changing anything; AC-05 deleted NEXORA-TRADING's projection row, now blocked by its real chart – moved to the run's own company; WF-16 now removes the test System Administrator's role in `finally` (two leftover test holders removed). Full builds Release and Debug 0/0; frontend typecheck / lint / build clean; rule check 0 violations (280 files). |
| C2 | 2026-11-24 | **Done, awaiting review. Complete runtime suite with outage tests: 243 passed, 2 failed (245)** – only the accepted AZ-07 / AZ-14 precondition stops; active System Administrators afterwards: admin, abdul. The first complete run (stopped by the user) had US-01/04/05/06/08/09 failing: environmental – the Users suite runs shortly after the Regression outage tests restart RabbitMQ, and US-01's provisioning took 36 s vs 30 s; the Users suite alone then passed 10/10 (provisioning 8 s) and the complete re-run passed it. Stopping that run also stopped RabbitMQ / Redis (outage tests restart them as children of the runner) – restarted with the local-dev scripts. Earlier notes: Snapshot `YOA-pre-NS4-C2-20261124-105031.zip`. Shared `IUserNameResolver` / `AddNexoraUserNames()` (gRPC `ApproverCheck.GetUserNames`, caller's token, 60 s memory cache, labels Approval workflow / System / Unknown user / Name unavailable); Engine and period DTOs gain `…Name` fields; frontend shows names (authorship line, history, posted facts, period history and list, journal list column); Security tab re-reads the identity status every 2 s up to 30 s. Suite `AccountsNextStep` AN-11..AN-15: 5/5 standalone. Builds 0/0, frontend checks clean, rule check 0 (283 files). Complete suite stopped by the user while in Workflow: US-01/04/05/06/08/09 failed (cascade: provisioning of the US-01 user took 36 s vs 30 s – delay before Identity received `UserCreatedV1`, cause not yet proven) plus the accepted AZ-07 / AZ-14. Next: investigate the provisioning delay, re-run the complete suite. |
| C3 | 2026-11-24 | **Done, awaiting review. Complete runtime suite with outage tests: 247 passed, 2 failed (249)** – only the accepted AZ-07 / AZ-14 precondition stops; active System Administrators afterwards: admin, abdul; the global default standard restored by AN-24. Snapshot `YOA-pre-NS4-C3-20261124-231507.zip`. `Templates/standard-ind-as.json` (`STANDARD-IND-AS`, IND_AS, 35 groups / 96 accounts, Schedule III Division II, GST CGST / SGST / IGST, TDS, MSME payables); template files carry `accountingStandard` (absent = IFRS; `coa_templates.accounting_standard`, migration `ChartProfiles`); setting `accounts.coa.default-standard` (Enum IFRS / IND_AS, default IFRS, global only); `company_chart_profiles` + `GET /chart/profile`, `POST /chart/start-manual`, `PUT /chart/profile` (once while unset; source **`Declared`** – addition to the plan so a later declaration is not mistaken for a scratch start); apply-template records `Template`, start from scratch and the first root group without a profile record `Manual`; audit `accounts.coa.standard-recorded`. Frontend: empty chart with Accounting standard picker → Apply template (filtered, "Show all templates") or Start from scratch; standard tag with one-time Set. Help and specs (ChartOfAccounts §1.5, Phase2A_Overview settings) updated. Tests AN-21..AN-24 (8/8 standalone with C2's AN-11..14). Builds Release + Debug 0/0; frontend typecheck / lint / build clean; rule check 0 (284 files). |
