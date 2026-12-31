<#
.SYNOPSIS
    Parties and open-item runtime tests (Phase 2B, Sprint 10 C1). Dot-sourced by Invoke-RuntimeTests.ps1.

.DESCRIPTION
    PT-00..PT-10 (ReceivablesPayables.md s1.1-s1.3, s1.5): schema, grants and the open-item guard; party create / edit /
    status with control-account checks, unique codes and the masked tax id; the control-account rule with the setting
    Block (default) and Warn; open items written at posting (invoice, credit note, supplier invoice), the party ledger,
    the sub-ledger verify; reversal sets open items to Reversed; code lock and inactive parties; permissions.

    Each run creates its own company (USD), applies the standard chart (1121 Trade receivables = Receivable, 2111 Trade
    payables = Payable) and creates FY2026 (January Open). No approval rules: submitted journals are auto-approved.
    Test users sign in with a PasswordHasher V3 hash written by SQL; passwords stay in variables and are never printed.

    Author: admin@nexroa.com
    Copyright: (c) 2026 NEXORA
#>

$ptTag = [guid]::NewGuid().ToString('N').Substring(0, 6)
$pt = @{}
$ptDb = 'nexora_acct_engine'
$ptParties = "$GatewayUrl/api/v1/accounts/parties"
$ptJournals = "$GatewayUrl/api/v1/accounts/journals"
$ptPermissions = @('accounts.party.view', 'accounts.party.create', 'accounts.party.edit', 'accounts.party.deactivate', 'accounts.party.export',
    'accounts.journal.view', 'accounts.journal.create', 'accounts.journal.edit', 'accounts.journal.submit', 'accounts.journal.post', 'accounts.journal.reverse',
    'config.setting.view', 'config.setting.configure')

function Get-PtScalar([string] $Sql) { Get-SqlScalar $Sql $ptDb }

function New-PtUser([string] $Name, [string[]] $Permissions) {
    $username = "rt.$ptTag.$Name"
    $r = Invoke-Api POST "$UserAdminUrl/api/v1/users" (@{ username = $username; email = "$username@rt.nexora.local"; firstName = 'RT'; lastName = $Name; organizationIds = @($pt.Company); defaultOrganizationId = $pt.Company } | ConvertTo-Json -Compress)
    Assert-Equal 201 $r.Code "create $username ($($r.Body))"
    $id = $r.Json.data.id
    Wait-Until { (Get-SqlScalar "select identity_status from useradmin.users where id = '$id';" 'nexora_useradmin') -eq 'Provisioned' } 60 "provisioning of $username"
    if ($Permissions.Count -gt 0) {
        $role = (Invoke-Api POST "$UserAdminUrl/api/v1/roles" (@{ code = "RT_PT_$($ptTag)_$Name".ToUpper(); name = "RT parties $ptTag $Name" } | ConvertTo-Json -Compress)).Json.data
        Assert-Equal 200 (Invoke-Api PUT "$UserAdminUrl/api/v1/roles/$($role.id)/permissions" (@{ permissionKeys = @(Get-RtPartyPermissions $Permissions); rowVersion = $role.rowVersion } | ConvertTo-Json -Compress)).Code "permissions of $Name"
        Assert-Equal 200 (Invoke-Api PUT "$UserAdminUrl/api/v1/users/$id/roles" (@{ organizationId = $pt.Company; roleIds = @($role.id) } | ConvertTo-Json -Compress)).Code "role of $Name"
    }
    $password = New-PolicyPassword
    Invoke-Sql "update identity.user_credentials set password_hash = '$(New-PasswordHashV3 $password)', must_change_password = false where user_id = '$id';" -Database 'nexora_identity' | Out-Null
    $login = Invoke-Login $username $password
    Assert-Equal 200 $login.Code "login of $username"
    [pscustomobject]@{ Id = $id; Username = $username; Token = $login.Json.data.accessToken }
}

function Invoke-PtAs($User, [string] $Method, [string] $Url, $Body = $null) {
    $json = if ($null -eq $Body) { $null } else { $Body | ConvertTo-Json -Compress -Depth 8 }
    Invoke-Api $Method $Url $json @{ Authorization = "Bearer $($User.Token)" } -NoAuth
}

