<#
.SYNOPSIS
    Posting runtime tests: numbering, general ledger rows, balances, immutability and reversal (Phase 2A, Sprint 8 C8).
    Dot-sourced by Invoke-RuntimeTests.ps1.

.DESCRIPTION
    PE-00..PE-12 (PostingEngine.md §2, Phase2A_Sprint8_Plan.md C8): JV-FY2026-000001 with GL rows equal to the lines,
    balances, audit and the base-currency lock; idempotent parallel posts; a soft-close after approval refuses the post
    without consuming a number; 50 parallel postings give consecutive numbers while a failing one leaves no gap; the
    second line of segregation of duties; append-only GL rows for the runtime role and the owner; reversal (swapped
    amounts, idempotent repeat, a reversal cannot be reversed); balances equal the GL rows; the GL rows endpoint; with
    -IncludeOutageTests, Accounting Configuration stopped during a post; and PE-12, a duplicate post / reverse forced into
    the window between the stored-result check and the journal read (C13 fix 3).

    Each run creates its own company (USD) with one branch, applies the standard chart and creates FY2026 (January Open).
    No approval rules exist in it, so submitted journals are approved automatically by the Workflow service.

    Author: admin@nexroa.com
    Copyright: (c) 2026 NEXORA
#>

$peTag = [guid]::NewGuid().ToString('N').Substring(0, 6)
$pe = @{}
$peDb = 'nexora_acct_engine'
$peJournals = "$GatewayUrl/api/v1/accounts/journals"
$pePermissions = @('accounts.journal.view', 'accounts.journal.create', 'accounts.journal.edit', 'accounts.journal.submit', 'accounts.journal.cancel', 'accounts.journal.post', 'accounts.journal.reverse')

function Get-PeScalar([string] $Sql) { Get-SqlScalar $Sql $peDb }

function New-PeUser([string] $Name, [string[]] $Permissions) {
    $username = "rt.$peTag.$Name"
    $r = Invoke-Api POST "$UserAdminUrl/api/v1/users" (@{ username = $username; email = "$username@rt.nexora.local"; firstName = 'RT'; lastName = $Name; organizationIds = @($pe.Company); defaultOrganizationId = $pe.Company } | ConvertTo-Json -Compress)
    Assert-Equal 201 $r.Code "create $username ($($r.Body))"
    $id = $r.Json.data.id
    Wait-Until { (Get-SqlScalar "select identity_status from useradmin.users where id = '$id';" 'nexora_useradmin') -eq 'Provisioned' } 30 "provisioning of $username"
    $role = (Invoke-Api POST "$UserAdminUrl/api/v1/roles" (@{ code = "RT_PE_$($peTag)_$Name".ToUpper(); name = "RT posting $peTag $Name" } | ConvertTo-Json -Compress)).Json.data
    Assert-Equal 200 (Invoke-Api PUT "$UserAdminUrl/api/v1/roles/$($role.id)/permissions" (@{ permissionKeys = @($Permissions); rowVersion = $role.rowVersion } | ConvertTo-Json -Compress)).Code "permissions of $Name"
    Assert-Equal 200 (Invoke-Api PUT "$UserAdminUrl/api/v1/users/$id/roles" (@{ organizationId = $pe.Company; roleIds = @($role.id) } | ConvertTo-Json -Compress)).Code "role of $Name"
    $password = New-PolicyPassword
    Invoke-Sql "update identity.user_credentials set password_hash = '$(New-PasswordHashV3 $password)', must_change_password = false where user_id = '$id';" -Database 'nexora_identity' | Out-Null
    $login = Invoke-Login $username $password
    Assert-Equal 200 $login.Code "login of $username"
    [pscustomobject]@{ Id = $id; Username = $username; Token = $login.Json.data.accessToken }
}

function Invoke-PeAs($User, [string] $Method, [string] $Url, $Body = $null, [hashtable] $Extra = @{}) {
    $headers = @{ Authorization = "Bearer $($User.Token)" }
    foreach ($k in $Extra.Keys) { $headers[$k] = $Extra[$k] }
    $json = if ($null -eq $Body) { $null } else { $Body | ConvertTo-Json -Compress -Depth 8 }
    Invoke-Api $Method $Url $json $headers -NoAuth
}

function Assert-PeError($Response, [int] $Status, [string] $Code, [string] $What) {
    Assert-Equal $Status $Response.Code "$What status ($($Response.Body))"
    Assert-True (@($Response.Json.errors | ForEach-Object { $_.code }) -contains $Code) "$What error code $Code ($($Response.Body))"
}

