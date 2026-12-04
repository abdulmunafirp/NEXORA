<#
.SYNOPSIS
    Opening balance runtime tests (Phase 2B, Sprint 11 C6). Dot-sourced by Invoke-RuntimeTests.ps1.

.DESCRIPTION
    OB-00..OB-07 (OpeningBalances.md, exits X6 / X5): schema and catalogue (account flags, one opening journal per company,
    permissions, menu); the opening template dated on the first day of the first year; balance-sheet accounts only; one
    draft (row version); finalise without a flagged account refused; flag rules (Equity / Liability only, one per company);
    finalise adds the difference on the flagged account and submits (accounts.opening); posting gives OB-FY2026-000001,
    the trial balance balances and highlights the flagged account; party lines create Opening open items and verify is 0;
    a second opening journal, removing the flag of an account with a balance and deactivating it are refused; reversal
    allows a new opening journal; audit of saved / finalised.

    Each run creates its own company (USD), applies the standard chart (1112 Bank, 1121 Trade receivables, 3100 Share
    capital, 3200 Retained earnings, 4100 Sales), creates FY2026 and customer C (30 credit days).
    Test users sign in with a PasswordHasher V3 hash written by SQL; passwords stay in variables and are never printed.

    Author: admin@nexroa.com
    Copyright: (c) 2026 NEXORA
#>

$obTag = [guid]::NewGuid().ToString('N').Substring(0, 6)
$ob = @{}
$obDb = 'nexora_acct_engine'
$obApi = "$GatewayUrl/api/v1/accounts/opening-balances"
$obChart = "$GatewayUrl/api/v1/accounts/chart/accounts"
$obPermissions = @('accounts.opening.view', 'accounts.opening.edit', 'accounts.opening.finalise', 'accounts.journal.view', 'accounts.journal.submit', 'accounts.journal.post',
    'accounts.journal.reverse', 'accounts.coa.view', 'accounts.coa.edit', 'accounts.coa.deactivate', 'accounts.party.view', 'accounts.party.create', 'accounts.trial-balance.view')

function Get-ObScalar([string] $Sql) { Get-SqlScalar $Sql $obDb }

function New-ObUser([string] $Name, [string[]] $Permissions) {
    $username = "rt.$obTag.$Name"
    $r = Invoke-Api POST "$UserAdminUrl/api/v1/users" (@{ username = $username; email = "$username@rt.nexora.local"; firstName = 'RT'; lastName = $Name; organizationIds = @($ob.Company); defaultOrganizationId = $ob.Company } | ConvertTo-Json -Compress)
    Assert-Equal 201 $r.Code "create $username ($($r.Body))"
    $id = $r.Json.data.id
    Wait-Until { (Get-SqlScalar "select identity_status from useradmin.users where id = '$id';" 'nexora_useradmin') -eq 'Provisioned' } 60 "provisioning of $username"
    $role = (Invoke-Api POST "$UserAdminUrl/api/v1/roles" (@{ code = "RT_OB_$($obTag)_$Name".ToUpper(); name = "RT opening $obTag $Name" } | ConvertTo-Json -Compress)).Json.data
    Assert-Equal 200 (Invoke-Api PUT "$UserAdminUrl/api/v1/roles/$($role.id)/permissions" (@{ permissionKeys = @($Permissions); rowVersion = $role.rowVersion } | ConvertTo-Json -Compress)).Code "permissions of $Name"
    Assert-Equal 200 (Invoke-Api PUT "$UserAdminUrl/api/v1/users/$id/roles" (@{ organizationId = $ob.Company; roleIds = @($role.id) } | ConvertTo-Json -Compress)).Code "role of $Name"
    $password = New-PolicyPassword
    Invoke-Sql "update identity.user_credentials set password_hash = '$(New-PasswordHashV3 $password)', must_change_password = false where user_id = '$id';" -Database 'nexora_identity' | Out-Null
    $login = Invoke-Login $username $password
    Assert-Equal 200 $login.Code "login of $username"
    [pscustomobject]@{ Id = $id; Username = $username; Token = $login.Json.data.accessToken }
}

