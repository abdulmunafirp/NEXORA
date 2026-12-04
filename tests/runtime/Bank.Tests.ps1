<#
.SYNOPSIS
    Bank reconciliation runtime tests (Phase 2B, Sprint 11 C4). Dot-sourced by Invoke-RuntimeTests.ps1.

.DESCRIPTION
    BK-00..BK-07 (CashAndBank.md s1.3-s1.4): schema, guards and grants; start (one draft per account, statement date after
    the last completed one, company-level scope, permission); ticks (only uncleared rows of the account up to the
    statement date, cleared date between posting date and statement date, row version); complete only at difference 0
    with book balance - uncleared = statement balance frozen (exit X7); completed reconciliations read-only (API and
    trigger); cleared status on the bank transactions; next statement; re-open only the latest with a reason; cancel;
    a GL row is cleared once; audit of start / complete / re-open / cancel.

    Each run creates its own company (USD) with branch B1, applies the standard chart (1112 Bank = Bank), creates FY2026
    and posts a receipt (1000, Jan 10), a payment (300, Jan 15) and a receipt (200, Jan 25) through bank account 1112.
    Test users sign in with a PasswordHasher V3 hash written by SQL; passwords stay in variables and are never printed.

    Author: admin@nexroa.com
    Copyright: (c) 2026 NEXORA
#>

$bkTag = [guid]::NewGuid().ToString('N').Substring(0, 6)
$bk = @{}
$bkDb = 'nexora_acct_engine'
$bkRecs = "$GatewayUrl/api/v1/accounts/bank-reconciliations"
$bkBanks = "$GatewayUrl/api/v1/accounts/bank-accounts"
$bkPermissions = @('accounts.voucher.view', 'accounts.voucher.create', 'accounts.voucher.submit', 'accounts.voucher.post',
    'accounts.bank.view', 'accounts.bank.configure', 'accounts.bank.reconcile', 'accounts.journal.view')

function Get-BkScalar([string] $Sql) { Get-SqlScalar $Sql $bkDb }

function New-BkUser([string] $Name, [string[]] $Permissions) {
    $username = "rt.$bkTag.$Name"
    $r = Invoke-Api POST "$UserAdminUrl/api/v1/users" (@{ username = $username; email = "$username@rt.nexora.local"; firstName = 'RT'; lastName = $Name; organizationIds = @($bk.Company); defaultOrganizationId = $bk.Company } | ConvertTo-Json -Compress)
    Assert-Equal 201 $r.Code "create $username ($($r.Body))"
    $id = $r.Json.data.id
    Wait-Until { (Get-SqlScalar "select identity_status from useradmin.users where id = '$id';" 'nexora_useradmin') -eq 'Provisioned' } 60 "provisioning of $username"
    $role = (Invoke-Api POST "$UserAdminUrl/api/v1/roles" (@{ code = "RT_BK_$($bkTag)_$Name".ToUpper(); name = "RT bank $bkTag $Name" } | ConvertTo-Json -Compress)).Json.data
    Assert-Equal 200 (Invoke-Api PUT "$UserAdminUrl/api/v1/roles/$($role.id)/permissions" (@{ permissionKeys = @($Permissions); rowVersion = $role.rowVersion } | ConvertTo-Json -Compress)).Code "permissions of $Name"
    Assert-Equal 200 (Invoke-Api PUT "$UserAdminUrl/api/v1/users/$id/roles" (@{ organizationId = $bk.Company; roleIds = @($role.id) } | ConvertTo-Json -Compress)).Code "role of $Name"
    $password = New-PolicyPassword
    Invoke-Sql "update identity.user_credentials set password_hash = '$(New-PasswordHashV3 $password)', must_change_password = false where user_id = '$id';" -Database 'nexora_identity' | Out-Null
    $login = Invoke-Login $username $password
    Assert-Equal 200 $login.Code "login of $username"
    [pscustomobject]@{ Id = $id; Username = $username; Token = $login.Json.data.accessToken }
}

function Invoke-BkAs($User, [string] $Method, [string] $Url, $Body = $null) {
    $json = if ($null -eq $Body) { $null } else { $Body | ConvertTo-Json -Compress -Depth 8 }
    Invoke-Api $Method $Url $json @{ Authorization = "Bearer $($User.Token)" } -NoAuth
}

