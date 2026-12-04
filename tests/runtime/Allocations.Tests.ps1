<#
.SYNOPSIS
    Allocation runtime tests (Phase 2B, Sprint 11 C5). Dot-sourced by Invoke-RuntimeTests.ps1.

.DESCRIPTION
    AL-00..AL-09 (ReceivablesPayables.md s1.4, exit X5): schema, guard trigger, grants, permission and setting; a receipt
    voucher that settles 60 % of an invoice leaves a 40 % advance; oldest-first suggestion and manual allocation;
    over-allocation, cross-party, same-side and unknown items refused; reversal restores both open amounts and keeps the
    row; reversing a journal with active allocations is refused (journal.allocated); a voucher proposal that exceeds the
    open amount at posting refuses the posting; GL rows never change through allocations; verify stays 0; the
    auto-suggest setting; a branch-scoped user cannot allocate company-level items.

    Each run creates its own company (USD) with branch B1, applies the standard chart (1112 Bank, 1121 Trade receivables,
    2111 Trade payables), creates FY2026, a bank account, customers C and C2 and supplier S (30 credit days).
    Test users sign in with a PasswordHasher V3 hash written by SQL; passwords stay in variables and are never printed.

    Author: admin@nexroa.com
    Copyright: (c) 2026 NEXORA
#>

$alTag = [guid]::NewGuid().ToString('N').Substring(0, 6)
$al = @{}
$alDb = 'nexora_acct_engine'
$alApi = "$GatewayUrl/api/v1/accounts/allocations"
$alPermissions = @('accounts.journal.view', 'accounts.journal.create', 'accounts.journal.submit', 'accounts.journal.post', 'accounts.journal.reverse',
    'accounts.voucher.view', 'accounts.voucher.create', 'accounts.voucher.edit', 'accounts.voucher.submit', 'accounts.voucher.post',
    'accounts.party.view', 'accounts.party.create', 'accounts.bank.view', 'accounts.bank.configure', 'accounts.allocation.manage',
    'config.setting.view', 'config.setting.configure')

function Get-AlScalar([string] $Sql) { Get-SqlScalar $Sql $alDb }

function New-AlUser([string] $Name, [string[]] $Permissions) {
    $username = "rt.$alTag.$Name"
    $r = Invoke-Api POST "$UserAdminUrl/api/v1/users" (@{ username = $username; email = "$username@rt.nexora.local"; firstName = 'RT'; lastName = $Name; organizationIds = @($al.Company); defaultOrganizationId = $al.Company } | ConvertTo-Json -Compress)
    Assert-Equal 201 $r.Code "create $username ($($r.Body))"
    $id = $r.Json.data.id
    Wait-Until { (Get-SqlScalar "select identity_status from useradmin.users where id = '$id';" 'nexora_useradmin') -eq 'Provisioned' } 60 "provisioning of $username"
    $role = (Invoke-Api POST "$UserAdminUrl/api/v1/roles" (@{ code = "RT_AL_$($alTag)_$Name".ToUpper(); name = "RT allocations $alTag $Name" } | ConvertTo-Json -Compress)).Json.data
    Assert-Equal 200 (Invoke-Api PUT "$UserAdminUrl/api/v1/roles/$($role.id)/permissions" (@{ permissionKeys = @($Permissions); rowVersion = $role.rowVersion } | ConvertTo-Json -Compress)).Code "permissions of $Name"
    Assert-Equal 200 (Invoke-Api PUT "$UserAdminUrl/api/v1/users/$id/roles" (@{ organizationId = $al.Company; roleIds = @($role.id) } | ConvertTo-Json -Compress)).Code "role of $Name"
    $password = New-PolicyPassword
    Invoke-Sql "update identity.user_credentials set password_hash = '$(New-PasswordHashV3 $password)', must_change_password = false where user_id = '$id';" -Database 'nexora_identity' | Out-Null
    $login = Invoke-Login $username $password
    Assert-Equal 200 $login.Code "login of $username"
    [pscustomobject]@{ Id = $id; Username = $username; Token = $login.Json.data.accessToken }
}

