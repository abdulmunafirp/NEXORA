<#
.SYNOPSIS
    Reporting rebuild, reconciliation and freshness runtime tests (Phase 3, Sprint 13 C2). Dot-sourced by Invoke-RuntimeTests.ps1.

.DESCRIPTION
    RB-00..RB-05 and RB-09; RB-06..RB-08 with -IncludeOutageTests (C2 plan s3-s6, s9):
      - manual rebuild: 202 with the run id, company Rebuilding, a second request 409, run Completed with matching checksums,
        reporting equal to the Engine, audited;
      - postings made while a rebuild runs (Development-only pause before the swap) are present after the swap, and a
        queued event of such a posting delivered after the swap changes nothing;
      - reconciliation Matched; a tampered projection becomes Drift with balance / open-item differences (names, not ids);
        a rebuild repairs it and the next reconciliation matches; audited;
      - freshness: simulated lag gives pending postings and the stale flag (threshold lowered for the test) and clears;
      - permissions and isolation: viewer cannot run, a branch-limited user is refused (data_scope.denied), another
        company never sees these runs; menu item;
      - outages: Engine down during a rebuild (run Failed, live data unchanged), Reporting down while posting (queued events
        applied after the restart), Engine down during a reconciliation (run Failed, no drift, last check frozen);
      - the rebuild pause is refused outside the Development environment (RB-09);
      - C2 remediation, Engine-verified merge (RB-10..RB-13, RB-13 with -IncludeOutageTests): posting-time boundary
        (live posted_at moved before the old 5-minute window), tampered and fake live rows, an event still queued at the
        swap (Reporting queue unbound for the test, restored in finally), Engine outage during the verification;
      - Q1 (RB-14): rebuild / reconcile before the initial load finished -> 503 dependency_unavailable with the message.
    - RB-15 (C3 follow-up): a manual rebuild is claimed after at most two scheduled reconciliations of a backlog.

    Each run creates its own company (USD) with branch B1, the standard chart (1112 Bank, 1121 Trade receivables,
    3100 Share capital, 4100 Sales), FY2026 and a customer; and a second company for the isolation check.
    Test users sign in with a PasswordHasher V3 hash written by SQL; passwords stay in variables and are never printed.

    Author: admin@nexroa.com
    Copyright: (c) 2026 NEXORA
#>

$rbTag = [guid]::NewGuid().ToString('N').Substring(0, 6)
$rb = @{}
$rbDb = 'nexora_reporting'
$rbEngineDb = 'nexora_acct_engine'
$rbApi = "$GatewayUrl/api/v1/reports/projections"
$rbLedgerExchange = 'Nexora.Contracts.IntegrationEvents.Accounting.LedgerEntriesPostedV1'
$rbLedgerQueue = "nexora-reporting.$rbLedgerExchange"
$rbClerkPermissions = @('accounts.journal.view', 'accounts.journal.create', 'accounts.journal.edit', 'accounts.journal.submit', 'accounts.journal.post',
    'accounts.coa.view', 'accounts.party.view', 'accounts.party.create', 'accounts.allocation.manage', 'reports.projection.view', 'reports.projection.rebuild')

function Get-RbScalar([string] $Sql) { Get-SqlScalar $Sql $rbDb }
function Get-RbEngineScalar([string] $Sql) { Get-SqlScalar $Sql $rbEngineDb }

function New-RbUser([string] $Company, [string] $Name, [string[]] $Permissions) {
    $username = "rt.$rbTag.$Name"
    $r = Invoke-Api POST "$UserAdminUrl/api/v1/users" (@{ username = $username; email = "$username@rt.nexora.local"; firstName = 'RT'; lastName = $Name; organizationIds = @($Company); defaultOrganizationId = $Company } | ConvertTo-Json -Compress)
    Assert-Equal 201 $r.Code "create $username ($($r.Body))"
    $id = $r.Json.data.id
    Wait-Until { (Get-SqlScalar "select identity_status from useradmin.users where id = '$id';" 'nexora_useradmin') -eq 'Provisioned' } 60 "provisioning of $username"
    $role = (Invoke-Api POST "$UserAdminUrl/api/v1/roles" (@{ code = "RT_RB_$($rbTag)_$Name".ToUpper(); name = "RT rebuild $rbTag $Name" } | ConvertTo-Json -Compress)).Json.data
    Assert-Equal 200 (Invoke-Api PUT "$UserAdminUrl/api/v1/roles/$($role.id)/permissions" (@{ permissionKeys = @(Get-RtPartyPermissions $Permissions); rowVersion = $role.rowVersion } | ConvertTo-Json -Compress)).Code "permissions of $Name"
    Assert-Equal 200 (Invoke-Api PUT "$UserAdminUrl/api/v1/users/$id/roles" (@{ organizationId = $Company; roleIds = @($role.id) } | ConvertTo-Json -Compress)).Code "role of $Name"
    $password = New-PolicyPassword
    Invoke-Sql "update identity.user_credentials set password_hash = '$(New-PasswordHashV3 $password)', must_change_password = false where user_id = '$id';" -Database 'nexora_identity' | Out-Null
    $login = Invoke-Login $username $password
    Assert-Equal 200 $login.Code "login of $username"
    [pscustomobject]@{ Id = $id; Username = $username; Token = $login.Json.data.accessToken }
}

function Invoke-RbAs($User, [string] $Method, [string] $Url, $Body = $null) {
    $json = if ($null -eq $Body) { $null } else { $Body | ConvertTo-Json -Compress -Depth 8 }
    Invoke-Api $Method $Url $json @{ Authorization = "Bearer $($User.Token)" } -NoAuth
}

function Assert-RbError($Response, [int] $Status, [string] $Code, [string] $What) {
    Assert-Equal $Status $Response.Code "$What status ($($Response.Body))"
    Assert-True (@($Response.Json.errors | ForEach-Object { $_.code }) -contains $Code) "$What error code $Code ($($Response.Body))"
}

function Get-RbAccount([string] $Code) { Get-SqlScalar "select id from acctcfg.ledger_accounts where organization_id = '$($rb.Company)' and code = '$Code';" 'nexora_acct_config' }

function New-RbLine([string] $Account, [decimal] $Debit, [decimal] $Credit, $Party = $null) {
    $line = [ordered]@{ ledgerAccountId = $Account; debit = $Debit; credit = $Credit; description = 'RT rebuild line' }
    if ($Party) { $line.partyId = $Party }
    $line
}

function Invoke-RbJournal([object[]] $Lines, [string] $Date = '2026-01-10') {
    $d = Invoke-RbAs $rb.Clerk POST "$GatewayUrl/api/v1/accounts/journals" ([ordered]@{ journalDate = $Date; narration = "RT rebuild $rbTag"; lines = $Lines })
    Assert-Equal 201 $d.Code "journal draft ($($d.Body))"
    $id = $d.Json.data.id
    Assert-Equal 200 (Invoke-RbAs $rb.Clerk POST "$GatewayUrl/api/v1/accounts/journals/$id/submit" @{ rowVersion = $d.Json.data.rowVersion }).Code 'submit'
    Wait-Until { (Invoke-RbAs $rb.Clerk GET "$GatewayUrl/api/v1/accounts/journals/$id").Json.data.status -eq 'Approved' } 30 'automatic approval'
    Assert-Equal 200 (Invoke-RbAs $rb.Clerk POST "$GatewayUrl/api/v1/accounts/journals/$id/post").Code 'post'
    $id
}