function Assert-BkError($Response, [int] $Status, [string] $Code, [string] $What) {
    Assert-Equal $Status $Response.Code "$What status ($($Response.Body))"
    Assert-True (@($Response.Json.errors | ForEach-Object { $_.code }) -contains $Code) "$What error code $Code ($($Response.Body))"
}

function Get-BkAccount([string] $Code) { Get-SqlScalar "select id from acctcfg.ledger_accounts where organization_id = '$($bk.Company)' and code = '$Code';" 'nexora_acct_config' }

# Receipt (credit lines) or payment (debit lines) through the bank account: draft -> submit -> auto-approval -> post.
function Invoke-BkVoucher([string] $Type, [string] $Date, [string] $Account, [decimal] $Amount) {
    $line = if ($Type -eq 'Receipt') { @{ ledgerAccountId = $Account; debit = 0; credit = $Amount; description = 'RT bank line' } } else { @{ ledgerAccountId = $Account; debit = $Amount; credit = 0; description = 'RT bank line' } }
    $d = Invoke-BkAs $bk.Clerk POST "$GatewayUrl/api/v1/accounts/vouchers" @{ voucherType = $Type; journalDate = $Date; bankAccountId = $bk.Bank; payee = 'RT payee'; narration = "RT $Type $bkTag"; lines = @($line) }
    Assert-Equal 201 $d.Code "voucher draft ($($d.Body))"
    $id = $d.Json.data.journal.id
    Assert-Equal 200 (Invoke-BkAs $bk.Clerk POST "$GatewayUrl/api/v1/accounts/vouchers/$id/submit" @{ rowVersion = $d.Json.data.journal.rowVersion }).Code 'submit'
    Wait-Until { (Invoke-BkAs $bk.Clerk GET "$GatewayUrl/api/v1/accounts/vouchers/$id").Json.data.journal.status -eq 'Approved' } 30 'automatic approval'
    Assert-Equal 200 (Invoke-BkAs $bk.Clerk POST "$GatewayUrl/api/v1/accounts/vouchers/$id/post").Code 'post'
    Get-BkScalar "select id from engine.gl_entries where journal_id = '$id' and ledger_account_id = '$($bk.BankLedger)';"
}

function Get-BkRec([string] $Id) { (Invoke-BkAs $bk.Clerk GET "$bkRecs/$Id").Json.data }

function Save-BkItems($Rec, [object[]] $Cleared, [object[]] $Lines = @(), $Balance = $null) {
    $balance = if ($null -eq $Balance) { $Rec.reconciliation.statementBalance } else { $Balance }
    Invoke-BkAs $bk.Clerk PUT "$bkRecs/$($Rec.reconciliation.id)/items" @{ cleared = @($Cleared); statementLines = @($Lines); statementBalance = $balance; rowVersion = $Rec.reconciliation.rowVersion }
}

function Get-BkAudit([string] $Action, [string] $EntityId) {
    Get-SqlScalar "select count(*) from audit.audit_records where action = '$Action' and entity_id = '$EntityId';" 'nexora_audit'
}

# ---- Set-up --------------------------------------------------------------------------------------------------------
$bkTypes = @{}
foreach ($t in (Invoke-Api GET "$UserAdminUrl/api/v1/organization-unit-types").Json.data) { $bkTypes[$t.code] = $t.id }
$bkEnterprise = Get-SqlScalar "select id from useradmin.organization_units where parent_id is null;" 'nexora_useradmin'
$bkCreated = Invoke-Api POST "$UserAdminUrl/api/v1/organizations" (@{ typeId = $bkTypes['COMPANY']; parentId = $bkEnterprise; code = "RT-BK-$bkTag"; name = "RT bank $bkTag"; baseCurrencyCode = 'USD' } | ConvertTo-Json -Compress)
$bk.Company = $bkCreated.Json.data.id
$bk.B1 = (Invoke-Api POST "$UserAdminUrl/api/v1/organizations" (@{ typeId = $bkTypes['BRANCH']; parentId = $bk.Company; code = "RT-BK-$bkTag-B1"; name = "RT bank branch B1" } | ConvertTo-Json -Compress)).Json.data.id