function Invoke-ObAs($User, [string] $Method, [string] $Url, $Body = $null) {
    $json = if ($null -eq $Body) { $null } else { $Body | ConvertTo-Json -Compress -Depth 8 }
    Invoke-Api $Method $Url $json @{ Authorization = "Bearer $($User.Token)" } -NoAuth
}

function Assert-ObError($Response, [int] $Status, [string] $Code, [string] $What) {
    Assert-Equal $Status $Response.Code "$What status ($($Response.Body))"
    Assert-True (@($Response.Json.errors | ForEach-Object { $_.code }) -contains $Code) "$What error code $Code ($($Response.Body))"
}

function Get-ObAccount([string] $Code) { Get-SqlScalar "select id from acctcfg.ledger_accounts where organization_id = '$($ob.Company)' and code = '$Code';" 'nexora_acct_config' }

function New-ObLine([string] $Account, [decimal] $Debit, [decimal] $Credit, $Party = $null, [string] $Ref = $null) {
    $line = [ordered]@{ ledgerAccountId = $Account; debit = $Debit; credit = $Credit; description = 'RT opening line' }
    if ($Party) { $line.partyId = $Party; $line.documentDate = '2025-12-15' }
    if ($Ref) { $line.documentRef = $Ref }
    $line
}

# The cut-over lines: bank 5000 Dr, customer invoice 1200 Dr, share capital 6000 Cr (difference 200 Dr > Cr).
function Get-ObLines { @((New-ObLine $ob.BankLedger 5000 0), (New-ObLine $ob.Receivable 1200 0 $ob.Customer "OINV-$obTag"), (New-ObLine $ob.Capital 0 6000)) }

# Sets the account flags through PUT /chart/accounts/{id} with the account's current attributes.
function Set-ObFlag([string] $AccountId, [bool] $Opening) {
    $a = (Invoke-ObAs $ob.Clerk GET "$obChart/$AccountId").Json.data
    $fields = [ordered]@{ groupId = $a.groupId; code = $a.code; name = $a.name; description = $a.description; isContra = $a.isContra; statementClassificationCode = $a.statementClassificationCode
        cashFlowCategory = $a.cashFlowCategory; isPostingAllowed = $a.isPostingAllowed; controlKind = $a.controlKind; sortOrder = $a.sortOrder; isOpeningDifference = $Opening }
    Invoke-ObAs $ob.Clerk PUT "$obChart/$AccountId" @{ account = $fields; rowVersion = $a.rowVersion }
}

# ---- Set-up --------------------------------------------------------------------------------------------------------
$obTypes = @{}
foreach ($t in (Invoke-Api GET "$UserAdminUrl/api/v1/organization-unit-types").Json.data) { $obTypes[$t.code] = $t.id }
$obEnterprise = Get-SqlScalar "select id from useradmin.organization_units where parent_id is null;" 'nexora_useradmin'
$obCreated = Invoke-Api POST "$UserAdminUrl/api/v1/organizations" (@{ typeId = $obTypes['COMPANY']; parentId = $obEnterprise; code = "RT-OB-$obTag"; name = "RT opening $obTag"; baseCurrencyCode = 'USD' } | ConvertTo-Json -Compress)
$ob.Company = $obCreated.Json.data.id

Write-Host "`n[OB] Opening balances" -ForegroundColor Cyan