function Get-RbDigest {
    Get-RbScalar "select count(*)||'|'||coalesce(sum(debit),0)||'|'||coalesce(sum(credit),0)||'|'||coalesce(md5(string_agg(gl_entry_id::text, ',' order by gl_entry_id)),'') from reporting.ledger_lines where organization_id = '$($rb.Company)';"
}
function Get-RbEngineDigest {
    Get-RbEngineScalar "select count(*)||'|'||coalesce(sum(base_debit),0)||'|'||coalesce(sum(base_credit),0)||'|'||coalesce(md5(string_agg(id::text, ',' order by id)),'') from engine.gl_entries where organization_id = '$($rb.Company)';"
}
function Get-RbItemsDigest { Get-RbScalar "select count(*)||'|'||coalesce(md5(string_agg(id::text||':'||version||':'||open_amount, ',' order by id)),'') from reporting.open_items where organization_id = '$($rb.Company)';" }
function Get-RbEngineItemsDigest { Get-RbEngineScalar "select count(*)||'|'||coalesce(md5(string_agg(id::text||':'||change_version||':'||open_amount, ',' order by id)),'') from engine.open_items where organization_id = '$($rb.Company)';" }
function Wait-RbInSync([int] $Seconds = 60) {
    Wait-Until { (Get-RbDigest) -eq (Get-RbEngineDigest) -and (Get-RbItemsDigest) -eq (Get-RbEngineItemsDigest) } $Seconds 'Reporting equal to the Engine'
}
function Get-RbStatus { (Invoke-RbAs $rb.Clerk GET "$rbApi/status").Json.data }
function Wait-RbRun([string] $Table, [string] $RunId, [string[]] $Final, [int] $Seconds = 90) {
    Wait-Until { (Get-RbScalar "select status from reporting.$Table where id = '$RunId';") -in $Final } $Seconds "run $RunId finished"
    Get-RbScalar "select status from reporting.$Table where id = '$RunId';"
}
function Wait-RbLive { Wait-Until { (Get-RbScalar "select status from reporting.reporting_companies where organization_id = '$($rb.Company)';") -eq 'Live' } 120 'company Live' }

# ---- C2 remediation helpers (RB-10..RB-14) ---------------------------------------------------------------------------
# Requests a manual rebuild, holds it in the Development pause before the swap (R-C4-a test seam: the run waits until
# Resume-RbRebuild however long the set-up takes) and returns its id once the copy is done and the pause has begun.
# A run still held by a test that failed is released first, so it cannot block the next rebuild.
function Start-RbPausedRebuild([string] $Reason) {
    if ($script:RbHeldRun) {
        Invoke-RbAs $rb.Clerk POST "$rbApi/rebuild-runs/$($script:RbHeldRun)/test-release" | Out-Null
        Wait-RbRun 'rebuild_runs' $script:RbHeldRun @('Completed', 'Failed') | Out-Null
        $script:RbHeldRun = $null
    }
    $r = Invoke-RbAs $rb.Clerk POST "$rbApi/rebuild" @{ reason = $Reason }
    Assert-Equal 202 $r.Code "rebuild requested ($($r.Body))"
    $run = $r.Json.data.runId
    $h = Invoke-RbAs $rb.Clerk POST "$rbApi/rebuild-runs/$run/test-hold"
    Assert-Equal '200|True' "$($h.Code)|$($h.Json.data.held)" "rebuild held in its test pause ($($h.Body))"
    $script:RbHeldRun = $run
    Wait-Until { ((Get-RbScalar "select (claimed_at is not null and entries_loaded > 0)::text from reporting.rebuild_runs where id = '$run';") -eq 'true') -and (@((Get-ServiceLog 'reporting') -match "Rebuild run ${run}: Development test pause").Count -gt 0) } 30 'copy finished, pause started'
    $run
}
# After an Engine restart, Reporting's first call can still be refused although /health/ready answers 200 (F-C11-2).
# Requests a rebuild and returns its final status; one retry, only when the first run failed because the Engine did not answer.
function Invoke-RbRebuildAfterRestart([string] $Reason) {
    for ($attempt = 1; $attempt -le 2; $attempt++) {
        $r = Invoke-RbAs $rb.Clerk POST "$rbApi/rebuild" @{ reason = $Reason }
        Assert-Equal 202 $r.Code "rebuild requested ($($r.Body))"
        $run = $r.Json.data.runId
        $status = Wait-RbRun 'rebuild_runs' $run @('Completed', 'Failed') 120
        $message = Get-RbScalar "select coalesce(message, '') from reporting.rebuild_runs where id = '$run';"
        if ($status -ne 'Failed' -or $message -notlike '*did not answer*' -or $attempt -eq 2) { return $status }
        Write-Host "        rebuild $run failed while the Engine connection recovered ($message); retrying once"
    }
}
function Assert-RbPaused([string] $Run) { Assert-Equal 'Running' (Get-RbScalar "select status from reporting.rebuild_runs where id = '$Run';") 'set-up finished while the run waits before its swap' }
# The set-up is done while the run is still held before its swap: release it (the swap follows).
function Resume-RbRebuild([string] $Run) {
    Assert-RbPaused $Run
    $r = Invoke-RbAs $rb.Clerk POST "$rbApi/rebuild-runs/$Run/test-release"
    Assert-Equal '200|False' "$($r.Code)|$($r.Json.data.held)" "rebuild released ($($r.Body))"
    $script:RbHeldRun = $null
}
function Wait-RbJournalLive([string] $Journal, [int] $Lines = 2) { Wait-Until { (Get-RbScalar "select count(*) from reporting.ledger_lines where journal_id = '$Journal';") -eq "$Lines" } 30 "journal $Journal applied to the live projection" }
function Get-RbBalanceMismatches {
    Get-RbScalar "select count(*) from (select organization_unit_id, ledger_account_id, period_id, journal_class, sum(debit) d, sum(credit) c from reporting.ledger_lines where organization_id = '$($rb.Company)' group by 1,2,3,4) l full join (select * from reporting.period_balances where organization_id = '$($rb.Company)') b using (organization_unit_id, ledger_account_id, period_id, journal_class) where l.d is distinct from b.debit_total or l.c is distinct from b.credit_total;"
}
function Get-RbBalancesDigest { Get-RbScalar "select count(*)||'|'||coalesce(md5(string_agg(ledger_account_id::text||period_id::text||organization_unit_id::text||journal_class||debit_total::text||credit_total::text, ',' order by ledger_account_id, period_id, organization_unit_id, journal_class)),'') from reporting.period_balances where organization_id = '$($rb.Company)';" }
function Assert-RbCounterEqualsLines { Assert-Equal (Get-RbScalar "select count(*) from reporting.ledger_lines where organization_id = '$($rb.Company)';") (Get-RbScalar "select ledger_line_count from reporting.reporting_companies where organization_id = '$($rb.Company)';") 'counter equals the lines' }
# Windows PowerShell 5.1 returns the JSON array as one object: unroll it. Wolverine binds with the exchange name as routing key.
function Get-RbLedgerBinding { Invoke-Mq GET "/exchanges/nexora/$(ConvertTo-UriPart $rbLedgerExchange)/bindings/source" | ForEach-Object { $_ } | Where-Object { $_.destination -eq $rbLedgerQueue } }
function Remove-RbLedgerBinding { foreach ($b in @(Get-RbLedgerBinding)) { Invoke-Mq DELETE "/bindings/nexora/e/$(ConvertTo-UriPart $rbLedgerExchange)/q/$(ConvertTo-UriPart $rbLedgerQueue)/$(ConvertTo-UriPart $b.properties_key)" | Out-Null } }
function Restore-RbLedgerBinding { if (@(Get-RbLedgerBinding).Count -eq 0) { Invoke-Mq POST "/bindings/nexora/e/$(ConvertTo-UriPart $rbLedgerExchange)/q/$(ConvertTo-UriPart $rbLedgerQueue)" @{ routing_key = $rbLedgerExchange } | Out-Null } }
# ---- Set-up --------------------------------------------------------------------------------------------------------
$rbTypes = @{}
foreach ($t in (Invoke-Api GET "$UserAdminUrl/api/v1/organization-unit-types").Json.data) { $rbTypes[$t.code] = $t.id }
$rbEnterprise = Get-SqlScalar "select id from useradmin.organization_units where parent_id is null;" 'nexora_useradmin'
$rb.Company = (Invoke-Api POST "$UserAdminUrl/api/v1/organizations" (@{ typeId = $rbTypes['COMPANY']; parentId = $rbEnterprise; code = "RT-RB-$rbTag"; name = "RT rebuild $rbTag"; baseCurrencyCode = 'USD' } | ConvertTo-Json -Compress)).Json.data.id
$rb.B1 = (Invoke-Api POST "$UserAdminUrl/api/v1/organizations" (@{ typeId = $rbTypes['BRANCH']; parentId = $rb.Company; code = "RT-RB-$rbTag-B1"; name = "RT rebuild branch B1" } | ConvertTo-Json -Compress)).Json.data.id
$rb.Other = (Invoke-Api POST "$UserAdminUrl/api/v1/organizations" (@{ typeId = $rbTypes['COMPANY']; parentId = $rbEnterprise; code = "RT-RB2-$rbTag"; name = "RT rebuild other $rbTag"; baseCurrencyCode = 'USD' } | ConvertTo-Json -Compress)).Json.data.id

