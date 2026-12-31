<#
.SYNOPSIS
    Automatic posting pipeline runtime tests (Phase 2B, Sprint 12 C8). Dot-sourced by Invoke-RuntimeTests.ps1.

.DESCRIPTION
    AP-00..AP-22 (+ AP-09 with -IncludeOutageTests) (AccountingEventMapping.md s1.4-s1.7, exits X1 / X2): schema and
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
    Assert-Equal 200 (Invoke-Api PUT "$UserAdminUrl/api/v1/roles/$($role.id)/permissions" (@{ permissionKeys = @(Get-RtPartyPermissions $Permissions); rowVersion = $role.rowVersion } | ConvertTo-Json -Compress)).Code "permissions of $Name"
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
    $c = New-RtParty $ap.Clerk @{ code = "C-$apTag"; name = 'RT autopost customer'; partyType = 'Customer'; creditDays = 30; receivableAccountId = $ap.Receivable }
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

Invoke-TestCase 'AP-10' 'Category lines (W2): STOCK_ADJUSTMENT_POSTED with lines of three item categories posts one balanced Auto journal, one line per resolved line, the category rule winning for its category; an unmapped category event becomes mapping.missing naming the category; an event without categories posts as before' {
    $inventory = Get-ApAccount '1131'
    $necklace = Get-ApAccount '1141'
    $adjustment = Get-ApAccount '5100'
    $rules = @(
        @('Increase', 'Dr', $inventory, $null), @('Increase', 'Cr', $adjustment, $null), @('Decrease', 'Dr', $adjustment, $null), @('Decrease', 'Cr', $inventory, $null),
        @('Decrease', 'Cr', $necklace, 'NECKLACE'))
    foreach ($rule in $rules) {
        $r = Invoke-ApAs $ap.Clerk POST "$GatewayUrl/api/v1/accounts/events/mappings" @{ eventCode = 'STOCK_ADJUSTMENT_POSTED'; component = $rule[0]; side = $rule[1]; accountSource = 'Fixed'; ledgerAccountId = $rule[2]; itemCategory = $rule[3] }
        Assert-Equal 201 $r.Code "mapping $($rule[0]) $($rule[1]) $($rule[3]) ($($r.Body))"
    }

    $doc = @{ organizationUnitId = $ap.Company; sourceModule = 'Inventory'; sourceDocumentType = 'StockAdjustment'; sourceDocumentId = "SA1-$apTag"; documentNumber = "SA1-$apTag"; documentDate = '2026-01-24'
        narration = $null; partyId = $null; bankAccountId = $null; paymentMethod = $null; dueDate = $null }
    $lines = @(@{ component = 'Decrease'; amount = 9500; itemCategory = 'NECKLACE' }, @{ component = 'Decrease'; amount = 300; itemCategory = 'RING' }, @{ component = 'Increase'; amount = 1200; itemCategory = 'BULLION' })
    $id = Send-ApEvent 'StockAdjustmentPostedV1' @{ document = $doc; lines = $lines }
    Wait-ApProcessed $id 'Posted'
    Assert-Equal '1|Auto|Posted|Inventory|StockAdjustment' (Get-ApScalar "select count(*)||'|'||max(journal_type)||'|'||max(status)||'|'||max(source_module)||'|'||max(source_document_type) from engine.journals where source_event_id = '$id';") 'one Auto journal'
    $journal = Get-ApScalar "select id from engine.journals where source_event_id = '$id';"
    Assert-Equal '6|11000.00|11000.00' (Get-ApScalar "select count(*)||'|'||sum(debit)::numeric(19,2)||'|'||sum(credit)::numeric(19,2) from engine.journal_lines where journal_id = '$journal';") 'six lines, balanced'
    Assert-Equal "9500.00|Decrease NECKLACE SA1-$apTag" (Get-ApScalar "select credit::numeric(19,2)||'|'||description from engine.journal_lines where journal_id = '$journal' and ledger_account_id = '$necklace';") 'category rule wins for NECKLACE'
    Assert-Equal '1200.00|300.00' (Get-ApScalar "select sum(debit)::numeric(19,2)||'|'||sum(credit)::numeric(19,2) from engine.journal_lines where journal_id = '$journal' and ledger_account_id = '$inventory';") 'company-wide rule for RING and BULLION'

    $melt = Send-ApEvent 'MetalLossPostedV1' @{ document = ($doc.Clone() | ForEach-Object { $_.sourceDocumentType = 'Melt'; $_.sourceDocumentId = "ML1-$apTag"; $_.documentNumber = "ML1-$apTag"; $_ }); lines = @(@{ component = 'InputCost'; amount = 1000; itemCategory = 'RING' }, @{ component = 'OutputCost'; amount = 1000; itemCategory = 'BULLION' }) }
    Wait-ApProcessed $melt 'Exception'
    $m = Get-ApScalar "select reason_code||'|'||message from engine.posting_exceptions where source_event_id = '$melt';"
    Assert-True ($m -like 'mapping.missing|*InputCost Cr (RING)*') "missing side names the category ($m)"

    $adv = Send-ApEvent 'CustomerAdvanceReceivedV1' @{ document = (New-ApDocument 'ADV9' '2026-01-24' $ap.Customer $ap.Bank); amount = 75 }
    Wait-ApProcessed $adv 'Posted'
    Assert-Equal "2|75.00|Amount ADV9-$apTag" (Get-ApScalar "select count(*)||'|'||sum(debit)::numeric(19,2)||'|'||min(description) from engine.journal_lines l join engine.journals j on j.id = l.journal_id where j.source_event_id = '$adv';") 'event without categories posts as before'
}

Invoke-TestCase 'AP-11' 'Supplier bills (C5, SupplierBills.md 1.10): PURCHASE_BILL_POSTED with two item categories, IGST and a negative round-off posts one balanced Auto journal (category rule wins) and a payable Invoice open item with the bill number and due date; the 2B PURCHASE_INVOICE_POSTED posts exactly as before' {
    $payable = Get-ApAccount '2111'
    $inventory = Get-ApAccount '1131'
    $necklace = Get-ApAccount '1141'
    $inputTax = Get-ApAccount '2131'
    $expense = Get-ApAccount '6300'   # a postable expense account of the standard chart (6000 is the expense root)
    foreach ($a in @($payable, $inventory, $necklace, $inputTax, $expense)) { Assert-True ([bool]$a) 'standard chart accounts found' }
    $s = New-RtParty $ap.Clerk @{ code = "S-$apTag"; name = 'RT autopost supplier'; partyType = 'Supplier'; creditDays = 45; payableAccountId = $payable }
    Assert-Equal 201 $s.Code "supplier ($($s.Body))"
    $supplier = $s.Json.data.id
    $rules = @(
        @('MetalValue', 'Dr', 'Fixed', $inventory, $null), @('JewelleryValue', 'Dr', 'Fixed', $inventory, $null), @('JewelleryValue', 'Dr', 'Fixed', $necklace, 'NECKLACE'),
        @('IGST', 'Dr', 'Fixed', $inputTax, $null), @('RoundOffDebit', 'Dr', 'Fixed', $expense, $null), @('RoundOffCredit', 'Cr', 'Fixed', $expense, $null), @('Gross', 'Cr', 'Role', $null, $null))
    foreach ($rule in $rules) {
        $body = @{ eventCode = 'PURCHASE_BILL_POSTED'; component = $rule[0]; side = $rule[1]; accountSource = $rule[2]; itemCategory = $rule[4] }
        if ($rule[2] -eq 'Role') { $body.accountRole = 'PartyControl' } else { $body.ledgerAccountId = $rule[3] }
        $r = Invoke-ApAs $ap.Clerk POST "$GatewayUrl/api/v1/accounts/events/mappings" $body
        Assert-Equal 201 $r.Code "mapping $($rule[0]) $($rule[1]) $($rule[4]) ($($r.Body))"
    }

    $number = "PB/RT/$apTag"
    $doc = @{ organizationUnitId = $ap.Company; sourceModule = 'Purchasing'; sourceDocumentType = 'SupplierBill'; sourceDocumentId = [guid]::NewGuid().ToString(); documentNumber = $number
        documentDate = '2026-01-25'; narration = "Supplier bill $number - RT autopost supplier - their no. RGP-$apTag"; partyId = $supplier; bankAccountId = $null; paymentMethod = $null; dueDate = '2026-03-05' }
    $lines = @(
        @{ component = 'MetalValue'; amount = 50000; itemCategory = 'BULLION' }, @{ component = 'JewelleryValue'; amount = 30000; itemCategory = 'NECKLACE' },
        @{ component = 'JewelleryValue'; amount = 10000; itemCategory = 'RING' }, @{ component = 'IGST'; amount = 2700; itemCategory = $null },
        @{ component = 'RoundOffCredit'; amount = 0.40; itemCategory = $null }, @{ component = 'Gross'; amount = 92699.60; itemCategory = $null })
    $id = Send-ApEvent 'PurchaseBillAccountingPostedV1' @{ document = $doc; lines = $lines }
    Wait-ApProcessed $id 'Posted'
    Assert-Equal '1|Auto|Posted|Purchasing|SupplierBill' (Get-ApScalar "select count(*)||'|'||max(journal_type)||'|'||max(status)||'|'||max(source_module)||'|'||max(source_document_type) from engine.journals where source_event_id = '$id';") 'one Auto journal'
    $journal = Get-ApScalar "select id from engine.journals where source_event_id = '$id';"
    Assert-Equal '6|92700.00|92700.00' (Get-ApScalar "select count(*)||'|'||sum(debit)::numeric(19,2)||'|'||sum(credit)::numeric(19,2) from engine.journal_lines where journal_id = '$journal';") 'six lines, balanced'
    Assert-Equal '30000.00' (Get-ApScalar "select sum(debit)::numeric(19,2) from engine.journal_lines where journal_id = '$journal' and ledger_account_id = '$necklace';") 'category rule wins for NECKLACE'
    Assert-Equal '60000.00|2700.00|0.40' (Get-ApScalar "select (select sum(debit) from engine.journal_lines where journal_id = '$journal' and ledger_account_id = '$inventory')::numeric(19,2)||'|'||(select sum(debit) from engine.journal_lines where journal_id = '$journal' and ledger_account_id = '$inputTax')::numeric(19,2)||'|'||(select sum(credit) from engine.journal_lines where journal_id = '$journal' and ledger_account_id = '$expense')::numeric(19,2);") 'company-wide rules, input tax and round-off'
    Assert-Equal "1|Invoice|Cr|92699.60|$number|2026-03-05|$supplier|$payable" (Get-ApScalar "select count(*)||'|'||max(kind)||'|'||max(side)||'|'||max(original_amount)::numeric(19,2)||'|'||max(document_ref)||'|'||max(due_date)||'|'||max(party_id::text)||'|'||max(ledger_account_id::text) from engine.open_items where journal_id = '$journal';") 'payable Invoice open item with the bill number and due date'

    foreach ($rule in @(@('GrossAmount', 'Cr', 'Role', $null), @('NetAmount', 'Dr', 'Fixed', $expense), @('TaxAmount', 'Dr', 'Fixed', $inputTax))) {
        $body = @{ eventCode = 'PURCHASE_INVOICE_POSTED'; component = $rule[0]; side = $rule[1]; accountSource = $rule[2] }
        if ($rule[2] -eq 'Role') { $body.accountRole = 'PartyControl' } else { $body.ledgerAccountId = $rule[3] }
        Assert-Equal 201 (Invoke-ApAs $ap.Clerk POST "$GatewayUrl/api/v1/accounts/events/mappings" $body).Code "invoice mapping $($rule[0])"
    }
    $pi = New-ApDocument 'PI1' '2026-01-25' $supplier
    $pi.sourceModule = 'Purchasing'; $pi.paymentMethod = $null
    $inv = Send-ApEvent 'PurchaseInvoicePostedV1' @{ document = $pi; grossAmount = 1180; netAmount = 1000; taxAmount = 180; discountAmount = 0 }
    Wait-ApProcessed $inv 'Posted'
    $invJournal = Get-ApScalar "select id from engine.journals where source_event_id = '$inv';"
    Assert-Equal '3|1180.00|1180.00' (Get-ApScalar "select count(*)||'|'||sum(debit)::numeric(19,2)||'|'||sum(credit)::numeric(19,2) from engine.journal_lines where journal_id = '$invJournal';") 'purchase invoice journal as before'
    Assert-Equal "Invoice|Cr|1180.00|PI1-$apTag|2026-02-19" (Get-ApScalar "select kind||'|'||side||'|'||original_amount::numeric(19,2)||'|'||document_ref||'|'||due_date from engine.open_items where journal_id = '$invJournal';") 'purchase invoice open item as before'
}