function Get-PeJournal([string] $Id, $User = $pe.Clerk) { (Invoke-PeAs $User GET "$peJournals/$Id").Json.data }

# A submitted and (automatically) approved journal: debit / credit of one amount, optionally on another debit account or date.
function New-PeApproved([decimal] $Amount, [string] $Date = '2026-01-20', [string] $DebitAccount = $pe.Salaries, $User = $pe.Clerk, [switch] $NoWait) {
    $body = [ordered]@{ journalDate = $Date; narration = "RT posting $peTag $Amount"; lines = @(
            [ordered]@{ ledgerAccountId = $DebitAccount; debit = $Amount; credit = 0; description = 'RT debit' },
            [ordered]@{ ledgerAccountId = $pe.Cash; debit = 0; credit = $Amount; description = 'RT credit' }) }
    $draft = Invoke-PeAs $User POST $peJournals $body
    Assert-Equal 201 $draft.Code "create draft ($($draft.Body))"
    $submit = Invoke-PeAs $User POST "$peJournals/$($draft.Json.data.id)/submit" @{ rowVersion = $draft.Json.data.rowVersion }
    Assert-Equal 200 $submit.Code "submit ($($submit.Body))"
    if (-not $NoWait) { Wait-Until { (Get-PeJournal $draft.Json.data.id $User).status -eq 'Approved' } 30 "approval of $($draft.Json.data.draftNumber)" }
    return $draft.Json.data.id
}

# Sends the requests at the same time and returns status codes and bodies (Windows PowerShell 5.1: load System.Net.Http).
function Invoke-PeParallel($User, [object[]] $Requests) {
    Add-Type -AssemblyName System.Net.Http
    $client = New-Object System.Net.Http.HttpClient
    try {
        $tasks = foreach ($r in $Requests) {
            $message = New-Object System.Net.Http.HttpRequestMessage ([System.Net.Http.HttpMethod]::Post), $r.Url
            $message.Headers.Authorization = New-Object System.Net.Http.Headers.AuthenticationHeaderValue 'Bearer', $User.Token
            $json = if ($null -eq $r.Body) { '{}' } else { $r.Body | ConvertTo-Json -Compress }
            $message.Content = New-Object System.Net.Http.StringContent $json, ([Text.Encoding]::UTF8), 'application/json'
            $client.SendAsync($message)
        }
        [System.Threading.Tasks.Task]::WaitAll([System.Threading.Tasks.Task[]]@($tasks))
        foreach ($t in $tasks) {
            $text = $t.Result.Content.ReadAsStringAsync().Result
            [pscustomobject]@{ Code = [int]$t.Result.StatusCode; Body = $text; Json = $(try { $text | ConvertFrom-Json } catch { $null }) }
        }
    }
    finally { $client.Dispose() }
}

function Get-PeNextValue { Get-PeScalar "select coalesce(max(next_value), 1) from engine.number_sequences where organization_id = '$($pe.Company)' and journal_type = 'General';" }

function Set-PePeriodBySql([string] $Name, [string] $Status) {
    Invoke-Sql "update acctcfg.financial_periods set status = '$Status' where organization_id = '$($pe.Company)' and name = '$Name';" -Database 'nexora_acct_config' | Out-Null
}

# ---- Set-up --------------------------------------------------------------------------------------------------------
$peTypes = @{}
foreach ($t in (Invoke-Api GET "$UserAdminUrl/api/v1/organization-unit-types").Json.data) { $peTypes[$t.code] = $t.id }
$peEnterprise = Get-SqlScalar "select id from useradmin.organization_units where parent_id is null;" 'nexora_useradmin'
$peCreated = Invoke-Api POST "$UserAdminUrl/api/v1/organizations" (@{ typeId = $peTypes['COMPANY']; parentId = $peEnterprise; code = "RT-PE-$peTag"; name = "RT posting $peTag"; baseCurrencyCode = 'USD' } | ConvertTo-Json -Compress)
$pe.Company = $peCreated.Json.data.id

Write-Host "`n[PE] Posting" -ForegroundColor Cyan

