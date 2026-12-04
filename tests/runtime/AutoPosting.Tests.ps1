<#
.SYNOPSIS
    Automatic posting pipeline runtime tests (Phase 2B, Sprint 12 C8). Dot-sourced by Invoke-RuntimeTests.ps1.

.DESCRIPTION
    AP-00..AP-08 (+ AP-09 with -IncludeOutageTests) (AccountingEventMapping.md s1.4-s1.7, exits X1 / X2): schema and
    catalogue; the Development harness of the Sample service publishes events; the same CustomerAdvanceReceivedV1 sent
    three times gives exactly one Auto journal and one Advance open item (X1); an unmapped sales invoice becomes a
    posting exception mapping.missing and is reprocessed after the mapping is added (X2); an unknown customer becomes
    party.unknown and is discarded with a reason; invalid amounts give payload.invalid; an open exception blocks the
    period close; the reconciliation finds no differences; Auto journals can be reversed; permissions. Outage:
    Accounting Configuration down -> the event is dead-lettered with nothing posted and posts after recovery and replay.

    Each run creates its own company (USD) with the standard chart (1112 Bank, 1121 Trade receivables, 4100 Sales),
    FY2026, customer C and a bank account. The harness is called on the Sample service (port 7101) as the administrator.

    Author: admin@nexroa.com
    Copyright: (c) 2026 NEXORA
#>

$apTag = [guid]::NewGuid().ToString('N').Substring(0, 6)
$ap = @{}
$apDb = 'nexora_acct_engine'
$apHarness = "$SampleUrl/api/v1/dev/accounting-events"
$apExceptions = "$GatewayUrl/api/v1/accounts/posting-exceptions"
$apPermissions = @('accounts.event.view', 'accounts.event.configure', 'accounts.year.view', 'accounts.period.close', 'accounts.period.open',
    'accounts.posting-exception.view', 'accounts.posting-exception.reprocess', 'accounts.posting-exception.discard', 'accounts.posting-reconciliation.view',
    'accounts.journal.view', 'accounts.journal.reverse', 'accounts.party.view', 'accounts.party.create', 'accounts.bank.view', 'accounts.bank.configure')

function Get-ApScalar([string] $Sql) { Get-SqlScalar $Sql $apDb }
# Wolverine's tables in the Engine database belong to its runtime role.
function Get-ApWolverineScalar([string] $Sql) { (Invoke-Sql $Sql -Scalar -Database $apDb -Role $NexoraEngineAppRole | Out-String).Trim() }

function New-ApUser([string] $Name, [string[]] $Permissions) {
    $username = "rt.$apTag.$Name"
    $r = Invoke-Api POST "$UserAdminUrl/api/v1/users" (@{ username = $username; email = "$username@rt.nexora.local"; firstName = 'RT'; lastName = $Name; organizationIds = @($ap.Company); defaultOrganizationId = $ap.Company } | ConvertTo-Json -Compress)
    Assert-Equal 201 $r.Code "create $username ($($r.Body))"
    $id = $r.Json.data.id
    Wait-Until { (Get-SqlScalar "select identity_status from useradmin.users where id = '$id';" 'nexora_useradmin') -eq 'Provisioned' } 60 "provisioning of $username"
    $role = (Invoke-Api POST "$UserAdminUrl/api/v1/roles" (@{ code = "RT_AP_$($apTag)_$Name".ToUpper(); name = "RT autopost $apTag $Name" } | ConvertTo-Json -Compress)).Json.data
    Assert-Equal 200 (Invoke-Api PUT "$UserAdminUrl/api/v1/roles/$($role.id)/permissions" (@{ permissionKeys = @($Permissions); rowVersion = $role.rowVersion } | ConvertTo-Json -Compress)).Code "permissions of $Name"
    Assert-Equal 200 (Invoke-Api PUT "$UserAdminUrl/api/v1/users/$id/roles" (@{ organizationId = $ap.Company; roleIds = @($role.id) } | ConvertTo-Json -Compress)).Code "role of $Name"
    $password = New-PolicyPassword
    Invoke-Sql "update identity.user_credentials set password_hash = '$(New-PasswordHashV3 $password)', must_change_password = false where user_id = '$id';" -Database 'nexora_identity' | Out-Null
    $login = Invoke-Login $username $password
    Assert-Equal 200 $login.Code "login of $username"
    [pscustomobject]@{ Id = $id; Username = $username; Token = $login.Json.data.accessToken }
}

