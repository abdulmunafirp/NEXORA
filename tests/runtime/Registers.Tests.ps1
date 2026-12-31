<#
.SYNOPSIS
    Register and sub-ledger report runtime tests (Phase 3 C5). Dot-sourced by Invoke-RuntimeTests.ps1.

.DESCRIPTION
    RG cases of docs/implementation/Phase3_C5_Task_Plan.md section 6: journal and voucher registers equal to the Engine
    (RG-02, RG-03), AR / AP ageing today and at a past date against the Engine's open items and allocations, and per party
    against the Engine ledger (RG-04, RG-05), ageing settings (RG-06), party statements (RG-07), transaction summaries
    (RG-08), isolation and permission families (RG-09), allocation / header events (RG-10), rebuild equivalence and
    allocation drift (RG-11), the C5 upgrade of a company loaded before C5 (RG-12) and ledger-first behaviour (RG-13);
    C6b: export-log of the register / receivable / payable families, the report form and party search, the menu (RG-20).

    Each run creates its own company (USD) with branches B1 / B2, the standard IFRS chart, FY2026, customers (two
    categories), a supplier and a party of type Both, a bank and a cash account, opening balances, invoices, credit notes,
    vouchers (receipt with instrument, payment with payee, contra), allocations (one reversed) and a reversed journal.
    Allocations are made today, the postings in January 2026, so "before the allocations" is any date before today.
    Settings changed by a test are removed in finally. Passwords stay in variables, never printed.

    Author: admin@nexroa.com
    Copyright: (c) 2026 NEXORA
#>

Add-Type -AssemblyName System.Net.Http

$rgTag = [guid]::NewGuid().ToString('N').Substring(0, 6)
$rg = @{}
$rgDb = 'nexora_reporting'
$rgApi = "$GatewayUrl/api/v1/reports"
$rgAcc = "$GatewayUrl/api/v1/accounts"
$rgInv = [Globalization.CultureInfo]::InvariantCulture
$rgToday = (Get-Date).ToUniversalTime().ToString('yyyy-MM-dd', $rgInv)

function Get-RgScalar([string] $Sql) { Get-SqlScalar $Sql $rgDb }
function Get-RgEngine([string] $Sql) { Get-SqlScalar $Sql 'nexora_acct_engine' }
function Format-RgAmount($Value) { ([decimal]$Value).ToString('0.00', $rgInv) }

function New-RgUser([string] $Company, [string] $Name, [string[]] $Permissions) {
    $username = "rt.$rgTag.$Name"
    $r = Invoke-Api POST "$UserAdminUrl/api/v1/users" (@{ username = $username; email = "$username@rt.nexora.local"; firstName = 'RT'; lastName = $Name; organizationIds = @($Company); defaultOrganizationId = $Company } | ConvertTo-Json -Compress)
    Assert-Equal 201 $r.Code "create $username ($($r.Body))"
    $id = $r.Json.data.id
    Wait-Until { (Get-SqlScalar "select identity_status from useradmin.users where id = '$id';" 'nexora_useradmin') -eq 'Provisioned' } 60 "provisioning of $username"
    $role = (Invoke-Api POST "$UserAdminUrl/api/v1/roles" (@{ code = "RT_RG_$($rgTag)_$Name".ToUpper(); name = "RT registers $rgTag $Name" } | ConvertTo-Json -Compress)).Json.data
    Assert-Equal 200 (Invoke-Api PUT "$UserAdminUrl/api/v1/roles/$($role.id)/permissions" (@{ permissionKeys = @(Get-RtPartyPermissions $Permissions); rowVersion = $role.rowVersion } | ConvertTo-Json -Compress)).Code "permissions of $Name"
    Assert-Equal 200 (Invoke-Api PUT "$UserAdminUrl/api/v1/users/$id/roles" (@{ organizationId = $Company; roleIds = @($role.id) } | ConvertTo-Json -Compress)).Code "role of $Name"
    $password = New-PolicyPassword
    Invoke-Sql "update identity.user_credentials set password_hash = '$(New-PasswordHashV3 $password)', must_change_password = false where user_id = '$id';" -Database 'nexora_identity' | Out-Null
    $login = Invoke-Login $username $password
    Assert-Equal 200 $login.Code "login of $username"
    [pscustomobject]@{ Id = $id; Username = $username; Token = $login.Json.data.accessToken }
}

function Invoke-RgAs($User, [string] $Method, [string] $Url, $Body = $null) {
    $json = if ($null -eq $Body) { $null } else { $Body | ConvertTo-Json -Compress -Depth 10 }
    Invoke-Api $Method $Url $json @{ Authorization = "Bearer $($User.Token)" } -NoAuth
}

function Assert-RgError($Response, [int] $Status, [string] $Code, [string] $What) {
    Assert-Equal $Status $Response.Code "$What status ($($Response.Body))"
    Assert-True (@($Response.Json.errors | ForEach-Object { $_.code }) -contains $Code) "$What error code $Code ($($Response.Body))"
}

function Get-RgAccount([string] $Code) { Get-SqlScalar "select id from acctcfg.ledger_accounts where organization_id = '$($rg.Company)' and code = '$Code';" 'nexora_acct_config' }

function New-RgLine([string] $Account, [decimal] $Debit, [decimal] $Credit, [string] $Unit = $null, [string] $Party = $null, [string] $Ref = $null) {
    $line = [ordered]@{ ledgerAccountId = $Account; debit = $Debit; credit = $Credit; description = 'RT register line' }
    if ($Unit) { $line.organizationUnitId = $Unit }
    if ($Party) { $line.partyId = $Party }
    if ($Ref) { $line.documentRef = $Ref }
    $line
}

function Invoke-RgJournal([object[]] $Lines, [string] $Date, [string] $Unit = $null, [string] $Narration = "RT register $rgTag") {
    $body = [ordered]@{ journalDate = $Date; narration = $Narration; lines = $Lines }
    if ($Unit) { $body.organizationUnitId = $Unit }
    $d = Invoke-RgAs $rg.Clerk POST "$rgAcc/journals" $body
    Assert-Equal 201 $d.Code "journal draft ($($d.Body))"
    $id = $d.Json.data.id
    Assert-Equal 200 (Invoke-RgAs $rg.Clerk POST "$rgAcc/journals/$id/submit" @{ rowVersion = $d.Json.data.rowVersion }).Code 'submit'
    Wait-Until { (Invoke-RgAs $rg.Clerk GET "$rgAcc/journals/$id").Json.data.status -eq 'Approved' } 30 'automatic approval'
    Assert-Equal 200 (Invoke-RgAs $rg.Clerk POST "$rgAcc/journals/$id/post").Code 'post'
    $id
}

function Invoke-RgVoucher([string] $Type, [string] $Bank, [object[]] $Lines, [string] $Date, [hashtable] $Extra = @{}) {
    $body = [ordered]@{ voucherType = $Type; journalDate = $Date; bankAccountId = $Bank; narration = "RT $Type $rgTag"; lines = @($Lines) }
    foreach ($k in $Extra.Keys) { $body[$k] = $Extra[$k] }
    $d = Invoke-RgAs $rg.Clerk POST "$rgAcc/vouchers" $body
    Assert-Equal 201 $d.Code "voucher draft ($($d.Body))"
    $id = $d.Json.data.journal.id
    Assert-Equal 200 (Invoke-RgAs $rg.Clerk POST "$rgAcc/vouchers/$id/submit" @{ rowVersion = $d.Json.data.journal.rowVersion }).Code 'voucher submit'
    Wait-Until { (Invoke-RgAs $rg.Clerk GET "$rgAcc/vouchers/$id").Json.data.journal.status -eq 'Approved' } 30 'voucher approval'
    Assert-Equal 200 (Invoke-RgAs $rg.Clerk POST "$rgAcc/vouchers/$id/post").Code 'voucher post'
    $id
}

function Get-RgItem([string] $JournalId) { Get-RgEngine "select id from engine.open_items where journal_id = '$JournalId' limit 1;" }