Write-Host "`n[BK] Bank reconciliation" -ForegroundColor Cyan

Invoke-TestCase 'BK-00' 'Set-up: company with branch, chart, FY2026, bank account; receipts 1000 (Jan 10) and 200 (Jan 25), payment 300 (Jan 15); a viewer and a branch-scoped reconciler' {
    Assert-True ([bool]$bk.Company -and [bool]$bk.B1) "company and branch created ($($bkCreated.Body))"
    $setup = New-BkUser 'setup' @('accounts.coa.apply-template', 'accounts.coa.view', 'accounts.year.view', 'accounts.year.create')
    Assert-Equal 200 (Invoke-BkAs $setup POST "$GatewayUrl/api/v1/accounts/chart/apply-template" @{ templateCode = 'STANDARD-IFRS' }).Code 'chart applied'
    Assert-Equal 201 (Invoke-BkAs $setup POST "$GatewayUrl/api/v1/accounts/years" @{ code = 'FY2026'; startDate = '2026-01-01' }).Code 'FY2026 created'
    $bk.BankLedger = Get-BkAccount '1112'
    $bk.Sales = Get-BkAccount '4100'
    $bk.Rent = Get-BkAccount '6200'
    $bk.Clerk = New-BkUser 'clerk' $bkPermissions
    $bk.Viewer = New-BkUser 'viewer' @('accounts.bank.view')
    $bk.Branch = New-BkUser 'branch' @('accounts.bank.view', 'accounts.bank.reconcile')
    $scope = Invoke-Api PUT "$UserAdminUrl/api/v1/users/$($bk.Branch.Id)/data-scopes?organizationId=$($bk.Company)" (@{ scopes = @(@{ scopeType = 'Unit'; unitId = $bk.B1; includeDescendants = $true }) } | ConvertTo-Json -Compress -Depth 5)
    Assert-Equal 200 $scope.Code "data scope B1 ($($scope.Body))"
    $b = Invoke-BkAs $bk.Clerk POST $bkBanks @{ kind = 'Bank'; ledgerAccountId = $bk.BankLedger; name = "RT bank $bkTag" }
    Assert-Equal 201 $b.Code "bank account ($($b.Body))"
    $bk.Bank = $b.Json.data.id
    $bk.Row1000 = Invoke-BkVoucher 'Receipt' '2026-01-10' $bk.Sales 1000
    $bk.Row300 = Invoke-BkVoucher 'Payment' '2026-01-15' $bk.Rent 300
    $bk.Row200 = Invoke-BkVoucher 'Receipt' '2026-01-25' $bk.Sales 200
    $bk.SalesRow = Get-BkScalar "select id from engine.gl_entries where organization_id = '$($bk.Company)' and ledger_account_id = '$($bk.Sales)' limit 1;"
    Assert-True ([bool]$bk.Row1000 -and [bool]$bk.Row300 -and [bool]$bk.Row200) 'three bank GL rows posted'
}

Invoke-TestCase 'BK-01' 'Schema: reconciliation tables, one-draft and cleared-once indexes, guard and no-truncate triggers, runtime grants' {
    Assert-Equal '2' (Get-BkScalar "select count(*) from information_schema.tables where table_schema = 'engine' and table_name in ('bank_reconciliations','bank_reconciliation_items');") 'tables'
    Assert-Equal '2' (Get-BkScalar "select count(*) from pg_indexes where schemaname = 'engine' and indexname in ('ux_bank_reconciliations_one_draft','ux_bank_reconciliation_items_gl_entry');") 'unique indexes'
    Assert-Equal '4' (Get-BkScalar "select count(*) from pg_trigger where not tgisinternal and tgrelid::regclass::text in ('engine.bank_reconciliations','engine.bank_reconciliation_items');") 'guard and no-truncate triggers'
    Assert-Equal 'true|true' (Get-BkScalar "select has_table_privilege('nexora_engine_app','engine.bank_reconciliations','DELETE')||'|'||has_table_privilege('nexora_engine_app','engine.bank_reconciliation_items','INSERT');") 'runtime grants'
}