Invoke-TestCase 'PE-00' 'Set-up: company, chart, FY2026; a clerk who submits and posts, a second poster' {
    Assert-True ([bool]$pe.Company) "company created ($($peCreated.Body))"
    $setup = New-PeUser 'setup' @('accounts.coa.apply-template', 'accounts.coa.view', 'accounts.year.view', 'accounts.year.create', 'accounts.period.open', 'accounts.period.close')
    $pe.Setup = $setup
    Assert-Equal 200 (Invoke-PeAs $setup POST "$GatewayUrl/api/v1/accounts/chart/apply-template" @{ templateCode = 'STANDARD-IFRS' }).Code 'chart applied'
    $year = Invoke-PeAs $setup POST "$GatewayUrl/api/v1/accounts/years" @{ code = 'FY2026'; startDate = '2026-01-01' }
    Assert-Equal 201 $year.Code "FY2026 created ($($year.Body))"
    $pe.Cash = Get-SqlScalar "select id from acctcfg.ledger_accounts where organization_id = '$($pe.Company)' and code = '1111';" 'nexora_acct_config'
    $pe.Salaries = Get-SqlScalar "select id from acctcfg.ledger_accounts where organization_id = '$($pe.Company)' and code = '6100';" 'nexora_acct_config'
    $pe.Rent = Get-SqlScalar "select id from acctcfg.ledger_accounts where organization_id = '$($pe.Company)' and code = '6200';" 'nexora_acct_config'
    $pe.Clerk = New-PeUser 'clerk' $pePermissions
    $pe.Poster = New-PeUser 'poster' $pePermissions
}

Invoke-TestCase 'PE-01' 'Schema: GL, balances, numbering and posting-result tables; append-only triggers; the runtime role may insert but not update or delete GL rows' {
    Assert-Equal '4' (Get-PeScalar "select count(*) from information_schema.tables where table_schema = 'engine' and table_name in ('gl_entries','account_balances','number_sequences','posting_requests');") 'posting tables'
    $grants = Get-PeScalar "select has_table_privilege('nexora_engine_app','engine.gl_entries','INSERT')||'|'||has_table_privilege('nexora_engine_app','engine.gl_entries','UPDATE')||'|'||has_table_privilege('nexora_engine_app','engine.gl_entries','DELETE')||'|'||has_table_privilege('nexora_engine_app','engine.gl_entries','TRUNCATE')||'|'||has_table_privilege('nexora_engine_app','engine.account_balances','UPDATE')||'|'||has_table_privilege('nexora_engine_app','engine.posting_requests','UPDATE');"
    Assert-Equal 'true|false|false|false|true|false' $grants 'runtime grants'
}

Invoke-TestCase 'PE-02' 'Post: JV-FY2026-000001, GL rows equal to the lines, balances, history, audit; the base currency of the company is locked' {
    $id = New-PeApproved 1250
    $r = Invoke-PeAs $pe.Clerk POST "$peJournals/$id/post"
    Assert-Equal 200 $r.Code "post ($($r.Body))"
    Assert-Equal 'JV-FY2026-000001|Posted' "$($r.Json.data.number)|$($r.Json.data.status)" 'number and status'
    $pe.First = $id
    $j = Get-PeJournal $id
    Assert-Equal 'JV-FY2026-000001|Posted' "$($j.number)|$($j.status)" 'journal posted'
    Assert-Equal 'Draft,Submitted,Approved,Posted' ((@($j.history) | ForEach-Object toStatus) -join ',') 'history'
    $gl = @((Invoke-PeAs $pe.Clerk GET "$peJournals/$id/gl-entries").Json.data)
    Assert-Equal '2|1250|0|0|1250|JV-FY2026-000001' "$($gl.Count)|$([double]$gl[0].baseDebit)|$([double]$gl[0].baseCredit)|$([double]$gl[1].baseDebit)|$([double]$gl[1].baseCredit)|$($gl[0].journalNumber)" 'GL rows equal the lines'
    Assert-Equal '1250.0000|1250.0000' (Get-PeScalar "select sum(debit_total)||'|'||sum(credit_total) from engine.account_balances where organization_id = '$($pe.Company)';") 'balances'
    Wait-Until { (Get-SqlScalar "select count(*) from audit.audit_records where action = 'accounts.journal.posted' and entity_id = '$id';" 'nexora_audit') -eq '1' } 30 'posting audited'
    Wait-Until { (Get-SqlScalar "select currency_locked from useradmin.organization_units where id = '$($pe.Company)';" 'nexora_useradmin') -eq 't' } 30 'base currency locked'
    Wait-Until { (Get-SqlScalar "select count(*) from audit.audit_records where action = 'admin.organization.currency-locked' and entity_id = '$($pe.Company)';" 'nexora_audit') -eq '1' } 30 'currency lock audited once'
}

