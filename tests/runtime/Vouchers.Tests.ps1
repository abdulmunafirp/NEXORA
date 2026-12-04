<#
.SYNOPSIS
    Bank account and voucher runtime tests (Phase 2B, Sprint 10 C2). Dot-sourced by Invoke-RuntimeTests.ps1.

.DESCRIPTION
    VO-00..VO-10 (CashAndBank.md s1.1-s1.2, VoucherManagement.md): schema; bank / cash accounts (control-kind check,
    one per ledger account, masked number, reveal for configurers); receipt, payment and contra vouchers with the
    generated bank line, gapless numbers per type (RCV / PAY / CON), advance open items; validation (line sides, bank
    lines, same account); approval transaction types and accounts.voucher.approval-required; print data; list and
    export; vouchers cannot be edited through the journal endpoint; copy and reverse; numbering.voucher.format must
    contain {TYPE}; permissions.

    Each run creates its own company (USD), applies the standard chart (1111 Cash on hand = Cash, 1112 Bank = Bank,
    1121 Trade receivables = Receivable) and creates FY2026 (January Open). No approval rules: auto-approval.
    Test users sign in with a PasswordHasher V3 hash written by SQL; passwords stay in variables and are never printed.

    Author: admin@nexroa.com
    Copyright: (c) 2026 NEXORA
#>

$voTag = [guid]::NewGuid().ToString('N').Substring(0, 6)
$vo = @{}
$voDb = 'nexora_acct_engine'
$voVouchers = "$GatewayUrl/api/v1/accounts/vouchers"
$voBanks = "$GatewayUrl/api/v1/accounts/bank-accounts"
$voPermissions = @('accounts.voucher.view', 'accounts.voucher.create', 'accounts.voucher.edit', 'accounts.voucher.submit', 'accounts.voucher.cancel',
    'accounts.voucher.post', 'accounts.voucher.reverse', 'accounts.voucher.export', 'accounts.voucher.print',
    'accounts.bank.view', 'accounts.bank.configure', 'accounts.party.view', 'accounts.party.create',
    'accounts.journal.view', 'accounts.journal.create', 'accounts.journal.edit', 'accounts.journal.submit', 'accounts.journal.post',
    'config.setting.view', 'config.setting.configure')

function Get-VoScalar([string] $Sql) { Get-SqlScalar $Sql $voDb }

function New-VoUser([string] $Name, [string[]] $Permissions) {
    $username = "rt.$voTag.$Name"
    $r = Invoke-Api POST "$UserAdminUrl/api/v1/users" (@{ username = $username; email = "$username@rt.nexora.local"; firstName = 'RT'; lastName = $Name; organizationIds = @($vo.Company); defaultOrganizationId = $vo.Company } | ConvertTo-Json -Compress)
    Assert-Equal 201 $r.Code "create $username ($($r.Body))"
    $id = $r.Json.data.id
    Wait-Until { (Get-SqlScalar "select identity_status from useradmin.users where id = '$id';" 'nexora_useradmin') -eq 'Provisioned' } 60 "provisioning of $username"
    if ($Permissions.Count -gt 0) {
        $role = (Invoke-Api POST "$UserAdminUrl/api/v1/roles" (@{ code = "RT_VO_$($voTag)_$Name".ToUpper(); name = "RT vouchers $voTag $Name" } | ConvertTo-Json -Compress)).Json.data
        Assert-Equal 200 (Invoke-Api PUT "$UserAdminUrl/api/v1/roles/$($role.id)/permissions" (@{ permissionKeys = @($Permissions); rowVersion = $role.rowVersion } | ConvertTo-Json -Compress)).Code "permissions of $Name"
        Assert-Equal 200 (Invoke-Api PUT "$UserAdminUrl/api/v1/users/$id/roles" (@{ organizationId = $vo.Company; roleIds = @($role.id) } | ConvertTo-Json -Compress)).Code "role of $Name"
    }
    $password = New-PolicyPassword
    Invoke-Sql "update identity.user_credentials set password_hash = '$(New-PasswordHashV3 $password)', must_change_password = false where user_id = '$id';" -Database 'nexora_identity' | Out-Null
    $login = Invoke-Login $username $password
    Assert-Equal 200 $login.Code "login of $username"
    [pscustomobject]@{ Id = $id; Username = $username; Token = $login.Json.data.accessToken }
}

