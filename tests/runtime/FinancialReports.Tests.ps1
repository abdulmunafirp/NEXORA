<#
.SYNOPSIS
    Financial reports runtime tests (Phase 3 C3: report foundation, Trial Balance, ledgers, layouts, Profit and Loss, Balance Sheet).
    Dot-sourced by Invoke-RuntimeTests.ps1.

.DESCRIPTION
    FR cases of docs/implementation/Phase3_C3_Task_Plan.md section 6: gate and lazy load (FR-04), parameters (FR-05),
    Trial Balance and ledgers equal to the Engine (FR-10, FR-11, FR-20), row cap (FR-21), ledger-first (FR-22),
    company-only dead-letter metadata (FR-23), ordering and collation (FR-24), consistency during posting and rebuild
    (FR-25, FR-26), rebuild equivalence (FR-27, FR-28), isolation of every endpoint (FR-30), drift (FR-31, FR-32), layout
    APIs (FR-02), the approved standard layouts (FR-01, G2), Profit and Loss and Balance Sheet against the Engine across a
    year close and re-open (FR-12, FR-13; IFRS and Ind AS) and unclassified accounts (FR-03).
    C4 (Phase3_C4_Task_Plan.md): cash flow against the Engine (FR-14), depreciation and disposal (FR-15), opening class
    (FR-16), CF layout validation and the None note (FR-17), comparatives (FR-18, FR-19); with -IncludeOutageTests the
    outage cases carried from C3 (FR-40, FR-41).
    C6 (Phase3_C6_Task_Plan.md): export log of the report viewer (FR-50), the report form with the party search (FR-51) and
    the Reports menu with the one-time role grants (FR-52; restarts User Administration).

    Each run creates its own companies (USD): company A with branches B1 / B2, the standard IFRS chart, FY2026 with
    January and February open, a customer and journals in both months and branches; company B for isolation; company C
    for the lazy load. Test-only database objects are removed in finally. Passwords stay in variables, never printed.
    The runner sets Reporting:InteractiveMaxRows to 60 so the row cap can be reached with a small posting.

    Author: admin@nexroa.com
    Copyright: (c) 2026 NEXORA
#>

Add-Type -AssemblyName System.Net.Http

$frTag = [guid]::NewGuid().ToString('N').Substring(0, 6)
$fr = @{}
$frDb = 'nexora_reporting'
$frApi = "$GatewayUrl/api/v1/reports"
$frCap = 60
$frInv = [Globalization.CultureInfo]::InvariantCulture

function Get-FrScalar([string] $Sql) { Get-SqlScalar $Sql $frDb }

function New-FrUser([string] $Company, [string] $Name, [string[]] $Permissions) {
    $username = "rt.$frTag.$Name"
    $r = Invoke-Api POST "$UserAdminUrl/api/v1/users" (@{ username = $username; email = "$username@rt.nexora.local"; firstName = 'RT'; lastName = $Name; organizationIds = @($Company); defaultOrganizationId = $Company } | ConvertTo-Json -Compress)
    Assert-Equal 201 $r.Code "create $username ($($r.Body))"
    $id = $r.Json.data.id
    Wait-Until { (Get-SqlScalar "select identity_status from useradmin.users where id = '$id';" 'nexora_useradmin') -eq 'Provisioned' } 60 "provisioning of $username"
    $role = (Invoke-Api POST "$UserAdminUrl/api/v1/roles" (@{ code = "RT_FR_$($frTag)_$Name".ToUpper(); name = "RT reports $frTag $Name" } | ConvertTo-Json -Compress)).Json.data
    Assert-Equal 200 (Invoke-Api PUT "$UserAdminUrl/api/v1/roles/$($role.id)/permissions" (@{ permissionKeys = @(Get-RtPartyPermissions $Permissions); rowVersion = $role.rowVersion } | ConvertTo-Json -Compress)).Code "permissions of $Name"
    Assert-Equal 200 (Invoke-Api PUT "$UserAdminUrl/api/v1/users/$id/roles" (@{ organizationId = $Company; roleIds = @($role.id) } | ConvertTo-Json -Compress)).Code "role of $Name"
    $password = New-PolicyPassword
    Invoke-Sql "update identity.user_credentials set password_hash = '$(New-PasswordHashV3 $password)', must_change_password = false where user_id = '$id';" -Database 'nexora_identity' | Out-Null
    $login = Invoke-Login $username $password
    Assert-Equal 200 $login.Code "login of $username"
    [pscustomobject]@{ Id = $id; Username = $username; Token = $login.Json.data.accessToken }
}

function Invoke-FrAs($User, [string] $Method, [string] $Url, $Body = $null) {
    $json = if ($null -eq $Body) { $null } else { $Body | ConvertTo-Json -Compress -Depth 10 }
    Invoke-Api $Method $Url $json @{ Authorization = "Bearer $($User.Token)" } -NoAuth
}

function Assert-FrError($Response, [int] $Status, [string] $Code, [string] $What) {
    Assert-Equal $Status $Response.Code "$What status ($($Response.Body))"
    Assert-True (@($Response.Json.errors | ForEach-Object { $_.code }) -contains $Code) "$What error code $Code ($($Response.Body))"
}

# Parallel requests (HttpClient tasks): @{ User; Method; Url; Body } -> @{ Code; Text }
function Invoke-FrParallel([object[]] $Requests) {
    $client = New-Object System.Net.Http.HttpClient
    try {
        $tasks = foreach ($r in $Requests) {
            $message = New-Object System.Net.Http.HttpRequestMessage((New-Object System.Net.Http.HttpMethod($r.Method)), $r.Url)
            $message.Headers.Authorization = New-Object System.Net.Http.Headers.AuthenticationHeaderValue('Bearer', $r.User.Token)
            if ($r.Method -ne 'GET') {
                $json = if ($null -eq $r.Body) { '' } else { $r.Body | ConvertTo-Json -Compress -Depth 10 }
                $message.Content = New-Object System.Net.Http.StringContent($json, [Text.Encoding]::UTF8, 'application/json')
            }
            $client.SendAsync($message)
        }
        [System.Threading.Tasks.Task]::WaitAll([System.Threading.Tasks.Task[]]@($tasks))
        @($tasks | ForEach-Object { [pscustomobject]@{ Code = [int]$_.Result.StatusCode; Text = $_.Result.Content.ReadAsStringAsync().Result; Headers = $_.Result.Headers } })
    }
    finally { $client.Dispose() }
}

function Get-FrAccount([string] $Code, [string] $Company = $fr.Company) { Get-SqlScalar "select id from acctcfg.ledger_accounts where organization_id = '$Company' and code = '$Code';" 'nexora_acct_config' }
function Get-FrPeriod([string] $Name) {
    $id = Get-SqlScalar "select id from acctcfg.financial_periods where organization_id = '$($fr.Company)' and name = '$Name';" 'nexora_acct_config'
    $yearId = Get-SqlScalar "select year_id from acctcfg.financial_periods where id = '$id';" 'nexora_acct_config'
    @((Invoke-FrAs $fr.Clerk GET "$GatewayUrl/api/v1/accounts/years/$yearId/periods").Json.data | Where-Object id -eq $id)[0]
}

function New-FrLine([string] $Account, [decimal] $Debit, [decimal] $Credit, [string] $Unit = $null, [string] $Party = $null) {
    $line = [ordered]@{ ledgerAccountId = $Account; debit = $Debit; credit = $Credit; description = 'RT report line' }
    if ($Unit) { $line.organizationUnitId = $Unit }
    if ($Party) { $line.partyId = $Party }
    $line
}

# Draft -> submit -> automatic approval; returns the journal id (approved, not posted).
function New-FrApprovedJournal([object[]] $Lines, [string] $Date, [string] $Unit = $null, $User = $fr.Clerk) {
    $body = [ordered]@{ journalDate = $Date; narration = "RT report $frTag"; lines = $Lines }
    if ($Unit) { $body.organizationUnitId = $Unit }
    $d = Invoke-FrAs $User POST "$GatewayUrl/api/v1/accounts/journals" $body
    Assert-Equal 201 $d.Code "journal draft ($($d.Body))"
    $id = $d.Json.data.id
    Assert-Equal 200 (Invoke-FrAs $User POST "$GatewayUrl/api/v1/accounts/journals/$id/submit" @{ rowVersion = $d.Json.data.rowVersion }).Code 'submit'
    Wait-Until { (Invoke-FrAs $User GET "$GatewayUrl/api/v1/accounts/journals/$id").Json.data.status -eq 'Approved' } 30 'automatic approval'
    $id
}
function Invoke-FrJournal([object[]] $Lines, [string] $Date, [string] $Unit = $null, $User = $fr.Clerk) {
    $id = New-FrApprovedJournal $Lines $Date $Unit $User
    Assert-Equal 200 (Invoke-FrAs $User POST "$GatewayUrl/api/v1/accounts/journals/$id/post").Code 'post'
    $id
}

function Get-FrDigest([string] $Company = $fr.Company) {
    Get-FrScalar "select count(*)||'|'||coalesce(md5(string_agg(gl_entry_id::text, ',' order by gl_entry_id)),'') from reporting.ledger_lines where organization_id = '$Company';"
}
function Get-FrEngineDigest([string] $Company = $fr.Company) {
    Get-SqlScalar "select count(*)||'|'||coalesce(md5(string_agg(id::text, ',' order by id)),'') from engine.gl_entries where organization_id = '$Company';" 'nexora_acct_engine'
}
function Wait-FrInSync([int] $Seconds = 60) { Wait-Until { (Get-FrDigest) -eq (Get-FrEngineDigest) } $Seconds 'Reporting ledger equal to the Engine' }

function Format-FrAmount($Value) { ([decimal]$Value).ToString('0.00', $frInv) }

# Trial balance rows as "code:od:oc:pd:pc:cd:cc" sorted by code (Engine and Reporting shapes are the same).
function Format-FrTbRows($Rows) {
    (@($Rows | Sort-Object code | ForEach-Object { '{0}:{1}:{2}:{3}:{4}:{5}:{6}' -f $_.code, (Format-FrAmount $_.openingDebit), (Format-FrAmount $_.openingCredit), (Format-FrAmount $_.periodDebit), (Format-FrAmount $_.periodCredit), (Format-FrAmount $_.closingDebit), (Format-FrAmount $_.closingCredit) })) -join ','
}

# A report answer without the freshness-related fields (FR-27).
function Get-FrStable($Response) {
    $d = $Response.Json.data
    if ($null -eq $d) { return "status $($Response.Code)" }
    $copy = $d | ConvertTo-Json -Depth 12 | ConvertFrom-Json
    if ($copy.meta) { foreach ($f in 'generatedAt', 'dataAsOf', 'pendingPostings', 'lagSeconds', 'stale', 'engineCheckedAt') { $copy.meta.PSObject.Properties.Remove($f) } }
    $copy | ConvertTo-Json -Depth 12 -Compress
}

function Wait-FrRun([string] $Table, [string] $RunId, [string[]] $Final, [int] $Seconds = 120) {
    Wait-Until { (Get-FrScalar "select status from reporting.$Table where id = '$RunId';") -in $Final } $Seconds "run $RunId finished"
    Get-FrScalar "select status from reporting.$Table where id = '$RunId';"
}

# ---- Set-up --------------------------------------------------------------------------------------------------------
$frTypes = @{}
foreach ($t in (Invoke-Api GET "$UserAdminUrl/api/v1/organization-unit-types").Json.data) { $frTypes[$t.code] = $t.id }
$frEnterprise = Get-SqlScalar "select id from useradmin.organization_units where parent_id is null;" 'nexora_useradmin'
function New-FrCompany([string] $Code, [string] $Name) { (Invoke-Api POST "$UserAdminUrl/api/v1/organizations" (@{ typeId = $frTypes['COMPANY']; parentId = $frEnterprise; code = $Code; name = $Name; baseCurrencyCode = 'USD' } | ConvertTo-Json -Compress)).Json.data.id }
$fr.Company = New-FrCompany "RT-FR-$frTag" "RT reports $frTag"
$fr.B1 = (Invoke-Api POST "$UserAdminUrl/api/v1/organizations" (@{ typeId = $frTypes['BRANCH']; parentId = $fr.Company; code = "RT-FR-$frTag-B1"; name = 'RT reports branch B1' } | ConvertTo-Json -Compress)).Json.data.id
$fr.B2 = (Invoke-Api POST "$UserAdminUrl/api/v1/organizations" (@{ typeId = $frTypes['BRANCH']; parentId = $fr.Company; code = "RT-FR-$frTag-B2"; name = 'RT reports branch B2' } | ConvertTo-Json -Compress)).Json.data.id
$fr.Other = New-FrCompany "RT-FR2-$frTag" "RT reports other $frTag"

$frReportPermissions = @('reports.statements.view', 'reports.ledger.view', 'reports.layout.view', 'reports.layout.configure')
$frClerkPermissions = @('accounts.coa.apply-template', 'accounts.coa.view', 'accounts.coa.create', 'accounts.coa.edit', 'accounts.year.view', 'accounts.year.create', 'accounts.period.open',
    'accounts.party.view', 'accounts.party.create', 'accounts.journal.view', 'accounts.journal.create', 'accounts.journal.submit', 'accounts.journal.post',
    'accounts.trial-balance.view', 'accounts.ledger.view', 'reports.projection.view', 'reports.projection.rebuild', 'accounts.period.close', 'accounts.year.close',
    'accounts.year.reopen', 'config.setting.view', 'config.setting.configure') + $frReportPermissions

# ---- Statement helpers (FR-01, FR-03, FR-12, FR-13) ----------------------------------------------------------------
function Get-FrLine($Statement, [string] $Code) { @($Statement.lines | Where-Object code -eq $Code)[0] }
function Format-FrLines($Statement) { (@($Statement.lines | ForEach-Object { '{0}={1}' -f $_.code, $(if ($null -eq $_.amount) { '-' } else { Format-FrAmount $_.amount }) })) -join ',' }

# Engine profit for a date range: -(debit - credit) of the income / expense accounts (IFRS chart codes 4xxx-8xxx), Closing journals and their reversals excluded.
function Get-FrEngineProfit([string] $From, [string] $To, [string] $Unit = $null) {
    $ids = Get-SqlScalar "select string_agg(quote_literal(id::text), ',') from acctcfg.ledger_accounts where organization_id = '$($fr.Company)' and left(code, 1) in ('4','5','6','7','8');" 'nexora_acct_config'
    $unitFilter = if ($Unit) { "and e.organization_unit_id = '$Unit'" } else { '' }
    Get-SqlScalar ("select coalesce(-sum(e.base_debit - e.base_credit), 0)::numeric(19,2) from engine.gl_entries e join engine.journals j on j.id = e.journal_id left join engine.journals r on r.id = j.reversal_of_journal_id " +
        "where e.organization_id = '$($fr.Company)' and e.posting_date between '$From' and '$To' and j.journal_type <> 'Closing' and coalesce(r.journal_type, '') <> 'Closing' and e.ledger_account_id::text in ($ids) $unitFilter;") 'nexora_acct_engine'
}

function Get-FrYear([string] $Code) { @((Invoke-FrAs $fr.Clerk GET "$GatewayUrl/api/v1/accounts/years").Json.data | Where-Object code -eq $Code)[0] }
function Invoke-FrPeriodAction([string] $Name, [string] $Action) {
    $p = Get-FrPeriod $Name
    Invoke-FrAs $fr.Clerk POST "$GatewayUrl/api/v1/accounts/periods/$($p.id)/$Action" @{ rowVersion = [int64]$p.rowVersion }
}

# Sets (or removes with $null) the company's statement standard and waits until Reporting's effective layout follows it.
function Set-FrStandard($Value) {
    $api = "$ConfigUrl/api/v1/settings/reports.statement.standard"
    if ($null -eq $Value) { Invoke-FrAs $fr.Clerk DELETE "$($api)?scope=Organization" | Out-Null; $expected = 'IFRS' }
    else { Assert-Equal 200 (Invoke-FrAs $fr.Clerk PUT $api @{ scope = 'Organization'; value = $Value }).Code "setting $Value"; $expected = $Value }
    Wait-Until { (Invoke-FrAs $fr.Clerk GET "$frApi/layouts?kind=PL").Json.data.standard -eq $expected } 90 "effective standard $expected"
}

