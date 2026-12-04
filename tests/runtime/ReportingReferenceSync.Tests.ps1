<#
.SYNOPSIS
    Reporting reference-data synchronisation runtime tests (Phase 3, C2 follow-up X13). Dot-sourced by Invoke-RuntimeTests.ps1.

.DESCRIPTION
    RS-00..RS-15 (RS-15: C3 E5 security check; RS-09 / RS-10: X13 Plan 2 lock order; RS-11..RS-14: X13 Plan 3 organisation re-sync, RS-14 with -IncludeOutageTests):
      - concurrent chart changes never dead-letter and end equal to Accounting Configuration;
      - a chart / calendar change made while a re-read is running (Development-only Reporting:Testing:SyncPauseSeconds,
        Reporting restarted with it for RS-02) keeps its sync request and is re-read (Fix A);
      - duplicate deliveries are applied once; an outdated event requests a re-read that repairs the row (Fix B);
      - a reference event that keeps failing is dead-lettered and, replayed through the dead-letter endpoint, applied;
      - a full re-read repairs damaged groups, accounts, periods and parties;
      - the sync pause is refused outside Development (RS-07);
      - RS-08: every Reporting dead letter older than this suite (the 126 C1-era chart events of 2026-11-26) is replayed
        through the dead-letter endpoint; afterwards no Reporting dead letter remains and every affected company's
        reference data equals the owning services.

    Each run creates its own company (USD) with the standard chart, FY2026 and a customer. Test-only database objects
    (the RS-04 trigger) are removed in finally. Passwords stay in variables and are never printed.

    Author: admin@nexroa.com
    Copyright: (c) 2026 NEXORA
#>

$rsTag = [guid]::NewGuid().ToString('N').Substring(0, 6)
$rs = @{}
$rsDb = 'nexora_reporting'
$rsSuiteStart = (Get-Date).ToUniversalTime()
$rsGroupExchange = 'Nexora.Contracts.IntegrationEvents.Accounting.AccountGroupChangedV1'
$rsGroupQueue = "nexora-reporting.$rsGroupExchange"
$rsChartApi = "$GatewayUrl/api/v1/accounts/chart"
$rsReportingProject = Join-Path $NexoraApiRoot 'src\Services\Reporting\Nexora.Reporting.Api'

function Get-RsScalar([string] $Sql) { Get-SqlScalar $Sql $rsDb }

function New-RsUser([string] $Name, [string[]] $Permissions) {
    $username = "rt.$rsTag.$Name"
    $r = Invoke-Api POST "$UserAdminUrl/api/v1/users" (@{ username = $username; email = "$username@rt.nexora.local"; firstName = 'RT'; lastName = $Name; organizationIds = @($rs.Company); defaultOrganizationId = $rs.Company } | ConvertTo-Json -Compress)
    Assert-Equal 201 $r.Code "create $username ($($r.Body))"
    $id = $r.Json.data.id
    Wait-Until { (Get-SqlScalar "select identity_status from useradmin.users where id = '$id';" 'nexora_useradmin') -eq 'Provisioned' } 60 "provisioning of $username"
    $role = (Invoke-Api POST "$UserAdminUrl/api/v1/roles" (@{ code = "RT_RS_$($rsTag)_$Name".ToUpper(); name = "RT reference sync $rsTag $Name" } | ConvertTo-Json -Compress)).Json.data
    Assert-Equal 200 (Invoke-Api PUT "$UserAdminUrl/api/v1/roles/$($role.id)/permissions" (@{ permissionKeys = @($Permissions); rowVersion = $role.rowVersion } | ConvertTo-Json -Compress)).Code "permissions of $Name"
    Assert-Equal 200 (Invoke-Api PUT "$UserAdminUrl/api/v1/users/$id/roles" (@{ organizationId = $rs.Company; roleIds = @($role.id) } | ConvertTo-Json -Compress)).Code "role of $Name"
    $password = New-PolicyPassword
    Invoke-Sql "update identity.user_credentials set password_hash = '$(New-PasswordHashV3 $password)', must_change_password = false where user_id = '$id';" -Database 'nexora_identity' | Out-Null
    $login = Invoke-Login $username $password
    Assert-Equal 200 $login.Code "login of $username"
    [pscustomobject]@{ Id = $id; Username = $username; Token = $login.Json.data.accessToken }
}

function Invoke-RsAs($User, [string] $Method, [string] $Url, $Body = $null) {
    $json = if ($null -eq $Body) { $null } else { $Body | ConvertTo-Json -Compress -Depth 8 }
    Invoke-Api $Method $Url $json @{ Authorization = "Bearer $($User.Token)" } -NoAuth
}

# Sends several requests at the same moment (HttpClient tasks); returns the status codes.
# Windows PowerShell 5.1 does not load System.Net.Http by default.
Add-Type -AssemblyName System.Net.Http
function Invoke-RsParallel($User, [object[]] $Requests) {
    $client = New-Object System.Net.Http.HttpClient
    try {
        $client.DefaultRequestHeaders.Authorization = New-Object System.Net.Http.Headers.AuthenticationHeaderValue('Bearer', $User.Token)
        $tasks = foreach ($r in $Requests) {
            $content = New-Object System.Net.Http.StringContent(($r.Body | ConvertTo-Json -Compress -Depth 8), [Text.Encoding]::UTF8, 'application/json')
            $message = New-Object System.Net.Http.HttpRequestMessage((New-Object System.Net.Http.HttpMethod($r.Method)), $r.Url)
            $message.Content = $content
            $client.SendAsync($message)
        }
        [System.Threading.Tasks.Task]::WaitAll([System.Threading.Tasks.Task[]]@($tasks))
        # Status codes; a failed request also writes its answer to the console (diagnosis).
        @($tasks | ForEach-Object {
            $code = [int]$_.Result.StatusCode
            if ($code -ge 400) { Write-Host "      $code $($_.Result.RequestMessage.Method) $($_.Result.RequestMessage.RequestUri.AbsolutePath): $($_.Result.Content.ReadAsStringAsync().Result)" -ForegroundColor DarkYellow }
            $code
        })
    }
    finally { $client.Dispose() }
}

function Get-RsGroup([string] $Code) { Get-SqlScalar "select id from acctcfg.account_groups where organization_id = '$($rs.Company)' and code = '$Code';" 'nexora_acct_config' }
function Get-RsAccount([string] $Code) { Get-SqlScalar "select id from acctcfg.ledger_accounts where organization_id = '$($rs.Company)' and code = '$Code';" 'nexora_acct_config' }