function Invoke-ApAs($User, [string] $Method, [string] $Url, $Body = $null) {
    $json = if ($null -eq $Body) { $null } else { $Body | ConvertTo-Json -Compress -Depth 8 }
    Invoke-Api $Method $Url $json @{ Authorization = "Bearer $($User.Token)" } -NoAuth
}

function Assert-ApError($Response, [int] $Status, [string] $Code, [string] $What) {
    Assert-Equal $Status $Response.Code "$What status ($($Response.Body))"
    Assert-True (@($Response.Json.errors | ForEach-Object { $_.code }) -contains $Code) "$What error code $Code ($($Response.Body))"
}

function Get-ApAccount([string] $Code) { Get-SqlScalar "select id from acctcfg.ledger_accounts where organization_id = '$($ap.Company)' and code = '$Code';" 'nexora_acct_config' }

function New-ApDocument([string] $Number, [string] $Date = '2026-01-20', $Party = $null, $Bank = $null) {
    @{ organizationUnitId = $ap.Company; sourceModule = 'Sales'; sourceDocumentType = 'RtDocument'; sourceDocumentId = "$Number-$apTag"; documentNumber = "$Number-$apTag"; documentDate = $Date
       narration = "RT $Number"; partyId = $Party; bankAccountId = $Bank; paymentMethod = 'CASH'; dueDate = '2026-02-19' }
}

# Publishes one contract through the Sample harness as the administrator; returns the event id.
function Send-ApEvent([string] $Contract, [hashtable] $Payload, $EventId = $null) {
    $Payload.organizationId = $ap.Company
    $body = @{ contract = $Contract; payload = $Payload; eventId = $EventId } | ConvertTo-Json -Compress -Depth 8
    $r = Invoke-Api POST $apHarness $body
    Assert-Equal 200 $r.Code "harness publish ($($r.Body))"
    $r.Json.data.eventId
}

function Wait-ApProcessed([string] $EventId, [string] $Outcome) {
    Wait-Until { (Get-ApScalar "select outcome from engine.processed_accounting_events where source_event_id = '$EventId';") -eq $Outcome } 60 "event $EventId $Outcome"
}

function Get-ApException([string] $EventId) { Get-ApScalar "select id from engine.posting_exceptions where source_event_id = '$EventId' order by created_at desc limit 1;" }

function Get-ApPeriod([string] $Name) {
    $year = (Invoke-ApAs $ap.Clerk GET "$GatewayUrl/api/v1/accounts/years").Json.data | Where-Object code -eq 'FY2026'
    @((Invoke-ApAs $ap.Clerk GET "$GatewayUrl/api/v1/accounts/years/$($year.id)/periods").Json.data | Where-Object name -eq $Name)[0]
}

# ---- Set-up --------------------------------------------------------------------------------------------------------
$apTypes = @{}
foreach ($t in (Invoke-Api GET "$UserAdminUrl/api/v1/organization-unit-types").Json.data) { $apTypes[$t.code] = $t.id }
$apEnterprise = Get-SqlScalar "select id from useradmin.organization_units where parent_id is null;" 'nexora_useradmin'
$apCreated = Invoke-Api POST "$UserAdminUrl/api/v1/organizations" (@{ typeId = $apTypes['COMPANY']; parentId = $apEnterprise; code = "RT-AP-$apTag"; name = "RT autopost $apTag"; baseCurrencyCode = 'USD' } | ConvertTo-Json -Compress)
$ap.Company = $apCreated.Json.data.id

Write-Host "`n[AP] Automatic posting pipeline" -ForegroundColor Cyan