Invoke-TestCase 'PE-03' 'Idempotency: two parallel posts give one posting and the same number; a repeat returns the stored result' {
    $id = New-PeApproved 300
    $url = "$peJournals/$id/post"
    $results = @(Invoke-PeParallel $pe.Clerk @(@{ Url = $url }, @{ Url = $url }))
    Assert-Equal '200,200' (($results | ForEach-Object Code) -join ',') "both answered ($($results[0].Body) / $($results[1].Body))"
    Assert-Equal 'JV-FY2026-000002' $results[0].Json.data.number 'next number'
    Assert-Equal $results[0].Json.data.number $results[1].Json.data.number 'same number for both'
    Assert-Equal 'JV-FY2026-000002' (Invoke-PeAs $pe.Clerk POST $url).Json.data.number 'repeat returns the stored result'
    Assert-Equal '2' (Get-PeScalar "select count(*) from engine.gl_entries where journal_id = '$id';") 'GL rows written once'
    $pe.Second = $id
}

Invoke-TestCase 'PE-04' 'Period soft-closed after approval: 400 period.not_open and no number consumed; after re-opening the next number follows without a gap' {
    Set-PePeriodBySql 'Feb 2026' 'Open'
    $id = New-PeApproved 75 '2026-02-10'
    $before = Get-PeNextValue
    Set-PePeriodBySql 'Feb 2026' 'SoftClosed'
    Assert-PeError (Invoke-PeAs $pe.Clerk POST "$peJournals/$id/post") 400 'period.not_open' 'post into a soft-closed period'
    Assert-Equal $before (Get-PeNextValue) 'no number consumed'
    Assert-Equal 'Approved|0' "$((Get-PeJournal $id).status)|$(Get-PeScalar "select count(*) from engine.gl_entries where journal_id = '$id';")" 'journal unchanged, no GL rows'
    Set-PePeriodBySql 'Feb 2026' 'Open'
    Assert-Equal 'JV-FY2026-000003' (Invoke-PeAs $pe.Clerk POST "$peJournals/$id/post").Json.data.number 'next number without a gap'
}

Invoke-TestCase 'PE-05' '50 parallel postings give 50 consecutive numbers; a failing posting among them leaves no gap and no duplicate' {
    $ids = @(1..50 | ForEach-Object { New-PeApproved (10 + $_) -NoWait })
    $bad = New-PeApproved 99 '2026-01-20' $pe.Rent
    Wait-Until { (Get-PeScalar "select count(*) from engine.journals where id in ('$((@($ids) + $bad) -join "','")') and status = 'Approved';") -eq '51' } 120 'all 51 approved'
    Invoke-Sql "update acctcfg.ledger_accounts set active = false where id = '$($pe.Rent)';" -Database 'nexora_acct_config' | Out-Null
    try {
        $start = [int64](Get-PeNextValue)
        # Straight to the Engine: the gateway's rate limit (20 per second and client) would refuse most of a 51-request burst.
        $direct = "$EngineUrl/api/v1/accounts/journals"
        $requests = @($ids[0..24] | ForEach-Object { @{ Url = "$direct/$_/post" } }) + @(@{ Url = "$direct/$bad/post" }) + @($ids[25..49] | ForEach-Object { @{ Url = "$direct/$_/post" } })
        $results = @(Invoke-PeParallel $pe.Clerk $requests)
        Assert-Equal 50 @($results | Where-Object Code -eq 200).Count "50 postings succeeded ($(@($results | Where-Object Code -ne 200 | ForEach-Object Body) -join ' / '))"
        Assert-Equal 1 @($results | Where-Object { $_.Code -eq 400 -and $_.Body -like '*journal.account_invalid*' }).Count 'the journal on the inactive account failed'
        $numbers = @($results | Where-Object Code -eq 200 | ForEach-Object { [int64]($_.Json.data.number -replace '^JV-FY2026-', '') } | Sort-Object)
        Assert-Equal (($start..($start + 49)) -join ',') ($numbers -join ',') 'consecutive numbers without gaps or duplicates'
        Assert-Equal ($start + 50) ([int64](Get-PeNextValue)) 'sequence advanced by 50 only'
        Assert-Equal 'Approved' (Get-PeJournal $bad).status 'failed journal stays Approved'
    }
    finally { Invoke-Sql "update acctcfg.ledger_accounts set active = true where id = '$($pe.Rent)';" -Database 'nexora_acct_config' | Out-Null }
}