Write-Host "`n[RB] Reporting rebuild, reconciliation and freshness (Phase 3 C2)" -ForegroundColor Cyan

Invoke-TestCase 'RB-00' 'Set-up: company with branch, standard chart, FY2026, customer, postings and an allocated invoice; clerk (rebuild), viewer, branch-limited user, user of another company; the company is Live and equal to the Engine' {
    Assert-True ([bool]$rb.Company -and [bool]$rb.B1 -and [bool]$rb.Other) 'companies and branch created'
    $setup = New-RbUser $rb.Company 'setup' @('accounts.coa.apply-template', 'accounts.coa.view', 'accounts.year.view', 'accounts.year.create')
    Assert-Equal 200 (Invoke-RbAs $setup POST "$GatewayUrl/api/v1/accounts/chart/apply-template" @{ templateCode = 'STANDARD-IFRS' }).Code 'chart applied'
    Assert-Equal 201 (Invoke-RbAs $setup POST "$GatewayUrl/api/v1/accounts/years" @{ code = 'FY2026'; startDate = '2026-01-01' }).Code 'FY2026 created'
    foreach ($a in @(@('Bank', '1112'), @('Receivable', '1121'), @('Capital', '3100'), @('Sales', '4100'))) { $rb[$a[0]] = Get-RbAccount $a[1] }
    $rb.Clerk = New-RbUser $rb.Company 'clerk' $rbClerkPermissions
    $rb.Viewer = New-RbUser $rb.Company 'viewer' @('reports.projection.view')
    $rb.Branch = New-RbUser $rb.Company 'branch' @('reports.projection.view', 'reports.projection.rebuild')
    $scope = Invoke-Api PUT "$UserAdminUrl/api/v1/users/$($rb.Branch.Id)/data-scopes?organizationId=$($rb.Company)" (@{ scopes = @(@{ scopeType = 'Unit'; unitId = $rb.B1; includeDescendants = $true }) } | ConvertTo-Json -Compress -Depth 5)
    Assert-Equal 200 $scope.Code "data scope B1 ($($scope.Body))"
    $rb.Stranger = New-RbUser $rb.Other 'stranger' @('reports.projection.view', 'reports.projection.rebuild')
    $c = New-RtParty $rb.Clerk @{ code = "C-$rbTag"; name = 'RT rebuild customer'; partyType = 'Customer'; creditDays = 30; receivableAccountId = $rb.Receivable }
    Assert-Equal 201 $c.Code "customer ($($c.Body))"
    $rb.Customer = $c.Json.data.id
    Invoke-RbJournal @((New-RbLine $rb.Bank 1000 0), (New-RbLine $rb.Capital 0 1000)) | Out-Null
    $inv = Invoke-RbJournal @((New-RbLine $rb.Receivable 400 0 $rb.Customer), (New-RbLine $rb.Sales 0 400))
    $cn = Invoke-RbJournal @((New-RbLine $rb.Sales 40 0), (New-RbLine $rb.Receivable 0 40 $rb.Customer))
    $rb.Invoice = Get-RbEngineScalar "select id from engine.open_items where journal_id = '$inv';"
    $cnItem = Get-RbEngineScalar "select id from engine.open_items where journal_id = '$cn';"
    Assert-Equal 201 (Invoke-RbAs $rb.Clerk POST "$GatewayUrl/api/v1/accounts/allocations" @{ partyId = $rb.Customer; items = @(@{ debitOpenItemId = $rb.Invoice; creditOpenItemId = $cnItem; amount = 40 }) }).Code 'allocate'
    Wait-RbLive
    Wait-RbInSync
}

Invoke-TestCase 'RB-01' 'Manual rebuild: 202 with the run id; company Rebuilding; a second request 409 reporting.rebuild_running; run Completed with matching checksums; Reporting equal to the Engine; Live again; requested and rebuilt audited' {
    $r = Invoke-RbAs $rb.Clerk POST "$rbApi/rebuild" @{ reason = 'RT rebuild check of the copy' }
    Assert-Equal 202 $r.Code "rebuild requested ($($r.Body))"
    $run = $r.Json.data.runId
    Assert-Equal 'Rebuilding' (Get-RbStatus).status 'company Rebuilding'
    Assert-RbError (Invoke-RbAs $rb.Clerk POST "$rbApi/rebuild" @{ reason = 'RT rebuild second request' }) 409 'reporting.rebuild_running' 'second rebuild'
    Assert-Equal 'Completed' (Wait-RbRun 'rebuild_runs' $run @('Completed', 'Failed')) 'run completed'
    Assert-Equal 'Manual|true|0|0' (Get-RbScalar "select kind||'|'||matched||'|'||(select count(*) from reporting.ledger_lines_shadow where run_id = '$run')||'|'||(select count(*) from reporting.open_items_shadow where run_id = '$run') from reporting.rebuild_runs where id = '$run';") 'checksums matched, no shadow rows left'
    Wait-RbInSync
    Assert-Equal 'Live' (Get-RbStatus).status 'Live again'
    foreach ($action in 'reports.projection.rebuild-requested', 'reports.projection.rebuilt') {
        Wait-Until { (Get-SqlScalar "select count(*) from audit.audit_records where action = '$action' and entity_id = '$run';" 'nexora_audit') -eq '1' } 30 "$action audited"
    }
    $listed = (Invoke-RbAs $rb.Viewer GET "$rbApi/rebuild-runs").Json.data.items
    Assert-Equal "$run|Manual|Completed" "$($listed[0].id)|$($listed[0].kind)|$($listed[0].status)" 'newest run listed first'
    Assert-True ([bool]$listed[0].requestedByName) 'requested by a name, not an id'
}