function Invoke-AlAs($User, [string] $Method, [string] $Url, $Body = $null) {
    $json = if ($null -eq $Body) { $null } else { $Body | ConvertTo-Json -Compress -Depth 8 }
    Invoke-Api $Method $Url $json @{ Authorization = "Bearer $($User.Token)" } -NoAuth
}

function Assert-AlError($Response, [int] $Status, [string] $Code, [string] $What) {
    Assert-Equal $Status $Response.Code "$What status ($($Response.Body))"
    Assert-True (@($Response.Json.errors | ForEach-Object { $_.code }) -contains $Code) "$What error code $Code ($($Response.Body))"
}

function Get-AlAccount([string] $Code) { Get-SqlScalar "select id from acctcfg.ledger_accounts where organization_id = '$($al.Company)' and code = '$Code';" 'nexora_acct_config' }

function New-AlLine([string] $Account, [decimal] $Debit, [decimal] $Credit, $Party = $null, [string] $Ref = $null) {
    $line = [ordered]@{ ledgerAccountId = $Account; debit = $Debit; credit = $Credit; description = 'RT allocation line' }
    if ($Party) { $line.partyId = $Party }
    if ($Ref) { $line.documentRef = $Ref }
    $line
}

# General journal: draft -> submit -> auto-approval -> post; returns the journal id.
function Invoke-AlJournal([object[]] $Lines, [string] $Date) {
    $d = Invoke-AlAs $al.Clerk POST "$GatewayUrl/api/v1/accounts/journals" ([ordered]@{ journalDate = $Date; narration = "RT allocations $alTag"; lines = $Lines })
    Assert-Equal 201 $d.Code "journal draft ($($d.Body))"
    $id = $d.Json.data.id
    Assert-Equal 200 (Invoke-AlAs $al.Clerk POST "$GatewayUrl/api/v1/accounts/journals/$id/submit" @{ rowVersion = $d.Json.data.rowVersion }).Code 'submit'
    Wait-Until { (Invoke-AlAs $al.Clerk GET "$GatewayUrl/api/v1/accounts/journals/$id").Json.data.status -eq 'Approved' } 30 'automatic approval'
    Assert-Equal 200 (Invoke-AlAs $al.Clerk POST "$GatewayUrl/api/v1/accounts/journals/$id/post").Code 'post'
    $id
}

# Voucher draft -> submit -> auto-approval; returns the draft answer (not posted).
function New-AlApprovedVoucher([string] $Type, $Party, [object[]] $Lines, [object[]] $Allocations) {
    $d = Invoke-AlAs $al.Clerk POST "$GatewayUrl/api/v1/accounts/vouchers" @{ voucherType = $Type; journalDate = '2026-01-20'; bankAccountId = $al.Bank; partyId = $Party; narration = "RT $Type $alTag"; lines = @($Lines); allocations = @($Allocations) }
    Assert-Equal 201 $d.Code "voucher draft ($($d.Body))"
    $id = $d.Json.data.journal.id
    Assert-Equal 200 (Invoke-AlAs $al.Clerk POST "$GatewayUrl/api/v1/accounts/vouchers/$id/submit" @{ rowVersion = $d.Json.data.journal.rowVersion }).Code 'voucher submit'
    Wait-Until { (Invoke-AlAs $al.Clerk GET "$GatewayUrl/api/v1/accounts/vouchers/$id").Json.data.journal.status -eq 'Approved' } 30 'voucher approval'
    $d.Json.data
}

function Get-AlItem([string] $JournalId) { Get-AlScalar "select id from engine.open_items where journal_id = '$JournalId' limit 1;" }

function Get-AlOpen([string] $ItemId) { Get-AlScalar "select open_amount::numeric(19,0)||'|'||status from engine.open_items where id = '$ItemId';" }

function Get-AlGlCount { Get-AlScalar "select count(*)||'|'||coalesce(sum(base_debit - base_credit), 0)::numeric(19,0) from engine.gl_entries where organization_id = '$($al.Company)';" }

