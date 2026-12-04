<#
.SYNOPSIS
    Reporting reference-data reconciliation runtime tests (Phase 3, X13 remaining risk 4 / Plan 1). Dot-sourced by
    Invoke-RuntimeTests.ps1.

.DESCRIPTION
    RR-00..RR-07 (RR-05 with -IncludeOutageTests):
      - reconciliation compares groups, accounts, years, periods and parties with the owning services;
      - damaged reference rows become Drift with kind Reference and readable details, the matching re-reads are requested
        automatically, and the next reconciliation is Matched;
      - a rename still in flight within the grace period is not drift;
      - a row missing in Reporting and an extra row are both reported (an extra row is not removed by a re-read);
      - Accounting Configuration down: the run fails, no drift is claimed;
      - ledger reconciliation unchanged: a tampered balance gives only a Balance difference;
      - permissions and isolation unchanged.

    Each run creates its own companies (USD) with the standard chart, FY2026 and a customer. Test-only rows are removed
    in finally. Passwords stay in variables and are never printed.

    Author: admin@nexroa.com
    Copyright: (c) 2026 NEXORA
#>

$rrTag = [guid]::NewGuid().ToString('N').Substring(0, 6)
$rr = @{}
$rrDb = 'nexora_reporting'
$rrApi = "$GatewayUrl/api/v1/reports/projections"
$rrChartApi = "$GatewayUrl/api/v1/accounts/chart"
$rrGroupExchange = 'Nexora.Contracts.IntegrationEvents.Accounting.AccountGroupChangedV1'
$rrGroupQueue = "nexora-reporting.$rrGroupExchange"

function Get-RrScalar([string] $Sql) { Get-SqlScalar $Sql $rrDb }

function New-RrUser([string] $Company, [string] $Name, [string[]] $Permissions) {
    $username = "rt.$rrTag.$Name"
    $r = Invoke-Api POST "$UserAdminUrl/api/v1/users" (@{ username = $username; email = "$username@rt.nexora.local"; firstName = 'RT'; lastName = $Name; organizationIds = @($Company); defaultOrganizationId = $Company } | ConvertTo-Json -Compress)
    Assert-Equal 201 $r.Code "create $username ($($r.Body))"
    $id = $r.Json.data.id
    Wait-Until { (Get-SqlScalar "select identity_status from useradmin.users where id = '$id';" 'nexora_useradmin') -eq 'Provisioned' } 60 "provisioning of $username"
    $role = (Invoke-Api POST "$UserAdminUrl/api/v1/roles" (@{ code = "RT_RR_$($rrTag)_$Name".ToUpper(); name = "RT reference reconcile $rrTag $Name" } | ConvertTo-Json -Compress)).Json.data
    Assert-Equal 200 (Invoke-Api PUT "$UserAdminUrl/api/v1/roles/$($role.id)/permissions" (@{ permissionKeys = @($Permissions); rowVersion = $role.rowVersion } | ConvertTo-Json -Compress)).Code "permissions of $Name"
    Assert-Equal 200 (Invoke-Api PUT "$UserAdminUrl/api/v1/users/$id/roles" (@{ organizationId = $Company; roleIds = @($role.id) } | ConvertTo-Json -Compress)).Code "role of $Name"
    $password = New-PolicyPassword
    Invoke-Sql "update identity.user_credentials set password_hash = '$(New-PasswordHashV3 $password)', must_change_password = false where user_id = '$id';" -Database 'nexora_identity' | Out-Null
    $login = Invoke-Login $username $password
    Assert-Equal 200 $login.Code "login of $username"
    [pscustomobject]@{ Id = $id; Username = $username; Token = $login.Json.data.accessToken }
}

function Invoke-RrAs($User, [string] $Method, [string] $Url, $Body = $null) {
    $json = if ($null -eq $Body) { $null } else { $Body | ConvertTo-Json -Compress -Depth 8 }
    Invoke-Api $Method $Url $json @{ Authorization = "Bearer $($User.Token)" } -NoAuth
}