Invoke-TestCase 'RB-02' 'Rebuild consistency: journals posted while the rebuild waits before its swap (Development pause) are present afterwards; their queued event delivered again after the swap adds nothing; balances equal the lines' {
    $capture = "rt-capture-rb-$rbTag"
    Invoke-Mq PUT "/exchanges/nexora/$(ConvertTo-UriPart $rbLedgerExchange)" @{ type = 'fanout'; durable = $true; auto_delete = $false } | Out-Null
    New-CaptureQueue $capture $rbLedgerExchange
    try {
        $run = Start-RbPausedRebuild 'RT rebuild with concurrent postings'
        $during = Invoke-RbJournal @((New-RbLine $rb.Bank 33 0), (New-RbLine $rb.Capital 0 33)) '2026-01-20'
        Resume-RbRebuild $run
        Assert-Equal 'Completed' (Wait-RbRun 'rebuild_runs' $run @('Completed', 'Failed')) 'run completed'
        Wait-RbInSync
        Assert-Equal '2' (Get-RbScalar "select count(*) from reporting.ledger_lines where journal_id = '$during';") 'journal posted during the rebuild present once'
        Assert-Equal '0' (Get-RbScalar "select count(*) from (select organization_unit_id, ledger_account_id, period_id, journal_class, sum(debit) d, sum(credit) c from reporting.ledger_lines where organization_id = '$($rb.Company)' group by 1,2,3,4) l full join (select * from reporting.period_balances where organization_id = '$($rb.Company)') b using (organization_unit_id, ledger_account_id, period_id, journal_class) where l.d is distinct from b.debit_total or l.c is distinct from b.credit_total;") 'balances equal the lines'
        # The posting's event, delivered again after the swap (as if it had still been queued), changes nothing.
        Wait-Until { $script:RbCaptured = @(Get-CapturedMessages $capture | Where-Object { $_.Text -like "*$during*" }); $script:RbCaptured.Count -ge 1 } 20 'captured the posting'
        $before = Get-RbDigest
        $p = $script:RbCaptured[0].Text | ConvertFrom-Json
        $p.eventId = [guid]::NewGuid().ToString()
        Send-ToEventQueue $script:RbCaptured[0] ([guid]::NewGuid().ToString()) ($p | ConvertTo-Json -Compress -Depth 8) $rbLedgerQueue
        Wait-Until { (Get-RbScalar "select count(*) from reporting.processed_integration_events where event_id = '$($p.eventId)';") -eq '1' } 30 'late event processed'
        Assert-Equal $before (Get-RbDigest) 'late event added nothing'
        Assert-Equal (Get-RbScalar "select count(*) from reporting.ledger_lines where organization_id = '$($rb.Company)';") (Get-RbScalar "select ledger_line_count from reporting.reporting_companies where organization_id = '$($rb.Company)';") 'counter equals the lines'
    }
    finally { Remove-CaptureQueue $capture }
}

Invoke-TestCase 'RB-03' 'Reconciliation: Matched; a tampered projection (balance, missing open item, open-item version) becomes Drift with those differences and names; a rebuild repairs it and the next reconciliation matches; audited' {
    $r = Invoke-RbAs $rb.Clerk POST "$rbApi/reconcile"
    Assert-Equal 202 $r.Code "reconcile requested ($($r.Body))"
    Assert-Equal 'Matched' (Wait-RbRun 'reconciliation_runs' $r.Json.data.runId @('Matched', 'Drift', 'Failed')) 'first reconciliation matches'
    Assert-Equal 'Matched' (Get-RbStatus).reconciliationStatus 'company Matched'
    # Tamper with the reporting copy only (the Engine is the truth).
    Invoke-Sql "update reporting.period_balances set debit_total = debit_total + 1 where organization_id = '$($rb.Company)' and ledger_account_id = '$($rb.Bank)' and journal_class = 'Regular' and period_id = (select min(period_id::text)::uuid from reporting.period_balances where organization_id = '$($rb.Company)' and ledger_account_id = '$($rb.Bank)');" -Database $rbDb | Out-Null
    Invoke-Sql "update reporting.open_items set version = version + 5 where id = '$($rb.Invoice)';" -Database $rbDb | Out-Null
    $cnItem = Get-RbScalar "select id from reporting.open_items where organization_id = '$($rb.Company)' and side = 'Cr' limit 1;"
    Invoke-Sql "delete from reporting.open_items where id = '$cnItem';" -Database $rbDb | Out-Null
    $d = Invoke-RbAs $rb.Clerk POST "$rbApi/reconcile"
    Assert-Equal 'Drift' (Wait-RbRun 'reconciliation_runs' $d.Json.data.runId @('Matched', 'Drift', 'Failed')) 'drift detected'
    $detail = (Invoke-RbAs $rb.Viewer GET "$rbApi/reconciliation-runs/$($d.Json.data.runId)?pageSize=50").Json.data
    $kinds = (@($detail.differences.items | ForEach-Object { $_.kind } | Sort-Object -Unique)) -join ','
    Assert-Equal 'Balance,OpenItem' $kinds 'balance and open-item differences'
    Assert-Equal '3' "$($detail.run.differences)" 'three persistent differences'
    $balance = @($detail.differences.items | Where-Object kind -eq 'Balance')[0]
    Assert-True ($balance.account -like '1112 *' -and [bool]$balance.period -and [bool]$balance.branch) "names instead of ids ($($balance.account) / $($balance.period) / $($balance.branch))"
    Assert-Equal 'Drift' (Get-RbStatus).reconciliationStatus 'company Drift'
    Assert-Equal 'Drift' (Get-RbScalar "select reconciliation_status from reporting.reporting_companies where organization_id = '$($rb.Company)';") 'status stored'
    Wait-Until { (Get-SqlScalar "select count(*) from audit.audit_records where action = 'reports.projection.reconciled' and entity_id = '$($d.Json.data.runId)';" 'nexora_audit') -eq '1' } 30 'drift audited'
    # Repair: rebuild, then reconcile again.
    $b = Invoke-RbAs $rb.Clerk POST "$rbApi/rebuild" @{ reason = 'RT repair reported drift' }
    Assert-Equal 'Completed' (Wait-RbRun 'rebuild_runs' $b.Json.data.runId @('Completed', 'Failed')) 'repair rebuild completed'
    Assert-Equal 'f' (Get-RbScalar "select matched from reporting.rebuild_runs where id = '$($b.Json.data.runId)';") 'tampered live data differed from the rebuilt copy'
    Wait-RbInSync 30   # the inflated open-item version, the deleted item and the balance are repaired from the Engine
    $m = Invoke-RbAs $rb.Clerk POST "$rbApi/reconcile"
    Assert-Equal 'Matched' (Wait-RbRun 'reconciliation_runs' $m.Json.data.runId @('Matched', 'Drift', 'Failed')) 'matches after the repair'
}

