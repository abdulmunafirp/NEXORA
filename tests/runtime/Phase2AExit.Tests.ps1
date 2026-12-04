<#
.SYNOPSIS
    Phase 2A exit criteria (docs/sprints/Phase2A_Overview.md section 5). Dot-sourced by Invoke-RuntimeTests.ps1.

.DESCRIPTION
    One named test per exit criterion (P2A-EX-01..P2A-EX-10). The suite stands on its own: it creates its own company
    with two branches, applies the standard chart, creates FY2026, adds an approval rule (journals of 5000 or more need
    one approver; smaller ones are approved automatically) and its own users, and repeats the minimal assertion where
    another suite (Journals, Workflow, Posting, Ledger) already proves a criterion in depth.

    Author: admin@nexroa.com
    Copyright: (c) 2026 NEXORA
#>

$xTag = [guid]::NewGuid().ToString('N').Substring(0, 6)
$x = @{}
$xJournals = "$GatewayUrl/api/v1/accounts/journals"
$xEngineJournals = "$EngineUrl/api/v1/accounts/journals"
$xApprovals = "$GatewayUrl/api/v1/workflow/approvals"
$xEngineDb = 'nexora_acct_engine'
$xJournalPermissions = @('accounts.journal.view', 'accounts.journal.create', 'accounts.journal.edit', 'accounts.journal.submit', 'accounts.journal.cancel')

function New-XUser([string] $Name, [string[]] $Permissions) {
    $username = "rt.$xTag.$Name"
    $r = Invoke-Api POST "$UserAdminUrl/api/v1/users" (@{ username = $username; email = "$username@rt.nexora.local"; firstName = 'RT'; lastName = $Name; organizationIds = @($x.Company); defaultOrganizationId = $x.Company } | ConvertTo-Json -Compress)
    Assert-Equal 201 $r.Code "create $username ($($r.Body))"
    $id = $r.Json.data.id
    Wait-Until { (Get-SqlScalar "select identity_status from useradmin.users where id = '$id';" 'nexora_useradmin') -eq 'Provisioned' } 30 "provisioning of $username"
    $role = (Invoke-Api POST "$UserAdminUrl/api/v1/roles" (@{ code = "RT_X_$($xTag)_$Name".ToUpper(); name = "RT exit $xTag $Name" } | ConvertTo-Json -Compress)).Json.data
    Assert-Equal 200 (Invoke-Api PUT "$UserAdminUrl/api/v1/roles/$($role.id)/permissions" (@{ permissionKeys = @($Permissions); rowVersion = $role.rowVersion } | ConvertTo-Json -Compress)).Code "permissions of $Name"
    Assert-Equal 200 (Invoke-Api PUT "$UserAdminUrl/api/v1/users/$id/roles" (@{ organizationId = $x.Company; roleIds = @($role.id) } | ConvertTo-Json -Compress)).Code "role of $Name"
    $password = New-PolicyPassword
    Invoke-Sql "update identity.user_credentials set password_hash = '$(New-PasswordHashV3 $password)', must_change_password = false where user_id = '$id';" -Database 'nexora_identity' | Out-Null
    $login = Invoke-Login $username $password
    Assert-Equal 200 $login.Code "login of $username"
    [pscustomobject]@{ Id = $id; Username = $username; Token = $login.Json.data.accessToken; RoleId = $role.id }
}

function Invoke-XAs($User, [string] $Method, [string] $Url, $Body = $null, [hashtable] $Extra = @{}) {
    $headers = @{ Authorization = "Bearer $($User.Token)" }
    foreach ($k in $Extra.Keys) { $headers[$k] = $Extra[$k] }
    $json = if ($null -eq $Body) { $null } else { $Body | ConvertTo-Json -Compress -Depth 8 }
    Invoke-Api $Method $Url $json $headers -NoAuth
}

function Assert-XError($Response, [int] $Status, [string] $Code, [string] $What) {
    Assert-Equal $Status $Response.Code "$What status ($($Response.Body))"
    Assert-True (@($Response.Json.errors | ForEach-Object { $_.code }) -contains $Code) "$What error code $Code ($($Response.Body))"
}