function New-RgAllocation([string] $Party, [string] $Debit, [string] $Credit, [decimal] $Amount) {
    $a = Invoke-RgAs $rg.Clerk POST "$rgAcc/allocations" @{ partyId = $Party; items = @(@{ debitOpenItemId = $Debit; creditOpenItemId = $Credit; amount = $Amount }) }
    Assert-True ($a.Code -in 200, 201) "allocation ($($a.Code) $($a.Body))"
    Get-RgEngine "select id from engine.allocations where debit_open_item_id = '$Debit' and credit_open_item_id = '$Credit' order by created_at desc limit 1;"
}

# Reporting equal to the Engine: GL rows, open items (id, version, open amount) and allocations (id, version).
function Get-RgDigest {
    "$(Get-RgScalar "select count(*) from reporting.ledger_lines where organization_id = '$($rg.Company)';")|" +
    "$(Get-RgScalar "select coalesce(md5(string_agg(id::text||':'||version||':'||open_amount::numeric(19,2), ',' order by id)),'') from reporting.open_items where organization_id = '$($rg.Company)';")|" +
    "$(Get-RgScalar "select coalesce(md5(string_agg(id::text||':'||version, ',' order by id)),'') from reporting.allocations where organization_id = '$($rg.Company)';")"
}
function Get-RgEngineDigest {
    "$(Get-RgEngine "select count(*) from engine.gl_entries where organization_id = '$($rg.Company)';")|" +
    "$(Get-RgEngine "select coalesce(md5(string_agg(id::text||':'||change_version||':'||open_amount::numeric(19,2), ',' order by id)),'') from engine.open_items where organization_id = '$($rg.Company)';")|" +
    "$(Get-RgEngine "select coalesce(md5(string_agg(id::text||':'||(case when reversed_at is null then 1 else 2 end), ',' order by id)),'') from engine.allocations where organization_id = '$($rg.Company)';")"
}
function Wait-RgInSync([int] $Seconds = 90) { Wait-Until { (Get-RgDigest) -eq (Get-RgEngineDigest) } $Seconds 'Reporting equal to the Engine (lines, open items, allocations)' }

# Engine: open amount per item at a date, by the C5 rule on the Engine's own tables (posted by then, not reversed by then,
# original minus allocations made by then and not reversed by then; allocation dates in UTC). "id:side:amount" sorted.
function Get-RgEngineOpenAt([string] $ControlKind, [string] $AsOf) {
    $accounts = Get-SqlScalar "select string_agg(quote_literal(id::text), ',') from acctcfg.ledger_accounts where organization_id = '$($rg.Company)' and control_kind = '$ControlKind';" 'nexora_acct_config'
    Get-RgEngine ("select coalesce(string_agg(id::text||':'||side||':'||amt::numeric(19,2), ',' order by id), '') from (" +
        "select i.id, i.side, i.original_amount " +
        " - coalesce((select sum(a.amount) from engine.allocations a where (a.debit_open_item_id = i.id or a.credit_open_item_id = i.id) and (a.created_at at time zone 'UTC')::date <= '$AsOf' and (a.reversed_at is null or (a.reversed_at at time zone 'UTC')::date > '$AsOf')), 0) as amt " +
        "from engine.open_items i join engine.journals j on j.id = i.journal_id " +
        "where i.organization_id = '$($rg.Company)' and i.ledger_account_id::text in ($accounts) and j.journal_date <= '$AsOf' " +
        "and not exists (select 1 from engine.journals r where r.reversal_of_journal_id = i.journal_id and r.status in ('Posted','Reversed') and r.journal_date <= '$AsOf')) x where amt <> 0;")
}

# Engine ledger balance (debit - credit) of a party on the control accounts of a kind through a date.
function Get-RgEnginePartyBalance([string] $Party, [string] $ControlKind, [string] $AsOf) {
    $accounts = Get-SqlScalar "select string_agg(quote_literal(id::text), ',') from acctcfg.ledger_accounts where organization_id = '$($rg.Company)' and control_kind = '$ControlKind';" 'nexora_acct_config'
    Get-RgEngine "select coalesce(sum(e.base_debit - e.base_credit), 0)::numeric(19,2) from engine.gl_entries e join engine.journal_lines l on l.id = e.journal_line_id where e.organization_id = '$($rg.Company)' and l.party_id = '$Party' and e.ledger_account_id::text in ($accounts) and e.posting_date <= '$AsOf';"
}

function Get-RgItemsString($Ageing) { (@($Ageing.rows | ForEach-Object { $_.items } | ForEach-Object { '{0}:{1}:{2}' -f $_.id, $(if ($_.unallocated) { 'U' } else { 'A' }), (Format-RgAmount $_.openAmount) } | Sort-Object)) -join ',' }
function Get-RgEngineItemsString([string] $Raw, [string] $NaturalSide) {
    if (-not $Raw) { return '' }
    (@($Raw -split ',' | ForEach-Object { $p = $_ -split ':'; '{0}:{1}:{2}' -f $p[0], $(if ($p[1] -eq $NaturalSide) { 'A' } else { 'U' }), $p[2] } | Sort-Object)) -join ','
}

# A stable rendering of an answer without the freshness fields (RG-11).
function Get-RgStable($Response) {
    $d = $Response.Json.data
    if ($null -eq $d) { return "status $($Response.Code)" }
    $copy = $d | ConvertTo-Json -Depth 12 | ConvertFrom-Json
    if ($copy.meta) { foreach ($f in 'generatedAt', 'dataAsOf', 'pendingPostings', 'lagSeconds', 'stale', 'engineCheckedAt') { $copy.meta.PSObject.Properties.Remove($f) } }
    $copy | ConvertTo-Json -Depth 12 -Compress
}

function Wait-RgRun([string] $Table, [string] $RunId, [string[]] $Final, [int] $Seconds = 120) {
    Wait-Until { (Get-RgScalar "select status from reporting.$Table where id = '$RunId';") -in $Final } $Seconds "run $RunId finished"
    Get-RgScalar "select status from reporting.$Table where id = '$RunId';"
}

# ---- Set-up --------------------------------------------------------------------------------------------------------
$rgTypes = @{}
foreach ($t in (Invoke-Api GET "$UserAdminUrl/api/v1/organization-unit-types").Json.data) { $rgTypes[$t.code] = $t.id }
$rgEnterprise = Get-SqlScalar "select id from useradmin.organization_units where parent_id is null;" 'nexora_useradmin'
$rgReportPermissions = @('reports.registers.view', 'reports.receivables.view', 'reports.payables.view', 'reports.statements.view', 'reports.projection.view', 'reports.projection.rebuild')
$rgClerkPermissions = @('accounts.coa.apply-template', 'accounts.coa.view', 'accounts.coa.edit', 'accounts.year.view', 'accounts.year.create', 'accounts.period.open',
    'accounts.party.view', 'accounts.party.create', 'accounts.journal.view', 'accounts.journal.create', 'accounts.journal.submit', 'accounts.journal.post', 'accounts.journal.reverse',
    'accounts.voucher.view', 'accounts.voucher.create', 'accounts.voucher.submit', 'accounts.voucher.post', 'accounts.bank.view', 'accounts.bank.configure',
    'accounts.allocation.manage', 'accounts.opening.view', 'accounts.opening.edit', 'accounts.opening.finalise', 'config.setting.view', 'config.setting.configure') + $rgReportPermissions

Write-Host "`n[RG] Registers and sub-ledger reports (Phase 3 C5)" -ForegroundColor Cyan