Invoke-TestCase 'OB-00' 'Set-up: company, standard chart, FY2026, customer C; a clerk with opening, journal, chart and party permissions; a viewer with accounts.opening.view only' {
    Assert-True ([bool]$ob.Company) "company created ($($obCreated.Body))"
    $setup = New-ObUser 'setup' @('accounts.coa.apply-template', 'accounts.coa.view', 'accounts.year.view', 'accounts.year.create')
    Assert-Equal 200 (Invoke-ObAs $setup POST "$GatewayUrl/api/v1/accounts/chart/apply-template" @{ templateCode = 'STANDARD-IFRS' }).Code 'chart applied'
    Assert-Equal 201 (Invoke-ObAs $setup POST "$GatewayUrl/api/v1/accounts/years" @{ code = 'FY2026'; startDate = '2026-01-01' }).Code 'FY2026 created'
    foreach ($a in @(@('BankLedger', '1112'), @('Receivable', '1121'), @('Capital', '3100'), @('Retained', '3200'), @('Sales', '4100'))) { $ob[$a[0]] = Get-ObAccount $a[1] }
    $ob.Clerk = New-ObUser 'clerk' $obPermissions
    $ob.Viewer = New-ObUser 'viewer' @('accounts.opening.view')
    $c = Invoke-ObAs $ob.Clerk POST "$GatewayUrl/api/v1/accounts/parties" @{ code = "C-$obTag"; name = 'RT opening customer'; partyType = 'Customer'; creditDays = 30; receivableAccountId = $ob.Receivable }
    Assert-Equal 201 $c.Code "customer ($($c.Body))"
    $ob.Customer = $c.Json.data.id
}

Invoke-TestCase 'OB-01' 'Schema and catalogue: account flag columns and one-per-company indexes, ux_journals_opening_per_company, three opening permissions, Opening balances menu item' {
    Assert-Equal '2' (Get-SqlScalar "select count(*) from information_schema.columns where table_schema = 'acctcfg' and table_name = 'ledger_accounts' and column_name in ('is_opening_difference','is_retained_earnings');" 'nexora_acct_config') 'flag columns'
    Assert-Equal '2' (Get-SqlScalar "select count(*) from pg_indexes where schemaname = 'acctcfg' and indexname in ('ux_ledger_accounts_opening_difference','ux_ledger_accounts_retained_earnings');" 'nexora_acct_config') 'flag indexes'
    Assert-Equal '1' (Get-ObScalar "select count(*) from pg_indexes where schemaname = 'engine' and indexname = 'ux_journals_opening_per_company';") 'one opening journal per company'
    Assert-Equal '3' (Get-SqlScalar "select count(*) from useradmin.permissions where key like 'accounts.opening.%' and active;" 'nexora_useradmin') 'permissions'
    Assert-Equal 'accounts.opening.view|/accounts/opening-balances' (Get-SqlScalar "select permission_key||'|'||route from useradmin.menu_items where code = 'accounts.opening-balances';" 'nexora_useradmin') 'menu item'
}

Invoke-TestCase 'OB-02' 'Template and draft: date = first day of FY2026; income lines refused (400); save a draft (type Opening); a second save without the row version 409; viewer cannot save (403); audited' {
    $t = (Invoke-ObAs $ob.Clerk GET $obApi).Json.data
    Assert-Equal '2026-01-01|FY2026|True|True' "$($t.date)|$($t.yearCode)|$($null -eq $t.journal)|$($null -eq $t.differenceAccount)" 'empty template'
    Assert-ObError (Invoke-ObAs $ob.Clerk PUT $obApi @{ narration = 'RT opening'; lines = @((New-ObLine $ob.BankLedger 100 0), (New-ObLine $ob.Sales 0 100)) }) 400 'opening.pl_account_not_allowed' 'income account'
    $s = Invoke-ObAs $ob.Clerk PUT $obApi @{ narration = "RT opening $obTag"; lines = @(Get-ObLines) }
    Assert-Equal 200 $s.Code "save ($($s.Body))"
    $j = $s.Json.data.journal
    $ob.Journal = $j.id
    Assert-Equal 'Opening|Draft|2026-01-01|3' "$($j.journalType)|$($j.status)|$($j.journalDate)|$(@($j.lines).Count)" 'draft opening journal'
    Assert-ObError (Invoke-ObAs $ob.Clerk PUT $obApi @{ narration = 'RT again'; lines = @(Get-ObLines) }) 409 'opening.exists' 'second save without row version'
    Assert-Equal 200 (Invoke-ObAs $ob.Clerk PUT $obApi @{ narration = "RT opening $obTag"; lines = @(Get-ObLines); rowVersion = $j.rowVersion }).Code 'replace with row version'
    Assert-Equal 403 (Invoke-ObAs $ob.Viewer PUT $obApi @{ narration = 'RT'; lines = @() }).Code 'viewer'
    Wait-Until { [int](Get-SqlScalar "select count(*) from audit.audit_records where action = 'accounts.opening.saved' and entity_id = '$($ob.Journal)';" 'nexora_audit') -ge 2 } 30 'saves audited'
}

