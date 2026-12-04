<#
.SYNOPSIS
    Phase 2B exit criteria (docs/sprints/Phase2B_Overview.md section 5). Dot-sourced by Invoke-RuntimeTests.ps1.

.DESCRIPTION
    One named test per exit criterion (P2B-EX-01..P2B-EX-10). The suite stands on its own: it creates its own company
    with branch B1, applies the standard chart (1111 Cash on hand, 1112 Bank, 1121 Trade receivables, 2121 Accrued
    expenses, 3100 Share capital, 3200 Retained earnings, 4100 Sales, 6200 Rent), creates FY2026 (FY2027 is created by
    the year-end test), a customer, a bank and a cash account, the advance mappings and its own users, and repeats the
    minimal assertion where another suite (AutoPosting, Vouchers, Parties, Allocations, OpeningBalances, Bank, YearEnd)
    already proves a criterion in depth. No approval rules: submitted journals and vouchers are approved automatically.

    Order: the year-end close (X3) freezes FY2026, so P2B-EX-03 runs after P2B-EX-08 (every other test posts into
    January 2026); P2B-EX-09 and P2B-EX-10 run last. Accounting events are published through the Development harness of
    the Sample service as the administrator (like AutoPosting.Tests.ps1).
    Test users sign in with a PasswordHasher V3 hash written by SQL; passwords stay in variables and are never printed.

    Author: admin@nexroa.com
    Copyright: (c) 2026 NEXORA
#>

$p2bTag = [guid]::NewGuid().ToString('N').Substring(0, 6)
$p2b = @{}
$p2bDb = 'nexora_acct_engine'
$p2bAccounts = "$GatewayUrl/api/v1/accounts"
$p2bHarness = "$SampleUrl/api/v1/dev/accounting-events"
$p2bExceptions = "$p2bAccounts/posting-exceptions"
$p2bVouchers = "$p2bAccounts/vouchers"
$p2bJournals = "$p2bAccounts/journals"
$p2bRecs = "$p2bAccounts/bank-reconciliations"
$p2bYears = "$p2bAccounts/years"
$p2bChart = "$p2bAccounts/chart/accounts"
$p2bOpening = "$p2bAccounts/opening-balances"
$p2bAllocations = "$p2bAccounts/allocations"
$p2bPermissions = @('accounts.coa.view', 'accounts.coa.edit', 'accounts.year.view', 'accounts.year.create', 'accounts.year.close', 'accounts.period.open', 'accounts.period.close',
    'accounts.journal.view', 'accounts.journal.create', 'accounts.journal.submit', 'accounts.journal.post',
    'accounts.voucher.view', 'accounts.voucher.create', 'accounts.voucher.submit', 'accounts.voucher.post',
    'accounts.party.view', 'accounts.party.create', 'accounts.bank.view', 'accounts.bank.configure', 'accounts.bank.reconcile', 'accounts.allocation.manage',
    'accounts.opening.view', 'accounts.opening.edit', 'accounts.opening.finalise', 'accounts.event.view', 'accounts.event.configure',
    'accounts.posting-exception.view', 'accounts.posting-exception.reprocess', 'accounts.posting-exception.discard', 'accounts.trial-balance.view')

function Get-P2bScalar([string] $Sql) { Get-SqlScalar $Sql $p2bDb }

function New-P2bUser([string] $Name, [string[]] $Permissions) {
    $username = "rt.$p2bTag.$Name"
    $r = Invoke-Api POST "$UserAdminUrl/api/v1/users" (@{ username = $username; email = "$username@rt.nexora.local"; firstName = 'RT'; lastName = $Name; organizationIds = @($p2b.Company); defaultOrganizationId = $p2b.Company } | ConvertTo-Json -Compress)
    Assert-Equal 201 $r.Code "create $username ($($r.Body))"
    $id = $r.Json.data.id
    Wait-Until { (Get-SqlScalar "select identity_status from useradmin.users where id = '$id';" 'nexora_useradmin') -eq 'Provisioned' } 60 "provisioning of $username"
    $role = (Invoke-Api POST "$UserAdminUrl/api/v1/roles" (@{ code = "RT_P2B_$($p2bTag)_$Name".ToUpper(); name = "RT exit 2B $p2bTag $Name" } | ConvertTo-Json -Compress)).Json.data
    Assert-Equal 200 (Invoke-Api PUT "$UserAdminUrl/api/v1/roles/$($role.id)/permissions" (@{ permissionKeys = @($Permissions); rowVersion = $role.rowVersion } | ConvertTo-Json -Compress)).Code "permissions of $Name"
    Assert-Equal 200 (Invoke-Api PUT "$UserAdminUrl/api/v1/users/$id/roles" (@{ organizationId = $p2b.Company; roleIds = @($role.id) } | ConvertTo-Json -Compress)).Code "role of $Name"
    $password = New-PolicyPassword
    Invoke-Sql "update identity.user_credentials set password_hash = '$(New-PasswordHashV3 $password)', must_change_password = false where user_id = '$id';" -Database 'nexora_identity' | Out-Null
    $login = Invoke-Login $username $password
    Assert-Equal 200 $login.Code "login of $username"
    [pscustomobject]@{ Id = $id; Username = $username; Token = $login.Json.data.accessToken }
}