Invoke-TestCase 'AP-12' 'Supplier payments (C6a, SupplierPayments.md 1.4): SUPPLIER_PAYMENT_MADE settles two bills by document ref across the Paid and EarlyDiscount party lines (Exact; Voucher allocations with the Auto journal; the rest stays open as an advance); a ref with no open item -> exception allocation.target_missing and an amount above the open one -> allocation.exceeds_open, nothing posted; reprocess after the cause is fixed posts it' {
    $payable = Get-ApAccount '2111'
    $otherIncome = Get-ApAccount '4910'
    foreach ($a in @($payable, $otherIncome)) { Assert-True ([bool]$a) 'standard chart accounts found' }
    $s = New-RtParty $ap.Clerk @{ code = "SP-$apTag"; name = 'RT autopost payee'; partyType = 'Supplier'; creditDays = 30; payableAccountId = $payable }
    Assert-Equal 201 $s.Code "supplier ($($s.Body))"
    $supplier = $s.Json.data.id
    foreach ($rule in @(@('Paid', 'Dr', 'Role', 'PartyControl'), @('Paid', 'Cr', 'Role', 'BankAccount'), @('EarlyDiscount', 'Dr', 'Role', 'PartyControl'), @('EarlyDiscount', 'Cr', 'Fixed', $otherIncome))) {
        $body = @{ eventCode = 'SUPPLIER_PAYMENT_MADE'; component = $rule[0]; side = $rule[1]; accountSource = $rule[2] }
        if ($rule[2] -eq 'Role') { $body.accountRole = $rule[3] } else { $body.ledgerAccountId = $rule[3] }
        $r = Invoke-ApAs $ap.Clerk POST "$GatewayUrl/api/v1/accounts/events/mappings" $body
        Assert-Equal 201 $r.Code "mapping $($rule[0]) $($rule[1]) ($($r.Body))"
    }
    # Bills through PURCHASE_BILL_POSTED (AP-11's mappings): payable Invoice open items with the bill number as the ref.
    $bill = {
        param([string] $Ref, [decimal] $Amount)
        $doc = @{ organizationUnitId = $ap.Company; sourceModule = 'Purchasing'; sourceDocumentType = 'SupplierBill'; sourceDocumentId = [guid]::NewGuid().ToString(); documentNumber = $Ref
            documentDate = '2026-01-26'; narration = "RT bill $Ref"; partyId = $supplier; bankAccountId = $null; paymentMethod = $null; dueDate = '2026-03-10' }
        $e = Send-ApEvent 'PurchaseBillAccountingPostedV1' @{ document = $doc; lines = @(@{ component = 'MetalValue'; amount = $Amount; itemCategory = 'BULLION' }, @{ component = 'Gross'; amount = $Amount; itemCategory = $null }) }
        Wait-ApProcessed $e 'Posted'
    }
    $payment = {
        param([string] $Number, [decimal] $Paid, [decimal] $Discount, [object[]] $Allocations)
        $doc = @{ organizationUnitId = $ap.Company; sourceModule = 'Purchasing'; sourceDocumentType = 'SupplierPayment'; sourceDocumentId = [guid]::NewGuid().ToString(); documentNumber = $Number
            documentDate = '2026-01-27'; narration = "RT payment $Number"; partyId = $supplier; bankAccountId = $ap.Bank; paymentMethod = 'BankTransfer'; dueDate = $null }
        $lines = @(@{ component = 'Paid'; amount = $Paid; itemCategory = $null })
        if ($Discount -gt 0) { $lines += @{ component = 'EarlyDiscount'; amount = $Discount; itemCategory = $null } }
        Send-ApEvent 'SupplierPaymentAccountingPostedV1' @{ document = $doc; lines = $lines; allocations = @($Allocations) }
    }
    $r1 = "PB/RT1/$apTag"; $r2 = "PB/RT2/$apTag"; $r3 = "PB/RT3/$apTag"
    & $bill $r1 1000
    & $bill $r2 500
    $open = { param([string] $Ref) Get-ApScalar "select open_amount::numeric(19,2)||'|'||status from engine.open_items where party_id = '$supplier' and document_ref = '$Ref';" }

    # Exact: R1 in full (980 money + 20 discount), R2 200 of 500. Party lines 1 300 + 20, 1 200 allocated -> 120 stays open (the advance).
    $id = & $payment "PP/RT1/$apTag" 1300 20 @(@{ documentRef = $r1; amount = 1000 }, @{ documentRef = $r2; amount = 200 })
    Wait-ApProcessed $id 'Posted'
    $journal = Get-ApScalar "select id from engine.journals where source_event_id = '$id';"
    Assert-Equal '1|Auto|Purchasing|SupplierPayment' (Get-ApScalar "select count(*)||'|'||max(journal_type)||'|'||max(source_module)||'|'||max(source_document_type) from engine.journals where source_event_id = '$id';") 'one Auto journal'
    Assert-Equal '4|1320.00|1320.00|20.00' (Get-ApScalar "select count(*)||'|'||sum(debit)::numeric(19,2)||'|'||sum(credit)::numeric(19,2)||'|'||coalesce(sum(credit) filter (where ledger_account_id = '$otherIncome'), 0)::numeric(19,2) from engine.journal_lines where journal_id = '$journal';") 'Dr payable 1300 + 20, Cr bank 1300, Cr other income 20'
    Assert-Equal '0.00|Settled' (& $open $r1) 'R1 settled'
    Assert-Equal '300.00|PartlyAllocated' (& $open $r2) 'R2 partly allocated'
    Assert-Equal '2|1200.00|Voucher' (Get-ApScalar "select count(*)||'|'||sum(amount)::numeric(19,2)||'|'||max(source) from engine.allocations where journal_id = '$journal' and reversed_at is null;") 'Voucher allocations with the Auto journal'
    Assert-Equal '120.00' (Get-ApScalar "select sum(open_amount)::numeric(19,2) from engine.open_items where journal_id = '$journal';") 'the rest of the party lines stays open (advance)'

    # A ref with no open item of this party: allocation.target_missing, nothing posted; the bill arrives; reprocess posts it.
    $missing = & $payment "PP/RT2/$apTag" 100 0 @(@{ documentRef = $r3; amount = 100 })
    Wait-ApProcessed $missing 'Exception'
    $ex = Get-ApException $missing
    Assert-Equal 'Open|allocation.target_missing|0' (Get-ApScalar "select status||'|'||reason_code||'|'||(select count(*) from engine.journals where source_event_id = '$missing') from engine.posting_exceptions where id = '$ex';") 'target_missing exception, nothing posted'
    & $bill $r3 100
    $r = Invoke-ApAs $ap.Clerk POST "$apExceptions/$ex/reprocess"
    Assert-Equal '200|True|Reprocessed' "$($r.Code)|$($r.Json.data.posted)|$($r.Json.data.status)" "reprocess ($($r.Body))"
    Assert-Equal '0.00|Settled' (& $open $r3) 'R3 settled by the reprocessed payment'

    # More than is open (R2 has 300): allocation.exceeds_open, nothing posted and nothing allocated.
    $over = & $payment "PP/RT3/$apTag" 400 0 @(@{ documentRef = $r2; amount = 400 })
    Wait-ApProcessed $over 'Exception'
    Assert-Equal 'Open|allocation.exceeds_open|0' (Get-ApScalar "select status||'|'||reason_code||'|'||(select count(*) from engine.journals where source_event_id = '$over') from engine.posting_exceptions where id = '$(Get-ApException $over)';") 'exceeds_open exception, nothing posted'
    Assert-Equal '300.00|PartlyAllocated' (& $open $r2) 'R2 unchanged'
}