function Invoke-VoAs($User, [string] $Method, [string] $Url, $Body = $null) {
    $json = if ($null -eq $Body) { $null } else { $Body | ConvertTo-Json -Compress -Depth 8 }
    Invoke-Api $Method $Url $json @{ Authorization = "Bearer $($User.Token)" } -NoAuth
}

function Assert-VoError($Response, [int] $Status, [string] $Code, [string] $What) {
    Assert-Equal $Status $Response.Code "$What status ($($Response.Body))"
    Assert-True (@($Response.Json.errors | ForEach-Object { $_.code }) -contains $Code) "$What error code $Code ($($Response.Body))"
}

function Get-VoAccount([string] $Code) { Get-SqlScalar "select id from acctcfg.ledger_accounts where organization_id = '$($vo.Company)' and code = '$Code';" 'nexora_acct_config' }

function New-VoVoucher([string] $Type, [string] $Bank, [object[]] $Lines = @(), [hashtable] $Extra = @{}) {
    $body = [ordered]@{ voucherType = $Type; journalDate = '2026-01-20'; bankAccountId = $Bank; narration = "RT $Type $voTag"; lines = @($Lines) }
    foreach ($k in $Extra.Keys) { $body[$k] = $Extra[$k] }
    Invoke-VoAs $vo.Clerk POST $voVouchers $body
}

function New-VoLine([string] $Account, [decimal] $Debit, [decimal] $Credit, $Party = $null, [string] $Ref = $null) {
    $line = [ordered]@{ ledgerAccountId = $Account; debit = $Debit; credit = $Credit; description = 'RT voucher line' }
    if ($Party) { $line.partyId = $Party }
    if ($Ref) { $line.documentRef = $Ref }
    $line
}

# Draft (already created) -> submit -> auto-approval -> post; returns the posting answer.
function Invoke-VoPost($Draft) {
    Assert-Equal 201 $Draft.Code "voucher draft ($($Draft.Body))"
    $id = $Draft.Json.data.journal.id
    $s = Invoke-VoAs $vo.Clerk POST "$voVouchers/$id/submit" @{ rowVersion = $Draft.Json.data.journal.rowVersion }
    Assert-Equal 200 $s.Code "submit ($($s.Body))"
    Wait-Until { (Invoke-VoAs $vo.Clerk GET "$voVouchers/$id").Json.data.journal.status -eq 'Approved' } 30 'automatic approval'
    $p = Invoke-VoAs $vo.Clerk POST "$voVouchers/$id/post"
    Assert-Equal 200 $p.Code "post ($($p.Body))"
    [pscustomobject]@{ Id = $id; Number = $p.Json.data.number }
}

function Set-VoSetting([string] $Key, $Value) {
    $api = "$ConfigUrl/api/v1/settings/$Key"
    if ($null -eq $Value) { return Invoke-VoAs $vo.Clerk DELETE "$($api)?scope=Organization" }
    Invoke-VoAs $vo.Clerk PUT $api @{ scope = 'Organization'; value = $Value }
}

# ---- Set-up --------------------------------------------------------------------------------------------------------
$voTypes = @{}
foreach ($t in (Invoke-Api GET "$UserAdminUrl/api/v1/organization-unit-types").Json.data) { $voTypes[$t.code] = $t.id }
$voEnterprise = Get-SqlScalar "select id from useradmin.organization_units where parent_id is null;" 'nexora_useradmin'
$voCreated = Invoke-Api POST "$UserAdminUrl/api/v1/organizations" (@{ typeId = $voTypes['COMPANY']; parentId = $voEnterprise; code = "RT-VO-$voTag"; name = "RT vouchers $voTag"; baseCurrencyCode = 'USD' } | ConvertTo-Json -Compress)
$vo.Company = $voCreated.Json.data.id

Write-Host "`n[VO] Bank accounts and vouchers" -ForegroundColor Cyan