Invoke-TestCase 'RB-04' 'Freshness: a lag (Reporting behind the Engine, simulated) shows pending postings and becomes stale after the threshold; restored data is current again' {
    Wait-Until { [bool](Get-RbStatus).freshness.engineCheckedAt } 30 'Engine checked by the probe'
    Assert-Equal 200 (Invoke-Api PUT "$ConfigUrl/api/v1/settings/reports.freshness.warn-seconds" (@{ scope = 'Global'; value = 10 } | ConvertTo-Json -Compress)).Code 'threshold 10 s (test)'
    try {
        Invoke-Sql "update reporting.reporting_companies set ledger_line_count = ledger_line_count - 2 where organization_id = '$($rb.Company)';" -Database $rbDb | Out-Null
        Wait-Until { (Get-RbStatus).freshness.pendingPostings -eq 2 } 30 'two postings pending'
        Wait-Until { (Get-RbStatus).freshness.stale -eq $true } 40 'stale after the threshold'
        $s = Get-RbStatus
        Assert-True ($s.freshness.lagSeconds -ge 10) "lag measured ($($s.freshness.lagSeconds) s)"
        Invoke-Sql "update reporting.reporting_companies set ledger_line_count = (select count(*) from reporting.ledger_lines where organization_id = '$($rb.Company)') where organization_id = '$($rb.Company)';" -Database $rbDb | Out-Null
        Wait-Until { $f = (Get-RbStatus).freshness; $f.pendingPostings -eq 0 -and $f.stale -eq $false -and $f.lagSeconds -eq 0 } 30 'current again'
    }
    finally {
        Invoke-Api DELETE "$ConfigUrl/api/v1/settings/reports.freshness.warn-seconds?scope=Global" | Out-Null
    }
}

Invoke-TestCase 'RB-05' 'Permissions and isolation: viewer reads but cannot rebuild / reconcile (403); short reason 400; branch-limited user 403 data_scope.denied; a user of another company never sees these runs (404 / empty); menu item and route' {
    Assert-Equal 200 (Invoke-RbAs $rb.Viewer GET "$rbApi/status").Code 'viewer reads the status'
    Assert-Equal 403 (Invoke-RbAs $rb.Viewer POST "$rbApi/rebuild" @{ reason = 'RT viewer tries a rebuild' }).Code 'viewer cannot rebuild'
    Assert-Equal 403 (Invoke-RbAs $rb.Viewer POST "$rbApi/reconcile").Code 'viewer cannot reconcile'
    Assert-RbError (Invoke-RbAs $rb.Clerk POST "$rbApi/rebuild" @{ reason = 'short' }) 400 'rebuild.reason_invalid' 'short reason'
    Assert-RbError (Invoke-RbAs $rb.Branch POST "$rbApi/rebuild" @{ reason = 'RT branch user tries a rebuild' }) 403 'data_scope.denied' 'branch-limited rebuild'
    Assert-RbError (Invoke-RbAs $rb.Branch POST "$rbApi/reconcile") 403 'data_scope.denied' 'branch-limited reconcile'
    $mine = Get-RbScalar "select id from reporting.reconciliation_runs where organization_id = '$($rb.Company)' order by started_at desc limit 1;"
    Assert-Equal 404 (Invoke-RbAs $rb.Stranger GET "$rbApi/reconciliation-runs/$mine").Code 'another company cannot open the run'
    $theirs = (Invoke-RbAs $rb.Stranger GET "$rbApi/reconciliation-runs").Json.data.items
    Assert-Equal 0 @($theirs | Where-Object { $_.id -eq $mine }).Count 'another company does not list the run'
    Assert-Equal 'BarChartOutlined|reports.projection.view|/reports/projections|DatabaseOutlined' (Get-SqlScalar "select (select icon from useradmin.menu_items where code = 'reports')||'|'||permission_key||'|'||route||'|'||icon from useradmin.menu_items where code = 'reports.projections';" 'nexora_useradmin') 'Reports menu and item'
}

Invoke-TestCase 'RB-10' 'Verified merge, posting-time boundary: a journal posted after the copy and applied to live, whose live posted_at is moved 10 minutes before the run claim (old 5-minute window), is kept once with the Engine row; balances equal the lines; Reporting equals the Engine; audited as Report' {
    $run = Start-RbPausedRebuild 'RT rebuild posting-time boundary'
    # The R-C4-a test hold: rebuild key, the active company's own latest run only.
    Assert-Equal 403 (Invoke-RbAs $rb.Viewer POST "$rbApi/rebuild-runs/$run/test-hold").Code 'test hold needs reports.projection.rebuild'
    Assert-Equal 404 (Invoke-RbAs $rb.Stranger POST "$rbApi/rebuild-runs/$run/test-release").Code 'another company cannot release the run'
    Assert-Equal 404 (Invoke-RbAs $rb.Clerk POST "$rbApi/rebuild-runs/$([guid]::NewGuid())/test-hold").Code 'unknown run 404'
    $j = Invoke-RbJournal @((New-RbLine $rb.Bank 61 0), (New-RbLine $rb.Capital 0 61)) '2026-01-23'
    Wait-RbJournalLive $j
    Assert-Equal '0' (Get-RbScalar "select count(*) from reporting.ledger_lines_shadow where run_id = '$run' and journal_id = '$j';") 'the journal is not in the copy'
    # Simulates a long posting transaction / clock skew: the row's posted_at lies before claimed_at - 5 min.
    Invoke-Sql "update reporting.ledger_lines l set posted_at = r.claimed_at - interval '10 minutes' from reporting.rebuild_runs r where r.id = '$run' and l.journal_id = '$j';" -Database $rbDb | Out-Null
    Resume-RbRebuild $run
    Assert-Equal 'Completed' (Wait-RbRun 'rebuild_runs' $run @('Completed', 'Failed')) 'run completed'
    Assert-Equal '2' (Get-RbScalar "select count(*) from reporting.ledger_lines where journal_id = '$j';") 'GL rows of the journal present exactly once'
    Assert-Equal '2' (Get-RbScalar "select live_rows_merged from reporting.rebuild_runs where id = '$run';") 'both rows were live candidates verified with the Engine'
    $fmt = "to_char(x at time zone 'UTC', 'YYYY-MM-DD HH24:MI:SS.US')"
    $engine = Get-RbEngineScalar "select $($fmt.Replace('x', 'coalesce(j.posted_at, min(e.created_at))')) from engine.journals j join engine.gl_entries e on e.journal_id = j.id where j.id = '$j' group by j.posted_at;"
    Assert-Equal $engine (Get-RbScalar "select string_agg(distinct $($fmt.Replace('x', 'posted_at')), ',') from reporting.ledger_lines where journal_id = '$j';") 'the canonical Engine posted_at replaced the moved value'
    Assert-Equal '0' (Get-RbBalanceMismatches) 'balances equal the lines'
    Wait-RbInSync 30
    Assert-RbCounterEqualsLines
    Wait-Until { (Get-SqlScalar "select count(*) from audit.audit_records where entity_id = '$run' and action in ('reports.projection.rebuild-requested', 'reports.projection.rebuilt');" 'nexora_audit') -eq '2' } 30 'requested and rebuilt audited'
    Assert-Equal 'Report' (Get-SqlScalar "select string_agg(distinct category, ',') from audit.audit_records where entity_id = '$run';" 'nexora_audit') 'rebuild audits in the Report category'
}