Invoke-TestCase 'PE-06' 'Segregation of duties at posting: the initiator of an independently approved journal gets 403; an approval by the initiator gives 409; both audited as security events' {
    $id = New-PeApproved 40
    Invoke-Sql "update engine.journals set independent_approval_required = true where id = '$id';" -Database $peDb | Out-Null
    Assert-PeError (Invoke-PeAs $pe.Clerk POST "$peJournals/$id/post") 403 'posting.initiator_cannot_post' 'initiator posts'
    Invoke-Sql "update engine.journals set approved_by_user_ids = array['$($pe.Clerk.Id)'::uuid] where id = '$id';" -Database $peDb | Out-Null
    Assert-PeError (Invoke-PeAs $pe.Poster POST "$peJournals/$id/post") 409 'posting.sod_violation' 'approved by the initiator'
    Wait-Until { (Get-SqlScalar "select count(*) from audit.audit_records where action = 'accounts.journal.post-denied' and category = 'Security' and entity_id = '$id';" 'nexora_audit') -eq '2' } 30 'both denials audited'
    Invoke-Sql "update engine.journals set approved_by_user_ids = array['$($pe.Poster.Id)'::uuid] where id = '$id';" -Database $peDb | Out-Null
    $ok = Invoke-PeAs $pe.Poster POST "$peJournals/$id/post"
    Assert-Equal 'Posted' $ok.Json.data.status "another user posts ($($ok.Body))"
}

Invoke-TestCase 'PE-07' 'Immutability: the runtime role cannot update, delete or truncate GL rows; the owner is stopped by the triggers; lines of a posted journal cannot change' {
    foreach ($sql in "update engine.gl_entries set description = 'x' where journal_id = '$($pe.First)';", "delete from engine.gl_entries where journal_id = '$($pe.First)';", 'truncate engine.gl_entries;') {
        $r = Invoke-Sql $sql -Database $peDb -Role $NexoraEngineAppRole -AllowFailure
        Assert-True ($r.Code -ne 0 -and $r.Output -like '*permission denied*') "runtime role refused: $sql ($($r.Output))"
    }
    foreach ($sql in "update engine.gl_entries set description = 'x' where journal_id = '$($pe.First)';", "delete from engine.posting_requests where journal_id = '$($pe.First)';") {
        $r = Invoke-Sql $sql -Database $peDb -AllowFailure
        Assert-True ($r.Code -ne 0 -and $r.Output -like '*append-only*') "owner refused by the trigger: $sql ($($r.Output))"
    }
    $lines = Invoke-Sql "update engine.journal_lines set description = 'x' where journal_id = '$($pe.First)';" -Database $peDb -AllowFailure
    Assert-True ($lines.Code -ne 0 -and $lines.Output -like '*only while the journal is Draft*') "posted lines refused ($($lines.Output))"
    Assert-Equal '2' (Get-PeScalar "select count(*) from engine.gl_entries where journal_id = '$($pe.First)';") 'GL rows unchanged'
}

Invoke-TestCase 'PE-08' 'Reverse: RV-FY2026-000001 with swapped amounts, original Reversed and linked; parallel reverses give one reversal; a reversal cannot be reversed' {
    $original = Get-PeJournal $pe.First
    $defaults = (Invoke-PeAs $pe.Clerk GET "$peJournals/$($pe.First)/reversal-defaults").Json.data
    Assert-Equal '2026-01-20|original|Reversal of JV-FY2026-000001|Jan 2026|Open' "$($defaults.reversalDate)|$($defaults.dateRule)|$($defaults.narration)|$($defaults.periodName)|$($defaults.periodStatus)" 'reversal defaults from the company setting'
    $url = "$peJournals/$($pe.First)/reverse"
    $body = @{ rowVersion = $original.rowVersion }
    $results = @(Invoke-PeParallel $pe.Clerk @(@{ Url = $url; Body = $body }, @{ Url = $url; Body = $body }))
    Assert-Equal '200,200' (($results | ForEach-Object Code) -join ',') "both answered ($($results[0].Body) / $($results[1].Body))"
    $result = $results[0].Json.data
    Assert-Equal "RV-FY2026-000001|Reversed|$($result.reversalJournalId)" "$($result.reversalNumber)|$($result.status)|$($results[1].Json.data.reversalJournalId)" 'one reversal for both calls'
    Assert-Equal '1' (Get-PeScalar "select count(*) from engine.journals where reversal_of_journal_id = '$($pe.First)';") 'one reversal journal'
    $reversal = Get-PeJournal $result.reversalJournalId
    Assert-Equal "Reversal|Posted|$($pe.First)|Reversal of JV-FY2026-000001" "$($reversal.journalType)|$($reversal.status)|$(Get-PeScalar "select reversal_of_journal_id from engine.journals where id = '$($reversal.id)';")|$($reversal.narration)" 'reversal journal'
    Assert-Equal '0|1250|1250|0' "$([double]@($reversal.lines)[0].debit)|$([double]@($reversal.lines)[0].credit)|$([double]@($reversal.lines)[1].debit)|$([double]@($reversal.lines)[1].credit)" 'amounts swapped'
    Assert-Equal "Reversed|$($reversal.id)" "$((Get-PeJournal $pe.First).status)|$(Get-PeScalar "select reversed_by_journal_id from engine.journals where id = '$($pe.First)';")" 'original reversed and linked'
    Assert-Equal 'RV-FY2026-000001' (Invoke-PeAs $pe.Clerk POST $url $body).Json.data.reversalNumber 'repeat returns the stored result'
    Assert-PeError (Invoke-PeAs $pe.Clerk POST "$peJournals/$($reversal.id)/reverse" @{ rowVersion = $reversal.rowVersion }) 409 'journal.not_reversible' 'reverse the reversal'
    Wait-Until { (Get-SqlScalar "select count(*) from audit.audit_records where action = 'accounts.journal.reversed' and entity_id = '$($pe.First)';" 'nexora_audit') -eq '1' } 30 'reversal audited'
}