Invoke-TestCase 'AP-00' 'Set-up: company, standard chart, FY2026, customer C, bank account; advance mappings (Dr BankAccount, Cr PartyControl); a clerk and a viewer' {
    Assert-True ([bool]$ap.Company) "company created ($($apCreated.Body))"
    $setup = New-ApUser 'setup' @('accounts.coa.apply-template', 'accounts.coa.view', 'accounts.year.view', 'accounts.year.create')
    Assert-Equal 200 (Invoke-ApAs $setup POST "$GatewayUrl/api/v1/accounts/chart/apply-template" @{ templateCode = 'STANDARD-IFRS' }).Code 'chart applied'
    Assert-Equal 201 (Invoke-ApAs $setup POST "$GatewayUrl/api/v1/accounts/years" @{ code = 'FY2026'; startDate = '2026-01-01' }).Code 'FY2026 created'
    foreach ($a in @(@('BankLedger', '1112'), @('Receivable', '1121'), @('Sales', '4100'))) { $ap[$a[0]] = Get-ApAccount $a[1] }
    $ap.Clerk = New-ApUser 'clerk' $apPermissions
    $ap.Viewer = New-ApUser 'viewer' @('accounts.posting-exception.view')
    $c = Invoke-ApAs $ap.Clerk POST "$GatewayUrl/api/v1/accounts/parties" @{ code = "C-$apTag"; name = 'RT autopost customer'; partyType = 'Customer'; creditDays = 30; receivableAccountId = $ap.Receivable }
    Assert-Equal 201 $c.Code "customer ($($c.Body))"
    $ap.Customer = $c.Json.data.id
    $ap.Bank = (Invoke-ApAs $ap.Clerk POST "$GatewayUrl/api/v1/accounts/bank-accounts" @{ kind = 'Bank'; ledgerAccountId = $ap.BankLedger; name = "RT bank $apTag" }).Json.data.id
    foreach ($rule in @(@('Dr', 'BankAccount'), @('Cr', 'PartyControl'))) {
        $r = Invoke-ApAs $ap.Clerk POST "$GatewayUrl/api/v1/accounts/events/mappings" @{ eventCode = 'CUSTOMER_ADVANCE_RECEIVED'; component = 'Amount'; side = $rule[0]; accountSource = 'Role'; accountRole = $rule[1] }
        Assert-Equal 201 $r.Code "mapping $($rule[0]) ($($r.Body))"
    }
}

Invoke-TestCase 'AP-01' 'Schema and catalogue: processed_accounting_events, posting_exceptions, ux_journals_source_event_id, ux_posting_exceptions_open_event; four permissions; the harness needs authentication' {
    Assert-Equal '2' (Get-ApScalar "select count(*) from information_schema.tables where table_schema = 'engine' and table_name in ('processed_accounting_events','posting_exceptions');") 'tables'
    Assert-Equal '2' (Get-ApScalar "select count(*) from pg_indexes where schemaname = 'engine' and indexname in ('ux_journals_source_event_id','ux_posting_exceptions_open_event');") 'unique indexes'
    Assert-Equal '4' (Get-SqlScalar "select count(*) from useradmin.permissions where (key like 'accounts.posting-exception.%' or key = 'accounts.posting-reconciliation.view') and active;" 'nexora_useradmin') 'permissions'
    Assert-Equal 401 (Invoke-Api POST $apHarness '{"contract":"CustomerAdvanceReceivedV1","payload":{}}' -NoAuth).Code 'harness without a token'
}