# ---- Set-up --------------------------------------------------------------------------------------------------------
$alTypes = @{}
foreach ($t in (Invoke-Api GET "$UserAdminUrl/api/v1/organization-unit-types").Json.data) { $alTypes[$t.code] = $t.id }
$alEnterprise = Get-SqlScalar "select id from useradmin.organization_units where parent_id is null;" 'nexora_useradmin'
$alCreated = Invoke-Api POST "$UserAdminUrl/api/v1/organizations" (@{ typeId = $alTypes['COMPANY']; parentId = $alEnterprise; code = "RT-AL-$alTag"; name = "RT allocations $alTag"; baseCurrencyCode = 'USD' } | ConvertTo-Json -Compress)
$al.Company = $alCreated.Json.data.id
$al.B1 = (Invoke-Api POST "$UserAdminUrl/api/v1/organizations" (@{ typeId = $alTypes['BRANCH']; parentId = $al.Company; code = "RT-AL-$alTag-B1"; name = "RT allocations branch B1" } | ConvertTo-Json -Compress)).Json.data.id

Write-Host "`n[AL] Allocations and advances" -ForegroundColor Cyan

Invoke-TestCase 'AL-00' 'Set-up: company, chart, FY2026, bank account; customers C and C2, supplier S; invoices INV1 1000 (Jan 5) and INV2 500 (Jan 10) for C, INV3 300 for C2, bill 400 from S' {
    Assert-True ([bool]$al.Company) "company created ($($alCreated.Body))"
    $setup = New-AlUser 'setup' @('accounts.coa.apply-template', 'accounts.coa.view', 'accounts.year.view', 'accounts.year.create')
    Assert-Equal 200 (Invoke-AlAs $setup POST "$GatewayUrl/api/v1/accounts/chart/apply-template" @{ templateCode = 'STANDARD-IFRS' }).Code 'chart applied'
    Assert-Equal 201 (Invoke-AlAs $setup POST "$GatewayUrl/api/v1/accounts/years" @{ code = 'FY2026'; startDate = '2026-01-01' }).Code 'FY2026 created'
    foreach ($a in @(@('BankLedger', '1112'), @('Receivable', '1121'), @('Payable', '2111'), @('Sales', '4100'), @('Cogs', '5100'))) { $al[$a[0]] = Get-AlAccount $a[1] }
    $al.Clerk = New-AlUser 'clerk' $alPermissions
    $al.Viewer = New-AlUser 'viewer' @('accounts.party.view')
    $al.Bank = (Invoke-AlAs $al.Clerk POST "$GatewayUrl/api/v1/accounts/bank-accounts" @{ kind = 'Bank'; ledgerAccountId = $al.BankLedger; name = "RT bank $alTag" }).Json.data.id
    foreach ($p in @(@('C', 'Customer'), @('C2', 'Customer'), @('S', 'Supplier'))) {
        $body = @{ code = "$($p[0])-$alTag"; name = "RT $($p[0])"; partyType = $p[1]; creditDays = 30 }
        if ($p[1] -eq 'Customer') { $body.receivableAccountId = $al.Receivable } else { $body.payableAccountId = $al.Payable }
        $r = Invoke-AlAs $al.Clerk POST "$GatewayUrl/api/v1/accounts/parties" $body
        Assert-Equal 201 $r.Code "party $($p[0]) ($($r.Body))"
        $al[$p[0]] = $r.Json.data.id
    }
    $al.Inv1 = Get-AlItem (Invoke-AlJournal @((New-AlLine $al.Receivable 1000 0 $al.C "INV1-$alTag"), (New-AlLine $al.Sales 0 1000)) '2026-01-05')
    $al.Inv2 = Get-AlItem (Invoke-AlJournal @((New-AlLine $al.Receivable 500 0 $al.C "INV2-$alTag"), (New-AlLine $al.Sales 0 500)) '2026-01-10')
    $al.Inv3Journal = Invoke-AlJournal @((New-AlLine $al.Receivable 300 0 $al.C2 "INV3-$alTag"), (New-AlLine $al.Sales 0 300)) '2026-01-10'
    $al.Inv3 = Get-AlItem $al.Inv3Journal
    $al.Bill = Get-AlItem (Invoke-AlJournal @((New-AlLine $al.Cogs 400 0), (New-AlLine $al.Payable 0 400 $al.S "BILL-$alTag")) '2026-01-08')
    Assert-True ([bool]$al.Inv1 -and [bool]$al.Inv2 -and [bool]$al.Inv3 -and [bool]$al.Bill) 'open items created'
}