function Invoke-P2bAs($User, [string] $Method, [string] $Url, $Body = $null) {
    $json = if ($null -eq $Body) { $null } else { $Body | ConvertTo-Json -Compress -Depth 8 }
    Invoke-Api $Method $Url $json @{ Authorization = "Bearer $($User.Token)" } -NoAuth
}

function Assert-P2bError($Response, [int] $Status, [string] $Code, [string] $What) {
    Assert-Equal $Status $Response.Code "$What status ($($Response.Body))"
    Assert-True (@($Response.Json.errors | ForEach-Object { $_.code }) -contains $Code) "$What error code $Code ($($Response.Body))"
}

function Get-P2bAccount([string] $Code) { Get-SqlScalar "select id from acctcfg.ledger_accounts where organization_id = '$($p2b.Company)' and code = '$Code';" 'nexora_acct_config' }

function Wait-P2bAudit([string] $Action, [string] $EntityId) {
    Wait-Until { [int](Get-SqlScalar "select count(*) from audit.audit_records where action = '$Action' and entity_id = '$EntityId';" 'nexora_audit') -ge 1 } 30 "$Action audited for $EntityId"
}

# ---- Accounting events (AutoPosting.Tests.ps1) ----------------------------------------------------------------------
function New-P2bDocument([string] $Number, [string] $Date = '2026-01-20', $Party = $null, $Bank = $null) {
    @{ organizationUnitId = $p2b.Company; sourceModule = 'Sales'; sourceDocumentType = 'RtDocument'; sourceDocumentId = "$Number-$p2bTag"; documentNumber = "$Number-$p2bTag"; documentDate = $Date
       narration = "RT exit $Number"; partyId = $Party; bankAccountId = $Bank; paymentMethod = 'CASH'; dueDate = '2026-02-19' }
}

# Publishes one contract through the Sample harness as the administrator; returns the event id.
function Send-P2bEvent([string] $Contract, [hashtable] $Payload, $EventId = $null) {
    $Payload.organizationId = $p2b.Company
    $body = @{ contract = $Contract; payload = $Payload; eventId = $EventId } | ConvertTo-Json -Compress -Depth 8
    $r = Invoke-Api POST $p2bHarness $body
    Assert-Equal 200 $r.Code "harness publish ($($r.Body))"
    $r.Json.data.eventId
}

function Wait-P2bProcessed([string] $EventId, [string] $Outcome) {
    Wait-Until { (Get-P2bScalar "select outcome from engine.processed_accounting_events where source_event_id = '$EventId';") -eq $Outcome } 60 "event $EventId $Outcome"
}

function Get-P2bException([string] $EventId) { Get-P2bScalar "select id from engine.posting_exceptions where source_event_id = '$EventId' order by created_at desc limit 1;" }

function New-P2bMapping([string] $EventCode, [string] $Component, [string] $Side, [string] $Source, [string] $Role = $null, [string] $Account = $null) {
    $body = @{ eventCode = $EventCode; component = $Component; side = $Side; accountSource = $Source }
    if ($Role) { $body.accountRole = $Role }
    if ($Account) { $body.ledgerAccountId = $Account }
    $r = Invoke-P2bAs $p2b.Clerk POST "$p2bAccounts/events/mappings" $body
    Assert-Equal 201 $r.Code "mapping $EventCode $Component $Side ($($r.Body))"
    [void]$p2b.Mappings.Add("$($r.Json.data.id)")
}

# ---- Journals and vouchers (Allocations.Tests.ps1, Vouchers.Tests.ps1) -----------------------------------------------
function New-P2bLine([string] $Account, [decimal] $Debit, [decimal] $Credit, $Party = $null, [string] $Ref = $null) {
    $line = [ordered]@{ ledgerAccountId = $Account; debit = $Debit; credit = $Credit; description = 'RT exit line' }
    if ($Party) { $line.partyId = $Party }
    if ($Ref) { $line.documentRef = $Ref }
    $line
}

# General journal: draft -> submit -> auto-approval -> post; returns the journal id.
function Invoke-P2bJournal([object[]] $Lines, [string] $Date) {
    $d = Invoke-P2bAs $p2b.Clerk POST $p2bJournals ([ordered]@{ journalDate = $Date; narration = "RT exit 2B $p2bTag"; lines = $Lines })
    Assert-Equal 201 $d.Code "journal draft ($($d.Body))"
    $id = $d.Json.data.id
    Assert-Equal 200 (Invoke-P2bAs $p2b.Clerk POST "$p2bJournals/$id/submit" @{ rowVersion = $d.Json.data.rowVersion }).Code 'submit'
    Wait-Until { (Invoke-P2bAs $p2b.Clerk GET "$p2bJournals/$id").Json.data.status -eq 'Approved' } 30 'automatic approval'
    Assert-Equal 200 (Invoke-P2bAs $p2b.Clerk POST "$p2bJournals/$id/post").Code 'post'
    $id
}

function New-P2bVoucher([string] $Type, [string] $Bank, [object[]] $Lines = @(), [hashtable] $Extra = @{}) {
    $body = [ordered]@{ voucherType = $Type; journalDate = '2026-01-20'; bankAccountId = $Bank; narration = "RT exit $Type $p2bTag"; lines = @($Lines) }
    foreach ($k in $Extra.Keys) { $body[$k] = $Extra[$k] }
    Invoke-P2bAs $p2b.Clerk POST $p2bVouchers $body
}