Invoke-TestCase 'BK-02' 'Start: draft with book balance and candidate rows; one draft per account (409); permission and company-level scope required (403); audited' {
    Assert-Equal 403 (Invoke-BkAs $bk.Viewer POST $bkRecs @{ bankAccountId = $bk.Bank; statementDate = '2026-01-31'; statementBalance = 700 }).Code 'viewer without accounts.bank.reconcile'
    Assert-BkError (Invoke-BkAs $bk.Branch POST $bkRecs @{ bankAccountId = $bk.Bank; statementDate = '2026-01-31'; statementBalance = 700 }) 403 'data_scope.denied' 'branch-scoped reconciler'
    $s = Invoke-BkAs $bk.Clerk POST $bkRecs @{ bankAccountId = $bk.Bank; statementDate = '2026-01-31'; statementBalance = 700 }
    Assert-Equal 201 $s.Code "start ($($s.Body))"
    $bk.Rec1 = $s.Json.data.reconciliation.id
    $d = $s.Json.data
    Assert-Equal 'Draft|900|3|900|700' "$($d.reconciliation.status)|$([double]$d.bookBalance)|$(@($d.rows).Count)|$([double]$d.unclearedTotal)|$([double]$d.difference)" 'book 900, three uncleared rows, difference 700'
    Assert-BkError (Invoke-BkAs $bk.Clerk POST $bkRecs @{ bankAccountId = $bk.Bank; statementDate = '2026-02-28'; statementBalance = 0 }) 409 'reconciliation.draft_exists' 'second draft'
    Assert-Equal 403 (Invoke-BkAs $bk.Branch GET "$bkRecs/$($bk.Rec1)").Code 'branch-scoped user cannot open it'
    Wait-Until { (Get-BkAudit 'accounts.bank-reconciliation.started' $bk.Rec1) -eq '1' } 30 'start audited'
}

Invoke-TestCase 'BK-03' 'Ticks: only uncleared rows of the account up to the statement date; cleared date posting..statement; stale row version 409; complete refused at a difference (409)' {
    $rec = Get-BkRec $bk.Rec1
    Assert-BkError (Save-BkItems $rec @(@{ glEntryId = $bk.SalesRow; clearedDate = '2026-01-20' })) 400 'reconciliation.row_invalid' 'row of another ledger account'
    Assert-BkError (Save-BkItems $rec @(@{ glEntryId = $bk.Row1000; clearedDate = '2026-02-02' })) 400 'reconciliation.row_invalid' 'cleared after the statement date'
    Assert-BkError (Save-BkItems $rec @(@{ glEntryId = $bk.Row1000; clearedDate = '2026-01-05' })) 400 'reconciliation.row_invalid' 'cleared before posting'
    $saved = Save-BkItems $rec @(@{ glEntryId = $bk.Row1000; clearedDate = '2026-01-12' })
    Assert-Equal 200 $saved.Code "partial ticks ($($saved.Body))"
    Assert-Equal '-300' "$([double]$saved.Json.data.difference)" 'difference after ticking the receipt only'
    Assert-Equal 409 (Save-BkItems $rec @()).Code 'stale row version'
    Assert-BkError (Invoke-BkAs $bk.Clerk POST "$bkRecs/$($bk.Rec1)/complete" @{ rowVersion = $saved.Json.data.reconciliation.rowVersion }) 409 'reconciliation.difference' 'complete with a difference'
}