Invoke-TestCase 'OB-03' 'Finalise without a flagged account but with a difference is refused (409 opening.difference_account_missing); nothing is added' {
    $rv = (Invoke-ObAs $ob.Clerk GET $obApi).Json.data.journal.rowVersion
    Assert-ObError (Invoke-ObAs $ob.Clerk POST "$obApi/finalise" @{ rowVersion = $rv }) 409 'opening.difference_account_missing' 'finalise'
    Assert-Equal 'Draft|3' (Get-ObScalar "select j.status||'|'||(select count(*) from engine.journal_lines l where l.journal_id = j.id) from engine.journals j where j.id = '$($ob.Journal)';") 'still a draft with three lines'
}

Invoke-TestCase 'OB-04' 'Flag rules: income account and control account refused (400 coa.flag_invalid); Equity 3200 flagged; a second flagged account 409 coa.flag_taken; the opening screen shows the account' {
    Assert-ObError (Set-ObFlag $ob.Sales $true) 400 'coa.flag_invalid' 'income account'
    Assert-ObError (Set-ObFlag $ob.Receivable $true) 400 'coa.flag_invalid' 'receivable control account'
    $r = Set-ObFlag $ob.Retained $true
    Assert-Equal 200 $r.Code "flag 3200 ($($r.Body))"
    Assert-Equal $true $r.Json.data.isOpeningDifference 'flag set'
    Assert-ObError (Set-ObFlag $ob.Capital $true) 409 'coa.flag_taken' 'second flagged account'
    Assert-Equal '3200' (Invoke-ObAs $ob.Clerk GET $obApi).Json.data.differenceAccount.code 'difference account shown'
}

