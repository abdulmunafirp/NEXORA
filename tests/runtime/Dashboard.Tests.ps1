<#
.SYNOPSIS
    Management dashboard runtime tests (Phase 3 C11). Dot-sourced by Invoke-RuntimeTests.ps1.

.DESCRIPTION
    DB cases of docs/implementation/Phase3_C11_Task_Plan.md section 5: every widget of GET /api/v1/reports/dashboard is
    compared with the report it summarises - cash / bank with the Trial Balance (DB-02), receivables / payables with the
    ageing reports (DB-03), the P&L trend with Profit and Loss (whole periods) or the transaction summary by account (days,
    weeks, cut periods) (DB-04, DB-13), the cash flow trend with Cash Flow and the Trial Balance (DB-10), recent postings
    with the journal register (DB-11); permissions per widget (DB-05), branch scope (DB-06), range validation and
    granularity (DB-07), the Needs attention sources (DB-12) and a timing note (DB-09). With -IncludeOutageTests: DB-08
    (Engine and Workflow stopped).

    Each run creates its own company (USD) with branches B1 / B2, the standard IFRS chart and the financial year of the
    current calendar year (periods up to this month opened), opening balances, invoices, a bill, receipt / payment / contra
    vouchers, postings yesterday and today and a reversed journal. Report requests go to the Reporting service directly
    (many calls per case; the gateway's per-second limit is not under test here). Passwords stay in variables.

    Author: admin@nexroa.com
    Copyright: (c) 2026 NEXORA
#>

$dbTag = [guid]::NewGuid().ToString('N').Substring(0, 6)
$db = @{}
$dbRep = "$ReportingUrl/api/v1/reports"
$dbAcc = "$GatewayUrl/api/v1/accounts"
$dbInv = [Globalization.CultureInfo]::InvariantCulture
$dbTodayDate = (Get-Date).ToUniversalTime().Date
$dbYear = $dbTodayDate.Year
$dbYearStart = [datetime]::new($dbYear, 1, 1)

function Format-DbDate([datetime] $Date) { $Date.ToString('yyyy-MM-dd', $dbInv) }
function Format-DbAmount($Value) { ([decimal]$Value).ToString('0.00', $dbInv) }
function Get-DbDate([string] $Text) { [datetime]::ParseExact($Text, 'yyyy-MM-dd', $dbInv) }
$dbToday = Format-DbDate $dbTodayDate
$dbFrom = Format-DbDate $dbYearStart

function Get-DbScalar([string] $Sql) { Get-SqlScalar $Sql 'nexora_reporting' }
function Get-DbEngine([string] $Sql) { Get-SqlScalar $Sql 'nexora_acct_engine' }

function New-DbUser([string] $Name, [string[]] $Permissions) {
    $username = "rt.$dbTag.$Name"
    $r = Invoke-Api POST "$UserAdminUrl/api/v1/users" (@{ username = $username; email = "$username@rt.nexora.local"; firstName = 'RT'; lastName = $Name; organizationIds = @($db.Company); defaultOrganizationId = $db.Company } | ConvertTo-Json -Compress)
    Assert-Equal 201 $r.Code "create $username ($($r.Body))"
    $id = $r.Json.data.id
    Wait-Until { (Get-SqlScalar "select identity_status from useradmin.users where id = '$id';" 'nexora_useradmin') -eq 'Provisioned' } 60 "provisioning of $username"
    $role = (Invoke-Api POST "$UserAdminUrl/api/v1/roles" (@{ code = "RT_DB_$($dbTag)_$Name".ToUpper(); name = "RT dashboard $dbTag $Name" } | ConvertTo-Json -Compress)).Json.data
    Assert-Equal 200 (Invoke-Api PUT "$UserAdminUrl/api/v1/roles/$($role.id)/permissions" (@{ permissionKeys = @(Get-RtPartyPermissions $Permissions); rowVersion = $role.rowVersion } | ConvertTo-Json -Compress)).Code "permissions of $Name"
    Assert-Equal 200 (Invoke-Api PUT "$UserAdminUrl/api/v1/users/$id/roles" (@{ organizationId = $db.Company; roleIds = @($role.id) } | ConvertTo-Json -Compress)).Code "role of $Name"
    $password = New-PolicyPassword
    Invoke-Sql "update identity.user_credentials set password_hash = '$(New-PasswordHashV3 $password)', must_change_password = false where user_id = '$id';" -Database 'nexora_identity' | Out-Null
    $login = Invoke-Login $username $password
    Assert-Equal 200 $login.Code "login of $username"
    [pscustomobject]@{ Id = $id; Username = $username; Token = $login.Json.data.accessToken; RoleId = $role.id }
}

function Invoke-DbAs($User, [string] $Method, [string] $Url, $Body = $null) {
    $json = if ($null -eq $Body) { $null } else { $Body | ConvertTo-Json -Compress -Depth 10 }
    Invoke-Api $Method $Url $json @{ Authorization = "Bearer $($User.Token)" } -NoAuth
}

function Assert-DbError($Response, [int] $Status, [string] $Code, [string] $What) {
    Assert-Equal $Status $Response.Code "$What status ($($Response.Body))"
    Assert-True (@($Response.Json.errors | ForEach-Object { $_.code }) -contains $Code) "$What error code $Code ($($Response.Body))"
}

function Get-DbAccount([string] $Code) { Get-SqlScalar "select id from acctcfg.ledger_accounts where organization_id = '$($db.Company)' and code = '$Code';" 'nexora_acct_config' }

function New-DbLine([string] $Account, [decimal] $Debit, [decimal] $Credit, [string] $Unit = $null, [string] $Party = $null, [string] $Ref = $null) {
    $line = [ordered]@{ ledgerAccountId = $Account; debit = $Debit; credit = $Credit; description = 'RT dashboard line' }
    if ($Unit) { $line.organizationUnitId = $Unit }
    if ($Party) { $line.partyId = $Party }
    if ($Ref) { $line.documentRef = $Ref }
    $line
}

function Invoke-DbJournal([object[]] $Lines, [string] $Date, [string] $Unit, [string] $Narration) {
    $d = Invoke-DbAs $db.Clerk POST "$dbAcc/journals" ([ordered]@{ journalDate = $Date; narration = $Narration; organizationUnitId = $Unit; lines = $Lines })
    Assert-Equal 201 $d.Code "journal draft ($($d.Body))"
    $id = $d.Json.data.id
    Assert-Equal 200 (Invoke-DbAs $db.Clerk POST "$dbAcc/journals/$id/submit" @{ rowVersion = $d.Json.data.rowVersion }).Code 'submit'
    Wait-Until { (Invoke-DbAs $db.Clerk GET "$dbAcc/journals/$id").Json.data.status -eq 'Approved' } 30 'automatic approval'
    Assert-Equal 200 (Invoke-DbAs $db.Clerk POST "$dbAcc/journals/$id/post").Code 'post'
    $id
}

function Invoke-DbVoucher([string] $Type, [string] $Bank, [object[]] $Lines, [string] $Date, [hashtable] $Extra) {
    $body = [ordered]@{ voucherType = $Type; journalDate = $Date; bankAccountId = $Bank; narration = "RT $Type $dbTag"; lines = @($Lines) }
    foreach ($k in $Extra.Keys) { $body[$k] = $Extra[$k] }
    $d = Invoke-DbAs $db.Clerk POST "$dbAcc/vouchers" $body
    Assert-Equal 201 $d.Code "voucher draft ($($d.Body))"
    $id = $d.Json.data.journal.id
    Assert-Equal 200 (Invoke-DbAs $db.Clerk POST "$dbAcc/vouchers/$id/submit" @{ rowVersion = $d.Json.data.journal.rowVersion }).Code 'voucher submit'
    Wait-Until { (Invoke-DbAs $db.Clerk GET "$dbAcc/vouchers/$id").Json.data.journal.status -eq 'Approved' } 30 'voucher approval'
    Assert-Equal 200 (Invoke-DbAs $db.Clerk POST "$dbAcc/vouchers/$id/post").Code 'voucher post'
    $id
}

function Wait-DbInSync {
    $engine = { Get-DbEngine "select count(*) from engine.gl_entries where organization_id = '$($db.Company)';" }
    $mine = { Get-DbScalar "select count(*) from reporting.ledger_lines where organization_id = '$($db.Company)';" }
    Wait-Until { (& $engine) -eq (& $mine) } 90 'Reporting ledger lines equal the Engine GL rows'
    $eo = { Get-DbEngine "select coalesce(md5(string_agg(id::text||':'||change_version, ',' order by id)),'') from engine.open_items where organization_id = '$($db.Company)';" }
    $ro = { Get-DbScalar "select coalesce(md5(string_agg(id::text||':'||version, ',' order by id)),'') from reporting.open_items where organization_id = '$($db.Company)';" }
    Wait-Until { (& $eo) -eq (& $ro) } 90 'Reporting open items equal the Engine'
}

function Get-DbDashboard([string] $From, [string] $To, $User = $db.Clerk, [string] $Units = '') {
    $r = Invoke-DbAs $User GET "$dbRep/dashboard?from=$From&to=$To$Units"
    Assert-Equal 200 $r.Code "dashboard $From..$To ($($r.Body))"
    $r.Json.data
}

# Account sets from the reporting reference data (ids only; the amounts always come from reports).
function Get-DbIds([string] $Where) { @((Get-DbScalar "select coalesce(string_agg(id::text, ','), '') from reporting.accounts where organization_id = '$($db.Company)' and $Where;") -split ',' | Where-Object { $_ }) }

# Net (debit - credit) per account for [From, To] from the transaction summary (ledger lines by posting date).
function Get-DbSummaryNet([string] $From, [string] $To, $User = $db.Clerk) {
    $r = Invoke-DbAs $User GET "$dbRep/transaction-summary?from=$From&to=$To&groupBy=account"
    Assert-Equal 200 $r.Code "transaction summary $From..$To ($($r.Body))"
    $net = @{}
    foreach ($row in @($r.Json.data.rows)) { $net[[string]$row.key] = [decimal]$row.debit - [decimal]$row.credit }
    $net
}

function Get-DbSum($Net, [string[]] $Ids) { $s = [decimal]0; foreach ($id in $Ids) { if ($Net.ContainsKey($id)) { $s += $Net[$id] } }; $s }

# Income, expense and net profit of [From, To] from the transaction summary (P&L rule; the test company has no Closing journals).
function Get-DbProfit([string] $From, [string] $To, $User = $db.Clerk) {
    $net = Get-DbSummaryNet $From $To $User
    $income = -(Get-DbSum $net $db.IncomeIds); $expense = Get-DbSum $net $db.ExpenseIds
    '{0}|{1}|{2}' -f (Format-DbAmount $income), (Format-DbAmount $expense), (Format-DbAmount ($income - $expense))
}

# Closing balance (debit - credit) of a set of accounts from the Trial Balance at a date.
function Get-DbTbBalance([string] $AsOf, [string[]] $Ids, $User = $db.Clerk) {
    $r = Invoke-DbAs $User GET "$dbRep/trial-balance?asOf=$AsOf&level=account&includeZero=true"
    Assert-Equal 200 $r.Code "trial balance at $AsOf ($($r.Body))"
    $s = [decimal]0
    foreach ($row in @($r.Json.data.rows | Where-Object { [string]$_.id -in $Ids })) { $s += [decimal]$row.closingDebit - [decimal]$row.closingCredit }
    $s
}

function Get-DbTbAccount([string] $AsOf, [string] $Id, $User = $db.Clerk) { Get-DbTbBalance $AsOf @($Id) $User }

# ---- Set-up --------------------------------------------------------------------------------------------------------
$dbTypes = @{}
foreach ($t in (Invoke-Api GET "$UserAdminUrl/api/v1/organization-unit-types").Json.data) { $dbTypes[$t.code] = $t.id }
$dbEnterprise = Get-SqlScalar "select id from useradmin.organization_units where parent_id is null;" 'nexora_useradmin'
$dbViews = @('reports.dashboard.view', 'reports.statements.view', 'reports.registers.view', 'reports.receivables.view', 'reports.payables.view')
$dbClerkPermissions = @('accounts.coa.apply-template', 'accounts.coa.view', 'accounts.coa.edit', 'accounts.year.view', 'accounts.year.create', 'accounts.period.open',
    'accounts.party.view', 'accounts.party.create', 'accounts.journal.view', 'accounts.journal.create', 'accounts.journal.submit', 'accounts.journal.post', 'accounts.journal.reverse',
    'accounts.voucher.view', 'accounts.voucher.create', 'accounts.voucher.submit', 'accounts.voucher.post', 'accounts.bank.view', 'accounts.bank.configure',
    'accounts.opening.view', 'accounts.opening.edit', 'accounts.opening.finalise', 'workflow.approval.view') + $dbViews

Write-Host "`n[DB] Management dashboard (Phase 3 C11)" -ForegroundColor Cyan

Invoke-TestCase 'DB-00' 'Set-up: company (B1 / B2, IFRS chart, current financial year with the periods up to this month open), opening balances, invoices, a bill, receipt / payment / contra vouchers, postings yesterday and today, a reversed journal; users for every permission case; the company Live and equal to the Engine' {
    $db.Company = (Invoke-Api POST "$UserAdminUrl/api/v1/organizations" (@{ typeId = $dbTypes['COMPANY']; parentId = $dbEnterprise; code = "RT-DB-$dbTag"; name = "RT dashboard $dbTag"; baseCurrencyCode = 'USD' } | ConvertTo-Json -Compress)).Json.data.id
    $db.B1 = (Invoke-Api POST "$UserAdminUrl/api/v1/organizations" (@{ typeId = $dbTypes['BRANCH']; parentId = $db.Company; code = "RT-DB-$dbTag-B1"; name = 'RT dashboard B1' } | ConvertTo-Json -Compress)).Json.data.id
    $db.B2 = (Invoke-Api POST "$UserAdminUrl/api/v1/organizations" (@{ typeId = $dbTypes['BRANCH']; parentId = $db.Company; code = "RT-DB-$dbTag-B2"; name = 'RT dashboard B2' } | ConvertTo-Json -Compress)).Json.data.id
    $db.Clerk = New-DbUser 'clerk' $dbClerkPermissions
    Assert-Equal 200 (Invoke-DbAs $db.Clerk POST "$dbAcc/chart/apply-template" @{ templateCode = 'STANDARD-IFRS' }).Code 'chart applied'
    $year = Invoke-DbAs $db.Clerk POST "$dbAcc/years" @{ code = "FY$dbYear"; startDate = $dbFrom }
    Assert-Equal 201 $year.Code "financial year ($($year.Body))"
    foreach ($p in @((Invoke-DbAs $db.Clerk GET "$dbAcc/years/$($year.Json.data.id)/periods").Json.data | Where-Object { $_.status -eq 'Future' -and (Get-DbDate $_.startDate) -le $dbTodayDate } | Sort-Object startDate)) {
        Assert-Equal 200 (Invoke-DbAs $db.Clerk POST "$dbAcc/periods/$($p.id)/open" @{ rowVersion = [int64]$p.rowVersion }).Code "open $($p.name)"
    }
    foreach ($a in @(@('Cash', '1111'), @('Bank', '1112'), @('Receivable', '1121'), @('Payable', '2111'), @('Capital', '3100'), @('Sales', '4100'), @('Rent', '6200'))) { $db[$a[0]] = Get-DbAccount $a[1] }
    $party = { param($Code, $Name, $Type) $b = [ordered]@{ code = "$Code-$dbTag"; name = $Name; partyType = $Type; creditDays = 30 }
        if ($Type -eq 'Customer') { $b.receivableAccountId = $db.Receivable } else { $b.payableAccountId = $db.Payable }
        $r = New-RtParty $db.Clerk $b; Assert-Equal 201 $r.Code "party $Code ($($r.Body))"; $r.Json.data.id }
    $db.C1 = & $party 'C1' 'RT dashboard customer 1' 'Customer'
    $db.C2 = & $party 'C2' 'RT dashboard customer 2' 'Customer'
    $db.S1 = & $party 'S1' 'RT dashboard supplier' 'Supplier'
    $bank = Invoke-DbAs $db.Clerk POST "$dbAcc/bank-accounts" @{ kind = 'Bank'; ledgerAccountId = $db.Bank; name = "RT bank $dbTag"; bankName = 'RT Bank'; accountNumber = '009876543210'; routingCode = 'rtbk0009876' }
    Assert-Equal 201 $bank.Code "bank account ($($bank.Body))"
    $cash = Invoke-DbAs $db.Clerk POST "$dbAcc/bank-accounts" @{ kind = 'Cash'; ledgerAccountId = $db.Cash; name = "RT cash $dbTag" }
    Assert-Equal 201 $cash.Code "cash account ($($cash.Body))"
    # Opening balances (Opening class, 1 January): bank 1 000, receivable 300 of C1, capital 1 300.
    $a = (Invoke-DbAs $db.Clerk GET "$dbAcc/chart/accounts/$($db.Capital)").Json.data
    $flag = [ordered]@{ groupId = $a.groupId; code = $a.code; name = $a.name; description = $a.description; isContra = $a.isContra; statementClassificationCode = $a.statementClassificationCode
        cashFlowCategory = $a.cashFlowCategory; isPostingAllowed = $a.isPostingAllowed; controlKind = $a.controlKind; sortOrder = $a.sortOrder; isOpeningDifference = $true }
    Assert-Equal 200 (Invoke-DbAs $db.Clerk PUT "$dbAcc/chart/accounts/$($db.Capital)" @{ account = $flag; rowVersion = $a.rowVersion }).Code 'opening-difference flag'
    $ob = @((New-DbLine $db.Bank 1000 0), (New-DbLine $db.Receivable 300 0 $null $db.C1 "OB-$dbTag"), (New-DbLine $db.Capital 0 1300))
    $ob[1].documentDate = "$($dbYear - 1)-12-15"
    Assert-Equal 200 (Invoke-DbAs $db.Clerk PUT "$dbAcc/opening-balances" @{ narration = "RT opening $dbTag"; lines = $ob }).Code 'opening saved'
    $openingId = (Invoke-DbAs $db.Clerk GET "$dbAcc/opening-balances").Json.data.journal.id
    Assert-Equal 200 (Invoke-DbAs $db.Clerk POST "$dbAcc/opening-balances/finalise" @{ rowVersion = (Invoke-DbAs $db.Clerk GET "$dbAcc/opening-balances").Json.data.journal.rowVersion }).Code 'opening finalised'
    Wait-Until { (Invoke-DbAs $db.Clerk GET "$dbAcc/journals/$openingId").Json.data.status -eq 'Approved' } 30 'opening approved'
    Assert-Equal 200 (Invoke-DbAs $db.Clerk POST "$dbAcc/journals/$openingId/post").Code 'opening posted'
    # January: invoice C1, bill S1, receipt (bank), payment (cash), contra cash -> bank.
    Invoke-DbJournal @((New-DbLine $db.Receivable 1000 0 $db.B1 $db.C1 "INV1-$dbTag"), (New-DbLine $db.Sales 0 1000 $db.B1)) "$dbYear-01-05" $db.B1 'RT invoice C1' | Out-Null
    Invoke-DbJournal @((New-DbLine $db.Rent 400 0 $db.B1), (New-DbLine $db.Payable 0 400 $db.B1 $db.S1 "BILL1-$dbTag")) "$dbYear-01-08" $db.B1 'RT bill S1' | Out-Null
    Invoke-DbVoucher 'Receipt' $bank.Json.data.id @((New-DbLine $db.Receivable 0 600 $db.B1 $db.C1 "REC1-$dbTag")) "$dbYear-01-20" @{ partyId = $db.C1; organizationUnitId = $db.B1 } | Out-Null
    Invoke-DbVoucher 'Payment' $cash.Json.data.id @((New-DbLine $db.Payable 150 0 $db.B1 $db.S1 "PAY1-$dbTag")) "$dbYear-01-22" @{ partyId = $db.S1; payee = 'RT supplier'; organizationUnitId = $db.B1 } | Out-Null
    Invoke-DbVoucher 'Contra' $cash.Json.data.id @() "$dbYear-01-25" @{ counterBankAccountId = $bank.Json.data.id; amount = 50; organizationUnitId = $db.B1 } | Out-Null
    # The 15th of last month (when this year has one), yesterday and today.
    if ($dbTodayDate.Month -gt 1) {
        $db.LastMonth15 = Format-DbDate ([datetime]::new($dbYear, $dbTodayDate.Month - 1, 15))
        Invoke-DbJournal @((New-DbLine $db.Rent 70 0 $db.B2), (New-DbLine $db.Bank 0 70 $db.B2)) $db.LastMonth15 $db.B2 'RT rent last month' | Out-Null
    }
    $db.Yesterday = Format-DbDate $(if ($dbTodayDate -gt $dbYearStart) { $dbTodayDate.AddDays(-1) } else { $dbTodayDate })
    Invoke-DbJournal @((New-DbLine $db.Rent 30 0 $db.B1), (New-DbLine $db.Bank 0 30 $db.B1)) $db.Yesterday $db.B1 'RT rent yesterday' | Out-Null
    Invoke-DbJournal @((New-DbLine $db.Cash 250 0 $db.B2), (New-DbLine $db.Sales 0 250 $db.B2)) $dbToday $db.B2 'RT cash sale today' | Out-Null
    Invoke-DbJournal @((New-DbLine $db.Receivable 500 0 $db.B2 $db.C2 "INV2-$dbTag"), (New-DbLine $db.Sales 0 500 $db.B2)) $dbToday $db.B2 'RT invoice C2' | Out-Null
    $wrong = Invoke-DbJournal @((New-DbLine $db.Rent 20 0 $db.B1), (New-DbLine $db.Cash 0 20 $db.B1)) $dbToday $db.B1 'RT wrong rent'
    $j = (Invoke-DbAs $db.Clerk GET "$dbAcc/journals/$wrong").Json.data
    Assert-Equal 200 (Invoke-DbAs $db.Clerk POST "$dbAcc/journals/$wrong/reverse" @{ rowVersion = $j.rowVersion }).Code 'reverse'
    $db.Reversed = $wrong
    # Users.
    $db.Branch = New-DbUser 'branch' $dbViews
    $scope = Invoke-Api PUT "$UserAdminUrl/api/v1/users/$($db.Branch.Id)/data-scopes?organizationId=$($db.Company)" (@{ scopes = @(@{ scopeType = 'Unit'; unitId = $db.B1; includeDescendants = $true }) } | ConvertTo-Json -Compress -Depth 5)
    Assert-Equal 200 $scope.Code "data scope B1 ($($scope.Body))"
    $db.ArOnly = New-DbUser 'ar' @('reports.dashboard.view', 'reports.receivables.view')
    $db.NoDash = New-DbUser 'nodash' @('reports.statements.view')
    # The first report request loads the company (D9).
    Invoke-DbAs $db.Clerk GET "$dbRep/dashboard?from=$dbToday&to=$dbToday" | Out-Null
    Wait-Until { (Get-DbScalar "select status from reporting.reporting_companies where organization_id = '$($db.Company)';") -eq 'Live' } 120 'company Live'
    Wait-DbInSync
    $db.IncomeIds = Get-DbIds "account_type_code = 'INCOME'"
    $db.ExpenseIds = Get-DbIds "account_type_code = 'EXPENSE'"
    $db.CashIds = Get-DbIds "cash_flow_category = 'Cash'"
    $db.CashBankIds = Get-DbIds "control_kind in ('Cash','Bank')"
    Assert-True ($db.CashIds.Count -ge 2 -and $db.CashBankIds.Count -ge 2) "cash accounts known ($($db.CashIds.Count) / $($db.CashBankIds.Count))"
}

Invoke-TestCase 'DB-01' 'Catalogue: reports.dashboard.view registered by Reporting; a user without it gets 403 (audited)' {
    Assert-Equal '1' (Get-SqlScalar "select count(*) from useradmin.permissions where owner_service = 'nexora-reporting' and active and key = 'reports.dashboard.view';" 'nexora_useradmin') 'permission registered'
    $denied = "select count(*) from audit.audit_records where action = 'authz.permission.denied' and entity_id = 'reports.dashboard.view';"
    $before = [int](Get-SqlScalar $denied 'nexora_audit')
    Assert-Equal 403 (Invoke-DbAs $db.NoDash GET "$dbRep/dashboard?from=$dbFrom&to=$dbToday").Code 'no dashboard key'
    Wait-Until { [int](Get-SqlScalar $denied 'nexora_audit') -gt $before } 30 '403 audited'
}

Invoke-TestCase 'DB-02' 'Cash and bank: balances at the end date equal the Trial Balance of the Cash / Bank accounts; the change equals TB(end) - TB(day before the start); for the year and for this month' {
    $d = Get-DbDashboard $dbFrom $dbToday
    foreach ($acc in @($d.cash.accounts)) {
        Assert-Equal (Format-DbAmount (Get-DbTbAccount $dbToday $acc.id)) (Format-DbAmount $acc.balance) "balance of $($acc.code)"
    }
    Assert-Equal (Format-DbAmount (Get-DbTbBalance $dbToday $db.CashBankIds)) (Format-DbAmount $d.cash.total) 'total'
    Assert-Equal (Format-DbAmount $d.cash.total) (Format-DbAmount ([decimal]$d.cash.cashTotal + [decimal]$d.cash.bankTotal)) 'cash + bank'
    Assert-Equal (Format-DbAmount $d.cash.total) (Format-DbAmount $d.cash.change) 'year change = balance (no earlier year)'
    if ($dbTodayDate.Day -gt 1 -and $dbTodayDate.Month -gt 1) {
        $monthStart = [datetime]::new($dbYear, $dbTodayDate.Month, 1)
        $m = Get-DbDashboard (Format-DbDate $monthStart) $dbToday
        $expected = (Get-DbTbBalance $dbToday $db.CashBankIds) - (Get-DbTbBalance (Format-DbDate $monthStart.AddDays(-1)) $db.CashBankIds)
        Assert-Equal (Format-DbAmount $expected) (Format-DbAmount $m.cash.change) 'this month change'
    }
}

Invoke-TestCase 'DB-03' 'Receivables and payables equal the ageing reports'' Total rows at the end date (bucket labels, buckets, unallocated, balance, reconciliation); top parties equal the ageing rows' {
    $d = Get-DbDashboard $dbFrom $dbToday
    foreach ($case in @(@('receivables', $d.receivables), @('payables', $d.payables))) {
        $a = (Invoke-DbAs $db.Clerk GET "$dbRep/$($case[0])/ageing?asOf=$dbToday").Json.data
        $mine = $case[1]
        Assert-Equal (@($a.bucketLabels) -join ',') (@($mine.bucketLabels) -join ',') "$($case[0]) labels"
        Assert-Equal ((@($a.totals.buckets) | ForEach-Object { Format-DbAmount $_ }) -join ',') ((@($mine.buckets) | ForEach-Object { Format-DbAmount $_ }) -join ',') "$($case[0]) buckets"
        Assert-Equal "$(Format-DbAmount $a.totals.unallocated)|$(Format-DbAmount $a.totals.balance)" "$(Format-DbAmount $mine.unallocated)|$(Format-DbAmount $mine.balance)" "$($case[0]) unallocated and balance"
        Assert-Equal ([bool](@($a.reconciliation | Where-Object flagged).Count)) ([bool]$mine.reconciliationFlagged) "$($case[0]) reconciliation flag"
        foreach ($p in @($mine.topParties)) {
            $row = @($a.rows | Where-Object key -eq $p.id)[0]
            Assert-Equal (Format-DbAmount $row.balance) (Format-DbAmount $p.balance) "$($case[0]) top party $($p.label)"
        }
    }
    Assert-Equal "$($db.C1)|700.00" "$($d.receivables.topParties[0].id)|$(Format-DbAmount $d.receivables.topParties[0].balance)" 'largest receivable: C1 (300 + 1 000 - 600)'
}

Invoke-TestCase 'DB-04' 'P&L trend: the year range has one point per accounting period - whole periods equal Profit and Loss, the cut current period equals the transaction summary; a one-week range has day points equal to the transaction summary; totals are the sums of the points' {
    $d = Get-DbDashboard $dbFrom $dbToday
    $days = ($dbTodayDate - $dbYearStart).Days + 1
    $expected = if ($days -le 31) { 'Day' } elseif ($days -le 92) { 'Week' } else { 'Period' }
    Assert-Equal $expected $d.granularity 'granularity of the year range'
    $points = @($d.profitTrend.points)
    foreach ($p in $points) {
        $mine = '{0}|{1}|{2}' -f (Format-DbAmount $p.income), (Format-DbAmount $p.expense), (Format-DbAmount $p.netProfit)
        if ($p.wholePeriod) {
            $pl = (Invoke-DbAs $db.Clerk GET "$dbRep/profit-and-loss?periodFrom=$($p.periodId)&periodTo=$($p.periodId)").Json.data
            Assert-Equal (Format-DbAmount $pl.netProfit) (Format-DbAmount $p.netProfit) "$($p.label): net profit = Profit and Loss"
        }
        Assert-Equal (Get-DbProfit $p.from $p.to) $mine "$($p.label): income / expense / net = transaction summary"
    }
    Assert-Equal (Format-DbAmount (($points | Measure-Object netProfit -Sum).Sum)) (Format-DbAmount $d.profitTrend.netProfit) 'total = sum of the points'
    Assert-Equal (Get-DbProfit $dbFrom $dbToday) ('{0}|{1}|{2}' -f (Format-DbAmount $d.profitTrend.income), (Format-DbAmount $d.profitTrend.expense), (Format-DbAmount $d.profitTrend.netProfit)) 'range totals = transaction summary'
    $weekStart = $dbTodayDate.AddDays(-6); if ($weekStart -lt $dbYearStart) { $weekStart = $dbYearStart }
    $w = Get-DbDashboard (Format-DbDate $weekStart) $dbToday
    Assert-Equal 'Day' $w.granularity 'one week: day points'
    Assert-Equal (($dbTodayDate - $weekStart).Days + 1) @($w.profitTrend.points).Count 'one point per day, no gaps'
    foreach ($p in @($w.profitTrend.points)) {
        Assert-Equal (Get-DbProfit $p.from $p.to) ('{0}|{1}|{2}' -f (Format-DbAmount $p.income), (Format-DbAmount $p.expense), (Format-DbAmount $p.netProfit)) "day $($p.from)"
    }
    $todayPoint = @($w.profitTrend.points)[-1]
    Assert-Equal '750.00' (Format-DbAmount $todayPoint.income) 'today: cash sale 250 + invoice 500 (the reversed rent nets to zero)'
}

Invoke-TestCase 'DB-05' 'Permissions per widget: dashboard key + receivables only -> receivables shown, every other widget null and listed in hiddenWidgets' {
    $d = Get-DbDashboard $dbFrom $dbToday $db.ArOnly
    Assert-True ($null -ne $d.receivables) 'receivables shown'
    Assert-True ($null -eq $d.cash -and $null -eq $d.payables -and $null -eq $d.profitTrend -and $null -eq $d.cashFlowTrend -and $null -eq $d.recentPostings) 'other widgets null'
    # Phase 4 C12b (OperationalReports.md s3): the operational widgets need the sales / stock / purchases report keys, which neither user holds.
    Assert-Equal 'boardRates,cash,cashFlowTrend,metalWithKarigars,overdueOrders,payables,profitTrend,recentPostings,sales,stockByKarat' ((@($d.hiddenWidgets) | Sort-Object) -join ',') 'hidden widgets'
    Assert-Equal 'boardRates,metalWithKarigars,overdueOrders,sales,stockByKarat' ((@((Get-DbDashboard $dbFrom $dbToday).hiddenWidgets) | Sort-Object) -join ',') 'no financial widget hidden for the full user (only the operational widgets, without their report keys)'
    $form = Invoke-DbAs $db.ArOnly GET "$dbRep/form?report=dashboard"
    Assert-True ($form.Code -eq 200 -and @($form.Json.data.years).Count -ge 1) "dashboard filter form with the dashboard key ($($form.Code))"
    Assert-Equal 403 (Invoke-DbAs $db.NoDash GET "$dbRep/form?report=dashboard").Code 'dashboard filter form without the key'
}

Invoke-TestCase 'DB-06' 'Branch scope: the B1 user''s figures equal the reports run by the same user (cash, receivables, P&L, recent postings - B1 only); meta.branchFiltered; B2 requested -> 403 data_scope.denied' {
    $d = Get-DbDashboard $dbFrom $dbToday $db.Branch
    Assert-True ([bool]$d.meta.branchFiltered) 'branch filtered'
    Assert-Equal (Format-DbAmount (Get-DbTbBalance $dbToday $db.CashBankIds $db.Branch)) (Format-DbAmount $d.cash.total) 'cash and bank = branch Trial Balance'
    Assert-Equal (Format-DbAmount (Invoke-DbAs $db.Branch GET "$dbRep/receivables/ageing?asOf=$dbToday").Json.data.totals.balance) (Format-DbAmount $d.receivables.balance) 'receivables = branch ageing'
    Assert-Equal (Get-DbProfit $dbFrom $dbToday $db.Branch) ('{0}|{1}|{2}' -f (Format-DbAmount $d.profitTrend.income), (Format-DbAmount $d.profitTrend.expense), (Format-DbAmount $d.profitTrend.netProfit)) 'P&L = branch transaction summary'
    Assert-True (@($d.recentPostings | Where-Object { $_.unitId -ne $db.B1 }).Count -eq 0 -and @($d.recentPostings).Count -ge 1) 'recent postings of B1 only'
    Assert-True ((Get-DbDashboard $dbFrom $dbToday).cash.total -ne $d.cash.total) 'the company-wide figure differs (B2 postings exist)'
    Assert-DbError (Invoke-DbAs $db.Branch GET "$dbRep/dashboard?from=$dbFrom&to=$dbToday&unitIds=$($db.B2)") 403 'data_scope.denied' 'foreign branch'
}

Invoke-TestCase 'DB-07' 'Range validation and granularity: missing dates, start after end, end after today -> 400 dashboard.range_invalid; more than 36 points -> 400 dashboard.range_too_long; 10 days Day, 60 days Week, 200 days Period; meta present' {
    Assert-DbError (Invoke-DbAs $db.Clerk GET "$dbRep/dashboard?from=$dbFrom") 400 'dashboard.range_invalid' 'missing end date'
    Assert-DbError (Invoke-DbAs $db.Clerk GET "$dbRep/dashboard?from=$dbToday&to=$(Format-DbDate $dbTodayDate.AddDays(-1))") 400 'dashboard.range_invalid' 'start after end'
    Assert-DbError (Invoke-DbAs $db.Clerk GET "$dbRep/dashboard?from=$dbToday&to=$(Format-DbDate $dbTodayDate.AddDays(3))") 400 'dashboard.range_invalid' 'end after today'
    Assert-DbError (Invoke-DbAs $db.Clerk GET "$dbRep/dashboard?from=$($dbYear - 3)-01-01&to=$dbToday") 400 'dashboard.range_too_long' 'four years'
    foreach ($case in @(@(9, 'Day'), @(59, 'Week'), @(199, 'Period'))) {
        $d = Get-DbDashboard (Format-DbDate $dbTodayDate.AddDays(-$case[0])) $dbToday
        Assert-Equal $case[1] $d.granularity "$($case[0] + 1) days"
    }
    $d = Get-DbDashboard $dbToday $dbToday
    Assert-True ($d.meta.companyId -eq $db.Company -and $null -ne $d.meta.reconciliationStatus -and $null -ne $d.meta.lagSeconds) "meta ($($d.meta | ConvertTo-Json -Compress))"
}

Invoke-TestCase 'DB-09' 'Timing note: dashboard response time for the year and for today (recorded, no hard limit)' {
    $year = Measure-Command { Get-DbDashboard $dbFrom $dbToday | Out-Null }
    $day = Measure-Command { Get-DbDashboard $dbToday $dbToday | Out-Null }
    Write-Host ("        dashboard timing: year {0:N0} ms, today {1:N0} ms" -f $year.TotalMilliseconds, $day.TotalMilliseconds) -ForegroundColor DarkGray
    Assert-True ($year.TotalSeconds -lt 30) 'answers in reasonable time'
}

Invoke-TestCase 'DB-10' 'Cash flow trend: whole periods equal Cash Flow (cash movement, opening, closing cash); every point''s closing equals the Trial Balance of the cash accounts at its end; closing = next opening; January: opening 1 000 (opening balances), in 650 / out 200 incl. the contra both ways' {
    $d = Get-DbDashboard $dbFrom $dbToday
    $points = @($d.cashFlowTrend.points)
    for ($i = 0; $i -lt $points.Count; $i++) {
        $p = $points[$i]
        Assert-Equal (Format-DbAmount ([decimal]$p.cashIn - [decimal]$p.cashOut)) (Format-DbAmount $p.netChange) "$($p.label) net = in - out"
        if ($p.wholePeriod) {
            $cf = (Invoke-DbAs $db.Clerk GET "$dbRep/cash-flow?periodFrom=$($p.periodId)&periodTo=$($p.periodId)").Json.data
            Assert-Equal "$(Format-DbAmount $cf.cashMovement)|$(Format-DbAmount $cf.openingCash)|$(Format-DbAmount $cf.closingCash)" "$(Format-DbAmount $p.netChange)|$(Format-DbAmount $p.openingCash)|$(Format-DbAmount $p.closingCash)" "$($p.label) = Cash Flow"
        }
        Assert-Equal (Format-DbAmount (Get-DbTbBalance $p.to $db.CashIds)) (Format-DbAmount $p.closingCash) "$($p.label) closing = Trial Balance"
        if ($i -gt 0) { Assert-Equal (Format-DbAmount $points[$i - 1].closingCash) (Format-DbAmount $p.openingCash) "$($p.label) opening = previous closing" }
    }
    if ($d.granularity -eq 'Period' -and $dbTodayDate.Month -gt 1) {
        $jan = $points[0]
        Assert-Equal '1000.00|650.00|200.00|1450.00' "$(Format-DbAmount $jan.openingCash)|$(Format-DbAmount $jan.cashIn)|$(Format-DbAmount $jan.cashOut)|$(Format-DbAmount $jan.closingCash)" 'January figures'
    }
    Assert-Equal "$(Format-DbAmount $points[-1].closingCash)" (Format-DbAmount $d.cashFlowTrend.closingCash) 'range closing'
}

Invoke-TestCase 'DB-11' 'Recent postings: the last 10 rows of the journal register for the same range, newest first; the reversed journal is marked; the B1 user sees B1 journals only, equal to the B1 register' {
    foreach ($user in @($db.Clerk, $db.Branch)) {
        $d = Get-DbDashboard $dbFrom $dbToday $user
        $register = @((Invoke-DbAs $user GET "$dbRep/journal-register?from=$dbFrom&to=$dbToday&pageSize=100").Json.data.journals.items)
        $last = @($register | Select-Object -Last 10); [array]::Reverse($last)
        Assert-Equal ((@($last | ForEach-Object { '{0}:{1}' -f $_.journalId, ($_.status -eq 'Reversed') })) -join ',') ((@($d.recentPostings | ForEach-Object { '{0}:{1}' -f $_.journalId, $_.reversed })) -join ',') "recent postings of $($user.Username)"
    }
    $mine = @((Get-DbDashboard $dbFrom $dbToday).recentPostings)
    Assert-True ((@($mine | Where-Object { $_.journalId -eq $db.Reversed -and $_.reversed }).Count) -eq 1) 'reversed journal marked'
    Assert-Equal 10 $mine.Count 'ten rows'
}

Invoke-TestCase 'DB-12' 'Needs attention sources: the approver''s approvals/mine lists a submitted journal above the rule amount, the submitter''s does not; posting-exceptions?status=Open lists a new exception; both refused without their permissions' {
    $db.Config = New-DbUser 'config' @('workflow.rule.view', 'workflow.rule.configure')
    $db.Approver = New-DbUser 'approver' @('accounts.journal.view', 'workflow.approval.view', 'workflow.approval.decide')
    $db.ExViewer = New-DbUser 'exviewer' @('accounts.posting-exception.view')
    $rule = Invoke-DbAs $db.Config POST "$GatewayUrl/api/v1/workflow/rules" ([ordered]@{ transactionType = 'accounts.journal'; name = "RT dashboard $dbTag"; organizationUnitId = $null; amountFrom = 5000; amountTo = $null
            requireIndependentApprover = $true; priority = 100; levels = @([ordered]@{ level = 1; approverRoleId = $db.Approver.RoleId }) })
    Assert-Equal 201 $rule.Code "rule ($($rule.Body))"
    $draft = Invoke-DbAs $db.Clerk POST "$dbAcc/journals" ([ordered]@{ journalDate = $dbToday; narration = "RT big $dbTag"; organizationUnitId = $db.B1; lines = @((New-DbLine $db.Rent 6000 0 $db.B1), (New-DbLine $db.Bank 0 6000 $db.B1)) })
    Assert-Equal 201 $draft.Code "draft ($($draft.Body))"
    Assert-Equal 200 (Invoke-DbAs $db.Clerk POST "$dbAcc/journals/$($draft.Json.data.id)/submit" @{ rowVersion = $draft.Json.data.rowVersion }).Code 'submit'
    Wait-Until { @((Invoke-DbAs $db.Approver GET "$GatewayUrl/api/v1/workflow/approvals/mine?pageSize=100").Json.data.items | Where-Object transactionId -eq $draft.Json.data.id).Count -eq 1 } 60 'listed for the approver'
    Assert-Equal 0 @((Invoke-DbAs $db.Clerk GET "$GatewayUrl/api/v1/workflow/approvals/mine?pageSize=100").Json.data.items | Where-Object transactionId -eq $draft.Json.data.id).Count 'not for the submitter'
    Assert-Equal 403 (Invoke-DbAs $db.ExViewer GET "$GatewayUrl/api/v1/workflow/approvals/mine").Code 'approvals without workflow.approval.view'
    $doc = @{ organizationUnitId = $db.Company; sourceModule = 'Sales'; sourceDocumentType = 'RtDocument'; sourceDocumentId = "DBEX-$dbTag"; documentNumber = "DBEX-$dbTag"; documentDate = $dbToday
              narration = 'RT dashboard exception'; partyId = [guid]::NewGuid().ToString(); paymentMethod = 'CASH'; dueDate = $dbToday }
    $r = Invoke-Api POST "$SampleUrl/api/v1/dev/accounting-events" (@{ contract = 'SalesInvoicePostedV1'; payload = @{ organizationId = $db.Company; document = $doc; grossAmount = 100; netAmount = 100; taxAmount = 0; discountAmount = 0 } } | ConvertTo-Json -Compress -Depth 8)
    Assert-Equal 200 $r.Code "harness publish ($($r.Body))"
    Wait-Until { (Get-DbEngine "select outcome from engine.processed_accounting_events where source_event_id = '$($r.Json.data.eventId)';") -eq 'Exception' } 60 'posting exception'
    $list = Invoke-DbAs $db.ExViewer GET "$dbAcc/posting-exceptions?status=Open&pageSize=100"
    Assert-Equal 200 $list.Code "open exceptions ($($list.Body))"
    Assert-True ([int64]$list.Json.data.totalCount -ge 1) "open exceptions listed ($($list.Json.data.totalCount))"
    Assert-Equal 403 (Invoke-DbAs $db.Approver GET "$dbAcc/posting-exceptions?status=Open").Code 'exceptions without accounts.posting-exception.view'
}

Invoke-TestCase 'DB-13' 'Cut points: a week range starting on a Wednesday starts its first point on that Wednesday and ends it on Sunday; a period range starting on the 15th has a cut first period; every point equals the transaction summary' {
    $start = $dbTodayDate.AddDays(-40)
    while ($start.DayOfWeek -ne [DayOfWeek]::Wednesday) { $start = $start.AddDays(-1) }
    if ($start -ge $dbYearStart) {
        $w = Get-DbDashboard (Format-DbDate $start) $dbToday
        Assert-Equal 'Week' $w.granularity 'week granularity'
        $first = @($w.profitTrend.points)[0]
        Assert-Equal "$(Format-DbDate $start)|$(Format-DbDate $start.AddDays(4))" "$($first.from)|$($first.to)" 'first week Wednesday-Sunday'
        foreach ($p in @($w.profitTrend.points)) { Assert-Equal (Get-DbProfit $p.from $p.to) ('{0}|{1}|{2}' -f (Format-DbAmount $p.income), (Format-DbAmount $p.expense), (Format-DbAmount $p.netProfit)) "week $($p.from)" }
    }
    if ($dbTodayDate.Month -ge 4) {
        $from = Format-DbDate ([datetime]::new($dbYear, $dbTodayDate.Month - 3, 15))
        $p = Get-DbDashboard $from $dbToday
        $first = @($p.profitTrend.points)[0]
        Assert-True (-not $first.wholePeriod -and $first.from -eq $from) "first period cut ($($first | ConvertTo-Json -Compress))"
        foreach ($x in @($p.profitTrend.points)) { Assert-Equal (Get-DbProfit $x.from $x.to) ('{0}|{1}|{2}' -f (Format-DbAmount $x.income), (Format-DbAmount $x.expense), (Format-DbAmount $x.netProfit)) "period point $($x.label)" }
    }
}

if ($IncludeOutageTests) {
    Invoke-TestCase 'DB-08' 'Outage: with the Engine and Workflow stopped the dashboard still answers from the reporting store (200, meta present)' {
        $engineProject = Join-Path $NexoraApiRoot 'src\Services\AccountingEngine\Nexora.AccountingEngine.Api'
        $workflowProject = Join-Path $NexoraApiRoot 'src\Services\Workflow\Nexora.Workflow.Api'
        Stop-TestService $script:engineService
        Stop-TestService $script:workflowService
        Wait-Until { -not (Test-NexoraPortInUse 7161) -and -not (Test-NexoraPortInUse 7162) -and -not (Test-NexoraPortInUse 7171) -and -not (Test-NexoraPortInUse 7172) } 60 'Engine and Workflow ports released'
        try {
            $d = Get-DbDashboard $dbFrom $dbToday
            Assert-True ($null -ne $d.meta -and $null -ne $d.cash -and $null -ne $d.profitTrend) 'dashboard answers'
        }
        finally {
            $script:engineService = Start-TestService 'engine-db08' $engineProject 7161 $testRetries
            $script:workflowService = Start-TestService 'workflow-db08' $workflowProject 7171 $testRetries
            Wait-Until { (Invoke-Api GET "$EngineUrl/health/ready" -NoAuth).Code -eq 200 } 90 'Engine readiness'
            Wait-Until { (Invoke-Api GET "$WorkflowUrl/health/ready" -NoAuth).Code -eq 200 } 90 'Workflow readiness'
        }
    }
}
