<#
.SYNOPSIS
    General ledger and trial balance runtime tests (Phase 2A, Sprint 9 C10). Dot-sourced by Invoke-RuntimeTests.ps1.

.DESCRIPTION
    GL-00..GL-09 (PostingEngine.md §2, Phase2A_Sprint9_Plan.md C10): ledger opening / lines / closing with a running
    balance that continues across pages, the opening of a range starting inside a period (partial period from the GL
    rows), trial balance as of a date (balanced, equal to sum  GL rows per account), per period (opening + movement =
    closing), group level equal to its accounts, verify without differences, branch data scope (X9), audited exports,
    validation and permissions.

    Each run creates its own company (USD) with two branches, the standard chart and FY2026 (January and February Open)
    and posts five journals and one reversal. Expected Cash (1111): +1000 -100 -200 -300 -400 +100 = 100 Dr.

    Author: admin@nexroa.com
    Copyright: (c) 2026 NEXORA
#>

$glTag = [guid]::NewGuid().ToString('N').Substring(0, 6)
$gl = @{}
$glJournals = "$GatewayUrl/api/v1/accounts/journals"
$glLedger = "$GatewayUrl/api/v1/accounts/ledger"
$glTb = "$GatewayUrl/api/v1/accounts/trial-balance"
$glReportPermissions = @('accounts.ledger.view', 'accounts.ledger.export', 'accounts.trial-balance.view', 'accounts.trial-balance.export', 'accounts.journal.view')

function New-GlUser([string] $Name, [string[]] $Permissions) {
    $username = "rt.$glTag.$Name"
    $r = Invoke-Api POST "$UserAdminUrl/api/v1/users" (@{ username = $username; email = "$username@rt.nexora.local"; firstName = 'RT'; lastName = $Name; organizationIds = @($gl.Company); defaultOrganizationId = $gl.Company } | ConvertTo-Json -Compress)
    Assert-Equal 201 $r.Code "create $username ($($r.Body))"
    $id = $r.Json.data.id
    Wait-Until { (Get-SqlScalar "select identity_status from useradmin.users where id = '$id';" 'nexora_useradmin') -eq 'Provisioned' } 30 "provisioning of $username"
    $role = (Invoke-Api POST "$UserAdminUrl/api/v1/roles" (@{ code = "RT_GL_$($glTag)_$Name".ToUpper(); name = "RT ledger $glTag $Name" } | ConvertTo-Json -Compress)).Json.data
    Assert-Equal 200 (Invoke-Api PUT "$UserAdminUrl/api/v1/roles/$($role.id)/permissions" (@{ permissionKeys = @($Permissions); rowVersion = $role.rowVersion } | ConvertTo-Json -Compress)).Code "permissions of $Name"
    Assert-Equal 200 (Invoke-Api PUT "$UserAdminUrl/api/v1/users/$id/roles" (@{ organizationId = $gl.Company; roleIds = @($role.id) } | ConvertTo-Json -Compress)).Code "role of $Name"
    $password = New-PolicyPassword
    Invoke-Sql "update identity.user_credentials set password_hash = '$(New-PasswordHashV3 $password)', must_change_password = false where user_id = '$id';" -Database 'nexora_identity' | Out-Null
    $login = Invoke-Login $username $password
    Assert-Equal 200 $login.Code "login of $username"
    [pscustomobject]@{ Id = $id; Username = $username; Token = $login.Json.data.accessToken }
}

function Invoke-GlAs($User, [string] $Method, [string] $Url, $Body = $null, [hashtable] $Extra = @{}) {
    $headers = @{ Authorization = "Bearer $($User.Token)" }
    foreach ($k in $Extra.Keys) { $headers[$k] = $Extra[$k] }
    $json = if ($null -eq $Body) { $null } else { $Body | ConvertTo-Json -Compress -Depth 8 }
    Invoke-Api $Method $Url $json $headers -NoAuth
}

