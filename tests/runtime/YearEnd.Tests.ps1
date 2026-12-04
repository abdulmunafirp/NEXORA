<#
.SYNOPSIS
    Year-end close runtime tests (Phase 2B, Sprint 12 C9). Dot-sourced by Invoke-RuntimeTests.ps1.

.DESCRIPTION
    YE-00..YE-10 (YearEndClosing.md, exits X3 / X9 / X10): schema and catalogue; the checklist lists failing items and a
    close with failing items is refused (409 year.close_precondition), also with period 11 still open; the close saga
    (Open -> Closing -> Closed) posts CL-FY2026-000001 as system:year-close into the soft-closed last period: income and
    expense accounts end with a zero year balance per branch, Retained Earnings holds the result per branch, period 12
    is Closed; the opening check of FY2027 matches the snapshot and the trial balance balances; after the close period
    changes, a manual reversal of the closing journal and removing the Retained Earnings flag are refused; re-open
    (reason >= 10 characters, latest closed year only) reverses the closing journal, supersedes the snapshot and leaves
    the year Open; closing again gives CL-FY2026-000002; permissions (viewer 403) and audit.
    YE-08: a close the Engine refuses (an income account no longer postable, set by SQL on the test company only)
    returns the year to Open; YE-09 closes again. YE-10 (with -IncludeOutageTests): with the Engine stopped a re-open
    leaves the year Closing and its periods cannot change (409 year.closing_in_progress) until the Engine is back.

    Each run creates its own company (USD) with branch B1, applies the standard chart (1112 Bank, 3200 Retained earnings,
    4100 Sales revenue, 6100 Salaries) and FY2026; postings: Jan company sales 1000, Mar B1 sales 500, Jun company
    salaries 300, Jun B1 salaries 200 (result: company 700, B1 300).
    Test users sign in with a PasswordHasher V3 hash written by SQL; passwords stay in variables and are never printed.

    Author: admin@nexroa.com
    Copyright: (c) 2026 NEXORA
#>

$yeTag = [guid]::NewGuid().ToString('N').Substring(0, 6)
$ye = @{}
$yeDb = 'nexora_acct_engine'
$yeYears = "$GatewayUrl/api/v1/accounts/years"
$yeJournals = "$GatewayUrl/api/v1/accounts/journals"
$yeChart = "$GatewayUrl/api/v1/accounts/chart/accounts"
$yePermissions = @('accounts.year.view', 'accounts.year.create', 'accounts.year.close', 'accounts.year.reopen', 'accounts.period.open', 'accounts.period.close', 'accounts.period.reopen',
    'accounts.coa.view', 'accounts.coa.edit', 'accounts.journal.view', 'accounts.journal.create', 'accounts.journal.submit', 'accounts.journal.post', 'accounts.journal.reverse',
    'accounts.trial-balance.view', 'accounts.ledger.view')

function Get-YeScalar([string] $Sql) { Get-SqlScalar $Sql $yeDb }
function Get-YeConfig([string] $Sql) { Get-SqlScalar $Sql 'nexora_acct_config' }

