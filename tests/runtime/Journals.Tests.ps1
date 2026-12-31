<#
.SYNOPSIS
    Accounting Engine runtime tests: journals (Phase 2A, Sprint 7 C5). Dot-sourced by Invoke-RuntimeTests.ps1.

.DESCRIPTION
    JR-01..JR-12 (JournalManagement.md §2, Phase2A_Sprint7_Plan.md C5): start-up as the restricted runtime login with
    triggers and grants in place, catalogues, drafts (validation, unbalanced drafts allowed, row version, audit), submit
    (structure, balance, accounts through AccountLookup, Open period through PeriodService, control-account warning,
    approval through the Workflow service: no rule -> approved automatically, C7), cancel and copy, list / export, data scopes (branch and own records),
    immutability triggers, and the outage of Accounting Configuration (save works, submit 503).

    Each run creates its own company (base currency USD) with two branches, applies the standard chart and creates FY2026,
    so January 2026 is Open and the other months are Future.

    Author: admin@nexroa.com
    Copyright: (c) 2026 NEXORA
#>

$jrDb = 'nexora_acct_engine'
$jrTag = [guid]::NewGuid().ToString('N').Substring(0, 6)
$jr = @{}
$journalsApi = "$GatewayUrl/api/v1/accounts/journals"
$jrClerkPermissions = @('accounts.journal.view', 'accounts.journal.create', 'accounts.journal.edit', 'accounts.journal.submit', 'accounts.journal.cancel', 'accounts.journal.export')

function Get-JrScalar([string] $Sql) { Get-SqlScalar $Sql $jrDb }

function Get-JrAccount([string] $Code) {
    Get-SqlScalar "select id from acctcfg.ledger_accounts where organization_id = '$($jr.Company)' and code = '$Code';" 'nexora_acct_config'
}

function New-JrUser([string] $Name, [string[]] $Permissions) {
    $username = "rt.$jrTag.$Name"
    $r = Invoke-Api POST "$UserAdminUrl/api/v1/users" (@{ username = $username; email = "$username@rt.nexora.local"; firstName = 'RT'; lastName = $Name; organizationIds = @($jr.Company); defaultOrganizationId = $jr.Company } | ConvertTo-Json -Compress)
    Assert-Equal 201 $r.Code "create $username ($($r.Body))"
    $id = $r.Json.data.id
    Wait-Until { (Get-SqlScalar "select identity_status from useradmin.users where id = '$id';" 'nexora_useradmin') -eq 'Provisioned' } 30 "provisioning of $username"
    $role = (Invoke-Api POST "$UserAdminUrl/api/v1/roles" (@{ code = "RT_JR_$($jrTag)_$Name".ToUpper(); name = "RT journals $jrTag $Name" } | ConvertTo-Json -Compress)).Json.data
    Assert-Equal 200 (Invoke-Api PUT "$UserAdminUrl/api/v1/roles/$($role.id)/permissions" (@{ permissionKeys = @($Permissions); rowVersion = $role.rowVersion } | ConvertTo-Json -Compress)).Code "permissions of $Name"
    Assert-Equal 200 (Invoke-Api PUT "$UserAdminUrl/api/v1/users/$id/roles" (@{ organizationId = $jr.Company; roleIds = @($role.id) } | ConvertTo-Json -Compress)).Code "role of $Name"
    $password = New-PolicyPassword
    Invoke-Sql "update identity.user_credentials set password_hash = '$(New-PasswordHashV3 $password)', must_change_password = false where user_id = '$id';" -Database 'nexora_identity' | Out-Null
    $login = Invoke-Login $username $password
    Assert-Equal 200 $login.Code "login of $username"
    [pscustomobject]@{ Id = $id; Username = $username; Token = $login.Json.data.accessToken }
}