function Get-GlAccount([string] $Code) { Get-SqlScalar "select id from acctcfg.ledger_accounts where organization_id = '$($gl.Company)' and code = '$Code';" 'nexora_acct_config' }

# Creates, submits (auto-approved: no rules), and posts a journal; returns its id.
function Publish-GlJournal([string] $Date, [string] $Debit, [string] $Credit, [decimal] $Amount, [string] $Unit = $null) {
    $body = [ordered]@{ journalDate = $Date; narration = "RT ledger $glTag $Amount"; lines = @(
            [ordered]@{ ledgerAccountId = $Debit; debit = $Amount; credit = 0; description = 'RT debit' },
            [ordered]@{ ledgerAccountId = $Credit; debit = 0; credit = $Amount; description = 'RT credit' }) }
    if ($Unit) { $body.organizationUnitId = $Unit }
    $draft = Invoke-GlAs $gl.Clerk POST $glJournals $body
    Assert-Equal 201 $draft.Code "create draft ($($draft.Body))"
    $id = $draft.Json.data.id
    Assert-Equal 200 (Invoke-GlAs $gl.Clerk POST "$glJournals/$id/submit" @{ rowVersion = $draft.Json.data.rowVersion }).Code 'submit'
    Wait-Until { (Invoke-GlAs $gl.Clerk GET "$glJournals/$id").Json.data.status -eq 'Approved' } 30 "approval of $id"
    $post = Invoke-GlAs $gl.Clerk POST "$glJournals/$id/post"
    Assert-Equal 'Posted' $post.Json.data.status "post ($($post.Body))"
    return $id
}

function Get-GlLedger($User, [string] $Account, [string] $From, [string] $To, [int] $Page = 1, [int] $Size = 50, [string] $Unit = $null) {
    $url = "$glLedger`?accountId=$Account&from=$From&to=$To&pageNumber=$Page&pageSize=$Size"
    if ($Unit) { $url += "&unitId=$Unit" }
    Invoke-GlAs $User GET $url
}

# ---- Set-up ---------------------------------------------------------------------------------------------------------
$glTypes = @{}
foreach ($t in (Invoke-Api GET "$UserAdminUrl/api/v1/organization-unit-types").Json.data) { $glTypes[$t.code] = $t.id }
$glEnterprise = Get-SqlScalar "select id from useradmin.organization_units where parent_id is null;" 'nexora_useradmin'
$glCreated = Invoke-Api POST "$UserAdminUrl/api/v1/organizations" (@{ typeId = $glTypes['COMPANY']; parentId = $glEnterprise; code = "RT-GL-$glTag"; name = "RT ledger $glTag"; baseCurrencyCode = 'USD' } | ConvertTo-Json -Compress)
$gl.Company = $glCreated.Json.data.id
foreach ($b in 'B1', 'B2') {
    $gl[$b] = (Invoke-Api POST "$UserAdminUrl/api/v1/organizations" (@{ typeId = $glTypes['BRANCH']; parentId = $gl.Company; code = "RT-GL-$glTag-$b"; name = "RT ledger branch $b" } | ConvertTo-Json -Compress)).Json.data.id
}

Write-Host "`n[GL] General ledger and trial balance" -ForegroundColor Cyan