function Get-RrGroup([string] $Code) { Get-SqlScalar "select id from acctcfg.account_groups where organization_id = '$($rr.Company)' and code = '$Code';" 'nexora_acct_config' }
function Get-RrAccount([string] $Code) { Get-SqlScalar "select id from acctcfg.ledger_accounts where organization_id = '$($rr.Company)' and code = '$Code';" 'nexora_acct_config' }
function Get-RrPending { Get-RrScalar "select (chart_sync_requested_at is not null)::text||'|'||(calendar_sync_requested_at is not null)::text||'|'||(party_sync_requested_at is not null)::text from reporting.reporting_companies where organization_id = '$($rr.Company)';" }

# Runs a manual reconciliation and returns @{ Id; Status; Detail (differences of the run) }.
function Invoke-RrReconcile([int] $Seconds = 90) {
    $r = Invoke-RrAs $rr.Clerk POST "$rrApi/reconcile"
    Assert-Equal 202 $r.Code "reconcile requested ($($r.Body))"
    $id = $r.Json.data.runId
    Wait-Until { (Get-RrScalar "select status from reporting.reconciliation_runs where id = '$id';") -in 'Matched', 'Drift', 'Failed' } $Seconds "reconciliation $id finished"
    $status = Get-RrScalar "select status from reporting.reconciliation_runs where id = '$id';"
    $detail = (Invoke-RrAs $rr.Viewer GET "$rrApi/reconciliation-runs/$($id)?pageSize=100").Json.data
    [pscustomobject]@{ Id = $id; Status = $status; Differences = @($detail.differences.items) }
}

# Reporting reference rows equal to the owning services (same comparison as the reconciliation, as one digest).
function Wait-RrInSync([int] $Seconds = 90) {
    Wait-Until { (Get-RrPending) -eq 'false|false|false' } $Seconds 'no re-read pending'
    $m = Invoke-RrReconcile
    Assert-Equal 'Matched' $m.Status "reference data equal to the owning services ($(@($m.Differences | ForEach-Object { $_.detail }) -join ' / '))"
}

# ---- Set-up --------------------------------------------------------------------------------------------------------
$rrTypes = @{}
foreach ($t in (Invoke-Api GET "$UserAdminUrl/api/v1/organization-unit-types").Json.data) { $rrTypes[$t.code] = $t.id }
$rrEnterprise = Get-SqlScalar "select id from useradmin.organization_units where parent_id is null;" 'nexora_useradmin'
$rr.Company = (Invoke-Api POST "$UserAdminUrl/api/v1/organizations" (@{ typeId = $rrTypes['COMPANY']; parentId = $rrEnterprise; code = "RT-RR-$rrTag"; name = "RT reference reconcile $rrTag"; baseCurrencyCode = 'USD' } | ConvertTo-Json -Compress)).Json.data.id
$rr.Other = (Invoke-Api POST "$UserAdminUrl/api/v1/organizations" (@{ typeId = $rrTypes['COMPANY']; parentId = $rrEnterprise; code = "RT-RR2-$rrTag"; name = "RT reference reconcile other $rrTag"; baseCurrencyCode = 'USD' } | ConvertTo-Json -Compress)).Json.data.id

Write-Host "`n[RR] Reporting reference-data reconciliation (Phase 3 X13 Plan 1)" -ForegroundColor Cyan