Invoke-TestCase 'AL-01' 'Schema and catalogue: allocations and voucher_allocations, guard and no-truncate triggers, no DELETE on allocations; accounts.allocation.manage and accounts.allocation.auto-suggest registered' {
    Assert-Equal '2' (Get-AlScalar "select count(*) from information_schema.tables where table_schema = 'engine' and table_name in ('allocations','voucher_allocations');") 'tables'
    Assert-Equal '3' (Get-AlScalar "select count(*) from pg_trigger where not tgisinternal and tgrelid::regclass::text in ('engine.allocations','engine.voucher_allocations');") 'guard and no-truncate triggers'
    Assert-Equal 'true|false|true' (Get-AlScalar "select has_table_privilege('nexora_engine_app','engine.allocations','UPDATE')||'|'||has_table_privilege('nexora_engine_app','engine.allocations','DELETE')||'|'||has_table_privilege('nexora_engine_app','engine.voucher_allocations','DELETE');") 'runtime grants'
    Assert-Equal '1' (Get-SqlScalar "select count(*) from useradmin.permissions where key = 'accounts.allocation.manage' and active;" 'nexora_useradmin') 'permission registered'
    Assert-Equal '1' (Get-SqlScalar "select count(*) from config.setting_definitions where key = 'accounts.allocation.auto-suggest' and active;" 'nexora_config') 'setting registered'
}

Invoke-TestCase 'AL-02' 'Receipt voucher settling 60 % of INV1: proposals stored on the draft; at posting the receipt advance keeps 40 %, INV1 is partly allocated; allocation source Voucher; GL rows only from the voucher' {
    $before = Get-AlGlCount
    $v = New-AlApprovedVoucher 'Receipt' $al.C @((New-AlLine $al.Receivable 0 1000 $al.C "RCPT-$alTag")) @(@{ openItemId = $al.Inv1; amount = 600 })
    Assert-Equal "$($al.Inv1)|600" "$($v.allocations[0].openItemId)|$([double]$v.allocations[0].amount)" 'proposal on the draft'
    $p = Invoke-AlAs $al.Clerk POST "$GatewayUrl/api/v1/accounts/vouchers/$($v.journal.id)/post"
    Assert-Equal 200 $p.Code "post ($($p.Body))"
    $al.Receipt = $v.journal.id
    $al.Advance = Get-AlItem $v.journal.id
    Assert-Equal 'Advance|1000|400|PartlyAllocated' (Get-AlScalar "select kind||'|'||original_amount::numeric(19,0)||'|'||open_amount::numeric(19,0)||'|'||status from engine.open_items where id = '$($al.Advance)';") '40 % advance stays open'
    Assert-Equal '400|PartlyAllocated' (Get-AlOpen $al.Inv1) 'INV1 partly allocated'
    Assert-Equal "Voucher|$($v.journal.id)|600" (Get-AlScalar "select source||'|'||journal_id||'|'||amount::numeric(19,0) from engine.allocations where credit_open_item_id = '$($al.Advance)';") 'voucher allocation row'
    $after = Get-AlGlCount
    Assert-Equal "$([int]($before.Split('|')[0]) + 2)|0" $after 'only the two voucher GL rows were added (balanced)'
}

Invoke-TestCase 'AL-03' 'Suggest oldest due first and allocate manually: the advance settles INV1; both items Settled; GL unchanged; audited' {
    $al.Gl = Get-AlGlCount
    $s = Invoke-AlAs $al.Clerk GET "$alApi/suggest?partyId=$($al.C)&openItemId=$($al.Advance)"
    Assert-Equal 200 $s.Code "suggest ($($s.Body))"
    Assert-Equal "1|$($al.Inv1)|400|0" "$(@($s.Json.data.items).Count)|$($s.Json.data.items[0].debitOpenItemId)|$([double]$s.Json.data.items[0].amount)|$([double]$s.Json.data.remaining)" 'oldest due first: INV1 400'
    $a = Invoke-AlAs $al.Clerk POST $alApi @{ partyId = $al.C; items = @($s.Json.data.items) }
    Assert-Equal 201 $a.Code "allocate ($($a.Body))"
    Assert-Equal '0|Settled' (Get-AlOpen $al.Inv1) 'INV1 settled'
    Assert-Equal '0|Settled' (Get-AlOpen $al.Advance) 'advance settled'
    Assert-Equal $al.Gl (Get-AlGlCount) 'GL unchanged by allocation'
    Wait-Until { (Get-SqlScalar "select count(*) from audit.audit_records where action = 'accounts.allocation.created' and entity_id = '$($al.C)';" 'nexora_audit') -eq '1' } 30 'manual allocation audited'
    Assert-Equal 2 @((Invoke-AlAs $al.Clerk GET "$($alApi)?partyId=$($al.C)").Json.data).Count 'two allocations listed for C'
}