Invoke-TestCase 'GL-00' 'Set-up: company with two branches, chart, FY2026 (January and February Open); five posted journals and one reversal' {
    Assert-True ([bool]$gl.Company -and [bool]$gl.B1 -and [bool]$gl.B2) "company and branches ($($glCreated.Body))"
    $setup = New-GlUser 'setup' @('accounts.coa.apply-template', 'accounts.coa.view', 'accounts.year.view', 'accounts.year.create')
    Assert-Equal 200 (Invoke-GlAs $setup POST "$GatewayUrl/api/v1/accounts/chart/apply-template" @{ templateCode = 'STANDARD-IFRS' }).Code 'chart applied'
    Assert-Equal 201 (Invoke-GlAs $setup POST "$GatewayUrl/api/v1/accounts/years" @{ code = 'FY2026'; startDate = '2026-01-01' }).Code 'FY2026 created'
    Invoke-Sql "update acctcfg.financial_periods set status = 'Open' where organization_id = '$($gl.Company)' and name = 'Feb 2026';" -Database 'nexora_acct_config' | Out-Null
    $gl.Cash = Get-GlAccount '1111'; $gl.Salaries = Get-GlAccount '6100'; $gl.Rent = Get-GlAccount '6200'; $gl.Sales = Get-GlAccount '4100'
    $gl.Clerk = New-GlUser 'clerk' (@('accounts.journal.create', 'accounts.journal.edit', 'accounts.journal.submit', 'accounts.journal.post', 'accounts.journal.reverse') + $glReportPermissions)
    $gl.J1 = Publish-GlJournal '2026-01-05' $gl.Salaries $gl.Cash 100
    $gl.J2 = Publish-GlJournal '2026-01-15' $gl.Rent $gl.Cash 200 $gl.B1
    $gl.J3 = Publish-GlJournal '2026-01-25' $gl.Salaries $gl.Cash 300 $gl.B2
    $gl.J4 = Publish-GlJournal '2026-02-10' $gl.Salaries $gl.Cash 400
    $gl.J5 = Publish-GlJournal '2026-01-20' $gl.Cash $gl.Sales 1000
    $j1 = (Invoke-GlAs $gl.Clerk GET "$glJournals/$($gl.J1)").Json.data
    Assert-Equal 200 (Invoke-GlAs $gl.Clerk POST "$glJournals/$($gl.J1)/reverse" @{ rowVersion = $j1.rowVersion }).Code 'reverse J1 (dated 2026-01-05)'
}

Invoke-TestCase 'GL-01' 'Ledger: opening 0, six Cash lines, running balance continues across pages of two, closing 100 Dr = opening + debit - credit' {
    $first = (Get-GlLedger $gl.Clerk $gl.Cash '2026-01-01' '2026-02-28' 1 2).Json.data
    Assert-Equal "0|6|1100|1000|100|1111" "$([double]$first.openingBalance)|$($first.lines.totalCount)|$([double]$first.totalDebit)|$([double]$first.totalCredit)|$([double]$first.closingBalance)|$($first.account.code)" 'totals of the range'
    $lines = @()
    foreach ($page in 1..3) { $lines += @((Get-GlLedger $gl.Clerk $gl.Cash '2026-01-01' '2026-02-28' $page 2).Json.data.lines.items) }
    Assert-Equal 6 $lines.Count 'every line once over three pages'
    $running = 0.0
    foreach ($line in $lines) {
        $running += [double]$line.debit - [double]$line.credit
        Assert-Equal $running ([double]$line.runningBalance) "running balance after $($line.journalNumber) line $($line.lineNo)"
    }
    Assert-Equal 100 $running 'last running balance = closing'
    Assert-Equal '2026-01-05,2026-01-05,2026-01-15,2026-01-20,2026-01-25,2026-02-10' (($lines | ForEach-Object postingDate) -join ',') 'ledger order by date'
}

Invoke-TestCase 'GL-02' 'Ledger range starting inside a period: the opening takes the partial period from the GL rows (200 Cr on 16 January)' {
    $l = (Get-GlLedger $gl.Clerk $gl.Cash '2026-01-16' '2026-02-28').Json.data
    Assert-Equal '-200|3|100' "$([double]$l.openingBalance)|$($l.lines.totalCount)|$([double]$l.closingBalance)" 'opening, lines after the 15th, closing'
}