function Invoke-JrAs($User, [string] $Method, [string] $Url, $Body = $null, [hashtable] $Extra = @{}) {
    $headers = @{ Authorization = "Bearer $($User.Token)" }
    foreach ($k in $Extra.Keys) { $headers[$k] = $Extra[$k] }
    $json = if ($null -eq $Body) { $null } else { $Body | ConvertTo-Json -Compress -Depth 8 }
    Invoke-Api $Method $Url $json $headers -NoAuth
}

function Assert-JrError($Response, [int] $Status, [string] $Code, [string] $What) {
    Assert-Equal $Status $Response.Code "$What status ($($Response.Body))"
    Assert-True (@($Response.Json.errors | ForEach-Object { $_.code }) -contains $Code) "$What error code $Code ($($Response.Body))"
}

function JrLine([string] $Account, [decimal] $Debit, [decimal] $Credit, [string] $Unit = $null) {
    $line = [ordered]@{ ledgerAccountId = $Account; debit = $Debit; credit = $Credit; description = "RT line $jrTag" }
    if ($Unit) { $line.organizationUnitId = $Unit }
    return $line
}

function JrJournal([string] $Date, [object[]] $Lines, [string] $Unit = $null, [string] $Narration = "RT journal $jrTag") {
    $body = [ordered]@{ journalDate = $Date; narration = $Narration; lines = @($Lines) }
    if ($Unit) { $body.organizationUnitId = $Unit }
    return $body
}

function New-JrDraft($User, [string] $Date, [object[]] $Lines, [string] $Unit = $null) {
    $r = Invoke-JrAs $User POST $journalsApi (JrJournal $Date $Lines $Unit)
    Assert-Equal 201 $r.Code "create draft ($($r.Body))"
    return $r.Json.data
}

function Submit-JrJournal($User, $Journal) { Invoke-JrAs $User POST "$journalsApi/$($Journal.id)/submit" @{ rowVersion = $Journal.rowVersion } }

# The Workflow answers asynchronously (C7): waits until the journal reaches the status and returns it.
function Wait-JrStatus($User, [string] $JournalId, [string] $Status, [int] $Seconds = 30) {
    Wait-Until { (Invoke-JrAs $User GET "$journalsApi/$JournalId").Json.data.status -eq $Status } $Seconds "journal $JournalId $Status"
    return (Invoke-JrAs $User GET "$journalsApi/$JournalId").Json.data
}

# ---- Set-up: company, branches, chart, year ----------------------------------------------------------------------
$jrTypes = @{}
foreach ($t in (Invoke-Api GET "$UserAdminUrl/api/v1/organization-unit-types").Json.data) { $jrTypes[$t.code] = $t.id }
$jrEnterprise = Get-SqlScalar "select id from useradmin.organization_units where parent_id is null;" 'nexora_useradmin'
$created = Invoke-Api POST "$UserAdminUrl/api/v1/organizations" (@{ typeId = $jrTypes['COMPANY']; parentId = $jrEnterprise; code = "RT-JR-$jrTag"; name = "RT journals $jrTag"; baseCurrencyCode = 'USD' } | ConvertTo-Json -Compress)
$jr.Company = $created.Json.data.id
foreach ($b in 'B1', 'B2') {
    $jr[$b] = (Invoke-Api POST "$UserAdminUrl/api/v1/organizations" (@{ typeId = $jrTypes['BRANCH']; parentId = $jr.Company; code = "RT-JR-$jrTag-$b"; name = "RT branch $b" } | ConvertTo-Json -Compress)).Json.data.id
}