Invoke-TestCase 'RG-00' 'Set-up: company (B1 / B2, IFRS chart, FY2026), customers in two categories, a supplier, a Both party, bank and cash accounts, opening balances, invoices, credit notes, vouchers (receipt with instrument, payment with payee, contra), allocations (one reversed), a reversed journal; Live and equal to the Engine (lines, open items, allocations)' {
    $rg.Company = (Invoke-Api POST "$UserAdminUrl/api/v1/organizations" (@{ typeId = $rgTypes['COMPANY']; parentId = $rgEnterprise; code = "RT-RG-$rgTag"; name = "RT registers $rgTag"; baseCurrencyCode = 'USD' } | ConvertTo-Json -Compress)).Json.data.id
    $rg.B1 = (Invoke-Api POST "$UserAdminUrl/api/v1/organizations" (@{ typeId = $rgTypes['BRANCH']; parentId = $rg.Company; code = "RT-RG-$rgTag-B1"; name = 'RT registers B1' } | ConvertTo-Json -Compress)).Json.data.id
    $rg.B2 = (Invoke-Api POST "$UserAdminUrl/api/v1/organizations" (@{ typeId = $rgTypes['BRANCH']; parentId = $rg.Company; code = "RT-RG-$rgTag-B2"; name = 'RT registers B2' } | ConvertTo-Json -Compress)).Json.data.id
    $rg.Other = (Invoke-Api POST "$UserAdminUrl/api/v1/organizations" (@{ typeId = $rgTypes['COMPANY']; parentId = $rgEnterprise; code = "RT-RG2-$rgTag"; name = "RT registers other $rgTag"; baseCurrencyCode = 'USD' } | ConvertTo-Json -Compress)).Json.data.id
    $rg.Clerk = New-RgUser $rg.Company 'clerk' $rgClerkPermissions
    Assert-Equal 200 (Invoke-RgAs $rg.Clerk POST "$rgAcc/chart/apply-template" @{ templateCode = 'STANDARD-IFRS' }).Code 'chart applied'
    Assert-Equal 201 (Invoke-RgAs $rg.Clerk POST "$rgAcc/years" @{ code = 'FY2026'; startDate = '2026-01-01' }).Code 'FY2026 created'
    foreach ($a in @(@('Cash', '1111'), @('Bank', '1112'), @('Receivable', '1121'), @('Payable', '2111'), @('Capital', '3100'), @('Sales', '4100'), @('Rent', '6200'))) { $rg[$a[0]] = Get-RgAccount $a[1] }
    $party = { param($Code, $Name, $Type, $Category) $b = [ordered]@{ code = "$Code-$rgTag"; name = $Name; partyType = $Type; creditDays = 30; category = $Category }
        if ($Type -in 'Customer', 'Both') { $b.receivableAccountId = $rg.Receivable }; if ($Type -in 'Supplier', 'Both') { $b.payableAccountId = $rg.Payable }
        $r = New-RtParty $rg.Clerk $b; Assert-Equal 201 $r.Code "party $Code ($($r.Body))"; $r.Json.data.id }
    $rg.C1 = & $party 'C1' 'RT retail customer' 'Customer' 'Retail'
    $rg.C2 = & $party 'C2' 'RT wholesale customer' 'Customer' 'Wholesale'
    $rg.S1 = & $party 'S1' 'RT supplier' 'Supplier' $null
    $rg.X = & $party 'X' 'RT customer and supplier' 'Both' 'Retail'
    $bank = Invoke-RgAs $rg.Clerk POST "$rgAcc/bank-accounts" @{ kind = 'Bank'; ledgerAccountId = $rg.Bank; name = "RT bank $rgTag"; bankName = 'RT Bank'; accountNumber = '001234567890'; routingCode = 'rtbk0001234' }
    Assert-Equal 201 $bank.Code "bank account ($($bank.Body))"
    $cash = Invoke-RgAs $rg.Clerk POST "$rgAcc/bank-accounts" @{ kind = 'Cash'; ledgerAccountId = $rg.Cash; name = "RT cash $rgTag" }
    Assert-Equal 201 $cash.Code "cash account ($($cash.Body))"
    $rg.BankMaster = $bank.Json.data.id; $rg.CashMaster = $cash.Json.data.id
    # Opening balances (1 Jan 2026): bank 1 000, receivable 300 of C1 (document of December 2025), capital 1 300.
    $a = (Invoke-RgAs $rg.Clerk GET "$rgAcc/chart/accounts/$($rg.Capital)").Json.data
    $flag = [ordered]@{ groupId = $a.groupId; code = $a.code; name = $a.name; description = $a.description; isContra = $a.isContra; statementClassificationCode = $a.statementClassificationCode
        cashFlowCategory = $a.cashFlowCategory; isPostingAllowed = $a.isPostingAllowed; controlKind = $a.controlKind; sortOrder = $a.sortOrder; isOpeningDifference = $true }
    Assert-Equal 200 (Invoke-RgAs $rg.Clerk PUT "$rgAcc/chart/accounts/$($rg.Capital)" @{ account = $flag; rowVersion = $a.rowVersion }).Code 'opening-difference flag'
    $ob = @((New-RgLine $rg.Bank 1000 0), (New-RgLine $rg.Receivable 300 0 $null $rg.C1 "OB-$rgTag"), (New-RgLine $rg.Capital 0 1300))
    $ob[1].documentDate = '2025-12-15'
    $s = Invoke-RgAs $rg.Clerk PUT "$rgAcc/opening-balances" @{ narration = "RT opening $rgTag"; lines = $ob }
    Assert-Equal 200 $s.Code "opening saved ($($s.Body))"
    $rg.Opening = $s.Json.data.journal.id
    Assert-Equal 200 (Invoke-RgAs $rg.Clerk POST "$rgAcc/opening-balances/finalise" @{ rowVersion = (Invoke-RgAs $rg.Clerk GET "$rgAcc/opening-balances").Json.data.journal.rowVersion }).Code 'opening finalised'
    Wait-Until { (Invoke-RgAs $rg.Clerk GET "$rgAcc/journals/$($rg.Opening)").Json.data.status -eq 'Approved' } 30 'opening approved'
    Assert-Equal 200 (Invoke-RgAs $rg.Clerk POST "$rgAcc/journals/$($rg.Opening)/post").Code 'opening posted'
    # Invoices, credit notes, a supplier bill, the Both party.
    $rg.Inv1 = Get-RgItem (Invoke-RgJournal @((New-RgLine $rg.Receivable 1000 0 $rg.B1 $rg.C1 "INV1-$rgTag"), (New-RgLine $rg.Sales 0 1000 $rg.B1)) '2026-01-05' $rg.B1 'RT invoice 1')
    $rg.Inv2 = Get-RgItem (Invoke-RgJournal @((New-RgLine $rg.Receivable 500 0 $rg.B2 $rg.C2 "INV2-$rgTag"), (New-RgLine $rg.Sales 0 500 $rg.B2)) '2026-01-10' $rg.B2 'RT invoice 2')
    $rg.Cn1 = Get-RgItem (Invoke-RgJournal @((New-RgLine $rg.Sales 100 0 $rg.B1), (New-RgLine $rg.Receivable 0 100 $rg.B1 $rg.C1 "CN1-$rgTag")) '2026-01-12' $rg.B1 'RT credit note 1')
    $rg.Cn2 = Get-RgItem (Invoke-RgJournal @((New-RgLine $rg.Sales 50 0 $rg.B2), (New-RgLine $rg.Receivable 0 50 $rg.B2 $rg.C2 "CN2-$rgTag")) '2026-01-13' $rg.B2 'RT credit note 2')
    $rg.Bill1 = Get-RgItem (Invoke-RgJournal @((New-RgLine $rg.Rent 400 0 $rg.B1), (New-RgLine $rg.Payable 0 400 $rg.B1 $rg.S1 "BILL1-$rgTag")) '2026-01-08' $rg.B1 'RT supplier bill')
    Invoke-RgJournal @((New-RgLine $rg.Receivable 200 0 $rg.B1 $rg.X "XINV-$rgTag"), (New-RgLine $rg.Sales 0 200 $rg.B1)) '2026-01-09' $rg.B1 'RT Both invoice' | Out-Null
    Invoke-RgJournal @((New-RgLine $rg.Rent 80 0 $rg.B1), (New-RgLine $rg.Payable 0 80 $rg.B1 $rg.X "XBILL-$rgTag")) '2026-01-09' $rg.B1 'RT Both bill' | Out-Null
    # Vouchers: receipt (bank, cheque) from C1, payment (cash, payee) to S1, contra cash -> bank.
    $rg.Receipt = Invoke-RgVoucher 'Receipt' $rg.BankMaster @((New-RgLine $rg.Receivable 0 600 $rg.B1 $rg.C1 "REC1-$rgTag")) '2026-01-20' @{ partyId = $rg.C1; instrumentNo = "CHQ-$rgTag"; organizationUnitId = $rg.B1 }
    $rg.Payment = Invoke-RgVoucher 'Payment' $rg.CashMaster @((New-RgLine $rg.Payable 150 0 $rg.B1 $rg.S1 "PAY1-$rgTag")) '2026-01-22' @{ partyId = $rg.S1; payee = 'RT landlord'; organizationUnitId = $rg.B1 }
    $rg.Contra = Invoke-RgVoucher 'Contra' $rg.CashMaster @() '2026-01-25' @{ counterBankAccountId = $rg.BankMaster; amount = 50; organizationUnitId = $rg.B1 }
    $rg.Advance = Get-RgItem $rg.Receipt
    $rg.PayAdvance = Get-RgItem $rg.Payment
    # A journal reversed (no open items).
    $wrong = Invoke-RgJournal @((New-RgLine $rg.Rent 70 0 $rg.B2), (New-RgLine $rg.Bank 0 70 $rg.B2)) '2026-01-15' $rg.B2 'RT wrong rent'
    $j = (Invoke-RgAs $rg.Clerk GET "$rgAcc/journals/$wrong").Json.data
    $rev = Invoke-RgAs $rg.Clerk POST "$rgAcc/journals/$wrong/reverse" @{ rowVersion = $j.rowVersion }
    Assert-Equal 200 $rev.Code "reverse ($($rev.Body))"
    $rg.Reversed = $wrong
    # Allocations today: C1 invoice against the credit note and the receipt advance; S1 bill against the payment; C2 allocated then reversed.
    New-RgAllocation $rg.C1 $rg.Inv1 $rg.Cn1 100 | Out-Null
    New-RgAllocation $rg.C1 $rg.Inv1 $rg.Advance 600 | Out-Null
    New-RgAllocation $rg.S1 $rg.PayAdvance $rg.Bill1 150 | Out-Null
    $rg.ReversedAllocation = New-RgAllocation $rg.C2 $rg.Inv2 $rg.Cn2 50
    Assert-Equal 200 (Invoke-RgAs $rg.Clerk POST "$rgAcc/allocations/$($rg.ReversedAllocation)/reverse" @{ reason = 'RT reversed allocation' }).Code 'allocation reversed'
    # Users and the reporting company.
    $rg.Viewer = New-RgUser $rg.Company 'viewer' @('reports.registers.view')
    $rg.Ar = New-RgUser $rg.Company 'ar' @('reports.receivables.view')
    $rg.Branch = New-RgUser $rg.Company 'branch' $rgReportPermissions
    $scope = Invoke-Api PUT "$UserAdminUrl/api/v1/users/$($rg.Branch.Id)/data-scopes?organizationId=$($rg.Company)" (@{ scopes = @(@{ scopeType = 'Unit'; unitId = $rg.B1; includeDescendants = $true }) } | ConvertTo-Json -Compress -Depth 5)
    Assert-Equal 200 $scope.Code "data scope B1 ($($scope.Body))"
    $rg.NoPerm = New-RgUser $rg.Company 'noperm' @('reports.projection.view')
    $rg.Stranger = New-RgUser $rg.Other 'stranger' $rgReportPermissions
    Invoke-RgAs $rg.Clerk GET "$rgApi/journal-register?from=2026-01-01&to=2026-01-31" | Out-Null   # first report request loads the company (D9)
    Wait-Until { (Get-RgScalar "select status from reporting.reporting_companies where organization_id = '$($rg.Company)';") -eq 'Live' } 120 'company Live'
    Wait-RgInSync
    Assert-True ([bool](Get-RgScalar "select registers_ready_at from reporting.reporting_companies where organization_id = '$($rg.Company)';")) 'registers ready after the initial load'
}