function New-YeUser([string] $Name, [string[]] $Permissions) {
    $username = "rt.$yeTag.$Name"
    $r = Invoke-Api POST "$UserAdminUrl/api/v1/users" (@{ username = $username; email = "$username@rt.nexora.local"; firstName = 'RT'; lastName = $Name; organizationIds = @($ye.Company); defaultOrganizationId = $ye.Company } | ConvertTo-Json -Compress)
    Assert-Equal 201 $r.Code "create $username ($($r.Body))"
    $id = $r.Json.data.id
    Wait-Until { (Get-SqlScalar "select identity_status from useradmin.users where id = '$id';" 'nexora_useradmin') -eq 'Provisioned' } 60 "provisioning of $username"
    $role = (Invoke-Api POST "$UserAdminUrl/api/v1/roles" (@{ code = "RT_YE_$($yeTag)_$Name".ToUpper(); name = "RT year-end $yeTag $Name" } | ConvertTo-Json -Compress)).Json.data
    Assert-Equal 200 (Invoke-Api PUT "$UserAdminUrl/api/v1/roles/$($role.id)/permissions" (@{ permissionKeys = @($Permissions); rowVersion = $role.rowVersion } | ConvertTo-Json -Compress)).Code "permissions of $Name"
    Assert-Equal 200 (Invoke-Api PUT "$UserAdminUrl/api/v1/users/$id/roles" (@{ organizationId = $ye.Company; roleIds = @($role.id) } | ConvertTo-Json -Compress)).Code "role of $Name"
    $password = New-PolicyPassword
    Invoke-Sql "update identity.user_credentials set password_hash = '$(New-PasswordHashV3 $password)', must_change_password = false where user_id = '$id';" -Database 'nexora_identity' | Out-Null
    $login = Invoke-Login $username $password
    Assert-Equal 200 $login.Code "login of $username"
    [pscustomobject]@{ Id = $id; Username = $username; Token = $login.Json.data.accessToken }
}

function Invoke-YeAs($User, [string] $Method, [string] $Url, $Body = $null) {
    $json = if ($null -eq $Body) { $null } else { $Body | ConvertTo-Json -Compress -Depth 8 }
    Invoke-Api $Method $Url $json @{ Authorization = "Bearer $($User.Token)" } -NoAuth
}

function Assert-YeError($Response, [int] $Status, [string] $Code, [string] $What) {
    Assert-Equal $Status $Response.Code "$What status ($($Response.Body))"
    Assert-True (@($Response.Json.errors | ForEach-Object { $_.code }) -contains $Code) "$What error code $Code ($($Response.Body))"
}

function Get-YeAccount([string] $Code) { Get-YeConfig "select id from acctcfg.ledger_accounts where organization_id = '$($ye.Company)' and code = '$Code';" }

function Get-YeYear([string] $Code) { @((Invoke-YeAs $ye.Clerk GET $yeYears).Json.data | Where-Object code -eq $Code)[0] }

function Get-YePeriod([string] $Name) { @((Invoke-YeAs $ye.Clerk GET "$yeYears/$($ye.Fy2026)/periods").Json.data | Where-Object name -eq $Name)[0] }

function Invoke-YePeriod([string] $Name, [string] $Action, [string] $Reason = $null) {
    $p = Get-YePeriod $Name
    $body = @{ rowVersion = $p.rowVersion }
    if ($Reason) { $body.reason = $Reason }
    Invoke-YeAs $ye.Clerk POST "$GatewayUrl/api/v1/accounts/periods/$($p.id)/$Action" $body
}

# A posted two-line journal (debit / credit account, amount, date, branch of both lines).
function New-YePosted([string] $Debit, [string] $Credit, [decimal] $Amount, [string] $Date, [string] $Unit) {
    $lines = @([ordered]@{ ledgerAccountId = $Debit; organizationUnitId = $Unit; debit = $Amount; credit = 0; description = 'RT year-end' },
        [ordered]@{ ledgerAccountId = $Credit; organizationUnitId = $Unit; debit = 0; credit = $Amount; description = 'RT year-end' })
    $draft = Invoke-YeAs $ye.Clerk POST $yeJournals ([ordered]@{ journalDate = $Date; narration = "RT year-end $yeTag $Amount"; lines = $lines })
    Assert-Equal 201 $draft.Code "create draft ($($draft.Body))"
    Assert-Equal 200 (Invoke-YeAs $ye.Clerk POST "$yeJournals/$($draft.Json.data.id)/submit" @{ rowVersion = $draft.Json.data.rowVersion }).Code 'submit'
    Wait-Until { (Invoke-YeAs $ye.Clerk GET "$yeJournals/$($draft.Json.data.id)").Json.data.status -eq 'Approved' } 30 'approval'
    $post = Invoke-YeAs $ye.Clerk POST "$yeJournals/$($draft.Json.data.id)/post"
    Assert-Equal 200 $post.Code "post ($($post.Body))"
}