Invoke-TestCase 'RR-00' 'Set-up: company, standard chart, FY2026, customer, a posted journal; clerk (chart, parties, journals, reconcile), viewer, user of another company; Live; first reconciliation Matched with the reference keys counted' {
    Assert-True ([bool]$rr.Company -and [bool]$rr.Other) 'companies created'
    $rr.Clerk = New-RrUser $rr.Company 'clerk' @('accounts.coa.apply-template', 'accounts.coa.view', 'accounts.coa.create', 'accounts.coa.edit', 'accounts.year.view', 'accounts.year.create',
        'accounts.party.view', 'accounts.party.create', 'accounts.party.edit', 'accounts.journal.view', 'accounts.journal.create', 'accounts.journal.submit', 'accounts.journal.post',
        'reports.projection.view', 'reports.projection.rebuild')
    $rr.Viewer = New-RrUser $rr.Company 'viewer' @('reports.projection.view')
    $rr.Stranger = New-RrUser $rr.Other 'stranger' @('reports.projection.view', 'reports.projection.rebuild')
    Assert-Equal 200 (Invoke-RrAs $rr.Clerk POST "$rrChartApi/apply-template" @{ templateCode = 'STANDARD-IFRS' }).Code 'chart applied'
    Assert-Equal 201 (Invoke-RrAs $rr.Clerk POST "$GatewayUrl/api/v1/accounts/years" @{ code = 'FY2026'; startDate = '2026-01-01' }).Code 'FY2026 created'
    $rr.Bank = Get-RrAccount '1112'; $rr.Capital = Get-RrAccount '3100'; $rr.Receivable = Get-RrAccount '1121'
    $c = Invoke-RrAs $rr.Clerk POST "$GatewayUrl/api/v1/accounts/parties" @{ code = "C-$rrTag"; name = 'RT reconcile customer'; partyType = 'Customer'; creditDays = 30; receivableAccountId = $rr.Receivable; category = 'RETAIL' }
    Assert-Equal 201 $c.Code "customer ($($c.Body))"
    $rr.Customer = $c.Json.data.id
    $d = Invoke-RrAs $rr.Clerk POST "$GatewayUrl/api/v1/accounts/journals" ([ordered]@{ journalDate = '2026-01-10'; narration = "RT reconcile $rrTag"; lines = @(
        [ordered]@{ ledgerAccountId = $rr.Bank; debit = 500; credit = 0; description = 'RT' }, [ordered]@{ ledgerAccountId = $rr.Capital; debit = 0; credit = 500; description = 'RT' }) })
    Assert-Equal 201 $d.Code "journal ($($d.Body))"
    Assert-Equal 200 (Invoke-RrAs $rr.Clerk POST "$GatewayUrl/api/v1/accounts/journals/$($d.Json.data.id)/submit" @{ rowVersion = $d.Json.data.rowVersion }).Code 'submit'
    Wait-Until { (Invoke-RrAs $rr.Clerk GET "$GatewayUrl/api/v1/accounts/journals/$($d.Json.data.id)").Json.data.status -eq 'Approved' } 30 'automatic approval'
    Assert-Equal 200 (Invoke-RrAs $rr.Clerk POST "$GatewayUrl/api/v1/accounts/journals/$($d.Json.data.id)/post").Code 'post'
    Wait-Until { (Get-RrScalar "select status from reporting.reporting_companies where organization_id = '$($rr.Company)';") -eq 'Live' } 120 'company Live'
    Wait-Until { (Get-RrScalar "select count(*) from reporting.ledger_lines where organization_id = '$($rr.Company)';") -eq '2' } 60 'journal projected'
    Wait-RrInSync
    $groups = [int](Get-SqlScalar "select count(*) from acctcfg.account_groups where organization_id = '$($rr.Company)';" 'nexora_acct_config')
    $last = Get-RrScalar "select keys_compared from reporting.reconciliation_runs where organization_id = '$($rr.Company)' order by started_at desc limit 1;"
    Assert-True ([int]$last -gt $groups) "reference keys counted ($last keys, $groups groups)"
}