Invoke-TestCase 'PE-09' 'Balances equal the GL rows per account, period and branch; the company total debit equals the total credit' {
    $diff = Get-PeScalar @"
select count(*) from (
  select ledger_account_id, period_id, organization_unit_id, sum(base_debit) d, sum(base_credit) c from engine.gl_entries where organization_id = '$($pe.Company)' group by 1, 2, 3) g
full join (select ledger_account_id, period_id, organization_unit_id, debit_total d, credit_total c from engine.account_balances where organization_id = '$($pe.Company)') b
  using (ledger_account_id, period_id, organization_unit_id)
where g.d is distinct from b.d or g.c is distinct from b.c;
"@
    Assert-Equal '0' $diff 'no difference between balances and GL rows'
    Assert-Equal 't' (Get-PeScalar "select sum(base_debit) = sum(base_credit) from engine.gl_entries where organization_id = '$($pe.Company)';") 'company debit = credit'
}

Invoke-TestCase 'PE-10' 'GL rows endpoint: rows of a posted journal in line order; none for an approved journal; 404 for another company journal' {
    $rows = @((Invoke-PeAs $pe.Clerk GET "$peJournals/$($pe.Second)/gl-entries").Json.data)
    Assert-Equal '1,2|JV-FY2026-000002' "$(($rows | ForEach-Object lineNo) -join ',')|$($rows[0].journalNumber)" 'rows of a posted journal'
    $approved = New-PeApproved 15
    Assert-Equal 0 @((Invoke-PeAs $pe.Clerk GET "$peJournals/$approved/gl-entries").Json.data).Count 'no rows before posting'
    $foreign = Get-PeScalar "select id from engine.journals where organization_id <> '$($pe.Company)' limit 1;"
    if ($foreign) { Assert-Equal 404 (Invoke-PeAs $pe.Clerk GET "$peJournals/$foreign/gl-entries").Code 'journal of another company' }
    $pe.Pending = $approved
}

if ($IncludeOutageTests) {
    Invoke-TestCase 'PE-11' 'Outage of Accounting Configuration during a post: 503 dependency_unavailable and nothing changes (status, GL rows, number)' {
        $before = Get-PeNextValue
        $stopped = $false
        try {
            Stop-TestService $script:acctCfgService
            $stopped = $true
            Wait-Until { -not (Test-NexoraPortInUse 7152) } 30 'Accounting Configuration stopped'
            Assert-PeError (Invoke-PeAs $pe.Clerk POST "$peJournals/$($pe.Pending)/post") 503 'dependency_unavailable' 'post while Accounting Configuration is down'
            Assert-Equal "Approved|0|$before" "$((Get-PeJournal $pe.Pending).status)|$(Get-PeScalar "select count(*) from engine.gl_entries where journal_id = '$($pe.Pending)';")|$(Get-PeNextValue)" 'nothing changed'
        }
        finally {
            if ($stopped) {
                $script:acctCfgService = Start-TestService 'acctcfg' (Join-Path $NexoraApiRoot 'src\Services\AccountingConfig\Nexora.AccountingConfig.Api') 7151 $testRetries
                Wait-Until { (Invoke-Api GET "$AcctCfgUrl/health/ready" -NoAuth).Code -eq 200 } 90 'Accounting Configuration readiness after restart'
            }
        }
        Assert-Equal 'Posted' (Invoke-PeAs $pe.Clerk POST "$peJournals/$($pe.Pending)/post").Json.data.status 'posts after recovery'
    }
}

