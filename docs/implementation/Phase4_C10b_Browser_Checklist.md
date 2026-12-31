# Phase 4 – C10b Browser Checklist (sales returns / GST credit notes)

| Item | Value |
|---|---|
| Purpose | Manual check of what the runtime suite cannot see: the *Sales → Returns* screens, the return drawer, the detail view, the credit-note print and the return entry points on the invoice (TC-C10b-7 of `Phase4_Test_Coverage_Plan.md`). The rules behind every step are covered by `SalesReturns.Tests.ps1` (SR-00..SR-19) |
| Sprint file | `SalesReturnsAndReceipts.md` §5, §6 and AB-C10b-15 / AB-C10b-17 |
| Browser | A current Chromium-based browser (Edge or Chrome); one normal window and one private/incognito window |
| Author | admin@nexroa.com |
| Copyright | © 2026 NEXORA |

## Before you start

The services (Sales on 7241 / 7242, Inventory, the Accounting Engine, Workflow, Configuration), the gateway and the frontend dev server are
running (see `Local_Development_Setup.md` §5).

- Frontend: <http://localhost:7001>
- Administrator: username `admin`; the password is `BootstrapAdminPassword` in `%LOCALAPPDATA%\Nexora\local-dev\credentials.json`. Open the file yourself; do not paste the password anywhere else.
- Data needed (prepare before starting; any company with sales set up will do):
  - **INV-A**: a posted walk-in invoice of two tagged pieces paid by card, issued by Inventory (stock *Issued*).
  - **INV-B**: a posted invoice of a named customer paid partly in cash (e.g. 40,000 cash + card) with two pieces.
  - **INV-C**: a posted repair-order invoice with a service line and a counter piece.
  - A Workflow rule of type `sales.return` that you can switch on and off, and a second user with `workflow.approval.decide`.
  - A restricted user `qa.browser` with only `sales.invoice.view` (no `sales.return.*`).
- The browser loads permissions at sign-in, on reload (F5) and after an organisation switch.

## Steps

| # | Step | Expected result | Result |
|---|---|---|---|
| R1 | Sign in as `admin`; open **Sales → Returns** | Page *Sales returns*: the server-paged list (date, credit note, invoice, customer, branch, amounts, status, stock and accounting), **New return**, search and export. Walk-in mobile numbers are masked in the list | |
| R2 | Click the export button and open the file | The rows of the current filter; mobile numbers masked; no GSTIN column | |
| R3 | **New return** → the invoice picker: search INV-A, pick it | The return drawer opens on INV-A: both pieces with ticks, the note "Returns are taken until <date>. The credit note uses the invoice's own figures." | |
| R4 | Tick the first piece | The figures (Taxable value, CGST / SGST or IGST, Cess, round-off, *Credit note total*) appear from the server preview; the info line "Refund up to … ; cash up to … . The rest stays as credit." Nothing is editable in the figures | |
| R5 | **Add refund / credit**: Card for the total; enter a reason of 2 characters → **Save draft** | The reason is refused (3–500 characters); after a longer reason the draft is saved with a *RET-…* reference and status *Draft*, no number | |
| R6 | Reopen INV-A from **Sales → Invoices** → **Return…** | The drawer opens on the invoice; the first piece shows the draft holding it and cannot be ticked | |
| R7 | Close; open the draft from the list → **Cancel draft** (confirm) | Status *Cancelled*; on INV-A the piece can be ticked again | |
| R8 | Return the first piece again with a card refund → **Post return** (no rule active) | Status *Posted* shortly after with a number *CN/{BRANCH}/…*; *Stock Returned* with the *SRN/…* document; *Accounting Posted* with the journal number; *Date* = today (the posting day) | |
| R9 | On the posted return: **Print credit note** | The GST credit note PDF: number, date, *Against invoice* with the invoice date, seller GSTIN, the line, the tax components and the total; it matches the screen | |
| R10 | INV-A detail | The invoice itself unchanged; its *Returns* list shows the credit note with date and total | |
| R11 | Return the second piece of INV-A | The figures of the last return take the remainder of the tax; after posting the number follows R8 without a gap; INV-A has nothing left to return | |
| R12 | INV-B: return the first piece refunded fully in **Cash** → post. Then start a return of the second piece | The info line shows cash up to 40,000 less the first refund. A cash amount above it is refused on save with the server's message (*cash_refund_exceeds*); exactly the cash left is accepted | |
| R13 | INV-C: open **Return…** | The service line shows *Service line* and cannot be ticked; the counter piece can be returned | |
| R14 | Switch the `sales.return` rule on. Return a piece and **Post return** | Status *Submitted*, no number. As the approver (private window) open **Approvals** and approve it: the return becomes *Posted* with the next number. A second one rejected becomes *Rejected* with the reason; its piece is free again | |
| R15 | On a return whose stock is *Failed* (if one is available from the runtime data) click **Retry stock** | Stock becomes *Returned* with the SRN document. If none is available, record "not available" (covered by SR-08) | |
| R16 | An invoice older than the return window (setting `sales.return.max-days`, e.g. set it to 1 for a day-old invoice in **Administration → Settings**, then reset it) | The drawer shows the warning "The return window closed on <date>." and nothing can be posted; a draft saved earlier is refused on **Post return** with the window message | |
| R17 | Open a credit note with open credit on a new invoice of the same customer: the advance tender | The credit note is offered in the advance tender with kind *CreditNote* and its open amount | |
| R18 | Help: open the help panel on *Sales returns* | The help says the credit note is dated the day it is posted and that a draft cannot be posted once the window has closed | |
| R19 | Private window: sign in as `qa.browser`; open <http://localhost:7001/sales/returns> | **Access denied**; the menu has no *Returns*; on an invoice detail there is no **Return…** button | |

## Results

**Not yet executed (G3-C10b, 2026-12-24):** no browser could be driven from the development session (no browser tool and no
browser-automation package installed, and no new npm packages may be added). The checklist is ready for a manual run; until then
these screens are covered by typecheck, lint, build, `Check-FrontendRules` and the runtime suite (`SalesReturns.Tests.ps1`).

---

© 2026 NEXORA