function Assert-PtError($Response, [int] $Status, [string] $Code, [string] $What) {
    Assert-Equal $Status $Response.Code "$What status ($($Response.Body))"
    Assert-True (@($Response.Json.errors | ForEach-Object { $_.code }) -contains $Code) "$What error code $Code ($($Response.Body))"
}

function Get-PtAccount([string] $Code) { Get-SqlScalar "select id from acctcfg.ledger_accounts where organization_id = '$($pt.Company)' and code = '$Code';" 'nexora_acct_config' }

function New-PtParty([string] $Code, [string] $Type, [hashtable] $Extra = @{}) {
    $body = @{ code = $Code; name = "RT party $Code"; partyType = $Type; creditDays = 30 }
    if ($Type -in 'Customer', 'Both') { $body.receivableAccountId = $pt.Receivable }
    if ($Type -in 'Supplier', 'Both') { $body.payableAccountId = $pt.Payable }
    foreach ($k in $Extra.Keys) { $body[$k] = $Extra[$k] }
    Invoke-PtAs $pt.Clerk POST $ptParties $body
}

function New-PtLine([string] $Account, [decimal] $Debit, [decimal] $Credit, $Party = $null, [string] $Ref = $null) {
    $line = [ordered]@{ ledgerAccountId = $Account; debit = $Debit; credit = $Credit; description = 'RT line' }
    if ($Party) { $line.partyId = $Party }
    if ($Ref) { $line.documentRef = $Ref }
    $line
}

function New-PtDraft([object[]] $Lines, [string] $Date = '2026-01-15') {
    Invoke-PtAs $pt.Clerk POST $ptJournals ([ordered]@{ journalDate = $Date; narration = "RT parties $ptTag"; lines = $Lines })
}

# Draft -> submit -> (auto-approved) -> post; returns the journal id and the submit answer.
function Invoke-PtPost([object[]] $Lines) {
    $draft = New-PtDraft $Lines
    Assert-Equal 201 $draft.Code "draft ($($draft.Body))"
    $id = $draft.Json.data.id
    $submit = Invoke-PtAs $pt.Clerk POST "$ptJournals/$id/submit" @{ rowVersion = $draft.Json.data.rowVersion }
    Assert-Equal 200 $submit.Code "submit ($($submit.Body))"
    Wait-Until { (Invoke-PtAs $pt.Clerk GET "$ptJournals/$id").Json.data.status -eq 'Approved' } 30 'automatic approval'
    $post = Invoke-PtAs $pt.Clerk POST "$ptJournals/$id/post"
    Assert-Equal 200 $post.Code "post ($($post.Body))"
    [pscustomobject]@{ Id = $id; Submit = $submit; Number = $post.Json.data.number }
}

# The comma keeps a one-element result an array (PowerShell 5.1 unrolls it on return, and a single object has no Count).
function Get-PtOpenItems([string] $JournalId) { , @((Invoke-PtAs $pt.Clerk GET "$GatewayUrl/api/v1/accounts/open-items?pageSize=100").Json.data.items | Where-Object journalId -eq $JournalId) }

function Set-PtManualLines($Value) {
    $api = "$ConfigUrl/api/v1/settings/accounts.control-account.manual-lines"
    if ($null -eq $Value) { return Invoke-PtAs $pt.Clerk DELETE "$($api)?scope=Organization" }
    Invoke-PtAs $pt.Clerk PUT $api @{ scope = 'Organization'; value = $Value }
}

# ---- Set-up --------------------------------------------------------------------------------------------------------
$ptTypes = @{}
foreach ($t in (Invoke-Api GET "$UserAdminUrl/api/v1/organization-unit-types").Json.data) { $ptTypes[$t.code] = $t.id }
$ptEnterprise = Get-SqlScalar "select id from useradmin.organization_units where parent_id is null;" 'nexora_useradmin'
$ptCreated = Invoke-Api POST "$UserAdminUrl/api/v1/organizations" (@{ typeId = $ptTypes['COMPANY']; parentId = $ptEnterprise; code = "RT-PT-$ptTag"; name = "RT parties $ptTag"; baseCurrencyCode = 'USD' } | ConvertTo-Json -Compress)
$pt.Company = $ptCreated.Json.data.id

