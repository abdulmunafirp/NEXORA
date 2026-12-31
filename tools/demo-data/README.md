# NEXORA demo data

Fills one isolated demo company, **NEXORA Jewellers (Demo)** (`NXJ`, showrooms Kochi and Trivandrum), through the APIs of the running
services. Nothing is written to a database directly, so ledger, stock, GST and reports agree with each other. Other companies are not
touched. All names, GSTINs and numbers are invented. For local development only.

## Run

The services must be running locally and the `admin` password must be in the local credential store
(`%LOCALAPPDATA%\Nexora\local-dev\credentials.json`).

```
node tools/demo-data/seed-demo-data.mjs            # everything
node tools/demo-data/seed-demo-data.mjs sales      # one stage: masters | ledger | purchases | sales | finish
```

Do not run two stages at the same time: they share the progress file `demo-data-state.json` in the same folder. Finished steps are
skipped, so a stopped run is continued by starting it again. A business day that stopped half-way continues with its open
part (invoices, receipts, old gold, order).

## Sign in

User `nxj.manager`; the script generates the password and stores it as `DemoManagerPassword` in the credential store. The `admin` user
is not given access to the demo company: nobody may assign a role to themselves.

## Contents

| Stage | Data |
|---|---|
| `masters` | Company, branches, departments, roles, users, settings, chart of accounts, mappings, financial year, GST, bank and cash, inventory masters, board rate, customers, suppliers, karigars |
| `ledger` | Opening stock and balances, monthly expenses and depreciation |
| `purchases` | Supplier bills, payments, karigar job work |
| `sales` | Invoices, receipts, returns, old gold and orders since the start of the financial year |
| `finish` | Stock transfers and adjustment, an attachment, journals waiting for approval |

## Sales history

Sales documents always carry today's date. For past days the script builds the Sales service into `%TEMP%\nexora-demo-data` and starts
it on ports 7243 / 7244 with the Development-only setting `Sales:Testing:ClockOffsetDays`, one business day at a time, and stops it
again. The regular Sales service keeps running; it may also handle answers for these documents, which is why returns are only created
inside the 30-day return window.

Author: admin@nexroa.com · Copyright © 2026 NEXORA