# Voucher draft (already created) -> submit -> auto-approval -> post; returns id and number.
function Invoke-P2bVoucherPost($Draft) {
    Assert-Equal 201 $Draft.Code "voucher draft ($($Draft.Body))"
    $id = $Draft.Json.data.journal.id
    $s = Invoke-P2bAs $p2b.Clerk POST "$p2bVouchers/$id/submit" @{ rowVersion = $Draft.Json.data.journal.rowVersion }
    Assert-Equal 200 $s.Code "voucher submit ($($s.Body))"
    Wait-Until { (Invoke-P2bAs $p2b.Clerk GET "$p2bVouchers/$id").Json.data.journal.status -eq 'Approved' } 30 'automatic approval'
    $p = Invoke-P2bAs $p2b.Clerk POST "$p2bVouchers/$id/post"
    Assert-Equal 200 $p.Code "voucher post ($($p.Body))"
    [pscustomobject]@{ Id = $id; Number = $p.Json.data.number }
}

function Get-P2bItem([string] $JournalId) { Get-P2bScalar "select id from engine.open_items where journal_id = '$JournalId' limit 1;" }

function Get-P2bOpen([string] $ItemId) { Get-P2bScalar "select open_amount::numeric(19,0)||'|'||status from engine.open_items where id = '$ItemId';" }

# Count and totals of the company's GL rows: "count|debit|credit".
function Get-P2bGl { Get-P2bScalar "select count(*)||'|'||coalesce(sum(base_debit), 0)::numeric(19,2)||'|'||coalesce(sum(base_credit), 0)::numeric(19,2) from engine.gl_entries where organization_id = '$($p2b.Company)';" }

# ---- Chart flags, periods and years (OpeningBalances.Tests.ps1, YearEnd.Tests.ps1) ----------------------------------
# Sets account flags through PUT /chart/accounts/{id} with the account's current attributes.
function Set-P2bFlag([string] $AccountId, [hashtable] $Flags) {
    $a = (Invoke-P2bAs $p2b.Clerk GET "$p2bChart/$AccountId").Json.data
    $fields = [ordered]@{ groupId = $a.groupId; code = $a.code; name = $a.name; description = $a.description; isContra = $a.isContra; statementClassificationCode = $a.statementClassificationCode
        cashFlowCategory = $a.cashFlowCategory; isPostingAllowed = $a.isPostingAllowed; controlKind = $a.controlKind; sortOrder = $a.sortOrder }
    foreach ($k in $Flags.Keys) { $fields[$k] = $Flags[$k] }
    Invoke-P2bAs $p2b.Clerk PUT "$p2bChart/$AccountId" @{ account = $fields; rowVersion = $a.rowVersion }
}

function Get-P2bYear([string] $Code) { @((Invoke-P2bAs $p2b.Clerk GET $p2bYears).Json.data | Where-Object code -eq $Code)[0] }

function Get-P2bPeriod([string] $Name) { @((Invoke-P2bAs $p2b.Clerk GET "$p2bYears/$($p2b.Fy2026)/periods").Json.data | Where-Object name -eq $Name)[0] }

function Invoke-P2bPeriod([string] $Name, [string] $Action) {
    $p = Get-P2bPeriod $Name
    Invoke-P2bAs $p2b.Clerk POST "$p2bAccounts/periods/$($p.id)/$Action" @{ rowVersion = $p.rowVersion }
}

# Net (debit - credit) of FY2026 from the derived balances for a list of quoted account ids.
function Get-P2bYearNet([string] $QuotedIds) {
    Get-P2bScalar "select coalesce(sum(debit_total - credit_total), 0)::numeric(19,2) from engine.account_balances where organization_id = '$($p2b.Company)' and year_id = '$($p2b.Fy2026)' and ledger_account_id::text in ($QuotedIds);"
}

# ---- Set-up --------------------------------------------------------------------------------------------------------
$p2bTypes = @{}
foreach ($t in (Invoke-Api GET "$UserAdminUrl/api/v1/organization-unit-types").Json.data) { $p2bTypes[$t.code] = $t.id }
$p2bEnterprise = Get-SqlScalar "select id from useradmin.organization_units where parent_id is null;" 'nexora_useradmin'
$p2bCreated = Invoke-Api POST "$UserAdminUrl/api/v1/organizations" (@{ typeId = $p2bTypes['COMPANY']; parentId = $p2bEnterprise; code = "RT-P2B-$p2bTag"; name = "RT exit 2B $p2bTag"; baseCurrencyCode = 'USD' } | ConvertTo-Json -Compress)
$p2b.Company = $p2bCreated.Json.data.id
$p2b.B1 = (Invoke-Api POST "$UserAdminUrl/api/v1/organizations" (@{ typeId = $p2bTypes['BRANCH']; parentId = $p2b.Company; code = "RT-P2B-$p2bTag-B1"; name = "RT exit 2B branch B1" } | ConvertTo-Json -Compress)).Json.data.id
$p2b.Mappings = New-Object System.Collections.ArrayList

Write-Host "`n[P2B-EX] Phase 2B exit criteria" -ForegroundColor Cyan