# ---- PE-12: the duplicate-request window forced (C13 fix 3) ------------------------------------------------------------
# A request whose first stored-result check runs before a concurrent duplicate commits, and whose journal read runs after
# it, must return the stored result (200, same number), not 409. The window is forced with two test-only devices:
#   1. a deferred constraint trigger on engine.posting_requests (this journal and action only) sleeps at COMMIT, so
#      request A has written its result but not committed it;
#   2. a separate session asks for an ACCESS EXCLUSIVE lock on engine.journal_lines and holds it longer than A sleeps,
#      so request B (whose first check saw nothing) blocks on its journal read and reads the journal only after A
#      committed. Before the fix B answered 409 journal.not_approved / journal.not_reversible.
function Start-PeRequest($User, [string] $Url, $Body = $null) {
    Add-Type -AssemblyName System.Net.Http
    $client = New-Object System.Net.Http.HttpClient
    $client.Timeout = [TimeSpan]::FromSeconds(120)
    $message = New-Object System.Net.Http.HttpRequestMessage ([System.Net.Http.HttpMethod]::Post), $Url
    $message.Headers.Authorization = New-Object System.Net.Http.Headers.AuthenticationHeaderValue 'Bearer', $User.Token
    $json = if ($null -eq $Body) { '{}' } else { $Body | ConvertTo-Json -Compress }
    $message.Content = New-Object System.Net.Http.StringContent $json, ([Text.Encoding]::UTF8), 'application/json'
    [pscustomobject]@{ Client = $client; Task = $client.SendAsync($message) }
}

function Complete-PeRequest($Pending) {
    try {
        $null = $Pending.Task.Wait(120000)
        $text = $Pending.Task.Result.Content.ReadAsStringAsync().Result
        [pscustomobject]@{ Code = [int]$Pending.Task.Result.StatusCode; Body = $text; Json = $(try { $text | ConvertFrom-Json } catch { $null }) }
    }
    finally { $Pending.Client.Dispose() }
}