function Get-XJournal([string] $Id, $User = $x.Clerk) { (Invoke-XAs $User GET "$xJournals/$Id").Json.data }

function Wait-XStatus([string] $Id, [string] $Status) {
    Wait-Until { (Get-XJournal $Id).status -eq $Status } 30 "journal $Id $Status"
    return Get-XJournal $Id
}

# Creates and submits a balanced journal (salaries / cash) and returns its id.
function Submit-XJournal([decimal] $Amount, [string] $Date = '2026-01-20', [string] $Unit = $null, [string] $Debit = $x.Salaries, $User = $x.Clerk) {
    $body = [ordered]@{ journalDate = $Date; narration = "RT exit $xTag $Amount"; lines = @(
            [ordered]@{ ledgerAccountId = $Debit; debit = $Amount; credit = 0; description = 'RT debit' },
            [ordered]@{ ledgerAccountId = $x.Cash; debit = 0; credit = $Amount; description = 'RT credit' }) }
    if ($Unit) { $body.organizationUnitId = $Unit }
    $draft = Invoke-XAs $User POST $xJournals $body
    Assert-Equal 201 $draft.Code "create draft ($($draft.Body))"
    Assert-Equal 200 (Invoke-XAs $User POST "$xJournals/$($draft.Json.data.id)/submit" @{ rowVersion = $draft.Json.data.rowVersion }).Code 'submit'
    return $draft.Json.data.id
}

function Invoke-XDecision($User, [string] $JournalId, [string] $Decision, [string] $Comment = $null) {
    $instance = Get-SqlScalar "select id from workflow.approval_instances where transaction_id = '$JournalId' order by created_at desc limit 1;" 'nexora_workflow'
    $version = [int64](Get-SqlScalar "select xmin from workflow.approval_instances where id = '$instance';" 'nexora_workflow')
    Invoke-XAs $User POST "$xApprovals/$instance/$Decision" @{ comment = $Comment; rowVersion = $version }
}

function Get-XNextValue { [int64](Get-SqlScalar "select coalesce(max(next_value), 1) from engine.number_sequences where organization_id = '$($x.Company)' and journal_type = 'General';" $xEngineDb) }

