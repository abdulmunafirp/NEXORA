<#
.SYNOPSIS
    Runs the NEXORA runtime (live-stack) test suites against the native local environment.

.DESCRIPTION
    Prerequisites (see docs/implementation/Local_Development_Setup.md):
      - setup-postgres.ps1 and configure-secrets.ps1 have been run once
      - start-rabbitmq.ps1 and start-redis.ps1 are running
      - the solution is built (dotnet build Api\Nexora.slnx)
      - setup-jwt-keys.ps1 has been run once (configure-secrets.ps1 needs the key manifest)
      - ports 7101/7102, 7111, 7121/7122, 7131, 7141/7142, 7151/7152, 7161/7162, 7171, 7181, 7191/7192, 7201/7202, 7211/7212, 7221/7222, 7231/7232, 7241/7242 and 17000 are free (the runner starts its own services and gateway)

    The runner starts the Identity, Sample, Audit, User Administration, Configuration, Accounting Configuration, Accounting Engine, Workflow, Reporting, Notification, Document and Party services (Development, scheduled retries
    shortened to 1 s so dead-lettering completes within seconds) and the gateway, signs in as the bootstrap
    administrator through the Identity Service (the first run performs the forced password change, see
    Connect-TestAdmin), runs the suites, prints a summary and stops the processes it started.
    Exit code = number of failed tests.

    Suites: Regression (P1-P6, R2, R3, R5, F8, F9, F11; R1 + R4 with -IncludeOutageTests),
    DeadLetterReplay (F7), ForwardedHeaders (F14), Audit (AU-01..AU-14, port 7131), Organization
    (OR-01..OR-12, User Administration ports 7121/7122), Users (US-01..US-10), Authorization (AZ-01..), DataScopes (DS-01..),
    Configuration (CF-01.., ports 7141/7142), Identity (ID-01..ID-24, port 7111), DataTable (DT-01..DT-07: server-side
    sort/search/filter and the audited, permission-checked export endpoints), UiRefinements (UR-01..UR-06: row version,
    display preferences, profile pictures, audit user directory and its resync), DataModel (DM-01..DM-05: boolean active,
    system_defined, codes stored as typed, reusable addresses, duplicate keys under concurrency -> 409), AccountingConfig
    (AC-01.., Phase 2A Accounting Configuration service, ports 7151/7152), Journals (JR-01.., Accounting Engine, ports 7161/7162), Workflow (WF-01.., Workflow service, port 7171), Posting (PE-01.., Accounting Engine; PE-12 the duplicate post / reverse forced into the race window), Ledger (GL-01.., general ledger and trial balance), AccountsNextStep (AN-11.., next_step.md 2026-11-24: user names in the accounting screens, a new user's login account, Ind AS template and company accounting standard), Parties (PT-00.., Phase 2B parties, control-account rule, open items), Vouchers (VO-00.., Phase 2B bank accounts and vouchers), Bank (BK-00.., Phase 2B bank reconciliation), Allocations (AL-00.., Phase 2B allocations and advances), OpeningBalances (OB-00.., Phase 2B opening balances), EventMapping (EM-00.., Phase 2B service identity and event mappings), AutoPosting (AP-00.., Phase 2B automatic posting pipeline; AP-09 with -IncludeOutageTests), YearEnd (YE-00.., Phase 2B year-end close and re-open; YE-10 with -IncludeOutageTests), ControlAccounts (PC-00.., VP-01.., next_step.md 2026-11-25: several receivable / payable accounts per party, automatic control account on receipt / payment vouchers), ReportingProjections (RP-00.., Phase 3 Reporting service, company load, ledger feed and events; RP-09 with -IncludeOutageTests), ReportingRebuild (RB-00.., Phase 3 C2 rebuild, reconciliation, freshness, permissions; C2 remediation RB-10..RB-14: Engine-verified merge, Q1 503; RB-06..RB-08 and RB-13 with -IncludeOutageTests), ReportingReferenceSync (RS-00..RS-14, C2 follow-up X13, X13 Plan 2 lock order and Plan 3 organisation re-sync; RS-14 with -IncludeOutageTests: reference-data sync requests under concurrency, outdated events, dead-letter replay; RS-02 restarts Reporting with the Development-only Reporting:Testing:SyncPauseSeconds, RS-07 starts a Production instance on 7189 / 7190), ReportingReferenceReconcile (RR-00..RR-07, X13 Plan 1: reference-data reconciliation with automatic re-reads; RR-05 with -IncludeOutageTests stops Accounting Configuration), FinancialReports (FR-xx, Phase 3 C3 G1 scope: Trial Balance, ledgers, layout APIs; Reporting:InteractiveMaxRows 60 in tests), Notifications (NT-00.., Phase 3 C7 Notification service: approval and posting-exception notifications, inbox, templates, email log; emails go to the run's Pickup folder; NT-15..NT-17 with -IncludeOutageTests), PasswordReset (PR-00.., Phase 3 C8 self-service password reset; requests go to Identity directly, PR-07 also through the gateway limit; PR-10 / PR-11 with -IncludeOutageTests), Documents (DM-00.., Phase 3 C9 attachments on journals and vouchers; files go to the run's storage folder, Development scanner; DM-11 / DM-12 with -IncludeOutageTests), PartyMaster (PM-00..PM-16, Phase 4 C1 Party service: customers, suppliers / karigars, GST rules, walk-in, KYC, masking, branch restriction, PartyLookup, migration of a Phase 2B company and the Engine switch, projection; PM-04b, PM-06b, PM-16 with -IncludeOutageTests), TaxConfiguration (TX-00..TX-12, Phase 4 C2 GST configuration: registrations, template, dated rates, place of supply, composition, rounding, the client invoice, permissions and masking; TX-12 with -IncludeOutageTests), InventoryMasters (IM-00..IM-10, Phase 4 C3 Inventory service: template, metals and purities, categories with tax validation and Accounting Configuration usage, designs, warehouses and locations, permissions, CategoryLookup; IM-03b and IM-08 with -IncludeOutageTests), BoardRates (BR-00..BR-10, Phase 4 C3 board rates: entry, derivation, overrides, in-force time, append-only, approval, RateService and locks, permissions, cache, time zone; BR-09b with -IncludeOutageTests), Stock (ST-00..ST-16, Phase 4 C4 stock management: receipts, tagging, HUID, ledger, reservations, transfers, adjustments and melting with approval and accounting events, counts, cost visibility, permissions, labels; ST-14..ST-16 with -IncludeOutageTests), PurchaseBills (PB-00..PB-14, Phase 4 C5 supplier bills, Purchasing service port 7231/7232: drafts, tax, board-rate help, attachments, approval, gapless numbers, the accounting event and the stock receipt, permissions; PB-11..PB-14 with -IncludeOutageTests), SupplierPayments (SP-00..SP-11, Phase 4 C6a supplier payments: drafts, open items and bank accounts through the Accounting Engine, early discount, settlement by document ref, advances, over-allocation, cash limit, approval, permissions and the payables gRPC; SP-10 / SP-11 with -IncludeOutageTests), PurchaseReturns (PR-00..PR-10, Phase 4 C6b purchase returns / debit notes: drafts against posted bills, metal and tagged jewellery returns issued by Inventory, value-only returns, the debit note settling the bill UpToOpen, approval, permissions and the StockService fields; PR-10 with -IncludeOutageTests), JobWork (JW-00..JW-12, Phase 4 C7a karigar job work: job orders, metal issue and return through karigar locations in Inventory, job-work receipts with wastage allowance and owed metal at the board rate, the karigar metal ledger, Retry stock, permissions and scope; JW-11 / JW-12 with -IncludeOutageTests), MetalSettlement (MS-00..MS-07, Phase 4 C7b fine-gold settlement after the JobWork story, which it runs first: owed metal paid with metal from stock through Workflow approval, payable relieved at the owed value, Inventory cost and the gain / loss journal, refusal and Retry stock, permissions and scope; MS-07 with -IncludeOutageTests), SalesOrders (SO-00..SO-07, Phase 4 C8a Sales service, ports 7241/7242: the price engine and SI-CALC-01, custom and repair orders with category defaults and the pricing override, confirmation with Inventory rate locks and gapless SO numbers, design photos through the Document service, permissions and scope; SO-07 with -IncludeOutageTests), SalesInvoices (SI-00..SI-14, Phase 4 C9a counter invoices of tagged pieces: drafts holding pieces with expiry, the board rate, override and discount with Workflow approval, tenders, gapless SI numbers per branch, the revenue journal, Inventory's Sale issue and COGS, immutability, print data, permissions, masking and idempotency; SI-10..SI-14 Phase 4 C9b order invoices with locked rates, Stock Reservation take-over and repair service lines, advance adjustment and credit; SI-09 and SI-14 with -IncludeOutageTests), CustomerReceipts (CR-00..CR-11, Phase 4 C10a customer receipts and refunds: allocation to open invoices with settlement discount and on-account rest, gapless CR / RF numbers through Workflow, the re-check and the Engine's allocation.exceeds_open, refunds of order advances, the credit limit, KYC and cash-limit controls, immutability, permissions, masking and idempotency; CR-11 with -IncludeOutageTests), SalesReturns (SR-00..SR-19, Phase 4 C10b sales returns / GST credit notes: returns of posted invoice pieces at the invoice's stored figures with tax by share and the last return taking the remainder, refunds up to what was paid and credit left as a CreditNote item, gapless CN numbers through Workflow, Inventory's SaleReturn document and the cost-of-sales reversal, the credit note adjusted on a new invoice and refunded, a returned piece sold again, the stock refusal and Retry stock, immutability, permissions, masking and idempotency; SR-11..SR-13 service lines and order pieces, the window closed at Post and at the approval answer, gapless CN numbers under concurrency; SR-14..SR-19 figures changed, one invoice at once, cumulative cash, IGST / cess / round-off, the posting-day date and window by the Development-only Sales:Testing:ClockOffsetDays, a Workflow answer redelivered; SR-10 with -IncludeOutageTests), OldGold (OG-00..OG-11, Phase 4 C14a old-gold receipts: OG-1 MetalCredit exact, PayOut by cash / bank and walk-in, validation, KYC and the cash payout limit, Workflow sales.old-gold, immutability and gapless OG numbers, the old-gold lot issued to a karigar, branch scope, the cash payout limit across branches, average cost against the price paid with stock = GL; OG-07 with -IncludeOutageTests), Phase4Recon (RC-00..RC-05, Phase 4 C11a operational accounting events: the seeded mapping set JEWELLERY-RETAIL-IND-AS - preview, atomic and idempotent apply, conflicts, the client invoice simulated on the set and the document chain on a company mapped only by the set; RC-00b, RC-05b..RC-16 Phase 4 C11b operational reconciliation in Reporting: D / S / M / O / K checks and J information, repair to Matched, permissions and scope, scheduled runs; RC-14 with -IncludeOutageTests), OperationalReports (OR-00..OR-10, Phase 4 C12a operational reports in Reporting: document and order projections loaded lazily from the ReportingFeed RPCs and kept by the snapshot events, sales / purchase registers, GST summary, order book, permissions and scope, reconciliation and the operational rebuild; OR-01 / OR-09 restart Reporting with the Development-only Reporting:Testing:OperationalLoadPauseSeconds; OR-10 with -IncludeOutageTests stops Sales; C12b OR-00b, OR-08b, OR-09b, OR-11..OR-17: stock ledger and summary, karigar metal balances, board-rate history, the Inventory reference, the dashboard Operations tiles and the stock / karigar / rate reconciliation; OR-10b with -IncludeOutageTests stops Inventory; C13 OR-18 reconciliation failure handling; OR-19 main category / subcategory filters and totals), Phase4Exit (P4-EX-00..P4-EX-11, one test per Phase 4 exit criterion, self-contained; Phase 4 C13), Dashboard (DB-00.., Phase 3 C11 management dashboard: every widget against the report it summarises, permissions, branch scope, date ranges; DB-08 with -IncludeOutageTests), Phase2BExit (P2B-EX-00..P2B-EX-10, one test per Phase 2B exit criterion), Phase2AExit (P2A-EX-01..P2A-EX-10, one test per Phase 2A exit criterion) and Phase1Exit (EX-01..EX-10, one test per
    Phase 1 exit criterion, self-contained; runs last).
    These are runtime/integration tests, not unit tests.

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File tests\runtime\Invoke-RuntimeTests.ps1 -IncludeOutageTests

    Author: admin@nexroa.com
    Copyright: (c) 2026 NEXORA