Invoke-TestCase 'AP-13' 'Purchase returns (C6b, SupplierBills.md 2.4): PURCHASE_RETURN_POSTED posts Dr payable / Cr inventory and the debit becomes a CreditNote open item that settles the bill UpToOpen (in full while the bill is open, partly when less is open with the rest staying open, not at all when nothing of the ref is open), never a posting exception' {
    $payable = Get-ApAccount '2111'
    $inventory = Get-ApAccount '1131'
    foreach ($a in @($payable, $inventory)) { Assert-True ([bool]$a) 'standard chart accounts found' }
    $s = New-RtParty $ap.Clerk @{ code = "SR-$apTag"; name = 'RT autopost return supplier'; partyType = 'Supplier'; creditDays = 30; payableAccountId = $payable }
    Assert-Equal 201 $s.Code "supplier ($($s.Body))"
    $supplier = $s.Json.data.id
    foreach ($rule in @(@('Gross', 'Dr', 'Role', 'PartyControl'), @('MetalValue', 'Cr', 'Fixed', $inventory))) {
        $body = @{ eventCode = 'PURCHASE_RETURN_POSTED'; component = $rule[0]; side = $rule[1]; accountSource = $rule[2] }
        if ($rule[2] -eq 'Role') { $body.accountRole = $rule[3] } else { $body.ledgerAccountId = $rule[3] }
        $r = Invoke-ApAs $ap.Clerk POST "$GatewayUrl/api/v1/accounts/events/mappings" $body
        Assert-Equal 201 $r.Code "mapping $($rule[0]) $($rule[1]) ($($r.Body))"
    }
    $billRef = "PB/RT4/$apTag"
    $doc = @{ organizationUnitId = $ap.Company; sourceModule = 'Purchasing'; sourceDocumentType = 'SupplierBill'; sourceDocumentId = [guid]::NewGuid().ToString(); documentNumber = $billRef
        documentDate = '2026-01-26'; narration = "RT bill $billRef"; partyId = $supplier; bankAccountId = $null; paymentMethod = $null; dueDate = '2026-03-10' }
    Wait-ApProcessed (Send-ApEvent 'PurchaseBillAccountingPostedV1' @{ document = $doc; lines = @(@{ component = 'MetalValue'; amount = 1000; itemCategory = 'BULLION' }, @{ component = 'Gross'; amount = 1000; itemCategory = $null }) }) 'Posted'
    $return = {
        param([string] $Number, [decimal] $Amount, [string] $Ref)
        $d = @{ organizationUnitId = $ap.Company; sourceModule = 'Purchasing'; sourceDocumentType = 'PurchaseReturn'; sourceDocumentId = [guid]::NewGuid().ToString(); documentNumber = $Number
            documentDate = '2026-01-28'; narration = "RT debit note $Number"; partyId = $supplier; bankAccountId = $null; paymentMethod = $null; dueDate = $null }
        $id = Send-ApEvent 'PurchaseReturnAccountingPostedV1' @{ document = $d; lines = @(@{ component = 'MetalValue'; amount = $Amount; itemCategory = 'BULLION' }, @{ component = 'Gross'; amount = $Amount; itemCategory = $null })
            allocations = @(@{ documentRef = $Ref; amount = $Amount }) }
        Wait-ApProcessed $id 'Posted'
        Get-ApScalar "select id from engine.journals where source_event_id = '$id';"
    }
    $open = { param([string] $Ref) Get-ApScalar "select open_amount::numeric(19,2)||'|'||status from engine.open_items where party_id = '$supplier' and document_ref = '$Ref';" }
    $note = { param([string] $Journal) Get-ApScalar "select kind||'|'||side||'|'||original_amount::numeric(19,2)||'|'||open_amount::numeric(19,2)||'|'||status from engine.open_items where journal_id = '$Journal';" }

    # 300 of a bill open for 1 000: the debit note settles 300 of the bill and is itself settled.
    $j1 = & $return "DN/RT1/$apTag" 300 $billRef
    Assert-Equal '1|Auto|Purchasing|PurchaseReturn' (Get-ApScalar "select count(*)||'|'||max(journal_type)||'|'||max(source_module)||'|'||max(source_document_type) from engine.journals where id = '$j1';") 'one Auto journal'
    Assert-Equal "2|300.00|300.00|300.00|300.00" (Get-ApScalar "select count(*)||'|'||sum(debit)::numeric(19,2)||'|'||sum(credit)::numeric(19,2)||'|'||coalesce(sum(debit) filter (where ledger_account_id = '$payable'), 0)::numeric(19,2)||'|'||coalesce(sum(credit) filter (where ledger_account_id = '$inventory'), 0)::numeric(19,2) from engine.journal_lines where journal_id = '$j1';") 'Dr payable 300, Cr inventory 300'
    Assert-Equal 'CreditNote|Dr|300.00|0.00|Settled' (& $note $j1) 'a CreditNote open item on the debit side, settled'
    Assert-Equal '700.00|PartlyAllocated' (& $open $billRef) 'the bill partly allocated'
    Assert-Equal '1|300.00|Voucher' (Get-ApScalar "select count(*)||'|'||sum(amount)::numeric(19,2)||'|'||max(source) from engine.allocations where journal_id = '$j1' and reversed_at is null;") 'Voucher allocation with the Auto journal'

    # 800 when 700 is open: UpToOpen settles 700, the rest of the debit note stays open; no exception.
    $j2 = & $return "DN/RT2/$apTag" 800 $billRef
    Assert-Equal 'CreditNote|Dr|800.00|100.00|PartlyAllocated' (& $note $j2) 'the debit note keeps 100 open'
    Assert-Equal '0.00|Settled' (& $open $billRef) 'the bill settled'

    # Nothing of the ref is open any more: the debit note posts and stays open in full.
    $j3 = & $return "DN/RT3/$apTag" 50 $billRef
    Assert-Equal 'CreditNote|Dr|50.00|50.00|Open' (& $note $j3) 'nothing to settle: the debit note stays open'
    Assert-Equal '0' (Get-ApScalar "select count(*) from engine.allocations where journal_id = '$j3';") 'no allocation'
    Assert-Equal '0' (Get-ApScalar "select count(*) from engine.posting_exceptions p join engine.journals j on j.source_event_id = p.source_event_id where j.id in ('$j1','$j2','$j3');") 'no posting exception'
}