function Wait-YeYear([string] $Status) { Wait-Until { (Get-YeYear 'FY2026').status -eq $Status } 90 "FY2026 $Status" }

# Net (debit - credit) of an account per branch over FY2026's periods: "unit=net;unit=net" ordered by unit.
function Get-YeYearNet([string] $Account) {
    Get-YeScalar "select coalesce(string_agg(u || '=' || n, ';' order by u), '') from (select case when organization_unit_id = '$($ye.Company)' then 'C' else 'B1' end u, sum(debit_total - credit_total)::numeric(19,0) n from engine.account_balances where organization_id = '$($ye.Company)' and year_id = '$($ye.Fy2026)' and ledger_account_id = '$Account' group by organization_unit_id) x;"
}

# ---- Set-up --------------------------------------------------------------------------------------------------------
$yeTypes = @{}
foreach ($t in (Invoke-Api GET "$UserAdminUrl/api/v1/organization-unit-types").Json.data) { $yeTypes[$t.code] = $t.id }
$yeEnterprise = Get-SqlScalar "select id from useradmin.organization_units where parent_id is null;" 'nexora_useradmin'
$yeCreated = Invoke-Api POST "$UserAdminUrl/api/v1/organizations" (@{ typeId = $yeTypes['COMPANY']; parentId = $yeEnterprise; code = "RT-YE-$yeTag"; name = "RT year-end $yeTag"; baseCurrencyCode = 'USD' } | ConvertTo-Json -Compress)
$ye.Company = $yeCreated.Json.data.id

Write-Host "`n[YE] Year-end close" -ForegroundColor Cyan

Invoke-TestCase 'YE-00' 'Set-up: company with branch B1, standard chart, FY2026; a clerk with year, period, chart, journal and ledger permissions; a viewer with accounts.year.view; postings in two branches (result company 700, B1 300)' {
    Assert-True ([bool]$ye.Company) "company created ($($yeCreated.Body))"
    $ye.B1 = (Invoke-Api POST "$UserAdminUrl/api/v1/organizations" (@{ typeId = $yeTypes['BRANCH']; parentId = $ye.Company; code = "RT-YE-$yeTag-B1"; name = "RT year-end branch B1" } | ConvertTo-Json -Compress)).Json.data.id
    Assert-True ([bool]$ye.B1) 'branch B1 created'
    Wait-Until { (Get-YeScalar "select count(*) from engine.organizations where id = '$($ye.B1)';") -eq '1' } 60 'branch known to the Engine'
    $setup = New-YeUser 'setup' @('accounts.coa.apply-template', 'accounts.coa.view', 'accounts.year.view', 'accounts.year.create')
    Assert-Equal 200 (Invoke-YeAs $setup POST "$GatewayUrl/api/v1/accounts/chart/apply-template" @{ templateCode = 'STANDARD-IFRS' }).Code 'chart applied'
    $ye.Fy2026 = (Invoke-YeAs $setup POST $yeYears @{ code = 'FY2026'; startDate = '2026-01-01' }).Json.data.id
    Assert-True ([bool]$ye.Fy2026) 'FY2026 created'
    foreach ($a in @(@('Bank', '1112'), @('Retained', '3200'), @('Sales', '4100'), @('Salaries', '6100'))) { $ye[$a[0]] = Get-YeAccount $a[1] }
    $ye.Clerk = New-YeUser 'clerk' $yePermissions
    $ye.Viewer = New-YeUser 'viewer' @('accounts.year.view', 'accounts.trial-balance.view')
    foreach ($p in 'Mar 2026', 'Jun 2026') { Assert-Equal 200 (Invoke-YePeriod $p 'open').Code "open $p" }
    New-YePosted $ye.Bank $ye.Sales 1000 '2026-01-15' $ye.Company
    New-YePosted $ye.Bank $ye.Sales 500 '2026-03-10' $ye.B1
    New-YePosted $ye.Salaries $ye.Bank 300 '2026-06-20' $ye.Company
    New-YePosted $ye.Salaries $ye.Bank 200 '2026-06-21' $ye.B1
    Assert-Equal 'B1=-500;C=-1000' (Get-YeYearNet $ye.Sales) 'sales per branch'
}