Write-Host "`n[PT] Parties and open items" -ForegroundColor Cyan

Invoke-TestCase 'PT-00' 'Set-up: company, chart, FY2026; a clerk with party, journal and setting permissions; a viewer without party permissions' {
    Assert-True ([bool]$pt.Company) "company created ($($ptCreated.Body))"
    $setup = New-PtUser 'setup' @('accounts.coa.apply-template', 'accounts.coa.view', 'accounts.year.view', 'accounts.year.create', 'accounts.party.migrate')
    Assert-Equal 200 (Invoke-PtAs $setup POST "$GatewayUrl/api/v1/accounts/chart/apply-template" @{ templateCode = 'STANDARD-IFRS' }).Code 'chart applied'
    Assert-Equal 201 (Invoke-PtAs $setup POST "$GatewayUrl/api/v1/accounts/years" @{ code = 'FY2026'; startDate = '2026-01-01' }).Code 'FY2026 created'
    # Phase 4 C1: a new company starts in Party service mode; this suite covers the 2B endpoints of an unmigrated company.
    Set-RtEngineOwnedParties $setup
    $pt.Receivable = Get-PtAccount '1121'
    $pt.Payable = Get-PtAccount '2111'
    $pt.Cash = Get-PtAccount '1111'
    $pt.Sales = Get-PtAccount '4100'
    $pt.Cogs = Get-PtAccount '5100'
    $pt.Clerk = New-PtUser 'clerk' $ptPermissions
    $pt.Viewer = New-PtUser 'viewer' @('accounts.journal.view')
}

Invoke-TestCase 'PT-01' 'Schema: parties, open items, addresses; party columns on journal lines; runtime grants without DELETE on open items; ux_parties_code_ci' {
    Assert-Equal '5' (Get-PtScalar "select count(*) from information_schema.tables where table_schema = 'engine' and table_name in ('parties','open_items','party_addresses','addresses','address_types');") 'tables'
    Assert-Equal '5' (Get-PtScalar "select count(*) from information_schema.columns where table_schema = 'engine' and table_name = 'journal_lines' and column_name in ('party_id','document_ref','document_date','due_date','is_generated');") 'journal line columns'
    $grants = Get-PtScalar "select has_table_privilege('nexora_engine_app','engine.open_items','INSERT')||'|'||has_table_privilege('nexora_engine_app','engine.open_items','UPDATE')||'|'||has_table_privilege('nexora_engine_app','engine.open_items','DELETE')||'|'||has_table_privilege('nexora_engine_app','engine.parties','DELETE');"
    Assert-Equal 'true|true|false|false' $grants 'runtime grants'
    Assert-Equal '1' (Get-PtScalar "select count(*) from pg_indexes where schemaname = 'engine' and indexname = 'ux_parties_code_ci';") 'case-insensitive code index'
}