# ---- C4: Cash Flow, CF layouts, comparatives (Phase3_C4_Task_Plan.md) -------------------------------------------------
# The lines of the IFRS CF tree approved at G2-C4 (plan section 2.4): FR-01 compares the seeded standards with them, FR-17
# edits a company copy starting from them.
function Get-FrCfLines {
    @(
        @{ code = 'OPERATING'; sortOrder = 10; lineKind = 'Heading'; label = 'Cash flows from operating activities' },
        @{ code = 'NET_PROFIT'; parentCode = 'OPERATING'; sortOrder = 20; lineKind = 'NetProfit'; label = 'Profit for the period' },
        @{ code = 'DEPRECIATION_AMORTISATION'; parentCode = 'OPERATING'; sortOrder = 30; lineKind = 'Accounts'; label = 'Depreciation and amortisation'; classificationCodes = @('NON_CURRENT_ASSET'); cashFlowCategories = @('Investing'); contra = $true; cashFlowSection = 'Operating'; nonCash = $true; sign = 'Reverse' },
        @{ code = 'CHANGE_CURRENT_ASSETS'; parentCode = 'OPERATING'; sortOrder = 40; lineKind = 'Accounts'; label = '(Increase) / decrease in current assets'; classificationCodes = @('CURRENT_ASSET'); cashFlowCategories = @('Operating'); cashFlowSection = 'Operating'; sign = 'Reverse' },
        @{ code = 'CHANGE_CURRENT_LIABILITIES'; parentCode = 'OPERATING'; sortOrder = 50; lineKind = 'Accounts'; label = 'Increase / (decrease) in current liabilities'; classificationCodes = @('CURRENT_LIABILITY'); cashFlowCategories = @('Operating'); cashFlowSection = 'Operating'; sign = 'Reverse' },
        @{ code = 'OTHER_OPERATING'; parentCode = 'OPERATING'; sortOrder = 60; lineKind = 'Accounts'; label = 'Other operating items'; classificationCodes = @('NON_CURRENT_ASSET', 'NON_CURRENT_LIABILITY', 'EQUITY'); cashFlowCategories = @('Operating'); cashFlowSection = 'Operating'; sign = 'Reverse' },
        @{ code = 'NET_OPERATING'; parentCode = 'OPERATING'; sortOrder = 70; lineKind = 'Total'; label = 'Net cash from operating activities'; formula = '+NET_PROFIT +DEPRECIATION_AMORTISATION +CHANGE_CURRENT_ASSETS +CHANGE_CURRENT_LIABILITIES +OTHER_OPERATING' },
        @{ code = 'INVESTING'; sortOrder = 80; lineKind = 'Heading'; label = 'Cash flows from investing activities' },
        @{ code = 'NON_CURRENT_ASSETS_NET'; parentCode = 'INVESTING'; sortOrder = 90; lineKind = 'Accounts'; label = 'Purchase and disposal of non-current assets'; classificationCodes = @('NON_CURRENT_ASSET'); cashFlowCategories = @('Investing'); contra = $false; cashFlowSection = 'Investing'; sign = 'Reverse' },
        @{ code = 'OTHER_INVESTING'; parentCode = 'INVESTING'; sortOrder = 100; lineKind = 'Accounts'; label = 'Investments and other investing items'; classificationCodes = @('CURRENT_ASSET', 'CURRENT_LIABILITY', 'NON_CURRENT_LIABILITY', 'EQUITY'); cashFlowCategories = @('Investing'); cashFlowSection = 'Investing'; sign = 'Reverse' },
        @{ code = 'NET_INVESTING'; parentCode = 'INVESTING'; sortOrder = 110; lineKind = 'Total'; label = 'Net cash from investing activities'; formula = '+NON_CURRENT_ASSETS_NET +OTHER_INVESTING' },
        @{ code = 'FINANCING'; sortOrder = 120; lineKind = 'Heading'; label = 'Cash flows from financing activities' },
        @{ code = 'BORROWINGS'; parentCode = 'FINANCING'; sortOrder = 130; lineKind = 'Accounts'; label = 'Borrowings and lease liabilities'; classificationCodes = @('NON_CURRENT_LIABILITY', 'CURRENT_LIABILITY'); cashFlowCategories = @('Financing'); cashFlowSection = 'Financing'; sign = 'Reverse' },
        @{ code = 'EQUITY_FINANCING'; parentCode = 'FINANCING'; sortOrder = 140; lineKind = 'Accounts'; label = 'Share capital, reserves and dividends'; classificationCodes = @('EQUITY'); cashFlowCategories = @('Financing'); cashFlowSection = 'Financing'; sign = 'Reverse' },
        @{ code = 'OTHER_FINANCING'; parentCode = 'FINANCING'; sortOrder = 150; lineKind = 'Accounts'; label = 'Other financing items'; classificationCodes = @('CURRENT_ASSET', 'NON_CURRENT_ASSET'); cashFlowCategories = @('Financing'); cashFlowSection = 'Financing'; sign = 'Reverse' },
        @{ code = 'NET_FINANCING'; parentCode = 'FINANCING'; sortOrder = 160; lineKind = 'Total'; label = 'Net cash from financing activities'; formula = '+BORROWINGS +EQUITY_FINANCING +OTHER_FINANCING' },
        @{ code = 'NET_CHANGE'; sortOrder = 170; lineKind = 'Total'; label = 'Net increase / (decrease) in cash and cash equivalents'; formula = '+NET_OPERATING +NET_INVESTING +NET_FINANCING +UNCLASSIFIED' },
        @{ code = 'CASH_MOVEMENT'; sortOrder = 180; lineKind = 'CashMovement'; label = 'Movement of cash and cash-equivalent accounts' },
        @{ code = 'CHECK'; sortOrder = 190; lineKind = 'Check'; label = 'Net change less cash movement'; formula = '+NET_CHANGE -CASH_MOVEMENT' })
}

# Engine cash figures: cash accounts = category Cash; movement excludes Opening / Closing journals and their reversals.
function Get-FrEngineCash([string] $From, [string] $To, [string] $Company = $fr.Company) {
    $ids = Get-SqlScalar "select string_agg(quote_literal(id::text), ',') from acctcfg.ledger_accounts where organization_id = '$Company' and cash_flow_category = 'Cash';" 'nexora_acct_config'
    $base = "from engine.gl_entries e join engine.journals j on j.id = e.journal_id left join engine.journals r on r.id = j.reversal_of_journal_id where e.organization_id = '$Company' and e.ledger_account_id::text in ($ids)"
    [pscustomobject]@{
        Movement = Get-SqlScalar "select coalesce(sum(e.base_debit - e.base_credit), 0)::numeric(19,2) $base and e.posting_date between '$From' and '$To' and j.journal_type not in ('Opening','Closing') and coalesce(r.journal_type, '') not in ('Opening','Closing');" 'nexora_acct_engine'
        Opening  = Get-SqlScalar "select coalesce(sum(e.base_debit - e.base_credit), 0)::numeric(19,2) $base and (e.posting_date < '$From' or (e.posting_date <= '$To' and j.journal_type = 'Opening'));" 'nexora_acct_engine'
        Closing  = Get-SqlScalar "select coalesce(sum(e.base_debit - e.base_credit), 0)::numeric(19,2) $base and e.posting_date <= '$To';" 'nexora_acct_engine'
    }
}

function Set-FrAccountFlags($User, [string] $AccountId, [hashtable] $Flags) {
    $a = (Invoke-FrAs $User GET "$GatewayUrl/api/v1/accounts/chart/accounts/$AccountId").Json.data
    $fields = [ordered]@{ groupId = $a.groupId; code = $a.code; name = $a.name; description = $a.description; isContra = $a.isContra; statementClassificationCode = $a.statementClassificationCode
        cashFlowCategory = $a.cashFlowCategory; isPostingAllowed = $a.isPostingAllowed; controlKind = $a.controlKind; sortOrder = $a.sortOrder }
    foreach ($k in $Flags.Keys) { $fields[$k] = $Flags[$k] }
    Invoke-FrAs $User PUT "$GatewayUrl/api/v1/accounts/chart/accounts/$AccountId" @{ account = $fields; rowVersion = $a.rowVersion }
}

function Assert-FrCashFlowBalanced($Cf, [string] $What) {
    Assert-Equal "True|$(Format-FrAmount 0)|True" "$($Cf.checkPassed)|$(Format-FrAmount $Cf.check)|$($Cf.cashReconciles)" "$What : check 0 and cash reconciles ($(Format-FrLines $Cf))"
    Assert-Equal (Format-FrAmount $Cf.cashMovement) (Format-FrAmount (Get-FrLine $Cf 'NET_CHANGE').amount) "$What : net change = cash movement"
}

Write-Host "`n[FR] Financial reports (Phase 3 C3)" -ForegroundColor Cyan

Invoke-TestCase 'FR-00' 'Set-up: company A (branches B1 / B2, IFRS chart, FY2026 with January and February open, customer, journals in both months and branches), company B; users (clerk, viewer, branch-limited, no report permission, other company); Live and equal to the Engine' {
    Assert-True ([bool]$fr.Company -and [bool]$fr.B1 -and [bool]$fr.B2 -and [bool]$fr.Other) 'companies and branches created'
    $fr.Clerk = New-FrUser $fr.Company 'clerk' $frClerkPermissions
    Assert-Equal 200 (Invoke-FrAs $fr.Clerk POST "$GatewayUrl/api/v1/accounts/chart/apply-template" @{ templateCode = 'STANDARD-IFRS' }).Code 'chart applied'
    Assert-Equal 201 (Invoke-FrAs $fr.Clerk POST "$GatewayUrl/api/v1/accounts/years" @{ code = 'FY2026'; startDate = '2026-01-01' }).Code 'FY2026 created'
    $feb = Get-FrPeriod 'Feb 2026'
    if ($feb.status -ne 'Open') { Assert-Equal 200 (Invoke-FrAs $fr.Clerk POST "$GatewayUrl/api/v1/accounts/periods/$($feb.id)/open" @{ rowVersion = [int64]$feb.rowVersion }).Code 'February opened' }
    $fr.Jan = (Get-FrPeriod 'Jan 2026').id; $fr.Feb = $feb.id
    foreach ($a in @(@('Cash', '1111'), @('Bank', '1112'), @('Receivable', '1121'), @('Capital', '3100'), @('Sales', '4100'), @('Rent', '6200'), @('Utilities', '6300'))) { $fr[$a[0]] = Get-FrAccount $a[1] }
    $c = New-RtParty $fr.Clerk @{ code = "C-$frTag"; name = 'RT reports customer'; partyType = 'Customer'; creditDays = 30; receivableAccountId = $fr.Receivable }
    Assert-Equal 201 $c.Code "customer ($($c.Body))"
    $fr.Customer = $c.Json.data.id
    Invoke-FrJournal @((New-FrLine $fr.Bank 1000 0 $fr.B1), (New-FrLine $fr.Capital 0 1000 $fr.B1)) '2026-01-05' $fr.B1 | Out-Null
    Invoke-FrJournal @((New-FrLine $fr.Bank 500 0 $fr.B2), (New-FrLine $fr.Capital 0 500 $fr.B2)) '2026-01-05' $fr.B2 | Out-Null
    Invoke-FrJournal @((New-FrLine $fr.Receivable 400 0 $fr.B1 $fr.Customer), (New-FrLine $fr.Sales 0 400 $fr.B1)) '2026-01-12' $fr.B1 | Out-Null
    Invoke-FrJournal @((New-FrLine $fr.Rent 120 0 $fr.B2), (New-FrLine $fr.Bank 0 120 $fr.B2)) '2026-01-12' $fr.B2 | Out-Null
    Invoke-FrJournal @((New-FrLine $fr.Cash 75 0 $fr.B1), (New-FrLine $fr.Bank 0 75 $fr.B1)) '2026-01-31' $fr.B1 | Out-Null
    Invoke-FrJournal @((New-FrLine $fr.Utilities 60 0 $fr.B2), (New-FrLine $fr.Cash 0 60 $fr.B2)) '2026-01-20' $fr.B2 | Out-Null   # Utilities: rows in B2 only (FR-22)
    Invoke-FrJournal @((New-FrLine $fr.Bank 250 0 $fr.B1), (New-FrLine $fr.Receivable 0 250 $fr.B1 $fr.Customer)) '2026-02-03' $fr.B1 | Out-Null
    Invoke-FrJournal @((New-FrLine $fr.Rent 130 0 $fr.B1), (New-FrLine $fr.Bank 0 130 $fr.B1)) '2026-02-14' $fr.B1 | Out-Null
    $fr.Viewer = New-FrUser $fr.Company 'viewer' @('reports.statements.view', 'reports.ledger.view', 'reports.layout.view')
    $fr.Branch = New-FrUser $fr.Company 'branch' $frReportPermissions
    $scope = Invoke-Api PUT "$UserAdminUrl/api/v1/users/$($fr.Branch.Id)/data-scopes?organizationId=$($fr.Company)" (@{ scopes = @(@{ scopeType = 'Unit'; unitId = $fr.B1; includeDescendants = $true }) } | ConvertTo-Json -Compress -Depth 5)
    Assert-Equal 200 $scope.Code "data scope B1 ($($scope.Body))"
    $fr.NoPerm = New-FrUser $fr.Company 'noperm' @('reports.projection.view')
    $fr.Stranger = New-FrUser $fr.Other 'stranger' $frReportPermissions
    Wait-Until { (Get-FrScalar "select status from reporting.reporting_companies where organization_id = '$($fr.Company)';") -eq 'Live' } 120 'company Live'
    Wait-FrInSync
    # Company B is loaded by its first report request (lazy load, D9).
    Invoke-FrAs $fr.Stranger GET "$frApi/general-ledger?from=2026-01-01&to=2026-01-31" | Out-Null
    Wait-Until { (Get-FrScalar "select status from reporting.reporting_companies where organization_id = '$($fr.Other)';") -eq 'Live' } 120 'company B Live'
}

Invoke-TestCase 'FR-04' 'Gate: an unloaded company answers 503 dependency_unavailable with the Q1 message and Retry-After; the first request and four parallel ones start exactly one initial load; afterwards the company is Live and reports answer 200' {
    $fr.Lazy = New-FrCompany "RT-FR3-$frTag" "RT reports lazy $frTag"
    $lazy = New-FrUser $fr.Lazy 'lazy' @('reports.statements.view')
    Assert-Equal '' (Get-FrScalar "select coalesce(status, '') from reporting.reporting_companies where organization_id = '$($fr.Lazy)';") 'the company is not known to Reporting before its first report request'
    $r = @(Invoke-FrParallel @(@{ User = $lazy; Method = 'GET'; Url = "$frApi/trial-balance?asOf=2026-01-31" }))
    $r += @(Invoke-FrParallel (1..4 | ForEach-Object { @{ User = $lazy; Method = 'GET'; Url = "$frApi/trial-balance?asOf=2026-01-31" } }))
    $codes = @($r | ForEach-Object { $_.Code })
    Assert-Equal 503 $codes[0] "the first request answers 503 ($($codes -join ','); $($r[0].Text))"
    Assert-Equal 0 @($codes | Where-Object { $_ -notin 503, 400 }).Count "the parallel requests answer 503 while loading, 400 once loaded ($($codes -join ','))"
    $first = $r[0]
    Assert-True ($first.Text -like '*dependency_unavailable*' -and $first.Text -like '*Reporting data is still being prepared. Please try again shortly.*') "503 body ($($first.Text))"
    Assert-Equal '5' "$($first.Headers.RetryAfter)" 'Retry-After 5'
    Wait-Until { (Get-FrScalar "select status from reporting.reporting_companies where organization_id = '$($fr.Lazy)';") -eq 'Live' } 120 'lazy company loaded'
    Assert-Equal '1' (Get-FrScalar "select count(*) from reporting.rebuild_runs where organization_id = '$($fr.Lazy)' and kind = 'InitialLoad';") 'exactly one initial load'
    Assert-Equal 400 (Invoke-FrAs $lazy GET "$frApi/trial-balance?asOf=2026-01-31").Code 'loaded: the answer is now about the parameters (no financial year -> 400), not 503'
}

Invoke-TestCase 'FR-05' 'Parameters: every 400 code, unknown period 404, missing account 400' {
    Assert-FrError (Invoke-FrAs $fr.Clerk GET "$frApi/trial-balance") 400 'report.mode_invalid' 'no mode'
    Assert-FrError (Invoke-FrAs $fr.Clerk GET "$frApi/trial-balance?asOf=2026-01-31&periodFrom=$($fr.Jan)&periodTo=$($fr.Jan)") 400 'report.mode_invalid' 'both modes'
    Assert-FrError (Invoke-FrAs $fr.Clerk GET "$frApi/trial-balance?periodFrom=$($fr.Jan)") 400 'report.mode_invalid' 'half a range'
    Assert-FrError (Invoke-FrAs $fr.Clerk GET "$frApi/trial-balance?asOf=2026-01-31&level=group:0") 400 'report.level_invalid' 'level'
    Assert-FrError (Invoke-FrAs $fr.Clerk GET "$frApi/trial-balance?asOf=2026-01-31&columns=x") 400 'report.columns_invalid' 'columns'
    Assert-FrError (Invoke-FrAs $fr.Clerk GET "$frApi/trial-balance?periodFrom=$($fr.Feb)&periodTo=$($fr.Jan)") 400 'report.range_invalid' 'reversed range'
    Assert-FrError (Invoke-FrAs $fr.Clerk GET "$frApi/trial-balance?asOf=2031-01-01") 400 'report.date_outside_calendar' 'date outside the calendar'
    Assert-Equal 404 (Invoke-FrAs $fr.Clerk GET "$frApi/trial-balance?periodFrom=$([guid]::NewGuid())&periodTo=$($fr.Jan)").Code 'unknown period'
    Assert-FrError (Invoke-FrAs $fr.Clerk GET "$frApi/general-ledger") 400 'report.mode_invalid' 'ledger without range'
    Assert-FrError (Invoke-FrAs $fr.Clerk GET "$frApi/general-ledger?from=2026-02-01&to=2026-01-01") 400 'report.range_invalid' 'ledger reversed dates'
    Assert-FrError (Invoke-FrAs $fr.Clerk GET "$frApi/account-ledger?from=2026-01-01&to=2026-01-31") 400 'ledger.account_required' 'account ledger without account'
    # Profit and Loss / Balance Sheet (G2 scope)
    Assert-FrError (Invoke-FrAs $fr.Clerk GET "$frApi/profit-and-loss?periodFrom=$($fr.Jan)") 400 'report.mode_invalid' 'P&L without the range end'
    Assert-FrError (Invoke-FrAs $fr.Clerk GET "$frApi/profit-and-loss?periodFrom=$($fr.Feb)&periodTo=$($fr.Jan)") 400 'report.range_invalid' 'P&L reversed range'
    Assert-FrError (Invoke-FrAs $fr.Clerk GET "$frApi/profit-and-loss?periodFrom=$($fr.Jan)&periodTo=$($fr.Jan)&level=group:1") 400 'report.level_invalid' 'P&L level'
    Assert-FrError (Invoke-FrAs $fr.Clerk GET "$frApi/profit-and-loss?periodFrom=$($fr.Jan)&periodTo=$($fr.Jan)&columns=x") 400 'report.columns_invalid' 'P&L columns'
    Assert-FrError (Invoke-FrAs $fr.Clerk GET "$frApi/profit-and-loss?periodFrom=$($fr.Jan)&periodTo=$($fr.Jan)&comparative=lastDecade") 400 'report.comparative_invalid' 'P&L comparative kind (C4)'
    Assert-FrError (Invoke-FrAs $fr.Clerk GET "$frApi/profit-and-loss?periodFrom=$($fr.Jan)&periodTo=$($fr.Jan)&comparative=previousYear&columns=branch") 400 'report.parameter_unsupported' 'P&L comparative with branch columns (C4 Y8)'
    Assert-FrError (Invoke-FrAs $fr.Clerk GET "$frApi/trial-balance?asOf=2026-01-31&comparative=previousYear") 400 'report.parameter_unsupported' 'TB comparative (C4 Y9)'
    Assert-FrError (Invoke-FrAs $fr.Clerk GET "$frApi/cash-flow?periodFrom=$($fr.Jan)") 400 'report.mode_invalid' 'CF without the range end'
    Assert-FrError (Invoke-FrAs $fr.Clerk GET "$frApi/cash-flow?periodFrom=$($fr.Feb)&periodTo=$($fr.Jan)") 400 'report.range_invalid' 'CF reversed range'
    Assert-FrError (Invoke-FrAs $fr.Clerk GET "$frApi/cash-flow?periodFrom=$($fr.Jan)&periodTo=$($fr.Jan)&level=group:1") 400 'report.level_invalid' 'CF level'
    Assert-FrError (Invoke-FrAs $fr.Clerk GET "$frApi/cash-flow?periodFrom=$($fr.Jan)&periodTo=$($fr.Jan)&columns=x") 400 'report.columns_invalid' 'CF columns'
    Assert-FrError (Invoke-FrAs $fr.Clerk GET "$frApi/cash-flow?periodFrom=$($fr.Jan)&periodTo=$($fr.Jan)&comparative=previousYear&columns=branch") 400 'report.parameter_unsupported' 'CF comparative with branch columns'
    Assert-Equal 404 (Invoke-FrAs $fr.Clerk GET "$frApi/profit-and-loss?periodFrom=$([guid]::NewGuid())&periodTo=$($fr.Jan)").Code 'P&L unknown period'
    Assert-FrError (Invoke-FrAs $fr.Clerk GET "$frApi/balance-sheet") 400 'report.mode_invalid' 'BS without a date'
    Assert-FrError (Invoke-FrAs $fr.Clerk GET "$frApi/balance-sheet?asOf=2031-01-01") 400 'report.date_outside_calendar' 'BS date outside the calendar'
    Assert-FrError (Invoke-FrAs $fr.Clerk GET "$frApi/balance-sheet?asOf=2026-01-31&comparative=x") 400 'report.comparative_invalid' 'BS comparative kind (C4)'
    Assert-FrError (Invoke-FrAs $fr.Clerk GET "$frApi/balance-sheet?asOf=2026-01-31&level=x") 400 'report.level_invalid' 'BS level'
}