Invoke-TestCase 'AP-14' 'Karigar job work (C7a, KarigarJobWork.md 1.3 / 1.4): JOBWORK_METAL_ISSUED posts Dr stock with job workers / Cr inventory per category line; JOBWORK_METAL_RECEIVED posts Dr pieces, Cr metal consumed, Cr metal owed, Cr charges accrued, balanced; an unmapped MetalReturned becomes mapping.missing' {
    $inventory = Get-ApAccount '1131'
    $withKarigar = Get-ApAccount '1141'
    $metalPayable = Get-ApAccount '2141'
    $charges = Get-ApAccount '2121'
    foreach ($a in @($inventory, $withKarigar, $metalPayable, $charges)) { Assert-True ([bool]$a) 'standard chart accounts found' }
    $rules = @(@('JOBWORK_METAL_ISSUED', 'MetalIssued', 'Dr', $withKarigar), @('JOBWORK_METAL_ISSUED', 'MetalIssued', 'Cr', $inventory), @('JOBWORK_METAL_RECEIVED', 'PieceValue', 'Dr', $inventory),
        @('JOBWORK_METAL_RECEIVED', 'MetalConsumed', 'Cr', $withKarigar), @('JOBWORK_METAL_RECEIVED', 'MetalOwed', 'Cr', $metalPayable), @('JOBWORK_METAL_RECEIVED', 'JobWorkCharges', 'Cr', $charges))
    foreach ($rule in $rules) {
        $r = Invoke-ApAs $ap.Clerk POST "$GatewayUrl/api/v1/accounts/events/mappings" @{ eventCode = $rule[0]; component = $rule[1]; side = $rule[2]; accountSource = 'Fixed'; ledgerAccountId = $rule[3] }
        Assert-Equal 201 $r.Code "mapping $($rule[0]) $($rule[1]) $($rule[2]) ($($r.Body))"
    }
    $doc = { param([string] $Type, [string] $Number) @{ organizationUnitId = $ap.Company; sourceModule = 'Purchasing'; sourceDocumentType = $Type; sourceDocumentId = [guid]::NewGuid().ToString(); documentNumber = $Number
        documentDate = '2026-01-29'; narration = "RT $Number"; partyId = $null; bankAccountId = $null; paymentMethod = $null; dueDate = $null } }

    $issue = Send-ApEvent 'JobWorkMetalAccountingPostedV1' @{ document = (& $doc 'MetalIssue' "MI/RT1/$apTag"); lines = @(@{ component = 'MetalIssued'; amount = 50000; itemCategory = 'BULLION' }) }
    Wait-ApProcessed $issue 'Posted'
    $j = Get-ApScalar "select id from engine.journals where source_event_id = '$issue';"
    Assert-Equal "1|Auto|Purchasing|MetalIssue" (Get-ApScalar "select count(*)||'|'||max(journal_type)||'|'||max(source_module)||'|'||max(source_document_type) from engine.journals where source_event_id = '$issue';") 'one Auto journal'
    Assert-Equal '2|50000.00|50000.00|50000.00|50000.00' (Get-ApScalar "select count(*)||'|'||sum(debit)::numeric(19,2)||'|'||sum(credit)::numeric(19,2)||'|'||coalesce(sum(debit) filter (where ledger_account_id = '$withKarigar'), 0)::numeric(19,2)||'|'||coalesce(sum(credit) filter (where ledger_account_id = '$inventory'), 0)::numeric(19,2) from engine.journal_lines where journal_id = '$j';") 'Dr stock with job workers / Cr inventory'

    $lines = @(@{ component = 'PieceValue'; amount = 100000; itemCategory = 'NECKLACE' }, @{ component = 'MetalConsumed'; amount = 60000; itemCategory = 'BULLION' },
        @{ component = 'MetalOwed'; amount = 25000; itemCategory = $null }, @{ component = 'JobWorkCharges'; amount = 15000; itemCategory = $null })
    $receipt = Send-ApEvent 'JobWorkReceiptAccountingPostedV1' @{ document = (& $doc 'JobReceipt' "JR/RT1/$apTag"); lines = $lines }
    Wait-ApProcessed $receipt 'Posted'
    $j = Get-ApScalar "select id from engine.journals where source_event_id = '$receipt';"
    Assert-Equal '4|100000.00|100000.00|60000.00|25000.00|15000.00' (Get-ApScalar ("select count(*)||'|'||sum(debit)::numeric(19,2)||'|'||sum(credit)::numeric(19,2)||'|'||coalesce(sum(credit) filter (where ledger_account_id = '$withKarigar'), 0)::numeric(19,2)||'|'||" +
        "coalesce(sum(credit) filter (where ledger_account_id = '$metalPayable'), 0)::numeric(19,2)||'|'||coalesce(sum(credit) filter (where ledger_account_id = '$charges'), 0)::numeric(19,2) from engine.journal_lines where journal_id = '$j';")) 'balanced receipt journal'

    $return = Send-ApEvent 'JobWorkMetalAccountingPostedV1' @{ document = (& $doc 'MetalReturn' "MR/RT1/$apTag"); lines = @(@{ component = 'MetalReturned'; amount = 1000; itemCategory = 'BULLION' }) }
    Wait-ApProcessed $return 'Exception'
    Assert-True ((Get-ApScalar "select reason_code||'|'||message from engine.posting_exceptions where source_event_id = '$return';") -like 'mapping.missing|*MetalReturned*') 'unmapped MetalReturned -> mapping.missing'
}

Invoke-TestCase 'AP-15' 'Fine-gold settlement (C7b, KarigarJobWork.md 2.1): METAL_SETTLEMENT_POSTED posts Dr metal payable (relieved) / Cr inventory (cost) with the difference to SettlementGain (Cr) or SettlementLoss (Dr), always balanced' {
    $inventory = Get-ApAccount '1131'
    $metalPayable = Get-ApAccount '2141'
    $gain = Get-ApAccount '4910'
    $loss = Get-ApAccount '5100'
    foreach ($a in @($inventory, $metalPayable, $gain, $loss)) { Assert-True ([bool]$a) 'standard chart accounts found' }
    $rules = @(@('PayableSettled', 'Dr', $metalPayable), @('InventoryIssued', 'Cr', $inventory), @('SettlementGain', 'Cr', $gain), @('SettlementLoss', 'Dr', $loss))
    foreach ($rule in $rules) {
        $r = Invoke-ApAs $ap.Clerk POST "$GatewayUrl/api/v1/accounts/events/mappings" @{ eventCode = 'METAL_SETTLEMENT_POSTED'; component = $rule[0]; side = $rule[1]; accountSource = 'Fixed'; ledgerAccountId = $rule[2] }
        Assert-Equal 201 $r.Code "mapping METAL_SETTLEMENT_POSTED $($rule[0]) $($rule[1]) ($($r.Body))"
    }
    $doc = { param([string] $Number) @{ organizationUnitId = $ap.Company; sourceModule = 'Purchasing'; sourceDocumentType = 'MetalSettlement'; sourceDocumentId = [guid]::NewGuid().ToString()
        documentNumber = $Number; documentDate = '2026-01-30'; narration = "RT $Number"; partyId = $null; bankAccountId = $null; paymentMethod = $null; dueDate = $null } }
    $sum = { param([string] $Journal, [string] $Account, [string] $Side) "coalesce(sum($Side) filter (where ledger_account_id = '$Account'), 0)::numeric(19,2)" }

    # Gain: the 10.000 g fine relieves 1,44,764.77 of the owed value and costs 1,40,000.00 in stock.
    $lines = @(@{ component = 'PayableSettled'; amount = 144764.77; itemCategory = $null }, @{ component = 'InventoryIssued'; amount = 140000; itemCategory = 'BULLION' },
        @{ component = 'SettlementGain'; amount = 4764.77; itemCategory = $null })
    $won = Send-ApEvent 'MetalSettlementAccountingPostedV1' @{ document = (& $doc "MS/RT1/$apTag"); lines = $lines }
    Wait-ApProcessed $won 'Posted'
    Assert-Equal '1|Auto|Purchasing|MetalSettlement' (Get-ApScalar "select count(*)||'|'||max(journal_type)||'|'||max(source_module)||'|'||max(source_document_type) from engine.journals where source_event_id = '$won';") 'one Auto journal'
    $j = Get-ApScalar "select id from engine.journals where source_event_id = '$won';"
    Assert-Equal '3|144764.77|144764.77|144764.77|140000.00|4764.77' (Get-ApScalar ("select count(*)||'|'||sum(debit)::numeric(19,2)||'|'||sum(credit)::numeric(19,2)||'|'||" + (& $sum $j $metalPayable 'debit') + "||'|'||" +
        (& $sum $j $inventory 'credit') + "||'|'||" + (& $sum $j $gain 'credit') + " from engine.journal_lines where journal_id = '$j';")) 'Dr payable / Cr inventory / Cr gain'

    # Loss: the rest of the owed metal relieves 95,515.79 and costs 98,000.00.
    $lines = @(@{ component = 'PayableSettled'; amount = 95515.79; itemCategory = $null }, @{ component = 'InventoryIssued'; amount = 98000; itemCategory = 'BULLION' },
        @{ component = 'SettlementLoss'; amount = 2484.21; itemCategory = $null })
    $lost = Send-ApEvent 'MetalSettlementAccountingPostedV1' @{ document = (& $doc "MS/RT2/$apTag"); lines = $lines }
    Wait-ApProcessed $lost 'Posted'
    $j = Get-ApScalar "select id from engine.journals where source_event_id = '$lost';"
    Assert-Equal '3|98000.00|98000.00|95515.79|2484.21|98000.00' (Get-ApScalar ("select count(*)||'|'||sum(debit)::numeric(19,2)||'|'||sum(credit)::numeric(19,2)||'|'||" + (& $sum $j $metalPayable 'debit') + "||'|'||" +
        (& $sum $j $loss 'debit') + "||'|'||" + (& $sum $j $inventory 'credit') + " from engine.journal_lines where journal_id = '$j';")) 'Dr payable / Dr loss / Cr inventory'
}