Invoke-TestCase 'AP-02' 'Idempotency (X1): one CustomerAdvanceReceivedV1 sent three times with the same event id -> exactly one Auto journal (AJ-FY2026-000001, actor system:accounting-events) and one Advance open item' {
    $id = [guid]::NewGuid().ToString()
    $payload = @{ document = (New-ApDocument 'ADV1' '2026-01-20' $ap.Customer $ap.Bank); amount = 500 }
    1..3 | ForEach-Object { $null = Send-ApEvent 'CustomerAdvanceReceivedV1' $payload $id }
    Wait-ApProcessed $id 'Posted'
    Start-Sleep -Seconds 3   # let the two duplicates arrive
    Assert-Equal '1' (Get-ApScalar "select count(*) from engine.journals where source_event_id = '$id';") 'one journal'
    Assert-Equal "Auto|Posted|AJ-FY2026-000001|system:accounting-events|ADV1-$apTag" (Get-ApScalar "select journal_type||'|'||status||'|'||number||'|'||created_by||'|'||source_document_id from engine.journals where source_event_id = '$id';") 'Auto journal posted'
    $journal = Get-ApScalar "select id from engine.journals where source_event_id = '$id';"
    Assert-Equal '1|Advance|Cr|500' (Get-ApScalar "select count(*)||'|'||max(kind)||'|'||max(side)||'|'||max(original_amount)::numeric(19,0) from engine.open_items where journal_id = '$journal';") 'one Advance open item'
    $ap.AdvanceJournal = $journal
}

Invoke-TestCase 'AP-03' 'Missing mapping (X2): an unmapped sales invoice becomes an open exception mapping.missing (nothing posted); after the mapping is added, reprocess posts it (Reprocessed, journal linked, Invoice open item)' {
    $id = Send-ApEvent 'SalesInvoicePostedV1' @{ document = (New-ApDocument 'INV1' '2026-01-21' $ap.Customer); grossAmount = 1000; netAmount = 1000; taxAmount = 0; discountAmount = 0 }
    Wait-ApProcessed $id 'Exception'
    $ex = Get-ApException $id
    Assert-Equal 'Open|mapping.missing|1|0' (Get-ApScalar "select status||'|'||reason_code||'|'||attempts||'|'||(select count(*) from engine.journals where source_event_id = '$id') from engine.posting_exceptions where id = '$ex';") 'open exception, nothing posted'
    $list = @((Invoke-ApAs $ap.Viewer GET "$($apExceptions)?status=Open").Json.data.items | Where-Object id -eq $ex)
    Assert-Equal 1 $list.Count 'listed for the viewer'
    Assert-Equal 201 (Invoke-ApAs $ap.Clerk POST "$GatewayUrl/api/v1/accounts/events/mappings" @{ eventCode = 'SALES_INVOICE_POSTED'; component = 'GrossAmount'; side = 'Dr'; accountSource = 'Role'; accountRole = 'PartyControl' }).Code 'gross mapping'
    Assert-Equal 201 (Invoke-ApAs $ap.Clerk POST "$GatewayUrl/api/v1/accounts/events/mappings" @{ eventCode = 'SALES_INVOICE_POSTED'; component = 'NetAmount'; side = 'Cr'; accountSource = 'Fixed'; ledgerAccountId = $ap.Sales }).Code 'net mapping'
    $r = Invoke-ApAs $ap.Clerk POST "$apExceptions/$ex/reprocess"
    Assert-Equal "200|True|Reprocessed" "$($r.Code)|$($r.Json.data.posted)|$($r.Json.data.status)" "reprocess ($($r.Body))"
    Assert-Equal "Reprocessed|2|$($r.Json.data.journalId)" (Get-ApScalar "select status||'|'||attempts||'|'||journal_id from engine.posting_exceptions where id = '$ex';") 'exception resolved'
    Assert-Equal 'Posted|Invoice|1000' (Get-ApScalar "select p.outcome||'|'||o.kind||'|'||o.original_amount::numeric(19,0) from engine.processed_accounting_events p join engine.open_items o on o.journal_id = p.journal_id where p.source_event_id = '$id';") 'processed Posted, Invoice open item'
    Wait-Until { (Get-SqlScalar "select count(*) from audit.audit_records where action = 'accounts.posting-exception.reprocessed' and entity_id = '$ex';" 'nexora_audit') -eq '1' } 30 'reprocess audited'
}