Invoke-TestCase 'FR-10' 'Trial Balance equals the Engine trial balance: as of period start / mid-period / period end, single period, account level and group depths 1 and 2, company-wide and branch B1, include-zero' {
    $cases = @(
        @{ R = 'asOf=2026-01-01'; E = 'asOf=2026-01-01' }, @{ R = 'asOf=2026-01-12'; E = 'asOf=2026-01-12' }, @{ R = 'asOf=2026-01-31'; E = 'asOf=2026-01-31' },
        @{ R = 'asOf=2026-02-28'; E = 'asOf=2026-02-28' }, @{ R = "periodFrom=$($fr.Feb)&periodTo=$($fr.Feb)"; E = "periodId=$($fr.Feb)" },
        @{ R = 'asOf=2026-02-28&level=group:1'; E = 'asOf=2026-02-28&level=group:1' }, @{ R = 'asOf=2026-02-28&level=group:2'; E = 'asOf=2026-02-28&level=group:2' },
        @{ R = "asOf=2026-02-28&unitIds=$($fr.B1)"; E = "asOf=2026-02-28&unitId=$($fr.B1)" }, @{ R = "periodFrom=$($fr.Jan)&periodTo=$($fr.Jan)&unitIds=$($fr.B2)"; E = "periodId=$($fr.Jan)&unitId=$($fr.B2)" },
        @{ R = 'asOf=2026-02-28&includeZero=true'; E = 'asOf=2026-02-28&includeZero=true' })
    foreach ($c in $cases) {
        $mine = Invoke-FrAs $fr.Clerk GET "$frApi/trial-balance?$($c.R)"
        $engine = Invoke-FrAs $fr.Clerk GET "$GatewayUrl/api/v1/accounts/trial-balance?$($c.E)"
        Assert-Equal 200 $mine.Code "reporting TB $($c.R) ($($mine.Body))"
        Assert-Equal 200 $engine.Code "engine TB $($c.E)"
        Assert-Equal (Format-FrTbRows $engine.Json.data.rows) (Format-FrTbRows $mine.Json.data.rows) "rows equal ($($c.R))"
        Assert-Equal "$($engine.Json.data.balanced)" "$($mine.Json.data.balanced)" "balanced flag ($($c.R))"
    }
    $t = (Invoke-FrAs $fr.Clerk GET "$frApi/trial-balance?asOf=2026-02-28").Json.data
    Assert-True ($t.balanced -and -not $t.branchFiltered) 'company-wide TB balanced, not branch-filtered'
    Assert-True ($t.meta.companyId -eq $fr.Company -and [bool]$t.meta.generatedAt -and $null -ne $t.meta.deadLetters) "meta present ($($t.meta | ConvertTo-Json -Compress))"
}

Invoke-TestCase 'FR-11' 'Trial Balance range (January-February) equals the Engine: closing = Engine as of the range end, period movement = Engine January + February; branch columns add up to each row' {
    $mine = (Invoke-FrAs $fr.Clerk GET "$frApi/trial-balance?periodFrom=$($fr.Jan)&periodTo=$($fr.Feb)&columns=branch").Json.data
    $end = (Invoke-FrAs $fr.Clerk GET "$GatewayUrl/api/v1/accounts/trial-balance?asOf=2026-02-28").Json.data.rows
    $jan = (Invoke-FrAs $fr.Clerk GET "$GatewayUrl/api/v1/accounts/trial-balance?periodId=$($fr.Jan)").Json.data.rows
    $febRows = (Invoke-FrAs $fr.Clerk GET "$GatewayUrl/api/v1/accounts/trial-balance?periodId=$($fr.Feb)").Json.data.rows
    foreach ($row in $mine.rows) {
        $e = @($end | Where-Object code -eq $row.code)[0]
        $mv = @(@($jan) + @($febRows) | Where-Object code -eq $row.code)
        Assert-Equal "$(Format-FrAmount $e.closingDebit)|$(Format-FrAmount $e.closingCredit)" "$(Format-FrAmount $row.closingDebit)|$(Format-FrAmount $row.closingCredit)" "closing of $($row.code)"
        Assert-Equal "$(Format-FrAmount (($mv | Measure-Object periodDebit -Sum).Sum))|$(Format-FrAmount (($mv | Measure-Object periodCredit -Sum).Sum))" "$(Format-FrAmount $row.periodDebit)|$(Format-FrAmount $row.periodCredit)" "movement of $($row.code)"
        $branchNet = ($row.branches | ForEach-Object { [decimal]$_.closingDebit - [decimal]$_.closingCredit } | Measure-Object -Sum).Sum
        Assert-Equal (Format-FrAmount ([decimal]$row.closingDebit - [decimal]$row.closingCredit)) (Format-FrAmount $branchNet) "branch columns of $($row.code)"
    }
    Assert-Equal 'range' $mine.mode 'mode'
}