# Reference data of one company as comparable digests (Reporting vs owning services): groups, accounts, years, periods, parties.
function Get-RsReferenceDigest([string] $Company, [switch] $Source) {
    $g = "md5(coalesce(string_agg(id::text||'|'||code||'|'||name||'|'||coalesce(parent_id::text,'')||'|'||account_type_code||'|'||path||'|'||depth||'|'||active::text, ',' order by id),''))"
    $a = "md5(coalesce(string_agg(id::text||'|'||group_id::text||'|'||code||'|'||name||'|'||account_type_code||'|'||normal_balance||'|'||statement_classification_code||'|'||cash_flow_category||'|'||coalesce(control_kind,'')||'|'||is_contra::text||'|'||is_posting_allowed::text||'|'||is_opening_difference::text||'|'||is_retained_earnings::text||'|'||active::text, ',' order by id),''))"
    $y = "md5(coalesce(string_agg(id::text||'|'||code||'|'||start_date||'|'||end_date||'|'||status, ',' order by id),''))"
    $p = "md5(coalesce(string_agg(id::text||'|'||year_id::text||'|'||number||'|'||name||'|'||start_date||'|'||end_date||'|'||status, ',' order by id),''))"
    $pt = "md5(coalesce(string_agg(id::text||'|'||code||'|'||name||'|'||party_type||'|'||coalesce(category,'')||'|'||active::text, ',' order by id),''))"
    if ($Source) {
        $cfg = Get-SqlScalar (("select (select $g from acctcfg.account_groups where organization_id = '{0}')||'#'||(select $a from acctcfg.ledger_accounts where organization_id = '{0}')||'#'||" +
            "(select $y from acctcfg.financial_years where organization_id = '{0}')||'#'||(select $p from acctcfg.financial_periods where organization_id = '{0}')") -f $Company) 'nexora_acct_config'
        return "$cfg#$(Get-SqlScalar ("select $pt from engine.parties where organization_id = '{0}'" -f $Company) 'nexora_acct_engine')"
    }
    Get-RsScalar (("select (select $g from reporting.account_groups where organization_id = '{0}')||'#'||(select $a from reporting.accounts where organization_id = '{0}')||'#'||" +
        "(select $y from reporting.financial_years where organization_id = '{0}')||'#'||(select $p from reporting.financial_periods where organization_id = '{0}')||'#'||" +
        "(select $pt from reporting.parties where organization_id = '{0}')") -f $Company)
}
function Get-RsPending([string] $Company) { Get-RsScalar "select (chart_sync_requested_at is not null)::text||'|'||(calendar_sync_requested_at is not null)::text||'|'||(party_sync_requested_at is not null)::text from reporting.reporting_companies where organization_id = '$Company';" }
function Wait-RsInSync([string] $Company = $rs.Company, [int] $Seconds = 60) {
    Wait-Until { (Get-RsPending $Company) -eq 'false|false|false' -and (Get-RsReferenceDigest $Company) -eq (Get-RsReferenceDigest $Company -Source) } $Seconds "reference data of $Company equal to the owning services, no sync pending"
}
function Get-RsDeadLetters([string] $Company) { [int](Get-RsScalar "select count(*) from wolverine.wolverine_dead_letters where encode(body, 'escape') like '%""organizationId"":""$Company""%';") }

function Restart-RsReporting([hashtable] $Settings) {
    Stop-TestService $script:reportingService
    Wait-Until { -not (Test-NexoraPortInUse 7181) } 30 'Reporting stopped'
    $script:reportingService = Start-TestService 'reporting' $rsReportingProject 7181 $Settings
    Wait-Until { (Invoke-Api GET "$ReportingUrl/health/ready" -NoAuth).Code -eq 200 } 90 'Reporting readiness'
}

function Rename-RsGroup([string] $GroupId, [string] $Name) {
    $g = (Invoke-RsAs $rs.Chart GET "$rsChartApi/groups/$GroupId").Json.data
    $r = Invoke-RsAs $rs.Chart PUT "$rsChartApi/groups/$GroupId" @{ code = $g.code; name = $Name; sortOrder = $g.sortOrder; rowVersion = $g.rowVersion }
    Assert-Equal 200 $r.Code "rename group ($($r.Body))"
}

# ---- Set-up --------------------------------------------------------------------------------------------------------
$rsTypes = @{}
foreach ($t in (Invoke-Api GET "$UserAdminUrl/api/v1/organization-unit-types").Json.data) { $rsTypes[$t.code] = $t.id }
$rsEnterprise = Get-SqlScalar "select id from useradmin.organization_units where parent_id is null;" 'nexora_useradmin'
$rs.Company = (Invoke-Api POST "$UserAdminUrl/api/v1/organizations" (@{ typeId = $rsTypes['COMPANY']; parentId = $rsEnterprise; code = "RT-RS-$rsTag"; name = "RT reference sync $rsTag"; baseCurrencyCode = 'USD' } | ConvertTo-Json -Compress)).Json.data.id

Write-Host "`n[RS] Reporting reference-data synchronisation (Phase 3 C2 follow-up X13)" -ForegroundColor Cyan

Invoke-TestCase 'RS-00' 'Set-up: company, standard chart, FY2026, customer; Live and reference data equal to the owning services; no dead letter for the company' {
    Assert-True ([bool]$rs.Company) 'company created'
    $rs.Chart = New-RsUser 'chart' @('accounts.coa.apply-template', 'accounts.coa.view', 'accounts.coa.create', 'accounts.coa.edit', 'accounts.year.view', 'accounts.year.create', 'accounts.party.view', 'accounts.party.create', 'accounts.party.edit')
    Assert-Equal 200 (Invoke-RsAs $rs.Chart POST "$rsChartApi/apply-template" @{ templateCode = 'STANDARD-IFRS' }).Code 'chart applied'
    Assert-Equal 201 (Invoke-RsAs $rs.Chart POST "$GatewayUrl/api/v1/accounts/years" @{ code = 'FY2026'; startDate = '2026-01-01' }).Code 'FY2026 created'
    $rs.CurrentAssets = Get-RsGroup '1100'   # has sub-groups only: new groups go here
    $rs.CashGroup = Get-RsGroup '1110'       # has accounts only: new accounts go here
    $rs.Receivable = Get-RsAccount '1121'
    $c = Invoke-RsAs $rs.Chart POST "$GatewayUrl/api/v1/accounts/parties" @{ code = "C-$rsTag"; name = 'RT reference customer'; partyType = 'Customer'; creditDays = 30; receivableAccountId = $rs.Receivable; category = 'RETAIL' }
    Assert-Equal 201 $c.Code "customer ($($c.Body))"
    $rs.Customer = $c.Json.data.id
    Wait-Until { (Get-RsScalar "select status from reporting.reporting_companies where organization_id = '$($rs.Company)';") -eq 'Live' } 120 'company Live'
    Wait-RsInSync
    Assert-Equal 0 (Get-RsDeadLetters $rs.Company) 'no dead letter for the company'
}