Invoke-TestCase 'RG-01' 'Catalogue: reports.registers.view / receivables.view / payables.view and the settings reports.ageing.basis / reports.ageing.buckets are registered' {
    Assert-Equal '3' (Get-SqlScalar "select count(*) from useradmin.permissions where owner_service = 'nexora-reporting' and active and key in ('reports.registers.view','reports.receivables.view','reports.payables.view');" 'nexora_useradmin') 'three permissions'
    Assert-Equal 'DueDate|"30,60,90,120"' "$((Get-SqlScalar "select default_value from config.setting_definitions where key = 'reports.ageing.basis';" 'nexora_config').Trim('"'))|$(Get-SqlScalar "select default_value from config.setting_definitions where key = 'reports.ageing.buckets';" 'nexora_config')" 'settings and defaults'
}

Invoke-TestCase 'RG-02' 'Journal register equals the Engine posted journals of January 2026 (numbers, types, dates, narration, totals; Reversed status with the reversing number); type and number filters; paging; 400 for a missing range or an unknown type' {
    $engine = Get-RgEngine "select string_agg(number||'|'||journal_type||'|'||journal_date||'|'||base_total_debit::numeric(19,2)||'|'||narration||'|'||status, ',' order by journal_date, number) from engine.journals where organization_id = '$($rg.Company)' and status in ('Posted','Reversed') and journal_date between '2026-01-01' and '2026-01-31';"
    $all = @(); foreach ($page in 1..5) { $all += @((Invoke-RgAs $rg.Clerk GET "$rgApi/journal-register?from=2026-01-01&to=2026-01-31&pageNumber=$page&pageSize=5").Json.data.journals.items) }
    $mine = (@($all | ForEach-Object { '{0}|{1}|{2}|{3}|{4}|{5}' -f $_.number, $_.type, $_.date, (Format-RgAmount $_.debit), $_.narration, $_.status })) -join ','
    Assert-Equal $engine $mine 'every journal, in date / number order, with the Engine status'
    $r = (Invoke-RgAs $rg.Clerk GET "$rgApi/journal-register?from=2026-01-01&to=2026-01-31&pageSize=100").Json.data
    $reversed = @($r.journals.items | Where-Object journalId -eq $rg.Reversed)[0]
    $reversalNumber = Get-RgEngine "select number from engine.journals where reversal_of_journal_id = '$($rg.Reversed)';"
    Assert-Equal "Reversed|$reversalNumber" "$($reversed.status)|$($reversed.reversedByNumber)" 'reversed journal names its reversal'
    Assert-Equal "$(Format-RgAmount $r.totalDebit)|$(Format-RgAmount $r.totalCredit)" "$(Format-RgAmount (Get-RgEngine "select sum(base_total_debit) from engine.journals where organization_id = '$($rg.Company)' and status in ('Posted','Reversed') and journal_date between '2026-01-01' and '2026-01-31';"))|$(Format-RgAmount (Get-RgEngine "select sum(base_total_credit) from engine.journals where organization_id = '$($rg.Company)' and status in ('Posted','Reversed') and journal_date between '2026-01-01' and '2026-01-31';"))" 'register totals'
    $general = (Invoke-RgAs $rg.Clerk GET "$rgApi/journal-register?from=2026-01-01&to=2026-01-31&types=Receipt&types=Opening&pageSize=100").Json.data.journals
    Assert-Equal 'Opening,Receipt' ((@($general.items | ForEach-Object type | Sort-Object -Unique)) -join ',') 'type filter'
    Assert-RgError (Invoke-RgAs $rg.Clerk GET "$rgApi/journal-register?from=2026-01-01") 400 'report.mode_invalid' 'missing end date'
    Assert-RgError (Invoke-RgAs $rg.Clerk GET "$rgApi/journal-register?from=2026-01-01&to=2026-01-31&types=Nope") 400 'report.types_invalid' 'unknown type'
}