Invoke-TestCase 'VO-00' 'Set-up: company, chart, FY2026; a clerk with voucher, bank, party, journal and setting permissions; a viewer' {
    Assert-True ([bool]$vo.Company) "company created ($($voCreated.Body))"
    $setup = New-VoUser 'setup' @('accounts.coa.apply-template', 'accounts.coa.view', 'accounts.year.view', 'accounts.year.create')
    Assert-Equal 200 (Invoke-VoAs $setup POST "$GatewayUrl/api/v1/accounts/chart/apply-template" @{ templateCode = 'STANDARD-IFRS' }).Code 'chart applied'
    Assert-Equal 201 (Invoke-VoAs $setup POST "$GatewayUrl/api/v1/accounts/years" @{ code = 'FY2026'; startDate = '2026-01-01' }).Code 'FY2026 created'
    $vo.CashLedger = Get-VoAccount '1111'
    $vo.BankLedger = Get-VoAccount '1112'
    $vo.Receivable = Get-VoAccount '1121'
    $vo.Sales = Get-VoAccount '4100'
    $vo.Rent = Get-VoAccount '6200'
    $vo.Clerk = New-VoUser 'clerk' $voPermissions
    $vo.Viewer = New-VoUser 'viewer' @('accounts.bank.view', 'accounts.journal.view')
    $c = Invoke-VoAs $vo.Clerk POST "$GatewayUrl/api/v1/accounts/parties" @{ code = "C-$voTag"; name = 'RT voucher customer'; partyType = 'Customer'; creditDays = 0; receivableAccountId = $vo.Receivable }
    Assert-Equal 201 $c.Code "customer ($($c.Body))"
    $vo.Customer = $c.Json.data.id
}

Invoke-TestCase 'VO-01' 'Schema and settings: bank_accounts and voucher columns; numbering.voucher.format must contain {TYPE}' {
    Assert-Equal '1' (Get-VoScalar "select count(*) from information_schema.tables where table_schema = 'engine' and table_name = 'bank_accounts';") 'bank_accounts table'
    Assert-Equal '7' (Get-VoScalar "select count(*) from information_schema.columns where table_schema = 'engine' and table_name = 'journals' and column_name in ('voucher_mode','bank_account_id','counter_bank_account_id','party_id','payee','instrument_no','instrument_date');") 'voucher columns'
    Assert-Equal 'true|false' (Get-VoScalar "select has_table_privilege('nexora_engine_app','engine.bank_accounts','UPDATE')||'|'||has_table_privilege('nexora_engine_app','engine.bank_accounts','DELETE');") 'runtime grants'
    Assert-VoError (Set-VoSetting 'numbering.voucher.format' 'RC-{FY}-{SEQ:6}') 400 'setting.value_invalid' 'voucher format without {TYPE}'
}

Invoke-TestCase 'VO-02' 'Bank accounts: control-kind check, one per ledger account, masked number, reveal for configurers only, audit without the number' {
    $b = Invoke-VoAs $vo.Clerk POST $voBanks @{ kind = 'Bank'; ledgerAccountId = $vo.BankLedger; name = "RT bank $voTag"; bankName = 'RT Bank'; accountNumber = '001234567890'; routingCode = 'rtbk0001234' }
    Assert-Equal 201 $b.Code "bank account ($($b.Body))"
    $vo.Bank = $b.Json.data.id
    Assert-True ("$($b.Json.data.accountNumberMasked)" -like '*7890' -and "$($b.Json.data.accountNumberMasked)" -notlike '*123456*') "number masked ($($b.Json.data.accountNumberMasked))"
    Assert-Equal 'RTBK0001234' $b.Json.data.routingCode 'routing code upper case'
    $c = Invoke-VoAs $vo.Clerk POST $voBanks @{ kind = 'Cash'; ledgerAccountId = $vo.CashLedger; name = "RT cash $voTag" }
    Assert-Equal 201 $c.Code "cash account ($($c.Body))"
    $vo.Cash = $c.Json.data.id
    Assert-VoError (Invoke-VoAs $vo.Clerk POST $voBanks @{ kind = 'Bank'; ledgerAccountId = $vo.Sales; name = 'RT wrong' }) 400 'bank_account.ledger_account_invalid' 'income account as bank'
    Assert-VoError (Invoke-VoAs $vo.Clerk POST $voBanks @{ kind = 'Bank'; ledgerAccountId = $vo.BankLedger; name = 'RT twice' }) 409 'bank_account.ledger_account_taken' 'second bank account on one ledger account'
    Assert-Equal '001234567890' (Invoke-VoAs $vo.Clerk GET "$voBanks/$($vo.Bank)/account-number").Json.data.accountNumber 'configurer sees the number'
    Assert-Equal 403 (Invoke-VoAs $vo.Viewer GET "$voBanks/$($vo.Bank)/account-number").Code 'viewer cannot reveal the number'
    Assert-Equal 200 (Invoke-VoAs $vo.Viewer GET $voBanks).Code 'viewer lists bank accounts'
    Assert-Equal '0' (Get-SqlScalar "select count(*) from audit.audit_records where entity_id = '$($vo.Bank)' and new_values::text like '%34567890%';" 'nexora_audit') 'audit never holds the full number'
}