Invoke-TestCase 'RS-01' 'Concurrent chart burst: 5 new groups, 5 new accounts and 5 group renames sent at the same moment are all applied; no dead letter; groups (path, depth), accounts, years, periods and parties equal the source; no sync request left' {
    $renames = @('1120', '1130', '1140', '1500', '1510') | ForEach-Object { $id = Get-RsGroup $_; $g = (Invoke-RsAs $rs.Chart GET "$rsChartApi/groups/$id").Json.data; @{ Id = $id; G = $g } }
    $requests = @()
    foreach ($i in 1..5) { $requests += @{ Method = 'POST'; Url = "$rsChartApi/groups"; Body = @{ parentId = $rs.CurrentAssets; code = "rs-$rsTag-g$i"; name = "RS burst group $i"; sortOrder = 50 + $i } } }
    foreach ($i in 1..5) { $requests += @{ Method = 'POST'; Url = "$rsChartApi/accounts"; Body = [ordered]@{ groupId = $rs.CashGroup; code = "rs-$rsTag-a$i"; name = "RS burst account $i"; description = $null; isContra = $false; statementClassificationCode = 'CURRENT_ASSET'; cashFlowCategory = $null; isPostingAllowed = $true; controlKind = $null; sortOrder = 60 + $i } } }
    foreach ($r in $renames) { $requests += @{ Method = 'PUT'; Url = "$rsChartApi/groups/$($r.Id)"; Body = @{ code = $r.G.code; name = "$($r.G.name) RS"; sortOrder = $r.G.sortOrder; rowVersion = $r.G.rowVersion } } }
    $codes = Invoke-RsParallel $rs.Chart $requests
    Assert-Equal '200,200,200,200,200,201,201,201,201,201,201,201,201,201,201' (($codes | Sort-Object) -join ',') "all 15 changes accepted ($($codes -join ','))"
    Wait-RsInSync -Seconds 90
    Assert-Equal '5' (Get-RsScalar "select count(*) from reporting.account_groups where organization_id = '$($rs.Company)' and code like 'rs-$rsTag-g%' and path <> '' and depth = 2;") 'new groups with path and depth'
    Assert-Equal 0 (Get-RsDeadLetters $rs.Company) 'no dead letter'
}

Invoke-TestCase 'RS-02' 'Change during an in-flight re-read (Development sync pause): a group and a financial year created while a chart re-read holds the company row keep their sync requests and are re-read afterwards (path / depth, the new year''s periods); nothing pending, equal to the source' {
    $paused = $reportingSettings.Clone()
    $paused['Reporting__Testing__SyncPauseSeconds'] = '10'
    Restart-RsReporting $paused
    try {
        Wait-RsInSync
        # 1. a chart re-read starts (a new account requests it) and pauses after reading the chart, holding the row lock
        $acc = [ordered]@{ groupId = $rs.CashGroup; code = "rs-$rsTag-p1"; name = 'RS pause trigger'; description = $null; isContra = $false; statementClassificationCode = 'CURRENT_ASSET'; cashFlowCategory = $null; isPostingAllowed = $true; controlKind = $null; sortOrder = 90 }
        Assert-Equal 201 (Invoke-RsAs $rs.Chart POST "$rsChartApi/accounts" $acc).Code 'trigger account'
        Wait-Until { @((Get-ServiceLog 'reporting') -match "Reporting company $($rs.Company): Development test pause").Count -ge 1 } 30 're-read read the chart and paused'
        # 2. while it is paused: a new group (chart) and a new year (calendar)
        $g = Invoke-RsAs $rs.Chart POST "$rsChartApi/groups" @{ parentId = $rs.CurrentAssets; code = "rs-$rsTag-late"; name = 'RS group created during the re-read'; sortOrder = 99 }
        Assert-Equal 201 $g.Code "group during the pause ($($g.Body))"
        Assert-Equal 201 (Invoke-RsAs $rs.Chart POST "$GatewayUrl/api/v1/accounts/years" @{ code = 'FY2027'; startDate = '2027-01-01' }).Code 'FY2027 during the pause'
        $late = $g.Json.data.id
        # 3. the requests survive the paused re-read and a second re-read completes the data
        Wait-Until { (Get-RsScalar "select (path <> '' and depth = 2)::text from reporting.account_groups where id = '$late';") -eq 'true' } 90 'late group re-read (path and depth)'
        Wait-Until { (Get-RsScalar "select count(*) from reporting.financial_periods p join reporting.financial_years y on y.id = p.year_id where y.organization_id = '$($rs.Company)' and y.code = 'FY2027';") -eq '12' } 90 'FY2027 periods loaded'
        Wait-RsInSync -Seconds 90
        Assert-Equal 0 (Get-RsDeadLetters $rs.Company) 'no dead letter'
    }
    finally {
        Restart-RsReporting $reportingSettings
    }
}

Invoke-TestCase 'RS-03' 'Retries and duplicates: one AccountGroupChangedV1 delivered 5 times (same event id, new message ids) is processed once; once more with a new event id it is applied without change; no dead letter' {
    $capture = "rt-capture-rs-$rsTag"
    Invoke-Mq PUT "/exchanges/nexora/$(ConvertTo-UriPart $rsGroupExchange)" @{ type = 'fanout'; durable = $true; auto_delete = $false } | Out-Null
    New-CaptureQueue $capture $rsGroupExchange
    try {
        $id = Get-RsGroup '1130'
        Rename-RsGroup $id "RS duplicates $rsTag"
        Wait-Until { $script:RsCaptured = @(Get-CapturedMessages $capture | Where-Object { $_.Text -like "*$id*" }); $script:RsCaptured.Count -ge 1 } 20 'captured AccountGroupChangedV1'
        Wait-RsInSync
        $eventId = ($script:RsCaptured[0].Text | ConvertFrom-Json).eventId
        foreach ($i in 1..5) { Send-ToEventQueue $script:RsCaptured[0] ([guid]::NewGuid().ToString()) $script:RsCaptured[0].Text $rsGroupQueue }
        $fresh = $script:RsCaptured[0].Text | ConvertFrom-Json
        $fresh.eventId = [guid]::NewGuid().ToString()
        Send-ToEventQueue $script:RsCaptured[0] ([guid]::NewGuid().ToString()) ($fresh | ConvertTo-Json -Compress -Depth 8) $rsGroupQueue
        Wait-Until { (Get-RsScalar "select count(*) from reporting.processed_integration_events where event_id = '$($fresh.eventId)';") -eq '1' } 30 'new event id processed'
        Assert-Equal '1' (Get-RsScalar "select count(*) from reporting.processed_integration_events where event_id = '$eventId';") 'same event id processed once'
        Wait-RsInSync
        Assert-Equal 0 (Get-RsDeadLetters $rs.Company) 'no dead letter'
    }
    finally { Remove-CaptureQueue $capture }
}

