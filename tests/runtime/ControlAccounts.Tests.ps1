<#
.SYNOPSIS
    Party control accounts and automatic voucher control-account selection (next_step.md 2026-11-25). Dot-sourced by
    Invoke-RuntimeTests.ps1.

.DESCRIPTION
    PC-00..PC-07: several receivable / payable accounts per customer / supplier - schema, grants and back-fill; create
    with a list (and the old single-account request shape); validation (duplicates, wrong control kind, default added
    to the list); update (new default, removed accounts, type change); voucher form options carry the default and the
    list; receipts and payments post on any of the party's accounts with open items on that account; automatic postings
    keep using the default (party row unchanged).
    VP-01..VP-08: the frontend's automatic control-account selection on receipt / payment vouchers
    (App/src/domains/accounts/models/voucherPartyLine.ts) through VoucherPartyLine.scenarios.mjs - party chosen,
    changed and cleared, manual entries, several lines, an existing voucher, missing account messages, Contra unaffected.

    Each run creates its own company (USD), applies the standard chart (1121 Trade receivables, 2111 Trade payables),
    adds a second receivable (RT1129) and payable (RT2119) control account and creates FY2026 (January Open).
    Test users sign in with a PasswordHasher V3 hash written by SQL; passwords stay in variables and are never printed.

    Author: admin@nexroa.com
    Copyright: (c) 2026 NEXORA
#>

$pcTag = [guid]::NewGuid().ToString('N').Substring(0, 6)
$pc = @{}
$pcDb = 'nexora_acct_engine'
$pcParties = "$GatewayUrl/api/v1/accounts/parties"
$pcVouchers = "$GatewayUrl/api/v1/accounts/vouchers"
$pcChart = "$GatewayUrl/api/v1/accounts/chart/accounts"
$pcPermissions = @('accounts.party.view', 'accounts.party.create', 'accounts.party.edit',
    'accounts.voucher.view', 'accounts.voucher.create', 'accounts.voucher.edit', 'accounts.voucher.submit', 'accounts.voucher.post',
    'accounts.bank.view', 'accounts.bank.configure', 'accounts.journal.view',
    'accounts.coa.view', 'accounts.coa.create')

function Get-PcScalar([string] $Sql) { Get-SqlScalar $Sql $pcDb }

function New-PcUser([string] $Name, [string[]] $Permissions) {
    $username = "rt.$pcTag.$Name"
    $r = Invoke-Api POST "$UserAdminUrl/api/v1/users" (@{ username = $username; email = "$username@rt.nexora.local"; firstName = 'RT'; lastName = $Name; organizationIds = @($pc.Company); defaultOrganizationId = $pc.Company } | ConvertTo-Json -Compress)
    Assert-Equal 201 $r.Code "create $username ($($r.Body))"
    $id = $r.Json.data.id
    Wait-Until { (Get-SqlScalar "select identity_status from useradmin.users where id = '$id';" 'nexora_useradmin') -eq 'Provisioned' } 60 "provisioning of $username"
    $role = (Invoke-Api POST "$UserAdminUrl/api/v1/roles" (@{ code = "RT_PC_$($pcTag)_$Name".ToUpper(); name = "RT control accounts $pcTag $Name" } | ConvertTo-Json -Compress)).Json.data
    Assert-Equal 200 (Invoke-Api PUT "$UserAdminUrl/api/v1/roles/$($role.id)/permissions" (@{ permissionKeys = @(Get-RtPartyPermissions $Permissions); rowVersion = $role.rowVersion } | ConvertTo-Json -Compress)).Code "permissions of $Name"
    Assert-Equal 200 (Invoke-Api PUT "$UserAdminUrl/api/v1/users/$id/roles" (@{ organizationId = $pc.Company; roleIds = @($role.id) } | ConvertTo-Json -Compress)).Code "role of $Name"
    $password = New-PolicyPassword
    Invoke-Sql "update identity.user_credentials set password_hash = '$(New-PasswordHashV3 $password)', must_change_password = false where user_id = '$id';" -Database 'nexora_identity' | Out-Null
    $login = Invoke-Login $username $password
    Assert-Equal 200 $login.Code "login of $username"
    [pscustomobject]@{ Id = $id; Username = $username; Token = $login.Json.data.accessToken }
}