Invoke-TestCase 'RG-03' 'Voucher register equals the Engine vouchers: mode, bank / cash ledger account, contra counter account, instrument, payee, party, amount; totals per account and type; filters by mode and party' {
    $engine = Get-RgEngine ("select string_agg(j.number||'|'||j.journal_type||'|'||coalesce(j.voucher_mode,'')||'|'||coalesce(ba.ledger_account_id::text,'')||'|'||coalesce(cb.ledger_account_id::text,'')||'|'||coalesce(j.instrument_no,'')||'|'||coalesce(j.payee,'')||'|'||coalesce(j.party_id::text,'')||'|'||j.base_total_debit::numeric(19,2), ',' order by j.journal_date, j.number) " +
        "from engine.journals j left join engine.bank_accounts ba on ba.id = j.bank_account_id left join engine.bank_accounts cb on cb.id = j.counter_bank_account_id " +
        "where j.organization_id = '$($rg.Company)' and j.status in ('Posted','Reversed') and j.journal_type in ('Receipt','Payment','Contra') and j.journal_date between '2026-01-01' and '2026-01-31';")
    $r = (Invoke-RgAs $rg.Clerk GET "$rgApi/voucher-register?from=2026-01-01&to=2026-01-31&pageSize=100").Json.data
    $mine = (@($r.vouchers.items | ForEach-Object { '{0}|{1}|{2}|{3}|{4}|{5}|{6}|{7}|{8}' -f $_.number, $_.type, $_.mode, $_.bankAccountId, $_.counterBankAccountId, $_.instrumentNo, $_.payee, $_.partyId, (Format-RgAmount $_.amount) })) -join ','
    Assert-Equal $engine $mine 'every voucher with its details'
    $receipt = @($r.vouchers.items | Where-Object journalId -eq $rg.Receipt)[0]
    Assert-True ($receipt.bankAccountName -like '1112*' -and $receipt.partyName -eq 'RT retail customer') "names ($($receipt | ConvertTo-Json -Compress))"
    Assert-Equal '600.00|150.00' "$(Format-RgAmount $r.totalReceipts)|$(Format-RgAmount $r.totalPayments)" 'receipt and payment totals'
    Assert-Equal 3 @($r.totals).Count "totals per account and type ($($r.totals | ConvertTo-Json -Compress))"
    Assert-Equal 'Payment' ((@((Invoke-RgAs $rg.Clerk GET "$rgApi/voucher-register?from=2026-01-01&to=2026-01-31&mode=Cash&partyId=$($rg.S1)").Json.data.vouchers.items | ForEach-Object type)) -join ',') 'mode and party filter'
}

Invoke-TestCase 'RG-04' 'Ageing today: AR and AP items equal the Engine (aged vs unallocated side), buckets as computed from the due dates, party balance = Engine party ledger balance, reconciliation 0 per control account, openItemsConsistent; category and branch groupings add up to the same total; DocumentDate basis re-buckets' {
    foreach ($case in @(@('receivables', 'Receivable', 'Dr', 1), @('payables', 'Payable', 'Cr', -1))) {
        $a = (Invoke-RgAs $rg.Clerk GET "$rgApi/$($case[0])/ageing?includeItems=true").Json.data
        Assert-Equal (Get-RgEngineItemsString (Get-RgEngineOpenAt $case[1] $rgToday) $case[2]) (Get-RgItemsString $a) "$($case[0]): open items, amounts and sides equal the Engine"
        foreach ($row in $a.rows) { Assert-Equal (Format-RgAmount ([decimal](Get-RgEnginePartyBalance $row.key $case[1] $rgToday) * $case[3])) (Format-RgAmount $row.balance) "$($case[0]) balance of $($row.label) = Engine ledger" }
        Assert-True ($a.openItemsConsistent -and @($a.reconciliation | Where-Object flagged).Count -eq 0 -and @($a.reconciliation).Count -ge 1) "$($case[0]): consistent and reconciled ($($a.reconciliation | ConvertTo-Json -Compress))"
        foreach ($item in @($a.rows | ForEach-Object { $_.items } | Where-Object { -not $_.unallocated })) {
            $days = ([datetime]::ParseExact($rgToday, 'yyyy-MM-dd', $rgInv) - [datetime]::ParseExact($item.dueDate, 'yyyy-MM-dd', $rgInv)).Days
            $expected = if ($days -le 0) { 'Not due' } elseif ($days -le 30) { '1-30' } elseif ($days -le 60) { '31-60' } elseif ($days -le 90) { '61-90' } elseif ($days -le 120) { '91-120' } else { '> 120' }
            Assert-Equal "$days|$expected" "$($item.days)|$($item.bucket)" "bucket of $($item.journalNumber)"
        }
        foreach ($g in 'category', 'branch') {
            $grouped = (Invoke-RgAs $rg.Clerk GET "$rgApi/$($case[0])/ageing?groupBy=$g").Json.data
            Assert-Equal (Format-RgAmount $a.totals.balance) (Format-RgAmount $grouped.totals.balance) "$($case[0]) grouped by $g"
        }
    }
    $doc = (Invoke-RgAs $rg.Clerk GET "$rgApi/receivables/ageing?basis=DocumentDate&includeItems=true&partyIds=$($rg.C2)").Json.data
    $inv2 = @($doc.rows.items | Where-Object id -eq $rg.Inv2)[0]
    Assert-Equal "DocumentDate|$(([datetime]::ParseExact($rgToday, 'yyyy-MM-dd', $rgInv) - [datetime]'2026-01-10').Days)" "$($doc.basis)|$($inv2.days)" 'document-date basis'
    Assert-Equal 0 @($doc.reconciliation).Count 'no reconciliation row when filtered to parties'
}

Invoke-TestCase 'RG-05' 'Ageing at a past date (31 Jan 2026, before every allocation): items and amounts equal the Engine rule, party balances equal the Engine ledger at that date, reconciliation 0; the reversed allocation counts neither before nor after; openItemsConsistent not reported for a past date' {
    foreach ($case in @(@('receivables', 'Receivable', 'Dr', 1), @('payables', 'Payable', 'Cr', -1))) {
        $a = (Invoke-RgAs $rg.Clerk GET "$rgApi/$($case[0])/ageing?asOf=2026-01-31&includeItems=true").Json.data
        Assert-Equal (Get-RgEngineItemsString (Get-RgEngineOpenAt $case[1] '2026-01-31') $case[2]) (Get-RgItemsString $a) "$($case[0]) at 31 Jan: equal to the Engine"
        foreach ($row in $a.rows) { Assert-Equal (Format-RgAmount ([decimal](Get-RgEnginePartyBalance $row.key $case[1] '2026-01-31') * $case[3])) (Format-RgAmount $row.balance) "$($case[0]) balance of $($row.label) at 31 Jan" }
        Assert-True (@($a.reconciliation | Where-Object flagged).Count -eq 0 -and $null -eq $a.openItemsConsistent) "$($case[0]): reconciled; consistency not claimed for a past date"
    }
    $past = (Invoke-RgAs $rg.Clerk GET "$rgApi/receivables/ageing?asOf=2026-01-31&includeItems=true&partyIds=$($rg.C1)").Json.data
    Assert-Equal '1000.00' (Format-RgAmount (@($past.rows.items | Where-Object id -eq $rg.Inv1)[0].openAmount)) 'invoice 1 fully open before the allocations'
    $now = (Invoke-RgAs $rg.Clerk GET "$rgApi/receivables/ageing?includeItems=true&partyIds=$($rg.C1)").Json.data
    Assert-Equal '300.00' (Format-RgAmount (@($now.rows.items | Where-Object id -eq $rg.Inv1)[0].openAmount)) 'invoice 1 after the allocations of 100 and 600'
    $c2 = (Invoke-RgAs $rg.Clerk GET "$rgApi/receivables/ageing?includeItems=true&partyIds=$($rg.C2)").Json.data
    Assert-Equal '500.00' (Format-RgAmount (@($c2.rows.items | Where-Object id -eq $rg.Inv2)[0].openAmount)) 'reversed allocation not deducted'
}