Invoke-TestCase 'P2B-EX-00' 'Set-up: company with branch B1, standard chart, FY2026; clerk, outsider and branch users; customer, bank and cash accounts; advance mappings (Dr BankAccount, Cr PartyControl)' {
    Assert-True ([bool]$p2b.Company -and [bool]$p2b.B1) "company and branch created ($($p2bCreated.Body))"
    Wait-Until { (Get-P2bScalar "select count(*) from engine.organizations where id = '$($p2b.B1)';") -eq '1' } 60 'branch known to the Engine'
    $setup = New-P2bUser 'setup' @('accounts.coa.apply-template', 'accounts.coa.view', 'accounts.year.view', 'accounts.year.create')
    Assert-Equal 200 (Invoke-P2bAs $setup POST "$p2bAccounts/chart/apply-template" @{ templateCode = 'STANDARD-IFRS' }).Code 'chart applied'
    $p2b.Fy2026 = (Invoke-P2bAs $setup POST $p2bYears @{ code = 'FY2026'; startDate = '2026-01-01' }).Json.data.id
    Assert-True ([bool]$p2b.Fy2026) 'FY2026 created'
    foreach ($a in @(@('CashLedger', '1111'), @('BankLedger', '1112'), @('Receivable', '1121'), @('Accrued', '2121'), @('Capital', '3100'), @('Retained', '3200'), @('Sales', '4100'), @('Rent', '6200'))) {
        $p2b[$a[0]] = Get-P2bAccount $a[1]
        Assert-True ([bool]$p2b[$a[0]]) "account $($a[1])"
    }
    $p2b.Clerk = New-P2bUser 'clerk' $p2bPermissions
    $p2b.Outsider = New-P2bUser 'outsider' @('accounts.journal.view')
    $p2b.Branch = New-P2bUser 'branch' @('accounts.bank.view', 'accounts.bank.reconcile')
    $scope = Invoke-Api PUT "$UserAdminUrl/api/v1/users/$($p2b.Branch.Id)/data-scopes?organizationId=$($p2b.Company)" (@{ scopes = @(@{ scopeType = 'Unit'; unitId = $p2b.B1; includeDescendants = $true }) } | ConvertTo-Json -Compress -Depth 5)
    Assert-Equal 200 $scope.Code "data scope B1 ($($scope.Body))"
    $c = Invoke-P2bAs $p2b.Clerk POST "$p2bAccounts/parties" @{ code = "C-$p2bTag"; name = 'RT exit 2B customer'; partyType = 'Customer'; creditDays = 30; receivableAccountId = $p2b.Receivable }
    Assert-Equal 201 $c.Code "customer ($($c.Body))"
    $p2b.Customer = $c.Json.data.id
    $b = Invoke-P2bAs $p2b.Clerk POST "$p2bAccounts/bank-accounts" @{ kind = 'Bank'; ledgerAccountId = $p2b.BankLedger; name = "RT exit bank $p2bTag" }
    Assert-Equal 201 $b.Code "bank account ($($b.Body))"
    $p2b.Bank = $b.Json.data.id
    $k = Invoke-P2bAs $p2b.Clerk POST "$p2bAccounts/bank-accounts" @{ kind = 'Cash'; ledgerAccountId = $p2b.CashLedger; name = "RT exit cash $p2bTag" }
    Assert-Equal 201 $k.Code "cash account ($($k.Body))"
    $p2b.Cash = $k.Json.data.id
    New-P2bMapping 'CUSTOMER_ADVANCE_RECEIVED' 'Amount' 'Dr' 'Role' 'BankAccount'
    New-P2bMapping 'CUSTOMER_ADVANCE_RECEIVED' 'Amount' 'Cr' 'Role' 'PartyControl'
}

Invoke-TestCase 'P2B-EX-01' 'X1: the same CustomerAdvanceReceivedV1 (same event id) sent three times -> exactly one Auto journal and one Advance open item' {
    $id = [guid]::NewGuid().ToString()
    $payload = @{ document = (New-P2bDocument 'ADV1' '2026-01-20' $p2b.Customer $p2b.Bank); amount = 500 }
    1..3 | ForEach-Object { $null = Send-P2bEvent 'CustomerAdvanceReceivedV1' $payload $id }
    Wait-P2bProcessed $id 'Posted'
    Start-Sleep -Seconds 3   # let the two duplicates arrive
    Assert-Equal '1|1' (Get-P2bScalar "select (select count(*) from engine.journals where source_event_id = '$id')||'|'||(select count(*) from engine.processed_accounting_events where source_event_id = '$id');") 'one journal, processed once'
    Assert-Equal 'Auto|Posted|AJ-FY2026-000001' (Get-P2bScalar "select journal_type||'|'||status||'|'||number from engine.journals where source_event_id = '$id';") 'Auto journal posted'
    $journal = Get-P2bScalar "select id from engine.journals where source_event_id = '$id';"
    Assert-Equal '1|Advance|500' (Get-P2bScalar "select count(*)||'|'||max(kind)||'|'||max(original_amount)::numeric(19,0) from engine.open_items where journal_id = '$journal';") 'one Advance open item'
    Assert-Equal '2' (Get-P2bScalar "select count(*) from engine.gl_entries where journal_id = '$journal';") 'GL rows once'
}