Invoke-TestCase 'AL-04' 'Refusals: over-allocation (409), cross-party (400), two debit items (400), unknown item (400), settled item (409), viewer without accounts.allocation.manage (403)' {
    $al.CreditNote = Get-AlItem (Invoke-AlJournal @((New-AlLine $al.Sales 100 0), (New-AlLine $al.Receivable 0 100 $al.C "CN-$alTag")) '2026-01-12')
    Assert-AlError (Invoke-AlAs $al.Clerk POST $alApi @{ partyId = $al.C; items = @(@{ debitOpenItemId = $al.Inv2; creditOpenItemId = $al.CreditNote; amount = 150 }) }) 409 'allocation.exceeds_open' 'more than the credit note'
    Assert-AlError (Invoke-AlAs $al.Clerk POST $alApi @{ partyId = $al.C; items = @(@{ debitOpenItemId = $al.Inv3; creditOpenItemId = $al.CreditNote; amount = 50 }) }) 400 'allocation.mismatch' 'invoice of another customer'
    Assert-AlError (Invoke-AlAs $al.Clerk POST $alApi @{ partyId = $al.C; items = @(@{ debitOpenItemId = $al.Inv2; creditOpenItemId = $al.Inv1; amount = 10 }) }) 400 'allocation.sides_invalid' 'two debit items'
    Assert-AlError (Invoke-AlAs $al.Clerk POST $alApi @{ partyId = $al.C; items = @(@{ debitOpenItemId = $al.Inv2; creditOpenItemId = [guid]::NewGuid().ToString(); amount = 10 }) }) 400 'allocation.item_unknown' 'unknown item'
    Assert-AlError (Invoke-AlAs $al.Clerk POST $alApi @{ partyId = $al.C; items = @(@{ debitOpenItemId = $al.Inv1; creditOpenItemId = $al.CreditNote; amount = 10 }) }) 409 'allocation.exceeds_open' 'settled invoice'
    Assert-Equal 403 (Invoke-AlAs $al.Viewer POST $alApi @{ partyId = $al.C; items = @(@{ debitOpenItemId = $al.Inv2; creditOpenItemId = $al.CreditNote; amount = 10 }) }).Code 'viewer'
    Assert-Equal '500|Open' (Get-AlOpen $al.Inv2) 'INV2 untouched by the refused requests'
}