Invoke-TestCase 'RS-04' 'Dead letter and recovery: a group rename that keeps failing (test-only trigger) is dead-lettered and visible; after the cause is removed, replay through the dead-letter endpoint applies it once; equal to the source' {
    $id = Get-RsGroup '1140'
    $fn = "rt_rs_fail_$rsTag"
    Invoke-Sql "create function reporting.$fn() returns trigger language plpgsql as `$`$ begin raise exception 'RS-04 test failure'; end `$`$; create trigger $fn before update on reporting.account_groups for each row when (new.id = '$id') execute function reporting.$fn();" -Database $rsDb | Out-Null
    $dropped = $false
    try {
        Rename-RsGroup $id "RS replayed $rsTag"
        Wait-Until { $script:RsDead = Get-RsScalar "select id from wolverine.wolverine_dead_letters where message_type = '$rsGroupExchange' and encode(body, 'escape') like '%$id%' order by failed_at desc limit 1;"; [bool]$script:RsDead } 60 'rename dead-lettered'
        Assert-True ((Get-RsScalar "select name from reporting.account_groups where id = '$id';") -ne "RS replayed $rsTag") 'not applied while failing'
        $listed = @((Invoke-Api GET "$ReportingUrl/api/v1/admin/dead-letters?limit=200").Json.data | Where-Object { $_.id -eq $script:RsDead })
        Assert-Equal 1 $listed.Count 'dead letter listed by the endpoint'
        Invoke-Sql "drop trigger $fn on reporting.account_groups; drop function reporting.$fn();" -Database $rsDb | Out-Null
        $dropped = $true
        Assert-Equal 202 (Invoke-Api POST "$ReportingUrl/api/v1/admin/dead-letters/$($script:RsDead)/replay").Code 'replay accepted'
        Wait-Until { (Get-RsScalar "select count(*) from wolverine.wolverine_dead_letters where id = '$($script:RsDead)';") -eq '0' } 60 'dead letter removed after the replay'
        Assert-Equal '1' (Get-RsScalar "select replay_count from wolverine.wolverine_dead_letter_history where id = '$($script:RsDead)';") 'replay recorded'
        Wait-Until { (Get-RsScalar "select name from reporting.account_groups where id = '$id';") -eq "RS replayed $rsTag" } 30 'replayed rename applied'
        Wait-RsInSync
        Assert-Equal 0 (Get-RsDeadLetters $rs.Company) 'no dead letter left'
    }
    finally {
        if (-not $dropped) { Invoke-Sql "drop trigger if exists $fn on reporting.account_groups; drop function if exists reporting.$fn();" -Database $rsDb -AllowFailure | Out-Null }
    }
}

Invoke-TestCase 'RS-05' 'Outdated event (out of order / clock skew): an older name-only PartyUpdatedV1 - which before Fix B requested nothing - is rejected and requests a party re-read, which repairs a wrong row value' {
    $partyExchange = 'Nexora.Contracts.IntegrationEvents.Accounting.PartyUpdatedV1'
    $capture = "rt-capture-rs5-$rsTag"
    Invoke-Mq PUT "/exchanges/nexora/$(ConvertTo-UriPart $partyExchange)" @{ type = 'fanout'; durable = $true; auto_delete = $false } | Out-Null
    New-CaptureQueue $capture $partyExchange
    try {
        $p = (Invoke-RsAs $rs.Chart GET "$GatewayUrl/api/v1/accounts/parties/$($rs.Customer)").Json.data
        $body = @{ party = @{ code = $p.code; name = "RS current $rsTag"; partyType = 'Customer'; creditDays = 30; receivableAccountId = $rs.Receivable; category = 'RETAIL' }; rowVersion = $p.rowVersion }
        Assert-Equal 200 (Invoke-RsAs $rs.Chart PUT "$GatewayUrl/api/v1/accounts/parties/$($rs.Customer)" $body).Code 'party renamed (name only)'
        Wait-Until { $script:RsCaptured = @(Get-CapturedMessages $capture | Where-Object { $_.Text -like "*$($rs.Customer)*" }); $script:RsCaptured.Count -ge 1 } 20 'captured PartyUpdatedV1'
        Wait-RsInSync
        Assert-True ((($script:RsCaptured[0].Text | ConvertFrom-Json).changedFields | Where-Object { $_ -notin 'name', 'code' }).Count -eq 0) 'the captured event changed the name only'
        # A wrong value in the store (its applied time unchanged), then an outdated event for the same party.
        Invoke-Sql "update reporting.parties set name = 'RS wrong value' where id = '$($rs.Customer)';" -Database $rsDb | Out-Null
        $stale = $script:RsCaptured[0].Text | ConvertFrom-Json
        $stale.eventId = [guid]::NewGuid().ToString()
        $stale.occurredAt = (Get-Date).ToUniversalTime().AddDays(-1).ToString('o')
        $stale.name = 'RS stale name'
        Send-ToEventQueue $script:RsCaptured[0] ([guid]::NewGuid().ToString()) ($stale | ConvertTo-Json -Compress -Depth 8) "nexora-reporting.$partyExchange"
        Wait-Until { (Get-RsScalar "select count(*) from reporting.processed_integration_events where event_id = '$($stale.eventId)';") -eq '1' } 30 'outdated event processed'
        Wait-Until { (Get-RsScalar "select name from reporting.parties where id = '$($rs.Customer)';") -eq "RS current $rsTag" } 60 'party re-read repaired the row (stale name not applied)'
        Wait-RsInSync
    }
    finally { Remove-CaptureQueue $capture }
}