Invoke-TestCase 'GL-03' 'Trial balance as of 28 February: balanced, every account equal to sum  of its GL rows' {
    $tb = (Invoke-GlAs $gl.Clerk GET "$glTb`?asOf=2026-02-28").Json.data
    Assert-Equal 'True|False|asOf' "$($tb.balanced)|$($tb.branchFiltered)|$($tb.mode)" 'balanced company trial balance'
    Assert-Equal ([double]$tb.totals.closingDebit) ([double]$tb.totals.closingCredit) 'sum  Dr = sum  Cr'
    $expected = @{}
    foreach ($row in @(Invoke-Sql "select ledger_account_id||'|'||sum(base_debit - base_credit) from engine.gl_entries where organization_id = '$($gl.Company)' group by ledger_account_id;" -Scalar -Database 'nexora_acct_engine')) {
        $parts = "$row".Trim() -split '\|'; if ($parts.Count -eq 2) { $expected[$parts[0]] = [double]$parts[1] }
    }
    Assert-Equal $expected.Count @($tb.rows).Count 'one row per account with postings'
    foreach ($row in $tb.rows) { Assert-Equal $expected[$row.id] ([double]$row.closingDebit - [double]$row.closingCredit) "account $($row.code)" }
    Assert-Equal 'EXPENSE' @($tb.rows)[-1].accountTypeCode 'ordered by type (expenses last)'
}

Invoke-TestCase 'GL-04' 'Trial balance for February: opening + movement = closing per account; movement debit total 400' {
    $feb = Get-SqlScalar "select id from acctcfg.financial_periods where organization_id = '$($gl.Company)' and name = 'Feb 2026';" 'nexora_acct_config'
    $tb = (Invoke-GlAs $gl.Clerk GET "$glTb`?periodId=$feb").Json.data
    Assert-Equal "period|Feb 2026|True|400" "$($tb.mode)|$($tb.periodName)|$($tb.balanced)|$([double]$tb.totals.periodDebit)" 'period trial balance'
    foreach ($row in $tb.rows) {
        $open = [double]$row.openingDebit - [double]$row.openingCredit
        Assert-Equal ($open + [double]$row.periodDebit - [double]$row.periodCredit) ([double]$row.closingDebit - [double]$row.closingCredit) "opening + movement = closing for $($row.code)"
    }
}

Invoke-TestCase 'GL-05' 'Group level 1: group rows, totals equal to the account level; zero rows on request list every account' {
    $accounts = (Invoke-GlAs $gl.Clerk GET "$glTb`?asOf=2026-02-28").Json.data
    $groups = (Invoke-GlAs $gl.Clerk GET "$glTb`?asOf=2026-02-28&level=group:1").Json.data
    Assert-True (@($groups.rows | Where-Object { -not $_.isGroup }).Count -eq 0) 'only group rows'
    Assert-Equal "$([double]$accounts.totals.closingDebit)|$([double]$accounts.totals.closingCredit)" "$([double]$groups.totals.closingDebit)|$([double]$groups.totals.closingCredit)" 'same totals'
    $all = (Invoke-GlAs $gl.Clerk GET "$glTb`?asOf=2026-02-28&includeZero=true").Json.data
    Assert-Equal (Get-SqlScalar "select count(*) from acctcfg.ledger_accounts where organization_id = '$($gl.Company)';" 'nexora_acct_config') "$(@($all.rows).Count)" 'every account with zero rows'
}

Invoke-TestCase 'GL-06' 'Verify: balances recomputed from the GL rows show no difference' {
    $v = (Invoke-GlAs $gl.Clerk GET "$glTb/verify").Json.data
    Assert-Equal 'True|0' "$($v.consistent)|$(@($v.differences).Count)" "verify ($($v | ConvertTo-Json -Compress -Depth 5))"
    Assert-True ([int]$v.checkedRows -gt 0) 'balance rows checked'
}