Invoke-TestCase 'AP-16' 'Sales order cancellation (C8b, SalesOrders.md 4.1 / 4.2): CUSTOMER_ADVANCE_RECEIVED from Sales makes Advance open items with the AR number as the ref; SALES_ORDER_CANCELLED posts Dr receivable (refund + forfeit) / Cr bank, Cr forfeited advances and settles both advances exactly (Voucher allocations); a ref with no open advance -> allocation.target_missing, nothing posted' {
    $forfeited = Get-ApAccount '4910'
    Assert-True ([bool]$forfeited) 'standard chart account found'
    foreach ($rule in @(@('AdvanceRefunded', 'Dr', 'Role', 'PartyControl'), @('AdvanceRefunded', 'Cr', 'Role', 'BankAccount'), @('AdvanceForfeited', 'Dr', 'Role', 'PartyControl'), @('AdvanceForfeited', 'Cr', 'Fixed', $forfeited))) {
        $body = @{ eventCode = 'SALES_ORDER_CANCELLED'; component = $rule[0]; side = $rule[1]; accountSource = $rule[2] }
        if ($rule[2] -eq 'Role') { $body.accountRole = $rule[3] } else { $body.ledgerAccountId = $rule[3] }
        $r = Invoke-ApAs $ap.Clerk POST "$GatewayUrl/api/v1/accounts/events/mappings" $body
        Assert-Equal 201 $r.Code "mapping $($rule[0]) $($rule[1]) ($($r.Body))"
    }
    $advance = {
        param([string] $Ref, [decimal] $Amount)
        $doc = @{ organizationUnitId = $ap.Company; sourceModule = 'Sales'; sourceDocumentType = 'SalesAdvance'; sourceDocumentId = [guid]::NewGuid().ToString(); documentNumber = $Ref
            documentDate = '2026-01-28'; narration = "RT advance $Ref"; partyId = $ap.Customer; bankAccountId = $ap.Bank; paymentMethod = 'Upi'; dueDate = $null }
        $e = Send-ApEvent 'CustomerAdvanceReceivedV1' @{ document = $doc; amount = $Amount }
        Wait-ApProcessed $e 'Posted'
    }
    $a1 = "AR/RT1/$apTag"; $a2 = "AR/RT2/$apTag"
    & $advance $a1 40000
    & $advance $a2 20000
    $open = { param([string] $Ref) Get-ApScalar "select kind||'|'||side||'|'||open_amount::numeric(19,2)||'|'||status from engine.open_items where party_id = '$($ap.Customer)' and document_ref = '$Ref';" }
    Assert-Equal 'Advance|Cr|40000.00|Open' (& $open $a1) 'first advance: Advance open item with the AR ref'
    $cancel = {
        param([string] $Number, [decimal] $Refund, [decimal] $Forfeit, [object[]] $Allocations)
        $doc = @{ organizationUnitId = $ap.Company; sourceModule = 'Sales'; sourceDocumentType = 'SalesOrderCancellation'; sourceDocumentId = [guid]::NewGuid().ToString(); documentNumber = $Number
            documentDate = '2026-01-29'; narration = "RT cancellation $Number"; partyId = $ap.Customer; bankAccountId = $ap.Bank; paymentMethod = 'BankTransfer'; dueDate = $null }
        $lines = @()
        if ($Refund -gt 0) { $lines += @{ component = 'AdvanceRefunded'; amount = $Refund; itemCategory = $null } }
        if ($Forfeit -gt 0) { $lines += @{ component = 'AdvanceForfeited'; amount = $Forfeit; itemCategory = $null } }
        Send-ApEvent 'SalesOrderCancellationAccountingPostedV1' @{ document = $doc; lines = $lines; allocations = @($Allocations) }
    }

    # Refund 45 000 + forfeit 15 000 of 60 000 held in two advances: both advances settled in the cancellation journal.
    $id = & $cancel "SO/RT1/$apTag" 45000 15000 @(@{ documentRef = $a1; amount = 40000 }, @{ documentRef = $a2; amount = 20000 })
    Wait-ApProcessed $id 'Posted'
    $journal = Get-ApScalar "select id from engine.journals where source_event_id = '$id';"
    Assert-Equal '1|Auto|Sales|SalesOrderCancellation' (Get-ApScalar "select count(*)||'|'||max(journal_type)||'|'||max(source_module)||'|'||max(source_document_type) from engine.journals where source_event_id = '$id';") 'one Auto journal'
    Assert-Equal '60000.00|60000.00|45000.00|15000.00' (Get-ApScalar "select sum(debit) filter (where ledger_account_id = '$($ap.Receivable)')::numeric(19,2)||'|'||sum(credit)::numeric(19,2)||'|'||coalesce(sum(credit) filter (where ledger_account_id = '$($ap.BankLedger)'), 0)::numeric(19,2)||'|'||coalesce(sum(credit) filter (where ledger_account_id = '$forfeited'), 0)::numeric(19,2) from engine.journal_lines where journal_id = '$journal';") 'Dr receivable 60 000, Cr bank 45 000, Cr forfeited advances 15 000'
    Assert-Equal 'Advance|Cr|0.00|Settled' (& $open $a1) 'first advance settled'
    Assert-Equal 'Advance|Cr|0.00|Settled' (& $open $a2) 'second advance settled'
    # One allocation per party line and advance: the refund line takes 40 000 of AR-1 and 5 000 of AR-2, the forfeit line 15 000 of AR-2.
    Assert-Equal '3|60000.00|Voucher|5000.00,15000.00,40000.00' (Get-ApScalar "select count(*)||'|'||sum(amount)::numeric(19,2)||'|'||max(source)||'|'||string_agg(amount::numeric(19,2)::text, ',' order by amount) from engine.allocations where journal_id = '$journal' and reversed_at is null;") 'Voucher allocations with the Auto journal'
    Assert-Equal '0.00' (Get-ApScalar "select coalesce(sum(open_amount), 0)::numeric(19,2) from engine.open_items where journal_id = '$journal';") 'nothing of the cancellation stays open'

    # A ref with no open advance (already settled): allocation.target_missing, nothing posted.
    $again = & $cancel "SO/RT2/$apTag" 0 1000 @(@{ documentRef = $a1; amount = 1000 })
    Wait-ApProcessed $again 'Exception'
    Assert-Equal 'Open|allocation.target_missing|0' (Get-ApScalar "select status||'|'||reason_code||'|'||(select count(*) from engine.journals where source_event_id = '$again') from engine.posting_exceptions where id = '$(Get-ApException $again)';") 'target_missing exception, nothing posted'
}