Invoke-TestCase 'RS-06' 'Full re-read repair: damaged group path / depth, account classification, period name and party category are restored by chart, calendar and party re-reads; the requests are cleared' {
    $g = Get-RsGroup '1110'; $a = Get-RsAccount '1112'
    $period = Get-RsScalar "select id from reporting.financial_periods where organization_id = '$($rs.Company)' order by start_date limit 1;"
    Invoke-Sql ("update reporting.account_groups set path = '', depth = 0 where id = '$g'; update reporting.accounts set statement_classification_code = 'NON_CURRENT_ASSET' where id = '$a'; " +
        "update reporting.financial_periods set name = 'RS damaged' where id = '$period'; update reporting.parties set category = 'RS-DAMAGED' where id = '$($rs.Customer)';") -Database $rsDb | Out-Null
    Assert-True ((Get-RsReferenceDigest $rs.Company) -ne (Get-RsReferenceDigest $rs.Company -Source)) 'store damaged'
    # Re-reads requested the way the consumers request them (a newer request time).
    Invoke-Sql "update reporting.reporting_companies set chart_sync_requested_at = now(), calendar_sync_requested_at = now(), party_sync_requested_at = now() where organization_id = '$($rs.Company)';" -Database $rsDb | Out-Null
    Wait-RsInSync -Seconds 60
}

Invoke-TestCase 'RS-07' 'Test seam: Reporting:Testing:SyncPauseSeconds set outside the Development environment refuses to start with a clear message' {
    $started = $null
    try {
        $started = Start-TestService 'reporting-prod-sync-seam' $rsReportingProject 7189 @{
            ASPNETCORE_ENVIRONMENT = 'Production'; Reporting__Testing__SyncPauseSeconds = '5'
            Kestrel__Endpoints__Http__Url = 'http://localhost:7189'; Kestrel__Endpoints__Grpc__Url = 'http://localhost:7190'
        }
        throw 'The Reporting service started in Production with the sync pause set.'
    }
    catch {
        Assert-True ("$_" -like '*exited during startup*') "the service refused to start ($_)"
    }
    finally { if ($started) { Stop-TestService $started } }
    $log = ((Get-ServiceLog 'reporting-prod-sync-seam') + (Get-Content (Join-Path $TestRunDir 'reporting-prod-sync-seam.log.err') -ErrorAction SilentlyContinue)) -join "`n"
    Assert-True ($log -like '*SyncPauseSeconds is a Development-only test setting*') 'clear refusal message in the log'
}

function Get-RsDeadlocks { @((Get-ServiceLog 'reporting') | Where-Object { $_ -match 'deadlock detected|40P01' }).Count }

Invoke-TestCase 'RS-09' 'Lock order (X13 Plan 2): renames of EXISTING groups and accounts while a re-read is paused holding the company row (the former deadlock scenario) wait for the re-read and are applied; no deadlock, no dead letter, equal to the source' {
    $paused = $reportingSettings.Clone()
    $paused['Reporting__Testing__SyncPauseSeconds'] = '10'
    Restart-RsReporting $paused
    try {
        Wait-RsInSync
        $acc = [ordered]@{ groupId = $rs.CashGroup; code = "rs-$rsTag-p9"; name = 'RS lock-order trigger'; description = $null; isContra = $false; statementClassificationCode = 'CURRENT_ASSET'; cashFlowCategory = $null; isPostingAllowed = $true; controlKind = $null; sortOrder = 91 }
        Assert-Equal 201 (Invoke-RsAs $rs.Chart POST "$rsChartApi/accounts" $acc).Code 'trigger account (requests a re-read)'
        Wait-Until { @((Get-ServiceLog 'reporting') -match "Reporting company $($rs.Company): Development test pause").Count -ge 1 } 30 're-read read the chart and paused'
        # The re-read will rewrite these rows when it commits; the events change the same rows meanwhile.
        $requests = @()
        foreach ($code in '1120', '1130', '1140') {
            $id = Get-RsGroup $code; $g = (Invoke-RsAs $rs.Chart GET "$rsChartApi/groups/$id").Json.data
            $requests += @{ Method = 'PUT'; Url = "$rsChartApi/groups/$id"; Body = @{ code = $g.code; name = "$($g.name) L9"; sortOrder = $g.sortOrder; rowVersion = $g.rowVersion } }
        }
        foreach ($code in '1111', '1112') {
            $id = Get-RsAccount $code; $a = (Invoke-RsAs $rs.Chart GET "$rsChartApi/accounts/$id").Json.data
            $fields = [ordered]@{ groupId = $a.groupId; code = $a.code; name = "$($a.name) L9"; description = $a.description; isContra = $a.isContra; statementClassificationCode = $a.statementClassificationCode
                cashFlowCategory = $a.cashFlowCategory; isPostingAllowed = $a.isPostingAllowed; controlKind = $a.controlKind; sortOrder = $a.sortOrder }
            $requests += @{ Method = 'PUT'; Url = "$rsChartApi/accounts/$id"; Body = @{ account = $fields; rowVersion = $a.rowVersion } }
        }
        $codes = Invoke-RsParallel $rs.Chart $requests
        Assert-Equal '200,200,200,200,200' (($codes | Sort-Object) -join ',') "renames accepted ($($codes -join ','))"
        Wait-RsInSync -Seconds 120
        Assert-Equal '5' (Get-RsScalar "select (select count(*) from reporting.account_groups where organization_id = '$($rs.Company)' and name like '% L9') + (select count(*) from reporting.accounts where organization_id = '$($rs.Company)' and name like '% L9');") 'renames applied'
        Assert-Equal 0 (Get-RsDeadlocks) 'no deadlock in the Reporting log'
        Assert-Equal 0 (Get-RsDeadLetters $rs.Company) 'no dead letter'
    }
    finally {
        Restart-RsReporting $reportingSettings
    }
}