Invoke-TestCase 'JR-00' 'Set-up: company with two branches, standard chart applied, FY2026 created (January Open)' {
    Assert-True ([bool]$jr.Company -and [bool]$jr.B1 -and [bool]$jr.B2) "company and branches created ($($created.Body))"
    $setup = New-JrUser 'setup' @('accounts.coa.view', 'accounts.coa.apply-template', 'accounts.year.view', 'accounts.year.create')
    Assert-Equal 200 (Invoke-JrAs $setup POST "$GatewayUrl/api/v1/accounts/chart/apply-template" @{ templateCode = 'STANDARD-IFRS' }).Code 'chart applied'
    Assert-Equal 201 (Invoke-JrAs $setup POST "$GatewayUrl/api/v1/accounts/years" @{ code = 'FY2026'; startDate = '2026-01-01' }).Code 'FY2026 created'
    $jr.Cash = Get-JrAccount '1111'; $jr.Sales = Get-JrAccount '4100'; $jr.Salaries = Get-JrAccount '6100'; $jr.Rent = Get-JrAccount '6200'; $jr.Utilities = Get-JrAccount '6300'
    Invoke-Sql "update acctcfg.ledger_accounts set active = false where id = '$($jr.Utilities)';" -Database 'nexora_acct_config' | Out-Null
    $jr.Clerk = New-JrUser 'clerk' $jrClerkPermissions
}

Invoke-TestCase 'JR-01' 'Engine starts as the restricted runtime login: tables, triggers, sequence; no UPDATE/DELETE on history, no DELETE on journals' {
    Assert-Equal 'account_balances,address_types,addresses,allocations,bank_accounts,bank_reconciliation_items,bank_reconciliations,gl_entries,journal_attachment_counts,journal_lines,journal_status_history,journals,number_sequences,open_items,organizations,parties,party_addresses,party_control_accounts,party_master_modes,posting_exceptions,posting_requests,processed_accounting_events,processed_integration_events,voucher_allocations,year_close_requests,year_opening_balances' ((Invoke-Sql "select table_name from information_schema.tables where table_schema = 'engine' order by table_name;" -Scalar -Database $jrDb) -join ',') 'engine tables'
    Assert-Equal '28' (Get-JrScalar "select count(*) from pg_trigger where not tgisinternal and tgrelid::regclass::text like 'engine.%';") 'guard and append-only triggers (C5 + C8; Phase 2B: open-item guard, no-truncate on parties, open items, bank accounts; C4: reconciliation guards and no-truncate; C5: allocation guard, no-truncate on allocations and proposals; C9: year opening balance guard and no-truncate, year close requests append-only and no-truncate; Phase 4 C1: party master mode guard and no-truncate)'
    $grants = Get-JrScalar "select has_table_privilege('nexora_engine_app','engine.journal_status_history','INSERT')||'|'||has_table_privilege('nexora_engine_app','engine.journal_status_history','UPDATE')||'|'||has_table_privilege('nexora_engine_app','engine.journals','DELETE')||'|'||has_table_privilege('nexora_engine_app','engine.journal_lines','DELETE');"
    Assert-Equal 'true|false|false|true' $grants 'runtime grants: history insert only, no journal delete, line delete for drafts'
    Wait-Until { (Get-JrScalar "select count(*) from pg_stat_activity where datname = 'nexora_acct_engine' and usename = 'nexora_engine_app';") -ne '0' } 30 'service connected as nexora_engine_app'
}

Invoke-TestCase 'JR-02' 'Catalogues: 38 permissions of nexora-engine in User Administration (Phase 3 adds accounts.ledger.feed); six settings in Configuration (Phase 2B adds parties, bank accounts, vouchers, allocations and three settings)' {
    Wait-Until { (Get-SqlScalar "select count(*) from useradmin.permissions where owner_service = 'nexora-engine' and active and key like 'accounts.%';" 'nexora_useradmin') -eq '42' } 60 'engine permissions registered (39 since Phase 3 C9: accounts.journal.attach; 40 since Phase 4 C1: accounts.party.migrate; 41 since Phase 4 C6a: accounts.payables.lookup; 42 since Phase 4 C8b: accounts.receivables.lookup)'
    Wait-Until { (Get-SqlScalar "select string_agg(key, ',' order by key) from config.setting_definitions where owner_service = 'nexora-engine' and active;" 'nexora_config') -eq 'accounts.allocation.auto-suggest,accounts.control-account.manual-lines,accounts.journal.approval-required,accounts.reversal.default-date,accounts.voucher.approval-required,numbering.reversal.format' } 60 'engine settings registered'
}