Invoke-TestCase 'AP-04' 'Unknown customer -> party.unknown; discard needs a reason of 10+ characters (400), then Discarded and audited; a second delivery of the event is ignored' {
    $eventId = [guid]::NewGuid().ToString()
    $payload = @{ document = (New-ApDocument 'ADV2' '2026-01-22' ([guid]::NewGuid().ToString()) $ap.Bank); amount = 70 }
    $null = Send-ApEvent 'CustomerAdvanceReceivedV1' $payload $eventId
    Wait-ApProcessed $eventId 'Exception'
    $ex = Get-ApException $eventId
    Assert-Equal 'party.unknown' (Get-ApScalar "select reason_code from engine.posting_exceptions where id = '$ex';") 'reason'
    $rv = (Invoke-ApAs $ap.Clerk GET "$apExceptions/$ex").Json.data.rowVersion
    Assert-Equal 400 (Invoke-ApAs $ap.Clerk POST "$apExceptions/$ex/discard" @{ reason = 'short'; rowVersion = $rv }).Code 'short reason'
    Assert-Equal 403 (Invoke-ApAs $ap.Viewer POST "$apExceptions/$ex/discard" @{ reason = 'RT not a real customer'; rowVersion = $rv }).Code 'viewer cannot discard'
    $d = Invoke-ApAs $ap.Clerk POST "$apExceptions/$ex/discard" @{ reason = 'RT not a real customer'; rowVersion = $rv }
    Assert-Equal 'Discarded' "$($d.Json.data.status)" "discard ($($d.Body))"
    Wait-Until { (Get-SqlScalar "select count(*) from audit.audit_records where action = 'accounts.posting-exception.discarded' and entity_id = '$ex';" 'nexora_audit') -eq '1' } 30 'discard audited'
    $null = Send-ApEvent 'CustomerAdvanceReceivedV1' $payload $eventId
    Start-Sleep -Seconds 3
    Assert-Equal '1' (Get-ApScalar "select count(*) from engine.posting_exceptions where source_event_id = '$eventId';") 'no second exception for the same event'
}

Invoke-TestCase 'AP-05' 'Invalid event: negative amounts become payload.invalid; nothing posted' {
    $id = Send-ApEvent 'CustomerAdvanceReceivedV1' @{ document = (New-ApDocument 'ADV3' '2026-01-23' $ap.Customer $ap.Bank); amount = -5 }
    Wait-ApProcessed $id 'Exception'
    Assert-Equal 'payload.invalid|0' (Get-ApScalar "select reason_code||'|'||(select count(*) from engine.journals where source_event_id = '$id') from engine.posting_exceptions where source_event_id = '$id';") 'payload.invalid'
    $ap.InvalidException = Get-ApException $id
}

Invoke-TestCase 'AP-06' 'Period close (P2B-Q10): an open exception dated in January blocks closing January (409); the soft close is undone afterwards' {
    $jan = Get-ApPeriod 'Jan 2026'
    $s = Invoke-ApAs $ap.Clerk POST "$GatewayUrl/api/v1/accounts/periods/$($jan.id)/soft-close" @{ rowVersion = $jan.rowVersion }
    Assert-Equal 200 $s.Code "soft-close January ($($s.Body))"
    $c = Invoke-ApAs $ap.Clerk POST "$GatewayUrl/api/v1/accounts/periods/$($jan.id)/close" @{ rowVersion = $s.Json.data.rowVersion }
    Assert-ApError $c 409 'period.pending_journals' 'close with an open exception'
    Assert-True ($c.Body -like '*open posting exceptions 1*') "message counts the exception ($($c.Body))"
    Assert-Equal 'Open' (Invoke-ApAs $ap.Clerk POST "$GatewayUrl/api/v1/accounts/periods/$($jan.id)/open" @{ rowVersion = $s.Json.data.rowVersion }).Json.data.status 'soft close undone'
}