function Invoke-PcAs($User, [string] $Method, [string] $Url, $Body = $null) {
    $json = if ($null -eq $Body) { $null } else { $Body | ConvertTo-Json -Compress -Depth 8 }
    Invoke-Api $Method $Url $json @{ Authorization = "Bearer $($User.Token)" } -NoAuth
}

function Assert-PcError($Response, [int] $Status, [string] $Code, [string] $What) {
    Assert-Equal $Status $Response.Code "$What status ($($Response.Body))"
    Assert-True (@($Response.Json.errors | ForEach-Object { $_.code }) -contains $Code) "$What error code $Code ($($Response.Body))"
}

function Get-PcAccount([string] $Code) { Get-SqlScalar "select id from acctcfg.ledger_accounts where organization_id = '$($pc.Company)' and code = '$Code';" 'nexora_acct_config' }

# A second control account next to an existing one (same group, classification and control kind).
function New-PcControlAccount([string] $TemplateId, [string] $Code) {
    $a = (Invoke-PcAs $pc.Clerk GET "$pcChart/$TemplateId").Json.data
    $body = [ordered]@{ groupId = $a.groupId; code = $Code; name = "RT $Code $($a.controlKind)"; description = $null; isContra = $false; statementClassificationCode = $a.statementClassificationCode
        cashFlowCategory = $a.cashFlowCategory; isPostingAllowed = $true; controlKind = $a.controlKind; sortOrder = 99 }
    $r = Invoke-PcAs $pc.Clerk POST $pcChart $body
    Assert-Equal 201 $r.Code "account $Code ($($r.Body))"
    $r.Json.data.id
}

function New-PcPartyBody([string] $Code, [string] $Type, [hashtable] $Extra = @{}) {
    $body = [ordered]@{ code = $Code; name = "RT party $Code"; partyType = $Type; creditDays = 0 }
    foreach ($k in $Extra.Keys) { $body[$k] = $Extra[$k] }
    $body
}

function Get-PcRows([string] $PartyId) {
    Get-PcScalar "select coalesce(string_agg(control_kind || ':' || ledger_account_id, ',' order by control_kind, sort_order), '') from engine.party_control_accounts where party_id = '$PartyId';"
}

function Invoke-PcPostVoucher([string] $Type, [object[]] $Lines, [string] $PartyId) {
    $d = Invoke-PcAs $pc.Clerk POST $pcVouchers @{ voucherType = $Type; journalDate = '2026-01-20'; bankAccountId = $pc.Bank; narration = "RT $Type $pcTag"; partyId = $PartyId; lines = @($Lines) }
    Assert-Equal 201 $d.Code "$Type draft ($($d.Body))"
    $id = $d.Json.data.journal.id
    Assert-Equal 200 (Invoke-PcAs $pc.Clerk POST "$pcVouchers/$id/submit" @{ rowVersion = $d.Json.data.journal.rowVersion }).Code "$Type submitted"
    Wait-Until { (Invoke-PcAs $pc.Clerk GET "$pcVouchers/$id").Json.data.journal.status -eq 'Approved' } 30 'automatic approval'
    $p = Invoke-PcAs $pc.Clerk POST "$pcVouchers/$id/post"
    Assert-Equal 200 $p.Code "$Type posted ($($p.Body))"
    $id
}

# ---- Set-up --------------------------------------------------------------------------------------------------------
$pcTypes = @{}
foreach ($t in (Invoke-Api GET "$UserAdminUrl/api/v1/organization-unit-types").Json.data) { $pcTypes[$t.code] = $t.id }
$pcEnterprise = Get-SqlScalar "select id from useradmin.organization_units where parent_id is null;" 'nexora_useradmin'
$pcCreated = Invoke-Api POST "$UserAdminUrl/api/v1/organizations" (@{ typeId = $pcTypes['COMPANY']; parentId = $pcEnterprise; code = "RT-PC-$pcTag"; name = "RT control accounts $pcTag"; baseCurrencyCode = 'USD' } | ConvertTo-Json -Compress)
$pc.Company = $pcCreated.Json.data.id