Invoke-TestCase 'AL-05' 'Reverse: reason required (400); both open amounts restored, row kept with reason; second reverse 409; audited; trigger refuses delete and amount change' {
    $al.Gl = Get-AlGlCount
    $a = Invoke-AlAs $al.Clerk POST $alApi @{ partyId = $al.C; items = @(@{ debitOpenItemId = $al.Inv2; creditOpenItemId = $al.CreditNote; amount = 100 }) }
    Assert-Equal 201 $a.Code "allocate the credit note ($($a.Body))"
    $id = $a.Json.data[0].id
    Assert-Equal '400|PartlyAllocated' (Get-AlOpen $al.Inv2) 'INV2 partly allocated'
    Assert-Equal 400 (Invoke-AlAs $al.Clerk POST "$alApi/$id/reverse" @{ reason = 'x' }).Code 'reason too short'
    $r = Invoke-AlAs $al.Clerk POST "$alApi/$id/reverse" @{ reason = 'RT wrong invoice' }
    Assert-Equal 200 $r.Code "reverse ($($r.Body))"
    Assert-Equal '500|Open' (Get-AlOpen $al.Inv2) 'INV2 restored'
    Assert-Equal '100|Open' (Get-AlOpen $al.CreditNote) 'credit note restored'
    Assert-Equal 'RT wrong invoice|100' (Get-AlScalar "select reverse_reason||'|'||amount::numeric(19,0) from engine.allocations where id = '$id' and reversed_at is not null;") 'row kept with the reason'
    Assert-AlError (Invoke-AlAs $al.Clerk POST "$alApi/$id/reverse" @{ reason = 'RT again please' }) 409 'allocation.already_reversed' 'second reverse'
    Wait-Until { (Get-SqlScalar "select count(*) from audit.audit_records where action = 'accounts.allocation.reversed' and entity_id = '$id';" 'nexora_audit') -eq '1' } 30 'reversal audited'
    $del = Invoke-Sql "delete from engine.allocations where id = '$id';" -Database $alDb -AllowFailure
    Assert-True ($del.Code -ne 0 -and $del.Output -like '*cannot be deleted*') "trigger refuses delete ($($del.Output))"
    $upd = Invoke-Sql "update engine.allocations set amount = 1 where id = '$id';" -Database $alDb -AllowFailure
    Assert-True ($upd.Code -ne 0 -and $upd.Output -like '*may only be reversed*') "trigger refuses amount change ($($upd.Output))"
    Assert-Equal $al.Gl (Get-AlGlCount) 'GL unchanged by allocations and their reversal'
}

Invoke-TestCase 'AL-06' 'Journal reversal: a journal with active allocations is refused (409 journal.allocated); without allocations its open items become Reversed' {
    $inv1Journal = Get-AlScalar "select journal_id from engine.open_items where id = '$($al.Inv1)';"
    $rv = (Invoke-AlAs $al.Clerk GET "$GatewayUrl/api/v1/accounts/journals/$inv1Journal").Json.data.rowVersion
    Assert-AlError (Invoke-AlAs $al.Clerk POST "$GatewayUrl/api/v1/accounts/journals/$inv1Journal/reverse" @{ rowVersion = $rv }) 409 'journal.allocated' 'reverse an allocated invoice'
    $rv3 = (Invoke-AlAs $al.Clerk GET "$GatewayUrl/api/v1/accounts/journals/$($al.Inv3Journal)").Json.data.rowVersion
    Assert-Equal 200 (Invoke-AlAs $al.Clerk POST "$GatewayUrl/api/v1/accounts/journals/$($al.Inv3Journal)/reverse" @{ rowVersion = $rv3 }).Code 'reverse an unallocated invoice'
    Assert-Equal '0|Reversed' (Get-AlOpen $al.Inv3) 'INV3 reversed'
}

Invoke-TestCase 'AL-07' 'Voucher proposals: save checks (other party 400, more than open 409); a proposal that exceeds the open amount at posting refuses the posting (409) and posts nothing' {
    Assert-AlError (Invoke-AlAs $al.Clerk POST "$GatewayUrl/api/v1/accounts/vouchers" @{ voucherType = 'Payment'; journalDate = '2026-01-20'; bankAccountId = $al.Bank; partyId = $al.S; narration = 'RT'; lines = @((New-AlLine $al.Payable 400 0 $al.S)); allocations = @(@{ openItemId = $al.Inv2; amount = 100 }) }) 400 'allocation.mismatch' 'customer invoice on a supplier payment'
    Assert-AlError (Invoke-AlAs $al.Clerk POST "$GatewayUrl/api/v1/accounts/vouchers" @{ voucherType = 'Payment'; journalDate = '2026-01-20'; bankAccountId = $al.Bank; partyId = $al.S; narration = 'RT'; lines = @((New-AlLine $al.Payable 400 0 $al.S)); allocations = @(@{ openItemId = $al.Bill; amount = 500 }) }) 409 'allocation.exceeds_open' 'more than the bill'
    $v = New-AlApprovedVoucher 'Payment' $al.S @((New-AlLine $al.Payable 400 0 $al.S "PAY-$alTag")) @(@{ openItemId = $al.Bill; amount = 400 })
    $debitNote = Get-AlItem (Invoke-AlJournal @((New-AlLine $al.Payable 50 0 $al.S "DN-$alTag"), (New-AlLine $al.Cogs 0 50)) '2026-01-15')
    Assert-Equal 201 (Invoke-AlAs $al.Clerk POST $alApi @{ partyId = $al.S; items = @(@{ debitOpenItemId = $debitNote; creditOpenItemId = $al.Bill; amount = 50 }) }).Code 'debit note settles 50 of the bill'
    $gl = Get-AlGlCount
    Assert-AlError (Invoke-AlAs $al.Clerk POST "$GatewayUrl/api/v1/accounts/vouchers/$($v.journal.id)/post") 409 'allocation.exceeds_open' 'post with an outdated proposal'
    Assert-Equal 'Approved|' (Get-AlScalar "select status||'|'||coalesce(number,'') from engine.journals where id = '$($v.journal.id)';") 'voucher still approved, no number'
    Assert-Equal $gl (Get-AlGlCount) 'nothing posted'
    Assert-Equal '350|PartlyAllocated' (Get-AlOpen $al.Bill) 'bill keeps 350 open'
}

