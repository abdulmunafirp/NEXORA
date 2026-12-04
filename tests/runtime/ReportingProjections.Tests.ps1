<#
.SYNOPSIS
    Reporting projection runtime tests (Phase 3, Sprint 13 C1). Dot-sourced by Invoke-RuntimeTests.ps1.

.DESCRIPTION
    RP-00..RP-14 (ReportingProjections.md s1.1-s1.3, s1.7; RP-09 with -IncludeOutageTests). C2 adds RP-10..RP-14: ledger lines
    one per GL row and balances = lines; journal classes incl. a real year close and re-open; duplicate and out-of-order
    events; initial load with history through the shadow-and-swap run. C1 part:
      - the Reporting service starts with its schema, classification seed and catalogues; the Engine has open_items.change_version,
        the stricter open-item guard and accounts.ledger.feed;
      - a new company is loaded by backfill (chart, calendar, parties) and becomes Live; reloading is idempotent and a store
        wiped for the company is rebuilt from the accounting services;
      - chart and party events update the store (re-reads for fields an event does not carry); a duplicate event and an
        outdated event change nothing (idempotent, order-safe consumers);
      - the ledger feed answers only the Reporting service identity, pages completely in id order and agrees with the
        Engine's GL rows and balances;
      - posting publishes LedgerEntriesPostedV1 (a 1200-line opening journal in three chunks; a reversal carries the
        reversed journal's type) and open-item changes publish OpenItemChangedV1 with growing versions;
      - the open-item guard refuses a change that does not raise change_version; status API permissions;
      - outage: with the Engine stopped a load fails and is retried; after the restart the company becomes Live.

    Each run creates its own company (USD) with branch B1, the standard chart (1111 Cash, 1112 Bank, 1121 Trade receivables,
    3100 Share capital, 4100 Sales) and FY2026. Service client secrets are read from credentials.json into variables and
    never printed. Test users sign in with a PasswordHasher V3 hash written by SQL.

    Author: admin@nexroa.com
    Copyright: (c) 2026 NEXORA
#>

$rpTag = [guid]::NewGuid().ToString('N').Substring(0, 6)
$rp = @{}
$rpDb = 'nexora_reporting'
$rpEngineDb = 'nexora_acct_engine'
$rpReportsUrl = "$GatewayUrl/api/v1/reports/projections"
$rpLedgerExchange = 'Nexora.Contracts.IntegrationEvents.Accounting.LedgerEntriesPostedV1'
$rpOpenItemExchange = 'Nexora.Contracts.IntegrationEvents.Accounting.OpenItemChangedV1'
$rpPartyUpdatedExchange = 'Nexora.Contracts.IntegrationEvents.Accounting.PartyUpdatedV1'
$rpPartyUpdatedQueue = "nexora-reporting.$rpPartyUpdatedExchange"
$rpClerkPermissions = @('accounts.journal.view', 'accounts.journal.create', 'accounts.journal.edit', 'accounts.journal.submit', 'accounts.journal.post', 'accounts.journal.reverse',
    'accounts.opening.view', 'accounts.opening.edit', 'accounts.opening.finalise', 'accounts.coa.view', 'accounts.coa.edit', 'accounts.coa.deactivate',
    'accounts.party.view', 'accounts.party.create', 'accounts.party.edit', 'accounts.allocation.manage', 'reports.projection.view',
    'accounts.year.view', 'accounts.year.create', 'accounts.year.close', 'accounts.year.reopen', 'accounts.period.open', 'accounts.period.close')

function Get-RpScalar([string] $Sql) { Get-SqlScalar $Sql $rpDb }
function Get-RpEngineScalar([string] $Sql) { Get-SqlScalar $Sql $rpEngineDb }

function New-RpUser([string] $Name, [string[]] $Permissions) {
    $username = "rt.$rpTag.$Name"
    $r = Invoke-Api POST "$UserAdminUrl/api/v1/users" (@{ username = $username; email = "$username@rt.nexora.local"; firstName = 'RT'; lastName = $Name; organizationIds = @($rp.Company); defaultOrganizationId = $rp.Company } | ConvertTo-Json -Compress)
    Assert-Equal 201 $r.Code "create $username ($($r.Body))"
    $id = $r.Json.data.id
    Wait-Until { (Get-SqlScalar "select identity_status from useradmin.users where id = '$id';" 'nexora_useradmin') -eq 'Provisioned' } 60 "provisioning of $username"
    $role = (Invoke-Api POST "$UserAdminUrl/api/v1/roles" (@{ code = "RT_RP_$($rpTag)_$Name".ToUpper(); name = "RT reporting $rpTag $Name" } | ConvertTo-Json -Compress)).Json.data
    Assert-Equal 200 (Invoke-Api PUT "$UserAdminUrl/api/v1/roles/$($role.id)/permissions" (@{ permissionKeys = @($Permissions); rowVersion = $role.rowVersion } | ConvertTo-Json -Compress)).Code "permissions of $Name"
    Assert-Equal 200 (Invoke-Api PUT "$UserAdminUrl/api/v1/users/$id/roles" (@{ organizationId = $rp.Company; roleIds = @($role.id) } | ConvertTo-Json -Compress)).Code "role of $Name"
    $password = New-PolicyPassword
    Invoke-Sql "update identity.user_credentials set password_hash = '$(New-PasswordHashV3 $password)', must_change_password = false where user_id = '$id';" -Database 'nexora_identity' | Out-Null
    $login = Invoke-Login $username $password
    Assert-Equal 200 $login.Code "login of $username"
    [pscustomobject]@{ Id = $id; Username = $username; Token = $login.Json.data.accessToken }
}

function Invoke-RpAs($User, [string] $Method, [string] $Url, $Body = $null) {
    $json = if ($null -eq $Body) { $null } else { $Body | ConvertTo-Json -Compress -Depth 8 }
    Invoke-Api $Method $Url $json @{ Authorization = "Bearer $($User.Token)" } -NoAuth
}

function Get-RpAccount([string] $Code) { Get-SqlScalar "select id from acctcfg.ledger_accounts where organization_id = '$($rp.Company)' and code = '$Code';" 'nexora_acct_config' }

function New-RpLine([string] $Account, [decimal] $Debit, [decimal] $Credit, $Party = $null, [string] $Ref = $null) {
    $line = [ordered]@{ ledgerAccountId = $Account; debit = $Debit; credit = $Credit; description = 'RT reporting line' }
    if ($Party) { $line.partyId = $Party }
    if ($Ref) { $line.documentRef = $Ref }
    $line
}

# General journal: draft -> submit -> auto-approval -> post; returns the journal id.
function Invoke-RpJournal([object[]] $Lines, [string] $Date) {
    $d = Invoke-RpAs $rp.Clerk POST "$GatewayUrl/api/v1/accounts/journals" ([ordered]@{ journalDate = $Date; narration = "RT reporting $rpTag"; lines = $Lines })
    Assert-Equal 201 $d.Code "journal draft ($($d.Body))"
    $id = $d.Json.data.id
    Assert-Equal 200 (Invoke-RpAs $rp.Clerk POST "$GatewayUrl/api/v1/accounts/journals/$id/submit" @{ rowVersion = $d.Json.data.rowVersion }).Code 'submit'
    Wait-Until { (Invoke-RpAs $rp.Clerk GET "$GatewayUrl/api/v1/accounts/journals/$id").Json.data.status -eq 'Approved' } 30 'automatic approval'
    Assert-Equal 200 (Invoke-RpAs $rp.Clerk POST "$GatewayUrl/api/v1/accounts/journals/$id/post").Code 'post'
    $id
}

function Get-RpServiceToken([string] $ClientId, [string] $SecretName) {
    $secret = Get-NexoraCredential $SecretName
    Assert-True ([bool]$secret) "$SecretName provisioned by configure-secrets.ps1"
    $t = Invoke-Api POST "$IdentityUrl/api/auth/service-token" (@{ clientId = $ClientId; clientSecret = $secret } | ConvertTo-Json -Compress) -NoAuth
    Assert-Equal 200 $t.Code "service token of $ClientId ($($t.Json.message))"
    $t.Json.data.accessToken
}

# Runs the GrpcProbe 'feed' command with a token and returns the result lines as a hashtable.
function Invoke-RpFeed([string] $Token, [int] $PageSize) {
    $tokenFile = Join-Path $TestRunDir "rp-token-$rpTag.txt"
    Set-Content -Path $tokenFile -Value $Token -NoNewline
    try {
        $out = dotnet run --no-build --project (Join-Path $PSScriptRoot 'GrpcProbe') -- feed $tokenFile $rp.Company $PageSize 2>&1 | Out-String
    } finally { Remove-Item $tokenFile -ErrorAction SilentlyContinue }
    $lines = @{}
    foreach ($line in ($out -split "`r?`n")) { if ($line -match '^([a-z]+)=(.*)$') { $lines[$Matches[1]] = $Matches[2] } }
    $lines
}

function Get-RpStatus { Get-RpScalar "select status from reporting.reporting_companies where organization_id = '$($rp.Company)';" }

# Reference rows of the company in the reporting store: groups|accounts|years|periods|parties.
function Get-RpCounts {
    $sql = ("select (select count(*) from reporting.account_groups where organization_id = '{0}')||'|'||(select count(*) from reporting.accounts where organization_id = '{0}')||'|'||" +
        "(select count(*) from reporting.financial_years where organization_id = '{0}')||'|'||(select count(*) from reporting.financial_periods where organization_id = '{0}')||'|'||" +
        "(select count(*) from reporting.parties where organization_id = '{0}');") -f $rp.Company
    Get-RpScalar $sql
}

# The same counts from the owning services.
function Get-RpSourceCounts {
    $sql = ("select (select count(*) from acctcfg.account_groups where organization_id = '{0}')||'|'||(select count(*) from acctcfg.ledger_accounts where organization_id = '{0}')||'|'||" +
        "(select count(*) from acctcfg.financial_years where organization_id = '{0}')||'|'||(select count(*) from acctcfg.financial_periods p join acctcfg.financial_years y on y.id = p.year_id where y.organization_id = '{0}');") -f $rp.Company
    "$(Get-SqlScalar $sql 'nexora_acct_config')|$(Get-RpEngineScalar "select count(*) from engine.parties where organization_id = '$($rp.Company)';")"
}

# Account attributes as one comparable string (code:type:normal balance:classification:cash flow:control kind:contra:active).
$rpAccountAttributes = "string_agg(code||':'||account_type_code||':'||normal_balance||':'||statement_classification_code||':'||cash_flow_category||':'||coalesce(control_kind,'')||':'||is_contra||':'||active, ',' order by code)"

function Wait-RpLive([int] $Seconds = 90) { Wait-Until { (Get-RpStatus) -eq 'Live' } $Seconds 'company Live in the reporting store' }

# ---- Set-up --------------------------------------------------------------------------------------------------------
$rpTypes = @{}
foreach ($t in (Invoke-Api GET "$UserAdminUrl/api/v1/organization-unit-types").Json.data) { $rpTypes[$t.code] = $t.id }
$rpEnterprise = Get-SqlScalar "select id from useradmin.organization_units where parent_id is null;" 'nexora_useradmin'
$rpCreated = Invoke-Api POST "$UserAdminUrl/api/v1/organizations" (@{ typeId = $rpTypes['COMPANY']; parentId = $rpEnterprise; code = "RT-RP-$rpTag"; name = "RT reporting $rpTag"; baseCurrencyCode = 'USD' } | ConvertTo-Json -Compress)
$rp.Company = $rpCreated.Json.data.id
$rp.B1 = (Invoke-Api POST "$UserAdminUrl/api/v1/organizations" (@{ typeId = $rpTypes['BRANCH']; parentId = $rp.Company; code = "RT-RP-$rpTag-B1"; name = "RT reporting branch B1" } | ConvertTo-Json -Compress)).Json.data.id

Write-Host "`n[RP] Reporting projections (Phase 3 C1)" -ForegroundColor Cyan

Invoke-TestCase 'RP-00' 'Set-up: company with branch, standard chart, FY2026, customer C; a clerk (journals, opening, chart, parties, allocations, reporting status), a status viewer and a user without reporting rights' {
    Assert-True ([bool]$rp.Company -and [bool]$rp.B1) "company and branch created ($($rpCreated.Body))"
    $setup = New-RpUser 'setup' @('accounts.coa.apply-template', 'accounts.coa.view', 'accounts.year.view', 'accounts.year.create')
    Assert-Equal 200 (Invoke-RpAs $setup POST "$GatewayUrl/api/v1/accounts/chart/apply-template" @{ templateCode = 'STANDARD-IFRS' }).Code 'chart applied'
    Assert-Equal 201 (Invoke-RpAs $setup POST "$GatewayUrl/api/v1/accounts/years" @{ code = 'FY2026'; startDate = '2026-01-01' }).Code 'FY2026 created'
    foreach ($a in @(@('Cash', '1111'), @('Bank', '1112'), @('Receivable', '1121'), @('Capital', '3100'), @('Sales', '4100'))) { $rp[$a[0]] = Get-RpAccount $a[1] }
    $rp.Clerk = New-RpUser 'clerk' $rpClerkPermissions
    $rp.Viewer = New-RpUser 'viewer' @('reports.projection.view')
    $rp.Other = New-RpUser 'other' @('accounts.journal.view')
    $c = Invoke-RpAs $rp.Clerk POST "$GatewayUrl/api/v1/accounts/parties" @{ code = "C-$rpTag"; name = 'RT reporting customer'; partyType = 'Customer'; creditDays = 30; receivableAccountId = $rp.Receivable; category = 'RETAIL' }
    Assert-Equal 201 $c.Code "customer ($($c.Body))"
    $rp.Customer = $c.Json.data.id
}

Invoke-TestCase 'RP-01' 'Service and catalogues: Reporting ready with its schema and eleven classifications; reports.projection.* and reports.freshness.warn-seconds registered; Engine open_items.change_version, stricter guard and accounts.ledger.feed; gateway route' {
    Assert-Equal 200 (Invoke-Api GET "$ReportingUrl/health/ready" -NoAuth).Code 'Reporting ready'
    Assert-Equal '9' (Get-RpScalar "select count(*) from information_schema.tables where table_schema = 'reporting' and table_name in ('reporting_companies','organizations','statement_classifications','account_groups','accounts','financial_years','financial_periods','parties','processed_integration_events');") 'reporting tables'
    Assert-Equal '11|5|6' (Get-RpScalar "select count(*)||'|'||count(*) filter (where statement = 'BS')||'|'||count(*) filter (where statement = 'PL') from reporting.statement_classifications;") 'classifications BS (5) / PL (6)'
    Wait-Until { (Get-SqlScalar "select string_agg(key, ',' order by key) from useradmin.permissions where owner_service = 'nexora-reporting' and active;" 'nexora_useradmin') -eq 'reports.dashboard.view,reports.layout.configure,reports.layout.view,reports.ledger.export,reports.ledger.print,reports.ledger.view,reports.payables.export,reports.payables.print,reports.payables.view,reports.projection.rebuild,reports.projection.view,reports.receivables.export,reports.receivables.print,reports.receivables.view,reports.registers.export,reports.registers.print,reports.registers.view,reports.statements.export,reports.statements.print,reports.statements.view' } 60 'reporting permissions registered (C3 E1: + statements, ledger, layout keys; C5 E-C5-4: + registers, receivables, payables; C6 E-C6-3: + export / print per family; C11 E-C11-3: + reports.dashboard.view)'
    Wait-Until { (Get-SqlScalar "select string_agg(key, ',' order by key) from config.setting_definitions where owner_service = 'nexora-reporting' and active;" 'nexora_config') -eq 'reports.ageing.basis,reports.ageing.buckets,reports.freshness.warn-seconds,reports.pdf.max-rows,reports.statement.standard' } 60 'reporting settings registered (C3: + reports.statement.standard; C5: + ageing basis and buckets; C6 E-C6-3: + reports.pdf.max-rows)'
    Assert-Equal '1' (Get-SqlScalar "select count(*) from useradmin.permissions where key = 'accounts.ledger.feed' and owner_service = 'nexora-engine' and active;" 'nexora_useradmin') 'accounts.ledger.feed registered'
    Assert-Equal 'integer|1' (Get-RpEngineScalar "select data_type||'|'||column_default from information_schema.columns where table_schema = 'engine' and table_name = 'open_items' and column_name = 'change_version';") 'change_version column'
    Assert-True ((Get-RpEngineScalar "select prosrc from pg_proc where proname = 'guard_open_items';") -like '*change_version must increase*') 'guard requires a growing change_version'
    Assert-Equal 401 (Invoke-Api GET "$rpReportsUrl/status" -NoAuth).Code 'gateway route requires a token'
}

Invoke-TestCase 'RP-02' 'Load (backfill): chart events register the company; the sync worker loads chart, calendar and parties; Live with the same rows and attributes as Accounting Configuration and the Engine; status API agrees' {
    Wait-RpLive
    Wait-Until { (Get-RpCounts) -eq (Get-RpSourceCounts) } 60 'reference rows equal to the owning services'
    $source = Get-SqlScalar "select $rpAccountAttributes from acctcfg.ledger_accounts where organization_id = '$($rp.Company)';" 'nexora_acct_config'
    Wait-Until { (Get-RpScalar "select $rpAccountAttributes from reporting.accounts where organization_id = '$($rp.Company)';") -eq $source } 60 'account attributes equal (classification, cash-flow category, contra, control kind)'
    $periods = Get-SqlScalar "select string_agg(p.name||':'||p.start_date||':'||p.status, ',' order by p.start_date) from acctcfg.financial_periods p join acctcfg.financial_years y on y.id = p.year_id where y.organization_id = '$($rp.Company)';" 'nexora_acct_config'
    Wait-Until { (Get-RpScalar "select string_agg(name||':'||start_date||':'||status, ',' order by start_date) from reporting.financial_periods where organization_id = '$($rp.Company)';") -eq $periods } 60 'period names, dates and status equal'
    Assert-Equal 'FY2026|2026-01-01|2026-12-31' (Get-RpScalar "select code||'|'||start_date||'|'||end_date from reporting.financial_years where organization_id = '$($rp.Company)';") 'year'
    $s = Invoke-RpAs $rp.Viewer GET "$rpReportsUrl/status"
    Assert-Equal 200 $s.Code "status ($($s.Body))"
    $counts = Get-RpCounts
    Assert-Equal "$($rp.Company)|Live|$counts|0" "$($s.Json.data.organizationId)|$($s.Json.data.status)|$($s.Json.data.counts.groups)|$($s.Json.data.counts.accounts)|$($s.Json.data.counts.years)|$($s.Json.data.counts.periods)|$($s.Json.data.counts.parties)|$(@($s.Json.data.pendingSyncs).Count)" 'status answer'
}

Invoke-TestCase 'RP-03' 'Idempotent load: a reload keeps every row once with the same facts; a store wiped for the company is rebuilt from the accounting services after the next status request' {
    $before = Get-RpCounts
    $loadedAt = Get-RpScalar "select loaded_at from reporting.reporting_companies where organization_id = '$($rp.Company)';"
    Invoke-Sql "update reporting.reporting_companies set status = 'NotLoaded' where organization_id = '$($rp.Company)';" -Database $rpDb | Out-Null
    Wait-Until { (Get-RpStatus) -eq 'Live' -and (Get-RpScalar "select loaded_at from reporting.reporting_companies where organization_id = '$($rp.Company)';") -ne $loadedAt } 90 'reloaded'
    Assert-Equal $before (Get-RpCounts) 'same rows after a reload'

    foreach ($table in 'accounts', 'account_groups', 'financial_periods', 'financial_years', 'parties', 'reporting_companies') {
        Invoke-Sql "delete from reporting.$table where organization_id = '$($rp.Company)';" -Database $rpDb | Out-Null
    }
    Assert-Equal '0|0|0|0|0' (Get-RpCounts) 'company wiped from the store'
    $s = Invoke-RpAs $rp.Viewer GET "$rpReportsUrl/status"
    Assert-Equal 200 $s.Code "status registers the company again ($($s.Body))"
    Wait-RpLive
    Wait-Until { (Get-RpCounts) -eq $before } 60 'rebuilt from the accounting services'
}

Invoke-TestCase 'RP-04' 'Events: an account update the event does not carry (cash-flow category) is re-read; deactivation applied; a new party and a changed category arrive; no sync request stays pending' {
    $a = (Invoke-RpAs $rp.Clerk GET "$GatewayUrl/api/v1/accounts/chart/accounts/$($rp.Sales)").Json.data
    $fields = [ordered]@{ groupId = $a.groupId; code = $a.code; name = $a.name; description = $a.description; isContra = $a.isContra; statementClassificationCode = $a.statementClassificationCode
        cashFlowCategory = 'Investing'; isPostingAllowed = $a.isPostingAllowed; controlKind = $a.controlKind; sortOrder = $a.sortOrder }
    $u = Invoke-RpAs $rp.Clerk PUT "$GatewayUrl/api/v1/accounts/chart/accounts/$($rp.Sales)" @{ account = $fields; rowVersion = $a.rowVersion }
    Assert-Equal 200 $u.Code "account update ($($u.Body))"
    Wait-Until { (Get-RpScalar "select cash_flow_category from reporting.accounts where id = '$($rp.Sales)';") -eq 'Investing' } 60 'cash-flow category re-read'
    $cash = (Invoke-RpAs $rp.Clerk GET "$GatewayUrl/api/v1/accounts/chart/accounts/$($rp.Cash)").Json.data
    Assert-Equal 200 (Invoke-RpAs $rp.Clerk POST "$GatewayUrl/api/v1/accounts/chart/accounts/$($rp.Cash)/deactivate" @{ rowVersion = $cash.rowVersion }).Code 'deactivate 1111'
    Wait-Until { (Get-RpScalar "select active from reporting.accounts where id = '$($rp.Cash)';") -eq 'f' } 30 'deactivation applied'
    $s = Invoke-RpAs $rp.Clerk POST "$GatewayUrl/api/v1/accounts/parties" @{ code = "S-$rpTag"; name = 'RT reporting supplier'; partyType = 'Customer'; creditDays = 10; receivableAccountId = $rp.Receivable }
    Assert-Equal 201 $s.Code "second party ($($s.Body))"
    $rp.Second = $s.Json.data.id
    Wait-Until { (Get-RpScalar "select code||'|'||party_type from reporting.parties where id = '$($rp.Second)';") -eq "S-$rpTag|Customer" } 30 'party created'
    $p = (Invoke-RpAs $rp.Clerk GET "$GatewayUrl/api/v1/accounts/parties/$($rp.Second)").Json.data
    $body = @{ party = @{ code = $p.code; name = 'RT reporting party renamed'; partyType = 'Customer'; creditDays = 10; receivableAccountId = $rp.Receivable; category = 'WHOLESALE' }; rowVersion = $p.rowVersion }
    Assert-Equal 200 (Invoke-RpAs $rp.Clerk PUT "$GatewayUrl/api/v1/accounts/parties/$($rp.Second)" $body).Code 'party update'
    Wait-Until { (Get-RpScalar "select name||'|'||category from reporting.parties where id = '$($rp.Second)';") -eq 'RT reporting party renamed|WHOLESALE' } 60 'name from the event, category re-read'
    Wait-Until { (Get-RpScalar "select (chart_sync_requested_at is null and calendar_sync_requested_at is null and party_sync_requested_at is null)::text from reporting.reporting_companies where organization_id = '$($rp.Company)';") -eq 'true' } 60 'no sync request pending'
}

Invoke-TestCase 'RP-05' 'Idempotent, order-safe consumers: the same PartyUpdatedV1 again (same event id) and an outdated one (older occurred-at) change nothing; a newer one is applied' {
    $capture = "rt-capture-rp-$rpTag"
    Invoke-Mq PUT "/exchanges/nexora/$(ConvertTo-UriPart $rpPartyUpdatedExchange)" @{ type = 'fanout'; durable = $true; auto_delete = $false } | Out-Null
    New-CaptureQueue $capture $rpPartyUpdatedExchange
    try {
        $p = (Invoke-RpAs $rp.Clerk GET "$GatewayUrl/api/v1/accounts/parties/$($rp.Second)").Json.data
        $body = @{ party = @{ code = $p.code; name = 'RT reporting v3'; partyType = 'Customer'; creditDays = 10; receivableAccountId = $rp.Receivable; category = 'WHOLESALE' }; rowVersion = $p.rowVersion }
        Assert-Equal 200 (Invoke-RpAs $rp.Clerk PUT "$GatewayUrl/api/v1/accounts/parties/$($rp.Second)" $body).Code 'party renamed v3'
        Wait-Until { (Get-RpScalar "select name from reporting.parties where id = '$($rp.Second)';") -eq 'RT reporting v3' } 30 'v3 applied'
        Wait-Until { $script:RpCaptured = @(Get-CapturedMessages $capture | Where-Object { $_.Text -like "*$($rp.Second)*" }); $script:RpCaptured.Count -ge 1 } 20 'captured PartyUpdatedV1'
        $template = $script:RpCaptured[0]
        $original = $template.Text | ConvertFrom-Json
        function Send-RpUpdated([string] $EventId, [datetime] $OccurredAt, [string] $Name) {
            $payload = $template.Text | ConvertFrom-Json
            $payload.eventId = $EventId
            $payload.occurredAt = $OccurredAt.ToUniversalTime().ToString('o')
            $payload.name = $Name
            $messageId = [guid]::NewGuid().ToString()
            Send-ToEventQueue $template $messageId ($payload | ConvertTo-Json -Compress -Depth 6) $rpPartyUpdatedQueue
            $messageId
        }

        $dup = Send-RpUpdated $original.eventId ([datetime]::Parse($original.occurredAt).AddMinutes(1)) 'RT duplicate'
        Wait-Until { (Get-RpScalar "select count(*) from wolverine.wolverine_incoming_envelopes where id = '$dup' and status = 'Handled';") -eq '1' } 30 'duplicate handled'
        Assert-Equal 'RT reporting v3' (Get-RpScalar "select name from reporting.parties where id = '$($rp.Second)';") 'same event id not applied again'

        $stale = [guid]::NewGuid().ToString()
        Send-RpUpdated $stale ((Get-Date).AddDays(-1)) 'RT stale' | Out-Null
        Wait-Until { (Get-RpScalar "select count(*) from reporting.processed_integration_events where event_id = '$stale';") -eq '1' } 30 'outdated event processed'
        Assert-Equal 'RT reporting v3' (Get-RpScalar "select name from reporting.parties where id = '$($rp.Second)';") 'outdated event not applied'

        $fresh = [guid]::NewGuid().ToString()
        Send-RpUpdated $fresh ((Get-Date).AddMinutes(5)) 'RT newer' | Out-Null
        Wait-Until { (Get-RpScalar "select name from reporting.parties where id = '$($rp.Second)';") -eq 'RT newer' } 30 'newer event applied'
    }
    finally {
        Remove-CaptureQueue $capture
    }
}

Invoke-TestCase 'RP-06' 'Ledger events: a 1200-line opening journal is published as three LedgerEntriesPostedV1 chunks (500/500/200, every GL id once); a reversal carries the reversed type; open-item changes publish growing versions (create 1, allocate 2, reverse allocation 3)' {
    $ledgerQueue = "rt-capture-rp-ledger-$rpTag"
    $itemQueue = "rt-capture-rp-items-$rpTag"
    foreach ($x in @(@($rpLedgerExchange, $ledgerQueue), @($rpOpenItemExchange, $itemQueue))) {
        Invoke-Mq PUT "/exchanges/nexora/$(ConvertTo-UriPart $x[0])" @{ type = 'fanout'; durable = $true; auto_delete = $false } | Out-Null
        New-CaptureQueue $x[1] $x[0]
    }
    try {
        # Opening journal: 600 x Dr bank 10, 600 x Cr share capital 10 (balanced, no difference account needed).
        # A plain array: Windows PowerShell 5.1 ConvertTo-Json cannot serialise a generic List.
        $lines = @(1..600 | ForEach-Object { New-RpLine $rp.Bank 10 0 }) + @(1..600 | ForEach-Object { New-RpLine $rp.Capital 0 10 })
        $o = Invoke-RpAs $rp.Clerk PUT "$GatewayUrl/api/v1/accounts/opening-balances" @{ narration = "RT reporting opening $rpTag"; lines = $lines }
        Assert-Equal 200 $o.Code "opening draft ($("$($o.Body)" -replace '^(.{0,300}).*$', '$1'))"
        $rp.Opening = $o.Json.data.journal.id
        Assert-Equal 200 (Invoke-RpAs $rp.Clerk POST "$GatewayUrl/api/v1/accounts/opening-balances/finalise" @{ rowVersion = $o.Json.data.journal.rowVersion }).Code 'finalise'
        Wait-Until { (Invoke-RpAs $rp.Clerk GET "$GatewayUrl/api/v1/accounts/journals/$($rp.Opening)").Json.data.status -eq 'Approved' } 60 'automatic approval'
        Assert-Equal 200 (Invoke-RpAs $rp.Clerk POST "$GatewayUrl/api/v1/accounts/journals/$($rp.Opening)/post").Code 'post the opening journal'

        $script:RpChunks = @()
        Wait-Until { $script:RpChunks += @(Get-CapturedMessages $ledgerQueue | ForEach-Object { $_.Text | ConvertFrom-Json } | Where-Object { $_.journalId -eq $rp.Opening }); $script:RpChunks.Count -ge 3 } 30 'three chunks captured'
        $chunks = @($script:RpChunks | Sort-Object chunkIndex)
        $ids = @($chunks | ForEach-Object { $_.lines } | ForEach-Object { $_.glEntryId })
        Assert-Equal '3|0,1,2|3,3,3|500,500,200|Opening' "$($chunks.Count)|$(($chunks.chunkIndex) -join ',')|$(($chunks.chunkCount) -join ',')|$(($chunks | ForEach-Object { @($_.lines).Count }) -join ',')|$($chunks[0].journalType)" 'chunk layout'
        Assert-Equal "1200|1200|$(Get-RpEngineScalar "select count(*) from engine.gl_entries where journal_id = '$($rp.Opening)';")" "$($ids.Count)|$(@($ids | Select-Object -Unique).Count)|1200" 'every GL row exactly once'

        # Invoice (party line) and credit note: two open items, version 1.
        $rp.Invoice = Invoke-RpJournal @((New-RpLine $rp.Receivable 500 0 $rp.Customer "INV-$rpTag"), (New-RpLine $rp.Sales 0 500)) '2026-01-15'
        $rp.CreditNote = Invoke-RpJournal @((New-RpLine $rp.Sales 100 0), (New-RpLine $rp.Receivable 0 100 $rp.Customer "CN-$rpTag")) '2026-01-20'
        $inv = Get-RpEngineScalar "select id from engine.open_items where journal_id = '$($rp.Invoice)';"
        $cn = Get-RpEngineScalar "select id from engine.open_items where journal_id = '$($rp.CreditNote)';"
        $a = Invoke-RpAs $rp.Clerk POST "$GatewayUrl/api/v1/accounts/allocations" @{ partyId = $rp.Customer; items = @(@{ debitOpenItemId = $inv; creditOpenItemId = $cn; amount = 100 }) }
        Assert-Equal 201 $a.Code "allocate ($($a.Body))"
        Assert-Equal 200 (Invoke-RpAs $rp.Clerk POST "$GatewayUrl/api/v1/accounts/allocations/$($a.Json.data[0].id)/reverse" @{ reason = 'RT reporting reverse' }).Code 'reverse the allocation'
        $script:RpItems = @()
        Wait-Until { $script:RpItems += @(Get-CapturedMessages $itemQueue | ForEach-Object { $_.Text | ConvertFrom-Json } | Where-Object { $_.openItemId -in @($inv, $cn) }); $script:RpItems.Count -ge 6 } 30 'six open-item events captured'
        $invEvents = @($script:RpItems | Where-Object openItemId -eq $inv | Sort-Object version)
        Assert-Equal '1:500:Open,2:400:PartlyAllocated,3:500:Open' (($invEvents | ForEach-Object { "$($_.version):$([double]$_.openAmount):$($_.status)" }) -join ',') 'invoice versions'
        Assert-Equal '1:100:Open,2:0:Settled,3:100:Open' ((@($script:RpItems | Where-Object openItemId -eq $cn | Sort-Object version) | ForEach-Object { "$($_.version):$([double]$_.openAmount):$($_.status)" }) -join ',') 'credit note versions'
        Assert-Equal '3|3' (Get-RpEngineScalar "select string_agg(change_version::text, '|' order by id) from engine.open_items where id in ('$inv','$cn');") 'Engine change_version matches the last event'

        # Reversal of a General journal: its event names the reversed type (journal class decided by Reporting).
        $plain = Invoke-RpJournal @((New-RpLine $rp.Bank 50 0), (New-RpLine $rp.Capital 0 50)) '2026-01-25'
        $rv = (Invoke-RpAs $rp.Clerk GET "$GatewayUrl/api/v1/accounts/journals/$plain").Json.data.rowVersion
        $r = Invoke-RpAs $rp.Clerk POST "$GatewayUrl/api/v1/accounts/journals/$plain/reverse" @{ rowVersion = $rv }
        Assert-Equal 200 $r.Code "reverse ($($r.Body))"
        $rp.Reversal = $r.Json.data.reversalJournalId
        $script:RpRev = @()
        Wait-Until { $script:RpRev += @(Get-CapturedMessages $ledgerQueue | ForEach-Object { $_.Text | ConvertFrom-Json } | Where-Object { $_.journalId -eq $rp.Reversal }); $script:RpRev.Count -ge 1 } 30 'reversal event captured'
        Assert-Equal "Reversal|General|$plain|2" "$($script:RpRev[0].journalType)|$($script:RpRev[0].reversalOfJournalType)|$($script:RpRev[0].reversalOfJournalId)|$(@($script:RpRev[0].lines).Count)" 'reversal facts'
    }
    finally {
        Remove-CaptureQueue $ledgerQueue
        Remove-CaptureQueue $itemQueue
    }
}

Invoke-TestCase 'RP-07' 'Ledger feed (gRPC): Reporting service identity pages completely in id order and agrees with the GL rows, balances, open items and parties; Engine identity, a user token and anonymous are refused' {
    $token = Get-RpServiceToken 'nexora-reporting' 'ReportingServiceClientSecret'
    $payload = $token.Split('.')[1].Replace('-', '+').Replace('_', '/'); while ($payload.Length % 4) { $payload += '=' }
    $claims = [Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($payload)) | ConvertFrom-Json
    Assert-Equal 'nexora-reporting|True|False' "$($claims.client_id)|$(@($claims.nexora_perm) -contains 'accounts.ledger.feed')|$(@($claims.nexora_perm) -contains 'accounts.event.resolve')" 'reporting client claims'
    $gl = Get-RpEngineScalar "select count(*)||'|'||sum(base_debit)::numeric(19,2)||'|'||sum(base_credit)::numeric(19,2) from engine.gl_entries where organization_id = '$($rp.Company)';"
    $glParts = $gl.Split('|')
    $pages = [Math]::Max(1, [Math]::Ceiling([int]$glParts[0] / 97))   # the server reads limit + 1 rows to know whether more follow
    $f = Invoke-RpFeed $token 97
    Assert-Equal ("OK:{0}|{1}|True|{2}|{3}" -f $glParts[0], $pages, [double]$glParts[1], [double]$glParts[2]) ($f['entries'] -replace '\|[^|]*$', '') 'entries: every row once, ordered, totals equal the GL'
    Assert-True ($f['entries'] -like '*Opening:*' -and $f['entries'] -like '*Reversal:General*' -and $f['entries'] -like '*General:*') "journal types and reversal facts in the feed ($($f['entries']))"
    $bal = Get-RpEngineScalar "select count(*)||'|'||sum(debit_total)::numeric(19,2)||'|'||sum(credit_total)::numeric(19,2) from engine.account_balances where organization_id = '$($rp.Company)';"
    $balParts = $bal.Split('|')
    Assert-Equal ("OK:{0}|{1}|{2}" -f $balParts[0], [double]$balParts[1], [double]$balParts[2]) $f['balances'] 'balances equal account_balances'
    $items = Get-RpEngineScalar "select count(*)||'|'||max(change_version)||'|'||sum(open_amount)::numeric(19,2) from engine.open_items where organization_id = '$($rp.Company)';"
    $itemParts = $items.Split('|')
    Assert-Equal ("OK:{0}|{1}|{2}" -f $itemParts[0], $itemParts[1], [double]$itemParts[2]) $f['openitems'] 'open items equal the Engine'
    Assert-Equal "OK:2" ($f['parties'] -replace '\|.*$', '') 'two parties'
    Assert-Equal 'Unauthenticated' $f['anonymous'] 'anonymous refused'

    $engineToken = Get-RpServiceToken 'nexora-engine' 'EngineServiceClientSecret'
    Assert-Equal 'PermissionDenied' (Invoke-RpFeed $engineToken 10)['entries'] 'a service client without accounts.ledger.feed'
    Assert-Equal 'PermissionDenied' (Invoke-RpFeed $rp.Clerk.Token 10)['entries'] 'a user token'
}

Invoke-TestCase 'RP-08' 'Guards and permissions: an open-item update that does not raise change_version and a delete are refused by the trigger (owner role); status API 403 without reports.projection.view' {
    $item = Get-RpEngineScalar "select id from engine.open_items where journal_id = '$($rp.Invoice)';"
    $same = Invoke-Sql "update engine.open_items set open_amount = open_amount where id = '$item';" -Database $rpEngineDb -AllowFailure
    Assert-True ($same.Code -ne 0 -and $same.Output -like '*change_version must increase*') "unchanged version refused ($($same.Output))"
    $del = Invoke-Sql "delete from engine.open_items where id = '$item';" -Database $rpEngineDb -AllowFailure
    Assert-True ($del.Code -ne 0 -and $del.Output -like '*cannot be deleted*') "delete refused ($($del.Output))"
    Assert-Equal 403 (Invoke-RpAs $rp.Other GET "$rpReportsUrl/status").Code 'no reports.projection.view'
    Assert-Equal 200 (Invoke-RpAs $rp.Viewer GET "$rpReportsUrl/status").Code 'viewer'
}

# ---- C2: ledger projections (ReportingProjections.md s1.3, C2 plan s2) --------------------------------------------------
$rpLedgerQueue = "nexora-reporting.$rpLedgerExchange"
$rpOpenItemQueue = "nexora-reporting.$rpOpenItemExchange"

# GL rows of the company: count | sum debit | sum credit | digest of the ids (same text on both sides).
function Get-RpLedgerDigest { Get-RpScalar "select count(*)||'|'||coalesce(sum(debit),0)||'|'||coalesce(sum(credit),0)||'|'||coalesce(md5(string_agg(gl_entry_id::text, ',' order by gl_entry_id)),'') from reporting.ledger_lines where organization_id = '$($rp.Company)';" }
function Get-RpEngineLedgerDigest { Get-RpEngineScalar "select count(*)||'|'||coalesce(sum(base_debit),0)||'|'||coalesce(sum(base_credit),0)||'|'||coalesce(md5(string_agg(id::text, ',' order by id)),'') from engine.gl_entries where organization_id = '$($rp.Company)';" }
# Open items: count | sum open | digest of id:version:status.
function Get-RpItemsDigest { Get-RpScalar "select count(*)||'|'||coalesce(sum(open_amount),0)||'|'||coalesce(md5(string_agg(id::text||':'||version||':'||status, ',' order by id)),'') from reporting.open_items where organization_id = '$($rp.Company)';" }
function Get-RpEngineItemsDigest { Get-RpEngineScalar "select count(*)||'|'||coalesce(sum(open_amount),0)||'|'||coalesce(md5(string_agg(id::text||':'||change_version||':'||status, ',' order by id)),'') from engine.open_items where organization_id = '$($rp.Company)';" }
# Keys whose stored balance differs from the sum of the stored lines (must always be 0).
function Get-RpBalanceMismatches {
    Get-RpScalar @"
select count(*) from (select organization_unit_id, ledger_account_id, period_id, journal_class, sum(debit) d, sum(credit) c from reporting.ledger_lines where organization_id = '$($rp.Company)' group by 1, 2, 3, 4) l
full join (select * from reporting.period_balances where organization_id = '$($rp.Company)') b using (organization_unit_id, ledger_account_id, period_id, journal_class)
where l.d is distinct from b.debit_total or l.c is distinct from b.credit_total;
"@
}
function Wait-RpInSync([int] $Seconds = 60) {
    Wait-Until { (Get-RpLedgerDigest) -eq (Get-RpEngineLedgerDigest) -and (Get-RpItemsDigest) -eq (Get-RpEngineItemsDigest) } $Seconds 'Reporting ledger and open items equal to the Engine'
}

Invoke-TestCase 'RP-10' 'Ledger lines: one row per Engine GL row (same ids, totals) for every journal type posted so far; period balances equal the sum of the stored lines for every key; line counter and data-as-of follow the newest posting' {
    Wait-RpLive
    Wait-RpInSync
    Assert-Equal '0' (Get-RpBalanceMismatches) 'every balance = sum of its lines'
    Assert-Equal (Get-RpScalar "select count(*)||'|'||max(posted_at) from reporting.ledger_lines where organization_id = '$($rp.Company)';") (Get-RpScalar "select ledger_line_count||'|'||last_posted_at from reporting.reporting_companies where organization_id = '$($rp.Company)';") 'counter and data-as-of'
    $s = (Invoke-RpAs $rp.Viewer GET "$rpReportsUrl/status").Json.data
    Assert-Equal "$(Get-RpScalar "select count(*) from reporting.ledger_lines where organization_id = '$($rp.Company)';")" "$($s.ledgerLines)" 'status: ledger lines'
    Assert-True ([bool]$s.freshness.dataAsOf) 'status: data as of'
    Assert-True ((Get-RpScalar "select string_agg(distinct journal_type, ',' order by journal_type) from reporting.ledger_lines where organization_id = '$($rp.Company)';") -like '*General*Opening*Reversal*') 'General, Opening and Reversal journals stored'
}

Invoke-TestCase 'RP-11' 'Journal classes: opening lines Opening, everything else Regular; a year close gives the closing journal class Closing and its reversal (year re-open) Closing too; balances carry the class; P&L movement excluding Closing keeps the profit' {
    Assert-Equal '1200' (Get-RpScalar "select count(*) from reporting.ledger_lines where journal_id = '$($rp.Opening)' and journal_class = 'Opening';") 'opening lines Opening'
    Assert-Equal '0' (Get-RpScalar "select count(*) from reporting.ledger_lines where organization_id = '$($rp.Company)' and journal_type in ('General','Reversal') and journal_class <> 'Regular';") 'general journals and their reversals Regular'
    # Year close: Retained Earnings flagged, FY2027 created, Jan-Nov closed, Dec soft-closed.
    $re = Get-RpAccount '3200'
    $a = (Invoke-RpAs $rp.Clerk GET "$GatewayUrl/api/v1/accounts/chart/accounts/$re").Json.data
    $fields = [ordered]@{ groupId = $a.groupId; code = $a.code; name = $a.name; description = $a.description; isContra = $a.isContra; statementClassificationCode = $a.statementClassificationCode
        cashFlowCategory = $a.cashFlowCategory; isPostingAllowed = $a.isPostingAllowed; controlKind = $a.controlKind; sortOrder = $a.sortOrder; isRetainedEarnings = $true }
    Assert-Equal 200 (Invoke-RpAs $rp.Clerk PUT "$GatewayUrl/api/v1/accounts/chart/accounts/$re" @{ account = $fields; rowVersion = $a.rowVersion }).Code 'Retained Earnings flagged'
    $years = "$GatewayUrl/api/v1/accounts/years"
    Assert-Equal 201 (Invoke-RpAs $rp.Clerk POST $years @{ code = 'FY2027'; startDate = '2027-01-01' }).Code 'FY2027 created'
    $fy = @((Invoke-RpAs $rp.Clerk GET $years).Json.data | Where-Object code -eq 'FY2026')[0]
    foreach ($m in 1..12) {
        $name = (Get-Date -Year 2026 -Month $m -Day 1).ToString('MMM yyyy', [Globalization.CultureInfo]::InvariantCulture)
        $p = @((Invoke-RpAs $rp.Clerk GET "$years/$($fy.id)/periods").Json.data | Where-Object name -eq $name)[0]
        if ($p.status -eq 'Future') { Assert-Equal 200 (Invoke-RpAs $rp.Clerk POST "$GatewayUrl/api/v1/accounts/periods/$($p.id)/open" @{ rowVersion = $p.rowVersion }).Code "open $name"; $p = @((Invoke-RpAs $rp.Clerk GET "$years/$($fy.id)/periods").Json.data | Where-Object name -eq $name)[0] }
        Assert-Equal 200 (Invoke-RpAs $rp.Clerk POST "$GatewayUrl/api/v1/accounts/periods/$($p.id)/soft-close" @{ rowVersion = $p.rowVersion }).Code "soft-close $name"
        if ($m -le 11) { $p = @((Invoke-RpAs $rp.Clerk GET "$years/$($fy.id)/periods").Json.data | Where-Object name -eq $name)[0]; Assert-Equal 200 (Invoke-RpAs $rp.Clerk POST "$GatewayUrl/api/v1/accounts/periods/$($p.id)/close" @{ rowVersion = $p.rowVersion }).Code "close $name" }
    }
    $fy = @((Invoke-RpAs $rp.Clerk GET $years).Json.data | Where-Object code -eq 'FY2026')[0]
    Assert-Equal 200 (Invoke-RpAs $rp.Clerk POST "$years/$($fy.id)/close" @{ rowVersion = $fy.rowVersion }).Code 'close FY2026'
    Wait-Until { (@((Invoke-RpAs $rp.Clerk GET $years).Json.data | Where-Object code -eq 'FY2026')[0]).status -eq 'Closed' } 90 'FY2026 Closed'
    $closing = Get-RpEngineScalar "select id from engine.journals where organization_id = '$($rp.Company)' and journal_type = 'Closing';"
    Wait-RpInSync
    Assert-Equal "Closing|$(Get-RpEngineScalar "select count(*) from engine.gl_entries where journal_id = '$closing';")" (Get-RpScalar "select string_agg(distinct journal_class, ',')||'|'||count(*) from reporting.ledger_lines where journal_id = '$closing';") 'closing journal lines Closing'
    # The P&L movement of FY2026 without Closing still shows the profit (sales 500 - 100 = 400 credit); with Closing it is zero.
    $sales = Get-RpAccount '4100'
    Assert-Equal '400.0000|0.0000' (Get-RpScalar "select sum(credit_total - debit_total) filter (where journal_class <> 'Closing')||'|'||sum(credit_total - debit_total) from reporting.period_balances where organization_id = '$($rp.Company)' and ledger_account_id = '$sales';") 'sales: profit kept without Closing, zero after the close'
    # Re-open: the reversal of the closing journal is Closing as well.
    $fy = @((Invoke-RpAs $rp.Clerk GET $years).Json.data | Where-Object code -eq 'FY2026')[0]
    Assert-Equal 200 (Invoke-RpAs $rp.Clerk POST "$years/$($fy.id)/reopen" @{ rowVersion = $fy.rowVersion; reason = 'RT reporting journal classes' }).Code 're-open FY2026'
    Wait-Until { (@((Invoke-RpAs $rp.Clerk GET $years).Json.data | Where-Object code -eq 'FY2026')[0]).status -eq 'Open' } 90 'FY2026 Open again'
    $reversal = Get-RpEngineScalar "select id from engine.journals where reversal_of_journal_id = '$closing';"
    Wait-RpInSync
    Assert-Equal 'Reversal|Closing' (Get-RpScalar "select string_agg(distinct journal_type, ',')||'|'||string_agg(distinct journal_class, ',') from reporting.ledger_lines where journal_id = '$reversal';") 'closing reversal stays Closing'
    Assert-Equal '0' (Get-RpBalanceMismatches) 'balances carry the class of their lines'
    Assert-Equal '400.0000' (Get-RpScalar "select sum(credit_total - debit_total) from reporting.period_balances where organization_id = '$($rp.Company)' and ledger_account_id = '$sales';") 'sales back to 400 after the re-open'
    # FY2026 periods stay closed: the next tests post into January 2027.
    $fy27 = @((Invoke-RpAs $rp.Clerk GET $years).Json.data | Where-Object code -eq 'FY2027')[0]
    $jan = @((Invoke-RpAs $rp.Clerk GET "$years/$($fy27.id)/periods").Json.data | Where-Object name -eq 'Jan 2027')[0]
    if ($jan.status -eq 'Future') { Assert-Equal 200 (Invoke-RpAs $rp.Clerk POST "$GatewayUrl/api/v1/accounts/periods/$($jan.id)/open" @{ rowVersion = $jan.rowVersion }).Code 'open Jan 2027' }
}

Invoke-TestCase 'RP-12' 'Duplicates: a LedgerEntriesPostedV1 delivered again with the same event id, and again with a new event id carrying the same GL rows, adds nothing (lines, balances, counter unchanged)' {
    $capture = "rt-capture-rp-dup-$rpTag"
    Invoke-Mq PUT "/exchanges/nexora/$(ConvertTo-UriPart $rpLedgerExchange)" @{ type = 'fanout'; durable = $true; auto_delete = $false } | Out-Null
    New-CaptureQueue $capture $rpLedgerExchange
    try {
        $j = Invoke-RpJournal @((New-RpLine $rp.Bank 77 0), (New-RpLine $rp.Capital 0 77)) '2027-01-10'
        Wait-Until { $script:RpDup = @(Get-CapturedMessages $capture | Where-Object { $_.Text -like "*$j*" }); $script:RpDup.Count -ge 1 } 20 'captured the event'
        Wait-RpInSync
        $before = "$(Get-RpLedgerDigest)|$(Get-RpScalar "select ledger_line_count||'|'||(select sum(debit_total)||':'||sum(credit_total) from reporting.period_balances where organization_id = '$($rp.Company)') from reporting.reporting_companies where organization_id = '$($rp.Company)';")"
        $template = $script:RpDup[0]
        $same = [guid]::NewGuid().ToString()
        Send-ToEventQueue $template $same $null $rpLedgerQueue
        Wait-Until { (Get-RpScalar "select count(*) from wolverine.wolverine_incoming_envelopes where id = '$same' and status = 'Handled';") -eq '1' } 30 'same event id handled'
        $payload = $template.Text | ConvertFrom-Json
        $payload.eventId = [guid]::NewGuid().ToString()
        $newId = [guid]::NewGuid().ToString()
        Send-ToEventQueue $template $newId ($payload | ConvertTo-Json -Compress -Depth 8) $rpLedgerQueue
        Wait-Until { (Get-RpScalar "select count(*) from reporting.processed_integration_events where event_id = '$($payload.eventId)';") -eq '1' } 30 'new event id processed'
        $after = "$(Get-RpLedgerDigest)|$(Get-RpScalar "select ledger_line_count||'|'||(select sum(debit_total)||':'||sum(credit_total) from reporting.period_balances where organization_id = '$($rp.Company)') from reporting.reporting_companies where organization_id = '$($rp.Company)';")"
        Assert-Equal $before $after 'nothing added by either duplicate'
        Assert-Equal '0' (Get-RpBalanceMismatches) 'balances still equal the lines'
    }
    finally { Remove-CaptureQueue $capture }
}

Invoke-TestCase 'RP-13' 'Out-of-order open items: a captured version 2 replayed after version 3 is ignored; an item first seen at version 3 is stored and a later version 2 of it is ignored' {
    $capture = "rt-capture-rp-ooo-$rpTag"
    Invoke-Mq PUT "/exchanges/nexora/$(ConvertTo-UriPart $rpOpenItemExchange)" @{ type = 'fanout'; durable = $true; auto_delete = $false } | Out-Null
    New-CaptureQueue $capture $rpOpenItemExchange
    $fake = [guid]::NewGuid().ToString()
    try {
        $inv = Invoke-RpJournal @((New-RpLine $rp.Receivable 300 0 $rp.Customer "INV2-$rpTag"), (New-RpLine $rp.Sales 0 300)) '2027-01-11'
        $cn = Invoke-RpJournal @((New-RpLine $rp.Sales 50 0), (New-RpLine $rp.Receivable 0 50 $rp.Customer "CN2-$rpTag")) '2027-01-12'
        $invItem = Get-RpEngineScalar "select id from engine.open_items where journal_id = '$inv';"
        $cnItem = Get-RpEngineScalar "select id from engine.open_items where journal_id = '$cn';"
        $a = Invoke-RpAs $rp.Clerk POST "$GatewayUrl/api/v1/accounts/allocations" @{ partyId = $rp.Customer; items = @(@{ debitOpenItemId = $invItem; creditOpenItemId = $cnItem; amount = 50 }) }
        Assert-Equal 201 $a.Code "allocate ($($a.Body))"
        Assert-Equal 200 (Invoke-RpAs $rp.Clerk POST "$GatewayUrl/api/v1/accounts/allocations/$($a.Json.data[0].id)/reverse" @{ reason = 'RT reporting out of order' }).Code 'reverse the allocation'
        Wait-Until { (Get-RpScalar "select version||'|'||open_amount from reporting.open_items where id = '$invItem';") -eq '3|300.0000' } 30 'invoice at version 3'
        Wait-Until { $script:RpOoo = @(Get-CapturedMessages $capture | ForEach-Object { [pscustomobject]@{ M = $_; P = ($_.Text | ConvertFrom-Json) } } | Where-Object { $_.P.openItemId -eq $invItem }); $script:RpOoo.Count -ge 3 } 20 'captured the invoice versions'
        $v2 = @($script:RpOoo | Where-Object { $_.P.version -eq 2 })[0]
        $p = $v2.M.Text | ConvertFrom-Json; $p.eventId = [guid]::NewGuid().ToString()
        Send-ToEventQueue $v2.M ([guid]::NewGuid().ToString()) ($p | ConvertTo-Json -Compress -Depth 6) $rpOpenItemQueue
        Wait-Until { (Get-RpScalar "select count(*) from reporting.processed_integration_events where event_id = '$($p.eventId)';") -eq '1' } 30 'late version 2 processed'
        Assert-Equal '3|300.0000|Open' (Get-RpScalar "select version||'|'||open_amount||'|'||status from reporting.open_items where id = '$invItem';") 'version 3 kept'

        # An item first seen at version 3, then its version 2 (delivery order reversed).
        foreach ($version in 3, 2) {
            $f = $v2.M.Text | ConvertFrom-Json
            $f.eventId = [guid]::NewGuid().ToString(); $f.openItemId = $fake; $f.version = $version; $f.openAmount = 300 - 10 * $version
            Send-ToEventQueue $v2.M ([guid]::NewGuid().ToString()) ($f | ConvertTo-Json -Compress -Depth 6) $rpOpenItemQueue
            Wait-Until { (Get-RpScalar "select count(*) from reporting.processed_integration_events where event_id = '$($f.eventId)';") -eq '1' } 30 "fabricated version $version processed"
        }
        Assert-Equal '3|270.0000' (Get-RpScalar "select version||'|'||open_amount from reporting.open_items where id = '$fake';") 'first-seen version 3 kept, later version 2 ignored'
    }
    finally {
        Remove-CaptureQueue $capture
        Invoke-Sql "delete from reporting.open_items where id = '$fake';" -Database $rpDb | Out-Null   # test-only row, not in the Engine
    }
}

Invoke-TestCase 'RP-14' 'Initial load with history: the company ledger wiped from Reporting and the company set back to NotLoaded is loaded again through an InitialLoad shadow run; ledger, balances and open items equal the Engine' {
    foreach ($table in 'ledger_lines', 'period_balances', 'open_items') { Invoke-Sql "delete from reporting.$table where organization_id = '$($rp.Company)';" -Database $rpDb | Out-Null }
    Invoke-Sql "update reporting.reporting_companies set status = 'NotLoaded', ledger_line_count = 0, last_posted_at = null, next_attempt_at = null where organization_id = '$($rp.Company)';" -Database $rpDb | Out-Null
    Wait-RpLive 120
    Assert-Equal (Get-RpEngineLedgerDigest) (Get-RpLedgerDigest) 'ledger equals the Engine'
    Assert-Equal (Get-RpEngineItemsDigest) (Get-RpItemsDigest) 'open items equal the Engine (versions included)'
    Assert-Equal '0' (Get-RpBalanceMismatches) 'balances rebuilt from the lines'
    Assert-Equal 'InitialLoad|Completed' (Get-RpScalar "select kind||'|'||status from reporting.rebuild_runs where organization_id = '$($rp.Company)' order by requested_at desc limit 1;") 'InitialLoad run completed'
    Assert-Equal '0|0' (Get-RpScalar "select (select count(*) from reporting.ledger_lines_shadow)||'|'||(select count(*) from reporting.open_items_shadow);") 'no shadow rows left'
}

if ($IncludeOutageTests) {
    Invoke-TestCase 'RP-09' 'Outage: with the Engine stopped a load fails (company stays Loading with the reason and a retry time); after the restart the load completes and the company is Live again' {
        $engineProject = Join-Path $NexoraApiRoot 'src\Services\AccountingEngine\Nexora.AccountingEngine.Api'
        $stopped = $false
        try {
            Stop-TestService $script:engineService
            $stopped = $true
            Wait-Until { -not (Test-NexoraPortInUse 7162) } 30 'Engine stopped'
            Invoke-Sql "update reporting.reporting_companies set status = 'NotLoaded', next_attempt_at = null where organization_id = '$($rp.Company)';" -Database $rpDb | Out-Null
            Wait-Until { (Get-RpScalar "select status||'|'||(fault_message is not null)::text||'|'||(next_attempt_at is not null)::text from reporting.reporting_companies where organization_id = '$($rp.Company)';") -eq 'Loading|true|true' } 60 'load failed and scheduled for retry'
            $s = (Invoke-RpAs $rp.Viewer GET "$rpReportsUrl/status").Json.data
            Assert-True ("$($s.faultMessage)" -like '*Accounting Engine*') "status shows the reason ($($s.faultMessage))"
            $script:engineService = Start-TestService 'engine' $engineProject 7161 $testRetries
            $stopped = $false
            Wait-Until { (Invoke-Api GET "$EngineUrl/health/ready" -NoAuth).Code -eq 200 } 90 'Engine readiness'
            Wait-RpLive 120
            Assert-Equal 'true' (Get-RpScalar "select (fault_message is null)::text from reporting.reporting_companies where organization_id = '$($rp.Company)';") 'fault cleared'
        }
        finally {
            if ($stopped) { $script:engineService = Start-TestService 'engine' $engineProject 7161 $testRetries }
            Wait-Until { (Invoke-Api GET "$EngineUrl/health/ready" -NoAuth).Code -eq 200 } 90 'Engine readiness'
        }
    }
}