Invoke-TestCase 'VO-03' 'Receipt: credit lines + generated bank debit, RCV numbers per type, advance open item for the customer line' {
    $r = Invoke-VoPost (New-VoVoucher 'Receipt' $vo.Bank @((New-VoLine $vo.Receivable 0 600 $vo.Customer "ADV-$voTag"), (New-VoLine $vo.Sales 0 400)) @{ partyId = $vo.Customer; instrumentNo = 'CHQ-001' })
    Assert-Equal 'RCV-FY2026-000001' $r.Number 'first receipt number'
    $vo.Receipt = $r.Id
    $v = (Invoke-VoAs $vo.Clerk GET "$voVouchers/$($r.Id)").Json.data
    $gen = @($v.journal.lines | Where-Object isGenerated)
    Assert-Equal "1|$($vo.BankLedger)|1000|3" "$($gen.Count)|$($gen[0].ledgerAccountId)|$([double]$gen[0].debit)|$(@($v.journal.lines).Count)" 'generated bank debit line'
    Assert-Equal '3' (Get-VoScalar "select count(*) from engine.gl_entries where journal_id = '$($r.Id)';") 'GL rows equal the lines'
    $item = @((Invoke-VoAs $vo.Clerk GET "$GatewayUrl/api/v1/accounts/open-items?partyId=$($vo.Customer)").Json.data.items)[0]
    Assert-Equal 'Advance|Cr|600' "$($item.kind)|$($item.side)|$([double]$item.originalAmount)" 'receipt party line is an advance'
    $r2 = Invoke-VoPost (New-VoVoucher 'Receipt' $vo.Cash @((New-VoLine $vo.Sales 0 50)))
    Assert-Equal 'RCV-FY2026-000002' $r2.Number 'second receipt number (gapless per type)'
}

Invoke-TestCase 'VO-04' 'Payment and contra: own sequences PAY / CON; contra credits the source and debits the destination' {
    $p = Invoke-VoPost (New-VoVoucher 'Payment' $vo.Cash @((New-VoLine $vo.Rent 300 0)) @{ payee = 'RT landlord' })
    Assert-Equal 'PAY-FY2026-000001' $p.Number 'payment number'
    $vo.Payment = $p.Id
    $c = Invoke-VoPost (New-VoVoucher 'Contra' $vo.Cash @() @{ counterBankAccountId = $vo.Bank; amount = 100 })
    Assert-Equal 'CON-FY2026-000001' $c.Number 'contra number'
    $rows = (Get-VoScalar "select string_agg(ledger_account_id::text||':'||base_debit::numeric(19,2)||':'||base_credit::numeric(19,2), ',' order by line_no) from engine.gl_entries where journal_id = '$($c.Id)';")
    Assert-Equal "$($vo.CashLedger):0.00:100.00,$($vo.BankLedger):100.00:0.00" $rows 'contra GL rows'
    $vo.Contra = $c.Id
}