Invoke-TestCase 'RG-06' 'Settings: buckets 15,45 and basis DocumentDate for the company change labels and basis; a bucket value that is not ascending falls back to the default and is reported (settingsFallback)' {
    $api = "$ConfigUrl/api/v1/settings"
    try {
        Assert-Equal 200 (Invoke-RgAs $rg.Clerk PUT "$api/reports.ageing.buckets" @{ scope = 'Organization'; value = '15,45' }).Code 'buckets 15,45'
        Assert-Equal 200 (Invoke-RgAs $rg.Clerk PUT "$api/reports.ageing.basis" @{ scope = 'Organization'; value = 'DocumentDate' }).Code 'basis DocumentDate'
        Wait-Until { $script:RgSet = (Invoke-RgAs $rg.Clerk GET "$rgApi/receivables/ageing").Json.data; ($script:RgSet.bucketLabels -join ',') -eq 'Not due,1-15,16-45,> 45' -and $script:RgSet.basis -eq 'DocumentDate' } 90 'company settings in effect'
        Assert-True (-not $script:RgSet.settingsFallback) 'no fallback'
        Invoke-RgAs $rg.Clerk DELETE "$api/reports.ageing.buckets?scope=Organization" | Out-Null   # an existing value is replaced by delete + set
        Assert-Equal 200 (Invoke-RgAs $rg.Clerk PUT "$api/reports.ageing.buckets" @{ scope = 'Organization'; value = '45,15' }).Code 'buckets 45,15 (format valid, not ascending)'
        Wait-Until { $script:RgSet = (Invoke-RgAs $rg.Clerk GET "$rgApi/receivables/ageing").Json.data; $script:RgSet.settingsFallback } 90 'fallback reported'
        Assert-Equal 'Not due,1-30,31-60,61-90,91-120,> 120' ($script:RgSet.bucketLabels -join ',') 'default buckets used'
    }
    finally {
        foreach ($k in 'reports.ageing.buckets', 'reports.ageing.basis') { Invoke-RgAs $rg.Clerk DELETE "$api/$($k)?scope=Organization" | Out-Null }
    }
    Wait-Until { -not (Invoke-RgAs $rg.Clerk GET "$rgApi/receivables/ageing").Json.data.settingsFallback } 90 'defaults again'
}

Invoke-TestCase 'RG-07' 'Party statements: C1 (receivable) opening + movements = closing = Engine ledger, open items equal the ageing and the closing (no difference), allocations of the range listed; S1 (payable, credit-positive); the Both party on each ledger; unknown party 404' {
    $s = (Invoke-RgAs $rg.Clerk GET "$rgApi/receivables/party-statement?partyId=$($rg.C1)&from=2026-01-02&to=$rgToday").Json.data
    Assert-Equal (Format-RgAmount (Get-RgEnginePartyBalance $rg.C1 'Receivable' '2026-01-01')) (Format-RgAmount $s.openingBalance) 'opening = Engine balance before the range (opening journal)'
    Assert-Equal (Format-RgAmount ([decimal]$s.openingBalance + [decimal]$s.totalDebit - [decimal]$s.totalCredit)) (Format-RgAmount $s.closingBalance) 'opening + movements = closing'
    Assert-Equal (Format-RgAmount (Get-RgEnginePartyBalance $rg.C1 'Receivable' $rgToday)) (Format-RgAmount $s.closingBalance) 'closing = Engine balance'
    Assert-Equal "$(Format-RgAmount $s.closingBalance)|False" "$(Format-RgAmount $s.openItemsTotal)|$($s.flagged)" 'open items = closing'
    Assert-Equal 2 @($s.allocations).Count "allocations of C1 in the range ($($s.allocations | ConvertTo-Json -Compress))"
    Assert-Equal (Format-RgAmount $s.closingBalance) (Format-RgAmount @($s.transactions)[-1].balance) 'last running balance = closing'
    $p = (Invoke-RgAs $rg.Clerk GET "$rgApi/payables/party-statement?partyId=$($rg.S1)&from=2026-01-01&to=$rgToday").Json.data
    Assert-Equal "$(Format-RgAmount (-[decimal](Get-RgEnginePartyBalance $rg.S1 'Payable' $rgToday)))|False" "$(Format-RgAmount $p.closingBalance)|$($p.flagged)" 'supplier statement: credit-positive closing = Engine, open items agree'
    $xr = (Invoke-RgAs $rg.Clerk GET "$rgApi/receivables/party-statement?partyId=$($rg.X)&from=2026-01-01&to=$rgToday").Json.data
    $xp = (Invoke-RgAs $rg.Clerk GET "$rgApi/payables/party-statement?partyId=$($rg.X)&from=2026-01-01&to=$rgToday").Json.data
    Assert-Equal '200.00|80.00' "$(Format-RgAmount $xr.closingBalance)|$(Format-RgAmount $xp.closingBalance)" 'Both party: one ledger per route'
    Assert-Equal 404 (Invoke-RgAs $rg.Clerk GET "$rgApi/receivables/party-statement?partyId=$([guid]::NewGuid())&from=2026-01-01&to=$rgToday").Code 'unknown party'
}

Invoke-TestCase 'RG-08' 'Transaction summary equals the Engine GL sums: by account, by journal type, by period, and by account then journal type' {
    $engineBy = { param($Column) Get-RgEngine "select string_agg(k||':'||n||':'||d::numeric(19,2)||':'||c::numeric(19,2), ',' order by k) from (select $Column as k, count(*) n, sum(base_debit) d, sum(base_credit) c from engine.gl_entries where organization_id = '$($rg.Company)' and posting_date between '2026-01-01' and '2026-01-31' group by 1) x;" }
    foreach ($dim in @(@('account', 'ledger_account_id::text'), @('journalType', 'journal_type'), @('period', 'period_id::text'))) {
        $mine = (Invoke-RgAs $rg.Clerk GET "$rgApi/transaction-summary?from=2026-01-01&to=2026-01-31&groupBy=$($dim[0])").Json.data
        Assert-Equal (& $engineBy $dim[1]) ((@($mine.rows | Sort-Object key | ForEach-Object { '{0}:{1}:{2}:{3}' -f $_.key, $_.lines, (Format-RgAmount $_.debit), (Format-RgAmount $_.credit) })) -join ',') "grouped by $($dim[0]) ($(($mine | ConvertTo-Json -Compress -Depth 5).Substring(0, [Math]::Min(600, ($mine | ConvertTo-Json -Compress -Depth 5).Length))))"
    }
    $two = (Invoke-RgAs $rg.Clerk GET "$rgApi/transaction-summary?from=2026-01-01&to=2026-01-31&groupBy=account&thenBy=journalType").Json.data
    Assert-Equal (& $engineBy "ledger_account_id::text||'/'||journal_type") ((@($two.rows | ForEach-Object { [pscustomobject]@{ k = "$($_.key)/$($_.thenKey)"; v = $_ } } | Sort-Object k | ForEach-Object { '{0}:{1}:{2}:{3}' -f $_.k, $_.v.lines, (Format-RgAmount $_.v.debit), (Format-RgAmount $_.v.credit) })) -join ',') 'account then journal type'
    Assert-RgError (Invoke-RgAs $rg.Clerk GET "$rgApi/transaction-summary?from=2026-01-01&to=2026-01-31&groupBy=account&thenBy=account") 400 'report.group_invalid' 'same dimension twice'
}

Invoke-TestCase 'RG-09' 'Isolation and permission families: branch user (B1) sees journals with header unit B1 only and B1 open items; foreign unitIds 403; registers-only user cannot run the ageing (403); receivables-only user runs AR but not AP or registers (403); no permission 403; another company never sees the party' {
    $b = @((Invoke-RgAs $rg.Branch GET "$rgApi/journal-register?from=2026-01-01&to=2026-01-31&pageSize=100").Json.data.journals.items)
    Assert-Equal (Get-RgEngine "select count(*) from engine.journals where organization_id = '$($rg.Company)' and organization_unit_id = '$($rg.B1)' and status in ('Posted','Reversed') and journal_date between '2026-01-01' and '2026-01-31';") "$($b.Count)" 'journals of header unit B1'
    Assert-Equal 0 @($b | Where-Object headerUnitId -ne $rg.B1).Count 'no other header unit'
    $items = @((Invoke-RgAs $rg.Branch GET "$rgApi/receivables/ageing?includeItems=true").Json.data.rows | ForEach-Object { $_.items } | ForEach-Object id)
    Assert-True ($items -contains $rg.Inv1 -and -not ($items -contains $rg.Inv2)) 'B1 open items only'
    foreach ($url in "$rgApi/journal-register?from=2026-01-01&to=2026-01-31&unitIds=$($rg.B2)", "$rgApi/receivables/ageing?unitIds=$($rg.B2)", "$rgApi/receivables/party-statement?partyId=$($rg.C2)&from=2026-01-01&to=2026-01-31&unitIds=$($rg.B2)") {
        Assert-RgError (Invoke-RgAs $rg.Branch GET $url) 403 'data_scope.denied' "foreign unit: $url"
    }
    Assert-Equal 403 (Invoke-RgAs $rg.Viewer GET "$rgApi/receivables/ageing").Code 'registers-only user: no ageing'
    Assert-Equal '200|403|403' "$((Invoke-RgAs $rg.Ar GET "$rgApi/receivables/ageing").Code)|$((Invoke-RgAs $rg.Ar GET "$rgApi/payables/ageing").Code)|$((Invoke-RgAs $rg.Ar GET "$rgApi/voucher-register?from=2026-01-01&to=2026-01-31").Code)" 'receivables-only user'
    foreach ($url in "$rgApi/journal-register?from=2026-01-01&to=2026-01-31", "$rgApi/transaction-summary?from=2026-01-01&to=2026-01-31&groupBy=account", "$rgApi/payables/ageing") { Assert-Equal 403 (Invoke-RgAs $rg.NoPerm GET $url).Code "no permission: $url" }
    # The first request registers the company and starts its load (503 meanwhile); it is repeated, because a request that
    # does not reach the handler (e.g. a transient 503 of the permission check) registers nothing.
    Wait-Until { (Invoke-RgAs $rg.Stranger GET "$rgApi/journal-register?from=2026-01-01&to=2026-01-31").Code -eq 200 } 180 'other company Live and answering'
    Assert-Equal 404 (Invoke-RgAs $rg.Stranger GET "$rgApi/receivables/party-statement?partyId=$($rg.C1)&from=2026-01-01&to=2026-01-31").Code "another company cannot read company A's party"
}