Invoke-TestCase 'FR-20' 'Ledgers equal the Engine ledger (opening, every line in order, running balance, closing) across pages, company-wide and for B1; party filter; journal ids present' {
    foreach ($unit in @($null, $fr.B1)) {
        $eu = if ($unit) { "&unitId=$unit" } else { '' }; $ru = if ($unit) { "&unitIds=$unit" } else { '' }
        $engineLines = @(); $mineLines = @()
        foreach ($page in 1..3) {
            $e = (Invoke-FrAs $fr.Clerk GET "$GatewayUrl/api/v1/accounts/ledger?accountId=$($fr.Bank)&from=2026-01-01&to=2026-02-28&pageNumber=$page&pageSize=2$eu").Json.data
            $m = (Invoke-FrAs $fr.Clerk GET "$frApi/account-ledger?accountId=$($fr.Bank)&from=2026-01-01&to=2026-02-28&pageNumber=$page&pageSize=2$ru").Json.data
            $engineLines += @($e.lines.items); $mineLines += @($m.lines.items)
            if ($page -eq 1) {
                Assert-Equal "$(Format-FrAmount $e.openingBalance)|$(Format-FrAmount $e.totalDebit)|$(Format-FrAmount $e.totalCredit)|$(Format-FrAmount $e.closingBalance)|$($e.lines.totalCount)" `
                    "$(Format-FrAmount $m.accounts[0].openingBalance)|$(Format-FrAmount $m.accounts[0].totalDebit)|$(Format-FrAmount $m.accounts[0].totalCredit)|$(Format-FrAmount $m.accounts[0].closingBalance)|$($m.lines.totalCount)" "totals ($unit)"
            }
        }
        $fmt = { param($l) '{0}|{1}|{2}|{3}|{4}|{5}' -f $l.postingDate, $l.journalNumber, $l.lineNo, (Format-FrAmount $l.debit), (Format-FrAmount $l.credit), (Format-FrAmount $l.runningBalance) }
        Assert-Equal (($engineLines | ForEach-Object { & $fmt $_ }) -join ';') (($mineLines | ForEach-Object { & $fmt $_ }) -join ';') "lines, order and running balance ($unit)"
        Assert-True (@($mineLines | Where-Object { -not $_.journalId }).Count -eq 0) 'journal ids present'
    }
    $p = (Invoke-FrAs $fr.Clerk GET "$frApi/account-ledger?accountId=$($fr.Receivable)&from=2026-01-01&to=2026-02-28&partyId=$($fr.Customer)").Json.data
    Assert-Equal "2|RT reports customer|$(Format-FrAmount 150)" "$($p.lines.totalCount)|$($p.lines.items[0].partyName)|$(Format-FrAmount $p.accounts[0].closingBalance)" 'party filter'
    $g = (Invoke-FrAs $fr.Clerk GET "$frApi/general-ledger?periodFrom=$($fr.Jan)&periodTo=$($fr.Feb)&pageSize=100").Json.data
    Assert-Equal (Get-SqlScalar "select count(*) from engine.gl_entries where organization_id = '$($fr.Company)' and posting_date between '2026-01-01' and '2026-02-28';" 'nexora_acct_engine') "$($g.lines.totalCount)" 'general ledger covers every line of the range'
}

Invoke-TestCase 'FR-24' 'Ordering and collation: both databases use the same collation and provider; ledger order equals the Engine order for several journals on one date' {
    $collations = Get-SqlScalar "select string_agg(datname||'='||datcollate||'/'||datlocprovider::text, ',' order by datname) from pg_database where datname in ('nexora_acct_engine','nexora_reporting');" 'nexora_reporting'
    $parts = $collations -split ','
    Assert-Equal ($parts[0] -replace '^[^=]+=', '') ($parts[1] -replace '^[^=]+=', '') "same collation ($collations)"
    foreach ($i in 1..3) { Invoke-FrJournal @((New-FrLine $fr.Cash (10 + $i) 0 $fr.B1), (New-FrLine $fr.Capital 0 (10 + $i) $fr.B1)) '2026-02-20' $fr.B1 | Out-Null }
    Wait-FrInSync
    $e = (Invoke-FrAs $fr.Clerk GET "$GatewayUrl/api/v1/accounts/ledger?accountId=$($fr.Cash)&from=2026-02-20&to=2026-02-20&pageSize=50").Json.data.lines.items
    $m = (Invoke-FrAs $fr.Clerk GET "$frApi/account-ledger?accountId=$($fr.Cash)&from=2026-02-20&to=2026-02-20&pageSize=50").Json.data.lines.items
    Assert-Equal (($e | ForEach-Object { "$($_.journalNumber):$($_.lineNo)" }) -join ',') (($m | ForEach-Object { "$($_.journalNumber):$($_.lineNo)" }) -join ',') 'same order as the Engine'
}

Invoke-TestCase 'FR-21' 'Row cap (Reporting:InteractiveMaxRows = 60 in tests): 60 ledger lines answer 200, 61 answer 413 report.too_large with rowCount and limit' {
    $lines = @(1..60 | ForEach-Object { New-FrLine $fr.Cash 1 0 $fr.B1 }) + @(New-FrLine $fr.Capital 0 60 $fr.B1)
    Invoke-FrJournal $lines '2026-02-25' $fr.B1 | Out-Null
    Invoke-FrJournal @((New-FrLine $fr.Cash 1 0 $fr.B1), (New-FrLine $fr.Capital 0 1 $fr.B1)) '2026-02-26' $fr.B1 | Out-Null
    Wait-FrInSync
    Assert-Equal 200 (Invoke-FrAs $fr.Clerk GET "$frApi/account-ledger?accountId=$($fr.Cash)&from=2026-02-25&to=2026-02-25").Code '60 lines allowed'
    $r = Invoke-FrAs $fr.Clerk GET "$frApi/account-ledger?accountId=$($fr.Cash)&from=2026-02-25&to=2026-02-26"
    Assert-FrError $r 413 'report.too_large' '61 lines'
    Assert-Equal "61|$frCap" "$($r.Json.data.rowCount)|$($r.Json.data.limit)" 'row count and limit in the answer'
}

Invoke-TestCase 'FR-22' 'Ledger-first: an account and a period missing from the reference data (removed for the test) never drop rows: TB shows an unsynchronised row with the same totals, P&L / BS put it on UNCLASSIFIED with exact profit and check, account / general ledger answer with placeholders, an id without rows is 404, a branch user without those rows gets 404; the re-read restores names' {
    $before = Invoke-FrAs $fr.Clerk GET "$frApi/trial-balance?asOf=2026-02-28"
    $plUrl = "$frApi/profit-and-loss?periodFrom=$($fr.Jan)&periodTo=$($fr.Feb)&level=account"
    $plBefore = (Invoke-FrAs $fr.Clerk GET $plUrl).Json.data
    Invoke-Sql "delete from reporting.accounts where id = '$($fr.Rent)';" -Database $frDb | Out-Null
    try {
        # (b) statements put the unsynchronised account on UNCLASSIFIED; profit and check stay exact
        $pl = (Invoke-FrAs $fr.Clerk GET $plUrl).Json.data
        $unc = Get-FrLine $pl 'UNCLASSIFIED'
        Assert-True ($null -ne $unc -and @($unc.accounts | Where-Object { $_.isUnsynchronised -and $_.id -eq $fr.Rent }).Count -eq 1) "P&L: Rent on UNCLASSIFIED ($(Format-FrLines $pl))"
        Assert-Equal "$(Format-FrAmount $plBefore.netProfit)|$(Format-FrAmount $plBefore.netProfit)" "$(Format-FrAmount $pl.netProfit)|$(Format-FrAmount (Get-FrLine $pl 'PROFIT_FOR_THE_PERIOD').amount)" 'P&L profit exact'
        $bs = (Invoke-FrAs $fr.Clerk GET "$frApi/balance-sheet?asOf=2026-02-28").Json.data
        Assert-Equal "True|$(Format-FrAmount 0)" "$($bs.checkPassed)|$(Format-FrAmount $bs.check)" "BS check exact with the unsynchronised account ($(Format-FrLines $bs))"
        Assert-True ($pl.meta.referenceDataPending -and $bs.meta.referenceDataPending) 'statements flag referenceDataPending'
        $tb = (Invoke-FrAs $fr.Clerk GET "$frApi/trial-balance?asOf=2026-02-28").Json.data
        $row = @($tb.rows | Where-Object id -eq $fr.Rent)[0]
        Assert-True ($row.isUnsynchronised -and $row.code -eq '?') "unsynchronised row ($($row.code))"
        Assert-Equal "$(Format-FrAmount $before.Json.data.totals.closingDebit)|$(Format-FrAmount $before.Json.data.totals.closingCredit)" "$(Format-FrAmount $tb.totals.closingDebit)|$(Format-FrAmount $tb.totals.closingCredit)" 'totals unchanged (nothing dropped)'
        Assert-True $tb.meta.referenceDataPending 'referenceDataPending flag'
        $al = Invoke-FrAs $fr.Clerk GET "$frApi/account-ledger?accountId=$($fr.Rent)&from=2026-01-01&to=2026-02-28"
        Assert-Equal 200 $al.Code "account ledger of the unsynchronised account ($($al.Body))"
        Assert-Equal "True|?|2" "$($al.Json.data.accounts[0].isUnsynchronised)|$($al.Json.data.accounts[0].code)|$($al.Json.data.lines.totalCount)" 'placeholder details and rows'
        Assert-Equal 200 (Invoke-FrAs $fr.Clerk GET "$frApi/general-ledger?from=2026-01-01&to=2026-02-28&accountIds=$($fr.Rent)").Code 'general ledger with the unsynchronised id'
        Assert-Equal 404 (Invoke-FrAs $fr.Clerk GET "$frApi/account-ledger?accountId=$([guid]::NewGuid())&from=2026-01-01&to=2026-02-28").Code 'an id without account and rows is 404'
        # Utilities has rows in B2 only: the branch user (B1) must not learn that the unsynchronised id has postings.
        Invoke-Sql "delete from reporting.accounts where id = '$($fr.Utilities)';" -Database $frDb | Out-Null
        Assert-Equal 404 (Invoke-FrAs $fr.Branch GET "$frApi/account-ledger?accountId=$($fr.Utilities)&from=2026-01-01&to=2026-02-28").Code 'branch user: unsynchronised id without rows in scope is 404'
        Assert-Equal 200 (Invoke-FrAs $fr.Clerk GET "$frApi/account-ledger?accountId=$($fr.Utilities)&from=2026-01-01&to=2026-02-28").Code 'company user: the same id answers with its rows'
    }
    finally {
        Invoke-Sql "update reporting.reporting_companies set chart_sync_requested_at = now() where organization_id = '$($fr.Company)';" -Database $frDb | Out-Null
    }
    Wait-Until { (Get-FrScalar "select count(*) from reporting.accounts where id in ('$($fr.Rent)','$($fr.Utilities)');") -eq '2' } 60 'chart re-read restored the accounts'
    $period = Get-FrScalar "select id from reporting.financial_periods where id = '$($fr.Feb)';"
    $tbBefore = Format-FrTbRows (Invoke-FrAs $fr.Clerk GET "$frApi/trial-balance?asOf=2026-02-28").Json.data.rows
    Invoke-Sql "delete from reporting.financial_periods where id = '$($fr.Feb)';" -Database $frDb | Out-Null
    try { Assert-Equal $tbBefore (Format-FrTbRows (Invoke-FrAs $fr.Clerk GET "$frApi/trial-balance?asOf=2026-02-28").Json.data.rows) 'February rows taken by posting date while the period is unknown' }
    finally { Invoke-Sql "update reporting.reporting_companies set calendar_sync_requested_at = now() where organization_id = '$($fr.Company)';" -Database $frDb | Out-Null }
    Wait-Until { (Get-FrScalar "select count(*) from reporting.financial_periods where id = '$($fr.Feb)';") -eq '1' } 60 'calendar re-read restored the period'
}

Invoke-TestCase 'FR-23' 'Dead-letter metadata (X3 option A): a reference event of company A dead-lettered (test-only trigger) shows in A''s reports only (deadLetters.reference >= 1), company B sees 0; after the replay A shows 0 again' {
    $groupId = Get-SqlScalar "select id from acctcfg.account_groups where organization_id = '$($fr.Company)' and code = '1130';" 'nexora_acct_config'
    $fn = "rt_fr23_fail_$frTag"
    Invoke-Sql "create function reporting.$fn() returns trigger language plpgsql as `$`$ begin raise exception 'FR-23 test failure'; end `$`$; create trigger $fn before update on reporting.account_groups for each row when (new.id = '$groupId') execute function reporting.$fn();" -Database $frDb | Out-Null
    $dropped = $false
    try {
        $g = (Invoke-FrAs $fr.Clerk GET "$GatewayUrl/api/v1/accounts/chart/groups/$groupId").Json.data
        Assert-Equal 200 (Invoke-FrAs $fr.Clerk PUT "$GatewayUrl/api/v1/accounts/chart/groups/$groupId" @{ code = $g.code; name = "$($g.name) FR23"; sortOrder = $g.sortOrder; rowVersion = $g.rowVersion }).Code 'group renamed'
        Wait-Until { $script:FrDead = Get-FrScalar "select id from wolverine.wolverine_dead_letters where encode(body, 'escape') like '%$groupId%' order by failed_at desc limit 1;"; [bool]$script:FrDead } 60 'rename dead-lettered'
        $a = (Invoke-FrAs $fr.Clerk GET "$frApi/trial-balance?asOf=2026-01-31").Json.data.meta.deadLetters
        $b = (Invoke-FrAs $fr.Stranger GET "$frApi/general-ledger?from=2026-01-01&to=2026-01-31").Json.data.meta.deadLetters
        Assert-True ([int]$a.reference -ge 1) "company A sees its dead letter ($($a | ConvertTo-Json -Compress))"
        Assert-Equal '0|0' "$($b.ledger)|$($b.reference)" 'company B sees none of company A''s dead letters'
        Invoke-Sql "drop trigger $fn on reporting.account_groups; drop function reporting.$fn();" -Database $frDb | Out-Null
        $dropped = $true
        Assert-Equal 202 (Invoke-Api POST "$ReportingUrl/api/v1/admin/dead-letters/$($script:FrDead)/replay").Code 'replay accepted'
        Wait-Until { (Get-FrScalar "select count(*) from wolverine.wolverine_dead_letters where id = '$($script:FrDead)';") -eq '0' } 60 'dead letter removed'
        Wait-Until { [int](Invoke-FrAs $fr.Clerk GET "$frApi/trial-balance?asOf=2026-01-31").Json.data.meta.deadLetters.reference -eq 0 } 30 'no dead letter shown after the replay'
    }
    finally {
        if (-not $dropped) { Invoke-Sql "drop trigger if exists $fn on reporting.account_groups; drop function if exists reporting.$fn();" -Database $frDb -AllowFailure | Out-Null }
    }
}

Invoke-TestCase 'FR-25' 'Consistency during concurrent posting: six journals posted at the same moment as twelve report requests; every Trial Balance balances and every ledger account satisfies opening + debits - credits = closing and its last running balance' {
    $ids = @(1..6 | ForEach-Object { New-FrApprovedJournal @((New-FrLine $fr.Bank (20 + $_) 0 $fr.B1), (New-FrLine $fr.Capital 0 (20 + $_) $fr.B1)) '2026-02-27' $fr.B1 })
    $requests = @($ids | ForEach-Object { @{ User = $fr.Clerk; Method = 'POST'; Url = "$GatewayUrl/api/v1/accounts/journals/$_/post"; Body = $null } })
    foreach ($i in 1..6) { $requests += @{ User = $fr.Clerk; Method = 'GET'; Url = "$frApi/trial-balance?asOf=2026-02-28" }; $requests += @{ User = $fr.Clerk; Method = 'GET'; Url = "$frApi/account-ledger?accountId=$($fr.Bank)&from=2026-02-01&to=2026-02-28&pageSize=100" } }
    $answers = Invoke-FrParallel $requests
    Assert-Equal 6 @($answers | Select-Object -First 6 | Where-Object Code -eq 200).Count 'six postings'
    foreach ($a in ($answers | Select-Object -Skip 6)) {
        Assert-Equal 200 $a.Code "report ($($a.Text.Substring(0, [Math]::Min(200, $a.Text.Length))))"
        $d = ($a.Text | ConvertFrom-Json).data
        if ($d.totals) { Assert-Equal (Format-FrAmount $d.totals.closingDebit) (Format-FrAmount $d.totals.closingCredit) 'TB balanced in its snapshot' }
        else {
            $acc = $d.accounts[0]
            Assert-Equal (Format-FrAmount ([decimal]$acc.openingBalance + [decimal]$acc.totalDebit - [decimal]$acc.totalCredit)) (Format-FrAmount $acc.closingBalance) 'ledger opening + movement = closing'
            if (@($d.lines.items).Count -gt 0) { Assert-Equal (Format-FrAmount $acc.closingBalance) (Format-FrAmount @($d.lines.items)[-1].runningBalance) 'last running balance = closing' }
        }
    }
    Wait-FrInSync
}

Invoke-TestCase 'FR-26' 'Consistency during a rebuild: reports requested while a rebuild waits before its swap and after it equal the baseline (apart from freshness fields)' {
    $tb = "$frApi/trial-balance?periodFrom=$($fr.Jan)&periodTo=$($fr.Feb)&columns=branch"
    $baseline = Get-FrStable (Invoke-FrAs $fr.Clerk GET $tb)
    $r = Invoke-FrAs $fr.Clerk POST "$frApi/projections/rebuild" @{ reason = 'RT reports during a rebuild' }
    Assert-Equal 202 $r.Code "rebuild requested ($($r.Body))"
    $run = $r.Json.data.runId
    # R-C4-a: held in the Development pause until the report has been read, however long that takes under load.
    Assert-Equal 200 (Invoke-FrAs $fr.Clerk POST "$frApi/projections/rebuild-runs/$run/test-hold").Code 'rebuild held in its test pause'
    Wait-Until { @((Get-ServiceLog 'reporting') -match "Rebuild run ${run}: Development test pause").Count -ge 1 } 60 'rebuild paused before its swap'
    Assert-Equal $baseline (Get-FrStable (Invoke-FrAs $fr.Clerk GET $tb)) 'during the rebuild'
    Assert-Equal 'Running' (Get-FrScalar "select status from reporting.rebuild_runs where id = '$run';") 'the report was read before the swap'
    Assert-Equal 200 (Invoke-FrAs $fr.Clerk POST "$frApi/projections/rebuild-runs/$run/test-release").Code 'rebuild released'
    Assert-Equal 'Completed' (Wait-FrRun 'rebuild_runs' $r.Json.data.runId @('Completed', 'Failed')) 'rebuild completed'
    Assert-Equal $baseline (Get-FrStable (Invoke-FrAs $fr.Clerk GET $tb)) 'after the swap'
}

Invoke-TestCase 'FR-27' 'Rebuild equivalence: every endpoint and mode answers the same before and after a rebuild (freshness fields excluded); FR-28: every column of ledger_lines and period_balances is the same' {
    $urls = @("$frApi/trial-balance?asOf=2026-02-28", "$frApi/trial-balance?periodFrom=$($fr.Jan)&periodTo=$($fr.Feb)&level=group:1&columns=branch", "$frApi/trial-balance?asOf=2026-01-31&unitIds=$($fr.B1)",
        "$frApi/general-ledger?periodFrom=$($fr.Jan)&periodTo=$($fr.Jan)&pageSize=100", "$frApi/account-ledger?accountId=$($fr.Bank)&from=2026-01-01&to=2026-02-28&pageSize=100",
        "$frApi/account-ledger?accountId=$($fr.Receivable)&from=2026-01-01&to=2026-02-28&partyId=$($fr.Customer)",
        "$frApi/profit-and-loss?periodFrom=$($fr.Jan)&periodTo=$($fr.Feb)&level=account&columns=branch", "$frApi/balance-sheet?asOf=2026-02-28&level=account",
        "$frApi/balance-sheet?asOf=2026-01-31&unitIds=$($fr.B2)", "$frApi/cash-flow?periodFrom=$($fr.Jan)&periodTo=$($fr.Feb)&level=account&columns=branch",
        "$frApi/profit-and-loss?periodFrom=$($fr.Feb)&periodTo=$($fr.Feb)&level=account&comparative=previousPeriod")
    $before = @($urls | ForEach-Object { Get-FrStable (Invoke-FrAs $fr.Clerk GET $_) })
    $lines = "select md5(string_agg(row(l.*)::text, ',' order by gl_entry_id)) from reporting.ledger_lines l where organization_id = '$($fr.Company)';"
    $balances = "select md5(string_agg(row(b.*)::text, ',' order by ledger_account_id, period_id, organization_unit_id, journal_class)) from reporting.period_balances b where organization_id = '$($fr.Company)';"
    $rowsBefore = "$(Get-FrScalar $lines)|$(Get-FrScalar $balances)"
    $r = Invoke-FrAs $fr.Clerk POST "$frApi/projections/rebuild" @{ reason = 'RT rebuild equivalence of reports' }
    Assert-Equal 'Completed' (Wait-FrRun 'rebuild_runs' $r.Json.data.runId @('Completed', 'Failed')) 'rebuild completed'
    for ($i = 0; $i -lt $urls.Count; $i++) { Assert-Equal $before[$i] (Get-FrStable (Invoke-FrAs $fr.Clerk GET $urls[$i])) "same answer after the rebuild: $($urls[$i])" }
    Assert-Equal $rowsBefore "$(Get-FrScalar $lines)|$(Get-FrScalar $balances)" 'FR-28: every column of the live rows equals the rebuilt rows'
}

Invoke-TestCase 'FR-30' 'Isolation for every endpoint: branch user sees B1 only (equal to the company user filtered to B1), foreign unitIds 403, no permission 403, another company never sees A, layout configure 403 for a branch user, scope never bypassed' {
    $company = Format-FrTbRows (Invoke-FrAs $fr.Clerk GET "$frApi/trial-balance?asOf=2026-02-28&unitIds=$($fr.B1)").Json.data.rows
    $branch = (Invoke-FrAs $fr.Branch GET "$frApi/trial-balance?asOf=2026-02-28").Json.data
    Assert-Equal $company (Format-FrTbRows $branch.rows) 'branch user TB = company TB filtered to B1'
    Assert-True $branch.branchFiltered 'branchFiltered'
    $gl = (Invoke-FrAs $fr.Branch GET "$frApi/general-ledger?from=2026-01-01&to=2026-01-31&pageSize=100").Json.data.lines.items
    Assert-Equal 0 @($gl | Where-Object unitId -ne $fr.B1).Count 'general ledger lines of B1 only'
    $al = (Invoke-FrAs $fr.Branch GET "$frApi/account-ledger?accountId=$($fr.Bank)&from=2026-01-01&to=2026-02-28&pageSize=100").Json.data.lines.items
    Assert-Equal 0 @($al | Where-Object unitId -ne $fr.B1).Count 'account ledger lines of B1 only'
    $plUrl = "$frApi/profit-and-loss?periodFrom=$($fr.Jan)&periodTo=$($fr.Feb)&level=account"
    $companyPl = (Invoke-FrAs $fr.Clerk GET "$plUrl&unitIds=$($fr.B1)").Json.data
    $branchPl = (Invoke-FrAs $fr.Branch GET $plUrl).Json.data
    Assert-Equal (Format-FrLines $companyPl) (Format-FrLines $branchPl) 'branch user P&L = company P&L filtered to B1'
    $companyBs = (Invoke-FrAs $fr.Clerk GET "$frApi/balance-sheet?asOf=2026-02-28&unitIds=$($fr.B1)").Json.data
    $branchBs = (Invoke-FrAs $fr.Branch GET "$frApi/balance-sheet?asOf=2026-02-28").Json.data
    Assert-Equal (Format-FrLines $companyBs) (Format-FrLines $branchBs) 'branch user BS = company BS filtered to B1'
    Assert-True ($branchPl.branchFiltered -and $branchBs.branchFiltered) 'statements branchFiltered'
    foreach ($url in "$frApi/trial-balance?asOf=2026-02-28&unitIds=$($fr.B2)", "$frApi/general-ledger?from=2026-01-01&to=2026-02-28&unitIds=$($fr.B2)", "$frApi/account-ledger?accountId=$($fr.Bank)&from=2026-01-01&to=2026-02-28&unitIds=$($fr.B2)",
        "$plUrl&unitIds=$($fr.B2)", "$frApi/balance-sheet?asOf=2026-02-28&unitIds=$($fr.B2)") {
        Assert-FrError (Invoke-FrAs $fr.Branch GET $url) 403 'data_scope.denied' "foreign unit: $url"
    }
    # C3 follow-up: a data-scope denial is a business failure - answered at once (no retry cooldowns, about 1.6 s) and not logged as an error.
    $errorsBefore = @((Get-ServiceLog 'reporting') -match 'DataScopeDeniedException').Count
    $watch = [Diagnostics.Stopwatch]::StartNew()
    $denied = Invoke-FrAs $fr.Branch GET "$frApi/trial-balance?asOf=2026-02-28&unitIds=$($fr.B2)"
    $watch.Stop()
    Assert-Equal 403 $denied.Code 'denied'
    Assert-True ($watch.ElapsedMilliseconds -lt 1200) "403 answered without retries ($($watch.ElapsedMilliseconds) ms)"
    Start-Sleep -Milliseconds 500
    Assert-Equal $errorsBefore @((Get-ServiceLog 'reporting') -match 'DataScopeDeniedException').Count 'no error / stack trace logged for the denial'
    foreach ($url in "$frApi/trial-balance?asOf=2026-02-28", "$frApi/general-ledger?from=2026-01-01&to=2026-02-28", "$frApi/account-ledger?accountId=$($fr.Bank)&from=2026-01-01&to=2026-02-28", "$frApi/layouts?kind=BS",
        $plUrl, "$frApi/balance-sheet?asOf=2026-02-28") {
        Assert-Equal 403 (Invoke-FrAs $fr.NoPerm GET $url).Code "no permission: $url"
    }
    Assert-Equal 403 (Invoke-FrAs $fr.Viewer POST "$frApi/layouts/BS/customise").Code 'viewer cannot customise'
    Assert-FrError (Invoke-FrAs $fr.Branch POST "$frApi/layouts/BS/customise") 403 'data_scope.denied' 'branch user cannot customise (X5)'
    Assert-Equal 404 (Invoke-FrAs $fr.Stranger GET "$frApi/account-ledger?accountId=$($fr.Bank)&from=2026-01-01&to=2026-02-28").Code "another company cannot read company A's account"
}

Invoke-TestCase 'FR-31' 'Drift: a tampered balance makes the reconciliation Drift; reports are served with reconciliationStatus = Drift; a rebuild repairs it' {
    Invoke-Sql "update reporting.period_balances set debit_total = debit_total + 1 where organization_id = '$($fr.Company)' and ledger_account_id = '$($fr.Bank)' and period_id = '$($fr.Jan)' and organization_unit_id = '$($fr.B1)';" -Database $frDb | Out-Null
    $d = Invoke-FrAs $fr.Clerk POST "$frApi/projections/reconcile"
    Assert-Equal 'Drift' (Wait-FrRun 'reconciliation_runs' $d.Json.data.runId @('Matched', 'Drift', 'Failed')) 'drift'
    $tb = Invoke-FrAs $fr.Clerk GET "$frApi/trial-balance?asOf=2026-02-28"
    Assert-Equal '200|Drift' "$($tb.Code)|$($tb.Json.data.meta.reconciliationStatus)" 'report served with the drift status (D10)'
    $r = Invoke-FrAs $fr.Clerk POST "$frApi/projections/rebuild" @{ reason = 'RT repair the tampered balance' }
    Assert-Equal 'Completed' (Wait-FrRun 'rebuild_runs' $r.Json.data.runId @('Completed', 'Failed')) 'rebuild completed'
    $m = Invoke-FrAs $fr.Clerk POST "$frApi/projections/reconcile"
    Assert-Equal 'Matched' (Wait-FrRun 'reconciliation_runs' $m.Json.data.runId @('Matched', 'Drift', 'Failed')) 'matched again'
}

Invoke-TestCase 'FR-32' 'Reference drift: a damaged account classification makes the reconciliation Drift (kind Reference); reports show Drift; after the automatic re-read the next reconciliation is Matched' {
    Invoke-Sql "update reporting.accounts set statement_classification_code = 'NON_CURRENT_ASSET' where id = '$($fr.Bank)';" -Database $frDb | Out-Null
    $d = Invoke-FrAs $fr.Clerk POST "$frApi/projections/reconcile"
    Assert-Equal 'Drift' (Wait-FrRun 'reconciliation_runs' $d.Json.data.runId @('Matched', 'Drift', 'Failed')) 'drift'
    Assert-Equal 'Reference' (Get-FrScalar "select string_agg(distinct kind, ',') from reporting.reconciliation_differences where run_id = '$($d.Json.data.runId)';") 'a Reference difference'
    Assert-Equal 'Drift' (Invoke-FrAs $fr.Clerk GET "$frApi/trial-balance?asOf=2026-02-28").Json.data.meta.reconciliationStatus 'reports show Drift'
    Wait-Until { (Get-FrScalar "select statement_classification_code from reporting.accounts where id = '$($fr.Bank)';") -eq 'CURRENT_ASSET' } 60 'automatic re-read repaired the classification'
    $m = Invoke-FrAs $fr.Clerk POST "$frApi/projections/reconcile"
    Assert-Equal 'Matched' (Wait-FrRun 'reconciliation_runs' $m.Json.data.runId @('Matched', 'Drift', 'Failed')) 'matched again'
}

Invoke-TestCase 'FR-02' 'Layout APIs: kind invalid 400; customise 201 (copy of the effective standard, audited Report), again 409 layout.already_customised; a standard is read-only (409); on the copy: valid edit 200 (audited), stale row version 409, invalid formula / tree / ambiguous account 400, validate 200 with the Unclassified warning, another company 404; reset 200 answers the standard now in use (audited); a parent from another layout is refused by the database' {
    Assert-FrError (Invoke-FrAs $fr.Clerk GET "$frApi/layouts?kind=XX") 400 'layout.kind_invalid' 'unknown kind'
    # C4: CF is a layout kind; the IFRS CF standard (G2-C4) is the effective layout and read-only.
    $cfStandard = Invoke-FrAs $fr.Clerk GET "$frApi/layouts?kind=CF"
    Assert-Equal '200|IFRS|True|True' "$($cfStandard.Code)|$($cfStandard.Json.data.standard)|$($cfStandard.Json.data.isStandard)|$($cfStandard.Json.data.validation.valid)" 'effective CF layout is the IFRS standard'
    Assert-FrError (Invoke-FrAs $fr.Clerk PUT "$frApi/layouts/$($cfStandard.Json.data.id)" @{ lines = @(); rowVersion = $cfStandard.Json.data.rowVersion }) 409 'layout.standard_read_only' 'CF standard edit'
    $standard = (Invoke-FrAs $fr.Clerk GET "$frApi/layouts?kind=BS").Json.data
    $c = Invoke-FrAs $fr.Clerk POST "$frApi/layouts/BS/customise"
    Assert-Equal 201 $c.Code "customise ($($c.Body))"
    $layoutId = $c.Json.data.id
    $other = [guid]::NewGuid().ToString(); $otherLine = [guid]::NewGuid().ToString()
    try {
        Assert-Equal "False|$($standard.id)|$($standard.lines.Count)" "$($c.Json.data.isStandard)|$($c.Json.data.sourceLayoutId)|$($c.Json.data.lines.Count)" 'copy of the effective standard'
        Assert-Equal $layoutId (Invoke-FrAs $fr.Clerk GET "$frApi/layouts?kind=BS").Json.data.id 'the copy is now the effective layout'
        Assert-FrError (Invoke-FrAs $fr.Clerk POST "$frApi/layouts/BS/customise") 409 'layout.already_customised' 'customise twice'
        Assert-FrError (Invoke-FrAs $fr.Clerk PUT "$frApi/layouts/$($standard.id)" @{ lines = @(); rowVersion = $standard.rowVersion }) 409 'layout.standard_read_only' 'standard edit'
        Assert-FrError (Invoke-FrAs $fr.Clerk POST "$frApi/layouts/$($standard.id)/reset") 409 'layout.standard_read_only' 'standard reset'
        Invoke-Sql ("insert into reporting.statement_layouts (id, organization_id, statement_kind, standard_code, name, version, active, created_at, created_by) values ('$other', '$($fr.Other)', 'BS', 'IFRS', 'RT other copy', 1, true, now(), 'rt'); " +
            "insert into reporting.statement_layout_lines (id, layout_id, code, sort_order, line_kind, label, sign, non_cash, show_when_zero) values ('$otherLine', '$other', 'X', 1, 'Heading', 'X', 'AsIs', false, true);") -Database $frDb | Out-Null
        $bad = Invoke-Sql "insert into reporting.statement_layout_lines (id, layout_id, parent_line_id, code, sort_order, line_kind, label, sign, non_cash, show_when_zero) values ('$([guid]::NewGuid())', '$layoutId', '$otherLine', 'Y', 1, 'Heading', 'Y', 'AsIs', false, true);" -Database $frDb -AllowFailure
        Assert-True ($bad.Code -ne 0 -and $bad.Output -like '*fk_statement_layout_lines_parent*') "parent from another layout refused by the database ($($bad.Output))"
        $lines = @(
            @{ code = 'ASSETS'; parentCode = $null; sortOrder = 1; lineKind = 'Accounts'; label = 'Assets'; classificationCodes = @('CURRENT_ASSET', 'NON_CURRENT_ASSET'); sign = 'AsIs'; formula = $null },
            @{ code = 'LIAB'; parentCode = $null; sortOrder = 2; lineKind = 'Accounts'; label = 'Liabilities'; classificationCodes = @('CURRENT_LIABILITY', 'NON_CURRENT_LIABILITY'); sign = 'Reverse'; formula = $null },
            @{ code = 'CP'; parentCode = $null; sortOrder = 3; lineKind = 'CurrentProfit'; label = 'Profit not yet closed'; sign = 'AsIs'; formula = $null },
            @{ code = 'CHECK'; parentCode = $null; sortOrder = 4; lineKind = 'Check'; label = 'Check'; sign = 'AsIs'; formula = '+ASSETS -LIAB -CP +UNCLASSIFIED' })
        $ok = Invoke-FrAs $fr.Clerk PUT "$frApi/layouts/$layoutId" @{ lines = $lines; rowVersion = $c.Json.data.rowVersion }
        Assert-Equal 200 $ok.Code "valid edit ($($ok.Body))"
        Assert-True (@($ok.Json.data.validation.warnings | Where-Object code -eq 'layout.unclassified_accounts').Count -eq 1) 'equity accounts on no line: Unclassified warning'
        Assert-Equal 409 (Invoke-FrAs $fr.Clerk PUT "$frApi/layouts/$layoutId" @{ lines = $lines; rowVersion = $c.Json.data.rowVersion }).Code 'stale row version'
        $rv = $ok.Json.data.rowVersion
        $formula = @($lines[0], $lines[1], $lines[2], @{ code = 'CHECK'; sortOrder = 4; lineKind = 'Check'; label = 'Check'; sign = 'AsIs'; formula = '+ASSETS -NOPE' })
        Assert-FrError (Invoke-FrAs $fr.Clerk PUT "$frApi/layouts/$layoutId" @{ lines = $formula; rowVersion = $rv }) 400 'layout.formula_invalid' 'unknown formula code'
        $tree = @($lines[0], $lines[1], $lines[2], @{ code = 'CHECK'; parentCode = 'MISSING'; sortOrder = 4; lineKind = 'Check'; label = 'Check'; sign = 'AsIs'; formula = '+ASSETS' })
        Assert-FrError (Invoke-FrAs $fr.Clerk PUT "$frApi/layouts/$layoutId" @{ lines = $tree; rowVersion = $rv }) 400 'layout.tree_invalid' 'unknown parent'
        $ambiguous = @($lines) + @(@{ code = 'BANK'; sortOrder = 5; lineKind = 'Accounts'; label = 'Bank again'; accountIds = @($fr.Bank); sign = 'AsIs' })
        Assert-FrError (Invoke-FrAs $fr.Clerk PUT "$frApi/layouts/$layoutId" @{ lines = $ambiguous; rowVersion = $rv }) 400 'layout.account_ambiguous' 'account on two lines'
        $v = Invoke-FrAs $fr.Viewer POST "$frApi/layouts/$layoutId/validate"
        Assert-Equal '200|True' "$($v.Code)|$($v.Json.data.valid)" 'validate'
        Assert-Equal 404 (Invoke-FrAs $fr.Stranger GET "$frApi/layouts/$layoutId").Code 'another company cannot open the copy'
        $bs = (Invoke-FrAs $fr.Clerk GET "$frApi/balance-sheet?asOf=2026-02-28").Json.data
        Assert-Equal "True|True|$(Format-FrAmount 0)" "$($bs.layout.isCompanyLayout)|$($bs.checkPassed)|$(Format-FrAmount $bs.check)" "the balance sheet uses the company copy; equity on UNCLASSIFIED keeps the check exact ($(Format-FrLines $bs))"
        $reset = Invoke-FrAs $fr.Clerk POST "$frApi/layouts/$layoutId/reset"
        Assert-Equal 200 $reset.Code "reset ($($reset.Body))"
        Assert-Equal "$layoutId|$($standard.id)|True" "$($reset.Json.data.resetLayoutId)|$($reset.Json.data.effective.id)|$($reset.Json.data.effective.isStandard)" 'reset answers the standard now in use'
        Assert-Equal '0' (Get-FrScalar "select count(*) from reporting.statement_layouts where id = '$layoutId';") 'copy removed'
        Wait-Until { (Get-SqlScalar "select count(distinct action) from audit.audit_records where entity_id = '$layoutId' and category = 'Report' and action in ('reports.layout.customised','reports.layout.changed','reports.layout.reset');" 'nexora_audit') -eq '3' } 30 'customised, changed and reset audited (Report)'
    }
    finally {
        Invoke-Sql "delete from reporting.statement_layouts where id in ('$layoutId', '$other');" -Database $frDb | Out-Null
    }
}

Invoke-TestCase 'FR-01' 'Standard layouts (G2): IFRS and Ind AS BS / PL version 1 installed as approved (line codes, kinds, parents, selectors, signs, formulas), valid, read-only; the effective layout follows reports.statement.standard (IFRS default, IND_AS when set)' {
    $expected = @{
        'IFRS|BS'   = 'ASSETS:-:Heading::,NON_CURRENT_ASSETS:ASSETS:Accounts:NON_CURRENT_ASSET:AsIs,CURRENT_ASSETS:ASSETS:Accounts:CURRENT_ASSET:AsIs,TOTAL_ASSETS:ASSETS:Total:+NON_CURRENT_ASSETS +CURRENT_ASSETS:,EQUITY_AND_LIABILITIES:-:Heading::,EQUITY:EQUITY_AND_LIABILITIES:Heading::,SHARE_CAPITAL_AND_RESERVES:EQUITY:Accounts:EQUITY:Reverse,CURRENT_PROFIT:EQUITY:CurrentProfit::,TOTAL_EQUITY:EQUITY:Total:+SHARE_CAPITAL_AND_RESERVES +CURRENT_PROFIT:,LIABILITIES:EQUITY_AND_LIABILITIES:Heading::,NON_CURRENT_LIABILITIES:LIABILITIES:Accounts:NON_CURRENT_LIABILITY:Reverse,CURRENT_LIABILITIES:LIABILITIES:Accounts:CURRENT_LIABILITY:Reverse,TOTAL_LIABILITIES:LIABILITIES:Total:+NON_CURRENT_LIABILITIES +CURRENT_LIABILITIES:,TOTAL_EQUITY_AND_LIABILITIES:EQUITY_AND_LIABILITIES:Total:+TOTAL_EQUITY +TOTAL_LIABILITIES:,CHECK:-:Check:+TOTAL_ASSETS -TOTAL_EQUITY_AND_LIABILITIES +UNCLASSIFIED:'
        'IFRS|PL'   = 'REVENUE:-:Accounts:REVENUE:Reverse,COST_OF_SALES:-:Accounts:COST_OF_SALES:AsIs,GROSS_PROFIT:-:Total:+REVENUE -COST_OF_SALES:,OTHER_INCOME:-:Accounts:OTHER_INCOME:Reverse,OPERATING_EXPENSES:-:Accounts:OPERATING_EXPENSE:AsIs,OPERATING_PROFIT:-:Total:+GROSS_PROFIT +OTHER_INCOME -OPERATING_EXPENSES:,FINANCE_COSTS:-:Accounts:FINANCE_COST:AsIs,PROFIT_BEFORE_TAX:-:Total:+OPERATING_PROFIT -FINANCE_COSTS -UNCLASSIFIED:,INCOME_TAX:-:Accounts:TAX_EXPENSE:AsIs,PROFIT_FOR_THE_PERIOD:-:Total:+PROFIT_BEFORE_TAX -INCOME_TAX:'
        'IND_AS|BS' = 'ASSETS:-:Heading::,NON_CURRENT_ASSETS:ASSETS:Accounts:NON_CURRENT_ASSET:AsIs,CURRENT_ASSETS:ASSETS:Accounts:CURRENT_ASSET:AsIs,TOTAL_ASSETS:ASSETS:Total:+NON_CURRENT_ASSETS +CURRENT_ASSETS:,EQUITY_AND_LIABILITIES:-:Heading::,EQUITY:EQUITY_AND_LIABILITIES:Heading::,EQUITY_SHARE_CAPITAL_AND_OTHER_EQUITY:EQUITY:Accounts:EQUITY:Reverse,CURRENT_PROFIT:EQUITY:CurrentProfit::,TOTAL_EQUITY:EQUITY:Total:+EQUITY_SHARE_CAPITAL_AND_OTHER_EQUITY +CURRENT_PROFIT:,LIABILITIES:EQUITY_AND_LIABILITIES:Heading::,NON_CURRENT_LIABILITIES:LIABILITIES:Accounts:NON_CURRENT_LIABILITY:Reverse,CURRENT_LIABILITIES:LIABILITIES:Accounts:CURRENT_LIABILITY:Reverse,TOTAL_LIABILITIES:LIABILITIES:Total:+NON_CURRENT_LIABILITIES +CURRENT_LIABILITIES:,TOTAL_EQUITY_AND_LIABILITIES:EQUITY_AND_LIABILITIES:Total:+TOTAL_EQUITY +TOTAL_LIABILITIES:,CHECK:-:Check:+TOTAL_ASSETS -TOTAL_EQUITY_AND_LIABILITIES +UNCLASSIFIED:'
        'IND_AS|PL' = 'REVENUE_FROM_OPERATIONS:-:Accounts:REVENUE:Reverse,OTHER_INCOME:-:Accounts:OTHER_INCOME:Reverse,TOTAL_INCOME:-:Total:+REVENUE_FROM_OPERATIONS +OTHER_INCOME:,EXPENSES:-:Heading::,COST_OF_MATERIALS_AND_GOODS:EXPENSES:Accounts:COST_OF_SALES:AsIs,FINANCE_COSTS:EXPENSES:Accounts:FINANCE_COST:AsIs,OTHER_OPERATING_EXPENSES:EXPENSES:Accounts:OPERATING_EXPENSE:AsIs,TOTAL_EXPENSES:EXPENSES:Total:+COST_OF_MATERIALS_AND_GOODS +FINANCE_COSTS +OTHER_OPERATING_EXPENSES:,PROFIT_BEFORE_TAX:-:Total:+TOTAL_INCOME -TOTAL_EXPENSES -UNCLASSIFIED:,TAX_EXPENSE:-:Accounts:TAX_EXPENSE:AsIs,PROFIT_FOR_THE_PERIOD:-:Total:+PROFIT_BEFORE_TAX -TAX_EXPENSE:'
    }
    foreach ($key in $expected.Keys) {
        $standard, $kind = $key -split '\|'
        Assert-Equal '1' (Get-FrScalar "select count(*) from reporting.statement_layouts where organization_id is null and standard_code = '$standard' and statement_kind = '$kind' and version = 1 and active;") "$key installed once"
        $id = Get-FrScalar "select id from reporting.statement_layouts where organization_id is null and standard_code = '$standard' and statement_kind = '$kind' and version = 1;"
        $layout = (Invoke-FrAs $fr.Viewer GET "$frApi/layouts/$id").Json.data
        $shape = @($layout.lines | ForEach-Object {
                $parent = if ($_.parentCode) { $_.parentCode } else { '-' }
                $detail = if ($_.lineKind -eq 'Accounts') { "$(@($_.classificationCodes) -join '+'):$($_.sign)" } elseif ($_.lineKind -in 'Total', 'Check') { "$($_.formula):" } else { ':' }
                "$($_.code):$($parent):$($_.lineKind):$detail" }) -join ','
        Assert-Equal $expected[$key] $shape "$key lines as approved"
        Assert-True ($layout.isStandard -and $layout.validation.valid) "$key standard and valid"
    }
    Assert-Equal '0' (Get-FrScalar "select count(*) from reporting.statement_layout_lines l join reporting.statement_layouts s on s.id = l.layout_id where s.organization_id is null and (l.account_group_ids is not null or l.account_ids is not null or l.exclude_account_ids is not null);") 'standards use classifications only'
    # C4 (G2-C4): the CF standards as approved - same lines, selectors and formulas as the draft tree of plan section 2.4.
    $cfShape = { param($Lines) (@($Lines | ForEach-Object { '{0}:{1}:{2}:{3}:{4}:{5}:{6}:{7}:{8}:{9}' -f $_.code, $_.parentCode, $_.lineKind, (@($_.classificationCodes) -join '+'), (@($_.cashFlowCategories) -join '+'), $_.contra, $_.cashFlowSection, [bool]$_.nonCash, $(if ($_.sign) { $_.sign } else { 'AsIs' }), $_.formula })) -join ',' }
    $draft = & $cfShape (Get-FrCfLines)
    foreach ($standard in 'IFRS', 'IND_AS') {
        $id = Get-FrScalar "select id from reporting.statement_layouts where organization_id is null and standard_code = '$standard' and statement_kind = 'CF' and version = 1;"
        $layout = (Invoke-FrAs $fr.Viewer GET "$frApi/layouts/$id").Json.data
        Assert-True ($layout.isStandard -and $layout.validation.valid -and @($layout.validation.warnings).Count -eq 0) "$standard|CF standard, valid, nothing unclassified"
        Assert-Equal $draft (& $cfShape $layout.lines) "$standard|CF lines as approved"
    }
    $bs = (Invoke-FrAs $fr.Clerk GET "$frApi/layouts?kind=BS").Json.data
    Assert-Equal 'IFRS|True' "$($bs.standard)|$($bs.isStandard)" 'IFRS is the default effective standard'
    try {
        Set-FrStandard 'IND_AS'
        Assert-Equal 'IND_AS|IND_AS' "$((Invoke-FrAs $fr.Clerk GET "$frApi/layouts?kind=BS").Json.data.standard)|$((Invoke-FrAs $fr.Clerk GET "$frApi/profit-and-loss?periodFrom=$($fr.Jan)&periodTo=$($fr.Feb)").Json.data.layout.standard)" 'Ind AS effective for layouts and statements'
    }
    finally { Set-FrStandard $null }
}

Invoke-TestCase 'FR-12' 'Profit and Loss equals the Engine (Closing excluded) before the year close, after it and after the re-open; every line as expected; level=account lists add up to their lines; branch columns add up and equal the Engine per branch. FR-13 part: the Balance Sheet check is 0 and CurrentProfit follows the close (profit before, 0 after, profit again after the re-open)' {
    foreach ($a in @(@('Cogs', '5100'), @('OtherIncome', '4910'), @('Interest', '7100'), @('Tax', '8100'), @('Retained', '3200'))) { $fr[$a[0]] = Get-FrAccount $a[1] }
    Invoke-FrJournal @((New-FrLine $fr.Cogs 50 0 $fr.B1), (New-FrLine $fr.Bank 0 50 $fr.B1)) '2026-01-15' $fr.B1 | Out-Null
    Invoke-FrJournal @((New-FrLine $fr.Bank 25 0 $fr.B2), (New-FrLine $fr.OtherIncome 0 25 $fr.B2)) '2026-02-10' $fr.B2 | Out-Null
    Invoke-FrJournal @((New-FrLine $fr.Interest 15 0 $fr.B1), (New-FrLine $fr.Bank 0 15 $fr.B1)) '2026-02-11' $fr.B1 | Out-Null
    Invoke-FrJournal @((New-FrLine $fr.Tax 10 0 $fr.B1), (New-FrLine $fr.Bank 0 10 $fr.B1)) '2026-02-12' $fr.B1 | Out-Null
    Wait-FrInSync
    # Sales 400; other income 25; COGS 50; rent 120 + 130 and utilities 60 = 310; finance 15; tax 10 -> profit 40.
    $expectedLines = 'REVENUE=400.00,COST_OF_SALES=50.00,GROSS_PROFIT=350.00,OTHER_INCOME=25.00,OPERATING_EXPENSES=310.00,OPERATING_PROFIT=65.00,FINANCE_COSTS=15.00,PROFIT_BEFORE_TAX=50.00,INCOME_TAX=10.00,PROFIT_FOR_THE_PERIOD=40.00'
    $plUrl = "$frApi/profit-and-loss?periodFrom=$($fr.Jan)&periodTo=$($fr.Feb)"
    $check = {
        param([string] $Stage, [string] $CurrentProfit)
        $pl = (Invoke-FrAs $fr.Clerk GET "$plUrl&level=account&columns=branch").Json.data
        Assert-Equal $expectedLines (Format-FrLines $pl) "P&L lines ($Stage)"
        Assert-Equal (Get-FrEngineProfit '2026-01-01' '2026-02-28') (Format-FrAmount $pl.netProfit) "P&L net profit = Engine ($Stage)"
        Assert-Equal (Format-FrAmount $pl.netProfit) (Format-FrAmount (Get-FrLine $pl 'PROFIT_FOR_THE_PERIOD').amount) "layout profit line = net profit ($Stage)"
        foreach ($line in @($pl.lines | Where-Object { $null -ne $_.amount })) {
            $branchSum = (@($line.branches) | ForEach-Object { [decimal]$_.amount } | Measure-Object -Sum).Sum
            Assert-Equal (Format-FrAmount $line.amount) (Format-FrAmount $branchSum) "branch columns of $($line.code) ($Stage)"
            if ($line.kind -eq 'Accounts') { Assert-Equal (Format-FrAmount $line.amount) (Format-FrAmount ((@($line.accounts) | ForEach-Object { [decimal]$_.amount } | Measure-Object -Sum).Sum)) "accounts of $($line.code) ($Stage)" }
        }
        $b1Line = @((Get-FrLine $pl 'PROFIT_FOR_THE_PERIOD').branches | Where-Object unitId -eq $fr.B1)[0]
        Assert-Equal (Get-FrEngineProfit '2026-01-01' '2026-02-28' $fr.B1) (Format-FrAmount $b1Line.amount) "B1 profit = Engine B1 ($Stage)"
        Assert-Equal (Get-FrEngineProfit '2026-01-01' '2026-12-31') (Format-FrAmount (Invoke-FrAs $fr.Clerk GET "$frApi/profit-and-loss?periodFrom=$($fr.Jan)&periodTo=$($fr.Dec)").Json.data.netProfit) "full-year profit = Engine ($Stage)"
        $bs = (Invoke-FrAs $fr.Clerk GET "$frApi/balance-sheet?asOf=2026-12-31").Json.data
        Assert-Equal "True|$(Format-FrAmount 0)|$CurrentProfit" "$($bs.checkPassed)|$(Format-FrAmount $bs.check)|$(Format-FrAmount $bs.currentProfit)" "BS 31 Dec: check 0, CurrentProfit ($Stage; $(Format-FrLines $bs))"
        Assert-Equal (Format-FrAmount $bs.currentProfit) (Format-FrAmount (Get-FrLine $bs 'CURRENT_PROFIT').amount) "CurrentProfit line ($Stage)"
        $feb = (Invoke-FrAs $fr.Clerk GET "$frApi/balance-sheet?asOf=2026-02-28").Json.data
        Assert-Equal "True|40.00" "$($feb.checkPassed)|$(Format-FrAmount $feb.currentProfit)" "BS 28 Feb: the closing journal is dated 31 Dec ($Stage)"
    }
    $fr.Dec = (Get-FrPeriod 'Dec 2026').id
    & $check 'before the close' '40.00'

    # Year close (YearEndClosing.md): Retained Earnings flag, FY2027, periods 1-11 closed and 12 soft-closed.
    $a = (Invoke-FrAs $fr.Clerk GET "$GatewayUrl/api/v1/accounts/chart/accounts/$($fr.Retained)").Json.data
    $fields = [ordered]@{ groupId = $a.groupId; code = $a.code; name = $a.name; description = $a.description; isContra = $a.isContra; statementClassificationCode = $a.statementClassificationCode
        cashFlowCategory = $a.cashFlowCategory; isPostingAllowed = $a.isPostingAllowed; controlKind = $a.controlKind; sortOrder = $a.sortOrder; isRetainedEarnings = $true }
    $flag = Invoke-FrAs $fr.Clerk PUT "$GatewayUrl/api/v1/accounts/chart/accounts/$($fr.Retained)" @{ account = $fields; rowVersion = $a.rowVersion }
    Assert-Equal 200 $flag.Code "Retained Earnings flagged ($($flag.Body))"
    Assert-Equal 201 (Invoke-FrAs $fr.Clerk POST "$GatewayUrl/api/v1/accounts/years" @{ code = 'FY2027'; startDate = '2027-01-01' }).Code 'FY2027 created'
    foreach ($m in 1..12) {
        $name = (Get-Date -Year 2026 -Month $m -Day 1).ToString('MMM yyyy', $frInv)
        if ((Get-FrPeriod $name).status -eq 'Future') { Assert-Equal 200 (Invoke-FrPeriodAction $name 'open').Code "open $name" }
        Assert-Equal 200 (Invoke-FrPeriodAction $name 'soft-close').Code "soft-close $name"
        if ($m -le 11) { Assert-Equal 200 (Invoke-FrPeriodAction $name 'close').Code "close $name" }
    }
    $year = Get-FrYear 'FY2026'
    $list = (Invoke-FrAs $fr.Clerk GET "$GatewayUrl/api/v1/accounts/years/$($year.id)/close-checklist").Json.data
    Assert-Equal 'True' "$($list.canClose)" "checklist passes ($((@($list.items | Where-Object { -not $_.passed } | ForEach-Object { $_.message })) -join ' | '))"
    Assert-Equal 200 (Invoke-FrAs $fr.Clerk POST "$GatewayUrl/api/v1/accounts/years/$($year.id)/close" @{ rowVersion = $year.rowVersion }).Code 'close requested'
    Wait-Until { (Get-FrYear 'FY2026').status -eq 'Closed' } 120 'FY2026 Closed'
    Wait-FrInSync
    Assert-True ([int](Get-FrScalar "select count(*) from reporting.ledger_lines where organization_id = '$($fr.Company)' and journal_class = 'Closing';") -gt 0) 'closing journal projected as class Closing'
    & $check 'after the close' '0.00'

    $year = Get-FrYear 'FY2026'
    $re = Invoke-FrAs $fr.Clerk POST "$GatewayUrl/api/v1/accounts/years/$($year.id)/reopen" @{ reason = 'RT reports: re-open after the close'; rowVersion = $year.rowVersion }
    Assert-True ($re.Code -in 200, 202) "re-open requested ($($re.Code) $($re.Body))"
    Wait-Until { (Get-FrYear 'FY2026').status -eq 'Open' } 120 'FY2026 Open again'
    Wait-FrInSync
    & $check 'after the re-open' '40.00'
}

Invoke-TestCase 'FR-13' 'Balance Sheet: check 0 company-wide and per branch at several dates; lines equal the Engine trial balance by classification; level=account lists add up; Ind AS (reports.statement.standard = IND_AS): BS check 0 with the same totals as IFRS, P&L Schedule III lines and the same profit' {
    $tb = (Invoke-FrAs $fr.Clerk GET "$GatewayUrl/api/v1/accounts/trial-balance?asOf=2026-02-28").Json.data.rows
    $net = { param([string[]] $Prefixes) $s = 0; foreach ($r in $tb) { if ($Prefixes | Where-Object { $r.code.StartsWith($_) }) { $s += [decimal]$r.closingDebit - [decimal]$r.closingCredit } }; $s }
    $ifrs = (Invoke-FrAs $fr.Clerk GET "$frApi/balance-sheet?asOf=2026-02-28&level=account").Json.data
    Assert-Equal (Format-FrAmount (& $net @('11'))) (Format-FrAmount (Get-FrLine $ifrs 'CURRENT_ASSETS').amount) 'current assets = Engine 11xx'
    Assert-Equal (Format-FrAmount (-(& $net @('3')))) (Format-FrAmount (Get-FrLine $ifrs 'SHARE_CAPITAL_AND_RESERVES').amount) 'equity = Engine 3xxx (credit positive)'
    Assert-Equal (Format-FrAmount (-(& $net @('4', '5', '6', '7', '8')))) (Format-FrAmount $ifrs.currentProfit) 'CurrentProfit = Engine income and expense'
    foreach ($line in @($ifrs.lines | Where-Object kind -eq 'Accounts')) {
        Assert-Equal (Format-FrAmount $line.amount) (Format-FrAmount ((@($line.accounts) | ForEach-Object { [decimal]$_.amount } | Measure-Object -Sum).Sum)) "accounts of $($line.code)"
    }
    foreach ($q in 'asOf=2026-01-05', 'asOf=2026-01-31', 'asOf=2026-02-28', "asOf=2026-02-28&unitIds=$($fr.B1)", "asOf=2026-02-28&unitIds=$($fr.B2)", 'asOf=2026-12-31') {
        $bs = (Invoke-FrAs $fr.Clerk GET "$frApi/balance-sheet?$q").Json.data
        Assert-Equal "True|$(Format-FrAmount 0)" "$($bs.checkPassed)|$(Format-FrAmount $bs.check)" "check 0 ($q; $(Format-FrLines $bs))"
    }
    try {
        Set-FrStandard 'IND_AS'
        $ind = (Invoke-FrAs $fr.Clerk GET "$frApi/balance-sheet?asOf=2026-02-28").Json.data
        Assert-Equal "IND_AS|True" "$($ind.layout.standard)|$($ind.checkPassed)" 'Ind AS balance sheet balances'
        Assert-Equal "$(Format-FrAmount (Get-FrLine $ifrs 'TOTAL_ASSETS').amount)|$(Format-FrAmount (Get-FrLine $ifrs 'TOTAL_EQUITY_AND_LIABILITIES').amount)" "$(Format-FrAmount (Get-FrLine $ind 'TOTAL_ASSETS').amount)|$(Format-FrAmount (Get-FrLine $ind 'TOTAL_EQUITY_AND_LIABILITIES').amount)" 'same totals as IFRS'
        $pl = (Invoke-FrAs $fr.Clerk GET "$frApi/profit-and-loss?periodFrom=$($fr.Jan)&periodTo=$($fr.Feb)").Json.data
        Assert-Equal 'REVENUE_FROM_OPERATIONS=400.00,OTHER_INCOME=25.00,TOTAL_INCOME=425.00,EXPENSES=-,COST_OF_MATERIALS_AND_GOODS=50.00,FINANCE_COSTS=15.00,OTHER_OPERATING_EXPENSES=310.00,TOTAL_EXPENSES=375.00,PROFIT_BEFORE_TAX=50.00,TAX_EXPENSE=10.00,PROFIT_FOR_THE_PERIOD=40.00' (Format-FrLines $pl) 'Ind AS P&L lines (Schedule III order)'
        Assert-Equal '40.00' (Format-FrAmount $pl.netProfit) 'same profit'
        $indCf = (Invoke-FrAs $fr.Clerk GET "$frApi/cash-flow?periodFrom=$($fr.Jan)&periodTo=$($fr.Feb)").Json.data
        Assert-Equal 'IND_AS|True|A. Cash flow from operating activities' "$($indCf.layout.standard)|$($indCf.checkPassed)|$((Get-FrLine $indCf 'OPERATING').label)" 'Ind AS cash flow (G2-C4) with the same check'
    }
    finally { Set-FrStandard $null }
}

Invoke-TestCase 'FR-03' 'Unclassified accounts: a company P&L without the finance-cost line puts interest on UNCLASSIFIED (validation warning, listed in unclassified) and the profit stays exact; a BS without the current-assets line keeps the check 0 through UNCLASSIFIED' {
    $pl = Invoke-FrAs $fr.Clerk POST "$frApi/layouts/PL/customise"
    Assert-Equal 201 $pl.Code "customise PL ($($pl.Body))"
    $bs = Invoke-FrAs $fr.Clerk POST "$frApi/layouts/BS/customise"
    Assert-Equal 201 $bs.Code "customise BS ($($bs.Body))"
    try {
        $plLines = @($pl.Json.data.lines | Where-Object code -ne 'FINANCE_COSTS' | ForEach-Object { if ($_.code -eq 'PROFIT_BEFORE_TAX') { $_.formula = '+OPERATING_PROFIT -UNCLASSIFIED' }; $_ })
        $e = Invoke-FrAs $fr.Clerk PUT "$frApi/layouts/$($pl.Json.data.id)" @{ lines = $plLines; rowVersion = $pl.Json.data.rowVersion }
        Assert-Equal 200 $e.Code "PL edit ($($e.Body))"
        Assert-True (@($e.Json.data.validation.warnings | Where-Object { $_.code -eq 'layout.unclassified_accounts' -and $_.message -like '*7100*' }).Count -eq 1) 'warning names 7100'
        $s = (Invoke-FrAs $fr.Clerk GET "$frApi/profit-and-loss?periodFrom=$($fr.Jan)&periodTo=$($fr.Feb)&level=account").Json.data
        $unc = Get-FrLine $s 'UNCLASSIFIED'
        Assert-Equal "15.00|7100" "$(Format-FrAmount $unc.amount)|$(@($unc.accounts | ForEach-Object { $_.code }) -join ',')" 'interest on UNCLASSIFIED'
        Assert-True (@($s.unclassified | Where-Object code -eq '7100').Count -eq 1 -and $s.layout.isCompanyLayout) 'listed as unclassified; company layout used'
        Assert-Equal '40.00|40.00' "$(Format-FrAmount $s.netProfit)|$(Format-FrAmount (Get-FrLine $s 'PROFIT_FOR_THE_PERIOD').amount)" 'profit exact'
        $bsLines = @($bs.Json.data.lines | Where-Object code -ne 'CURRENT_ASSETS' | ForEach-Object { if ($_.code -eq 'TOTAL_ASSETS') { $_.formula = '+NON_CURRENT_ASSETS' }; $_ })
        Assert-Equal 200 (Invoke-FrAs $fr.Clerk PUT "$frApi/layouts/$($bs.Json.data.id)" @{ lines = $bsLines; rowVersion = $bs.Json.data.rowVersion }).Code 'BS edit'
        $b = (Invoke-FrAs $fr.Clerk GET "$frApi/balance-sheet?asOf=2026-02-28").Json.data
        Assert-Equal "True|$(Format-FrAmount 0)" "$($b.checkPassed)|$(Format-FrAmount $b.check)" "check exact through UNCLASSIFIED ($(Format-FrLines $b))"
        Assert-True ([decimal](Get-FrLine $b 'UNCLASSIFIED').amount -gt 0) 'current assets on UNCLASSIFIED'
    }
    finally {
        foreach ($id in @($pl.Json.data.id, $bs.Json.data.id)) { if ($id) { Invoke-FrAs $fr.Clerk POST "$frApi/layouts/$id/reset" | Out-Null } }
    }
}

Invoke-TestCase 'FR-14' 'Cash flow (C4): with the company CF layout (draft IFRS tree), Jan-Feb 2026, the whole closed year 2026 and Dec 2026 - Jan 2027 equal the Engine (net profit, cash movement, opening / closing cash; Closing journals excluded); check 0; branch columns add up; a branch user sees the CF of B1 only; foreign unit 403' {
    $cfLayout = (Invoke-FrAs $fr.Clerk GET "$frApi/layouts?kind=CF").Json.data
    Assert-True ($cfLayout.isStandard -and $cfLayout.validation.valid -and @($cfLayout.validation.warnings).Count -eq 0) "the IFRS CF standard is valid for the company, every non-cash balance-sheet account on a line ($($cfLayout.validation | ConvertTo-Json -Compress -Depth 5))"
    foreach ($m in 'Jan 2027', 'Feb 2027') { if ((Get-FrPeriod $m).status -eq 'Future') { Assert-Equal 200 (Invoke-FrPeriodAction $m 'open').Code "open $m" } }
    $fr.Jan27 = (Get-FrPeriod 'Jan 2027').id; $fr.Feb27 = (Get-FrPeriod 'Feb 2027').id
    foreach ($case in @(@($fr.Jan, $fr.Feb, '2026-01-01', '2026-02-28'), @($fr.Jan, $fr.Dec, '2026-01-01', '2026-12-31'), @($fr.Dec, $fr.Jan27, '2026-12-01', '2027-01-31'))) {
        $cf = (Invoke-FrAs $fr.Clerk GET "$frApi/cash-flow?periodFrom=$($case[0])&periodTo=$($case[1])&columns=branch").Json.data
        $engine = Get-FrEngineCash $case[2] $case[3]
        Assert-Equal "$(Get-FrEngineProfit $case[2] $case[3])|$($engine.Movement)|$($engine.Opening)|$($engine.Closing)" "$(Format-FrAmount $cf.netProfit)|$(Format-FrAmount $cf.cashMovement)|$(Format-FrAmount $cf.openingCash)|$(Format-FrAmount $cf.closingCash)" "profit, cash movement, opening and closing cash = Engine ($($case[2])..$($case[3]))"
        Assert-FrCashFlowBalanced $cf "$($case[2])..$($case[3])"
        foreach ($line in @($cf.lines | Where-Object { $null -ne $_.amount })) {
            Assert-Equal (Format-FrAmount $line.amount) (Format-FrAmount ((@($line.branches) | ForEach-Object { [decimal]$_.amount } | Measure-Object -Sum).Sum)) "branch columns of $($line.code)"
        }
    }
    $company = (Invoke-FrAs $fr.Clerk GET "$frApi/cash-flow?periodFrom=$($fr.Jan)&periodTo=$($fr.Feb)&unitIds=$($fr.B1)").Json.data
    $branch = (Invoke-FrAs $fr.Branch GET "$frApi/cash-flow?periodFrom=$($fr.Jan)&periodTo=$($fr.Feb)").Json.data
    Assert-Equal (Format-FrLines $company) (Format-FrLines $branch) 'branch user CF = company CF filtered to B1'
    Assert-True $branch.branchFiltered 'branchFiltered'
    Assert-FrError (Invoke-FrAs $fr.Branch GET "$frApi/cash-flow?periodFrom=$($fr.Jan)&periodTo=$($fr.Feb)&unitIds=$($fr.B2)") 403 'data_scope.denied' 'foreign unit'
    Assert-Equal 403 (Invoke-FrAs $fr.NoPerm GET "$frApi/cash-flow?periodFrom=$($fr.Jan)&periodTo=$($fr.Feb)").Code 'no permission'
}

Invoke-TestCase 'FR-15' 'Depreciation and disposal (Y1 / Y2): purchase 1 000, depreciation 100, disposal of cost 400 with accumulated depreciation 50 for 380 (gain 30) in January 2027: depreciation on the non-cash line (contra selector), never in investing; check 0; an unsynchronised account lands on UNCLASSIFIED and the check stays 0' {
    foreach ($a in @(@('Equipment', '1511'), @('AccDep', '1519'), @('Depreciation', '6400'))) { $fr[$a[0]] = Get-FrAccount $a[1] }
    Invoke-FrJournal @((New-FrLine $fr.Equipment 1000 0 $fr.B1), (New-FrLine $fr.Bank 0 1000 $fr.B1)) '2027-01-05' $fr.B1 | Out-Null
    Invoke-FrJournal @((New-FrLine $fr.Depreciation 100 0 $fr.B1), (New-FrLine $fr.AccDep 0 100 $fr.B1)) '2027-01-20' $fr.B1 | Out-Null
    Invoke-FrJournal @((New-FrLine $fr.Bank 380 0 $fr.B1), (New-FrLine $fr.AccDep 50 0 $fr.B1), (New-FrLine $fr.Equipment 0 400 $fr.B1), (New-FrLine $fr.OtherIncome 0 30 $fr.B1)) '2027-01-25' $fr.B1 | Out-Null
    Wait-FrInSync
    $url = "$frApi/cash-flow?periodFrom=$($fr.Jan27)&periodTo=$($fr.Jan27)&level=account"
    $cf = (Invoke-FrAs $fr.Clerk GET $url).Json.data
    $picked = @(@((Get-FrLine $cf 'DEPRECIATION_AMORTISATION').accounts) | ForEach-Object { $_.code }) -join ','
    $investing = @(@((Get-FrLine $cf 'NON_CURRENT_ASSETS_NET').accounts) | ForEach-Object { $_.code }) -join ','
    Assert-Equal 'NET_PROFIT=-70.00|DEPRECIATION_AMORTISATION=50.00|NON_CURRENT_ASSETS_NET=-600.00|CASH_MOVEMENT=-620.00|1519|1511' `
        ('NET_PROFIT={0}|DEPRECIATION_AMORTISATION={1}|NON_CURRENT_ASSETS_NET={2}|CASH_MOVEMENT={3}|{4}|{5}' -f (Format-FrAmount (Get-FrLine $cf 'NET_PROFIT').amount), (Format-FrAmount (Get-FrLine $cf 'DEPRECIATION_AMORTISATION').amount), (Format-FrAmount (Get-FrLine $cf 'NON_CURRENT_ASSETS_NET').amount), (Format-FrAmount (Get-FrLine $cf 'CASH_MOVEMENT').amount), $picked, $investing) 'depreciation added back, disposal at cost in investing, gain in profit'
    Assert-FrCashFlowBalanced $cf 'January 2027'
    $engine = Get-FrEngineCash '2027-01-01' '2027-01-31'
    Assert-Equal "$($engine.Movement)|$($engine.Closing)" "$(Format-FrAmount $cf.cashMovement)|$(Format-FrAmount $cf.closingCash)" 'cash = Engine'
    Invoke-Sql "delete from reporting.accounts where id = '$($fr.Equipment)';" -Database $frDb | Out-Null
    try {
        $u = (Invoke-FrAs $fr.Clerk GET $url).Json.data
        $unc = Get-FrLine $u 'UNCLASSIFIED'
        Assert-True ($null -ne $unc -and @($unc.accounts | Where-Object { $_.isUnsynchronised -and $_.id -eq $fr.Equipment }).Count -eq 1) "unsynchronised equipment on UNCLASSIFIED ($(Format-FrLines $u))"
        Assert-FrCashFlowBalanced $u 'unsynchronised account'
        Assert-True $u.meta.referenceDataPending 'referenceDataPending'
    }
    finally { Invoke-Sql "update reporting.reporting_companies set chart_sync_requested_at = now() where organization_id = '$($fr.Company)';" -Database $frDb | Out-Null }
    Wait-Until { (Get-FrScalar "select count(*) from reporting.accounts where id = '$($fr.Equipment)';") -eq '1' } 60 'chart re-read restored the account'
}

Invoke-TestCase 'FR-16' 'Opening class (Y3 / Y4): a new company with an opening journal (bank 500 against borrowings) and one expense in January: opening cash 500 includes the Opening-class cash, the borrowing is not a financing flow, closing cash = opening + movement; equal to the Engine' {
    $d = New-FrCompany "RT-FR4-$frTag" "RT reports opening $frTag"
    $u = New-FrUser $d 'opening' @('accounts.coa.apply-template', 'accounts.coa.view', 'accounts.coa.edit', 'accounts.year.view', 'accounts.year.create', 'accounts.period.open',
        'accounts.opening.view', 'accounts.opening.edit', 'accounts.opening.finalise', 'accounts.journal.view', 'accounts.journal.create', 'accounts.journal.submit', 'accounts.journal.post',
        'reports.statements.view', 'reports.layout.view', 'reports.layout.configure')
    Assert-Equal 200 (Invoke-FrAs $u POST "$GatewayUrl/api/v1/accounts/chart/apply-template" @{ templateCode = 'STANDARD-IFRS' }).Code 'chart applied'
    Assert-Equal 201 (Invoke-FrAs $u POST "$GatewayUrl/api/v1/accounts/years" @{ code = 'FY2026'; startDate = '2026-01-01' }).Code 'FY2026 created'
    $acc = @{}; foreach ($c in '1112', '2511', '3100', '6200') { $acc[$c] = Get-FrAccount $c $d }
    Assert-Equal 200 (Set-FrAccountFlags $u $acc['3100'] @{ isOpeningDifference = $true }).Code 'opening-difference account flagged'
    $s = Invoke-FrAs $u PUT "$GatewayUrl/api/v1/accounts/opening-balances" @{ narration = "RT opening $frTag"; lines = @((New-FrLine $acc['1112'] 500 0), (New-FrLine $acc['2511'] 0 500)) }
    Assert-Equal 200 $s.Code "opening saved ($($s.Body))"
    $opening = $s.Json.data.journal.id
    $rv = (Invoke-FrAs $u GET "$GatewayUrl/api/v1/accounts/opening-balances").Json.data.journal.rowVersion
    Assert-Equal 200 (Invoke-FrAs $u POST "$GatewayUrl/api/v1/accounts/opening-balances/finalise" @{ rowVersion = $rv }).Code 'opening finalised'
    Wait-Until { (Invoke-FrAs $u GET "$GatewayUrl/api/v1/accounts/journals/$opening").Json.data.status -eq 'Approved' } 30 'opening approved'
    Assert-Equal 200 (Invoke-FrAs $u POST "$GatewayUrl/api/v1/accounts/journals/$opening/post").Code 'opening posted'
    $id = New-FrApprovedJournal @((New-FrLine $acc['6200'] 30 0), (New-FrLine $acc['1112'] 0 30)) '2026-01-10' $null $u
    Assert-Equal 200 (Invoke-FrAs $u POST "$GatewayUrl/api/v1/accounts/journals/$id/post").Code 'expense posted'
    $jan = (Invoke-FrAs $u GET "$GatewayUrl/api/v1/accounts/years").Json.data | Select-Object -First 1
    $janId = @((Invoke-FrAs $u GET "$GatewayUrl/api/v1/accounts/years/$($jan.id)/periods").Json.data | Where-Object name -eq 'Jan 2026')[0].id
    Invoke-FrAs $u GET "$frApi/trial-balance?asOf=2026-01-31" | Out-Null   # first request loads the company (D9)
    Wait-Until { (Get-FrScalar "select status from reporting.reporting_companies where organization_id = '$d';") -eq 'Live' } 120 'company Live'
    Wait-Until { (Get-FrDigest $d) -eq (Get-FrEngineDigest $d) } 60 'company in sync'
    $cf = (Invoke-FrAs $u GET "$frApi/cash-flow?periodFrom=$janId&periodTo=$janId").Json.data
    Assert-Equal 'opening 500.00|movement -30.00|closing 470.00|borrowings 0.00|profit -30.00' ('opening {0}|movement {1}|closing {2}|borrowings {3}|profit {4}' -f (Format-FrAmount $cf.openingCash), (Format-FrAmount $cf.cashMovement), (Format-FrAmount $cf.closingCash), (Format-FrAmount (Get-FrLine $cf 'BORROWINGS').amount), (Format-FrAmount $cf.netProfit)) 'opening cash includes the opening journal; it is no financing flow'
    Assert-FrCashFlowBalanced $cf 'opening company'
    $engine = Get-FrEngineCash '2026-01-01' '2026-01-31' $d
    Assert-Equal "$($engine.Opening)|$($engine.Movement)|$($engine.Closing)" "$(Format-FrAmount $cf.openingCash)|$(Format-FrAmount $cf.cashMovement)|$(Format-FrAmount $cf.closingCash)" 'equal to the Engine'
}

Invoke-TestCase 'FR-18' 'Comparatives (Y6 / Y11): P&L, Balance Sheet and Cash Flow with previousPeriod / previousYear equal the separately requested reports of the compared range or date (lines, accounts, key figures); variance = current - comparative; previousPeriod crosses the year boundary' {
    $amounts = { param($Statement) $h = @{}; foreach ($l in $Statement.lines) { if ($null -ne $l.amount) { $h[$l.code] = Format-FrAmount $l.amount } }; $h }
    $check = {
        param([string] $What, $Current, $Separate, [string] $From)
        Assert-True $Current.comparative.available "$What available ($($Current.comparative.reason))"
        if ($From) { Assert-Equal $From "$($Current.comparative.periodFrom)" "$What compared range" }
        $expected = & $amounts $Separate
        foreach ($l in @($Current.lines | Where-Object { $null -ne $_.amount })) {
            $want = if ($expected.ContainsKey($l.code)) { $expected[$l.code] } else { '0.00' }
            Assert-Equal $want (Format-FrAmount $l.comparativeAmount) "$What comparative of $($l.code)"
            Assert-Equal (Format-FrAmount ([decimal]$l.amount - [decimal]$l.comparativeAmount)) (Format-FrAmount $l.variance) "$What variance of $($l.code)"
        }
    }
    $pl = (Invoke-FrAs $fr.Clerk GET "$frApi/profit-and-loss?periodFrom=$($fr.Feb)&periodTo=$($fr.Feb)&level=account&comparative=previousPeriod").Json.data
    $janPl = (Invoke-FrAs $fr.Clerk GET "$frApi/profit-and-loss?periodFrom=$($fr.Jan)&periodTo=$($fr.Jan)&level=account").Json.data
    & $check 'P&L Feb vs Jan 2026' $pl $janPl $fr.Jan
    Assert-Equal (Format-FrAmount $janPl.netProfit) (Format-FrAmount $pl.comparative.netProfit) 'comparative net profit'
    $sales = @((Get-FrLine $pl 'REVENUE').accounts | Where-Object code -eq '4100')[0]
    Assert-Equal '0.00|400.00' "$(Format-FrAmount $sales.amount)|$(Format-FrAmount $sales.comparativeAmount)" 'account comparative (sales only in January)'
    & $check 'P&L Jan 2027 vs Jan 2026' (Invoke-FrAs $fr.Clerk GET "$frApi/profit-and-loss?periodFrom=$($fr.Jan27)&periodTo=$($fr.Jan27)&comparative=previousYear").Json.data $janPl $fr.Jan
    & $check 'P&L Jan 2027 vs Dec 2026 (year boundary)' (Invoke-FrAs $fr.Clerk GET "$frApi/profit-and-loss?periodFrom=$($fr.Jan27)&periodTo=$($fr.Jan27)&comparative=previousPeriod").Json.data (Invoke-FrAs $fr.Clerk GET "$frApi/profit-and-loss?periodFrom=$($fr.Dec)&periodTo=$($fr.Dec)").Json.data $fr.Dec
    $bs = (Invoke-FrAs $fr.Clerk GET "$frApi/balance-sheet?asOf=2027-01-31&comparative=previousYear").Json.data
    & $check 'BS 31 Jan 2027 vs 31 Jan 2026' $bs (Invoke-FrAs $fr.Clerk GET "$frApi/balance-sheet?asOf=2026-01-31").Json.data $null
    Assert-Equal '2026-01-31' "$($bs.comparative.asOf)" 'BS compared date'
    $bsp = (Invoke-FrAs $fr.Clerk GET "$frApi/balance-sheet?asOf=2027-01-15&comparative=previousPeriod").Json.data
    & $check 'BS 15 Jan 2027 vs 31 Dec 2026' $bsp (Invoke-FrAs $fr.Clerk GET "$frApi/balance-sheet?asOf=2026-12-31").Json.data $null
    Assert-Equal '2026-12-31' "$($bsp.comparative.asOf)" 'BS previous period end'
    $cf = (Invoke-FrAs $fr.Clerk GET "$frApi/cash-flow?periodFrom=$($fr.Jan27)&periodTo=$($fr.Jan27)&comparative=previousYear").Json.data
    $janCf = (Invoke-FrAs $fr.Clerk GET "$frApi/cash-flow?periodFrom=$($fr.Jan)&periodTo=$($fr.Jan)").Json.data
    & $check 'CF Jan 2027 vs Jan 2026' $cf $janCf $fr.Jan
    Assert-Equal "$(Format-FrAmount $janCf.cashMovement)|$(Format-FrAmount $janCf.openingCash)|$(Format-FrAmount $janCf.closingCash)|$(Format-FrAmount $janCf.check)" `
        "$(Format-FrAmount $cf.comparative.cashMovement)|$(Format-FrAmount $cf.comparative.openingCash)|$(Format-FrAmount $cf.comparative.closingCash)|$(Format-FrAmount $cf.comparative.check)" 'comparative cash figures'
}

Invoke-TestCase 'FR-19' 'Comparative boundaries (Y7): no earlier period / no previous year -> 200 with available = false, a reason and null comparative amounts; a range crossing the year end compares the periods before it' {
    $none = (Invoke-FrAs $fr.Clerk GET "$frApi/profit-and-loss?periodFrom=$($fr.Jan)&periodTo=$($fr.Jan)&comparative=previousPeriod").Json.data
    Assert-True (-not $none.comparative.available -and [bool]$none.comparative.reason -and @($none.lines | Where-Object { $null -ne $_.comparativeAmount }).Count -eq 0) "P&L: no period before January 2026 ($($none.comparative | ConvertTo-Json -Compress))"
    $bs = (Invoke-FrAs $fr.Clerk GET "$frApi/balance-sheet?asOf=2026-01-15&comparative=previousYear").Json.data
    Assert-True (-not $bs.comparative.available -and [bool]$bs.comparative.reason) 'BS: 15 Jan 2025 outside the calendar'
    $cf = (Invoke-FrAs $fr.Clerk GET "$frApi/cash-flow?periodFrom=$($fr.Dec)&periodTo=$($fr.Jan27)&comparative=previousYear").Json.data
    Assert-True (-not $cf.comparative.available) 'CF Dec 2026 - Jan 2027 vs previous year: Dec 2025 not in the calendar'
    $cross = (Invoke-FrAs $fr.Clerk GET "$frApi/cash-flow?periodFrom=$($fr.Dec)&periodTo=$($fr.Jan27)&comparative=previousPeriod").Json.data
    $oct = (Get-FrPeriod 'Oct 2026').id; $nov = (Get-FrPeriod 'Nov 2026').id
    Assert-Equal "True|$oct|$nov" "$($cross.comparative.available)|$($cross.comparative.periodFrom)|$($cross.comparative.periodTo)" 'two periods before Dec 2026 - Jan 2027 = Oct - Nov 2026'
}

Invoke-TestCase 'FR-17' 'CF layouts (C4 section 2.3): every new validation rule (NetProfit / CashMovement / Check required, Cash category, section missing, income on a non-cash-free line, non-cash line outside Operating, CurrentProfit kind, contra on a heading); a None-category account is listed in notInCashFlow and its movement is the check difference (Y5)' {
    $c = Invoke-FrAs $fr.Clerk POST "$frApi/layouts/CF/customise"
    Assert-Equal 201 $c.Code "customise CF ($($c.Body))"
    $fr.CfLayout = $c.Json.data.id
    $base = Get-FrCfLines
    $put = { param([object[]] $Lines) $l = (Invoke-FrAs $fr.Clerk GET "$frApi/layouts/$($fr.CfLayout)").Json.data; Invoke-FrAs $fr.Clerk PUT "$frApi/layouts/$($fr.CfLayout)" @{ lines = $Lines; rowVersion = $l.rowVersion } }
    $without = { param([string] $Code) @($base | Where-Object { $_.code -ne $Code }) }
    $with = { param([string] $Code, [hashtable] $Change) @($base | ForEach-Object { if ($_.code -eq $Code) { $c = $_.Clone(); foreach ($k in $Change.Keys) { $c[$k] = $Change[$k] }; $c } else { $_ } }) }
    Assert-FrError (& $put (& $without 'NET_PROFIT')) 400 'layout.check_missing' 'NetProfit missing'
    Assert-FrError (& $put (& $with 'CHANGE_CURRENT_ASSETS' @{ cashFlowCategories = @('Cash') })) 400 'layout.selector_invalid' 'Cash category selected'
    Assert-FrError (& $put (& $with 'CHANGE_CURRENT_ASSETS' @{ cashFlowSection = $null })) 400 'layout.selector_invalid' 'section missing'
    Assert-FrError (& $put (& $with 'CHANGE_CURRENT_ASSETS' @{ classificationCodes = @('OPERATING_EXPENSE') })) 400 'layout.selector_invalid' 'income / expense on a line that is not non-cash'
    Assert-FrError (& $put (& $with 'DEPRECIATION_AMORTISATION' @{ cashFlowSection = 'Investing' })) 400 'layout.selector_invalid' 'non-cash line outside Operating'
    Assert-FrError (& $put (@($base) + @(@{ code = 'CP'; sortOrder = 200; lineKind = 'CurrentProfit'; label = 'x' }))) 400 'layout.kind_invalid' 'CurrentProfit in a CF'
    Assert-FrError (& $put (& $with 'OPERATING' @{ contra = $true })) 400 'layout.selector_invalid' 'contra on a heading'
    $ok = & $put $base
    Assert-Equal '200|True' "$($ok.Code)|$($ok.Json.data.validation.valid)" 'the base tree is valid again'
    # None category: a new current asset with category None moved against equity.
    $groupId = Get-SqlScalar "select group_id from acctcfg.ledger_accounts where id = '$($fr.Receivable)';" 'nexora_acct_config'
    $n = Invoke-FrAs $fr.Clerk POST "$GatewayUrl/api/v1/accounts/chart/accounts" ([ordered]@{ groupId = $groupId; code = "N-$frTag"; name = 'RT not in cash flow'; description = $null; isContra = $false; statementClassificationCode = 'CURRENT_ASSET'; cashFlowCategory = 'None'; isPostingAllowed = $true; controlKind = $null; sortOrder = 99 })
    Assert-Equal 201 $n.Code "None-category account ($($n.Body))"
    Invoke-FrJournal @((New-FrLine $n.Json.data.id 20 0 $fr.B1), (New-FrLine $fr.Capital 0 20 $fr.B1)) '2027-02-10' $fr.B1 | Out-Null
    Wait-FrInSync
    $cf = (Invoke-FrAs $fr.Clerk GET "$frApi/cash-flow?periodFrom=$($fr.Feb27)&periodTo=$($fr.Feb27)").Json.data
    $note = @($cf.notInCashFlow | Where-Object code -eq "N-$frTag")
    Assert-Equal "1|-20.00" "$($note.Count)|$(Format-FrAmount $note[0].amount)" 'listed in notInCashFlow (credit - debit)'
    Assert-Equal 'False|20.00' "$($cf.checkPassed)|$(Format-FrAmount $cf.check)" 'the None movement shows as the check difference, never plugged'
}

# ---- C6: export log and report form (Phase3_C6_Task_Plan.md §2.4, §3.1, A-C6-1) ---------------------------------------
function Invoke-FrExportLog($User, [string] $Report, [string] $Format, [int] $Rows, [string[]] $Units = @()) {
    Invoke-FrAs $User POST "$frApi/$Report/export-log" @{ format = $Format; parameters = @{ periodFrom = $fr.Jan; periodTo = $fr.Jan }; rowCount = $Rows; unitIds = @($Units) }
}

function Get-FrAuditCount([string] $UserId, [string] $Action, [string] $Report, [string] $Format) {
    Get-SqlScalar "select count(*) from audit.audit_records where user_id = '$UserId' and action = '$Action' and category = 'Report' and entity_type = 'Report' and entity_id = '$Report' and new_values->>'format' = '$Format';" 'nexora_audit'
}

Invoke-TestCase 'FR-50' 'Export log (C6 W8 / W9): csv needs reports.{family}.export, pdf / print need reports.{family}.print (403 without, denial audited); allowed exports audited reports.exported / reports.printed (category Report, format, row count); unknown report 404; invalid format 400; rows above the interactive cap 400; a branch user''s foreign unit 403; the company''s reports.pdf.max-rows is answered' {
    $fr.Exporter = New-FrUser $fr.Company 'exporter' @('reports.statements.view', 'reports.statements.export', 'reports.ledger.view', 'reports.ledger.print')
    $fr.BranchExporter = New-FrUser $fr.Company 'bexporter' @('reports.statements.view', 'reports.statements.export')
    $scope = Invoke-Api PUT "$UserAdminUrl/api/v1/users/$($fr.BranchExporter.Id)/data-scopes?organizationId=$($fr.Company)" (@{ scopes = @(@{ scopeType = 'Unit'; unitId = $fr.B1; includeDescendants = $true }) } | ConvertTo-Json -Compress -Depth 5)
    Assert-Equal 200 $scope.Code "data scope B1 ($($scope.Body))"

    $csv = Invoke-FrExportLog $fr.Exporter 'trial-balance' 'csv' 12
    Assert-Equal 200 $csv.Code "statements csv allowed ($($csv.Body))"
    Assert-Equal 'True|5000' "$($csv.Json.data.allowed)|$($csv.Json.data.pdfMaxRows)" 'answer: allowed, default PDF limit'
    Wait-Until { (Get-FrAuditCount $fr.Exporter.Id 'reports.exported' 'trial-balance' 'csv') -eq '1' } 30 'csv export audited (reports.exported, Report)'
    Assert-Equal '12' (Get-SqlScalar "select new_values->>'rowCount' from audit.audit_records where user_id = '$($fr.Exporter.Id)' and action = 'reports.exported';" 'nexora_audit') 'row count in the audit record'

    Assert-Equal 403 (Invoke-FrExportLog $fr.Exporter 'balance-sheet' 'pdf' 12).Code 'statements pdf without reports.statements.print'
    Wait-Until { (Get-SqlScalar "select count(*) from audit.audit_records where user_id = '$($fr.Exporter.Id)' and action = 'authz.permission.denied' and entity_id = 'reports.statements.print';" 'nexora_audit') -ge '1' } 30 'denial audited'
    Assert-Equal 403 (Invoke-FrExportLog $fr.Exporter 'general-ledger' 'csv' 5).Code 'ledger csv without reports.ledger.export'
    foreach ($format in 'pdf', 'print') {
        $r = Invoke-FrExportLog $fr.Exporter 'account-ledger' $format 5
        Assert-Equal 200 $r.Code "ledger $format allowed ($($r.Body))"
        Wait-Until { (Get-FrAuditCount $fr.Exporter.Id 'reports.printed' 'account-ledger' $format) -eq '1' } 30 "$format audited (reports.printed)"
    }
    Assert-Equal 403 (Invoke-FrExportLog $fr.Viewer 'trial-balance' 'csv' 5).Code 'view-only user cannot export'

    Assert-Equal 404 (Invoke-FrExportLog $fr.Exporter 'no-such-report' 'csv' 5).Code 'unknown report'
    Assert-FrError (Invoke-FrExportLog $fr.Exporter 'trial-balance' 'xls' 5) 400 'report.format_invalid' 'invalid format'
    Assert-FrError (Invoke-FrExportLog $fr.Exporter 'trial-balance' 'csv' ($frCap + 1)) 400 'report.export_too_large' 'rows above the interactive cap'

    Assert-Equal 403 (Invoke-FrExportLog $fr.BranchExporter 'trial-balance' 'csv' 5 @($fr.B2)).Code 'branch user: foreign unit'
    Assert-Equal 200 (Invoke-FrExportLog $fr.BranchExporter 'trial-balance' 'csv' 5 @($fr.B1)).Code 'branch user: own unit'
    Assert-Equal 403 (Invoke-FrExportLog $fr.Stranger 'trial-balance' 'csv' 5).Code 'user of another company without the export key'

    $api = "$ConfigUrl/api/v1/settings/reports.pdf.max-rows"
    try {
        Assert-Equal 200 (Invoke-FrAs $fr.Clerk PUT $api @{ scope = 'Organization'; value = 150 }).Code 'reports.pdf.max-rows = 150'
        Wait-Until { (Invoke-FrExportLog $fr.Exporter 'account-ledger' 'pdf' 5).Json.data.pdfMaxRows -eq 150 } 90 'company PDF limit answered'
    }
    finally { Invoke-FrAs $fr.Clerk DELETE "$($api)?scope=Organization" | Out-Null }
}

Invoke-TestCase 'FR-51' 'Report form (C6 A-C6-1): the view permission of the screen is checked (403 without, 404 for an unknown screen); company, branches of the caller''s scope, years and periods with status, accounts, groups, classifications and the default period from Reporting''s reference data; party search limited to the company' {
    $f = Invoke-FrAs $fr.Viewer GET "$frApi/form?report=trial-balance"
    Assert-Equal 200 $f.Code "form ($($f.Body))"
    $d = $f.Json.data
    Assert-Equal "$($fr.Company)|True" "$($d.company.id)|$($d.companyWide)" 'company, company-wide caller'
    $branchIds = @($d.branches | ForEach-Object { $_.id })
    Assert-True (($branchIds -contains $fr.B1) -and ($branchIds -contains $fr.B2) -and ($branchIds -contains $fr.Company)) 'company and both branches listed'
    Assert-Equal 'True' "$(@($d.branches | Where-Object { $_.isCompany }).id -eq $fr.Company)" 'the company is marked'
    $periods = Get-FrScalar "select string_agg(id::text||':'||status, ',' order by start_date) from reporting.financial_periods where organization_id = '$($fr.Company)';"
    Assert-Equal $periods ((@($d.periods) | ForEach-Object { "$($_.id):$($_.status)" }) -join ',') 'periods with status, in date order'
    Assert-Equal (Get-FrScalar "select count(*) from reporting.accounts where organization_id = '$($fr.Company)';") "$(@($d.accounts).Count)" 'every account'
    Assert-Equal (Get-FrScalar "select count(*) from reporting.account_groups where organization_id = '$($fr.Company)';") "$(@($d.groups).Count)" 'every group'
    Assert-Equal (Get-FrScalar "select max(depth) from reporting.account_groups where organization_id = '$($fr.Company)';") "$($d.maxGroupDepth)" 'deepest group level'
    Assert-Equal '11' "$(@($d.classifications).Count)" 'statement classifications'
    Assert-True ([bool]$d.defaultPeriodId -and (@($d.periods | ForEach-Object { $_.id }) -contains $d.defaultPeriodId)) 'default period is one of the periods'
    Assert-True (@($d.years | Where-Object code -eq 'FY2026').Count -eq 1) 'FY2026 listed'

    $b = (Invoke-FrAs $fr.Branch GET "$frApi/form?report=general-ledger").Json.data
    Assert-Equal "False|$($fr.B1)" "$($b.companyWide)|$((@($b.branches) | ForEach-Object { $_.id }) -join ',')" 'branch user: own branch only'
    Assert-Equal 403 (Invoke-FrAs $fr.NoPerm GET "$frApi/form?report=trial-balance").Code 'no view permission'
    Assert-Equal 403 (Invoke-FrAs $fr.Exporter GET "$frApi/form?report=layouts").Code 'layouts form needs reports.layout.view'
    Assert-Equal 200 (Invoke-FrAs $fr.Viewer GET "$frApi/form?report=layouts").Code 'layouts form with reports.layout.view'
    Assert-Equal 404 (Invoke-FrAs $fr.Viewer GET "$frApi/form?report=no-such-report").Code 'unknown screen'

    $p = Invoke-FrAs $fr.Viewer GET "$frApi/form/parties?report=account-ledger&search=$([uri]::EscapeDataString('reports customer'))"
    Assert-Equal 200 $p.Code "party search ($($p.Body))"
    Assert-Equal $fr.Customer ((@($p.Json.data) | ForEach-Object { $_.id }) -join ',') 'the customer by name'
    Assert-Equal $fr.Customer ((@((Invoke-FrAs $fr.Viewer GET "$frApi/form/parties?report=account-ledger&search=C-$frTag").Json.data) | ForEach-Object { $_.id }) -join ',') 'the customer by code'
    Assert-Equal 0 @((Invoke-FrAs $fr.Stranger GET "$frApi/form/parties?report=account-ledger&search=C-$frTag").Json.data).Count 'another company does not see it'
}

function Get-FrMenu([string] $Codes) {
    (Invoke-Sql "select m.code||'|'||coalesce(m.route,'')||'|'||coalesce(m.permission_key,'')||'|'||coalesce(p.code,'') from useradmin.menu_items m left join useradmin.menu_items p on p.id = m.parent_id where m.code in ($Codes) order by m.sort_order, m.code;" -Scalar -Database 'nexora_useradmin') -join ';'
}

function Get-FrRoleKeys([string] $RoleId) {
    (Invoke-Sql "select p.key from useradmin.role_permissions rp join useradmin.permissions p on p.id = rp.permission_id where rp.role_id = '$RoleId' order by p.key;" -Scalar -Database 'nexora_useradmin') -join ','
}

Invoke-TestCase 'FR-52' 'Reports menu and role grants (C6 E-C6-2, W6): the Reports group holds the seven report screens (Trial balance and General ledger moved from Accounts, codes kept); on start-up, items still on the old routes are repointed once and every non-system role with accounts.trial-balance.view / accounts.ledger.view also gets reports.statements.view / reports.ledger.view, audited' {
    $codes = "'accounts.trial-balance','reports.profit-and-loss','reports.balance-sheet','reports.cash-flow','accounts.ledger','reports.account-ledger','reports.layouts','reports.projections'"
    $expected = 'accounts.trial-balance|/reports/trial-balance|reports.statements.view|reports;reports.profit-and-loss|/reports/profit-and-loss|reports.statements.view|reports;reports.balance-sheet|/reports/balance-sheet|reports.statements.view|reports;reports.cash-flow|/reports/cash-flow|reports.statements.view|reports;accounts.ledger|/reports/general-ledger|reports.ledger.view|reports;reports.account-ledger|/reports/account-ledger|reports.ledger.view|reports;reports.layouts|/reports/layouts|reports.layout.view|reports;reports.projections|/reports/projections|reports.projection.view|reports'
    Assert-Equal $expected (Get-FrMenu $codes) 'Reports menu items (route, permission, parent, order)'

    # Pre-C6 state: a role with the old keys only, one that already has the new statements key, the items on their old routes.
    $old = (Invoke-Api POST "$UserAdminUrl/api/v1/roles" (@{ code = "RT_FR_$($frTag)_OLD".ToUpper(); name = "RT reports $frTag old keys" } | ConvertTo-Json -Compress)).Json.data
    Assert-Equal 200 (Invoke-Api PUT "$UserAdminUrl/api/v1/roles/$($old.id)/permissions" (@{ permissionKeys = @('accounts.trial-balance.view', 'accounts.ledger.view', 'accounts.journal.view'); rowVersion = $old.rowVersion } | ConvertTo-Json -Compress)).Code 'role with the old keys'
    $both = (Invoke-Api POST "$UserAdminUrl/api/v1/roles" (@{ code = "RT_FR_$($frTag)_BOTH".ToUpper(); name = "RT reports $frTag both keys" } | ConvertTo-Json -Compress)).Json.data
    Assert-Equal 200 (Invoke-Api PUT "$UserAdminUrl/api/v1/roles/$($both.id)/permissions" (@{ permissionKeys = @('accounts.trial-balance.view', 'reports.statements.view'); rowVersion = $both.rowVersion } | ConvertTo-Json -Compress)).Code 'role with old and new statements key'
    $since = Get-SqlScalar "select now()::text;" 'nexora_audit'
    Invoke-Sql @"
update useradmin.menu_items set route = '/accounts/trial-balance', permission_key = 'accounts.trial-balance.view', sort_order = 70, parent_id = (select id from useradmin.menu_items where code = 'accounts') where code = 'accounts.trial-balance';
update useradmin.menu_items set route = '/accounts/ledger', permission_key = 'accounts.ledger.view', sort_order = 60, parent_id = (select id from useradmin.menu_items where code = 'accounts') where code = 'accounts.ledger';
"@ -Database 'nexora_useradmin' | Out-Null

    $uaProject = Join-Path $NexoraApiRoot 'src\Services\UserAdmin\Nexora.UserAdmin.Api'
    Stop-TestService $script:userAdmin
    Wait-Until { -not (Test-NexoraPortInUse 7121) } 30 'User Administration stopped'
    $script:userAdmin = Start-TestService 'useradmin-fr52' $uaProject 7121 $testRetries
    Wait-Until { (Invoke-Api GET "$UserAdminUrl/health/ready" -NoAuth).Code -eq 200 } 90 'User Administration ready again'

    Wait-Until { (Get-FrMenu $codes) -eq $expected } 90 'items repointed to the Reports routes once more'
    Assert-Equal 'accounts.journal.view,accounts.ledger.view,accounts.trial-balance.view,reports.ledger.view,reports.statements.view' (Get-FrRoleKeys $old.id) 'old keys kept, new keys granted'
    Assert-Equal 'accounts.trial-balance.view,reports.statements.view' (Get-FrRoleKeys $both.id) 'a role that already had the key is unchanged'
    Wait-Until { (Get-SqlScalar "select count(*) from audit.audit_records where action = 'admin.role.permissions-changed' and entity_id = '$($old.id)' and occurred_at >= '$since' and summary like '%moved to Reports%';" 'nexora_audit') -eq '2' } 60 'both grants audited for the role'
    Assert-Equal '0' (Get-SqlScalar "select count(*) from audit.audit_records where action = 'admin.role.permissions-changed' and entity_id = '$($both.id)' and occurred_at >= '$since';" 'nexora_audit') 'no change audited for the other role'
    Wait-Until { (Get-SqlScalar "select count(*) from audit.audit_records where action = 'admin.menu.updated' and occurred_at >= '$since' and summary like '%moved to Reports%';" 'nexora_audit') -eq '2' } 60 'both menu moves audited'
}

if ($IncludeOutageTests) {
    Invoke-TestCase 'FR-40' 'Outage (carried from C3): Engine stopped - reports still served and engineCheckedAt frozen; Configuration stopped - statements served with the standard from cache or default; User Administration stopped - a company unknown to Reporting answers 503' {
        $tbUrl = "$frApi/trial-balance?asOf=2026-02-28"
        $engineProject = Join-Path $NexoraApiRoot 'src\Services\AccountingEngine\Nexora.AccountingEngine.Api'
        $stopped = $false
        try {
            Stop-TestService $script:engineService; $stopped = $true
            Wait-Until { -not (Test-NexoraPortInUse 7161) } 30 'Engine stopped'
            $first = Invoke-FrAs $fr.Clerk GET $tbUrl
            Assert-Equal 200 $first.Code 'TB served while the Engine is down'
            Start-Sleep -Seconds 35   # longer than the freshness probe interval
            $later = Invoke-FrAs $fr.Clerk GET $tbUrl
            Assert-Equal "200|$($first.Json.data.meta.engineCheckedAt)" "$($later.Code)|$($later.Json.data.meta.engineCheckedAt)" 'engineCheckedAt frozen while the Engine is down'
            Assert-Equal 200 (Invoke-FrAs $fr.Clerk GET "$frApi/balance-sheet?asOf=2026-02-28").Code 'BS served while the Engine is down'
        }
        finally { if ($stopped) { $script:engineService = Start-TestService 'engine-fr40' $engineProject 7161 $testRetries } }
        Wait-Until { (Invoke-Api GET "$EngineUrl/health/ready" -NoAuth).Code -eq 200 } 90 'Engine ready again'
        $configProject = Join-Path $NexoraApiRoot 'src\Services\Configuration\Nexora.Configuration.Api'
        $stopped = $false
        try {
            Stop-TestService $script:configService; $stopped = $true
            Wait-Until { -not (Test-NexoraPortInUse 7141) } 30 'Configuration stopped'
            $pl = Invoke-FrAs $fr.Clerk GET "$frApi/profit-and-loss?periodFrom=$($fr.Jan)&periodTo=$($fr.Feb)"
            Assert-Equal '200|IFRS' "$($pl.Code)|$($pl.Json.data.layout.standard)" 'P&L served with the IFRS standard while Configuration is down'
        }
        finally { if ($stopped) { $script:configService = Start-TestService 'config-fr40' $configProject 7141 $testRetries } }
        Wait-Until { (Invoke-Api GET "$ConfigUrl/health/ready" -NoAuth).Code -eq 200 } 90 'Configuration ready again'
        $unknown = New-FrCompany "RT-FR5-$frTag" "RT reports outage $frTag"
        $u = New-FrUser $unknown 'outage' @('reports.statements.view')
        Invoke-FrAs $u GET "$frApi/layouts?kind=BS" | Out-Null   # permissions cached for the user before the outage
        $uaProject = Join-Path $NexoraApiRoot 'src\Services\UserAdmin\Nexora.UserAdmin.Api'
        $stopped = $false
        try {
            Stop-TestService $script:userAdmin; $stopped = $true
            Wait-Until { -not (Test-NexoraPortInUse 7121) } 30 'User Administration stopped'
            $r = Invoke-FrAs $u GET "$frApi/trial-balance?asOf=2026-01-31"
            Assert-Equal 503 $r.Code "unknown company while User Administration is down ($($r.Body))"
        }
        finally { if ($stopped) { $script:userAdmin = Start-TestService 'useradmin-fr40' $uaProject 7121 $testRetries } }
        Wait-Until { (Invoke-Api GET "$UserAdminUrl/health/ready" -NoAuth).Code -eq 200 } 90 'User Administration ready again'
    }

    Invoke-TestCase 'FR-41' 'Outage (carried from C3): Reporting stopped during a burst of report requests - every answer is complete (a balanced Trial Balance) or a failed request, never a partial one; after the restart the reports equal the baseline' {
        $tbUrl = "$frApi/trial-balance?asOf=2026-02-28"
        $baseline = Get-FrStable (Invoke-FrAs $fr.Clerk GET $tbUrl)
        $reportingProject = Join-Path $NexoraApiRoot 'src\Services\Reporting\Nexora.Reporting.Api'
        $client = New-Object System.Net.Http.HttpClient
        $tasks = @()
        try {
            foreach ($i in 1..12) {
                $m = New-Object System.Net.Http.HttpRequestMessage([System.Net.Http.HttpMethod]::Get, $tbUrl)
                $m.Headers.Authorization = New-Object System.Net.Http.Headers.AuthenticationHeaderValue('Bearer', $fr.Clerk.Token)
                $tasks += $client.SendAsync($m)
            }
            Stop-TestService $script:reportingService
            Wait-Until { -not (Test-NexoraPortInUse 7181) } 30 'Reporting stopped'
            $complete = 0
            foreach ($t in $tasks) {
                try { [void]$t.Wait(30000) } catch { continue }
                if ($t.Status -ne 'RanToCompletion') { continue }
                $text = $t.Result.Content.ReadAsStringAsync().Result
                if ([int]$t.Result.StatusCode -eq 200) {
                    $d = ($text | ConvertFrom-Json).data
                    Assert-Equal (Format-FrAmount $d.totals.closingDebit) (Format-FrAmount $d.totals.closingCredit) 'a served answer is complete and balanced'
                    $complete++
                }
            }
            Write-Host "      complete answers before the stop: $complete of $($tasks.Count)" -ForegroundColor DarkGray
        }
        finally {
            $client.Dispose()
            if (-not (Test-NexoraPortInUse 7181)) { $script:reportingService = Start-TestService 'reporting-fr41' $reportingProject 7181 $reportingSettings }
        }
        Wait-Until { (Invoke-Api GET "$ReportingUrl/health/ready" -NoAuth).Code -eq 200 } 90 'Reporting ready again'
        Wait-Until { (Invoke-FrAs $fr.Clerk GET $tbUrl).Code -eq 200 } 60 'reports answer again'
        Assert-Equal $baseline (Get-FrStable (Invoke-FrAs $fr.Clerk GET $tbUrl)) 'equal to the baseline after the restart'
    }
}