Invoke-TestCase 'RB-11' 'Verified merge, tampering: a real live row with a changed amount (copied and not copied) is restored from the Engine and a fake live row with a recent posted_at is removed; balances equal the lines; Reporting equals the Engine' {
    $run = Start-RbPausedRebuild 'RT rebuild with tampered live rows'
    $k = Invoke-RbJournal @((New-RbLine $rb.Bank 71 0), (New-RbLine $rb.Capital 0 71)) '2026-01-24'
    Wait-RbJournalLive $k
    $fake = [guid]::NewGuid().ToString()
    Invoke-Sql "update reporting.ledger_lines set debit = debit + 500 where journal_id = '$k' and debit > 0;" -Database $rbDb | Out-Null
    Invoke-Sql "update reporting.ledger_lines set credit = credit + 9 where gl_entry_id = (select gl_entry_id from reporting.ledger_lines_shadow where run_id = '$run' and credit > 0 order by gl_entry_id limit 1);" -Database $rbDb | Out-Null
    Invoke-Sql "create temp table rt_fake as select * from reporting.ledger_lines where journal_id = '$k' and debit > 0; update rt_fake set gl_entry_id = '$fake', debit = 777, posted_at = now(); insert into reporting.ledger_lines select * from rt_fake;" -Database $rbDb | Out-Null
    Assert-Equal '1' (Get-RbScalar "select count(*) from reporting.ledger_lines where gl_entry_id = '$fake';") 'fake live row inserted'
    Resume-RbRebuild $run
    Assert-Equal 'Completed' (Wait-RbRun 'rebuild_runs' $run @('Completed', 'Failed')) 'run completed'
    Assert-Equal '0' (Get-RbScalar "select count(*) from reporting.ledger_lines where gl_entry_id = '$fake';") 'fake row removed'
    Assert-Equal '71.0000|71.0000|2' (Get-RbScalar "select sum(debit)||'|'||sum(credit)||'|'||count(*) from reporting.ledger_lines where journal_id = '$k';") 'amounts of the uncopied journal restored from the Engine'
    Assert-Equal 'false|2' (Get-RbScalar "select matched||'|'||live_rows_merged from reporting.rebuild_runs where id = '$run';") 'live data differed; two verified rows kept'
    Assert-Equal '0' (Get-RbBalanceMismatches) 'balances equal the lines'
    Wait-RbInSync 30
    Assert-RbCounterEqualsLines
    Wait-Until { (Get-SqlScalar "select count(*) from audit.audit_records where entity_id = '$run' and action = 'reports.projection.rebuilt' and summary like '%, 1 live rows not held by the Engine discarded%';" 'nexora_audit') -eq '1' } 30 'discarded fake row reported in the audit'
}

Invoke-TestCase 'RB-12' 'Event still queued at the swap: a journal posted during the pause whose event has not reached Reporting is absent after the swap; its event delivered afterwards with a new event id adds it exactly once; a further delivery adds nothing; balances equal the lines' {
    $capture = "rt-capture-rb12-$rbTag"
    New-CaptureQueue $capture $rbLedgerExchange
    $unbound = $false
    try {
        # Hold the event back from Reporting: unbind its queue from the event exchange (the capture queue still gets it).
        Remove-RbLedgerBinding
        $unbound = $true
        Assert-Equal 0 @(Get-RbLedgerBinding).Count 'Reporting queue unbound'
        $run = Start-RbPausedRebuild 'RT rebuild with a queued ledger event'
        $l = Invoke-RbJournal @((New-RbLine $rb.Bank 81 0), (New-RbLine $rb.Capital 0 81)) '2026-01-25'
        Wait-Until { $script:RbQueued = @(Get-CapturedMessages $capture | Where-Object { $_.Text -like "*$l*" }); $script:RbQueued.Count -ge 1 } 20 'the Engine published the event'
        Assert-Equal '0' (Get-RbScalar "select count(*) from reporting.ledger_lines where journal_id = '$l';") 'event not applied before the swap'
        Resume-RbRebuild $run
        Assert-Equal 'Completed' (Wait-RbRun 'rebuild_runs' $run @('Completed', 'Failed')) 'run completed'
        Assert-Equal '0|0' (Get-RbScalar "select (select count(*) from reporting.ledger_lines where journal_id = '$l')||'|'||live_rows_merged from reporting.rebuild_runs where id = '$run';") 'not in the copy, not live: absent after the swap'
        Restore-RbLedgerBinding
        $unbound = $false
        $p = $script:RbQueued[0].Text | ConvertFrom-Json
        $p.eventId = [guid]::NewGuid().ToString()
        Send-ToEventQueue $script:RbQueued[0] ([guid]::NewGuid().ToString()) ($p | ConvertTo-Json -Compress -Depth 8) $rbLedgerQueue
        Wait-Until { (Get-RbScalar "select count(*) from reporting.processed_integration_events where event_id = '$($p.eventId)';") -eq '1' } 30 'queued event processed after the swap'
        Assert-Equal '2' (Get-RbScalar "select count(*) from reporting.ledger_lines where journal_id = '$l';") 'journal present exactly once'
        Wait-RbInSync 30
        Assert-Equal '0' (Get-RbBalanceMismatches) 'balances equal the lines'
        Assert-RbCounterEqualsLines
        $before = "$(Get-RbDigest)#$(Get-RbBalancesDigest)"
        $again = $script:RbQueued[0].Text | ConvertFrom-Json
        $again.eventId = [guid]::NewGuid().ToString()
        Send-ToEventQueue $script:RbQueued[0] ([guid]::NewGuid().ToString()) ($again | ConvertTo-Json -Compress -Depth 8) $rbLedgerQueue
        Wait-Until { (Get-RbScalar "select count(*) from reporting.processed_integration_events where event_id = '$($again.eventId)';") -eq '1' } 30 'second delivery processed'
        Assert-Equal $before "$(Get-RbDigest)#$(Get-RbBalancesDigest)" 'second delivery added no row and no balance amount'
    }
    finally {
        if ($unbound) { Restore-RbLedgerBinding }
        Remove-CaptureQueue $capture
    }
    Assert-Equal 1 @(Get-RbLedgerBinding).Count 'Reporting queue bound again'
}