Invoke-TestCase 'AP-17' 'Sales tax invoice (C9a, SalesInvoices.md 1.3 / 4.1): SALES_TAX_INVOICE_POSTED posts revenue per component, output CGST / SGST, Dr receivable (Gross) and one Tendered line per tender to its own bank / cash account (card 1,00,000 to the bank, cash 83,664.66 to the cash account); the Invoice item is settled in the same journal; redelivery posts nothing more; an unknown bank account on a tender line -> bank_account.unknown, nothing posted; (b, C9b) advances adjusted: Exact allocations by AR number settle both advances and the invoice item, an unknown AR -> allocation.target_missing' {
    $cashLedger = Get-ApAccount '1111'
    $tax = Get-ApAccount '2131'
    foreach ($a in @($cashLedger, $tax)) { Assert-True ([bool]$a) 'standard chart accounts found' }
    $cash = Invoke-ApAs $ap.Clerk POST "$GatewayUrl/api/v1/accounts/bank-accounts" @{ kind = 'Cash'; ledgerAccountId = $cashLedger; name = "RT cash $apTag" }
    Assert-True ($cash.Code -in 200, 201) "cash account ($($cash.Body))"
    $ap.Cash = $cash.Json.data.id
    $rules = @(@('MetalValue', 'Cr', 'Fixed', $ap.Sales), @('ValueAddition', 'Cr', 'Fixed', $ap.Sales), @('MakingCharges', 'Cr', 'Fixed', $ap.Sales), @('HallmarkCharges', 'Cr', 'Fixed', $ap.Sales),
        @('Discount', 'Dr', 'Fixed', $ap.Sales), @('CGST', 'Cr', 'Fixed', $tax), @('SGST', 'Cr', 'Fixed', $tax), @('Gross', 'Dr', 'Role', 'PartyControl'),
        @('Tendered', 'Dr', 'Role', 'BankAccount'), @('Tendered', 'Cr', 'Role', 'PartyControl'))
    foreach ($rule in $rules) {
        $body = @{ eventCode = 'SALES_TAX_INVOICE_POSTED'; component = $rule[0]; side = $rule[1]; accountSource = $rule[2] }
        if ($rule[2] -eq 'Role') { $body.accountRole = $rule[3] } else { $body.ledgerAccountId = $rule[3] }
        $r = Invoke-ApAs $ap.Clerk POST "$GatewayUrl/api/v1/accounts/events/mappings" $body
        Assert-Equal 201 $r.Code "mapping $($rule[0]) $($rule[1]) ($($r.Body))"
    }
    $invoice = {
        param([string] $Number, $CardBank, $EventId = $null)
        $doc = @{ organizationUnitId = $ap.Company; sourceModule = 'Sales'; sourceDocumentType = 'SalesInvoice'; sourceDocumentId = [guid]::NewGuid().ToString(); documentNumber = $Number
            documentDate = '2026-01-30'; narration = "RT invoice $Number"; partyId = $ap.Customer; bankAccountId = $null; paymentMethod = 'Card'; dueDate = '2026-01-30' }
        $lines = @(@{ component = 'MetalValue'; amount = 164424.00; itemCategory = 'CHAIN' }, @{ component = 'ValueAddition'; amount = 8221.20; itemCategory = 'CHAIN' },
            @{ component = 'MakingCharges'; amount = 5580.00; itemCategory = 'CHAIN' }, @{ component = 'HallmarkCharges'; amount = 90.00; itemCategory = 'CHAIN' },
            @{ component = 'CGST'; amount = 2674.73; itemCategory = $null }, @{ component = 'SGST'; amount = 2674.73; itemCategory = $null }, @{ component = 'Gross'; amount = 183664.66; itemCategory = $null },
            @{ component = 'Tendered'; amount = 100000.00; itemCategory = $null; bankAccountId = $CardBank }, @{ component = 'Tendered'; amount = 83664.66; itemCategory = $null; bankAccountId = $ap.Cash })
        Send-ApEvent 'SalesTaxInvoiceAccountingPostedV1' @{ document = $doc; lines = $lines; allocations = @() } $EventId
    }

    $number = "SI/RT1/$apTag"
    $id = & $invoice $number $ap.Bank
    Wait-ApProcessed $id 'Posted'
    $journal = Get-ApScalar "select id from engine.journals where source_event_id = '$id';"
    Assert-Equal '1|Auto|Sales|SalesInvoice' (Get-ApScalar "select count(*)||'|'||max(journal_type)||'|'||max(source_module)||'|'||max(source_document_type) from engine.journals where source_event_id = '$id';") 'one Auto journal'
    $sum = { param([string] $Account, [string] $Side) "coalesce(sum($Side) filter (where ledger_account_id = '$Account'), 0)::numeric(19,2)" }
    Assert-Equal '367329.32|367329.32|183664.66|183664.66|178315.20|5349.46|100000.00|83664.66' (Get-ApScalar ("select sum(debit)::numeric(19,2)||'|'||sum(credit)::numeric(19,2)||'|'||" + (& $sum $ap.Receivable 'debit') + "||'|'||" +
        (& $sum $ap.Receivable 'credit') + "||'|'||" + (& $sum $ap.Sales 'credit') + "||'|'||" + (& $sum $tax 'credit') + "||'|'||" + (& $sum $ap.BankLedger 'debit') + "||'|'||" + (& $sum $cashLedger 'debit') +
        " from engine.journal_lines where journal_id = '$journal';")) 'Dr receivable 1,83,664.66 / Cr revenue 1,78,315.20 / Cr tax 5,349.46; card to the bank, cash to the cash account, Cr receivable for the tenders'
    Assert-Equal 'Invoice|Dr|0.00|Settled' (Get-ApScalar "select kind||'|'||side||'|'||open_amount::numeric(19,2)||'|'||status from engine.open_items where journal_id = '$journal' and side = 'Dr';") 'the Invoice item is settled in the same journal'
    Assert-Equal '0.00' (Get-ApScalar "select coalesce(sum(open_amount), 0)::numeric(19,2) from engine.open_items where journal_id = '$journal';") 'nothing of the invoice stays open'
    # The tenders' credit to the customer resolves to one party line (same component, no category): one in-journal allocation.
    Assert-Equal '1|183664.66|Voucher' (Get-ApScalar "select count(*)||'|'||sum(amount)::numeric(19,2)||'|'||max(source) from engine.allocations where journal_id = '$journal' and reversed_at is null;") 'in-journal allocation of the tenders'

    # Redelivery with the same event id: nothing more is posted (X4).
    $null = & $invoice $number $ap.Bank $id
    Start-Sleep -Seconds 3
    Assert-Equal '1' (Get-ApScalar "select count(*) from engine.journals where source_event_id = '$id';") 'still one journal'

    # A tender line naming an unknown bank account: posting exception, nothing posted.
    $bad = & $invoice "SI/RT2/$apTag" ([guid]::NewGuid().ToString())
    Wait-ApProcessed $bad 'Exception'
    Assert-Equal 'Open|bank_account.unknown|0' (Get-ApScalar "select status||'|'||reason_code||'|'||(select count(*) from engine.journals where source_event_id = '$bad') from engine.posting_exceptions where id = '$(Get-ApException $bad)';") 'bank_account.unknown, nothing posted'

    # (b, C9b – SI-2): advances AR 40,000 and 20,000 adjusted on the invoice: Exact allocations by AR number settle both advances and,
    # with the card and cash tenders, the whole invoice item; an allocation to an AR the customer does not have -> allocation.target_missing.
    $advances = foreach ($a in @(@('ARX1', 40000), @('ARX2', 20000))) {
        $aid = Send-ApEvent 'CustomerAdvanceReceivedV1' @{ document = (New-ApDocument $a[0] '2026-01-28' $ap.Customer $ap.Bank); amount = $a[1] }
        Wait-ApProcessed $aid 'Posted'
        "$($a[0])-$apTag"
    }
    $split = {
        param([string] $Number, $Allocations)
        $doc = @{ organizationUnitId = $ap.Company; sourceModule = 'Sales'; sourceDocumentType = 'SalesInvoice'; sourceDocumentId = [guid]::NewGuid().ToString(); documentNumber = $Number
            documentDate = '2026-01-30'; narration = "RT invoice $Number"; partyId = $ap.Customer; bankAccountId = $null; paymentMethod = 'Card'; dueDate = '2026-01-30' }
        $lines = @(@{ component = 'MetalValue'; amount = 164424.00; itemCategory = 'CHAIN' }, @{ component = 'ValueAddition'; amount = 8221.20; itemCategory = 'CHAIN' },
            @{ component = 'MakingCharges'; amount = 5580.00; itemCategory = 'CHAIN' }, @{ component = 'HallmarkCharges'; amount = 90.00; itemCategory = 'CHAIN' },
            @{ component = 'CGST'; amount = 2674.73; itemCategory = $null }, @{ component = 'SGST'; amount = 2674.73; itemCategory = $null }, @{ component = 'Gross'; amount = 183664.66; itemCategory = $null },
            @{ component = 'Tendered'; amount = 100000.00; itemCategory = $null; bankAccountId = $ap.Bank }, @{ component = 'Tendered'; amount = 23664.66; itemCategory = $null; bankAccountId = $ap.Cash })
        Send-ApEvent 'SalesTaxInvoiceAccountingPostedV1' @{ document = $doc; lines = $lines; allocations = @($Allocations) }
    }
    $sid = & $split "SI/RT3/$apTag" @(@{ documentRef = $advances[0]; amount = 40000 }, @{ documentRef = $advances[1]; amount = 20000 })
    Wait-ApProcessed $sid 'Posted'
    $sj = Get-ApScalar "select id from engine.journals where source_event_id = '$sid';"
    Assert-Equal 'Invoice|0.00|Settled' (Get-ApScalar "select kind||'|'||open_amount::numeric(19,2)||'|'||status from engine.open_items where journal_id = '$sj' and side = 'Dr';") 'invoice item settled by the tenders and the advances'
    Assert-Equal '0.00|Settled|0.00|Settled' (Get-ApScalar "select string_agg(open_amount::numeric(19,2)||'|'||status, '|' order by document_ref) from engine.open_items where kind = 'Advance' and document_ref in ('$($advances[0])','$($advances[1])');") 'both advances settled in full'
    Assert-Equal '2|60000.00' (Get-ApScalar "select count(*)||'|'||sum(a.amount)::numeric(19,2) from engine.allocations a join engine.open_items o on o.id = a.credit_open_item_id where a.journal_id = '$sj' and a.reversed_at is null and o.kind = 'Advance' and o.journal_id <> '$sj';") 'two exact allocations of 40,000 and 20,000 to the earlier advances (the tenders settle in the journal itself)'
    $missing = & $split "SI/RT4/$apTag" @(@{ documentRef = "ARX9-$apTag"; amount = 1000 })
    Wait-ApProcessed $missing 'Exception'
    Assert-Equal 'allocation.target_missing|0' (Get-ApScalar "select reason_code||'|'||(select count(*) from engine.journals where source_event_id = '$missing') from engine.posting_exceptions where id = '$(Get-ApException $missing)';") 'an unknown AR -> allocation.target_missing, nothing posted'
}


Invoke-TestCase 'AP-18' 'Cost of sales (C9a, SalesInvoices.md 4.2): STOCK_ISSUED_FOR_SALE posts Dr cost of goods sold / Cr inventory per item category, no party line; redelivery posts nothing more' {
    $cogs = Get-ApAccount '5100'
    $inventory = Get-ApAccount '1131'
    foreach ($rule in @(@('CostOfSales', 'Dr', $cogs), @('InventoryIssued', 'Cr', $inventory))) {
        $r = Invoke-ApAs $ap.Clerk POST "$GatewayUrl/api/v1/accounts/events/mappings" @{ eventCode = 'STOCK_ISSUED_FOR_SALE'; component = $rule[0]; side = $rule[1]; accountSource = 'Fixed'; ledgerAccountId = $rule[2] }
        Assert-Equal 201 $r.Code "mapping STOCK_ISSUED_FOR_SALE $($rule[0]) $($rule[1]) ($($r.Body))"
    }
    $doc = @{ organizationUnitId = $ap.Company; sourceModule = 'Inventory'; sourceDocumentType = 'StockSale'; sourceDocumentId = [guid]::NewGuid().ToString(); documentNumber = "SL/RT1/$apTag"
        documentDate = '2026-01-30'; narration = "COGS for SI/RT1/$apTag"; partyId = $null; bankAccountId = $null; paymentMethod = $null; dueDate = $null }
    $lines = @(@{ component = 'CostOfSales'; amount = 150000.00; itemCategory = 'CHAIN' }, @{ component = 'CostOfSales'; amount = 25000.50; itemCategory = 'RING' },
        @{ component = 'InventoryIssued'; amount = 150000.00; itemCategory = 'CHAIN' }, @{ component = 'InventoryIssued'; amount = 25000.50; itemCategory = 'RING' })
    $id = [guid]::NewGuid().ToString()
    1..2 | ForEach-Object { $null = Send-ApEvent 'StockIssuedForSaleV1' @{ document = $doc; lines = $lines } $id }
    Wait-ApProcessed $id 'Posted'
    Start-Sleep -Seconds 3
    $journal = Get-ApScalar "select id from engine.journals where source_event_id = '$id';"
    Assert-Equal '1|Inventory|StockSale' (Get-ApScalar "select count(*)||'|'||max(source_module)||'|'||max(source_document_type) from engine.journals where source_event_id = '$id';") 'one Auto journal'
    Assert-Equal '4|175000.50|175000.50|175000.50|0' (Get-ApScalar "select count(*)||'|'||coalesce(sum(debit) filter (where ledger_account_id = '$cogs'), 0)::numeric(19,2)||'|'||coalesce(sum(credit) filter (where ledger_account_id = '$inventory'), 0)::numeric(19,2)||'|'||sum(debit)::numeric(19,2)||'|'||count(party_id) from engine.journal_lines where journal_id = '$journal';") 'Dr COGS / Cr inventory per category, no party'
}