Invoke-TestCase 'BK-04' 'Complete (X7): book balance - uncleared = statement balance, figures frozen, statement-only line kept; completed is read-only (API and trigger); audited' {
    $rec = Get-BkRec $bk.Rec1
    $line = @{ date = '2026-01-31'; description = 'RT bank charges'; amount = -15 }
    $saved = Save-BkItems $rec @(@{ glEntryId = $bk.Row1000; clearedDate = '2026-01-12' }, @{ glEntryId = $bk.Row300; clearedDate = '2026-01-18' }) @($line)
    Assert-Equal 200 $saved.Code "ticks ($($saved.Body))"
    Assert-Equal '0|1' "$([double]$saved.Json.data.difference)|$(@($saved.Json.data.statementLines).Count)" 'difference 0 (the statement-only line does not count)'
    $c = Invoke-BkAs $bk.Clerk POST "$bkRecs/$($bk.Rec1)/complete" @{ rowVersion = $saved.Json.data.reconciliation.rowVersion }
    Assert-Equal 200 $c.Code "complete ($($c.Body))"
    Assert-Equal 'Completed|900|200|700' (Get-BkScalar "select status||'|'||book_balance::numeric(19,0)||'|'||uncleared_total::numeric(19,0)||'|'||statement_balance::numeric(19,0) from engine.bank_reconciliations where id = '$($bk.Rec1)';") 'frozen: 900 - 200 = 700'
    Assert-BkError (Save-BkItems $c.Json.data @()) 409 'reconciliation.completed' 'edit a completed reconciliation'
    $del = Invoke-Sql "delete from engine.bank_reconciliations where id = '$($bk.Rec1)';" -Database $bkDb -AllowFailure
    Assert-True ($del.Code -ne 0 -and $del.Output -like '*read-only*') "trigger refuses deleting a completed reconciliation ($($del.Output))"
    $item = Invoke-Sql "delete from engine.bank_reconciliation_items where reconciliation_id = '$($bk.Rec1)';" -Database $bkDb -AllowFailure
    Assert-True ($item.Code -ne 0 -and $item.Output -like '*cannot change*') "trigger refuses changing its items ($($item.Output))"
    Wait-Until { (Get-BkAudit 'accounts.bank-reconciliation.completed' $bk.Rec1) -eq '1' } 30 'completion audited'
}

Invoke-TestCase 'BK-05' 'Transactions show cleared dates and filter cleared / uncleared; the next statement date must be later; earlier cleared rows are not offered again; a GL row is cleared once' {
    $t = (Invoke-BkAs $bk.Clerk GET "$bkBanks/$($bk.Bank)/transactions?from=2026-01-01&to=2026-01-31").Json.data
    Assert-Equal '2026-01-12|2026-01-18|' ((@($t.lines) | ForEach-Object { "$($_.clearedDate)" }) -join '|') 'cleared dates in date order'
    Assert-Equal '1' "$(@((Invoke-BkAs $bk.Clerk GET "$bkBanks/$($bk.Bank)/transactions?from=2026-01-01&to=2026-01-31&cleared=false").Json.data.lines).Count)" 'one uncleared row'
    Assert-BkError (Invoke-BkAs $bk.Clerk POST $bkRecs @{ bankAccountId = $bk.Bank; statementDate = '2026-01-31'; statementBalance = 900 }) 409 'reconciliation.date_not_after_last' 'same statement date again'
    $s = Invoke-BkAs $bk.Clerk POST $bkRecs @{ bankAccountId = $bk.Bank; statementDate = '2026-02-28'; statementBalance = 900 }
    Assert-Equal 201 $s.Code "second reconciliation ($($s.Body))"
    $bk.Rec2 = $s.Json.data.reconciliation.id
    Assert-Equal "1|$($bk.Row200)" "$(@($s.Json.data.rows).Count)|$($s.Json.data.rows[0].glEntryId)" 'only the uncleared receipt is offered'
    Assert-BkError (Save-BkItems $s.Json.data @(@{ glEntryId = $bk.Row1000; clearedDate = '2026-02-01' })) 400 'reconciliation.row_invalid' 'a row cleared earlier'
    $dup = Invoke-Sql "insert into engine.bank_reconciliation_items (id, reconciliation_id, item_kind, gl_entry_id, cleared_date) values (gen_random_uuid(), '$($bk.Rec2)', 'Cleared', '$($bk.Row1000)', '2026-02-01');" -Database $bkDb -AllowFailure
    Assert-True ($dup.Code -ne 0 -and $dup.Output -like '*ux_bank_reconciliation_items_gl_entry*') "unique index refuses clearing a row twice ($($dup.Output))"
    $saved = Save-BkItems $s.Json.data @(@{ glEntryId = $bk.Row200; clearedDate = '2026-02-03' })
    Assert-Equal '0' "$([double]$saved.Json.data.difference)" "difference 0 ($($saved.Body))"
    Assert-Equal 200 (Invoke-BkAs $bk.Clerk POST "$bkRecs/$($bk.Rec2)/complete" @{ rowVersion = $saved.Json.data.reconciliation.rowVersion }).Code 'second reconciliation completed'
}

