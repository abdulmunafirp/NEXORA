# NEXORA – next_step.md 2026-11-25: party control accounts and automatic voucher control account

Author: admin@nexroa.com · © 2026 NEXORA

Source: `docs/requirements/next_step.md` (2026-11-25). One checkpoint **NS5-C1** (both items; the voucher feature
uses the default account introduced by the first). Snapshot: `%LOCALAPPDATA%\Nexora\snapshots\YOA-pre-NS5-C1-20261125-233713.zip`.

## 1. Scope and decisions

| # | Topic | Decision |
|---|---|---|
| NS5-1 | Several control accounts per party | New child table `engine.party_control_accounts` (party, kind, ledger account, order). The **default** of each kind stays on `parties.receivable_account_id` / `payable_account_id`, so automatic postings (`PartyControl`), `PartyCreatedV1`, open items, ledger, verify and reports are unchanged. Existing parties back-filled by the migration. |
| NS5-2 | API shape | Backward compatible: `receivableAccountId` / `payableAccountId` = default; new optional `receivableAccountIds` / `payableAccountIds` = all accounts. Omitted lists keep the default only; a default missing from its list is added first. Max 20 per kind; duplicates → 400 `party.control_account_duplicate`; wrong kind / inactive / not postable → 400 `party.control_account_invalid`. |
| NS5-3 | Line rule | Unchanged (`ReceivablesPayables.md` §1.2 point 3): any Receivable / Payable account of the matching kind is accepted on a party line; the party's accounts are what the forms offer and fill in. |
| NS5-4 | Party screen | "Receivable accounts" / "Payable accounts" lists with **Add receivable account** / **Add payable account**, a **Default** marker per row and remove (the default passes to the next row); same pattern as addresses. |
| NS5-5 | Voucher auto-selection | Frontend only (`voucherPartyLine.ts` + `useVoucherEditor.selectParty`). Receipt → customer's default receivable account, Payment → supplier's default payable account; party set on the line; first empty line or a new line; amounts never filled. Only the system-filled line (while its account and party are unchanged) is updated on a party change; lines of a loaded voucher count as manual. No usable account → inline warning. Uses the existing `/form/parties` and `/form/accounts` data – no new API calls. Contra and General journals unaffected. |
| NS5-6 | Tests | Runtime suite `ControlAccounts.Tests.ps1` (registered in the runner): PC-00..PC-07 against the live stack; VP-01..VP-08 run `VoucherPartyLine.scenarios.mjs`, which compiles the shipped frontend module with the App's TypeScript and drives the same calls the editor makes (no unit-test project, CLAUDE.md). JR-01 table list gains `party_control_accounts`. |

| NS5-7 | Account list by party (user request 2026-11-26, option 1) | Frontend only: on Receipt / Payment with a header party, the line Account dropdown shows only the party's own receivable / payable accounts (default first) plus all non-control accounts; accounts already on a line stay listed; no party → unchanged. Server rule unchanged. `lineAccountsFor` in `voucherPartyLine.ts`, used by `VoucherDrawer.tsx`; check VP-09. |

## 2. Files changed

Backend (Accounting Engine): `Domain/Parties/Party.cs` (`PartyControlAccount`, `PartyControlKinds`, list handling),
`Application/Parties/PartyPorts.cs`, `PartyCommands.cs`, `PartyQueries.cs`, `FormOptions.cs`,
`Infrastructure/Persistence/PartyMappings.cs`, `PartyRepositories.cs`, migration `20261125181055_PartyControlAccounts`
(+ designer, model snapshot).

Frontend: `models/partyModels.ts`, `models/voucherPartyLine.ts` (new), `hooks/useJournalEditor.ts` (`replaceLines`,
exported `emptyLine`), `hooks/useVoucherEditor.ts` (`selectParty`, `partyNotice`), `components/parties/PartyFormFields.tsx`,
`components/parties/PartyDrawer.tsx`, `components/vouchers/VoucherHeaderFields.tsx`, `components/vouchers/VoucherDrawer.tsx`,
help `partiesHelp.ts`, `vouchersHelp.ts`.

Tests: `tests/runtime/ControlAccounts.Tests.ps1` (new), `VoucherPartyLine.scenarios.mjs` (new),
`Invoke-RuntimeTests.ps1` (suite `ControlAccounts`), `Journals.Tests.ps1` (JR-01 table list).

Docs: `docs/sprints/ReceivablesPayables.md` §1.1, `docs/sprints/VoucherManagement.md` §1.1, this file.

## 3. Checkpoint log

| Checkpoint | Date | Result |
|---|---|---|
| NS5-C1 | 2026-11-25 | Builds Release + Debug 0/0 (non-incremental); frontend typecheck / lint / build clean; scenario script VP-01..08 8/8. Complete runtime suite with outage tests **353/353** (337 + PC-00..07 + VP-01..08; JR-01 with the new table). Log `%LOCALAPPDATA%\Nexora\ns5-c1-suite.log`. Awaiting the user's review. |
| NS5-C1 follow-up (NS5-7) | 2026-11-26 | Account list by party: frontend typecheck / lint / build clean; suite ControlAccounts **17/17** (incl. VP-09). Backend unchanged, so the complete suite was not re-run. |