Write-Host "`n[PC] Party control accounts and automatic voucher control-account selection" -ForegroundColor Cyan

Invoke-TestCase 'PC-00' 'Set-up: company, chart, FY2026, second receivable and payable control accounts, bank account; a clerk' {
    Assert-True ([bool]$pc.Company) "company created ($($pcCreated.Body))"
    $setup = New-PcUser 'setup' @('accounts.coa.apply-template', 'accounts.coa.view', 'accounts.year.view', 'accounts.year.create', 'accounts.party.migrate')
    Assert-Equal 200 (Invoke-PcAs $setup POST "$GatewayUrl/api/v1/accounts/chart/apply-template" @{ templateCode = 'STANDARD-IFRS' }).Code 'chart applied'
    Assert-Equal 201 (Invoke-PcAs $setup POST "$GatewayUrl/api/v1/accounts/years" @{ code = 'FY2026'; startDate = '2026-01-01' }).Code 'FY2026 created'
    # Phase 4 C1: a new company starts in Party service mode; this suite covers the 2B endpoints of an unmigrated company.
    Set-RtEngineOwnedParties $setup
    $pc.Clerk = New-PcUser 'clerk' $pcPermissions
    $pc.AR1 = Get-PcAccount '1121'
    $pc.AP1 = Get-PcAccount '2111'
    $pc.Sales = Get-PcAccount '4100'
    $pc.AR2 = New-PcControlAccount $pc.AR1 'RT1129'
    $pc.AP2 = New-PcControlAccount $pc.AP1 'RT2119'
    $b = Invoke-PcAs $pc.Clerk POST "$GatewayUrl/api/v1/accounts/bank-accounts" @{ kind = 'Cash'; name = "RT cash $pcTag"; ledgerAccountId = (Get-PcAccount '1111') }
    Assert-Equal 201 $b.Code "cash account ($($b.Body))"
    $pc.Bank = $b.Json.data.id
}

Invoke-TestCase 'PC-01' 'Schema: party_control_accounts with kind check and unique (party, kind, account); runtime grants incl. DELETE; every party has its default in the list' {
    Assert-Equal '1' (Get-PcScalar "select count(*) from information_schema.tables where table_schema = 'engine' and table_name = 'party_control_accounts';") 'table'
    Assert-Equal 'true|true|true|true' (Get-PcScalar "select has_table_privilege('nexora_engine_app','engine.party_control_accounts','SELECT')||'|'||has_table_privilege('nexora_engine_app','engine.party_control_accounts','INSERT')||'|'||has_table_privilege('nexora_engine_app','engine.party_control_accounts','UPDATE')||'|'||has_table_privilege('nexora_engine_app','engine.party_control_accounts','DELETE');") 'grants'
    Assert-Equal '1' (Get-PcScalar "select count(*) from pg_indexes where schemaname = 'engine' and tablename = 'party_control_accounts' and indexdef like 'CREATE UNIQUE INDEX%party_id, control_kind, ledger_account_id%';") 'unique index'
    # Back-fill and every later save: no party (of any company) lacks its default account in the list.
    Assert-Equal '0' (Get-PcScalar "select count(*) from engine.parties p where (p.receivable_account_id is not null and not exists (select 1 from engine.party_control_accounts a where a.party_id = p.id and a.control_kind = 'Receivable' and a.ledger_account_id = p.receivable_account_id)) or (p.payable_account_id is not null and not exists (select 1 from engine.party_control_accounts a where a.party_id = p.id and a.control_kind = 'Payable' and a.ledger_account_id = p.payable_account_id));") 'defaults present in the list'
}