Invoke-TestCase 'RG-10' 'Events: every allocation stored once with the Engine version (1 active, 2 reversed), amount and UTC dates; each journal''s header rows carry the Engine narration and voucher details; a replayed AllocationChangedV1 with an older version changes nothing' {
    $engine = Get-RgEngine "select string_agg(id::text||':'||amount::numeric(19,2)||':'||(case when reversed_at is null then 1 else 2 end)||':'||(created_at at time zone 'UTC')::date||':'||coalesce(((reversed_at at time zone 'UTC')::date)::text,''), ',' order by id) from engine.allocations where organization_id = '$($rg.Company)';"
    $mine = Get-RgScalar "select string_agg(id::text||':'||amount::numeric(19,2)||':'||version||':'||allocated_on||':'||coalesce(reversed_on::text,''), ',' order by id) from reporting.allocations where organization_id = '$($rg.Company)';"
    Assert-Equal $engine $mine 'allocations equal the Engine'
    Assert-Equal (Get-RgEngine "select narration||'|'||voucher_mode||'|'||instrument_no from engine.journals where id = '$($rg.Receipt)';") (Get-RgScalar "select distinct narration||'|'||voucher_mode||'|'||instrument_no from reporting.ledger_lines where journal_id = '$($rg.Receipt)';") 'receipt header details on every row'
    # Older state of the reversed allocation (version 1) applied again through the writer rule: ignored.
    $before = Get-RgScalar "select version||':'||coalesce(reversed_on::text,'') from reporting.allocations where id = '$($rg.ReversedAllocation)';"
    Invoke-Sql "insert into reporting.allocations as a (id, organization_id, party_id, debit_open_item_id, credit_open_item_id, amount, source, journal_id, allocated_on, reversed_on, version) select id, organization_id, party_id, debit_open_item_id, credit_open_item_id, amount, source, journal_id, allocated_on, null, 1 from reporting.allocations where id = '$($rg.ReversedAllocation)' on conflict (id) do update set reversed_on = excluded.reversed_on, version = excluded.version where a.version < excluded.version;" -Database $rgDb | Out-Null
    Assert-Equal $before (Get-RgScalar "select version||':'||coalesce(reversed_on::text,'') from reporting.allocations where id = '$($rg.ReversedAllocation)';") 'older version ignored (the consumer statement)'
}

Invoke-TestCase 'RG-11' 'Rebuild: every C5 endpoint answers the same before and after a rebuild (freshness fields excluded) and every column of ledger_lines / allocations is the same; a tampered allocation makes the reconciliation Drift (kind Allocation) and a rebuild repairs it' {
    $urls = @("$rgApi/journal-register?from=2026-01-01&to=2026-01-31&pageSize=100", "$rgApi/voucher-register?from=2026-01-01&to=2026-01-31&pageSize=100",
        "$rgApi/transaction-summary?from=2026-01-01&to=2026-01-31&groupBy=account&thenBy=journalType", "$rgApi/receivables/ageing?asOf=2026-01-31&includeItems=true",
        "$rgApi/receivables/ageing?includeItems=true", "$rgApi/payables/ageing?includeItems=true", "$rgApi/receivables/party-statement?partyId=$($rg.C1)&from=2026-01-01&to=$rgToday")
    $before = @($urls | ForEach-Object { Get-RgStable (Invoke-RgAs $rg.Clerk GET $_) })
    $lines = "select md5(string_agg(row(l.*)::text, ',' order by gl_entry_id)) from reporting.ledger_lines l where organization_id = '$($rg.Company)';"
    $allocations = "select md5(string_agg(row(a.*)::text, ',' order by id)) from reporting.allocations a where organization_id = '$($rg.Company)';"
    $rowsBefore = "$(Get-RgScalar $lines)|$(Get-RgScalar $allocations)"
    $r = Invoke-RgAs $rg.Clerk POST "$rgApi/projections/rebuild" @{ reason = 'RT C5 rebuild equivalence' }
    Assert-Equal 202 $r.Code "rebuild requested ($($r.Body))"
    Assert-Equal 'Completed' (Wait-RgRun 'rebuild_runs' $r.Json.data.runId @('Completed', 'Failed')) 'rebuild completed'
    for ($i = 0; $i -lt $urls.Count; $i++) { Assert-Equal $before[$i] (Get-RgStable (Invoke-RgAs $rg.Clerk GET $urls[$i])) "same answer after the rebuild: $($urls[$i])" }
    Assert-Equal $rowsBefore "$(Get-RgScalar $lines)|$(Get-RgScalar $allocations)" 'every column of the live rows equals the rebuilt rows'
    Invoke-Sql "update reporting.allocations set amount = amount + 1 where id = (select id from reporting.allocations where organization_id = '$($rg.Company)' and reversed_on is null order by id limit 1);" -Database $rgDb | Out-Null
    $d = Invoke-RgAs $rg.Clerk POST "$rgApi/projections/reconcile"
    Assert-Equal 'Drift' (Wait-RgRun 'reconciliation_runs' $d.Json.data.runId @('Matched', 'Drift', 'Failed')) 'drift'
    Assert-Equal 'Allocation' (Get-RgScalar "select string_agg(distinct kind, ',') from reporting.reconciliation_differences where run_id = '$($d.Json.data.runId)';") 'an Allocation difference'
    $fix = Invoke-RgAs $rg.Clerk POST "$rgApi/projections/rebuild" @{ reason = 'RT repair the tampered allocation' }
    Assert-Equal 'Completed' (Wait-RgRun 'rebuild_runs' $fix.Json.data.runId @('Completed', 'Failed')) 'repair rebuild completed'
    $m = Invoke-RgAs $rg.Clerk POST "$rgApi/projections/reconcile"
    Assert-Equal 'Matched' (Wait-RgRun 'reconciliation_runs' $m.Json.data.runId @('Matched', 'Drift', 'Failed')) 'matched again'
}

Invoke-TestCase 'RG-12' 'Upgrade (Z3): a company without the registers data (as loaded before C5) answers 503 dependency_unavailable with Retry-After for the C5 reports while the C3 reports keep answering; the run worker''s Upgrade run makes it ready' {
    # The worker upgrades the earliest-loaded company first; older test companies may still wait for theirs, so this one is
    # made the earliest (test-only) to be picked at the next pass.
    Invoke-Sql "update reporting.reporting_companies set registers_ready_at = null, loaded_at = timestamptz '2000-01-01' where organization_id = '$($rg.Company)';" -Database $rgDb | Out-Null
    $r = Invoke-RgAs $rg.Clerk GET "$rgApi/journal-register?from=2026-01-01&to=2026-01-31"
    if ($r.Code -eq 503) { Assert-RgError $r 503 'dependency_unavailable' 'registers before the upgrade' }
    Assert-Equal 200 (Invoke-RgAs $rg.Clerk GET "$rgApi/trial-balance?asOf=2026-01-31").Code 'statements keep answering'
    Wait-Until { [bool](Get-RgScalar "select registers_ready_at from reporting.reporting_companies where organization_id = '$($rg.Company)';") } 300 'upgrade run made the company ready'
    Assert-Equal 'Upgrade|Completed' (Get-RgScalar "select kind||'|'||status from reporting.rebuild_runs where organization_id = '$($rg.Company)' order by requested_at desc limit 1;") 'an Upgrade run'
    Assert-Equal 200 (Invoke-RgAs $rg.Clerk GET "$rgApi/journal-register?from=2026-01-01&to=2026-01-31").Code 'registers answer after the upgrade'
}