Invoke-TestCase 'YE-01' 'Schema and catalogue: financial_years close columns and status Closing; year_close_requests and year_opening_balances with ux_year_opening_balances_current; permissions accounts.year.close / reopen' {
    Assert-Equal '6' (Get-YeConfig "select count(*) from information_schema.columns where table_schema = 'acctcfg' and table_name = 'financial_years' and column_name in ('closing_journal_id','closing_journal_number','pending_request_id','closed_at','closed_by','reopen_reason');") 'year close columns'
    Assert-True ((Get-YeConfig "select pg_get_constraintdef(oid) from pg_constraint where conname = 'ck_financial_years_status';") -match 'Closing') 'status Closing allowed'
    Assert-Equal '2' (Get-YeScalar "select count(*) from information_schema.tables where table_schema = 'engine' and table_name in ('year_close_requests','year_opening_balances');") 'engine tables'
    Assert-Equal '1' (Get-YeScalar "select count(*) from pg_indexes where schemaname = 'engine' and indexname = 'ux_year_opening_balances_current';") 'current snapshot index'
    Assert-Equal '2' (Get-SqlScalar "select count(*) from useradmin.permissions where key in ('accounts.year.close','accounts.year.reopen') and active;" 'nexora_useradmin') 'permissions registered'
}

Invoke-TestCase 'YE-02' 'Checklist lists failing items (periods, next year, Retained Earnings flag); close refused 409 year.close_precondition; the viewer cannot close (403)' {
    $year = Get-YeYear 'FY2026'
    $c = (Invoke-YeAs $ye.Viewer GET "$yeYears/$($ye.Fy2026)/close-checklist").Json.data
    Assert-Equal 'False' "$($c.canClose)" 'cannot close yet'
    $failing = (@($c.items | Where-Object { -not $_.passed } | ForEach-Object { $_.key }) | Sort-Object) -join ','
    Assert-Equal 'next_year,periods,retained_earnings' $failing 'failing items'
    Assert-YeError (Invoke-YeAs $ye.Clerk POST "$yeYears/$($ye.Fy2026)/close" @{ rowVersion = $year.rowVersion }) 409 'year.close_precondition' 'close with failing items'
    Assert-Equal 403 (Invoke-YeAs $ye.Viewer POST "$yeYears/$($ye.Fy2026)/close" @{ rowVersion = $year.rowVersion }).Code 'viewer cannot close'
}

Invoke-TestCase 'YE-03' 'Preparation: Retained Earnings flagged, FY2027 created, periods 1-10 closed; with period 11 open the close is refused (409); then period 11 closed and period 12 soft-closed: the checklist passes' {
    $a = (Invoke-YeAs $ye.Clerk GET "$yeChart/$($ye.Retained)").Json.data
    $fields = [ordered]@{ groupId = $a.groupId; code = $a.code; name = $a.name; description = $a.description; isContra = $a.isContra; statementClassificationCode = $a.statementClassificationCode
        cashFlowCategory = $a.cashFlowCategory; isPostingAllowed = $a.isPostingAllowed; controlKind = $a.controlKind; sortOrder = $a.sortOrder; isRetainedEarnings = $true }
    Assert-Equal 200 (Invoke-YeAs $ye.Clerk PUT "$yeChart/$($ye.Retained)" @{ account = $fields; rowVersion = $a.rowVersion }).Code 'Retained Earnings flagged'
    $ye.Fy2027 = (Invoke-YeAs $ye.Clerk POST $yeYears @{ code = 'FY2027'; startDate = '2027-01-01' }).Json.data.id
    Assert-True ([bool]$ye.Fy2027) 'FY2027 created'
    foreach ($m in 1..12) {
        $name = (Get-Date -Year 2026 -Month $m -Day 1).ToString('MMM yyyy', [Globalization.CultureInfo]::InvariantCulture)
        if ((Get-YePeriod $name).status -eq 'Future') { Assert-Equal 200 (Invoke-YePeriod $name 'open').Code "open $name" }
        Assert-Equal 200 (Invoke-YePeriod $name 'soft-close').Code "soft-close $name"
        if ($m -le 10) { Assert-Equal 200 (Invoke-YePeriod $name 'close').Code "close $name" }
    }
    Assert-YeError (Invoke-YeAs $ye.Clerk POST "$yeYears/$($ye.Fy2026)/close" @{ rowVersion = (Get-YeYear 'FY2026').rowVersion }) 409 'year.close_precondition' 'close with period 11 not closed'
    Assert-Equal 200 (Invoke-YePeriod 'Nov 2026' 'close').Code 'close Nov 2026'
    $c = (Invoke-YeAs $ye.Clerk GET "$yeYears/$($ye.Fy2026)/close-checklist").Json.data
    Assert-Equal 'True' "$($c.canClose)" "checklist passes ($((@($c.items | Where-Object { -not $_.passed } | ForEach-Object { $_.message })) -join ' | '))"
}