Invoke-TestCase 'OB-05' 'Finalise and post (X6, X5): difference 200 to 3200, submitted (accounts.opening), approved, posted OB-FY2026-000001; trial balance balanced with 3200 highlighted; Opening open item for C; verify 0; audited' {
    $rv = (Invoke-ObAs $ob.Clerk GET $obApi).Json.data.journal.rowVersion
    $f = Invoke-ObAs $ob.Clerk POST "$obApi/finalise" @{ rowVersion = $rv }
    Assert-Equal 200 $f.Code "finalise ($($f.Body))"
    Assert-Equal "1|$($ob.Retained)|0|200" (Get-ObScalar "select count(*)||'|'||max(ledger_account_id::text)||'|'||max(debit)::numeric(19,0)||'|'||max(credit)::numeric(19,0) from engine.journal_lines where journal_id = '$($ob.Journal)' and is_generated;") 'one generated credit of 200 on 3200'
    Wait-Until { (Invoke-ObAs $ob.Clerk GET "$GatewayUrl/api/v1/accounts/journals/$($ob.Journal)").Json.data.status -eq 'Approved' } 30 'automatic approval'
    Assert-Equal '1' (Get-SqlScalar "select count(*) from workflow.approval_instances where transaction_type = 'accounts.opening' and transaction_id = '$($ob.Journal)';" 'nexora_workflow') 'approval type accounts.opening'
    $p = Invoke-ObAs $ob.Clerk POST "$GatewayUrl/api/v1/accounts/journals/$($ob.Journal)/post"
    Assert-Equal 200 $p.Code "post ($($p.Body))"
    Assert-Equal 'OB-FY2026-000001' $p.Json.data.number 'opening number'
    $tb = (Invoke-ObAs $ob.Clerk GET "$GatewayUrl/api/v1/accounts/trial-balance?asOf=2026-01-31").Json.data
    $flagged = @($tb.rows | Where-Object { $_.id -eq $ob.Retained })[0]
    Assert-Equal 'True|200|True' "$($tb.balanced)|$([double]$flagged.closingCredit)|$($flagged.isOpeningDifference)" 'balanced, 3200 holds the difference and is flagged'
    Assert-Equal 'Opening|Dr|1200|2026-01-14' (Get-ObScalar "select kind||'|'||side||'|'||open_amount::numeric(19,0)||'|'||due_date from engine.open_items where journal_id = '$($ob.Journal)';") 'Opening open item, due = document date + 30'
    $v = @((Invoke-ObAs $ob.Clerk GET "$GatewayUrl/api/v1/accounts/open-items/verify").Json.data | Where-Object { $_.ledgerAccountId -eq $ob.Receivable })
    Assert-Equal '1|0' "$($v.Count)|$([double]$v[0].difference)" 'verify difference 0'
    Wait-Until { (Get-SqlScalar "select count(*) from audit.audit_records where action = 'accounts.opening.finalised' and entity_id = '$($ob.Journal)';" 'nexora_audit') -eq '1' } 30 'finalise audited'
}

Invoke-TestCase 'OB-06' 'Refusals after posting: a second opening journal (409 opening.exists); removing the flag of 3200 or deactivating it while it has a balance (409 coa.flag_in_use)' {
    Assert-ObError (Invoke-ObAs $ob.Clerk PUT $obApi @{ narration = 'RT second'; lines = @(Get-ObLines); rowVersion = 1 }) 409 'opening.exists' 'second opening journal'
    Assert-ObError (Set-ObFlag $ob.Retained $false) 409 'coa.flag_in_use' 'remove the flag with a balance'
    $a = (Invoke-ObAs $ob.Clerk GET "$obChart/$($ob.Retained)").Json.data
    Assert-ObError (Invoke-ObAs $ob.Clerk POST "$obChart/$($ob.Retained)/deactivate" @{ rowVersion = $a.rowVersion }) 409 'coa.flag_in_use' 'deactivate the flagged account'
}

Invoke-TestCase 'OB-07' 'Reverse the opening journal: its open item becomes Reversed, the screen is empty again and a new draft can be saved' {
    $rv = (Invoke-ObAs $ob.Clerk GET "$GatewayUrl/api/v1/accounts/journals/$($ob.Journal)").Json.data.rowVersion
    Assert-Equal 200 (Invoke-ObAs $ob.Clerk POST "$GatewayUrl/api/v1/accounts/journals/$($ob.Journal)/reverse" @{ rowVersion = $rv }).Code 'reverse'
    Assert-Equal 'Reversed' (Get-ObScalar "select status from engine.open_items where journal_id = '$($ob.Journal)';") 'open item reversed'
    Assert-Equal $true ($null -eq (Invoke-ObAs $ob.Clerk GET $obApi).Json.data.journal) 'no current opening journal'
    $s = Invoke-ObAs $ob.Clerk PUT $obApi @{ narration = "RT new opening $obTag"; lines = @((New-ObLine $ob.BankLedger 6000 0), (New-ObLine $ob.Capital 0 6000)) }
    Assert-Equal 200 $s.Code "new draft ($($s.Body))"
    Assert-True ($s.Json.data.journal.id -ne $ob.Journal) 'a new opening journal'
}