Invoke-TestCase 'JR-03' 'Drafts: line and narration validation; an unbalanced one-line draft is saved with a DR- number at company level; audited' {
    Assert-JrError (Invoke-JrAs $jr.Clerk POST $journalsApi (JrJournal '2026-01-10' @(JrLine $jr.Cash 10 10))) 400 'journal.line_one_side' 'debit and credit on one line'
    Assert-JrError (Invoke-JrAs $jr.Clerk POST $journalsApi (JrJournal '2026-01-10' @(JrLine $jr.Cash 1.23456 0))) 400 'amount_precision' 'five decimals'
    Assert-Equal 400 (Invoke-JrAs $jr.Clerk POST $journalsApi (JrJournal '2026-01-10' @(JrLine $jr.Cash 10 0) $null '')).Code 'empty narration'
    $d = New-JrDraft $jr.Clerk '2026-01-10' @(JrLine $jr.Cash 100 0)
    Assert-True ($d.draftNumber -match '^DR-\d{6,}$') "draft number ($($d.draftNumber))"
    Assert-Equal "Draft|$($jr.Company)|100|0|1" "$($d.status)|$($d.organizationUnitId)|$($d.totalDebit)|$($d.totalCredit)|$(@($d.lines).Count)" 'draft content'
    Assert-Equal 'Draft' ((@($d.history) | ForEach-Object toStatus) -join ',') 'history starts with Draft'
    Wait-Until { (Get-SqlScalar "select count(*) from audit.audit_records where action = 'accounts.journal.created' and entity_id = '$($d.id)';" 'nexora_audit') -eq '1' } 30 'creation audited'
    $jr.Draft = $d
}

Invoke-TestCase 'JR-04' 'Edit a draft: whole document replaced, stale row version 409, account codes shown, change audited' {
    $body = @{ journal = (JrJournal '2026-01-12' @((JrLine $jr.Salaries 250 0), (JrLine $jr.Cash 0 250))); rowVersion = [int64]$jr.Draft.rowVersion + 1 }
    Assert-JrError (Invoke-JrAs $jr.Clerk PUT "$journalsApi/$($jr.Draft.id)" $body) 409 'concurrency_conflict' 'stale row version'
    $body.rowVersion = $jr.Draft.rowVersion
    $u = Invoke-JrAs $jr.Clerk PUT "$journalsApi/$($jr.Draft.id)" $body
    Assert-Equal 200 $u.Code "edit ($($u.Body))"
    Assert-Equal '2026-01-12|250|250|6100,1111|True' "$($u.Json.data.journalDate)|$($u.Json.data.totalDebit)|$($u.Json.data.totalCredit)|$((@($u.Json.data.lines) | ForEach-Object accountCode) -join ',')|$($u.Json.data.accountNamesAvailable)" 'replaced lines with account codes'
    Wait-Until { (Get-SqlScalar "select count(*) from audit.audit_records where action = 'accounts.journal.updated' and entity_id = '$($jr.Draft.id)';" 'nexora_audit') -eq '1' } 30 'edit audited'
    $jr.Draft = $u.Json.data
}