Invoke-TestCase 'RS-10' 'Lock order under load: two rounds of 20 chart changes sent at the same moment (renames of existing rows and new rows) while re-reads run; no deadlock, no dead letter, equal to the source' {
    # Directly to Accounting Configuration: 40 changes in seconds would hit the gateway's per-user rate limit (429), which is not under test here.
    $rsDirectChartApi = "$AcctCfgUrl/api/v1/accounts/chart"
    foreach ($round in 1, 2) {
        $requests = @()
        foreach ($code in '1110', '1120', '1130', '1140', '1500', '1510') {
            $id = Get-RsGroup $code; $g = (Invoke-RsAs $rs.Chart GET "$rsDirectChartApi/groups/$id").Json.data
            $requests += @{ Method = 'PUT'; Url = "$rsDirectChartApi/groups/$id"; Body = @{ code = $g.code; name = "RS load $round $code"; sortOrder = $g.sortOrder; rowVersion = $g.rowVersion } }
        }
        foreach ($code in '1111', '1112', '1121', '1131') {
            $id = Get-RsAccount $code; $a = (Invoke-RsAs $rs.Chart GET "$rsDirectChartApi/accounts/$id").Json.data
            $fields = [ordered]@{ groupId = $a.groupId; code = $a.code; name = "RS load $round $code"; description = $a.description; isContra = $a.isContra; statementClassificationCode = $a.statementClassificationCode
                cashFlowCategory = $a.cashFlowCategory; isPostingAllowed = $a.isPostingAllowed; controlKind = $a.controlKind; sortOrder = (100 + $round) }
            $requests += @{ Method = 'PUT'; Url = "$rsDirectChartApi/accounts/$id"; Body = @{ account = $fields; rowVersion = $a.rowVersion } }
        }
        foreach ($i in 1..5) { $requests += @{ Method = 'POST'; Url = "$rsDirectChartApi/groups"; Body = @{ parentId = $rs.CurrentAssets; code = "rs-$rsTag-r$round-g$i"; name = "RS load group $round-$i"; sortOrder = 70 + $i } } }
        foreach ($i in 1..5) { $requests += @{ Method = 'POST'; Url = "$rsDirectChartApi/accounts"; Body = [ordered]@{ groupId = $rs.CashGroup; code = "rs-$rsTag-r$round-a$i"; name = "RS load account $round-$i"; description = $null; isContra = $false; statementClassificationCode = 'CURRENT_ASSET'; cashFlowCategory = $null; isPostingAllowed = $true; controlKind = $null; sortOrder = 80 + $i } } }
        $codes = Invoke-RsParallel $rs.Chart $requests
        Assert-Equal 20 @($codes | Where-Object { $_ -in 200, 201 }).Count "round $round : all 20 changes accepted ($($codes -join ','))"
    }
    Wait-RsInSync -Seconds 120
    Assert-Equal 0 (Get-RsDeadlocks) 'no deadlock in the Reporting log'
    Assert-Equal 0 (Get-RsDeadLetters $rs.Company) 'no dead letter'
}
# ---- X13 Plan 3: organisation re-sync --------------------------------------------------------------------------------
$rsOrgExchange = 'Nexora.Contracts.IntegrationEvents.Organizations.OrganizationUpdatedV1'
$rsOrgQueue = "nexora-reporting.$rsOrgExchange"
function Get-RsOrgName([string] $Id) { Get-RsScalar "select name from reporting.organizations where id = '$Id';" }
function Get-RsSourceOrgName([string] $Id) { Get-SqlScalar "select name from useradmin.organization_units where id = '$Id';" 'nexora_useradmin' }
function Rename-RsUnit([string] $Id, [string] $Name) {
    $u = (Invoke-Api GET "$UserAdminUrl/api/v1/organizations/$Id").Json.data
    $r = Invoke-Api PUT "$UserAdminUrl/api/v1/organizations/$Id" (@{ name = $Name; legalName = $u.legalName; registrationNumber = $u.registrationNumber; baseCurrencyCode = $u.baseCurrencyCode; addresses = @($u.addresses); rowVersion = $u.rowVersion } | ConvertTo-Json -Compress -Depth 6)
    Assert-Equal 200 $r.Code "rename unit ($($r.Body))"
}
function Get-RsServiceToken([string] $ClientId, [string] $SecretName) {
    $secret = Get-NexoraCredential $SecretName
    Assert-True ([bool]$secret) "$SecretName provisioned by configure-secrets.ps1"
    $t = Invoke-Api POST "$IdentityUrl/api/auth/service-token" (@{ clientId = $ClientId; clientSecret = $secret } | ConvertTo-Json -Compress) -NoAuth
    Assert-Equal 200 $t.Code "service token of $ClientId"
    $t.Json.data.accessToken
}
# GrpcProbe 'organization' (OR-09) with a given token: label=OK:... or label=<status code>.
function Invoke-RsOrgProbe([string] $Token) {
    $tokenFile = Join-Path $TestRunDir "rs-token-$rsTag.txt"
    Set-Content -Path $tokenFile -Value $Token -NoNewline
    try { $out = dotnet run --no-build --project (Join-Path $PSScriptRoot 'GrpcProbe') -- organization $tokenFile $rs.Company $rs.Chart.Id $rs.Branch 2>&1 | Out-String }
    finally { Remove-Item $tokenFile -ErrorAction SilentlyContinue }
    $lines = @{}
    foreach ($line in ($out -split "`r?`n")) { if ($line -match '^([a-z-]+)=(.*)$') { $lines[$Matches[1]] = $Matches[2] } }
    $lines
}

Invoke-TestCase 'RS-11' 'Organisation re-sync (X13 Plan 3): an outdated OrganizationUpdatedV1 of a branch is rejected and requests the company''s organisation re-read (service token), which repairs a wrong stored name; nothing pending' {
    $rs.Branch = (Invoke-Api POST "$UserAdminUrl/api/v1/organizations" (@{ typeId = $rsTypes['BRANCH']; parentId = $rs.Company; code = "RT-RS-$rsTag-B1"; name = "RS branch $rsTag" } | ConvertTo-Json -Compress)).Json.data.id
    Assert-True ([bool]$rs.Branch) 'branch created'
    Wait-Until { (Get-RsOrgName $rs.Branch) -eq "RS branch $rsTag" } 30 'branch projected'
    $capture = "rt-capture-rs11-$rsTag"
    Invoke-Mq PUT "/exchanges/nexora/$(ConvertTo-UriPart $rsOrgExchange)" @{ type = 'fanout'; durable = $true; auto_delete = $false } | Out-Null
    New-CaptureQueue $capture $rsOrgExchange
    try {
        Rename-RsUnit $rs.Branch "RS branch current $rsTag"
        Wait-Until { $script:RsOrgCaptured = @(Get-CapturedMessages $capture | Where-Object { $_.Text -like "*$($rs.Branch)*" }); $script:RsOrgCaptured.Count -ge 1 } 20 'captured OrganizationUpdatedV1'
        Wait-Until { (Get-RsOrgName $rs.Branch) -eq "RS branch current $rsTag" } 30 'rename applied'
        Invoke-Sql "update reporting.organizations set name = 'RS wrong value' where id = '$($rs.Branch)';" -Database $rsDb | Out-Null
        $stale = $script:RsOrgCaptured[0].Text | ConvertFrom-Json
        $stale.eventId = [guid]::NewGuid().ToString()
        $stale.occurredAt = (Get-Date).ToUniversalTime().AddDays(-1).ToString('o')
        $stale.name = 'RS stale name'
        Send-ToEventQueue $script:RsOrgCaptured[0] ([guid]::NewGuid().ToString()) ($stale | ConvertTo-Json -Compress -Depth 8) $rsOrgQueue
        Wait-Until { (Get-RsScalar "select count(*) from reporting.processed_integration_events where event_id = '$($stale.eventId)';") -eq '1' } 30 'outdated event processed'
        Wait-Until { (Get-RsOrgName $rs.Branch) -eq (Get-RsSourceOrgName $rs.Branch) } 60 'organisation re-read repaired the name (stale name not applied)'
        Wait-Until { (Get-RsScalar "select (organization_sync_requested_at is null)::text from reporting.reporting_companies where organization_id = '$($rs.Company)';") -eq 'true' } 60 'organisation re-read served'
    }
    finally { Remove-CaptureQueue $capture }
}