Invoke-TestCase 'AP-07' 'Reconciliation finds no differences for the company; Auto journals are listed with type Auto and can be reversed (the Advance open item becomes Reversed)' {
    $r = Invoke-ApAs $ap.Clerk GET "$GatewayUrl/api/v1/accounts/posting-reconciliation"
    Assert-Equal 200 $r.Code "reconciliation ($($r.Body))"
    Assert-Equal 0 @($r.Json.data | Where-Object { $_.kind -ne 'stale_exception' }).Count 'no differences'
    $j = (Invoke-ApAs $ap.Clerk GET "$GatewayUrl/api/v1/accounts/journals/$($ap.AdvanceJournal)").Json.data
    Assert-Equal 'Auto' $j.journalType 'listed as Auto'
    Assert-Equal 200 (Invoke-ApAs $ap.Clerk POST "$GatewayUrl/api/v1/accounts/journals/$($ap.AdvanceJournal)/reverse" @{ rowVersion = $j.rowVersion }).Code 'reverse the Auto journal'
    Assert-Equal 'Reversed' (Get-ApScalar "select status from engine.open_items where journal_id = '$($ap.AdvanceJournal)';") 'advance reversed'
}

Invoke-TestCase 'AP-08' 'Bulk reprocess answers per item; the harness is Development-only and needs sample.harness.publish (viewer 403)' {
    $r = Invoke-ApAs $ap.Clerk POST "$apExceptions/reprocess" @{ ids = @($ap.InvalidException, [guid]::NewGuid().ToString()) }
    Assert-Equal "200|2|False|payload.invalid|NotFound" "$($r.Code)|$(@($r.Json.data).Count)|$($r.Json.data[0].posted)|$($r.Json.data[0].reasonCode)|$($r.Json.data[1].status)" "bulk outcomes ($($r.Body))"
    Assert-Equal '2' (Get-ApScalar "select attempts from engine.posting_exceptions where id = '$($ap.InvalidException)';") 'attempts counted'
    Assert-Equal 403 (Invoke-ApAs $ap.Viewer POST $apHarness @{ contract = 'CustomerAdvanceReceivedV1'; payload = @{} }).Code 'viewer cannot use the harness'
}

if ($IncludeOutageTests) {
    Invoke-TestCase 'AP-09' 'Outage: Accounting Configuration down -> the event is retried and dead-lettered with nothing posted; after recovery the replay posts it' {
        $acctCfgProject = Join-Path $NexoraApiRoot 'src\Services\AccountingConfig\Nexora.AccountingConfig.Api'
        $stopped = $false
        try {
            Stop-TestService $script:acctCfgService
            $stopped = $true
            Wait-Until { -not (Test-NexoraPortInUse 7152) } 30 'Accounting Configuration stopped'
            $id = Send-ApEvent 'CustomerAdvanceReceivedV1' @{ document = (New-ApDocument 'ADV9' '2026-01-24' $ap.Customer $ap.Bank); amount = 90 }
            Wait-Until { [int](Get-ApWolverineScalar "select count(*) from wolverine.wolverine_dead_letters where message_type like '%CustomerAdvanceReceivedV1%' and encode(body, 'escape') like '%ADV9-$apTag%';") -ge 1 } 90 'event dead-lettered'
            Assert-Equal '0|0' (Get-ApScalar "select (select count(*) from engine.journals where source_event_id = '$id')||'|'||(select count(*) from engine.processed_accounting_events where source_event_id = '$id');") 'nothing posted, not marked processed'
            $script:acctCfgService = Start-TestService 'acctcfg' $acctCfgProject 7151 $testRetries
            $stopped = $false
            Wait-Until { (Invoke-Api GET "$AcctCfgUrl/health/ready" -NoAuth).Code -eq 200 } 90 'Accounting Configuration readiness'
            $dl = Get-ApWolverineScalar "select id from wolverine.wolverine_dead_letters where message_type like '%CustomerAdvanceReceivedV1%' and encode(body, 'escape') like '%ADV9-$apTag%' limit 1;"
            Assert-Equal 202 (Invoke-Api POST "$EngineUrl/api/v1/admin/dead-letters/$dl/replay").Code 'replay accepted'
            Wait-ApProcessed $id 'Posted'
        }
        finally {
            if ($stopped) {
                $script:acctCfgService = Start-TestService 'acctcfg' $acctCfgProject 7151 $testRetries
                Wait-Until { (Invoke-Api GET "$AcctCfgUrl/health/ready" -NoAuth).Code -eq 200 } 90 'Accounting Configuration readiness after restart'
            }
        }
    }
}