Invoke-TestCase 'JR-05' 'Submit checks: too few lines, unbalanced, inactive or non-posting account, period not Open, no year -> 400; the journal stays Draft' {
    Assert-JrError (Submit-JrJournal $jr.Clerk (New-JrDraft $jr.Clerk '2026-01-10' @(JrLine $jr.Cash 10 0))) 400 'journal.too_few_lines' 'one line'
    Assert-JrError (Submit-JrJournal $jr.Clerk (New-JrDraft $jr.Clerk '2026-01-10' @((JrLine $jr.Cash 10 0), (JrLine $jr.Sales 0 9)))) 400 'journal.unbalanced' 'unbalanced'
    Invoke-Sql "update acctcfg.ledger_accounts set is_posting_allowed = false where id = '$($jr.Rent)';" -Database 'nexora_acct_config' | Out-Null
    $bad = Submit-JrJournal $jr.Clerk (New-JrDraft $jr.Clerk '2026-01-10' @((JrLine $jr.Utilities 10 0), (JrLine $jr.Rent 10 0), (JrLine $jr.Cash 0 20)))
    Assert-JrError $bad 400 'journal.account_invalid' 'inactive and non-posting accounts'
    Assert-True ($bad.Body -like '*Line 1*' -and $bad.Body -like '*Line 2*') "both lines named ($($bad.Body))"
    Assert-JrError (Submit-JrJournal $jr.Clerk (New-JrDraft $jr.Clerk '2026-02-10' @((JrLine $jr.Salaries 10 0), (JrLine $jr.Cash 0 10)))) 400 'period.not_open' 'February is Future'
    $none = New-JrDraft $jr.Clerk '2030-01-10' @((JrLine $jr.Salaries 10 0), (JrLine $jr.Cash 0 10))
    Assert-JrError (Submit-JrJournal $jr.Clerk $none) 400 'period.not_found' 'no year in 2030'
    Assert-Equal 'Draft' (Get-JrScalar "select status from engine.journals where id = '$($none.id)';") 'still Draft'
}

Invoke-TestCase 'JR-06' 'Submit: Submitted, then approved through the Workflow (no rule), control-account warning, history Draft>Submitted>Approved, JournalSubmittedV1, audit; no edits afterwards' {
    $capture = "rt-capture-jr-$jrTag"
    $exchange = 'Nexora.Contracts.IntegrationEvents.Accounting.JournalSubmittedV1'
    # The exchange exists only after the first publish: on a fresh broker one warm-up journal is submitted (and cancelled).
    try { Invoke-Mq GET "/exchanges/nexora/$(ConvertTo-UriPart $exchange)" | Out-Null }
    catch {
        $warm = New-JrDraft $jr.Clerk '2026-01-11' @((JrLine $jr.Salaries 1 0), (JrLine $jr.Cash 0 1))
        $warmed = Wait-JrStatus $jr.Clerk (Submit-JrJournal $jr.Clerk $warm).Json.data.journal.id 'Approved'
        Invoke-JrAs $jr.Clerk POST "$journalsApi/$($warmed.id)/cancel" @{ rowVersion = $warmed.rowVersion; reason = 'warm-up of the event exchange' } | Out-Null
        Wait-Until { try { Invoke-Mq GET "/exchanges/nexora/$(ConvertTo-UriPart $exchange)" | Out-Null; $true } catch { $false } } 30 'JournalSubmittedV1 exchange declared'
    }
    New-CaptureQueue $capture $exchange
    try {
        $r = Submit-JrJournal $jr.Clerk $jr.Draft
        Assert-Equal 200 $r.Code "submit ($($r.Body))"
        Assert-Equal 'Submitted' $r.Json.data.journal.status 'submit answers Submitted'
        $j = Wait-JrStatus $jr.Clerk $r.Json.data.journal.id 'Approved'
        Assert-Equal 'Approved|journal.control_account_used|2' "$($j.status)|$(@($r.Json.data.warnings)[0].code)|$((@($r.Json.data.warnings)[0].lineNumbers) -join ',')" 'approved with the warning for the cash line'
        Assert-Equal 'Draft,Submitted,Approved|system:workflow' "$((@($j.history) | ForEach-Object toStatus) -join ',')|$(@($j.history)[2].changedBy)" 'history'
        Assert-True ([bool]$j.periodId) 'period stored'
        Wait-Until { @(Get-CapturedMessages $capture | Where-Object { $_.Text -like "*$($j.id)*" }).Count -ge 1 } 20 'JournalSubmittedV1 captured'
        Wait-Until { (Get-SqlScalar "select string_agg(action, ',' order by sequence_number) from audit.audit_records where entity_id = '$($j.id)';" 'nexora_audit') -eq 'accounts.journal.created,accounts.journal.updated,accounts.journal.submitted,accounts.journal.approved' } 30 'audit trail'
        Assert-JrError (Invoke-JrAs $jr.Clerk PUT "$journalsApi/$($j.id)" @{ journal = (JrJournal '2026-01-12' @((JrLine $jr.Salaries 1 0), (JrLine $jr.Cash 0 1))); rowVersion = $j.rowVersion }) 409 'journal.not_editable' 'edit an approved journal'
        $jr.Approved = $j
    }
    finally { Remove-CaptureQueue $capture }
}