Invoke-TestCase 'RR-01' 'Damaged reference rows (account classification, group path, period name, party category) become Drift with four Reference differences and readable details; the chart, calendar and party re-reads are requested automatically' {
    $rr.Group = Get-RrGroup '1110'
    $rr.Period = Get-RrScalar "select id from reporting.financial_periods where organization_id = '$($rr.Company)' order by start_date limit 1;"
    Invoke-Sql ("update reporting.accounts set statement_classification_code = 'NON_CURRENT_ASSET' where id = '$($rr.Bank)'; update reporting.account_groups set path = '/damaged/' where id = '$($rr.Group)'; " +
        "update reporting.financial_periods set name = 'RR damaged' where id = '$($rr.Period)'; update reporting.parties set category = 'RR-DAMAGED' where id = '$($rr.Customer)';") -Database $rrDb | Out-Null
    $d = Invoke-RrReconcile
    Assert-Equal 'Drift' $d.Status 'drift detected'
    Assert-Equal 'Reference' ((@($d.Differences | ForEach-Object { $_.kind } | Sort-Object -Unique)) -join ',') 'only Reference differences'
    Assert-Equal 4 $d.Differences.Count "four differences ($(@($d.Differences | ForEach-Object { $_.detail }) -join ' / '))"
    $details = ($d.Differences | ForEach-Object { $_.detail }) -join ' | '
    foreach ($expected in 'Account 1112 (Bank) differs in classification', 'Group 1110', 'differs in path', 'differs in name', "Party C-$rrTag", 'differs in category') {
        Assert-True ($details -like "*$expected*") "detail mentions '$expected' ($details)"
    }
    $account = @($d.Differences | Where-Object { $_.detail -like 'Account 1112*' })[0]
    Assert-True ($account.account -like '1112*') "account shown by name ($($account.account))"
    Assert-True (@($d.Differences | Where-Object { $_.reportingDebit -ne 0 -or $_.engineDebit -ne 0 }).Count -eq 0) 'no amounts on reference differences'
    Assert-Equal 'Drift' (Invoke-RrAs $rr.Viewer GET "$rrApi/status").Json.data.reconciliationStatus 'company Drift'
    # Structured log fields (the rendered message quotes string values).
    Wait-Until { @((Get-ServiceLog 'reporting') | Where-Object { $_ -like "*Reporting reference drift*" -and $_ -like "*""RunId"":""$($d.Id)""*" -and $_ -like '*"Resyncs":"calendar, chart, parties"*' }).Count -ge 1 } 20 'chart, calendar and party re-reads requested'
}

Invoke-TestCase 'RR-02' 'After the automatic re-reads the reference rows equal the owning services; the next reconciliation is Matched and the company Matched' {
    Wait-RrInSync
    Assert-Equal 'CURRENT_ASSET' (Get-RrScalar "select statement_classification_code from reporting.accounts where id = '$($rr.Bank)';") 'classification repaired'
    Assert-Equal 'RETAIL' (Get-RrScalar "select category from reporting.parties where id = '$($rr.Customer)';") 'category repaired'
    Assert-Equal 'Matched' (Invoke-RrAs $rr.Viewer GET "$rrApi/status").Json.data.reconciliationStatus 'company Matched'
}