Invoke-TestCase 'YE-04' 'Close (X3): Closing -> Closed; CL-FY2026-000001 by system:year-close in Dec 2026; income / expense zero per branch; Retained Earnings holds 700 (company) and 300 (B1); period 12 Closed; audited' {
    $r = Invoke-YeAs $ye.Clerk POST "$yeYears/$($ye.Fy2026)/close" @{ rowVersion = (Get-YeYear 'FY2026').rowVersion }
    Assert-Equal 200 $r.Code "close requested ($($r.Body))"
    Assert-True ($r.Json.data.status -in 'Closing', 'Closed') 'status after the request'
    Wait-YeYear 'Closed'
    $year = Get-YeYear 'FY2026'
    Assert-Equal 'CL-FY2026-000001' $year.closingJournalNumber 'closing journal number on the year'
    $ye.Closing1 = $year.closingJournalId
    Assert-Equal 'Closing|Posted|system:year-close|2026-12-31' (Get-YeScalar "select journal_type||'|'||status||'|'||created_by||'|'||journal_date from engine.journals where id = '$($ye.Closing1)';") 'closing journal'
    Assert-Equal 'B1=0;C=0' (Get-YeYearNet $ye.Sales) 'sales zero per branch'
    Assert-Equal 'B1=0;C=0' (Get-YeYearNet $ye.Salaries) 'salaries zero per branch'
    Assert-Equal 'B1=-300;C=-700' (Get-YeYearNet $ye.Retained) 'retained earnings per branch'
    Assert-Equal 'Closed' (Get-YePeriod 'Dec 2026').status 'period 12 Closed'
    foreach ($action in 'accounts.year.close-requested', 'accounts.year.closed') {
        Wait-Until { (Get-SqlScalar "select count(*) from audit.audit_records where action = '$action' and entity_id = '$($ye.Fy2026)';" 'nexora_audit') -ge '1' } 30 "$action audited"
    }
}

Invoke-TestCase 'YE-05' 'Opening of FY2027 (P2B-Q12): no carry-forward journal; the opening check matches the snapshot; the trial balance as of 2026-12-31 balances' {
    Assert-Equal '0' (Get-YeScalar "select count(*) from engine.journals where organization_id = '$($ye.Company)' and journal_date >= '2027-01-01';") 'no journal in FY2027'
    $check = Invoke-YeAs $ye.Viewer GET "$GatewayUrl/api/v1/accounts/trial-balance/opening-check?yearId=$($ye.Fy2027)"
    Assert-Equal 200 $check.Code "opening check ($($check.Body))"
    Assert-Equal 'True|2026-12-31' "$($check.Json.data.matches)|$($check.Json.data.asOfDate)" 'snapshot matches'
    Assert-Equal '4' (Get-YeScalar "select count(*) from engine.year_opening_balances where organization_id = '$($ye.Company)' and year_id = '$($ye.Fy2027)' and superseded_at is null;") 'bank and retained earnings per branch'
    Assert-Equal 'True' "$((Invoke-YeAs $ye.Viewer GET "$GatewayUrl/api/v1/accounts/trial-balance?asOf=2026-12-31").Json.data.balanced)" 'trial balance balances'
}