Invoke-TestCase 'AP-19' 'Customer receipts (C10a, SalesReturnsAndReceipts.md 2.4): CUSTOMER_RECEIPT_RECEIVED settles two invoices by document ref across the Received and Discount party lines (Exact; Voucher allocations with the Auto journal; the rest stays open as an Advance); an amount above the open one -> allocation.exceeds_open, nothing posted' {
    $discountAccount = Get-ApAccount '4910'
    Assert-True ([bool]$discountAccount) 'standard chart account found'
    foreach ($rule in @(@('Received', 'Dr', 'Role', 'BankAccount'), @('Received', 'Cr', 'Role', 'PartyControl'), @('Discount', 'Dr', 'Fixed', $discountAccount), @('Discount', 'Cr', 'Role', 'PartyControl'))) {
        $body = @{ eventCode = 'CUSTOMER_RECEIPT_RECEIVED'; component = $rule[0]; side = $rule[1]; accountSource = $rule[2] }
        if ($rule[2] -eq 'Role') { $body.accountRole = $rule[3] } else { $body.ledgerAccountId = $rule[3] }
        $r = Invoke-ApAs $ap.Clerk POST "$GatewayUrl/api/v1/accounts/events/mappings" $body
        Assert-Equal 201 $r.Code "mapping $($rule[0]) $($rule[1]) ($($r.Body))"
    }
    # Credit invoices through SALES_TAX_INVOICE_POSTED (AP-17's mappings) without tenders: receivable Invoice open items with the invoice number as the ref.
    $invoice = {
        param([string] $Ref, [decimal] $Amount)
        $doc = @{ organizationUnitId = $ap.Company; sourceModule = 'Sales'; sourceDocumentType = 'SalesInvoice'; sourceDocumentId = [guid]::NewGuid().ToString(); documentNumber = $Ref
            documentDate = '2026-01-30'; narration = "RT invoice $Ref"; partyId = $ap.Customer; bankAccountId = $null; paymentMethod = 'Credit'; dueDate = '2026-03-01' }
        $e = Send-ApEvent 'SalesTaxInvoiceAccountingPostedV1' @{ document = $doc; lines = @(@{ component = 'MetalValue'; amount = $Amount; itemCategory = 'CHAIN' }, @{ component = 'Gross'; amount = $Amount; itemCategory = $null }); allocations = @() }
        Wait-ApProcessed $e 'Posted'
    }
    $receipt = {
        param([string] $Number, [decimal] $Received, [decimal] $Discount, [object[]] $Allocations)
        $doc = @{ organizationUnitId = $ap.Company; sourceModule = 'Sales'; sourceDocumentType = 'CustomerReceipt'; sourceDocumentId = [guid]::NewGuid().ToString(); documentNumber = $Number
            documentDate = '2026-01-31'; narration = "RT receipt $Number"; partyId = $ap.Customer; bankAccountId = $ap.Bank; paymentMethod = 'BankTransfer'; dueDate = $null }
        $lines = @(@{ component = 'Received'; amount = $Received; itemCategory = $null; bankAccountId = $ap.Bank })
        if ($Discount -gt 0) { $lines += @{ component = 'Discount'; amount = $Discount; itemCategory = $null } }
        Send-ApEvent 'CustomerReceiptAccountingPostedV1' @{ document = $doc; lines = $lines; allocations = @($Allocations) }
    }
    $i1 = "SI/RC1/$apTag"; $i2 = "SI/RC2/$apTag"
    & $invoice $i1 1000
    & $invoice $i2 500
    $open = { param([string] $Ref) Get-ApScalar "select kind||'|'||open_amount::numeric(19,2)||'|'||status from engine.open_items where party_id = '$($ap.Customer)' and document_ref = '$Ref';" }
    Assert-Equal 'Invoice|1000.00|Open' (& $open $i1) 'first invoice open'

    # Exact: I1 in full (980 money + 20 discount), I2 200 of 500. Party lines 1 300 + 20, 1 200 allocated -> 120 stays open (an Advance).
    $id = & $receipt "CR/RT1/$apTag" 1300 20 @(@{ documentRef = $i1; amount = 1000 }, @{ documentRef = $i2; amount = 200 })
    Wait-ApProcessed $id 'Posted'
    $journal = Get-ApScalar "select id from engine.journals where source_event_id = '$id';"
    Assert-Equal '1|Auto|Sales|CustomerReceipt' (Get-ApScalar "select count(*)||'|'||max(journal_type)||'|'||max(source_module)||'|'||max(source_document_type) from engine.journals where source_event_id = '$id';") 'one Auto journal'
    Assert-Equal '4|1320.00|1320.00|1300.00|20.00|1320.00' (Get-ApScalar "select count(*)||'|'||sum(debit)::numeric(19,2)||'|'||sum(credit)::numeric(19,2)||'|'||coalesce(sum(debit) filter (where ledger_account_id = '$($ap.BankLedger)'), 0)::numeric(19,2)||'|'||coalesce(sum(debit) filter (where ledger_account_id = '$discountAccount'), 0)::numeric(19,2)||'|'||coalesce(sum(credit) filter (where ledger_account_id = '$($ap.Receivable)'), 0)::numeric(19,2) from engine.journal_lines where journal_id = '$journal';") 'Dr bank 1300, Dr discount 20, Cr receivable 1320'
    Assert-Equal 'Invoice|0.00|Settled' (& $open $i1) 'I1 settled'
    Assert-Equal 'Invoice|300.00|PartlyAllocated' (& $open $i2) 'I2 partly allocated'
    Assert-Equal '2|1200.00|Voucher' (Get-ApScalar "select count(*)||'|'||sum(amount)::numeric(19,2)||'|'||max(source) from engine.allocations where journal_id = '$journal' and reversed_at is null;") 'Voucher allocations with the Auto journal'
    Assert-Equal 'Advance|120.00' (Get-ApScalar "select max(kind)||'|'||sum(open_amount)::numeric(19,2) from engine.open_items where journal_id = '$journal' and open_amount > 0;") 'the rest of the receipt stays open as an Advance'

    # More than is open (I2 has 300): allocation.exceeds_open, nothing posted and nothing allocated.
    $over = & $receipt "CR/RT2/$apTag" 400 0 @(@{ documentRef = $i2; amount = 400 })
    Wait-ApProcessed $over 'Exception'
    Assert-Equal 'Open|allocation.exceeds_open|0' (Get-ApScalar "select status||'|'||reason_code||'|'||(select count(*) from engine.journals where source_event_id = '$over') from engine.posting_exceptions where id = '$(Get-ApException $over)';") 'exceeds_open exception, nothing posted'
    Assert-Equal 'Invoice|300.00|PartlyAllocated' (& $open $i2) 'I2 unchanged'
}


Invoke-TestCase 'AP-20' 'Customer refunds (C10a, SalesReturnsAndReceipts.md 3): CUSTOMER_REFUND_PAID posts Dr receivable / Cr bank and settles the advance by its AR number exactly (the rest of the advance stays open); a ref with no open credit item -> allocation.target_missing, nothing posted' {
    foreach ($rule in @(@('Dr', 'PartyControl'), @('Cr', 'BankAccount'))) {
        $r = Invoke-ApAs $ap.Clerk POST "$GatewayUrl/api/v1/accounts/events/mappings" @{ eventCode = 'CUSTOMER_REFUND_PAID'; component = 'Refunded'; side = $rule[0]; accountSource = 'Role'; accountRole = $rule[1] }
        Assert-Equal 201 $r.Code "mapping Refunded $($rule[0]) ($($r.Body))"
    }
    $aid = Send-ApEvent 'CustomerAdvanceReceivedV1' @{ document = (New-ApDocument 'ARF1' '2026-01-28' $ap.Customer $ap.Bank); amount = 5000 }
    Wait-ApProcessed $aid 'Posted'
    $advance = "ARF1-$apTag"
    $refund = {
        param([string] $Number, [decimal] $Amount, [object[]] $Allocations)
        $doc = @{ organizationUnitId = $ap.Company; sourceModule = 'Sales'; sourceDocumentType = 'CustomerRefund'; sourceDocumentId = [guid]::NewGuid().ToString(); documentNumber = $Number
            documentDate = '2026-01-31'; narration = "RT refund $Number"; partyId = $ap.Customer; bankAccountId = $ap.Bank; paymentMethod = 'BankTransfer'; dueDate = $null }
        Send-ApEvent 'CustomerRefundAccountingPostedV1' @{ document = $doc; lines = @(@{ component = 'Refunded'; amount = $Amount; itemCategory = $null; bankAccountId = $ap.Bank }); allocations = @($Allocations) }
    }
    $id = & $refund "RF/RT1/$apTag" 3000 @(@{ documentRef = $advance; amount = 3000 })
    Wait-ApProcessed $id 'Posted'
    $journal = Get-ApScalar "select id from engine.journals where source_event_id = '$id';"
    Assert-Equal '1|Auto|Sales|CustomerRefund' (Get-ApScalar "select count(*)||'|'||max(journal_type)||'|'||max(source_module)||'|'||max(source_document_type) from engine.journals where source_event_id = '$id';") 'one Auto journal'
    Assert-Equal '3000.00|3000.00' (Get-ApScalar "select coalesce(sum(debit) filter (where ledger_account_id = '$($ap.Receivable)'), 0)::numeric(19,2)||'|'||coalesce(sum(credit) filter (where ledger_account_id = '$($ap.BankLedger)'), 0)::numeric(19,2) from engine.journal_lines where journal_id = '$journal';") 'Dr receivable 3000, Cr bank 3000'
    Assert-Equal 'Advance|2000.00|PartlyAllocated' (Get-ApScalar "select kind||'|'||open_amount::numeric(19,2)||'|'||status from engine.open_items where party_id = '$($ap.Customer)' and document_ref = '$advance';") 'advance partly refunded, 2 000 still open'
    Assert-Equal '1|3000.00|Voucher' (Get-ApScalar "select count(*)||'|'||sum(amount)::numeric(19,2)||'|'||max(source) from engine.allocations where journal_id = '$journal' and reversed_at is null;") 'one exact Voucher allocation'
    Assert-Equal '0.00' (Get-ApScalar "select coalesce(sum(open_amount), 0)::numeric(19,2) from engine.open_items where journal_id = '$journal';") 'nothing of the refund stays open'

    $missing = & $refund "RF/RT2/$apTag" 100 @(@{ documentRef = "ARF9-$apTag"; amount = 100 })
    Wait-ApProcessed $missing 'Exception'
    Assert-Equal 'Open|allocation.target_missing|0' (Get-ApScalar "select status||'|'||reason_code||'|'||(select count(*) from engine.journals where source_event_id = '$missing') from engine.posting_exceptions where id = '$(Get-ApException $missing)';") 'target_missing exception, nothing posted'
}