# The lock session: psql in its own process (the password only in that process's environment, never in a file).
function Start-PeLockSession([int] $Seconds) {
    $file = Join-Path $env:TEMP "rt-pe12-$peTag.sql"
    Set-Content -Path $file -Encoding ascii -Value "begin; lock table engine.journal_lines in access exclusive mode; select pg_sleep($Seconds); commit;"
    $env:PGPASSWORD = Get-NexoraCredential 'PostgresPassword'
    $env:PGAPPNAME = 'rt-pe12-lock'
    try {
        Start-Process -FilePath $script:Psql -ArgumentList @('-h', 'localhost', '-p', "$NexoraPostgresPort", '-U', $NexoraDbRole, '-d', $peDb, '-X', '-q', '-f', "`"$file`"") `
            -NoNewWindow -PassThru -RedirectStandardOutput "$file.out" -RedirectStandardError "$file.err"
    }
    finally { Remove-Item Env:\PGPASSWORD, Env:\PGAPPNAME -ErrorAction SilentlyContinue }
}

# Runs A, then B inside the forced window; returns @(A, B) and asserts B was really inside it. The runtime-test role sees
# neither the Engine's sessions in pg_stat_activity nor its uncommitted rows, so the states are read from what it can see:
# a sequence the trigger advances before it sleeps (sequences are not transactional) and pg_locks (visible to every role).
function Invoke-PeForcedDuplicate([string] $JournalId, [string] $Action, [string] $Url, $Body) {
    $fn = "rt_pe12_$($peTag)_$Action".ToLowerInvariant() -replace '[^a-z0-9_]', ''
    Invoke-Sql ("create sequence engine.$($fn)_seq; " +
        "create function engine.$fn() returns trigger language plpgsql security definer set search_path = pg_catalog as `$`$ begin " +
        "perform nextval('engine.$($fn)_seq'); perform pg_sleep(8); return null; end `$`$; " +
        "create constraint trigger $fn after insert on engine.posting_requests deferrable initially deferred for each row " +
        "when (new.journal_id = '$JournalId' and new.action = '$Action') execute function engine.$fn();") -Database $peDb | Out-Null
    $lock = $null
    try {
        $a = Start-PeRequest $pe.Clerk $Url $Body
        Wait-Until { (Get-PeScalar "select is_called from engine.$($fn)_seq;") -eq 't' -or $a.Task.IsCompleted } 30 'request A held at its commit'
        if ($a.Task.IsCompleted) { $early = Complete-PeRequest $a; throw "A was not held at its commit: $($early.Code) $($early.Body)" }
        $lock = Start-PeLockSession 11
        Wait-Until { [bool](Get-PeScalar "select pid from pg_stat_activity where datname = '$peDb' and application_name = 'rt-pe12-lock';") } 15 'lock session connected'
        $lockPid = Get-PeScalar "select pid from pg_stat_activity where datname = '$peDb' and application_name = 'rt-pe12-lock';"
        Wait-Until { [int](Get-PeScalar "select count(*) from pg_locks where pid = $lockPid and relation = 'engine.journal_lines'::regclass and mode = 'AccessExclusiveLock';") -ge 1 } 15 'lock session holding or queued for the journal_lines lock'
        $b = Start-PeRequest $pe.Clerk $Url $Body
        Wait-Until { [int](Get-PeScalar "select count(*) from pg_locks where pid <> $lockPid and relation = 'engine.journal_lines'::regclass and not granted;") -ge 1 -or $b.Task.IsCompleted } 15 'request B blocked on its journal read'
        Assert-Equal '0' (Get-PeScalar "select count(*) from engine.posting_requests where journal_id = '$JournalId' and action = '$Action';") 'B passed its first check before A committed (no stored result visible)'
        if ($b.Task.IsCompleted) { $early = Complete-PeRequest $b; throw "B was not held on its journal read: $($early.Code) $($early.Body)" }
        Assert-True (-not $a.Task.IsCompleted) 'A still held at its commit while B waits'
        $ra = Complete-PeRequest $a
        $rb = Complete-PeRequest $b
        @($ra, $rb)
    }
    finally {
        if ($lock -and -not $lock.HasExited) { $lock.WaitForExit(30000) | Out-Null }
        Invoke-Sql "drop trigger if exists $fn on engine.posting_requests; drop function if exists engine.$fn(); drop sequence if exists engine.$($fn)_seq;" -Database $peDb -AllowFailure | Out-Null
        Remove-Item (Join-Path $env:TEMP "rt-pe12-$peTag.sql*") -ErrorAction SilentlyContinue
    }
}

Invoke-TestCase 'PE-12' 'Duplicate request inside the race window (C13 fix 3, forced): the duplicate whose first check ran before the other committed and whose journal read ran after it gets the stored result (200, same number / reversal), not 409; one posting, one reversal' {
    $id = New-PeApproved 1200
    $posted = @(Invoke-PeForcedDuplicate $id 'post' "$peJournals/$id/post" $null)
    Assert-Equal '200,200' "$($posted[0].Code),$($posted[1].Code)" "both posts answered 200 ($($posted[0].Body) / $($posted[1].Body))"
    Assert-True ([bool]$posted[0].Json.data.number -and $posted[0].Json.data.number -eq $posted[1].Json.data.number) "same number for both ($($posted[0].Json.data.number) / $($posted[1].Json.data.number))"
    Assert-Equal '2|1' "$(Get-PeScalar "select count(*) from engine.gl_entries where journal_id = '$id';")|$(Get-PeScalar "select count(*) from engine.posting_requests where journal_id = '$id' and action = 'post';")" 'GL rows written once, one stored result'

    $body = @{ rowVersion = (Get-PeJournal $id).rowVersion }
    $reversed = @(Invoke-PeForcedDuplicate $id 'reverse' "$peJournals/$id/reverse" $body)
    Assert-Equal '200,200' "$($reversed[0].Code),$($reversed[1].Code)" "both reverses answered 200 ($($reversed[0].Body) / $($reversed[1].Body))"
    Assert-True ([bool]$reversed[0].Json.data.reversalJournalId -and $reversed[0].Json.data.reversalJournalId -eq $reversed[1].Json.data.reversalJournalId) 'same reversal for both'
    Assert-Equal '1|Reversed' "$(Get-PeScalar "select count(*) from engine.journals where reversal_of_journal_id = '$id';")|$((Get-PeJournal $id).status)" 'one reversal journal, original Reversed'
}