Invoke-TestCase 'RS-12' 'Organisation event dead letter and recovery: a branch rename that keeps failing (test-only trigger) is dead-lettered; after the cause is removed, replay applies it; equal to User Administration' {
    $fn = "rt_rs12_fail_$rsTag"
    Invoke-Sql "create function reporting.$fn() returns trigger language plpgsql as `$`$ begin raise exception 'RS-12 test failure'; end `$`$; create trigger $fn before update on reporting.organizations for each row when (new.id = '$($rs.Branch)') execute function reporting.$fn();" -Database $rsDb | Out-Null
    $dropped = $false
    try {
        Rename-RsUnit $rs.Branch "RS branch replayed $rsTag"
        Wait-Until { $script:RsOrgDead = Get-RsScalar "select id from wolverine.wolverine_dead_letters where message_type = '$rsOrgExchange' and encode(body, 'escape') like '%$($rs.Branch)%' order by failed_at desc limit 1;"; [bool]$script:RsOrgDead } 60 'rename dead-lettered'
        Invoke-Sql "drop trigger $fn on reporting.organizations; drop function reporting.$fn();" -Database $rsDb | Out-Null
        $dropped = $true
        Assert-Equal 202 (Invoke-Api POST "$ReportingUrl/api/v1/admin/dead-letters/$($script:RsOrgDead)/replay").Code 'replay accepted'
        Wait-Until { (Get-RsOrgName $rs.Branch) -eq "RS branch replayed $rsTag" } 60 'replayed rename applied'
        Wait-Until { (Get-RsScalar "select count(*) from wolverine.wolverine_dead_letters where id = '$($script:RsOrgDead)';") -eq '0' } 30 'dead letter removed'
        Assert-Equal (Get-RsSourceOrgName $rs.Branch) (Get-RsOrgName $rs.Branch) 'equal to User Administration'
    }
    finally {
        if (-not $dropped) { Invoke-Sql "drop trigger if exists $fn on reporting.organizations; drop function if exists reporting.$fn();" -Database $rsDb -AllowFailure | Out-Null }
    }
}

Invoke-TestCase 'RS-13' 'Security (X13 Plan 3): the Reporting service token reads organisations (GetOrganization, GetDescendants) but not IsUserAssigned; a service token without admin.organization.view is refused; a user token behaves as before; anonymous is refused' {
    $reporting = Invoke-RsOrgProbe (Get-RsServiceToken 'nexora-reporting' 'ReportingServiceClientSecret')
    Assert-True ($reporting['get'] -like "OK:RT-RS-${rsTag}:*") "reporting token: GetOrganization ($($reporting['get']))"
    Assert-True ($reporting['descendants'] -like "OK:*RT-RS-$rsTag-B1*") "reporting token: GetDescendants ($($reporting['descendants']))"
    Assert-Equal 'PermissionDenied' $reporting['assigned'] 'reporting token: IsUserAssigned refused'
    Assert-Equal 'Unauthenticated' $reporting['get-anonymous'] 'anonymous refused'
    $engine = Invoke-RsOrgProbe (Get-RsServiceToken 'nexora-engine' 'EngineServiceClientSecret')
    Assert-Equal 'PermissionDenied|PermissionDenied|PermissionDenied' "$($engine['get'])|$($engine['descendants'])|$($engine['assigned'])" 'a service token without admin.organization.view is refused'
    $user = Invoke-RsOrgProbe $rs.Chart.Token
    Assert-True ($user['get'] -like "OK:RT-RS-${rsTag}:*" -and $user['assigned'] -like 'OK:*') "user token unchanged ($($user['get']) / $($user['assigned']))"
}