Invoke-TestCase 'AP-21' 'Sales returns (C10b, SalesReturnsAndReceipts.md 5.4): SALES_RETURN_POSTED posts Dr revenue / Dr output tax / Cr receivable (a CreditNote item with the CN number); the Refunded lines (Dr receivable / Cr bank) settle the credit note in the journal, the rest settles the invoice up to its open amount (UpToOpen), anything left stays an open CreditNote item; redelivery posts nothing more' {
    $tax = Get-ApAccount '2131'
    $rules = @(@('MetalValue', 'Dr', 'Fixed', $ap.Sales), @('CGST', 'Dr', 'Fixed', $tax), @('SGST', 'Dr', 'Fixed', $tax), @('Gross', 'Cr', 'Role', 'PartyControl'),
        @('Refunded', 'Dr', 'Role', 'PartyControl'), @('Refunded', 'Cr', 'Role', 'BankAccount'))
    foreach ($rule in $rules) {
        $body = @{ eventCode = 'SALES_RETURN_POSTED'; component = $rule[0]; side = $rule[1]; accountSource = $rule[2] }
        if ($rule[2] -eq 'Role') { $body.accountRole = $rule[3] } else { $body.ledgerAccountId = $rule[3] }
        $r = Invoke-ApAs $ap.Clerk POST "$GatewayUrl/api/v1/accounts/events/mappings" $body
        Assert-Equal 201 $r.Code "mapping $($rule[0]) $($rule[1]) ($($r.Body))"
    }
    # A credit invoice of 1 000 through SALES_TAX_INVOICE_POSTED (AP-17's mappings): an open Invoice item with the invoice number.
    $inv = "SI/RR1/$apTag"
    $idoc = @{ organizationUnitId = $ap.Company; sourceModule = 'Sales'; sourceDocumentType = 'SalesInvoice'; sourceDocumentId = [guid]::NewGuid().ToString(); documentNumber = $inv
        documentDate = '2026-01-30'; narration = "RT invoice $inv"; partyId = $ap.Customer; bankAccountId = $null; paymentMethod = 'Credit'; dueDate = '2026-03-01' }
    $e = Send-ApEvent 'SalesTaxInvoiceAccountingPostedV1' @{ document = $idoc; lines = @(@{ component = 'MetalValue'; amount = 1000; itemCategory = 'CHAIN' }, @{ component = 'Gross'; amount = 1000; itemCategory = $null }); allocations = @() }
    Wait-ApProcessed $e 'Posted'
    $creditNote = {
        param([string] $Number, [decimal] $Metal, [decimal] $Refund, $EventId = $null)
        $gross = $Metal + 100
        $doc = @{ organizationUnitId = $ap.Company; sourceModule = 'Sales'; sourceDocumentType = 'SalesReturn'; sourceDocumentId = [guid]::NewGuid().ToString(); documentNumber = $Number
            documentDate = '2026-01-31'; narration = "RT credit note $Number"; partyId = $ap.Customer; bankAccountId = $null; paymentMethod = 'BankTransfer'; dueDate = $null }
        $lines = @(@{ component = 'MetalValue'; amount = $Metal; itemCategory = 'CHAIN' }, @{ component = 'CGST'; amount = 50; itemCategory = $null }, @{ component = 'SGST'; amount = 50; itemCategory = $null },
            @{ component = 'Gross'; amount = $gross; itemCategory = $null })
        if ($Refund -gt 0) { $lines += @{ component = 'Refunded'; amount = $Refund; itemCategory = $null; bankAccountId = $ap.Bank } }
        Send-ApEvent 'SalesReturnAccountingPostedV1' @{ document = $doc; lines = $lines; allocations = @(@{ documentRef = $inv; amount = $gross - $Refund }) } $EventId
    }
    $open = { param([string] $Ref) Get-ApScalar "select string_agg(kind||'|'||side||'|'||open_amount::numeric(19,2)||'|'||status, ';' order by side) from engine.open_items where party_id = '$($ap.Customer)' and document_ref = '$Ref';" }

    # CN 700 (600 + taxes 100) with a refund of 100: the refund settles 100 of the credit note in the journal, 600 settles the invoice (1 000 -> 400).
    $cn1 = "CN/RR1/$apTag"
    $id = & $creditNote $cn1 600 100
    Wait-ApProcessed $id 'Posted'
    $journal = Get-ApScalar "select id from engine.journals where source_event_id = '$id';"
    Assert-Equal '1|Auto|Sales|SalesReturn' (Get-ApScalar "select count(*)||'|'||max(journal_type)||'|'||max(source_module)||'|'||max(source_document_type) from engine.journals where source_event_id = '$id';") 'one Auto journal'
    Assert-Equal '800.00|800.00|600.00|100.00|700.00|100.00|100.00' (Get-ApScalar ("select sum(debit)::numeric(19,2)||'|'||sum(credit)::numeric(19,2)||'|'||coalesce(sum(debit) filter (where ledger_account_id = '$($ap.Sales)'), 0)::numeric(19,2)||'|'||" +
        "coalesce(sum(debit) filter (where ledger_account_id = '$tax'), 0)::numeric(19,2)||'|'||coalesce(sum(credit) filter (where ledger_account_id = '$($ap.Receivable)'), 0)::numeric(19,2)||'|'||" +
        "coalesce(sum(debit) filter (where ledger_account_id = '$($ap.Receivable)'), 0)::numeric(19,2)||'|'||coalesce(sum(credit) filter (where ledger_account_id = '$($ap.BankLedger)'), 0)::numeric(19,2) from engine.journal_lines where journal_id = '$journal';")) 'Dr revenue 600 / Dr tax 100 / Cr receivable 700; Dr receivable 100 / Cr bank 100'
    Assert-Equal 'CreditNote|Cr|0.00|Settled;Invoice|Dr|0.00|Settled' (& $open $cn1) 'the credit note item is settled (refund in the journal, rest to the invoice)'
    Assert-Equal 'Invoice|Dr|400.00|PartlyAllocated' (& $open $inv) 'the invoice reduced to 400 (UpToOpen)'
    Assert-Equal '2|700.00|Voucher' (Get-ApScalar "select count(*)||'|'||sum(amount)::numeric(19,2)||'|'||max(source) from engine.allocations where journal_id = '$journal' and reversed_at is null;") 'in-journal settlement 100 and the invoice allocation 600'

    # Redelivery with the same event id: nothing more is posted (X4).
    $null = & $creditNote $cn1 600 100 $id
    Start-Sleep -Seconds 3
    Assert-Equal '1' (Get-ApScalar "select count(*) from engine.journals where source_event_id = '$id';") 'still one journal'

    # CN 500 (400 + 100) without a refund against the 400 still open: the invoice is settled, 100 stays an open CreditNote item.
    $cn2 = "CN/RR2/$apTag"
    $id2 = & $creditNote $cn2 400 0
    Wait-ApProcessed $id2 'Posted'
    Assert-Equal 'Invoice|Dr|0.00|Settled' (& $open $inv) 'the invoice settled'
    Assert-Equal 'CreditNote|Cr|100.00|PartlyAllocated' (& $open $cn2) 'the rest stays an open CreditNote item (refundable or adjustable)'
}


Invoke-TestCase 'AP-22' 'Cost-of-sales reversal (C10b, SalesReturnsAndReceipts.md 5.4): STOCK_RETURNED_FROM_SALE posts Dr inventory / Cr cost of goods sold per item category, no party line; redelivery posts nothing more' {
    $cogs = Get-ApAccount '5100'
    $inventory = Get-ApAccount '1131'
    foreach ($rule in @(@('InventoryReturned', 'Dr', $inventory), @('CostOfSalesReversed', 'Cr', $cogs))) {
        $r = Invoke-ApAs $ap.Clerk POST "$GatewayUrl/api/v1/accounts/events/mappings" @{ eventCode = 'STOCK_RETURNED_FROM_SALE'; component = $rule[0]; side = $rule[1]; accountSource = 'Fixed'; ledgerAccountId = $rule[2] }
        Assert-Equal 201 $r.Code "mapping STOCK_RETURNED_FROM_SALE $($rule[0]) $($rule[1]) ($($r.Body))"
    }
    $doc = @{ organizationUnitId = $ap.Company; sourceModule = 'Inventory'; sourceDocumentType = 'StockSaleReturn'; sourceDocumentId = [guid]::NewGuid().ToString(); documentNumber = "SRN/RT1/$apTag"
        documentDate = '2026-01-31'; narration = "COGS reversal for CN/RT1/$apTag"; partyId = $null; bankAccountId = $null; paymentMethod = $null; dueDate = $null }
    $lines = @(@{ component = 'InventoryReturned'; amount = 75000.25; itemCategory = 'CHAIN' }, @{ component = 'CostOfSalesReversed'; amount = 75000.25; itemCategory = 'CHAIN' })
    $id = [guid]::NewGuid().ToString()
    1..2 | ForEach-Object { $null = Send-ApEvent 'StockReturnedFromSaleV1' @{ document = $doc; lines = $lines } $id }
    Wait-ApProcessed $id 'Posted'
    Start-Sleep -Seconds 3
    $journal = Get-ApScalar "select id from engine.journals where source_event_id = '$id';"
    Assert-Equal '1|Inventory|StockSaleReturn' (Get-ApScalar "select count(*)||'|'||max(source_module)||'|'||max(source_document_type) from engine.journals where source_event_id = '$id';") 'one Auto journal'
    Assert-Equal '2|75000.25|75000.25|0' (Get-ApScalar "select count(*)||'|'||coalesce(sum(debit) filter (where ledger_account_id = '$inventory'), 0)::numeric(19,2)||'|'||coalesce(sum(credit) filter (where ledger_account_id = '$cogs'), 0)::numeric(19,2)||'|'||count(party_id) from engine.journal_lines where journal_id = '$journal';") 'Dr inventory / Cr COGS, no party'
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