Invoke-TestCase 'RR-03' 'A rename still in flight (its event delivered during the grace period) is not drift' {
    $capture = "rt-capture-rr-$rrTag"
    Invoke-Mq PUT "/exchanges/nexora/$(ConvertTo-UriPart $rrGroupExchange)" @{ type = 'fanout'; durable = $true; auto_delete = $false } | Out-Null
    New-CaptureQueue $capture $rrGroupExchange
    $unbound = $false
    try {
        # Hold the event back from Reporting (its queue unbound; the capture queue still receives it).
        foreach ($b in @(Invoke-Mq GET "/exchanges/nexora/$(ConvertTo-UriPart $rrGroupExchange)/bindings/source" | ForEach-Object { $_ } | Where-Object { $_.destination -eq $rrGroupQueue })) {
            Invoke-Mq DELETE "/bindings/nexora/e/$(ConvertTo-UriPart $rrGroupExchange)/q/$(ConvertTo-UriPart $rrGroupQueue)/$(ConvertTo-UriPart $b.properties_key)" | Out-Null
        }
        $unbound = $true
        $id = Get-RrGroup '1120'
        $g = (Invoke-RrAs $rr.Clerk GET "$rrChartApi/groups/$id").Json.data
        Assert-Equal 200 (Invoke-RrAs $rr.Clerk PUT "$rrChartApi/groups/$id" @{ code = $g.code; name = "RR in flight $rrTag"; sortOrder = $g.sortOrder; rowVersion = $g.rowVersion }).Code 'group renamed'
        Wait-Until { $script:RrHeld = @(Get-CapturedMessages $capture | Where-Object { $_.Text -like "*$id*" }); $script:RrHeld.Count -ge 1 } 20 'event captured (not delivered to Reporting)'
        $r = Invoke-RrAs $rr.Clerk POST "$rrApi/reconcile"
        Assert-Equal 202 $r.Code 'reconcile requested'
        Wait-Until { (Get-RrScalar "select (claimed_at is not null)::text from reporting.reconciliation_runs where id = '$($r.Json.data.runId)';") -eq 'true' } 30 'run claimed (first comparison running)'
        Send-ToEventQueue $script:RrHeld[0] ([guid]::NewGuid().ToString()) $script:RrHeld[0].Text $rrGroupQueue
        Wait-Until { (Get-RrScalar "select status from reporting.reconciliation_runs where id = '$($r.Json.data.runId)';") -in 'Matched', 'Drift', 'Failed' } 60 'run finished'
        Assert-Equal 'Matched' (Get-RrScalar "select status from reporting.reconciliation_runs where id = '$($r.Json.data.runId)';") 'the rename applied within the grace period is not drift'
        Assert-Equal "RR in flight $rrTag" (Get-RrScalar "select name from reporting.account_groups where id = '$id';") 'rename applied'
    }
    finally {
        if ($unbound -and @(Invoke-Mq GET "/exchanges/nexora/$(ConvertTo-UriPart $rrGroupExchange)/bindings/source" | ForEach-Object { $_ } | Where-Object { $_.destination -eq $rrGroupQueue }).Count -eq 0) {
            Invoke-Mq POST "/bindings/nexora/e/$(ConvertTo-UriPart $rrGroupExchange)/q/$(ConvertTo-UriPart $rrGroupQueue)" @{ routing_key = $rrGroupExchange } | Out-Null
        }
        Remove-CaptureQueue $capture
    }
    Assert-Equal 1 @(Invoke-Mq GET "/exchanges/nexora/$(ConvertTo-UriPart $rrGroupExchange)/bindings/source" | ForEach-Object { $_ } | Where-Object { $_.destination -eq $rrGroupQueue }).Count 'Reporting queue bound again'
}

Invoke-TestCase 'RR-04' 'A party missing in Reporting and an extra party present only in Reporting are both reported; the re-read restores the missing one; the extra one stays reported until removed (a re-read never deletes)' {
    $s = Invoke-RrAs $rr.Clerk POST "$GatewayUrl/api/v1/accounts/parties" @{ code = "S-$rrTag"; name = 'RT reconcile second'; partyType = 'Customer'; creditDays = 10; receivableAccountId = $rr.Receivable }
    Assert-Equal 201 $s.Code "second party ($($s.Body))"
    $second = $s.Json.data.id
    Wait-Until { (Get-RrScalar "select count(*) from reporting.parties where id = '$second';") -eq '1' } 30 'second party projected'
    Wait-RrInSync
    $fake = [guid]::NewGuid().ToString()
    try {
        Invoke-Sql ("delete from reporting.parties where id = '$second'; insert into reporting.parties (id, organization_id, party_type, code, name, category, active, last_event_at) " +
            "values ('$fake', '$($rr.Company)', 'Customer', 'RR-FAKE-$rrTag', 'RR fake party', null, true, now());") -Database $rrDb | Out-Null
        $d = Invoke-RrReconcile
        Assert-Equal 'Drift' $d.Status 'drift'
        $details = ($d.Differences | ForEach-Object { $_.detail }) -join ' | '
        Assert-True ($details -like "*Party S-$rrTag (RT reconcile second) missing in Reporting*") "missing party reported ($details)"
        Assert-True ($details -like "*Party RR-FAKE-$rrTag (RR fake party) present in Reporting but not in the Accounting Engine*") "extra party reported ($details)"
        Wait-Until { (Get-RrScalar "select count(*) from reporting.parties where id = '$second';") -eq '1' } 60 'party re-read restored the missing party'
        $again = Invoke-RrReconcile
        Assert-Equal 'Drift' $again.Status 'the extra row is still reported'
        Assert-Equal 1 $again.Differences.Count 'only the extra row remains'
    }
    finally {
        Invoke-Sql "delete from reporting.parties where id = '$fake';" -Database $rrDb | Out-Null
    }
    Wait-RrInSync
}