Invoke-TestCase 'PT-02' 'Parties: create with control-account checks, unique codes ignoring case, tax id masked (full only for editors), list filter, audit without the tax id' {
    $r = New-PtParty "C-$ptTag" 'Customer' @{ taxId = '29ABCDE1234F1Z5'; category = 'RETAIL'; addresses = @(@{ addressTypeCode = 'BILLING'; line1 = '1 Test Road'; city = 'Chennai'; countryCode = 'IN' }) }
    Assert-Equal 201 $r.Code "customer created ($($r.Body))"
    $pt.Customer = $r.Json.data
    Assert-True ("$($r.Json.data.taxIdMasked)" -like '*1Z5' -and "$($r.Json.data.taxIdMasked)" -notlike '*ABCDE*') "tax id masked ($($r.Json.data.taxIdMasked))"
    Assert-Equal 'BILLING|Chennai' "$(@($r.Json.data.addresses)[0].addressTypeCode)|$(@($r.Json.data.addresses)[0].city)" 'address stored'
    Assert-Equal '29ABCDE1234F1Z5' (Invoke-PtAs $pt.Clerk GET "$ptParties/$($pt.Customer.id)/tax-id").Json.data.taxId 'editor sees the full tax id'
    Assert-PtError (New-PtParty "c-$ptTag" 'Customer') 409 'party.code_exists' 'same code in other case'
    Assert-PtError (New-PtParty "X-$ptTag" 'Customer' @{ receivableAccountId = $pt.Payable }) 400 'party.control_account_invalid' 'payable account as receivable'
    Assert-PtError (New-PtParty "Y-$ptTag" 'Supplier' @{ payableAccountId = $null }) 400 'party.control_account_invalid' 'supplier without payable account'
    $s = New-PtParty "S-$ptTag" 'Supplier'
    Assert-Equal 201 $s.Code "supplier created ($($s.Body))"
    $pt.Supplier = $s.Json.data
    $list = @((Invoke-PtAs $pt.Clerk GET "$($ptParties)?partyType=Customer&category=retail").Json.data.items)
    Assert-Equal "1|C-$ptTag" "$($list.Count)|$($list[0].code)" 'list filtered by type and category (ignoring case)'
    Wait-Until { (Get-SqlScalar "select count(*) from audit.audit_records where action = 'accounts.party.created' and entity_id = '$($pt.Customer.id)';" 'nexora_audit') -eq '1' } 30 'creation audited'
    Assert-Equal '0' (Get-SqlScalar "select count(*) from audit.audit_records where entity_id = '$($pt.Customer.id)' and new_values::text like '%ABCDE1234%';" 'nexora_audit') 'audit never holds the full tax id'
}

Invoke-TestCase 'PT-03' 'Control-account rule (Block): receivable line without party, party on a non-control line, supplier on a receivable line, unknown party -> 400' {
    $d = New-PtDraft @((New-PtLine $pt.Receivable 100 0), (New-PtLine $pt.Sales 0 100))
    Assert-Equal 201 $d.Code "draft without party saved ($($d.Body))"
    Assert-PtError (Invoke-PtAs $pt.Clerk POST "$ptJournals/$($d.Json.data.id)/submit" @{ rowVersion = $d.Json.data.rowVersion }) 400 'journal.party_required' 'submit without party'
    $d2 = New-PtDraft @((New-PtLine $pt.Cash 100 0 $pt.Customer.id), (New-PtLine $pt.Sales 0 100))
    Assert-PtError (Invoke-PtAs $pt.Clerk POST "$ptJournals/$($d2.Json.data.id)/submit" @{ rowVersion = $d2.Json.data.rowVersion }) 400 'journal.party_not_allowed' 'party on a cash line'
    $d3 = New-PtDraft @((New-PtLine $pt.Receivable 100 0 $pt.Supplier.id), (New-PtLine $pt.Sales 0 100))
    Assert-PtError (Invoke-PtAs $pt.Clerk POST "$ptJournals/$($d3.Json.data.id)/submit" @{ rowVersion = $d3.Json.data.rowVersion }) 400 'party.type_mismatch' 'supplier on a receivable line'
    Assert-PtError (New-PtDraft @((New-PtLine $pt.Receivable 100 0 ([guid]::NewGuid().ToString())), (New-PtLine $pt.Sales 0 100))) 400 'party.unknown' 'unknown party at save'
}