Invoke-TestCase 'JR-07' 'Cancel and copy: drafts cancel without reason, approved journals need one; final statuses refuse; a copy is a new draft dated today' {
    $draft = New-JrDraft $jr.Clerk '2026-01-15' @((JrLine $jr.Salaries 5 0), (JrLine $jr.Cash 0 5))
    Assert-Equal 'Cancelled' (Invoke-JrAs $jr.Clerk POST "$journalsApi/$($draft.id)/cancel" @{ rowVersion = $draft.rowVersion }).Json.data.status 'cancel a draft'
    Assert-JrError (Invoke-JrAs $jr.Clerk POST "$journalsApi/$($jr.Approved.id)/cancel" @{ rowVersion = $jr.Approved.rowVersion }) 400 'journal.reason_required' 'approved without reason'
    $c = Invoke-JrAs $jr.Clerk POST "$journalsApi/$($jr.Approved.id)/cancel" @{ rowVersion = $jr.Approved.rowVersion; reason = 'entered twice' }
    Assert-Equal 'Cancelled|entered twice' "$($c.Json.data.status)|$($c.Json.data.cancelReason)" 'approved journal cancelled with reason'
    Assert-JrError (Invoke-JrAs $jr.Clerk POST "$journalsApi/$($jr.Approved.id)/cancel" @{ rowVersion = $c.Json.data.rowVersion; reason = 'again' }) 409 'journal.not_cancellable' 'cancel twice'
    $copy = Invoke-JrAs $jr.Clerk POST "$journalsApi/$($jr.Approved.id)/copy"
    Assert-Equal 201 $copy.Code "copy ($($copy.Body))"
    Assert-Equal "Draft|$($jr.Approved.id)|$((Get-Date).ToUniversalTime().ToString('yyyy-MM-dd'))|2|250" "$($copy.Json.data.status)|$($copy.Json.data.copiedFromJournalId)|$($copy.Json.data.journalDate)|$(@($copy.Json.data.lines).Count)|$(([decimal]$copy.Json.data.totalDebit).ToString('0.####', [Globalization.CultureInfo]::InvariantCulture))" 'copy content (amount compared as a number; numeric(19,4) answers 250.0000)'
}

Invoke-TestCase 'JR-08' 'Journal list: pending filter, search by draft number, sort, invalid status 400; export audited' {
    $approved = New-JrDraft $jr.Clerk '2026-01-20' @((JrLine $jr.Salaries 70 0), (JrLine $jr.Cash 0 70))
    Assert-Equal 200 (Submit-JrJournal $jr.Clerk $approved).Code 'submit another journal'
    $pending = Invoke-JrAs $jr.Clerk GET "$journalsApi`?status=pending&pageSize=100"
    $expectedPending = (Invoke-Sql "select id from engine.journals where organization_id = '$($jr.Company)' and status in ('Submitted','UnderApproval','Approved') order by id;" -Scalar -Database $jrDb) -join ','
    Assert-Equal $expectedPending ((@($pending.Json.data.items) | ForEach-Object id | Sort-Object) -join ',') 'pending = submitted, under approval and approved journals'
    Assert-True ((@($pending.Json.data.items) | ForEach-Object id) -contains $approved.id) 'the new approved journal is pending'
    Assert-Equal "$($approved.id)" (@((Invoke-JrAs $jr.Clerk GET "$journalsApi`?search=$($approved.draftNumber)").Json.data.items)[0].id) 'search by draft number'
    $sorted = @((Invoke-JrAs $jr.Clerk GET "$journalsApi`?sortBy=journalDate&sortDirection=asc&pageSize=100").Json.data.items)
    Assert-Equal '2026-01-10' $sorted[0].journalDate 'oldest first'
    Assert-JrError (Invoke-JrAs $jr.Clerk GET "$journalsApi`?status=Bogus") 400 'journal.status_invalid' 'unknown status'
    $corr = "rt-jr-$jrTag-08"
    $e = Invoke-JrAs $jr.Clerk GET "$journalsApi/export?status=Cancelled" $null @{ 'X-Correlation-ID' = $corr }
    Assert-Equal (Get-JrScalar "select count(*) from engine.journals where organization_id = '$($jr.Company)' and status = 'Cancelled';") "$(@($e.Json.data.rows).Count)" "export rows = cancelled journals ($($e.Body))"
    Wait-Until { (Get-SqlScalar "select count(*) from audit.audit_records where action = 'accounts.journal.exported' and correlation_id = '$corr';" 'nexora_audit') -eq '1' } 30 'export audited'
}