#>
param(
    [ValidateSet('All', 'Regression', 'DeadLetterReplay', 'ForwardedHeaders', 'Audit', 'Organization', 'Users', 'Identity', 'Authorization', 'DataScopes', 'Configuration', 'DataTable', 'UiRefinements', 'DataModel', 'AccountingConfig', 'Journals', 'Workflow', 'Posting', 'Ledger', 'AccountsNextStep', 'Parties', 'Vouchers', 'Bank', 'Allocations', 'OpeningBalances', 'EventMapping', 'AutoPosting', 'YearEnd', 'ControlAccounts', 'ReportingProjections', 'ReportingRebuild', 'ReportingReferenceSync', 'ReportingReferenceReconcile', 'FinancialReports', 'Registers', 'Notifications', 'Setup', 'PasswordReset', 'Documents', 'Dashboard', 'PartyMaster', 'TaxConfiguration', 'InventoryMasters', 'BoardRates', 'Stock', 'PurchaseBills', 'SupplierPayments', 'PurchaseReturns', 'JobWork', 'MetalSettlement', 'SalesOrders', 'SalesInvoices', 'CustomerReceipts', 'SalesReturns', 'OldGold', 'Phase4Recon', 'OperationalReports', 'Phase4Exit', 'Phase2BExit', 'Phase2AExit', 'Phase1Exit')] [string] $Suite = 'All',
    [switch] $IncludeOutageTests
)