Invoke-TestCase 'PT-04' 'Open items at posting: customer invoice (Dr, due = date + credit days), customer credit (CreditNote), supplier invoice (Cr); party balance and ledger' {
    $inv = Invoke-PtPost @((New-PtLine $pt.Receivable 1000 0 $pt.Customer.id "INV-$ptTag"), (New-PtLine $pt.Sales 0 1000))
    $pt.Invoice = $inv
    $items = Get-PtOpenItems $inv.Id
    Assert-Equal "1|Invoice|Dr|1000|1000|2026-02-14|INV-$ptTag" "$($items.Count)|$($items[0].kind)|$($items[0].side)|$([double]$items[0].originalAmount)|$([double]$items[0].openAmount)|$($items[0].dueDate)|$($items[0].documentRef)" 'invoice open item'
    $credit = Invoke-PtPost @((New-PtLine $pt.Cash 400 0), (New-PtLine $pt.Receivable 0 400 $pt.Customer.id))
    $c = Get-PtOpenItems $credit.Id
    Assert-Equal '1|CreditNote|Cr|400' "$($c.Count)|$($c[0].kind)|$($c[0].side)|$([double]$c[0].originalAmount)" 'credit open item'
    $sup = Invoke-PtPost @((New-PtLine $pt.Cogs 250 0), (New-PtLine $pt.Payable 0 250 $pt.Supplier.id "BILL-$ptTag"))
    $s = Get-PtOpenItems $sup.Id
    Assert-Equal '1|Invoice|Cr|250' "$($s.Count)|$($s[0].kind)|$($s[0].side)|$([double]$s[0].originalAmount)" 'supplier invoice open item'
    $party = (Invoke-PtAs $pt.Clerk GET "$ptParties/$($pt.Customer.id)").Json.data
    Assert-Equal '600|2|True' "$([double]$party.balance)|$($party.openItemCount)|$($party.isUsed)" 'customer balance from open items'
    $ledger = (Invoke-PtAs $pt.Clerk GET "$ptParties/$($pt.Customer.id)/ledger?from=2026-01-01&to=2026-12-31").Json.data
    Assert-Equal '0|2|600' "$([double]$ledger.openingBalance)|$(@($ledger.lines).Count)|$([double]$ledger.closingBalance)" 'party ledger'
    Assert-Equal '1000|600' "$([double]@($ledger.lines)[0].balance)|$([double]@($ledger.lines)[1].balance)" 'running balance'
}

Invoke-TestCase 'PT-05' 'Setting Warn: a receivable line without party posts with warning journal.party_missing and shows as unassigned in verify; reset to Block' {
    try {
        Assert-Equal 200 (Set-PtManualLines 'Warn').Code 'setting Warn for the company'
        $p = Invoke-PtPost @((New-PtLine $pt.Receivable 70 0), (New-PtLine $pt.Sales 0 70))
        Assert-True (@($p.Submit.Json.data.warnings | ForEach-Object code) -contains 'journal.party_missing') "warning journal.party_missing ($($p.Submit.Body))"
        Assert-Equal 0 (Get-PtOpenItems $p.Id).Count 'no open item for a line without party'
    }
    finally { Set-PtManualLines $null | Out-Null }
    $row = @((Invoke-PtAs $pt.Clerk GET "$GatewayUrl/api/v1/accounts/open-items/verify?accountId=$($pt.Receivable)").Json.data)[0]
    Assert-Equal '600|600|70|0' "$([double]$row.partyLinesBalance)|$([double]$row.openItemsBalance)|$([double]$row.unassignedBalance)|$([double]$row.difference)" 'verify: party lines = open items, unassigned listed'
    $d = New-PtDraft @((New-PtLine $pt.Receivable 10 0), (New-PtLine $pt.Sales 0 10))
    Assert-PtError (Invoke-PtAs $pt.Clerk POST "$ptJournals/$($d.Json.data.id)/submit" @{ rowVersion = $d.Json.data.rowVersion }) 400 'journal.party_required' 'Block again after the reset'
}

Invoke-TestCase 'PT-06' 'Verify (X5): difference 0 for receivable and payable control accounts' {
    $rows = @((Invoke-PtAs $pt.Clerk GET "$GatewayUrl/api/v1/accounts/open-items/verify").Json.data)
    $mine = @($rows | Where-Object { $_.ledgerAccountId -in @($pt.Receivable, $pt.Payable) })
    Assert-Equal 2 $mine.Count "both control accounts listed ($($rows | ConvertTo-Json -Compress))"
    Assert-True (@($mine | Where-Object { [double]$_.difference -ne 0 }).Count -eq 0) 'difference 0 everywhere'
    Assert-Equal '-250' "$([double](@($mine | Where-Object ledgerAccountId -eq $pt.Payable)[0].openItemsBalance))" 'payable open items (credit negative)'
}