Invoke-TestCase 'P2B-EX-02' 'X2: an unmapped sales invoice -> posting exception mapping.missing; after the mapping is added the reprocess posts it (Reprocessed with a journal); an unknown customer is discarded with a reason' {
    $id = Send-P2bEvent 'SalesInvoicePostedV1' @{ document = (New-P2bDocument 'INV1' '2026-01-21' $p2b.Customer); grossAmount = 1000; netAmount = 1000; taxAmount = 0; discountAmount = 0 }
    Wait-P2bProcessed $id 'Exception'
    $ex = Get-P2bException $id
    Assert-Equal 'Open|mapping.missing|0' (Get-P2bScalar "select status||'|'||reason_code||'|'||(select count(*) from engine.journals where source_event_id = '$id') from engine.posting_exceptions where id = '$ex';") 'open exception, nothing posted'
    New-P2bMapping 'SALES_INVOICE_POSTED' 'GrossAmount' 'Dr' 'Role' 'PartyControl'
    New-P2bMapping 'SALES_INVOICE_POSTED' 'NetAmount' 'Cr' 'Fixed' $null $p2b.Sales
    $r = Invoke-P2bAs $p2b.Clerk POST "$p2bExceptions/$ex/reprocess"
    Assert-Equal '200|True|Reprocessed' "$($r.Code)|$($r.Json.data.posted)|$($r.Json.data.status)" "reprocess ($($r.Body))"
    Assert-True ([bool]$r.Json.data.journalId) 'journal linked'
    Assert-Equal "Reprocessed|$($r.Json.data.journalId)" (Get-P2bScalar "select status||'|'||journal_id from engine.posting_exceptions where id = '$ex';") 'exception resolved'
    Assert-Equal 'Auto|Posted|Posted' (Get-P2bScalar "select j.journal_type||'|'||j.status||'|'||p.outcome from engine.journals j join engine.processed_accounting_events p on p.journal_id = j.id where p.source_event_id = '$id';") 'Auto journal posted, event Posted'
    $p2b.Reprocessed = $ex
    $unknown = Send-P2bEvent 'CustomerAdvanceReceivedV1' @{ document = (New-P2bDocument 'ADV2' '2026-01-22' ([guid]::NewGuid().ToString()) $p2b.Bank); amount = 70 }
    Wait-P2bProcessed $unknown 'Exception'
    $ex2 = Get-P2bException $unknown
    Assert-Equal 'party.unknown' (Get-P2bScalar "select reason_code from engine.posting_exceptions where id = '$ex2';") 'reason party.unknown'
    $rv = (Invoke-P2bAs $p2b.Clerk GET "$p2bExceptions/$ex2").Json.data.rowVersion
    $d = Invoke-P2bAs $p2b.Clerk POST "$p2bExceptions/$ex2/discard" @{ reason = 'RT exit unknown customer'; rowVersion = $rv }
    Assert-Equal 'Discarded' "$($d.Json.data.status)" "discard ($($d.Body))"
    $p2b.Discarded = $ex2
    Assert-Equal '0' (Get-P2bScalar "select count(*) from engine.posting_exceptions where organization_id = '$($p2b.Company)' and status = 'Open';") 'no open exception left'
}

Invoke-TestCase 'P2B-EX-04' 'X4: Receipt, Payment and Contra vouchers post with their own gapless numbers per type and year (RCV / PAY / CON -FY2026-)' {
    $r1 = Invoke-P2bVoucherPost (New-P2bVoucher 'Receipt' $p2b.Bank @((New-P2bLine $p2b.Sales 0 100)))
    $p1 = Invoke-P2bVoucherPost (New-P2bVoucher 'Payment' $p2b.Bank @((New-P2bLine $p2b.Rent 300 0)) @{ payee = 'RT landlord' })
    $r2 = Invoke-P2bVoucherPost (New-P2bVoucher 'Receipt' $p2b.Cash @((New-P2bLine $p2b.Sales 0 50)))
    $c1 = Invoke-P2bVoucherPost (New-P2bVoucher 'Contra' $p2b.Cash @() @{ counterBankAccountId = $p2b.Bank; amount = 40 })
    Assert-Equal 'RCV-FY2026-000001|PAY-FY2026-000001|RCV-FY2026-000002|CON-FY2026-000001' "$($r1.Number)|$($p1.Number)|$($r2.Number)|$($c1.Number)" 'numbers per type'
    foreach ($prefix in 'RCV', 'PAY', 'CON') {
        $numbers = Get-P2bScalar "select string_agg(number, ',' order by number) from engine.journals where organization_id = '$($p2b.Company)' and number like '$prefix-%';"
        $expected = if ($prefix -eq 'RCV') { 'RCV-FY2026-000001,RCV-FY2026-000002' } else { "$prefix-FY2026-000001" }
        Assert-Equal $expected $numbers "gapless $prefix sequence"
    }
    Assert-Equal '0.00' (Get-P2bScalar "select coalesce(sum(base_debit - base_credit), 0)::numeric(19,2) from engine.gl_entries where journal_id in ('$($r1.Id)','$($p1.Id)','$($r2.Id)','$($c1.Id)');") 'the vouchers post balanced'
    $p2b.Receipt1 = $r1.Id
}