Invoke-TestCase 'YE-06' 'After the close: period changes refused (409 year.closed), the closing journal cannot be reversed by hand (409), the Retained Earnings flag cannot be removed (409 coa.flag_in_use)' {
    Assert-YeError (Invoke-YePeriod 'Dec 2026' 'reopen' 'RT reopen December') 409 'year.closed' 're-open a period of a closed year'
    $j = (Invoke-YeAs $ye.Clerk GET "$yeJournals/$($ye.Closing1)").Json.data
    Assert-YeError (Invoke-YeAs $ye.Clerk POST "$yeJournals/$($ye.Closing1)/reverse" @{ rowVersion = $j.rowVersion }) 409 'journal.closing_not_reversible' 'manual reversal'
    $a = (Invoke-YeAs $ye.Clerk GET "$yeChart/$($ye.Retained)").Json.data
    $fields = [ordered]@{ groupId = $a.groupId; code = $a.code; name = $a.name; description = $a.description; isContra = $a.isContra; statementClassificationCode = $a.statementClassificationCode
        cashFlowCategory = $a.cashFlowCategory; isPostingAllowed = $a.isPostingAllowed; controlKind = $a.controlKind; sortOrder = $a.sortOrder; isRetainedEarnings = $false }
    Assert-YeError (Invoke-YeAs $ye.Clerk PUT "$yeChart/$($ye.Retained)" @{ account = $fields; rowVersion = $a.rowVersion }) 409 'coa.flag_in_use' 'remove the Retained Earnings flag'
}

Invoke-TestCase 'YE-07' 'Re-open: reason of 10+ characters (400), viewer 403; the closing journal is reversed in Dec 2026, the snapshot superseded, period 12 SoftClosed, the year Open; audited' {
    $year = Get-YeYear 'FY2026'
    Assert-YeError (Invoke-YeAs $ye.Clerk POST "$yeYears/$($ye.Fy2026)/reopen" @{ rowVersion = $year.rowVersion; reason = 'short' }) 400 'year.reason_required' 'short reason'
    Assert-Equal 403 (Invoke-YeAs $ye.Viewer POST "$yeYears/$($ye.Fy2026)/reopen" @{ rowVersion = $year.rowVersion; reason = 'RT viewer tries to re-open' }).Code 'viewer cannot re-open'
    Assert-Equal 200 (Invoke-YeAs $ye.Clerk POST "$yeYears/$($ye.Fy2026)/reopen" @{ rowVersion = $year.rowVersion; reason = 'RT late supplier invoice found' }).Code 're-open requested'
    Wait-YeYear 'Open'
    Assert-Equal 'Reversed|Posted|2026-12-31' (Get-YeScalar "select o.status||'|'||r.status||'|'||r.journal_date from engine.journals o join engine.journals r on r.id = o.reversed_by_journal_id where o.id = '$($ye.Closing1)';") 'closing journal reversed'
    Assert-Equal 'B1=-500;C=-1000' (Get-YeYearNet $ye.Sales) 'sales restored'
    Assert-Equal '0' (Get-YeScalar "select count(*) from engine.year_opening_balances where organization_id = '$($ye.Company)' and year_id = '$($ye.Fy2027)' and superseded_at is null;") 'snapshot superseded'
    Assert-Equal 'SoftClosed' (Get-YePeriod 'Dec 2026').status 'period 12 SoftClosed'
    Wait-Until { (Get-SqlScalar "select count(*) from audit.audit_records where action = 'accounts.year.reopened' and entity_id = '$($ye.Fy2026)';" 'nexora_audit') -eq '1' } 30 're-open audited'
}