Invoke-TestCase 'AL-08' 'Verify (X5): open items equal the control-account balances after allocations, reversals and journal reversal; party ledger closing equals the open-item balance' {
    $rows = @((Invoke-AlAs $al.Clerk GET "$GatewayUrl/api/v1/accounts/open-items/verify").Json.data | Where-Object { $_.ledgerAccountId -in @($al.Receivable, $al.Payable) })
    Assert-Equal 2 $rows.Count "both control accounts listed ($($rows | ConvertTo-Json -Compress))"
    Assert-True (@($rows | Where-Object { [double]$_.difference -ne 0 }).Count -eq 0) 'difference 0'
    $open = [double](Get-AlScalar "select coalesce(sum(case side when 'Dr' then open_amount else -open_amount end), 0) from engine.open_items where party_id = '$($al.C)' and status <> 'Reversed';")
    $ledger = (Invoke-AlAs $al.Clerk GET "$GatewayUrl/api/v1/accounts/parties/$($al.C)/ledger?from=2026-01-01&to=2026-12-31").Json.data
    Assert-Equal "$open" "$([double]$ledger.closingBalance)" 'party ledger closing = open-item balance'
}

Invoke-TestCase 'AL-09' 'Setting accounts.allocation.auto-suggest (default true, false switches the voucher panel pre-fill off); a branch-scoped user cannot allocate company-level items (403)' {
    Assert-Equal $true (Invoke-AlAs $al.Clerk GET "$GatewayUrl/api/v1/accounts/vouchers/form/open-items?partyId=$($al.C)&voucherType=Receipt").Json.data.autoSuggest 'default true'
    Assert-Equal 200 (Invoke-AlAs $al.Clerk PUT "$ConfigUrl/api/v1/settings/accounts.allocation.auto-suggest" @{ scope = 'Organization'; value = $false }).Code 'set false'
    Wait-Until { (Invoke-AlAs $al.Clerk GET "$GatewayUrl/api/v1/accounts/vouchers/form/open-items?partyId=$($al.C)&voucherType=Receipt").Json.data.autoSuggest -eq $false } 30 'panel pre-fill off'
    Invoke-AlAs $al.Clerk DELETE "$ConfigUrl/api/v1/settings/accounts.allocation.auto-suggest?scope=Organization" | Out-Null
    $branch = New-AlUser 'branch' @('accounts.party.view', 'accounts.allocation.manage')
    $scope = Invoke-Api PUT "$UserAdminUrl/api/v1/users/$($branch.Id)/data-scopes?organizationId=$($al.Company)" (@{ scopes = @(@{ scopeType = 'Unit'; unitId = $al.B1; includeDescendants = $true }) } | ConvertTo-Json -Compress -Depth 5)
    Assert-Equal 200 $scope.Code "data scope B1 ($($scope.Body))"
    Assert-AlError (Invoke-AlAs $branch POST $alApi @{ partyId = $al.C; items = @(@{ debitOpenItemId = $al.Inv2; creditOpenItemId = $al.CreditNote; amount = 10 }) }) 403 'data_scope.denied' 'branch user on company-level items'
}