Invoke-TestCase 'PT-07' 'Reversal: the reversed invoice''s open item becomes Reversed with open amount 0; verify stays 0' {
    $row = (Invoke-PtAs $pt.Clerk GET "$ptJournals/$($pt.Invoice.Id)").Json.data
    $r = Invoke-PtAs $pt.Clerk POST "$ptJournals/$($pt.Invoice.Id)/reverse" @{ rowVersion = $row.rowVersion }
    Assert-Equal 200 $r.Code "reverse ($($r.Body))"
    $item = @(Get-PtOpenItems $pt.Invoice.Id)[0]
    Assert-Equal 'Reversed|0' "$($item.status)|$([double]$item.openAmount)" 'open item reversed'
    Assert-Equal 0 (Get-PtOpenItems $r.Json.data.reversalJournalId).Count 'the reversal creates no open item'
    $v = @((Invoke-PtAs $pt.Clerk GET "$GatewayUrl/api/v1/accounts/open-items/verify?accountId=$($pt.Receivable)").Json.data)[0]
    Assert-Equal '0' "$([double]$v.difference)" 'verify difference 0 after the reversal'
    Assert-Equal '-400' "$([double](Invoke-PtAs $pt.Clerk GET "$ptParties/$($pt.Customer.id)").Json.data.balance)" 'customer balance without the reversed invoice'
}

Invoke-TestCase 'PT-08' 'Code lock and status: a used party keeps its code (409); an inactive party is refused on new lines; reactivate' {
    $p = (Invoke-PtAs $pt.Clerk GET "$ptParties/$($pt.Customer.id)").Json.data
    $body = @{ party = @{ code = "C2-$ptTag"; name = $p.name; partyType = 'Customer'; creditDays = 30; receivableAccountId = $pt.Receivable; category = 'RETAIL' }; rowVersion = $p.rowVersion }
    Assert-PtError (Invoke-PtAs $pt.Clerk PUT "$ptParties/$($p.id)" $body) 409 'party.code_locked' 'rename a used party'
    $off = Invoke-PtAs $pt.Clerk POST "$ptParties/$($p.id)/deactivate" @{ rowVersion = $p.rowVersion }
    Assert-Equal 'False' "$($off.Json.data.active)" "deactivated ($($off.Body))"
    $d = New-PtDraft @((New-PtLine $pt.Receivable 10 0 $p.id), (New-PtLine $pt.Sales 0 10))
    Assert-PtError (Invoke-PtAs $pt.Clerk POST "$ptJournals/$($d.Json.data.id)/submit" @{ rowVersion = $d.Json.data.rowVersion }) 400 'party.inactive' 'inactive party'
    Assert-Equal 'True' "$((Invoke-PtAs $pt.Clerk POST "$ptParties/$($p.id)/reactivate" @{ rowVersion = $off.Json.data.rowVersion }).Json.data.active)" 'reactivated'
}

Invoke-TestCase 'PT-09' 'Permissions: party list needs accounts.party.view, tax id needs accounts.party.edit, export audited' {
    Assert-Equal 403 (Invoke-PtAs $pt.Viewer GET $ptParties).Code 'list without accounts.party.view'
    Assert-Equal 403 (Invoke-PtAs $pt.Viewer GET "$ptParties/$($pt.Customer.id)/tax-id").Code 'tax id without accounts.party.edit'
    $e = Invoke-PtAs $pt.Clerk GET "$ptParties/export"
    Assert-Equal 200 $e.Code "export ($($e.Code))"
    Assert-True (@($e.Json.data.rows | Where-Object { "$($_.taxIdMasked)" -like '*ABCDE*' }).Count -eq 0) 'export masks the tax id'
    Wait-Until { [int](Get-SqlScalar "select count(*) from audit.audit_records where action = 'accounts.party.exported';" 'nexora_audit') -ge 1 } 30 'export audited'
}

Invoke-TestCase 'PT-10' 'Open-item guard: only open amount and status may change; deletes are refused for every role' {
    $id = @(Get-PtOpenItems $pt.Invoice.Id)[0].id
    $u = Invoke-Sql "update engine.open_items set original_amount = 1 where id = '$id';" -Database $ptDb -AllowFailure
    Assert-True ($u.Code -ne 0 -and $u.Output -like '*may change only*') "amount change refused ($($u.Output))"
    $d = Invoke-Sql "delete from engine.open_items where id = '$id';" -Database $ptDb -AllowFailure
    Assert-True ($d.Code -ne 0 -and $d.Output -like '*cannot be deleted*') "delete refused ($($d.Output))"
}