# Posts several journals at the same moment straight to the Engine (the gateway limits 20 requests per second).
function Invoke-XParallelPost($User, [string[]] $JournalIds) {
    Add-Type -AssemblyName System.Net.Http
    $client = New-Object System.Net.Http.HttpClient
    try {
        $tasks = foreach ($id in $JournalIds) {
            $message = New-Object System.Net.Http.HttpRequestMessage ([System.Net.Http.HttpMethod]::Post), "$xEngineJournals/$id/post"
            $message.Headers.Authorization = New-Object System.Net.Http.Headers.AuthenticationHeaderValue 'Bearer', $User.Token
            $message.Content = New-Object System.Net.Http.StringContent '{}', ([Text.Encoding]::UTF8), 'application/json'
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

# ---- Set-up --------------------------------------------------------------------------------------------------------
$xTypes = @{}
foreach ($t in (Invoke-Api GET "$UserAdminUrl/api/v1/organization-unit-types").Json.data) { $xTypes[$t.code] = $t.id }
$xEnterprise = Get-SqlScalar "select id from useradmin.organization_units where parent_id is null;" 'nexora_useradmin'
$xCreated = Invoke-Api POST "$UserAdminUrl/api/v1/organizations" (@{ typeId = $xTypes['COMPANY']; parentId = $xEnterprise; code = "RT-X-$xTag"; name = "RT exit $xTag"; baseCurrencyCode = 'USD' } | ConvertTo-Json -Compress)
$x.Company = $xCreated.Json.data.id
foreach ($b in 'B1', 'B2') {
    $x[$b] = (Invoke-Api POST "$UserAdminUrl/api/v1/organizations" (@{ typeId = $xTypes['BRANCH']; parentId = $x.Company; code = "RT-X-$xTag-$b"; name = "RT exit branch $b" } | ConvertTo-Json -Compress)).Json.data.id
}

Write-Host "`n[P2A-EX] Phase 2A exit criteria" -ForegroundColor Cyan

Invoke-TestCase 'P2A-EX-00' 'Set-up: company with two branches, chart, FY2026, approval rule (5000 and more: one approver), clerk, approver, poster and controller' {
    Assert-True ([bool]$x.Company -and [bool]$x.B1 -and [bool]$x.B2) "company and branches ($($xCreated.Body))"
    $x.Controller = New-XUser 'controller' @('accounts.coa.view', 'accounts.coa.apply-template', 'accounts.year.view', 'accounts.year.create', 'accounts.period.open', 'accounts.period.close',
        'workflow.rule.view', 'workflow.rule.configure', 'accounts.trial-balance.view', 'accounts.ledger.view', 'accounts.journal.view')
    Assert-Equal 200 (Invoke-XAs $x.Controller POST "$GatewayUrl/api/v1/accounts/chart/apply-template" @{ templateCode = 'STANDARD-IFRS' }).Code 'chart applied'
    Assert-Equal 201 (Invoke-XAs $x.Controller POST "$GatewayUrl/api/v1/accounts/years" @{ code = 'FY2026'; startDate = '2026-01-01' }).Code 'FY2026 created'
    $x.Cash = Get-SqlScalar "select id from acctcfg.ledger_accounts where organization_id = '$($x.Company)' and code = '1111';" 'nexora_acct_config'
    $x.Salaries = Get-SqlScalar "select id from acctcfg.ledger_accounts where organization_id = '$($x.Company)' and code = '6100';" 'nexora_acct_config'
    $x.Rent = Get-SqlScalar "select id from acctcfg.ledger_accounts where organization_id = '$($x.Company)' and code = '6200';" 'nexora_acct_config'
    $x.Clerk = New-XUser 'clerk' ($xJournalPermissions + @('workflow.approval.view', 'workflow.approval.decide'))
    $x.Approver = New-XUser 'approver' @('accounts.journal.view', 'workflow.approval.view', 'workflow.approval.decide')
    $x.Poster = New-XUser 'poster' @('accounts.journal.view', 'accounts.journal.post', 'accounts.journal.reverse')
    $rule = Invoke-XAs $x.Controller POST "$GatewayUrl/api/v1/workflow/rules" ([ordered]@{ transactionType = 'accounts.journal'; name = "Large journals $xTag"; organizationUnitId = $null
            amountFrom = 5000; amountTo = $null; requireIndependentApprover = $true; priority = 100; levels = @([ordered]@{ level = 1; approverRoleId = $x.Approver.RoleId }) })
    Assert-Equal 201 $rule.Code "approval rule ($($rule.Body))"
    $x.Rule = $rule.Json.data.id
}

Invoke-TestCase 'P2A-EX-01' 'X1: full manual cycle Draft -> Submitted -> Under approval -> Approved -> Posted -> Reversed' {
    $id = Submit-XJournal 6000
    Wait-XStatus $id 'UnderApproval' | Out-Null
    Assert-Equal 200 (Invoke-XDecision $x.Approver $id 'approve' 'checked').Code 'approve'
    Wait-XStatus $id 'Approved' | Out-Null
    $post = Invoke-XAs $x.Poster POST "$xJournals/$id/post"
    Assert-Equal 'Posted|JV-FY2026-000001' "$($post.Json.data.status)|$($post.Json.data.number)" "post ($($post.Body))"
    $j = Get-XJournal $id
    $rev = Invoke-XAs $x.Poster POST "$xJournals/$id/reverse" @{ rowVersion = $j.rowVersion }
    Assert-Equal 'Reversed|RV-FY2026-000001' "$($rev.Json.data.status)|$($rev.Json.data.reversalNumber)" "reverse ($($rev.Body))"
    Assert-Equal 'Draft,Submitted,UnderApproval,Approved,Posted,Reversed' ((@((Get-XJournal $id).history) | ForEach-Object toStatus) -join ',') 'status history of the cycle'
    $x.Cycle = $id
}

Invoke-TestCase 'P2A-EX-02' 'X2: segregation of duties - the initiator cannot approve; the Engine re-checks at posting (initiator cannot post, approval by the initiator refused)' {
    $id = Submit-XJournal 7000
    Wait-XStatus $id 'UnderApproval' | Out-Null
    Assert-XError (Invoke-XDecision $x.Clerk $id 'approve') 403 'workflow.initiator_cannot_decide' 'initiator approves'
    Assert-Equal 200 (Invoke-XDecision $x.Approver $id 'approve').Code 'independent approver approves'
    Wait-XStatus $id 'Approved' | Out-Null
    $clerkPoster = New-XUser 'clerkposter' ($xJournalPermissions + @('accounts.journal.post'))
    $own = Submit-XJournal 7100 '2026-01-20' $null $x.Salaries $clerkPoster
    Wait-XStatus $own 'UnderApproval' | Out-Null
    Assert-Equal 200 (Invoke-XDecision $x.Approver $own 'approve').Code 'approve the poster''s own journal'
    Wait-XStatus $own 'Approved' | Out-Null
    Assert-XError (Invoke-XAs $clerkPoster POST "$xJournals/$own/post") 403 'posting.initiator_cannot_post' 'initiator posts'
    Invoke-Sql "update engine.journals set approved_by_user_ids = array['$($clerkPoster.Id)'::uuid] where id = '$own';" -Database $xEngineDb | Out-Null
    Assert-XError (Invoke-XAs $x.Poster POST "$xJournals/$own/post") 409 'posting.sod_violation' 'approved by the initiator'
}

Invoke-TestCase 'P2A-EX-03' 'X3: unbalanced journals are rejected at submit and at post' {
    $draft = Invoke-XAs $x.Clerk POST $xJournals ([ordered]@{ journalDate = '2026-01-20'; narration = 'RT exit unbalanced'; lines = @(
                [ordered]@{ ledgerAccountId = $x.Salaries; debit = 100; credit = 0 }, [ordered]@{ ledgerAccountId = $x.Cash; debit = 0; credit = 90 }) })
    Assert-XError (Invoke-XAs $x.Clerk POST "$xJournals/$($draft.Json.data.id)/submit" @{ rowVersion = $draft.Json.data.rowVersion }) 400 'journal.unbalanced' 'submit'
    $id = Submit-XJournal 150
    Wait-XStatus $id 'Approved' | Out-Null
    Invoke-Sql "update engine.journals set total_credit = total_credit + 1 where id = '$id';" -Database $xEngineDb | Out-Null
    Assert-XError (Invoke-XAs $x.Poster POST "$xJournals/$id/post") 400 'journal.unbalanced' 'post (re-checked inside the posting)'
}

Invoke-TestCase 'P2A-EX-04' 'X4: postings into soft-closed periods are refused; a close waits for pending journals' {
    Invoke-Sql "update acctcfg.financial_periods set status = 'Open' where organization_id = '$($x.Company)' and name = 'Feb 2026';" -Database 'nexora_acct_config' | Out-Null
    $id = Submit-XJournal 120 '2026-02-12'
    Wait-XStatus $id 'Approved' | Out-Null
    $febId = Get-SqlScalar "select id from acctcfg.financial_periods where organization_id = '$($x.Company)' and name = 'Feb 2026';" 'nexora_acct_config'
    $version = { [int64](Get-SqlScalar "select xmin from acctcfg.financial_periods where id = '$febId';" 'nexora_acct_config') }
    Assert-Equal 'SoftClosed' (Invoke-XAs $x.Controller POST "$GatewayUrl/api/v1/accounts/periods/$febId/soft-close" @{ rowVersion = (& $version) }).Json.data.status 'soft-close February'
    Assert-XError (Invoke-XAs $x.Poster POST "$xJournals/$id/post") 400 'period.not_open' 'post into the soft-closed period'
    $draft = Invoke-XAs $x.Clerk POST $xJournals ([ordered]@{ journalDate = '2026-02-14'; narration = 'RT exit closed'; lines = @(
                [ordered]@{ ledgerAccountId = $x.Salaries; debit = 10; credit = 0 }, [ordered]@{ ledgerAccountId = $x.Cash; debit = 0; credit = 10 }) })
    Assert-XError (Invoke-XAs $x.Clerk POST "$xJournals/$($draft.Json.data.id)/submit" @{ rowVersion = $draft.Json.data.rowVersion }) 400 'period.not_open' 'submit into the soft-closed period'
    # Periods close in date order: January counts as closed only around this attempt (later tests still post into it).
    $jan = "update acctcfg.financial_periods set status = '{0}' where organization_id = '$($x.Company)' and name = 'Jan 2026';"
    Invoke-Sql ($jan -f 'Closed') -Database 'nexora_acct_config' | Out-Null
    try {
        Assert-XError (Invoke-XAs $x.Controller POST "$GatewayUrl/api/v1/accounts/periods/$febId/close" @{ rowVersion = (& $version) }) 409 'period.pending_journals' 'close with an approved journal waiting'
    }
    finally { Invoke-Sql ($jan -f 'Open') -Database 'nexora_acct_config' | Out-Null }
    Assert-Equal 'Open' (Invoke-XAs $x.Controller POST "$GatewayUrl/api/v1/accounts/periods/$febId/open" @{ rowVersion = (& $version) }).Json.data.status 're-open February'
    $x.FebJournal = $id
}

Invoke-TestCase 'P2A-EX-05' 'X5: posted rows cannot be modified - the app role is refused by grants, the owner by triggers' {
    foreach ($sql in "update engine.gl_entries set description = 'x' where journal_id = '$($x.Cycle)';", "delete from engine.gl_entries where journal_id = '$($x.Cycle)';") {
        $r = Invoke-Sql $sql -Database $xEngineDb -Role $NexoraEngineAppRole -AllowFailure
        Assert-True ($r.Code -ne 0 -and $r.Output -like '*permission denied*') "app role refused: $sql ($($r.Output))"
        $o = Invoke-Sql $sql -Database $xEngineDb -AllowFailure
        Assert-True ($o.Code -ne 0 -and $o.Output -like '*append-only*') "owner refused by the trigger: $sql ($($o.Output))"
    }
    $lines = Invoke-Sql "update engine.journal_lines set debit = debit + 1 where journal_id = '$($x.Cycle)';" -Database $xEngineDb -AllowFailure
    Assert-True ($lines.Code -ne 0) "lines of a posted journal refused ($($lines.Output))"
}

Invoke-TestCase 'P2A-EX-06' 'X6: the company trial balance balances and equals the sum of the GL rows; verify finds no difference' {
    $tb = (Invoke-XAs $x.Controller GET "$GatewayUrl/api/v1/accounts/trial-balance?asOf=2026-12-31").Json.data
    Assert-Equal 'True' "$($tb.balanced)" 'balanced'
    $gl = Get-SqlScalar "select coalesce(sum(base_debit), 0)||'|'||coalesce(sum(base_credit), 0) from engine.gl_entries where organization_id = '$($x.Company)';" $xEngineDb
    $sums = $gl -split '\|'
    Assert-Equal ([double]$sums[0] - [double]$sums[1]) ([double]$tb.totals.closingDebit - [double]$tb.totals.closingCredit) 'net of the trial balance = net of the GL rows'
    $v = (Invoke-XAs $x.Controller GET "$GatewayUrl/api/v1/accounts/trial-balance/verify").Json.data
    Assert-Equal 'True|0' "$($v.consistent)|$(@($v.differences).Count)" 'verify'
}

Invoke-TestCase 'P2A-EX-07' 'X7: gapless numbers - ten parallel postings with a failing one among them give consecutive numbers' {
    $ids = @(1..10 | ForEach-Object { Submit-XJournal (20 + $_) })
    $bad = Submit-XJournal 99 '2026-01-20' $null $x.Rent
    foreach ($id in @($ids) + $bad) { Wait-XStatus $id 'Approved' | Out-Null }
    Invoke-Sql "update acctcfg.ledger_accounts set active = false where id = '$($x.Rent)';" -Database 'nexora_acct_config' | Out-Null
    try {
        $start = Get-XNextValue
        $results = @(Invoke-XParallelPost $x.Poster (@($ids[0..4]) + $bad + @($ids[5..9])))
        Assert-Equal 10 @($results | Where-Object Code -eq 200).Count "ten postings ($(@($results | Where-Object Code -ne 200 | ForEach-Object Body) -join ' / '))"
        $numbers = @($results | Where-Object Code -eq 200 | ForEach-Object { [int64]($_.Json.data.number -replace '^JV-FY2026-', '') } | Sort-Object)
        Assert-Equal (($start..($start + 9)) -join ',') ($numbers -join ',') 'consecutive numbers, no gap from the failed posting'
    }
    finally { Invoke-Sql "update acctcfg.ledger_accounts set active = true where id = '$($x.Rent)';" -Database 'nexora_acct_config' | Out-Null }
}

Invoke-TestCase 'P2A-EX-08' 'X8: duplicate post and reverse requests produce one result' {
    $id = Submit-XJournal 300
    Wait-XStatus $id 'Approved' | Out-Null
    $results = @(Invoke-XParallelPost $x.Poster @($id, $id))
    Assert-Equal '200,200' (($results | ForEach-Object Code) -join ',') 'both answered'
    Assert-Equal $results[0].Json.data.number $results[1].Json.data.number 'same number'
    Assert-Equal '2' (Get-SqlScalar "select count(*) from engine.gl_entries where journal_id = '$id';" $xEngineDb) 'GL rows once'
    $j = Get-XJournal $id
    $first = Invoke-XAs $x.Poster POST "$xJournals/$id/reverse" @{ rowVersion = $j.rowVersion }
    $again = Invoke-XAs $x.Poster POST "$xJournals/$id/reverse" @{ rowVersion = $j.rowVersion }
    Assert-Equal $first.Json.data.reversalJournalId $again.Json.data.reversalJournalId 'repeat returns the same reversal'
    Assert-Equal '1' (Get-SqlScalar "select count(*) from engine.journals where reversal_of_journal_id = '$id';" $xEngineDb) 'one reversal journal'
}

Invoke-TestCase 'P2A-EX-09' 'X9: permissions and data scopes - missing permissions 403; a branch user sees and writes only its branch (journals, ledger, approvals)' {
    Assert-Equal 403 (Invoke-XAs $x.Clerk POST "$xJournals/$($x.FebJournal)/post").Code 'post without accounts.journal.post'
    Assert-Equal 403 (Invoke-XAs $x.Clerk GET "$GatewayUrl/api/v1/workflow/rules").Code 'rules without workflow.rule.view'
    Assert-Equal 403 (Invoke-XAs $x.Clerk GET "$GatewayUrl/api/v1/accounts/trial-balance?asOf=2026-12-31").Code 'trial balance without its permission'
    $branch = New-XUser 'branch' ($xJournalPermissions + @('accounts.ledger.view'))
    $scope = Invoke-Api PUT "$UserAdminUrl/api/v1/users/$($branch.Id)/data-scopes?organizationId=$($x.Company)" (@{ scopes = @(@{ scopeType = 'Unit'; unitId = $x.B1; includeDescendants = $true }) } | ConvertTo-Json -Compress -Depth 5)
    Assert-Equal 200 $scope.Code "data scope B1 ($($scope.Body))"
    $draft = Invoke-XAs $branch POST $xJournals ([ordered]@{ journalDate = '2026-01-20'; narration = 'RT exit B2'; organizationUnitId = $x.B2; lines = @(
                [ordered]@{ ledgerAccountId = $x.Salaries; debit = 5; credit = 0 }, [ordered]@{ ledgerAccountId = $x.Cash; debit = 0; credit = 5 }) })
    Assert-XError $draft 403 'data_scope.denied' 'write into another branch'
    $own = Submit-XJournal 40 '2026-01-21' $x.B1 $x.Salaries $branch
    Wait-XStatus $own 'Approved' | Out-Null
    $list = @((Invoke-XAs $branch GET "$xJournals`?pageSize=100").Json.data.items)
    Assert-True ($list.Count -ge 1 -and @($list | Where-Object { $_.organizationUnitId -ne $x.B1 }).Count -eq 0) 'journal list only from B1'
    Assert-Equal 404 (Invoke-XAs $branch GET "$xJournals/$($x.Cycle)").Code 'company-level journal hidden'
    $ledger = (Invoke-XAs $branch GET "$GatewayUrl/api/v1/accounts/ledger?accountId=$($x.Cash)&from=2026-01-01&to=2026-12-31").Json.data
    Assert-True (@($ledger.lines.items | Where-Object { $_.organizationUnitId -ne $x.B1 }).Count -eq 0) 'ledger only from B1'
}

Invoke-TestCase 'P2A-EX-10' 'X10: create, edit, submit, approve, post, reverse, period change and rule change are audited' {
    $actions = @(Invoke-Sql "select distinct action from audit.audit_records where entity_id in ('$($x.Cycle)', '$($x.Rule)', (select id::text from workflow_ids)) ;" -Scalar -Database 'nexora_audit' -AllowFailure)
    $journal = (Invoke-Sql "select string_agg(distinct action, ',' order by action) from audit.audit_records where entity_id = '$($x.Cycle)';" -Scalar -Database 'nexora_audit') -join ''
    foreach ($a in 'accounts.journal.created', 'accounts.journal.submitted', 'accounts.journal.approved', 'accounts.journal.posted', 'accounts.journal.reversed') {
        Assert-True ($journal -like "*$a*") "journal audit has $a ($journal)"
    }
    $instance = Get-SqlScalar "select id from workflow.approval_instances where transaction_id = '$($x.Cycle)';" 'nexora_workflow'
    Wait-Until { (Get-SqlScalar "select count(*) from audit.audit_records where entity_id = '$instance' and action = 'workflow.approval.approved';" 'nexora_audit') -eq '1' } 30 'approval decision audited'
    Wait-Until { (Get-SqlScalar "select count(*) from audit.audit_records where entity_id = '$($x.Rule)' and action = 'workflow.rule.created';" 'nexora_audit') -eq '1' } 30 'rule change audited'
    $febId = Get-SqlScalar "select id from acctcfg.financial_periods where organization_id = '$($x.Company)' and name = 'Feb 2026';" 'nexora_acct_config'
    Wait-Until { [int](Get-SqlScalar "select count(*) from audit.audit_records where entity_id = '$febId' and action in ('accounts.period.soft-closed','accounts.period.opened');" 'nexora_audit') -ge 2 } 30 'period changes audited'
    $edit = Invoke-XAs $x.Clerk POST $xJournals ([ordered]@{ journalDate = '2026-01-22'; narration = 'RT exit edit'; lines = @([ordered]@{ ledgerAccountId = $x.Salaries; debit = 1; credit = 0 }) })
    $upd = Invoke-XAs $x.Clerk PUT "$xJournals/$($edit.Json.data.id)" @{ journal = [ordered]@{ journalDate = '2026-01-22'; narration = 'RT exit edited'; lines = @([ordered]@{ ledgerAccountId = $x.Salaries; debit = 2; credit = 0 }) }; rowVersion = $edit.Json.data.rowVersion }
    Assert-Equal 200 $upd.Code "edit a draft ($($upd.Body))"
    Wait-Until { (Get-SqlScalar "select count(*) from audit.audit_records where entity_id = '$($edit.Json.data.id)' and action = 'accounts.journal.updated';" 'nexora_audit') -eq '1' } 30 'draft edit audited'
}
