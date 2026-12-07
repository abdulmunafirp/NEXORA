<#
.SYNOPSIS
    Runs the NEXORA runtime (live-stack) test suites against the native local environment.

.DESCRIPTION
    Prerequisites (see docs/implementation/Local_Development_Setup.md):
      - setup-postgres.ps1 and configure-secrets.ps1 have been run once
      - start-rabbitmq.ps1 and start-redis.ps1 are running
      - the solution is built (dotnet build Api\Nexora.slnx)
      - setup-jwt-keys.ps1 has been run once (configure-secrets.ps1 needs the key manifest)
      - ports 7101/7102, 7111, 7121/7122, 7131, 7141/7142, 7151/7152, 7161/7162, 7171, 7181, 7191/7192, 7201/7202 and 17000 are free (the runner starts its own services and gateway)

    The runner starts the Identity, Sample, Audit, User Administration, Configuration, Accounting Configuration, Accounting Engine, Workflow, Reporting, Notification and Document services (Development, scheduled retries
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
    (AC-01.., Phase 2A Accounting Configuration service, ports 7151/7152), Journals (JR-01.., Accounting Engine, ports 7161/7162), Workflow (WF-01.., Workflow service, port 7171), Posting (PE-01.., Accounting Engine), Ledger (GL-01.., general ledger and trial balance), AccountsNextStep (AN-11.., next_step.md 2026-11-24: user names in the accounting screens, a new user's login account, Ind AS template and company accounting standard), Parties (PT-00.., Phase 2B parties, control-account rule, open items), Vouchers (VO-00.., Phase 2B bank accounts and vouchers), Bank (BK-00.., Phase 2B bank reconciliation), Allocations (AL-00.., Phase 2B allocations and advances), OpeningBalances (OB-00.., Phase 2B opening balances), EventMapping (EM-00.., Phase 2B service identity and event mappings), AutoPosting (AP-00.., Phase 2B automatic posting pipeline; AP-09 with -IncludeOutageTests), YearEnd (YE-00.., Phase 2B year-end close and re-open; YE-10 with -IncludeOutageTests), ControlAccounts (PC-00.., VP-01.., next_step.md 2026-11-25: several receivable / payable accounts per party, automatic control account on receipt / payment vouchers), ReportingProjections (RP-00.., Phase 3 Reporting service, company load, ledger feed and events; RP-09 with -IncludeOutageTests), ReportingRebuild (RB-00.., Phase 3 C2 rebuild, reconciliation, freshness, permissions; C2 remediation RB-10..RB-14: Engine-verified merge, Q1 503; RB-06..RB-08 and RB-13 with -IncludeOutageTests), ReportingReferenceSync (RS-00..RS-14, C2 follow-up X13, X13 Plan 2 lock order and Plan 3 organisation re-sync; RS-14 with -IncludeOutageTests: reference-data sync requests under concurrency, outdated events, dead-letter replay; RS-02 restarts Reporting with the Development-only Reporting:Testing:SyncPauseSeconds, RS-07 starts a Production instance on 7189 / 7190), ReportingReferenceReconcile (RR-00..RR-07, X13 Plan 1: reference-data reconciliation with automatic re-reads; RR-05 with -IncludeOutageTests stops Accounting Configuration), FinancialReports (FR-xx, Phase 3 C3 G1 scope: Trial Balance, ledgers, layout APIs; Reporting:InteractiveMaxRows 60 in tests), Notifications (NT-00.., Phase 3 C7 Notification service: approval and posting-exception notifications, inbox, templates, email log; emails go to the run's Pickup folder; NT-15..NT-17 with -IncludeOutageTests), PasswordReset (PR-00.., Phase 3 C8 self-service password reset; requests go to Identity directly, PR-07 also through the gateway limit; PR-10 / PR-11 with -IncludeOutageTests), Documents (DM-00.., Phase 3 C9 attachments on journals and vouchers; files go to the run's storage folder, Development scanner; DM-11 / DM-12 with -IncludeOutageTests), Dashboard (DB-00.., Phase 3 C11 management dashboard: every widget against the report it summarises, permissions, branch scope, date ranges; DB-08 with -IncludeOutageTests), Phase2BExit (P2B-EX-00..P2B-EX-10, one test per Phase 2B exit criterion), Phase2AExit (P2A-EX-01..P2A-EX-10, one test per Phase 2A exit criterion) and Phase1Exit (EX-01..EX-10, one test per
    Phase 1 exit criterion, self-contained; runs last).
    These are runtime/integration tests, not unit tests.

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File tests\runtime\Invoke-RuntimeTests.ps1 -IncludeOutageTests

    Author: admin@nexroa.com
    Copyright: (c) 2026 NEXORA
#>
param(
    [ValidateSet('All', 'Regression', 'DeadLetterReplay', 'ForwardedHeaders', 'Audit', 'Organization', 'Users', 'Identity', 'Authorization', 'DataScopes', 'Configuration', 'DataTable', 'UiRefinements', 'DataModel', 'AccountingConfig', 'Journals', 'Workflow', 'Posting', 'Ledger', 'AccountsNextStep', 'Parties', 'Vouchers', 'Bank', 'Allocations', 'OpeningBalances', 'EventMapping', 'AutoPosting', 'YearEnd', 'ControlAccounts', 'ReportingProjections', 'ReportingRebuild', 'ReportingReferenceSync', 'ReportingReferenceReconcile', 'FinancialReports', 'Registers', 'Notifications', 'Setup', 'PasswordReset', 'Documents', 'Dashboard', 'Phase2BExit', 'Phase2AExit', 'Phase1Exit')] [string] $Suite = 'All',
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
$sample = $null; $gateway = $null; $auditService = $null; $userAdmin = $null; $identity = $null; $configService = $null; $acctCfgService = $null; $engineService = $null; $workflowService = $null; $reportingService = $null; $notificationService = $null; $documentService = $null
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
# C7: emails go to the run's Pickup folder; short email poll, retries and contacts poll so NT-15 / NT-01 finish quickly.
$notificationSettings = Get-NotificationTestSettings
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
if ($Suite -in 'All', 'Phase2BExit') { . (Join-Path $PSScriptRoot 'Phase2BExit.Tests.ps1') }
    if ($Suite -in 'All', 'Phase2AExit') { . (Join-Path $PSScriptRoot 'Phase2AExit.Tests.ps1') }
    if ($Suite -in 'All', 'Phase1Exit') { . (Join-Path $PSScriptRoot 'Phase1Exit.Tests.ps1') }
}
finally {
    Set-ConsumerFailure $false
    Stop-TestService $gateway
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