Invoke-TestCase 'BK-06' 'Re-open: only the latest (409), reason required (400), back to Draft and audited; cancel deletes the draft and its ticks (audited); list latest first' {
    $first = Get-BkRec $bk.Rec1
    Assert-True (-not $first.canReopen) 'the earlier reconciliation cannot be re-opened'
    Assert-BkError (Invoke-BkAs $bk.Clerk POST "$bkRecs/$($bk.Rec1)/reopen" @{ reason = 'RT fix a tick'; rowVersion = $first.reconciliation.rowVersion }) 409 'reconciliation.not_latest' 're-open an earlier one'
    $second = Get-BkRec $bk.Rec2
    Assert-True $second.canReopen 'the latest can be re-opened'
    Assert-Equal 400 (Invoke-BkAs $bk.Clerk POST "$bkRecs/$($bk.Rec2)/reopen" @{ reason = 'x'; rowVersion = $second.reconciliation.rowVersion }).Code 'reason too short'
    $r = Invoke-BkAs $bk.Clerk POST "$bkRecs/$($bk.Rec2)/reopen" @{ reason = 'RT wrong cleared date'; rowVersion = $second.reconciliation.rowVersion }
    Assert-Equal 200 $r.Code "re-open ($($r.Body))"
    Assert-Equal 'Draft|' "$($r.Json.data.reconciliation.status)|$($r.Json.data.reconciliation.bookBalance)" 'back to Draft, frozen figures cleared'
    Wait-Until { (Get-BkAudit 'accounts.bank-reconciliation.reopened' $bk.Rec2) -eq '1' } 30 're-open audited'
    $list = @((Invoke-BkAs $bk.Clerk GET "$($bkRecs)?bankAccountId=$($bk.Bank)").Json.data)
    Assert-Equal "$($bk.Rec2)|$($bk.Rec1)" (($list | ForEach-Object { $_.id }) -join '|') 'list latest first'
    Assert-Equal 200 (Invoke-BkAs $bk.Clerk POST "$bkRecs/$($bk.Rec2)/cancel" @{ rowVersion = $r.Json.data.reconciliation.rowVersion }).Code 'cancel the re-opened draft'
    Assert-Equal '0|0' (Get-BkScalar "select (select count(*) from engine.bank_reconciliations where id = '$($bk.Rec2)')||'|'||(select count(*) from engine.bank_reconciliation_items where reconciliation_id = '$($bk.Rec2)');") 'draft and ticks deleted'
    Wait-Until { (Get-BkAudit 'accounts.bank-reconciliation.cancelled' $bk.Rec2) -eq '1' } 30 'cancel audited'
    Assert-Equal '1' "$(@((Invoke-BkAs $bk.Clerk GET "$bkBanks/$($bk.Bank)/transactions?from=2026-01-01&to=2026-01-31&cleared=false").Json.data.lines).Count)" 'the receipt is uncleared again'
}

Invoke-TestCase 'BK-07' 'Permissions: the reconciliation screen lists accounts under accounts.bank.reconcile; a viewer cannot list or open reconciliations; the menu item needs accounts.bank.reconcile' {
    Assert-Equal 200 (Invoke-BkAs $bk.Clerk GET "$bkRecs/form/bank-accounts").Code 'reconciler lists bank accounts'
    Assert-Equal 403 (Invoke-BkAs $bk.Viewer GET "$bkRecs/form/bank-accounts").Code 'viewer: no form list'
    Assert-Equal 403 (Invoke-BkAs $bk.Viewer GET "$($bkRecs)?bankAccountId=$($bk.Bank)").Code 'viewer: no list'
    Assert-Equal 'accounts.bank.reconcile|/accounts/bank-reconciliation' (Get-SqlScalar "select permission_key||'|'||route from useradmin.menu_items where code = 'accounts.bank-reconciliation';" 'nexora_useradmin') 'menu item seeded'
}