Invoke-TestCase 'P2B-EX-05' 'X5: party open items reconcile with the control-account balance (verify difference 0, open items = GL); an allocation settles invoice and advance without changing the GL' {
    $invJournal = Invoke-P2bJournal @((New-P2bLine $p2b.Receivable 800 0 $p2b.Customer "XINV-$p2bTag"), (New-P2bLine $p2b.Sales 0 800)) '2026-01-12'
    $inv = Get-P2bItem $invJournal
    $rcv = Invoke-P2bVoucherPost (New-P2bVoucher 'Receipt' $p2b.Bank @((New-P2bLine $p2b.Receivable 0 800 $p2b.Customer "XRCPT-$p2bTag")) @{ partyId = $p2b.Customer })
    $adv = Get-P2bItem $rcv.Id
    Assert-Equal '800|Open' (Get-P2bOpen $inv) 'invoice open'
    Assert-Equal 'Advance|800|Open' (Get-P2bScalar "select kind||'|'||open_amount::numeric(19,0)||'|'||status from engine.open_items where id = '$adv';") 'receipt advance open'
    $gl = Get-P2bGl
    $a = Invoke-P2bAs $p2b.Clerk POST $p2bAllocations @{ partyId = $p2b.Customer; items = @(@{ debitOpenItemId = $inv; creditOpenItemId = $adv; amount = 800 }) }
    Assert-Equal 201 $a.Code "allocate ($($a.Body))"
    Assert-Equal '0|Settled' (Get-P2bOpen $inv) 'invoice settled'
    Assert-Equal '0|Settled' (Get-P2bOpen $adv) 'advance settled'
    Assert-Equal $gl (Get-P2bGl) 'GL rows and totals unchanged by the allocation'
    $p2b.Allocation = "$(@($a.Json.data)[0].id)"
    $rows = @((Invoke-P2bAs $p2b.Clerk GET "$p2bAccounts/open-items/verify").Json.data)
    $mine = @($rows | Where-Object { $_.ledgerAccountId -eq $p2b.Receivable })
    Assert-Equal 1 $mine.Count "receivable control account listed ($($rows | ConvertTo-Json -Compress))"
    Assert-True (@($rows | Where-Object { [double]$_.difference -ne 0 }).Count -eq 0) 'verify difference 0 everywhere'
    $glNet = [double](Get-P2bScalar "select coalesce(sum(base_debit - base_credit), 0) from engine.gl_entries where organization_id = '$($p2b.Company)' and ledger_account_id = '$($p2b.Receivable)';")
    Assert-Equal "$glNet" "$([double]$mine[0].openItemsBalance)" 'open items = GL balance of the receivable control account'
}

Invoke-TestCase 'P2B-EX-06' 'X6: opening balances post balanced (OB-FY2026-000001); the difference of 200 sits on the flagged opening-difference account 3100' {
    $f = Set-P2bFlag $p2b.Capital @{ isOpeningDifference = $true }
    Assert-Equal 200 $f.Code "flag 3100 ($($f.Body))"
    $lines = @((New-P2bLine $p2b.CashLedger 5000 0), (New-P2bLine $p2b.Receivable 1200 0 $p2b.Customer "OINV-$p2bTag"), (New-P2bLine $p2b.Accrued 0 6000))
    $lines[1].documentDate = '2025-12-15'
    $s = Invoke-P2bAs $p2b.Clerk PUT $p2bOpening @{ narration = "RT exit opening $p2bTag"; lines = $lines }
    Assert-Equal 200 $s.Code "save ($($s.Body))"
    $p2b.Opening = $s.Json.data.journal.id
    $rv = (Invoke-P2bAs $p2b.Clerk GET $p2bOpening).Json.data.journal.rowVersion
    $fin = Invoke-P2bAs $p2b.Clerk POST "$p2bOpening/finalise" @{ rowVersion = $rv }
    Assert-Equal 200 $fin.Code "finalise ($($fin.Body))"
    Assert-Equal "1|$($p2b.Capital)|0|200" (Get-P2bScalar "select count(*)||'|'||max(ledger_account_id::text)||'|'||max(debit)::numeric(19,0)||'|'||max(credit)::numeric(19,0) from engine.journal_lines where journal_id = '$($p2b.Opening)' and is_generated;") 'one generated credit of 200 on the flagged account'
    Wait-Until { (Invoke-P2bAs $p2b.Clerk GET "$p2bJournals/$($p2b.Opening)").Json.data.status -eq 'Approved' } 30 'automatic approval'
    $p = Invoke-P2bAs $p2b.Clerk POST "$p2bJournals/$($p2b.Opening)/post"
    Assert-Equal '200|OB-FY2026-000001' "$($p.Code)|$($p.Json.data.number)" "post ($($p.Body))"
    Assert-Equal '4|6200.00|6200.00' (Get-P2bScalar "select count(*)||'|'||sum(base_debit)::numeric(19,2)||'|'||sum(base_credit)::numeric(19,2) from engine.gl_entries where journal_id = '$($p2b.Opening)';") 'posted balanced'
    $tb = (Invoke-P2bAs $p2b.Clerk GET "$p2bAccounts/trial-balance?asOf=2026-01-31").Json.data
    $flagged = @($tb.rows | Where-Object { $_.id -eq $p2b.Capital })[0]
    Assert-Equal 'True|200|True' "$($tb.balanced)|$([double]$flagged.closingCredit)|$($flagged.isOpeningDifference)" 'trial balance balanced, the difference on the flagged account'
}