Invoke-TestCase 'VO-05' 'Validation: debit line on a receipt, bank line among user lines, same account on a contra, inactive bank account' {
    Assert-VoError (New-VoVoucher 'Receipt' $vo.Bank @((New-VoLine $vo.Sales 100 0))) 400 'voucher.line_side_invalid' 'debit line on a receipt'
    $d = New-VoVoucher 'Receipt' $vo.Bank @((New-VoLine $vo.CashLedger 0 100))
    Assert-Equal 201 $d.Code "draft with a cash line saved ($($d.Body))"
    Assert-VoError (Invoke-VoAs $vo.Clerk POST "$voVouchers/$($d.Json.data.journal.id)/submit" @{ rowVersion = $d.Json.data.journal.rowVersion }) 400 'voucher.bank_line_not_allowed' 'cash account as a receipt line'
    Assert-VoError (New-VoVoucher 'Contra' $vo.Bank @() @{ counterBankAccountId = $vo.Bank; amount = 10 }) 400 'voucher.same_bank_account' 'contra with one account'
    $bank = (Invoke-VoAs $vo.Clerk GET "$voBanks/$($vo.Cash)").Json.data
    $off = Invoke-VoAs $vo.Clerk POST "$voBanks/$($vo.Cash)/deactivate" @{ rowVersion = $bank.rowVersion }
    Assert-Equal 200 $off.Code "deactivate cash account ($($off.Body))"
    Assert-VoError (New-VoVoucher 'Payment' $vo.Cash @((New-VoLine $vo.Rent 10 0))) 400 'voucher.bank_account_inactive' 'inactive bank account'
    Assert-Equal 200 (Invoke-VoAs $vo.Clerk POST "$voBanks/$($vo.Cash)/reactivate" @{ rowVersion = $off.Json.data.rowVersion }).Code 'reactivate cash account'
}

Invoke-TestCase 'VO-06' 'Approval: the request carries accounts.voucher.payment; accounts.voucher.approval-required rejects a voucher without rule' {
    $d = New-VoVoucher 'Payment' $vo.Bank @((New-VoLine $vo.Rent 20 0))
    $id = $d.Json.data.journal.id
    try {
        Assert-Equal 200 (Set-VoSetting 'accounts.voucher.approval-required' $true).Code 'voucher approval required'
        Assert-Equal 200 (Invoke-VoAs $vo.Clerk POST "$voVouchers/$id/submit" @{ rowVersion = $d.Json.data.journal.rowVersion }).Code 'submit'
        Wait-Until { (Invoke-VoAs $vo.Clerk GET "$voVouchers/$id").Json.data.journal.status -eq 'Rejected' } 30 'rejected without a rule'
    }
    finally { Set-VoSetting 'accounts.voucher.approval-required' $null | Out-Null }
    Assert-Equal 'accounts.voucher.payment|AutoApproved' (Get-SqlScalar "select transaction_type||'|'||status from workflow.approval_instances where transaction_id = '$($vo.Payment)' order by created_at desc limit 1;" 'nexora_workflow') 'Workflow transaction type of the auto-approved payment'
}

Invoke-TestCase 'VO-07' 'Print data: number, lines, masked account number, names; printing audited' {
    $p = Invoke-VoAs $vo.Clerk GET "$voVouchers/$($vo.Receipt)/print-data"
    Assert-Equal 200 $p.Code "print data ($($p.Body))"
    $d = $p.Json.data
    Assert-Equal 'RCV-FY2026-000001|Receipt|3|1000|RT clerk|CHQ-001' "$($d.number)|$($d.voucherType)|$(@($d.lines).Count)|$([double]$d.amount)|$($d.preparedBy)|$($d.instrumentNo)" 'print content'
    Assert-True ("$($d.accountNumberMasked)" -like '*7890' -and "$($d.accountNumberMasked)" -notlike '*123456*') 'masked account number'
    Wait-Until { (Get-SqlScalar "select count(*) from audit.audit_records where action = 'accounts.voucher.printed' and entity_id = '$($vo.Receipt)';" 'nexora_audit') -ge '1' } 30 'printing audited'
}