Invoke-TestCase 'PC-02' 'Create: a customer with two receivable accounts (default first); the old request shape (default only) still works; audited' {
    $r = Invoke-PcAs $pc.Clerk POST $pcParties (New-PcPartyBody "C1-$pcTag" 'Customer' @{ receivableAccountId = $pc.AR1; receivableAccountIds = @($pc.AR1, $pc.AR2) })
    Assert-Equal 201 $r.Code "customer with two accounts ($($r.Body))"
    $pc.C1 = $r.Json.data
    Assert-Equal "$($pc.AR1)|$($pc.AR1),$($pc.AR2)|" "$($pc.C1.receivableAccountId)|$(@($pc.C1.receivableAccountIds) -join ',')|$(@($pc.C1.payableAccountIds) -join ',')" 'answer: default and list'
    Assert-Equal "Receivable:$($pc.AR1),Receivable:$($pc.AR2)" (Get-PcRows $pc.C1.id) 'rows'
    $old = Invoke-PcAs $pc.Clerk POST $pcParties (New-PcPartyBody "C0-$pcTag" 'Customer' @{ receivableAccountId = $pc.AR1 })
    Assert-Equal 201 $old.Code "old request shape ($($old.Body))"
    Assert-Equal "$($pc.AR1)" (@($old.Json.data.receivableAccountIds) -join ',') 'old shape: the default is the list'
    Wait-Until { (Get-SqlScalar "select count(*) from audit.audit_records where action = 'accounts.party.created' and entity_id = '$($pc.C1.id)';" 'nexora_audit') -eq '1' } 30 'creation audited'
}

Invoke-TestCase 'PC-03' 'Validation: duplicates -> 400 party.control_account_duplicate; a payable account as receivable -> 400 party.control_account_invalid; a default missing from the list is added' {
    Assert-PcError (Invoke-PcAs $pc.Clerk POST $pcParties (New-PcPartyBody "CX-$pcTag" 'Customer' @{ receivableAccountId = $pc.AR1; receivableAccountIds = @($pc.AR2, $pc.AR2) })) 400 'party.control_account_duplicate' 'duplicate account'
    Assert-PcError (Invoke-PcAs $pc.Clerk POST $pcParties (New-PcPartyBody "CX-$pcTag" 'Customer' @{ receivableAccountId = $pc.AR1; receivableAccountIds = @($pc.AR1, $pc.AP1) })) 400 'party.control_account_invalid' 'payable account in the receivable list'
    Assert-PcError (Invoke-PcAs $pc.Clerk POST $pcParties (New-PcPartyBody "CX-$pcTag" 'Customer' @{ receivableAccountId = $pc.AR1; receivableAccountIds = @($pc.Sales) })) 400 'party.control_account_invalid' 'non-control account in the list'
    Assert-PcError (Invoke-PcAs $pc.Clerk POST $pcParties (New-PcPartyBody "CX-$pcTag" 'Customer' @{ receivableAccountIds = @($pc.AR1) })) 400 'party.control_account_invalid' 'list without a default'
    $r = Invoke-PcAs $pc.Clerk POST $pcParties (New-PcPartyBody "C2-$pcTag" 'Customer' @{ receivableAccountId = $pc.AR2; receivableAccountIds = @($pc.AR1) })
    Assert-Equal 201 $r.Code "default outside the list ($($r.Body))"
    Assert-Equal "$($pc.AR2),$($pc.AR1)" (@($r.Json.data.receivableAccountIds) -join ',') 'default added first'
    $pc.C2 = $r.Json.data
}