Invoke-TestCase 'YE-08' 'Failed close: an income account the Engine can no longer post to makes the Engine refuse; the year returns to Open (audited accounts.year.close-failed), nothing posted, no number used' {
    Invoke-Sql "update acctcfg.ledger_accounts set is_posting_allowed = false where id = '$($ye.Sales)';" -Database 'nexora_acct_config' | Out-Null
    try {
        $r = Invoke-YeAs $ye.Clerk POST "$yeYears/$($ye.Fy2026)/close" @{ rowVersion = (Get-YeYear 'FY2026').rowVersion }
        Assert-Equal 200 $r.Code "close requested ($($r.Body))"
        Wait-Until { (Get-SqlScalar "select count(*) from audit.audit_records where action = 'accounts.year.close-failed' and entity_id = '$($ye.Fy2026)';" 'nexora_audit') -eq '1' } 60 'failure audited'
        Wait-YeYear 'Open'
        Assert-Equal '1' (Get-YeScalar "select count(*) from engine.journals where organization_id = '$($ye.Company)' and journal_type = 'Closing';") 'no new closing journal'
        Assert-Equal 'Failed|year.posting_refused' (Get-YeScalar "select outcome||'|'||reason_code from engine.year_close_requests where organization_id = '$($ye.Company)' and kind = 'Close' order by processed_at desc limit 1;") 'failure recorded'
    }
    finally {
        Invoke-Sql "update acctcfg.ledger_accounts set is_posting_allowed = true where id = '$($ye.Sales)';" -Database 'nexora_acct_config' | Out-Null
    }
}

Invoke-TestCase 'YE-09' 'Close again after the re-open: CL-FY2026-000002, the year Closed, Retained Earnings per branch, the opening check matches the new snapshot' {
    Assert-Equal 200 (Invoke-YeAs $ye.Clerk POST "$yeYears/$($ye.Fy2026)/close" @{ rowVersion = (Get-YeYear 'FY2026').rowVersion }).Code 'close requested'
    Wait-YeYear 'Closed'
    Assert-Equal 'CL-FY2026-000002' (Get-YeYear 'FY2026').closingJournalNumber 'second closing journal'
    Assert-Equal 'B1=-300;C=-700' (Get-YeYearNet $ye.Retained) 'retained earnings per branch'
    Assert-Equal 'True' "$((Invoke-YeAs $ye.Viewer GET "$GatewayUrl/api/v1/accounts/trial-balance/opening-check?yearId=$($ye.Fy2027)").Json.data.matches)" 'opening check matches'
}

if ($IncludeOutageTests) {
    Invoke-TestCase 'YE-10' 'Outage: with the Engine stopped a re-open leaves the year Closing and its periods cannot change (409 year.closing_in_progress); after the restart the re-open completes' {
        $engineProject = Join-Path $NexoraApiRoot 'src\Services\AccountingEngine\Nexora.AccountingEngine.Api'
        $stopped = $false
        try {
            Stop-TestService $script:engineService
            $stopped = $true
            Wait-Until { -not (Test-NexoraPortInUse 7162) } 30 'Engine stopped'
            Assert-Equal 200 (Invoke-YeAs $ye.Clerk POST "$yeYears/$($ye.Fy2026)/reopen" @{ rowVersion = (Get-YeYear 'FY2026').rowVersion; reason = 'RT re-open during an outage' }).Code 're-open requested'
            Assert-Equal 'Closing' (Get-YeYear 'FY2026').status 'year Closing'
            Assert-YeError (Invoke-YePeriod 'Dec 2026' 'open') 409 'year.closing_in_progress' 'period change while closing'
            $script:engineService = Start-TestService 'engine' $engineProject 7161 $testRetries
            $stopped = $false
            Wait-YeYear 'Open'
            Assert-Equal 'Reversed' (Get-YeScalar "select status from engine.journals where organization_id = '$($ye.Company)' and number = 'CL-FY2026-000002';") 'second closing journal reversed'
        }
        finally {
            if ($stopped) { $script:engineService = Start-TestService 'engine' $engineProject 7161 $testRetries }
            Wait-Until { (Invoke-Api GET "$EngineUrl/health/ready" -NoAuth).Code -eq 200 } 90 'Engine readiness'
        }
    }
}