Invoke-TestCase 'JR-09' 'Data scopes: a branch-scoped user writes only to its branch (header and lines), sees only its journals; company-level journals are hidden' {
    $branchUser = New-JrUser 'branch' $jrClerkPermissions
    $jr.BranchUser = $branchUser
    $scope = Invoke-Api PUT "$UserAdminUrl/api/v1/users/$($branchUser.Id)/data-scopes?organizationId=$($jr.Company)" (@{ scopes = @(@{ scopeType = 'Unit'; unitId = $jr.B1; includeDescendants = $true }) } | ConvertTo-Json -Compress -Depth 5)
    Assert-Equal 200 $scope.Code "data scope set ($($scope.Body))"
    Assert-JrError (Invoke-JrAs $branchUser POST $journalsApi (JrJournal '2026-01-21' @((JrLine $jr.Salaries 1 0), (JrLine $jr.Cash 0 1)) $jr.B2)) 403 'data_scope.denied' 'header in another branch'
    Assert-JrError (Invoke-JrAs $branchUser POST $journalsApi (JrJournal '2026-01-21' @((JrLine $jr.Salaries 1 0), (JrLine $jr.Cash 0 1 $jr.B2)) $jr.B1)) 403 'data_scope.denied' 'a line in another branch'
    $own = Invoke-JrAs $branchUser POST $journalsApi (JrJournal '2026-01-21' @((JrLine $jr.Salaries 1 0), (JrLine $jr.Cash 0 1)) $jr.B1)
    Assert-Equal 201 $own.Code "journal of the own branch ($($own.Body))"
    Assert-Equal "$($own.Json.data.id)" ((@((Invoke-JrAs $branchUser GET "$journalsApi`?pageSize=100").Json.data.items) | ForEach-Object id) -join ',') 'list shows only the branch journal'
    Assert-Equal 404 (Invoke-JrAs $branchUser GET "$journalsApi/$($jr.Draft.id)").Code 'company-level journal hidden'
}

Invoke-TestCase 'JR-12' 'Journal form lookups (accounts.journal.view only): postable accounts with control kind, branches of the data scope, period of a date' {
    $accounts = @((Invoke-JrAs $jr.Clerk GET "$journalsApi/form/accounts").Json.data)
    $codes = $accounts | ForEach-Object code
    Assert-True ($codes -contains '1111' -and $codes -contains '6100') 'postable accounts listed'
    Assert-True (-not ($codes -contains '6300') -and -not ($codes -contains '6200')) 'inactive (6300) and non-posting (6200) accounts left out'
    Assert-Equal 'Cash' (@($accounts | Where-Object code -eq '1111')[0].controlKind) 'control kind shown'
    $branches = @((Invoke-JrAs $jr.Clerk GET "$journalsApi/form/branches").Json.data)
    Assert-Equal "RT-JR-$jrTag|True;RT-JR-$jrTag-B1|False;RT-JR-$jrTag-B2|False" (($branches | ForEach-Object { "$($_.code)|$($_.isCompany)" }) -join ';') 'whole-company user: the company first, then its branches'
    Assert-Equal "RT-JR-$jrTag-B1" ((@((Invoke-JrAs $jr.BranchUser GET "$journalsApi/form/branches").Json.data) | ForEach-Object code) -join ',') 'branch user: only its branch'
    $jan = (Invoke-JrAs $jr.Clerk GET "$journalsApi/form/period?date=2026-01-10").Json.data
    $feb = (Invoke-JrAs $jr.Clerk GET "$journalsApi/form/period?date=2026-02-10").Json.data
    $none = (Invoke-JrAs $jr.Clerk GET "$journalsApi/form/period?date=2030-01-10").Json.data
    Assert-Equal 'True|Jan 2026|Open;True|Feb 2026|Future;False' "$($jan.found)|$($jan.name)|$($jan.status);$($feb.found)|$($feb.name)|$($feb.status);$($none.found)" 'period of a date'
}