Invoke-TestCase 'PC-04' 'Update: new default and a removed account; Customer -> Both adds payable accounts; Both -> Supplier drops the receivable rows; audited' {
    $u = Invoke-PcAs $pc.Clerk PUT "$pcParties/$($pc.C1.id)" @{ party = (New-PcPartyBody "C1-$pcTag" 'Customer' @{ receivableAccountId = $pc.AR2; receivableAccountIds = @($pc.AR2) }); rowVersion = $pc.C1.rowVersion }
    Assert-Equal 200 $u.Code "new default, AR1 removed ($($u.Body))"
    Assert-Equal "$($pc.AR2)|$($pc.AR2)" "$($u.Json.data.receivableAccountId)|$(@($u.Json.data.receivableAccountIds) -join ',')" 'answer'
    Assert-Equal "Receivable:$($pc.AR2)" (Get-PcRows $pc.C1.id) 'rows after removal'
    Wait-Until { (Get-SqlScalar "select count(*) from audit.audit_records where action = 'accounts.party.updated' and entity_id = '$($pc.C1.id)';" 'nexora_audit') -eq '1' } 30 'update audited'
    $both = Invoke-PcAs $pc.Clerk PUT "$pcParties/$($pc.C1.id)" @{ party = (New-PcPartyBody "C1-$pcTag" 'Both' @{ receivableAccountId = $pc.AR2; receivableAccountIds = @($pc.AR2, $pc.AR1); payableAccountId = $pc.AP2; payableAccountIds = @($pc.AP2, $pc.AP1) }); rowVersion = $u.Json.data.rowVersion }
    Assert-Equal 200 $both.Code "customer -> both ($($both.Body))"
    Assert-Equal "Payable:$($pc.AP2),Payable:$($pc.AP1),Receivable:$($pc.AR2),Receivable:$($pc.AR1)" (Get-PcRows $pc.C1.id) 'rows of a party that is both'
    $pc.Both = $both.Json.data
    $s = Invoke-PcAs $pc.Clerk POST $pcParties (New-PcPartyBody "S1-$pcTag" 'Both' @{ receivableAccountId = $pc.AR1; payableAccountId = $pc.AP1; payableAccountIds = @($pc.AP1, $pc.AP2) })
    Assert-Equal 201 $s.Code "second party that is both ($($s.Body))"
    $sup = Invoke-PcAs $pc.Clerk PUT "$pcParties/$($s.Json.data.id)" @{ party = (New-PcPartyBody "S1-$pcTag" 'Supplier' @{ payableAccountId = $pc.AP1; payableAccountIds = @($pc.AP1, $pc.AP2); receivableAccountIds = @($pc.AR2) }); rowVersion = $s.Json.data.rowVersion }
    Assert-Equal 200 $sup.Code "both -> supplier ($($sup.Body))"
    Assert-Equal "Payable:$($pc.AP1),Payable:$($pc.AP2)" (Get-PcRows $s.Json.data.id) 'receivable rows dropped'
    Assert-Equal '|' "$($sup.Json.data.receivableAccountId)|$(@($sup.Json.data.receivableAccountIds) -join ',')" 'no receivable account left'
    $pc.Supplier = $sup.Json.data
}

Invoke-TestCase 'PC-05' 'Voucher form options: each party carries its default and every account per kind (default first) - what the voucher editor fills in' {
    $options = (Invoke-PcAs $pc.Clerk GET "$pcVouchers/form/parties").Json.data
    $both = @($options | Where-Object id -eq $pc.Both.id)[0]
    Assert-Equal "$($pc.AR2)|$($pc.AR2),$($pc.AR1)|$($pc.AP2)|$($pc.AP2),$($pc.AP1)" "$($both.receivableAccountId)|$(@($both.receivableAccountIds) -join ',')|$($both.payableAccountId)|$(@($both.payableAccountIds) -join ',')" 'options of the party that is both'
    $supplier = @($options | Where-Object id -eq $pc.Supplier.id)[0]
    Assert-Equal "|$($pc.AP1)" "$($supplier.receivableAccountId)|$($supplier.payableAccountId)" 'supplier options'
    $journalOptions = (Invoke-PcAs $pc.Clerk GET "$GatewayUrl/api/v1/accounts/journals/form/parties").Json.data
    Assert-Equal "$($pc.AR2),$($pc.AR1)" (@(@($journalOptions | Where-Object id -eq $pc.Both.id)[0].receivableAccountIds) -join ',') 'journal form options too'
}