Invoke-TestCase 'RR-06' 'Ledger reconciliation unchanged: a tampered balance gives only a Balance difference (no Reference noise); a rebuild repairs it; Matched' {
    Invoke-Sql "update reporting.period_balances set debit_total = debit_total + 1 where organization_id = '$($rr.Company)' and ledger_account_id = '$($rr.Bank)';" -Database $rrDb | Out-Null
    $d = Invoke-RrReconcile
    Assert-Equal 'Drift' $d.Status 'drift'
    Assert-Equal 'Balance' ((@($d.Differences | ForEach-Object { $_.kind } | Sort-Object -Unique)) -join ',') 'only a Balance difference'
    $b = Invoke-RrAs $rr.Clerk POST "$rrApi/rebuild" @{ reason = 'RT repair of a tampered balance' }
    Assert-Equal 202 $b.Code "rebuild requested ($($b.Body))"
    Wait-Until { (Get-RrScalar "select status from reporting.rebuild_runs where id = '$($b.Json.data.runId)';") -in 'Completed', 'Failed' } 120 'rebuild finished'
    Assert-Equal 'Completed' (Get-RrScalar "select status from reporting.rebuild_runs where id = '$($b.Json.data.runId)';") 'rebuild completed'
    Wait-RrInSync
}

Invoke-TestCase 'RR-07' 'Permissions and isolation unchanged: a viewer cannot reconcile (403); another company cannot open this company''s run (404) nor list it' {
    Assert-Equal 403 (Invoke-RrAs $rr.Viewer POST "$rrApi/reconcile").Code 'viewer cannot reconcile'
    $mine = Get-RrScalar "select id from reporting.reconciliation_runs where organization_id = '$($rr.Company)' order by started_at desc limit 1;"
    Assert-Equal 404 (Invoke-RrAs $rr.Stranger GET "$rrApi/reconciliation-runs/$mine").Code 'another company cannot open the run'
    Assert-Equal 0 @((Invoke-RrAs $rr.Stranger GET "$rrApi/reconciliation-runs").Json.data.items | Where-Object { $_.id -eq $mine }).Count 'another company does not list it'
}

if ($IncludeOutageTests) {
    Invoke-TestCase 'RR-05' 'Outage: Accounting Configuration stopped during a reconciliation -> run Failed with the reason, no drift claimed (status stays Matched); after the restart the reconciliation is Matched' {
        $stopped = $false
        try {
            Stop-TestService $script:acctCfgService
            $stopped = $true
            Wait-Until { -not (Test-NexoraPortInUse 7152) } 30 'Accounting Configuration stopped'
            $d = Invoke-RrReconcile
            Assert-Equal 'Failed' $d.Status 'run failed'
            Assert-True ((Get-RrScalar "select message from reporting.reconciliation_runs where id = '$($d.Id)';") -like '*Accounting Configuration*') 'reason recorded'
            Assert-Equal 'Matched' (Invoke-RrAs $rr.Viewer GET "$rrApi/status").Json.data.reconciliationStatus 'no drift claimed'
        }
        finally {
            if ($stopped) {
                $script:acctCfgService = Start-TestService 'acctcfg' (Join-Path $NexoraApiRoot 'src\Services\AccountingConfig\Nexora.AccountingConfig.Api') 7151 $testRetries
                Wait-Until { (Invoke-Api GET "$AcctCfgUrl/health/ready" -NoAuth).Code -eq 200 } 90 'Accounting Configuration readiness after restart'
            }
        }
        Wait-RrInSync
    }
}