Invoke-TestCase 'GL-07' 'Branch scope (X9): a user limited to B1 sees only B1 rows in ledger and trial balance; the branch view is flagged' {
    $branch = New-GlUser 'branch' $glReportPermissions
    $scope = Invoke-Api PUT "$UserAdminUrl/api/v1/users/$($branch.Id)/data-scopes?organizationId=$($gl.Company)" (@{ scopes = @(@{ scopeType = 'Unit'; unitId = $gl.B1; includeDescendants = $true }) } | ConvertTo-Json -Compress -Depth 5)
    Assert-Equal 200 $scope.Code "data scope B1 ($($scope.Body))"
    $l = (Get-GlLedger $branch $gl.Cash '2026-01-01' '2026-02-28').Json.data
    Assert-Equal "1|-200|$($gl.B1)" "$($l.lines.totalCount)|$([double]$l.closingBalance)|$(@($l.lines.items)[0].organizationUnitId)" 'only the B1 line'
    $tb = (Invoke-GlAs $branch GET "$glTb`?asOf=2026-02-28").Json.data
    Assert-Equal 'True' "$($tb.branchFiltered)" 'branch view flagged'
    Assert-Equal 200 ([double]$tb.totals.closingDebit) 'B1 rent only'
}

Invoke-TestCase 'GL-08' 'Exports: ledger lines with running balance and trial balance rows; both audited' {
    $corr = "rt-gl-$glTag-08"
    $e = Invoke-GlAs $gl.Clerk GET "$glLedger/export?accountId=$($gl.Cash)&from=2026-01-01&to=2026-02-28" $null @{ 'X-Correlation-ID' = $corr }
    Assert-Equal '6|100' "$(@($e.Json.data.rows).Count)|$([double]@($e.Json.data.rows)[-1].runningBalance)" "ledger export ($($e.Body))"
    $t = Invoke-GlAs $gl.Clerk GET "$glTb/export?asOf=2026-02-28" $null @{ 'X-Correlation-ID' = "$corr-tb" }
    Assert-True (@($t.Json.data.rows).Count -gt 0) "trial balance export ($($t.Body))"
    Wait-Until { (Get-SqlScalar "select count(*) from audit.audit_records where action = 'accounts.ledger.exported' and correlation_id = '$corr';" 'nexora_audit') -eq '1' } 30 'ledger export audited'
    Wait-Until { (Get-SqlScalar "select count(*) from audit.audit_records where action = 'accounts.trial-balance.exported' and correlation_id = '$corr-tb';" 'nexora_audit') -eq '1' } 30 'trial balance export audited'
}

Invoke-TestCase 'GL-09' 'Validation and permissions: reversed range 400, both as-of and period 400, no ledger right 403; the form offers accounts and the default range' {
    Assert-Equal 400 (Get-GlLedger $gl.Clerk $gl.Cash '2026-02-01' '2026-01-01').Code 'range end before start'
    $feb = Get-SqlScalar "select id from acctcfg.financial_periods where organization_id = '$($gl.Company)' and name = 'Feb 2026';" 'nexora_acct_config'
    Assert-Equal 400 (Invoke-GlAs $gl.Clerk GET "$glTb`?asOf=2026-02-28&periodId=$feb").Code 'both modes'
    $none = New-GlUser 'none' @('accounts.journal.view')
    Assert-Equal 403 (Get-GlLedger $none $gl.Cash '2026-01-01' '2026-02-28').Code 'no ledger right'
    Assert-Equal 403 (Invoke-GlAs $none GET "$glTb`?asOf=2026-02-28").Code 'no trial balance right'
    $form = (Invoke-GlAs $gl.Clerk GET "$glLedger/form").Json.data
    Assert-True (@($form.accounts).Count -gt 10 -and [bool]$form.defaultFrom -and [bool]$form.defaultTo) 'ledger form'
    Assert-True (@((Invoke-GlAs $gl.Clerk GET "$glTb/form").Json.data.periods).Count -ge 12) 'trial balance form periods'
}