Invoke-TestCase 'JR-10' 'Immutability: lines of a non-draft journal and journal deletion are refused by triggers (also for the owner); the runtime login cannot change history' {
    $approvedId = Get-JrScalar "select id from engine.journals where organization_id = '$($jr.Company)' and status = 'Approved' limit 1;"
    $lines = Invoke-Sql "update engine.journal_lines set debit = debit + 1 where journal_id = '$approvedId' and debit > 0;" -Database $jrDb -AllowFailure
    Assert-True ($lines.Code -ne 0 -and $lines.Output -like '*only while the journal is Draft*') "line change refused ($($lines.Output))"
    $delete = Invoke-Sql "delete from engine.journals where id = '$approvedId';" -Database $jrDb -AllowFailure
    Assert-True ($delete.Code -ne 0 -and $delete.Output -like '*cannot be deleted*') "journal delete refused ($($delete.Output))"
    $history = Invoke-Sql "update engine.journal_status_history set comment = 'x' where journal_id = '$approvedId';" -Database $jrDb -Role $NexoraEngineAppRole -AllowFailure
    Assert-True ($history.Code -ne 0 -and $history.Output -like '*permission denied*') "runtime login cannot update history ($($history.Output))"
    $final = Invoke-Sql "update engine.journals set narration = 'x' where id = '$($jr.Approved.id)';" -Database $jrDb -AllowFailure
    Assert-True ($final.Code -ne 0 -and $final.Output -like '*is final*') "cancelled journal is final ($($final.Output))"
}

if ($IncludeOutageTests) {
    Invoke-TestCase 'JR-11' 'Outage of Accounting Configuration: drafts still save and open (without account names); submit answers 503 and the journal stays Draft' {
        Stop-TestService $acctCfgService
        Wait-Until { -not (Test-NexoraPortInUse 7152) } 30 'Accounting Configuration stopped'
        try {
            $d = New-JrDraft $jr.Clerk '2026-01-25' @((JrLine $jr.Salaries 3 0), (JrLine $jr.Cash 0 3))
            Assert-Equal 'False' "$((Invoke-JrAs $jr.Clerk GET "$journalsApi/$($d.id)").Json.data.accountNamesAvailable)" 'opened without account names'
            Assert-JrError (Submit-JrJournal $jr.Clerk $d) 503 'dependency_unavailable' 'submit while Accounting Configuration is down'
            Assert-Equal 'Draft' (Get-JrScalar "select status from engine.journals where id = '$($d.id)';") 'still Draft'
        }
        finally {
            # Script scope: the runner's 'finally' stops whatever process this variable holds.
            $script:acctCfgService = Start-TestService 'acctcfg-restart' (Join-Path $NexoraApiRoot 'src\Services\AccountingConfig\Nexora.AccountingConfig.Api') 7151 $testRetries
            Wait-Until { (Invoke-Api GET "$AcctCfgUrl/health/ready" -NoAuth).Code -eq 200 } 60 'Accounting Configuration back'
        }
    }
}