Invoke-TestCase 'RG-13' 'Ledger-first: a party missing from the reference data keeps its open items and balance (placeholder label, referenceDataPending); the party re-read restores the name' {
    $before = (Invoke-RgAs $rg.Clerk GET "$rgApi/receivables/ageing").Json.data.totals.balance
    Invoke-Sql "delete from reporting.parties where id = '$($rg.C2)';" -Database $rgDb | Out-Null
    try {
        $a = (Invoke-RgAs $rg.Clerk GET "$rgApi/receivables/ageing").Json.data
        $row = @($a.rows | Where-Object key -eq $rg.C2)[0]
        Assert-Equal "Party not yet synchronised|$(Format-RgAmount $before)|True" "$($row.label)|$(Format-RgAmount $a.totals.balance)|$($a.meta.referenceDataPending)" 'row kept with a placeholder; total unchanged'
    }
    finally { Invoke-Sql "update reporting.reporting_companies set party_sync_requested_at = now() where organization_id = '$($rg.Company)';" -Database $rgDb | Out-Null }
    Wait-Until { (Get-RgScalar "select count(*) from reporting.parties where id = '$($rg.C2)';") -eq '1' } 60 'party re-read restored the party'
}

# ---- C6b: register and sub-ledger screens (Phase3_C6_Task_Plan.md §2.5, §6 RG-20) ---------------------------------------
Invoke-TestCase 'RG-20' 'C6b screens: export-log for the register / receivable / payable families (csv needs .export, pdf / print need .print, audited under the report key; one family''s keys never cover another); the report form carries the control kind of every account and the party categories and needs the family''s view permission; party search of the receivable / payable screens returns customers / suppliers and Both parties; the Reports menu holds the seven C6b items' {
    $exporter = New-RgUser $rg.Company 'exporter' @('reports.registers.view', 'reports.registers.export', 'reports.receivables.view', 'reports.receivables.print')
    $log = { param($User, [string] $Report, [string] $Format) Invoke-RgAs $User POST "$rgApi/$Report/export-log" @{ format = $Format; parameters = @{ from = '2026-01-01'; to = '2026-01-31' }; rowCount = 3; unitIds = @() } }
    $audited = { param([string] $Action, [string] $Report, [string] $Format)
        Get-SqlScalar "select count(*) from audit.audit_records where user_id = '$($exporter.Id)' and action = '$Action' and category = 'Report' and entity_type = 'Report' and entity_id = '$Report' and new_values->>'format' = '$Format';" 'nexora_audit' }
    foreach ($report in 'journal-register', 'voucher-register', 'transaction-summary') {
        Assert-Equal 200 (& $log $exporter $report 'csv').Code "$report csv"
        Wait-Until { (& $audited 'reports.exported' $report 'csv') -eq '1' } 30 "$report csv audited (reports.exported)"
        Assert-Equal 403 (& $log $exporter $report 'pdf').Code "$report pdf without reports.registers.print"
    }
    foreach ($report in 'receivable-ageing', 'receivable-statement') {
        Assert-Equal 200 (& $log $exporter $report 'print').Code "$report print"
        Wait-Until { (& $audited 'reports.printed' $report 'print') -eq '1' } 30 "$report print audited (reports.printed)"
        Assert-Equal 403 (& $log $exporter $report 'csv').Code "$report csv without reports.receivables.export"
    }
    foreach ($report in 'payable-ageing', 'payable-statement') { Assert-Equal 403 (& $log $exporter $report 'csv').Code "$report without any payables key" }
    Assert-Equal 403 (& $log $rg.Viewer 'journal-register' 'csv').Code 'view-only user cannot export'

    # Report form (A-C6-2): control kinds for the bank / cash filter, party categories for the ageing filter, family view permission.
    $f = Invoke-RgAs $rg.Clerk GET "$rgApi/form?report=voucher-register"
    Assert-Equal 200 $f.Code "voucher-register form ($($f.Body))"
    $codes = "'1111','1112','1121','2111','4100'"
    $expectedKinds = Get-SqlScalar "select string_agg(code||':'||coalesce(control_kind,''), ',' order by code) from acctcfg.ledger_accounts where organization_id = '$($rg.Company)' and code in ($codes);" 'nexora_acct_config'
    Assert-Equal $expectedKinds ((@($f.Json.data.accounts | Where-Object { $_.code -in '1111', '1112', '1121', '2111', '4100' } | Sort-Object code | ForEach-Object { "$($_.code):$($_.controlKind)" })) -join ',') 'control kind of every account (cash, bank, receivable, payable, ordinary)'
    Assert-True (@($f.Json.data.accounts | Where-Object { $_.controlKind -in 'Bank', 'Cash' }).Count -ge 2) 'bank and cash accounts for the filter'
    Assert-Equal 'Retail,Wholesale' (@($f.Json.data.partyCategories) -join ',') 'distinct party categories, sorted'
    Assert-Equal 403 (Invoke-RgAs $rg.Viewer GET "$rgApi/form?report=receivable-ageing").Code 'registers-only user: no receivable form'
    Assert-Equal '200|200|403' "$((Invoke-RgAs $rg.Ar GET "$rgApi/form?report=receivable-ageing").Code)|$((Invoke-RgAs $rg.Ar GET "$rgApi/form?report=receivable-statement").Code)|$((Invoke-RgAs $rg.Ar GET "$rgApi/form?report=payable-statement").Code)" 'receivables-only user: receivable forms only'

    # Party search by ledger: receivable screens customers + Both, payable screens suppliers + Both, other screens every type.
    $search = { param([string] $Report) (@((Invoke-RgAs $rg.Clerk GET "$rgApi/form/parties?report=$Report&search=$rgTag").Json.data | ForEach-Object { $_.id }) | Sort-Object) -join ',' }
    Assert-Equal ((@($rg.C1, $rg.C2, $rg.X) | Sort-Object) -join ',') (& $search 'receivable-statement') 'customer statement: customers and the Both party'
    Assert-Equal ((@($rg.S1, $rg.X) | Sort-Object) -join ',') (& $search 'payable-ageing') 'payable ageing: the supplier and the Both party'
    Assert-Equal ((@($rg.C1, $rg.C2, $rg.S1, $rg.X) | Sort-Object) -join ',') (& $search 'voucher-register') 'voucher register: every party'

    # Menu (seed): the C6b items under Reports between Account ledger (60) and Statement layouts (80).
    $items = "'reports.journal-register','reports.voucher-register','reports.transaction-summary','reports.receivable-ageing','reports.payable-ageing','reports.customer-statement','reports.supplier-statement'"
    $menu = (Invoke-Sql "select m.code||'|'||m.route||'|'||m.permission_key||'|'||p.code||'|'||m.sort_order from useradmin.menu_items m join useradmin.menu_items p on p.id = m.parent_id where m.code in ($items) order by m.sort_order;" -Scalar -Database 'nexora_useradmin') -join ';'
    $expected = 'reports.journal-register|/reports/journal-register|reports.registers.view|reports|62;reports.voucher-register|/reports/voucher-register|reports.registers.view|reports|64;' +
        'reports.transaction-summary|/reports/transaction-summary|reports.registers.view|reports|66;reports.receivable-ageing|/reports/receivable-ageing|reports.receivables.view|reports|70;' +
        'reports.payable-ageing|/reports/payable-ageing|reports.payables.view|reports|72;reports.customer-statement|/reports/customer-statement|reports.receivables.view|reports|74;' +
        'reports.supplier-statement|/reports/supplier-statement|reports.payables.view|reports|76'
    Assert-Equal $expected $menu 'C6b menu items (route, permission, parent, order)'
}