Invoke-TestCase 'RB-14' 'Q1: rebuild and reconcile while the initial load has not finished -> 503 dependency_unavailable with the "still being prepared" message; the status endpoint answers 200 with the load status; afterwards the company loads' {
    $c3 = (Invoke-Api POST "$UserAdminUrl/api/v1/organizations" (@{ typeId = $rbTypes['COMPANY']; parentId = $rbEnterprise; code = "RT-RB3-$rbTag"; name = "RT rebuild loading $rbTag"; baseCurrencyCode = 'USD' } | ConvertTo-Json -Compress)).Json.data.id
    Assert-True ([bool]$c3) 'company created'
    # Initial load failed, retry pending (a real state): status Loading with the next attempt an hour away.
    $hold = "insert into reporting.reporting_companies (organization_id, status, reconciliation_status, next_attempt_at) values ('$c3', 'Loading', 'NotRun', now() + interval '1 hour') on conflict (organization_id) do update set status = 'Loading', next_attempt_at = now() + interval '1 hour';"
    Invoke-Sql $hold -Database $rbDb | Out-Null
    try {
        $u = New-RbUser $c3 'loading' @('reports.projection.view', 'reports.projection.rebuild')
        Invoke-Sql $hold -Database $rbDb | Out-Null   # again, in case a load attempt picked the company before the first hold
        Assert-Equal 'Loading' (Get-RbScalar "select status from reporting.reporting_companies where organization_id = '$c3';") 'company still loading'
        foreach ($call in @(@('rebuild', @{ reason = 'RT rebuild before the initial load' }), @('reconcile', $null))) {
            $r = Invoke-RbAs $u POST "$rbApi/$($call[0])" $call[1]
            Assert-RbError $r 503 'dependency_unavailable' "$($call[0]) before the load"
            Assert-Equal 'Reporting data is still being prepared. Please try again shortly.' (@($r.Json.errors | Where-Object { $_.code -eq 'dependency_unavailable' })[0].message) "$($call[0]) message"
        }
        $s = Invoke-RbAs $u GET "$rbApi/status"
        Assert-Equal '200|Loading' "$($s.Code)|$($s.Json.data.status)" 'status endpoint informational (200, Loading)'
        Assert-Equal '0|0' (Get-RbScalar "select (select count(*) from reporting.rebuild_runs where organization_id = '$c3')||'|'||(select count(*) from reporting.reconciliation_runs where organization_id = '$c3');") 'no run created'
    }
    finally {
        Invoke-Sql "update reporting.reporting_companies set next_attempt_at = null where organization_id = '$c3';" -Database $rbDb | Out-Null
    }
    Wait-Until { (Get-RbScalar "select status from reporting.reporting_companies where organization_id = '$c3';") -eq 'Live' } 120 'the company loads once the retry is due'
}

Invoke-TestCase 'RB-15' 'Run worker fairness (C3 follow-up): with a backlog of due scheduled reconciliations (five test companies made overdue), a manual rebuild is claimed after at most two scheduled runs (one per pass, Reporting:ScheduledReconciliationsPerPass = 1); the overdue companies are reconciled afterwards, oldest first' {
    $due = @((Get-RbScalar "select string_agg(organization_id::text, ',') from (select organization_id from reporting.reporting_companies where status = 'Live' and organization_id <> '$($rb.Company)' and loaded_at is not null order by loaded_at desc limit 5) c;") -split ',' | Where-Object { $_ })
    Assert-Equal 5 $due.Count 'five live test companies available'
    $list = ($due | ForEach-Object { "'$_'" }) -join ','
    # Taken before the companies are made overdue (Phase 4 C6a): the worker passes every 2 s and may schedule the first
    # of them before a later timestamp, which then never counted it.
    $since = Get-RbScalar "select to_char(now() at time zone 'utc', 'YYYY-MM-DD HH24:MI:SS.US')"
    Invoke-Sql ("update reporting.reconciliation_runs set started_at = started_at - interval '3 days' where organization_id in ($list) and status <> 'Running'; " +
        "update reporting.reporting_companies set loaded_at = loaded_at - interval '3 days', last_reconciled_at = last_reconciled_at - interval '3 days' where organization_id in ($list);") -Database $rbDb | Out-Null
    $r = Invoke-RbAs $rb.Clerk POST "$rbApi/rebuild" @{ reason = 'RT rebuild behind a reconciliation backlog' }
    Assert-Equal 202 $r.Code "rebuild requested ($($r.Body))"
    $run = $r.Json.data.runId
    Wait-Until { [bool](Get-RbScalar "select claimed_at from reporting.rebuild_runs where id = '$run';") } 120 'manual rebuild claimed'
    $before = [int](Get-RbScalar "select count(*) from reporting.reconciliation_runs r, reporting.rebuild_runs b where b.id = '$run' and r.trigger = 'Scheduled' and r.started_at >= '$since'::timestamp at time zone 'utc' and r.started_at < b.claimed_at;")
    Assert-True ($before -le 2) "at most two scheduled runs started before the manual rebuild was claimed ($before)"
    Assert-Equal 'Completed' (Wait-RbRun 'rebuild_runs' $run @('Completed', 'Failed') 120) 'rebuild completed'
    Wait-Until { [int](Get-RbScalar "select count(distinct organization_id) from reporting.reconciliation_runs where organization_id in ($list) and trigger = 'Scheduled' and started_at >= '$since'::timestamp at time zone 'utc';") -eq 5 } 240 'the five overdue companies reconciled afterwards'
}

Invoke-TestCase 'RB-09' 'Test seam: Reporting:Testing:RebuildPauseSeconds set outside the Development environment refuses to start with a clear message' {
    $started = $null
    try {
        # Production has no local port settings (8080 is taken by Windows here): free test ports are given explicitly.
        $started = Start-TestService 'reporting-prod-seam' (Join-Path $NexoraApiRoot 'src\Services\Reporting\Nexora.Reporting.Api') 7189 @{
            ASPNETCORE_ENVIRONMENT = 'Production'; Reporting__Testing__RebuildPauseSeconds = '5'
            Kestrel__Endpoints__Http__Url = 'http://localhost:7189'; Kestrel__Endpoints__Grpc__Url = 'http://localhost:7190'
        }
        throw 'The Reporting service started in Production with the test pause set.'
    }
    catch {
        Assert-True ("$_" -like '*exited during startup*') "the service refused to start ($_)"
    }
    finally { if ($started) { Stop-TestService $started } }
    $log = ((Get-ServiceLog 'reporting-prod-seam') + (Get-Content (Join-Path $TestRunDir 'reporting-prod-seam.log.err') -ErrorAction SilentlyContinue)) -join "`n"
    Assert-True ($log -like '*RebuildPauseSeconds is a Development-only test setting*') 'clear refusal message in the log'
}