Invoke-TestCase 'P2B-EX-07' 'X7: a completed bank reconciliation - book balance minus uncleared items equals the statement balance' {
    $s = Invoke-P2bAs $p2b.Clerk POST $p2bRecs @{ bankAccountId = $p2b.Bank; statementDate = '2026-01-31'; statementBalance = 0 }
    Assert-Equal 201 $s.Code "start ($($s.Body))"
    $p2b.Rec = $s.Json.data.reconciliation.id
    $rows = @($s.Json.data.rows)
    Assert-True ($rows.Count -ge 2) "candidate rows ($($rows.Count))"
    $keep = $rows[$rows.Count - 1]
    $cleared = @(foreach ($row in $rows[0..($rows.Count - 2)]) { @{ glEntryId = $row.glEntryId; clearedDate = '2026-01-31' } })
    $uncleared = [decimal]$keep.debit - [decimal]$keep.credit
    $statement = [decimal]$s.Json.data.bookBalance - $uncleared
    $saved = Invoke-P2bAs $p2b.Clerk PUT "$p2bRecs/$($p2b.Rec)/items" @{ cleared = $cleared; statementLines = @(); statementBalance = $statement; rowVersion = $s.Json.data.reconciliation.rowVersion }
    Assert-Equal 200 $saved.Code "ticks ($($saved.Body))"
    Assert-Equal '0' "$([double]$saved.Json.data.difference)" 'difference 0 with one row left uncleared'
    $c = Invoke-P2bAs $p2b.Clerk POST "$p2bRecs/$($p2b.Rec)/complete" @{ rowVersion = $saved.Json.data.reconciliation.rowVersion }
    Assert-Equal 200 $c.Code "complete ($($c.Body))"
    $frozen = Get-P2bScalar "select status||'|'||uncleared_total::numeric(19,2)||'|'||statement_balance::numeric(19,2)||'|'||(book_balance - uncleared_total - statement_balance)::numeric(19,2) from engine.bank_reconciliations where id = '$($p2b.Rec)';"
    Assert-Equal ('Completed|{0}|{1}|0.00' -f $uncleared.ToString('0.00', [Globalization.CultureInfo]::InvariantCulture), $statement.ToString('0.00', [Globalization.CultureInfo]::InvariantCulture)) $frozen 'frozen: book - uncleared = statement'
}

Invoke-TestCase 'P2B-EX-08' 'X8: a journal line on the receivable control account without a party is refused at submit (setting Block, the default); nothing posted' {
    $d = Invoke-P2bAs $p2b.Clerk POST $p2bJournals ([ordered]@{ journalDate = '2026-01-26'; narration = "RT exit no party $p2bTag"; lines = @((New-P2bLine $p2b.Receivable 100 0), (New-P2bLine $p2b.Sales 0 100)) })
    Assert-Equal 201 $d.Code "draft saved ($($d.Body))"
    Assert-P2bError (Invoke-P2bAs $p2b.Clerk POST "$p2bJournals/$($d.Json.data.id)/submit" @{ rowVersion = $d.Json.data.rowVersion }) 400 'journal.party_required' 'submit without party'
    Assert-Equal 'Draft|0' (Get-P2bScalar "select j.status||'|'||(select count(*) from engine.gl_entries g where g.journal_id = j.id) from engine.journals j where j.id = '$($d.Json.data.id)';") 'still a draft, no GL rows'
}

# X3 runs after the tests that post into FY2026: the close freezes the year.
Invoke-TestCase 'P2B-EX-03' 'X3: year-end close moves income / expense to Retained Earnings (CL-FY2026-000001); FY2027 opening check matches; trial balance balances' {
    $r = Set-P2bFlag $p2b.Retained @{ isRetainedEarnings = $true }
    Assert-Equal 200 $r.Code "Retained Earnings flagged ($($r.Body))"
    $p2b.Fy2027 = (Invoke-P2bAs $p2b.Clerk POST $p2bYears @{ code = 'FY2027'; startDate = '2027-01-01' }).Json.data.id
    Assert-True ([bool]$p2b.Fy2027) 'FY2027 created'
    foreach ($m in 1..12) {
        $name = (Get-Date -Year 2026 -Month $m -Day 1).ToString('MMM yyyy', [Globalization.CultureInfo]::InvariantCulture)
        if ((Get-P2bPeriod $name).status -eq 'Future') { Assert-Equal 200 (Invoke-P2bPeriod $name 'open').Code "open $name" }
        Assert-Equal 200 (Invoke-P2bPeriod $name 'soft-close').Code "soft-close $name"
        if ($m -le 11) { Assert-Equal 200 (Invoke-P2bPeriod $name 'close').Code "close $name" }
    }
    $c = (Invoke-P2bAs $p2b.Clerk GET "$p2bYears/$($p2b.Fy2026)/close-checklist").Json.data
    Assert-Equal 'True' "$($c.canClose)" "checklist passes ($((@($c.items | Where-Object { -not $_.passed } | ForEach-Object { $_.message })) -join ' | '))"
    $pl = Get-SqlScalar "select string_agg(quote_literal(id::text), ',') from acctcfg.ledger_accounts where organization_id = '$($p2b.Company)' and left(code, 1) in ('4','5','6','7','8');" 'nexora_acct_config'
    $retained = "'$($p2b.Retained)'"
    $plBefore = [decimal](Get-P2bYearNet $pl)
    $retainedBefore = [decimal](Get-P2bYearNet $retained)
    Assert-True ($plBefore -ne 0) "income / expense have a result before the close ($plBefore)"
    $close = Invoke-P2bAs $p2b.Clerk POST "$p2bYears/$($p2b.Fy2026)/close" @{ rowVersion = (Get-P2bYear 'FY2026').rowVersion }
    Assert-Equal 200 $close.Code "close requested ($($close.Body))"
    Wait-Until { (Get-P2bYear 'FY2026').status -eq 'Closed' } 90 'FY2026 Closed'
    $year = Get-P2bYear 'FY2026'
    Assert-Equal 'CL-FY2026-000001' $year.closingJournalNumber 'closing journal number'
    Assert-Equal 'Closing|Posted|2026-12-31' (Get-P2bScalar "select journal_type||'|'||status||'|'||journal_date from engine.journals where id = '$($year.closingJournalId)';") 'closing journal posted at year end'
    Assert-Equal '0.00' (Get-P2bYearNet $pl) 'income / expense zero for FY2026'
    Assert-Equal ($retainedBefore + $plBefore).ToString('0.00', [Globalization.CultureInfo]::InvariantCulture) (Get-P2bYearNet $retained) 'Retained Earnings holds the result'
    Assert-Equal 'Closed' (Get-P2bPeriod 'Dec 2026').status 'period 12 Closed'
    $check = Invoke-P2bAs $p2b.Clerk GET "$p2bAccounts/trial-balance/opening-check?yearId=$($p2b.Fy2027)"
    Assert-Equal 200 $check.Code "opening check ($($check.Body))"
    Assert-Equal 'True|2026-12-31' "$($check.Json.data.matches)|$($check.Json.data.asOfDate)" 'FY2027 opening matches the snapshot'
    Assert-True ([int](Get-P2bScalar "select count(*) from engine.year_opening_balances where organization_id = '$($p2b.Company)' and year_id = '$($p2b.Fy2027)' and superseded_at is null;") -ge 1) 'opening snapshot written'
    Assert-Equal 'True' "$((Invoke-P2bAs $p2b.Clerk GET "$p2bAccounts/trial-balance?asOf=2026-12-31").Json.data.balanced)" 'trial balance balances'
}