Invoke-TestCase 'PC-06' 'Posting: a receipt split over the default and an additional receivable account, and a payment on an additional payable account, post; open items on each account' {
    $receipt = Invoke-PcPostVoucher 'Receipt' @(
        @{ ledgerAccountId = $pc.AR2; debit = 0; credit = 60; description = 'RT default account'; partyId = $pc.Both.id },
        @{ ledgerAccountId = $pc.AR1; debit = 0; credit = 40; description = 'RT additional account'; partyId = $pc.Both.id }) $pc.Both.id
    Assert-Equal "$($pc.AR1):40.0000:Cr,$($pc.AR2):60.0000:Cr" (Get-PcScalar "select string_agg(ledger_account_id || ':' || original_amount || ':' || side, ',' order by original_amount) from engine.open_items where journal_id = '$receipt';") 'receipt open items per account'
    $payment = Invoke-PcPostVoucher 'Payment' @(@{ ledgerAccountId = $pc.AP2; debit = 25; credit = 0; description = 'RT additional payable'; partyId = $pc.Supplier.id }) $pc.Supplier.id
    Assert-Equal "$($pc.AP2):25.0000:Dr" (Get-PcScalar "select string_agg(ledger_account_id || ':' || original_amount || ':' || side, ',') from engine.open_items where journal_id = '$payment';") 'payment open item'
    Assert-Equal '125.0000' (Get-PcScalar "select sum(debit) from engine.gl_entries where journal_id in ('$receipt', '$payment');") 'GL debits (100 bank + 25 payable)'
}

Invoke-TestCase 'PC-07' 'Default kept on the party row for posting / events / reports: parties.receivable_account_id and payable_account_id are the defaults' {
    Assert-Equal "$($pc.AR2)|$($pc.AP2)" (Get-PcScalar "select receivable_account_id || '|' || payable_account_id from engine.parties where id = '$($pc.Both.id)';") 'party row of the party that is both'
    Assert-Equal "|$($pc.AP1)" (Get-PcScalar "select coalesce(receivable_account_id::text, '') || '|' || payable_account_id from engine.parties where id = '$($pc.Supplier.id)';") 'party row of the supplier'
}

# ---- Frontend scenarios (voucherPartyLine.ts through Node) -----------------------------------------------------------
$pcScenarioOutput = & node (Join-Path $PSScriptRoot 'VoucherPartyLine.scenarios.mjs') (Join-Path $NexoraRepoRoot 'App') 2>&1 | Out-String
$pcScenarios = @{}
try { foreach ($s in ($pcScenarioOutput | ConvertFrom-Json).results) { $pcScenarios[$s.id] = $s } } catch { }

function Assert-PcScenario([string] $Id) {
    Assert-True ($pcScenarios.Count -gt 0) "scenario script ran ($pcScenarioOutput)"
    $s = $pcScenarios[$Id]
    Assert-True ($null -ne $s) "scenario $Id reported"
    Assert-True ([bool]$s.ok) "scenario $Id ($($s.message))"
}

Invoke-TestCase 'VP-01' 'Voucher editor: customer on a receipt / supplier on a payment fills the default control account and the party on the first empty line; no amount' { Assert-PcScenario 'VP-01' }
Invoke-TestCase 'VP-02' 'Voucher editor: no empty line -> a line is added; the user''s lines stay' { Assert-PcScenario 'VP-02' }
Invoke-TestCase 'VP-03' 'Voucher editor: party change updates only the filled line (amount and texts kept); clearing the party removes only the filled values' { Assert-PcScenario 'VP-03' }
Invoke-TestCase 'VP-04' 'Voucher editor: lines the user changed are never overwritten; a line already carrying the account and party is not duplicated' { Assert-PcScenario 'VP-04' }
Invoke-TestCase 'VP-05' 'Voucher editor: split over several lines with manual amounts; a party change touches only the filled line' { Assert-PcScenario 'VP-05' }
Invoke-TestCase 'VP-06' 'Voucher editor: no valid control account (none set, inactive / not postable, wrong party type) -> clear message, nothing filled' { Assert-PcScenario 'VP-06' }
Invoke-TestCase 'VP-07' 'Voucher editor: an existing voucher''s lines count as manual; a party change keeps them' { Assert-PcScenario 'VP-07' }
Invoke-TestCase 'VP-08' 'Voucher editor: Contra vouchers are not affected' { Assert-PcScenario 'VP-08' }
Invoke-TestCase 'VP-09' 'Voucher editor: with a party chosen the account dropdown offers only its own receivable / payable accounts (default first) plus all other accounts' { Assert-PcScenario 'VP-09' }