. (Join-Path $PSScriptRoot 'RuntimeTestKit.ps1')

if (-not (Test-Path $TestRunDir)) { New-Item -ItemType Directory -Path $TestRunDir | Out-Null }
Write-Host "NEXORA runtime tests  (logs: $TestRunDir)" -ForegroundColor Cyan

foreach ($port in $NexoraRabbitAmqpPort, $NexoraRedisPort, $NexoraPostgresPort) {
    if (-not (Test-NexoraPortInUse $port)) { throw "Port $port is not listening. Start the local services first (tools\local-dev)." }
}

$prev = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
dotnet build (Join-Path $PSScriptRoot 'GrpcProbe') -nologo -v q 2>&1 | Out-Null
dotnet build (Join-Path $PSScriptRoot 'TokenForge') -nologo -v q 2>&1 | Out-Null
$ErrorActionPreference = $prev
Set-ConsumerFailure $false   # never start with a broken consumer from an aborted run

$testRetries = @{
    ASPNETCORE_ENVIRONMENT                     = 'Development'
    Messaging__ScheduledRetryDelaysSeconds__0  = '1'
    Messaging__ScheduledRetryDelaysSeconds__1  = '1'
    Messaging__ScheduledRetryDelaysSeconds__2  = '1'
    Messaging__ScheduledRetryDelaysSeconds__3  = '1'
}
$sample = $null; $gateway = $null; $auditService = $null; $userAdmin = $null; $identity = $null; $configService = $null; $acctCfgService = $null; $engineService = $null; $workflowService = $null; $reportingService = $null; $notificationService = $null; $documentService = $null; $partyService = $null; $inventoryService = $null; $purchasingService = $null; $salesService = $null
# Reporting (Phase 3): short sync interval and load retry so the RP outage test completes quickly.
$reportingSettings = $testRetries.Clone()
$reportingSettings['Reporting__SyncIntervalSeconds'] = '2'
$reportingSettings['Reporting__LoadRetrySeconds'] = '5'
# C2: manual rebuilds wait 20 s before the swap (Development-only seam, RB-02 and RB-10..RB-13 post, tamper or stop the
# Engine in that window; 8 s before the C2 remediation); short grace and probe; no scheduled reconciliation during a run
# (it would compete with the manual runs the tests request).
$reportingSettings['Reporting__Testing__RebuildPauseSeconds'] = '20'
$reportingSettings['Reporting__ReconciliationGraceSeconds'] = '3'
$reportingSettings['Reporting__FreshnessProbeSeconds'] = '2'
$reportingSettings['Reporting__RunPollSeconds'] = '1'
$reportingSettings['Reporting__ReconciliationIntervalMinutes'] = '600'
# C3: the on-screen row cap is lowered so FR-21 reaches it with a small posting (production default 5 000).
$reportingSettings['Reporting__InteractiveMaxRows'] = '60'
# C11b (OperationalAccountingEvents.md 3.4, runtime harness column): scheduled operational runs off (RC-13 restarts Reporting
# with IntervalMinutes 60), events older than 30 seconds count, 3 seconds between the two passes.
$reportingSettings['Reporting__OperationalReconciliation__IntervalMinutes'] = '0'
$reportingSettings['Reporting__OperationalReconciliation__PendingAgeSeconds'] = '30'
$reportingSettings['Reporting__OperationalReconciliation__GraceSeconds'] = '3'
# C12a (OperationalReports.md 1.3): a failed operational load is retried after 5 seconds (production 30).
$reportingSettings['Reporting__Operational__LoadRetrySeconds'] = '5'
# C7: emails go to the run's Pickup folder; short email poll, retries and contacts poll so NT-15 / NT-01 finish quickly.
$notificationSettings = Get-NotificationTestSettings
# Phase 4 C2 (FU-2, G3-C1 R-C2): the automatic party migration at start-up is off in the harness (0 = off), so it cannot pick
# up companies a test has just put back into Engine mode; the suites run migrations through the run endpoint (PM-12 / PM-13).
# Outside the harness the default (15 s) is unchanged.
$partySettings = $testRetries.Clone()
$partySettings['Party__MigrationStartupDelaySeconds'] = '0'
try {
    # Identity first: its queues must exist before User Administration announces users (UserCreatedV1).
    $identity = Start-TestService 'identity' (Join-Path $NexoraApiRoot 'src\Services\Identity\Nexora.Identity.Api') 7111 $testRetries
    $sample = Start-TestService 'sample' (Join-Path $NexoraApiRoot 'src\Services\Sample\Nexora.Sample.Api') 7101 $testRetries
    $auditService = Start-TestService 'audit' (Join-Path $NexoraApiRoot 'src\Services\Audit\Nexora.Audit.Api') 7131 $testRetries
    $userAdmin = Start-TestService 'useradmin' (Join-Path $NexoraApiRoot 'src\Services\UserAdmin\Nexora.UserAdmin.Api') 7121 $testRetries
    $configService = Start-TestService 'config' (Join-Path $NexoraApiRoot 'src\Services\Configuration\Nexora.Configuration.Api') 7141 $testRetries
    $acctCfgService = Start-TestService 'acctcfg' (Join-Path $NexoraApiRoot 'src\Services\AccountingConfig\Nexora.AccountingConfig.Api') 7151 $testRetries
    $engineService = Start-TestService 'engine' (Join-Path $NexoraApiRoot 'src\Services\AccountingEngine\Nexora.AccountingEngine.Api') 7161 $testRetries
    $workflowService = Start-TestService 'workflow' (Join-Path $NexoraApiRoot 'src\Services\Workflow\Nexora.Workflow.Api') 7171 $testRetries
    $reportingService = Start-TestService 'reporting' (Join-Path $NexoraApiRoot 'src\Services\Reporting\Nexora.Reporting.Api') 7181 $reportingSettings
    $notificationService = Start-TestService 'notification' $NotificationProject 7191 $notificationSettings
    $documentService = Start-TestService 'document' $DocumentProject 7201 (Get-DocumentTestSettings)
    $partyService = Start-TestService 'party' $PartyProject 7211 $partySettings
    # Inventory runs with the production tax-catalogue cache (30 s): TaxCodeChangedV1 / HsnCodeChangedV1 drop the entry, so a
    # category saved right after an HSN / tax-code change sees it (Phase4_C4_Task_Plan.md W18; the C3 zero-cache override
    # D-C3-4 is removed).
    $inventorySettings = $testRetries.Clone()
    # C4: the reservation expiry job runs every 5 s (the minimum) so ST-05 sees a 1-minute reservation expire quickly
    # (production default 60 s).
    $inventorySettings['Inventory__Stock__ReservationExpiryIntervalSeconds'] = '5'
    $inventoryService = Start-TestService 'inventory' $InventoryProject 7221 $inventorySettings
    # C5: Purchasing (supplier bills) with the harness retries.
    $purchasingService = Start-TestService 'purchasing' $PurchasingProject 7231 $testRetries
    # C8a: Sales (price engine, sales orders) with the harness retries.
    $salesService = Start-TestService 'sales' $SalesProject 7241 $testRetries
    $gateway = Start-TestService 'gateway' (Join-Path $NexoraApiRoot 'src\Gateway\Nexora.Gateway') $NexoraGatewayPort @{ ASPNETCORE_ENVIRONMENT = 'Development' }
    Wait-Until { (Invoke-Api GET "$SampleUrl/health/ready" -NoAuth).Code -eq 200 } 60 'Sample service readiness'
    Wait-Until { (Invoke-Api GET "$AuditUrl/health/ready" -NoAuth).Code -eq 200 } 60 'Audit service readiness'
    Wait-Until { (Invoke-Api GET "$UserAdminUrl/health/ready" -NoAuth).Code -eq 200 } 60 'User Administration readiness'
    Wait-Until { (Invoke-Api GET "$IdentityUrl/health/ready" -NoAuth).Code -eq 200 } 60 'Identity readiness'
    Wait-Until { (Invoke-Api GET "$ConfigUrl/health/ready" -NoAuth).Code -eq 200 } 60 'Configuration readiness'
    Wait-Until { (Invoke-Api GET "$AcctCfgUrl/health/ready" -NoAuth).Code -eq 200 } 60 'Accounting Configuration readiness'
    Wait-Until { (Invoke-Api GET "$EngineUrl/health/ready" -NoAuth).Code -eq 200 } 60 'Accounting Engine readiness'
    Wait-Until { (Invoke-Api GET "$WorkflowUrl/health/ready" -NoAuth).Code -eq 200 } 60 'Workflow readiness'
    Wait-Until { (Invoke-Api GET "$ReportingUrl/health/ready" -NoAuth).Code -eq 200 } 60 'Reporting readiness'
    Wait-Until { (Invoke-Api GET "$NotificationUrl/health/ready" -NoAuth).Code -eq 200 } 60 'Notification readiness'
    Wait-Until { (Invoke-Api GET "$DocumentUrl/health/ready" -NoAuth).Code -eq 200 } 60 'Document readiness'
    Wait-Until { (Invoke-Api GET "$PartyUrl/health/ready" -NoAuth).Code -eq 200 } 60 'Party readiness'
    Wait-Until { (Invoke-Api GET "$InventoryUrl/health/ready" -NoAuth).Code -eq 200 } 60 'Inventory readiness'
    Wait-Until { (Invoke-Api GET "$PurchasingUrl/health/ready" -NoAuth).Code -eq 200 } 60 'Purchasing readiness'
    Wait-Until { (Invoke-Api GET "$SalesUrl/health/ready" -NoAuth).Code -eq 200 } 60 'Sales readiness'
    Connect-TestAdmin

    if ($Suite -in 'All', 'Regression') { . (Join-Path $PSScriptRoot 'Regression.Tests.ps1') }
    if ($Suite -in 'All', 'DeadLetterReplay') { . (Join-Path $PSScriptRoot 'DeadLetterReplay.Tests.ps1') }
    if ($Suite -in 'All', 'ForwardedHeaders') { . (Join-Path $PSScriptRoot 'ForwardedHeaders.Tests.ps1') }
    if ($Suite -in 'All', 'Audit') { . (Join-Path $PSScriptRoot 'Audit.Tests.ps1') }
    if ($Suite -in 'All', 'Organization') { . (Join-Path $PSScriptRoot 'Organization.Tests.ps1') }
    if ($Suite -in 'All', 'Users') { . (Join-Path $PSScriptRoot 'Users.Tests.ps1') }
    if ($Suite -in 'All', 'Authorization') { . (Join-Path $PSScriptRoot 'Authorization.Tests.ps1') }
    if ($Suite -in 'All', 'DataScopes') { . (Join-Path $PSScriptRoot 'DataScopes.Tests.ps1') }
    if ($Suite -in 'All', 'Configuration') { . (Join-Path $PSScriptRoot 'Configuration.Tests.ps1') }
    if ($Suite -in 'All', 'Identity') { . (Join-Path $PSScriptRoot 'Identity.Tests.ps1') }
    if ($Suite -in 'All', 'DataTable') { . (Join-Path $PSScriptRoot 'DataTable.Tests.ps1') }
    if ($Suite -in 'All', 'UiRefinements') { . (Join-Path $PSScriptRoot 'UiRefinements.Tests.ps1') }
    if ($Suite -in 'All', 'DataModel') { . (Join-Path $PSScriptRoot 'DataModel.Tests.ps1') }
    if ($Suite -in 'All', 'AccountingConfig') { . (Join-Path $PSScriptRoot 'AccountingConfig.Tests.ps1') }
    if ($Suite -in 'All', 'Journals') { . (Join-Path $PSScriptRoot 'Journals.Tests.ps1') }
    if ($Suite -in 'All', 'Workflow') { . (Join-Path $PSScriptRoot 'Workflow.Tests.ps1') }
    if ($Suite -in 'All', 'Posting') { . (Join-Path $PSScriptRoot 'Posting.Tests.ps1') }
    if ($Suite -in 'All', 'Ledger') { . (Join-Path $PSScriptRoot 'Ledger.Tests.ps1') }
    if ($Suite -in 'All', 'AccountsNextStep') { . (Join-Path $PSScriptRoot 'AccountsNextStep.Tests.ps1') }
    if ($Suite -in 'All', 'Parties') { . (Join-Path $PSScriptRoot 'Parties.Tests.ps1') }
    if ($Suite -in 'All', 'Vouchers') { . (Join-Path $PSScriptRoot 'Vouchers.Tests.ps1') }
if ($Suite -in 'All', 'Bank') { . (Join-Path $PSScriptRoot 'Bank.Tests.ps1') }
if ($Suite -in 'All', 'Allocations') { . (Join-Path $PSScriptRoot 'Allocations.Tests.ps1') }
if ($Suite -in 'All', 'OpeningBalances') { . (Join-Path $PSScriptRoot 'OpeningBalances.Tests.ps1') }
if ($Suite -in 'All', 'EventMapping') { . (Join-Path $PSScriptRoot 'EventMapping.Tests.ps1') }
if ($Suite -in 'All', 'AutoPosting') { . (Join-Path $PSScriptRoot 'AutoPosting.Tests.ps1') }
if ($Suite -in 'All', 'YearEnd') { . (Join-Path $PSScriptRoot 'YearEnd.Tests.ps1') }
if ($Suite -in 'All', 'ControlAccounts') { . (Join-Path $PSScriptRoot 'ControlAccounts.Tests.ps1') }
if ($Suite -in 'All', 'ReportingProjections') { . (Join-Path $PSScriptRoot 'ReportingProjections.Tests.ps1') }
if ($Suite -in 'All', 'ReportingRebuild') { . (Join-Path $PSScriptRoot 'ReportingRebuild.Tests.ps1') }
if ($Suite -in 'All', 'ReportingReferenceSync') { . (Join-Path $PSScriptRoot 'ReportingReferenceSync.Tests.ps1') }
if ($Suite -in 'All', 'ReportingReferenceReconcile') { . (Join-Path $PSScriptRoot 'ReportingReferenceReconcile.Tests.ps1') }
if ($Suite -in 'All', 'FinancialReports') { . (Join-Path $PSScriptRoot 'FinancialReports.Tests.ps1') }
if ($Suite -in 'All', 'Registers') { . (Join-Path $PSScriptRoot 'Registers.Tests.ps1') }
if ($Suite -in 'All', 'Notifications') { . (Join-Path $PSScriptRoot 'Notifications.Tests.ps1') }
if ($Suite -in 'All', 'Setup') { . (Join-Path $PSScriptRoot 'Setup.Tests.ps1') }
if ($Suite -in 'All', 'PasswordReset') { . (Join-Path $PSScriptRoot 'PasswordReset.Tests.ps1') }
if ($Suite -in 'All', 'Documents') { . (Join-Path $PSScriptRoot 'Documents.Tests.ps1') }
if ($Suite -in 'All', 'Dashboard') { . (Join-Path $PSScriptRoot 'Dashboard.Tests.ps1') }
if ($Suite -in 'All', 'PartyMaster') { . (Join-Path $PSScriptRoot 'PartyMaster.Tests.ps1') }
if ($Suite -in 'All', 'TaxConfiguration') { . (Join-Path $PSScriptRoot 'TaxConfiguration.Tests.ps1') }
if ($Suite -in 'All', 'InventoryMasters') { . (Join-Path $PSScriptRoot 'InventoryMasters.Tests.ps1') }
if ($Suite -in 'All', 'BoardRates') { . (Join-Path $PSScriptRoot 'BoardRates.Tests.ps1') }
if ($Suite -in 'All', 'Stock') { . (Join-Path $PSScriptRoot 'Stock.Tests.ps1') }
if ($Suite -in 'All', 'PurchaseBills') { . (Join-Path $PSScriptRoot 'PurchaseBills.Tests.ps1') }
if ($Suite -in 'All', 'SupplierPayments') { . (Join-Path $PSScriptRoot 'SupplierPayments.Tests.ps1') }
if ($Suite -in 'All', 'PurchaseReturns') { . (Join-Path $PSScriptRoot 'PurchaseReturns.Tests.ps1') }
if ($Suite -in 'All', 'JobWork', 'MetalSettlement') { . (Join-Path $PSScriptRoot 'JobWork.Tests.ps1') }
if ($Suite -in 'All', 'MetalSettlement') { . (Join-Path $PSScriptRoot 'MetalSettlement.Tests.ps1') }
if ($Suite -in 'All', 'SalesOrders') { . (Join-Path $PSScriptRoot 'SalesOrders.Tests.ps1') }
if ($Suite -in 'All', 'SalesInvoices') { . (Join-Path $PSScriptRoot 'SalesInvoices.Tests.ps1') }
if ($Suite -in 'All', 'CustomerReceipts') { . (Join-Path $PSScriptRoot 'CustomerReceipts.Tests.ps1') }
if ($Suite -in 'All', 'SalesReturns') { . (Join-Path $PSScriptRoot 'SalesReturns.Tests.ps1') }
if ($Suite -in 'All', 'OldGold') { . (Join-Path $PSScriptRoot 'OldGold.Tests.ps1') }
if ($Suite -in 'All', 'Phase4Recon') { . (Join-Path $PSScriptRoot 'Phase4Recon.Tests.ps1') }
if ($Suite -in 'All', 'OperationalReports') { . (Join-Path $PSScriptRoot 'OperationalReports.Tests.ps1') }
if ($Suite -in 'All', 'Phase4Exit') { . (Join-Path $PSScriptRoot 'Phase4Exit.Tests.ps1') }
if ($Suite -in 'All', 'Phase2BExit') { . (Join-Path $PSScriptRoot 'Phase2BExit.Tests.ps1') }
    if ($Suite -in 'All', 'Phase2AExit') { . (Join-Path $PSScriptRoot 'Phase2AExit.Tests.ps1') }
    if ($Suite -in 'All', 'Phase1Exit') { . (Join-Path $PSScriptRoot 'Phase1Exit.Tests.ps1') }
}
finally {
    Set-ConsumerFailure $false
    Stop-TestService $gateway
    Stop-TestService $partyService
    Stop-TestService $salesService
    Stop-TestService $purchasingService
    Stop-TestService $inventoryService
    Stop-TestService $documentService
    Stop-TestService $notificationService
    Stop-TestService $reportingService
    Stop-TestService $workflowService
    Stop-TestService $engineService
    Stop-TestService $acctCfgService
    Stop-TestService $configService
    Stop-TestService $userAdmin
    Stop-TestService $auditService
    Stop-TestService $sample
    Stop-TestService $identity
}

$failed = @($Results | Where-Object { $_.Result -eq 'FAIL' })
Write-Host ''
$Results | Format-Table Id, Result, Seconds, Name -AutoSize | Out-String -Width 200 | Write-Host
$summaryColor = if ($failed.Count -eq 0) { 'Green' } else { 'Red' }
Write-Host ("{0} passed, {1} failed, {2} total" -f ($Results.Count - $failed.Count), $failed.Count, $Results.Count) -ForegroundColor $summaryColor
exit $failed.Count