Invoke-TestCase 'VO-08' 'List and export: one type per list (type required), bank and party names; export audited' {
    $l = Invoke-VoAs $vo.Clerk GET "$($voVouchers)?voucherType=Receipt&pageSize=50"
    Assert-Equal 200 $l.Code "list ($($l.Body))"
    $items = @($l.Json.data.items | Where-Object { $_.status -eq 'Posted' })
    Assert-Equal 2 $items.Count 'two posted receipts'
    Assert-Equal "RT bank $voTag|RT voucher customer" "$(@($items | Where-Object number -eq 'RCV-FY2026-000001')[0].bankAccountName)|$(@($items | Where-Object number -eq 'RCV-FY2026-000001')[0].partyName)" 'names in the list'
    Assert-VoError (Invoke-VoAs $vo.Clerk GET $voVouchers) 400 'voucher.type_invalid' 'list without a type'
    Assert-Equal 200 (Invoke-VoAs $vo.Clerk GET "$voVouchers/export?voucherType=Payment").Code 'export'
    Wait-Until { [int](Get-SqlScalar "select count(*) from audit.audit_records where action = 'accounts.voucher.exported';" 'nexora_audit') -ge 1 } 30 'export audited'
}

Invoke-TestCase 'VO-09' 'Journal endpoint cannot edit a voucher; /vouchers refuses a general journal; copy keeps the header; reverse posts RV and reverses the advance' {
    $d = New-VoVoucher 'Payment' $vo.Bank @((New-VoLine $vo.Rent 30 0))
    $j = $d.Json.data.journal
    $body = @{ journal = @{ journalDate = '2026-01-20'; narration = 'x'; lines = @((New-VoLine $vo.Rent 30 0), (New-VoLine $vo.BankLedger 0 30)) }; rowVersion = $j.rowVersion }
    Assert-VoError (Invoke-VoAs $vo.Clerk PUT "$GatewayUrl/api/v1/accounts/journals/$($j.id)" $body) 409 'journal.not_editable' 'edit a voucher through /journals'
    $g = Invoke-VoAs $vo.Clerk POST "$GatewayUrl/api/v1/accounts/journals" @{ journalDate = '2026-01-20'; narration = 'RT general'; lines = @((New-VoLine $vo.Rent 5 0), (New-VoLine $vo.Sales 0 5)) }
    Assert-Equal 404 (Invoke-VoAs $vo.Clerk GET "$voVouchers/$($g.Json.data.id)").Code 'a general journal is not a voucher'
    $copy = Invoke-VoAs $vo.Clerk POST "$voVouchers/$($vo.Receipt)/copy"
    Assert-Equal 201 $copy.Code "copy ($($copy.Body))"
    Assert-Equal "Receipt|$($vo.Bank)|Draft|1000" "$($copy.Json.data.voucherType)|$($copy.Json.data.bankAccountId)|$($copy.Json.data.journal.status)|$([double]$copy.Json.data.amount)" 'copy keeps type, bank account and lines'
    $orig = (Invoke-VoAs $vo.Clerk GET "$voVouchers/$($vo.Receipt)").Json.data.journal
    $rev = Invoke-VoAs $vo.Clerk POST "$voVouchers/$($vo.Receipt)/reverse" @{ rowVersion = $orig.rowVersion }
    Assert-Equal 200 $rev.Code "reverse ($($rev.Body))"
    Assert-True ("$($rev.Json.data.reversalNumber)" -like 'RV-*') "reversal number ($($rev.Json.data.reversalNumber))"
    $item = @((Invoke-VoAs $vo.Clerk GET "$GatewayUrl/api/v1/accounts/open-items?partyId=$($vo.Customer)").Json.data.items)[0]
    Assert-Equal 'Reversed|0' "$($item.status)|$([double]$item.openAmount)" 'advance reversed with the receipt'
}

Invoke-TestCase 'VO-10' 'Permissions and bank book: vouchers need accounts.voucher.view; bank transactions show the running balance' {
    Assert-Equal 403 (Invoke-VoAs $vo.Viewer GET "$($voVouchers)?voucherType=Receipt").Code 'list without accounts.voucher.view'
    $t = (Invoke-VoAs $vo.Viewer GET "$voBanks/$($vo.Bank)/transactions?from=2026-01-01&to=2026-12-31").Json.data
    Assert-True (@($t.lines).Count -ge 3) "bank rows ($(@($t.lines).Count))"
    Assert-Equal "$([double]$t.closingBalance)" "$([double]@($t.lines)[-1].balance)" 'closing balance = last running balance'
    $list = @((Invoke-VoAs $vo.Viewer GET $voBanks).Json.data | Where-Object id -eq $vo.Bank)[0]
    Assert-Equal "$([double]$t.closingBalance)" "$([double]$list.bookBalance)" 'book balance in the list'
}
