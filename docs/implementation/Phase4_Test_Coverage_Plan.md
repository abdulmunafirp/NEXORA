This file is the **Phase 4 Test Coverage Plan**: runtime-test gaps that are known, accepted for now and planned for a later checkpoint.
Each gap names the rule, where it is enforced, why it is not yet covered at runtime and how it could be covered. Runtime tests only
(CLAUDE.md: no unit tests in the frontend or the backend).

Author: admin@nexroa.com
Copyright: (c) 2026 NEXORA

# 1. How to use this plan

- A gap is added when a checkpoint closes with a rule that no runtime test exercises; it is removed (moved to §3) when a test covers it.
- Priority: **High** – money, stock or numbering could go wrong unnoticed; **Medium** – a control path that is coded but only covered
  indirectly; **Low** – covered by a narrower test or by a manual browser check.
- A gap names the suite where its test belongs, so the test can be added to the existing story of that suite.

# 2. Open gaps

## 2.1 Sales returns / credit notes (C10b, `SalesReturns.Tests.ps1`)

| ID | Rule (where enforced) | Why not covered yet | How to cover | Priority |
|---|---|---|---|---|
| TC-C10b-7 (manual run) | Return screens (*Sales → Returns*, return drawer, credit-note print) | No automated UI tests by project rule; no browser could be driven from the development session (no browser tool, no automation package, no new npm packages allowed) | Run `Phase4_C10b_Browser_Checklist.md` (R1–R19) by hand and record the results there; until then covered by typecheck, lint, build, `Check-FrontendRules` and the runtime suite | Low |

# 3. Closed gaps

| ID | Gap | Closed by | Checkpoint |
|---|---|---|---|
| AB-C10b-14 a | Window closed at create / preview / *Post* | SR-12 | G3-C10b verification |
| AB-C10b-14 b | Service line not returnable (400 `sales.return.line_invalid`) | SR-11 | G3-C10b verification |
| AB-C10b-14 c | Re-check failure at the approval answer → `Rejected` with `"code: message"` | SR-12 | G3-C10b verification |
| AB-C10b-14 d | Returned order piece leaves the order `Invoiced` | SR-11 | G3-C10b verification |
| – | Gapless CN numbers under concurrent posting, rollback of a failed posting, duplicate prevention | SR-13 | G3-C10b verification |
| TC-C10b-1 | Figures changed between the draft and *Post* / the approval answer → 409 / `Rejected` `sales.return.figures_changed` (`SalesReturnPreparation.RecheckAsync`) | SR-14 – only three or more returns on an invoice of mixed rates can change figures (one tax code always splits exactly; two shares always add up); two chains (GST 3 %) + a bangle (GST 3 % + cess 1 %) whose three shares miss the invoice by a paisa are found by invoice preview; both the 409 at *Post* and the `Rejected` answer are provoked; the credit notes add up to the invoice | G3-C10b gaps |
| TC-C10b-2 | Two returns of the same invoice posted and approved at the same moment (invoice row lock) | SR-15 – never a wrong total: posted ones numbered consecutively, any refusal or rejection only `figures_changed`, the posted credit notes add up to the invoice | G3-C10b gaps |
| TC-C10b-3 | Cumulative cash refunds per invoice (`LimitsAsync`) | SR-16 – cash refundable reduced by the earlier return; the early draft refused at *Post* by the re-check; one paisa above the rest 422; exactly the rest posted | G3-C10b gaps |
| TC-C10b-4 | IGST, cess and round-off on credit notes | SR-17 – inter-state customer, GST 3 % + cess 1 %; IGST and cess by share and by remainder; round-off on → `RoundOffDebit` / `RoundOffCredit` in the journal | G3-C10b gaps |
| TC-C10b-5 | Window closing by elapsed time; the return dated the posting day (SR-R1 decision) | SR-18 – Development-only `Sales:Testing:ClockOffsetDays` (Sales restarted with +2 / +5 days); refused in Production | G3-C10b gaps |
| TC-C10b-6 | A Workflow answer redelivered (inbox + `Submitted` check) | SR-19 – the captured `ApprovalCompletedV1` published again (same event, and as a new event) through the RabbitMQ management API; nothing posted again | G3-C10b gaps |
| TC-C10b-7 (checklist) | Return screens: a browser checklist | `Phase4_C10b_Browser_Checklist.md` written (R1–R19); its manual run stays open in §2.1 | G3-C10b gaps |