Invoke-TestCase 'P2B-EX-09' 'X9: new endpoints refuse a user without the permission (403) and a branch-scoped user on company-level data; the trial balance still balances' {
    $o = $p2b.Outsider
    $checks = @(
        @('GET', "$($p2bVouchers)?voucherType=Receipt", $null, 'vouchers'),
        @('GET', "$p2bAccounts/parties", $null, 'parties'),
        @('GET', "$p2bAccounts/open-items/verify", $null, 'open-item verify'),
        @('POST', $p2bAllocations, @{ partyId = $p2b.Customer; items = @(@{ debitOpenItemId = [guid]::NewGuid().ToString(); creditOpenItemId = [guid]::NewGuid().ToString(); amount = 1 }) }, 'allocations'),
        @('GET', "$($p2bRecs)?bankAccountId=$($p2b.Bank)", $null, 'bank reconciliations'),
        @('GET', $p2bOpening, $null, 'opening balances'),
        @('GET', "$p2bAccounts/events/mappings?eventCode=CUSTOMER_ADVANCE_RECEIVED", $null, 'event mappings'),
        @('GET', $p2bExceptions, $null, 'posting exceptions'),
        @('POST', "$p2bYears/$($p2b.Fy2026)/close", @{ rowVersion = 1 }, 'year close'),
        @('GET', "$p2bAccounts/trial-balance?asOf=2026-12-31", $null, 'trial balance'))
    foreach ($ch in $checks) {
        Assert-Equal 403 (Invoke-P2bAs $o $ch[0] $ch[1] $ch[2]).Code "$($ch[3]) without the permission"
    }
    Assert-Equal 403 (Invoke-P2bAs $p2b.Branch GET "$p2bRecs/$($p2b.Rec)").Code 'branch-scoped user cannot open a company-level reconciliation'
    Assert-P2bError (Invoke-P2bAs $p2b.Branch POST $p2bRecs @{ bankAccountId = $p2b.Bank; statementDate = '2026-02-28'; statementBalance = 0 }) 403 'data_scope.denied' 'branch-scoped reconciler'
    $tb = (Invoke-P2bAs $p2b.Clerk GET "$p2bAccounts/trial-balance?asOf=2026-12-31").Json.data
    Assert-Equal 'True' "$($tb.balanced)" 'trial balance balanced'
}

Invoke-TestCase 'P2B-EX-10' 'X10: mappings, vouchers, allocations, reconciliations, reprocess / discard, opening balances and year close are audited' {
    $ids = (@($p2b.Mappings) | ForEach-Object { "'$_'" }) -join ','
    Wait-Until { [int](Get-SqlScalar "select count(distinct entity_id) from audit.audit_records where action = 'accounts.event-mapping.created' and entity_id in ($ids);" 'nexora_audit') -eq @($p2b.Mappings).Count } 30 'mapping creations audited'
    Wait-P2bAudit 'accounts.voucher.created' $p2b.Receipt1
    Wait-P2bAudit 'accounts.journal.posted' $p2b.Receipt1
    Wait-P2bAudit 'accounts.allocation.created' $p2b.Customer
    Wait-P2bAudit 'accounts.bank-reconciliation.started' $p2b.Rec
    Wait-P2bAudit 'accounts.bank-reconciliation.completed' $p2b.Rec
    Wait-P2bAudit 'accounts.posting-exception.reprocessed' $p2b.Reprocessed
    Wait-P2bAudit 'accounts.posting-exception.discarded' $p2b.Discarded
    Wait-P2bAudit 'accounts.opening.finalised' $p2b.Opening
    Wait-P2bAudit 'accounts.year.close-requested' $p2b.Fy2026
    Wait-P2bAudit 'accounts.year.closed' $p2b.Fy2026
}