if ($IncludeOutageTests) {
    $rbEngineProject = Join-Path $NexoraApiRoot 'src\Services\AccountingEngine\Nexora.AccountingEngine.Api'
    $rbReportingProject = Join-Path $NexoraApiRoot 'src\Services\Reporting\Nexora.Reporting.Api'

    Invoke-TestCase 'RB-06' 'Outage: Engine stopped during a rebuild -> run Failed with the reason, live reporting data unchanged, company Live, audited; after the restart a rebuild succeeds' {
        $before = Get-RbDigest
        $stopped = $false
        try {
            Stop-TestService $script:engineService
            $stopped = $true
            Wait-Until { -not (Test-NexoraPortInUse 7162) } 30 'Engine stopped'
            $r = Invoke-RbAs $rb.Clerk POST "$rbApi/rebuild" @{ reason = 'RT rebuild during an Engine outage' }
            Assert-Equal 202 $r.Code "rebuild requested ($($r.Body))"
            Assert-Equal 'Failed' (Wait-RbRun 'rebuild_runs' $r.Json.data.runId @('Completed', 'Failed')) 'run failed'
            Assert-True ((Get-RbScalar "select message from reporting.rebuild_runs where id = '$($r.Json.data.runId)';") -like '*Accounting Engine*') 'reason recorded'
            Assert-Equal $before (Get-RbDigest) 'live data unchanged'
            Assert-Equal 'Live' (Get-RbStatus).status 'company Live'
            Wait-Until { (Get-SqlScalar "select count(*) from audit.audit_records where action = 'reports.projection.rebuild-failed' and entity_id = '$($r.Json.data.runId)';" 'nexora_audit') -eq '1' } 30 'failure audited'
            $script:engineService = Start-TestService 'engine' $rbEngineProject 7161 $testRetries
            $stopped = $false
            Wait-Until { (Invoke-Api GET "$EngineUrl/health/ready" -NoAuth).Code -eq 200 } 90 'Engine readiness'
            $ok = Invoke-RbAs $rb.Clerk POST "$rbApi/rebuild" @{ reason = 'RT rebuild after the Engine is back' }
            Assert-Equal 'Completed' (Wait-RbRun 'rebuild_runs' $ok.Json.data.runId @('Completed', 'Failed') 120) 'rebuild after the restart'
        }
        finally {
            if ($stopped) { $script:engineService = Start-TestService 'engine' $rbEngineProject 7161 $testRetries }
            Wait-Until { (Invoke-Api GET "$EngineUrl/health/ready" -NoAuth).Code -eq 200 } 90 'Engine readiness'
        }
    }

    Invoke-TestCase 'RB-07' 'Outage: Reporting stopped while journals are posted and an allocation is reversed -> after the restart the queued events are applied; Reporting equals the Engine; reconciliation Matched' {
        $stopped = $false
        try {
            Stop-TestService $script:reportingService
            $stopped = $true
            Wait-Until { -not (Test-NexoraPortInUse 7181) } 30 'Reporting stopped'
            Invoke-RbJournal @((New-RbLine $rb.Bank 21 0), (New-RbLine $rb.Capital 0 21)) '2026-01-21' | Out-Null
            Invoke-RbJournal @((New-RbLine $rb.Receivable 99 0 $rb.Customer), (New-RbLine $rb.Sales 0 99)) '2026-01-22' | Out-Null
            $script:reportingService = Start-TestService 'reporting' $rbReportingProject 7181 $reportingSettings
            $stopped = $false
            Wait-Until { (Invoke-Api GET "$ReportingUrl/health/ready" -NoAuth).Code -eq 200 } 90 'Reporting readiness'
            Wait-RbInSync 90
            $m = Invoke-RbAs $rb.Clerk POST "$rbApi/reconcile"
            Assert-Equal 'Matched' (Wait-RbRun 'reconciliation_runs' $m.Json.data.runId @('Matched', 'Drift', 'Failed')) 'matches after the catch-up'
        }
        finally {
            if ($stopped) { $script:reportingService = Start-TestService 'reporting' $rbReportingProject 7181 $reportingSettings }
            Wait-Until { (Invoke-Api GET "$ReportingUrl/health/ready" -NoAuth).Code -eq 200 } 90 'Reporting readiness'
        }
    }

    Invoke-TestCase 'RB-08' 'Outage: Engine stopped during a reconciliation -> run Failed, no drift claimed (status stays Matched); the last Engine check stays visible and frozen; after the restart the probe moves on' {
        $stopped = $false
        try {
            $checked = (Get-RbStatus).freshness.engineCheckedAt
            Stop-TestService $script:engineService
            $stopped = $true
            Wait-Until { -not (Test-NexoraPortInUse 7162) } 30 'Engine stopped'
            $r = Invoke-RbAs $rb.Clerk POST "$rbApi/reconcile"
            Assert-Equal 'Failed' (Wait-RbRun 'reconciliation_runs' $r.Json.data.runId @('Matched', 'Drift', 'Failed')) 'run failed'
            Assert-Equal 'Matched' (Get-RbStatus).reconciliationStatus 'no drift claimed'
            $frozen = (Get-RbStatus).freshness.engineCheckedAt
            Start-Sleep -Seconds 6
            Assert-Equal "$frozen" "$((Get-RbStatus).freshness.engineCheckedAt)" 'last check frozen while the Engine is down'
            Assert-True ([bool]$frozen) "last successful check still shown (was $checked)"
            $script:engineService = Start-TestService 'engine' $rbEngineProject 7161 $testRetries
            $stopped = $false
            Wait-Until { (Invoke-Api GET "$EngineUrl/health/ready" -NoAuth).Code -eq 200 } 90 'Engine readiness'
            Wait-Until { "$((Get-RbStatus).freshness.engineCheckedAt)" -ne "$frozen" } 30 'probe moves on'
        }
        finally {
            if ($stopped) { $script:engineService = Start-TestService 'engine' $rbEngineProject 7161 $testRetries }
            Wait-Until { (Invoke-Api GET "$EngineUrl/health/ready" -NoAuth).Code -eq 200 } 90 'Engine readiness'
        }
    }

    Invoke-TestCase 'RB-13' 'Outage during verification: the Engine stops after the copy while live candidates wait for verification -> the swap rolls back, run Failed at the ledger verification, live lines / balances / open items unchanged, no shadow rows, company Live, audited as Report; after the restart a rebuild succeeds' {
        $stopped = $false
        try {
            $run = Start-RbPausedRebuild 'RT rebuild with the Engine down at verification'
            $m = Invoke-RbJournal @((New-RbLine $rb.Bank 91 0), (New-RbLine $rb.Capital 0 91)) '2026-01-26'
            Wait-RbJournalLive $m
            Stop-TestService $script:engineService
            $stopped = $true
            Wait-Until { -not (Test-NexoraPortInUse 7162) } 30 'Engine stopped'
            Resume-RbRebuild $run
            $before = "$(Get-RbDigest)#$(Get-RbBalancesDigest)#$(Get-RbItemsDigest)"
            Assert-Equal 'Failed' (Wait-RbRun 'rebuild_runs' $run @('Completed', 'Failed')) 'run failed'
            Assert-True ((Get-RbScalar "select message from reporting.rebuild_runs where id = '$run';") -like '*Accounting Engine (ledger verification)*') 'failed at the ledger verification'
            Assert-Equal $before "$(Get-RbDigest)#$(Get-RbBalancesDigest)#$(Get-RbItemsDigest)" 'live lines, balances and open items unchanged'
            Assert-Equal '2' (Get-RbScalar "select count(*) from reporting.ledger_lines where journal_id = '$m';") 'the live candidate is still there'
            Assert-Equal '0|0' (Get-RbScalar "select (select count(*) from reporting.ledger_lines_shadow where run_id = '$run')||'|'||(select count(*) from reporting.open_items_shadow where run_id = '$run');") 'no shadow rows left'
            Assert-Equal 'Live' (Get-RbStatus).status 'company Live'
            Wait-Until { (Get-SqlScalar "select category from audit.audit_records where action = 'reports.projection.rebuild-failed' and entity_id = '$run';" 'nexora_audit') -eq 'Report' } 30 'failure audited as Report'
            $script:engineService = Start-TestService 'engine' $rbEngineProject 7161 $testRetries
            $stopped = $false
            Wait-Until { (Invoke-Api GET "$EngineUrl/health/ready" -NoAuth).Code -eq 200 } 90 'Engine readiness'
            Assert-Equal 'Completed' (Invoke-RbRebuildAfterRestart 'RT rebuild after the verification outage') 'rebuild after the restart'
            Wait-RbInSync 60
            Assert-Equal '0' (Get-RbBalanceMismatches) 'balances equal the lines'
        }
        finally {
            if ($stopped) { $script:engineService = Start-TestService 'engine' $rbEngineProject 7161 $testRetries }
            Wait-Until { (Invoke-Api GET "$EngineUrl/health/ready" -NoAuth).Code -eq 200 } 90 'Engine readiness'
        }
    }
}