if ($IncludeOutageTests) {
    Invoke-TestCase 'RS-14' 'Outage (X13 Plan 3): with User Administration stopped an organisation re-read fails and stays pending (reason recorded, nothing lost); after the restart it completes and the data equals User Administration' {
        $stopped = $false
        try {
            Invoke-Sql "update reporting.organizations set name = 'RS outage damaged' where id = '$($rs.Branch)';" -Database $rsDb | Out-Null
            Stop-TestService $script:userAdmin
            $stopped = $true
            Wait-Until { -not (Test-NexoraPortInUse 7122) } 30 'User Administration stopped'
            Invoke-Sql "update reporting.reporting_companies set organization_sync_requested_at = now() where organization_id = '$($rs.Company)';" -Database $rsDb | Out-Null
            Wait-Until { (Get-RsScalar "select coalesce(fault_message, '') from reporting.reporting_companies where organization_id = '$($rs.Company)';") -like '*User Administration*' } 60 'failure recorded'
            Assert-Equal 'false' (Get-RsScalar "select (organization_sync_requested_at is null)::text from reporting.reporting_companies where organization_id = '$($rs.Company)';") 'request still pending'
            Assert-Equal 'RS outage damaged' (Get-RsOrgName $rs.Branch) 'nothing half-applied'
            $script:userAdmin = Start-TestService 'useradmin' (Join-Path $NexoraApiRoot 'src\Services\UserAdmin\Nexora.UserAdmin.Api') 7121 $testRetries
            $stopped = $false
            Wait-Until { (Invoke-Api GET "$UserAdminUrl/health/ready" -NoAuth).Code -eq 200 } 90 'User Administration readiness'
            Wait-Until { (Get-RsOrgName $rs.Branch) -eq (Get-RsSourceOrgName $rs.Branch) } 120 're-read completed after the restart'
            Wait-Until { (Get-RsScalar "select (organization_sync_requested_at is null)::text from reporting.reporting_companies where organization_id = '$($rs.Company)';") -eq 'true' } 60 'request cleared'
        }
        finally {
            if ($stopped) { $script:userAdmin = Start-TestService 'useradmin' (Join-Path $NexoraApiRoot 'src\Services\UserAdmin\Nexora.UserAdmin.Api') 7121 $testRetries }
            Wait-Until { (Invoke-Api GET "$UserAdminUrl/health/ready" -NoAuth).Code -eq 200 } 90 'User Administration readiness'
        }
    }
}
Invoke-TestCase 'RS-15' 'Security (C3 E5): the Reporting service token is refused by User Administration outside the two organisation reads - PermissionService and ApproverCheck over gRPC and the REST API answer Unauthenticated / 401 (a user token is answered by ApproverCheck)' {
    $token = Get-RsServiceToken 'nexora-reporting' 'ReportingServiceClientSecret'
    $tokenFile = Join-Path $TestRunDir "rs15-token-$rsTag.txt"
    Set-Content -Path $tokenFile -Value $token -NoNewline
    try { $out = dotnet run --no-build --project (Join-Path $PSScriptRoot 'GrpcProbe') -- permissions $tokenFile $rs.Chart.Id $rs.Company $rs.Chart.Id 2>&1 | Out-String }
    finally { Remove-Item $tokenFile -ErrorAction SilentlyContinue }
    Assert-True ($out -match '(?m)^own=Unauthenticated') "PermissionService refuses the service token ($($out.Trim()))"
    $rest = Invoke-Api GET "$UserAdminUrl/api/v1/organizations/$($rs.Company)" $null @{ Authorization = "Bearer $token" } -NoAuth
    Assert-Equal 401 $rest.Code 'the REST API refuses the service token'
    # ApproverCheck (C3 follow-up, all reads of the service): the service token is refused; a user token of the company (control) is answered.
    $probe = {
        param([string] $Bearer, [string] $Organization)
        $file = Join-Path $TestRunDir "rs15-approvers-$rsTag.txt"
        Set-Content -Path $file -Value $Bearer -NoNewline
        try { dotnet run --no-build --project (Join-Path $PSScriptRoot 'GrpcProbe') -- approvers $file $Organization $rs.Chart.Id 2>&1 | Out-String }
        finally { Remove-Item $file -ErrorAction SilentlyContinue }
    }
    $service = & $probe $token $rs.Company
    Assert-True ($service -match '(?m)^list-roles=(Unauthenticated|PermissionDenied)\s*$' -and $service -match '(?m)^user-roles=(Unauthenticated|PermissionDenied)\s*$') "ApproverCheck refuses the service token ($($service.Trim()))"
    $user = & $probe $rs.Chart.Token $rs.Company
    Assert-True ($user -match '(?m)^list-roles=OK:\d+' -and $user -match '(?m)^anonymous=Unauthenticated') "ApproverCheck answers a user token and refuses no token ($($user.Trim()))"
}
Invoke-TestCase 'RS-08' 'Legacy dead letters: every Reporting dead letter older than this suite is replayed through the dead-letter endpoint and processed (handled, never dead-lettered again, its event recorded); no Reporting dead letter remains; every affected company equals the owning services' {
    $since = $rsSuiteStart.ToString('o')
    $body = "encode(body, 'escape')"
    # Company and event ids are read from the stored envelope before the replay (Wolverine purges handled inbox rows later).
    $legacy = @((Get-RsScalar "select string_agg(id::text || '/' || coalesce(substring($body from '""organizationId"":""([0-9a-f-]{36})""'), '-') || '/' || coalesce(substring($body from '""eventId"":""([0-9a-f-]{36})""'), '-'), ' ') from wolverine.wolverine_dead_letters where failed_at < '$since';") -split '\s+' | Where-Object { $_ })
    Write-Host "      dead letters to replay: $($legacy.Count)" -ForegroundColor DarkGray
    foreach ($entry in $legacy) {
        $r = Invoke-Api POST "$ReportingUrl/api/v1/admin/dead-letters/$(($entry -split '/')[0])/replay"
        Assert-Equal 202 $r.Code "replay of $entry ($($r.Body))"
    }
    if ($legacy.Count -gt 0) {
        $ids = ($legacy | ForEach-Object { "'$(($_ -split '/')[0])'" }) -join ','
        $events = @($legacy | ForEach-Object { ($_ -split '/')[2] } | Where-Object { $_ -ne '-' } | Sort-Object -Unique)
        $companies = @($legacy | ForEach-Object { ($_ -split '/')[1] } | Where-Object { $_ -ne '-' } | Sort-Object -Unique)
        # The replay is scheduled: its history row is written shortly after the 202 (a single replay is checked within ~1 s otherwise).
        Wait-Until { (Get-RsScalar "select count(*) from wolverine.wolverine_dead_letter_history where id in ($ids) and replay_count >= 1;") -eq "$($legacy.Count)" } 30 'replay recorded for each'
        # Processed = handled (or already purged after handling) and not dead-lettered again.
        Wait-Until { (Get-RsScalar "select count(*) from wolverine.wolverine_incoming_envelopes where id in ($ids) and status <> 'Handled';") -eq '0' } 300 'no replayed envelope still waiting'
        Assert-Equal '0' (Get-RsScalar "select count(*) from wolverine.wolverine_dead_letters where id in ($ids);") 'none dead-lettered again'
        $eventList = ($events | ForEach-Object { "'$_'" }) -join ','
        Assert-Equal "$($events.Count)" (Get-RsScalar "select count(distinct event_id) from reporting.processed_integration_events where event_id in ($eventList);") 'each event processed by its consumer'
        foreach ($company in $companies) {
            Wait-Until { $r = (Get-RsReferenceDigest $company) -split '#'; $s = (Get-RsReferenceDigest $company -Source) -split '#'; ($r[0] -eq $s[0]) -and ($r[1] -eq $s[1]) -and ((Get-RsPending $company) -like 'false|*') } 120 "chart of $company equal after the replay"
        }
        # Calendar and parties of the same companies after a full re-read (earlier suites deliberately applied test-only
        # values to some companies, e.g. RP-05's newer party name; a re-read returns the source state).
        $in = ($companies | ForEach-Object { "'$_'" }) -join ','
        Invoke-Sql "update reporting.reporting_companies set chart_sync_requested_at = now(), calendar_sync_requested_at = now(), party_sync_requested_at = now() where organization_id in ($in) and status = 'Live';" -Database $rsDb | Out-Null
        foreach ($company in $companies) { Wait-RsInSync -Company $company -Seconds 180 }
    }
    Assert-Equal '0' (Get-RsScalar "select count(*) from wolverine.wolverine_dead_letters;") 'no Reporting dead letter remains'
}
