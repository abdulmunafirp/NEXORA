<#
.SYNOPSIS
    Workflow runtime tests: approval rules, approvals and segregation of duties (Phase 2A, Sprint 8 C7). Dot-sourced by
    Invoke-RuntimeTests.ps1.

.DESCRIPTION
    WF-00..WF-14 (ApprovalWorkflow.md §2, Phase2A_Sprint8_Plan.md C7): start-up and catalogue, auto-approval without a
    rule and the approval-required setting, rule validation and ambiguity, rule selection (branch before company, amount
    ranges), segregation of duties (initiator, one user one level), role membership checked fresh (no re-login), the
    independence flag, rejection with comment, withdraw, duplicate requests and concurrent decisions, My approvals within
    the data scope, the period close and account deactivation pending checks (Engine PostingStatus) and, with
    -IncludeOutageTests, User Administration and the Engine being unavailable.
    WF-15..WF-17 (next_step 2026-11-24, Phase2A_NextStep_Plan.md C1): System Administrator override (role and branch, not
    segregation of duties) and bulk approval with per-item outcomes.

    Each run creates its own company with two branches, applies the standard chart and creates FY2026 (January Open).

    Author: admin@nexroa.com
    Copyright: (c) 2026 NEXORA
#>

$wfTag = [guid]::NewGuid().ToString('N').Substring(0, 6)
$wf = @{}
$wfJournals = "$GatewayUrl/api/v1/accounts/journals"
$wfRules = "$GatewayUrl/api/v1/workflow/rules"
$wfApprovals = "$GatewayUrl/api/v1/workflow/approvals"
$wfRequestedQueue = 'nexora-workflow.Nexora.Contracts.IntegrationEvents.Workflow.ApprovalRequestedV1'
$wfRequestedExchange = 'Nexora.Contracts.IntegrationEvents.Workflow.ApprovalRequestedV1'
$wfClerkPermissions = @('accounts.journal.view', 'accounts.journal.create', 'accounts.journal.edit', 'accounts.journal.submit', 'accounts.journal.cancel', 'workflow.approval.view', 'workflow.approval.decide')
$wfApproverPermissions = @('accounts.journal.view', 'workflow.approval.view', 'workflow.approval.decide')

function Get-WfScalar([string] $Sql) { Get-SqlScalar $Sql 'nexora_workflow' }

# A user of the test company with its own role (holding the given permissions), a known password and a token.
function New-WfUser([string] $Name, [string[]] $Permissions) {
    $username = "rt.$wfTag.$Name"
    $r = Invoke-Api POST "$UserAdminUrl/api/v1/users" (@{ username = $username; email = "$username@rt.nexora.local"; firstName = 'RT'; lastName = $Name; organizationIds = @($wf.Company); defaultOrganizationId = $wf.Company } | ConvertTo-Json -Compress)
    Assert-Equal 201 $r.Code "create $username ($($r.Body))"
    $id = $r.Json.data.id
    Wait-Until { (Get-SqlScalar "select identity_status from useradmin.users where id = '$id';" 'nexora_useradmin') -eq 'Provisioned' } 30 "provisioning of $username"
    $role = (Invoke-Api POST "$UserAdminUrl/api/v1/roles" (@{ code = "RT_WF_$($wfTag)_$Name".ToUpper(); name = "RT workflow $wfTag $Name" } | ConvertTo-Json -Compress)).Json.data
    Assert-Equal 200 (Invoke-Api PUT "$UserAdminUrl/api/v1/roles/$($role.id)/permissions" (@{ permissionKeys = @($Permissions); rowVersion = $role.rowVersion } | ConvertTo-Json -Compress)).Code "permissions of $Name"
    $user = [pscustomobject]@{ Id = $id; Username = $username; Token = $null; RoleId = $role.id }
    Set-WfRoles $user @($role.id)
    $password = New-PolicyPassword
    Invoke-Sql "update identity.user_credentials set password_hash = '$(New-PasswordHashV3 $password)', must_change_password = false where user_id = '$id';" -Database 'nexora_identity' | Out-Null
    $login = Invoke-Login $username $password
    Assert-Equal 200 $login.Code "login of $username"
    $user.Token = $login.Json.data.accessToken
    return $user
}

function Set-WfRoles($User, [string[]] $RoleIds) {
    Assert-Equal 200 (Invoke-Api PUT "$UserAdminUrl/api/v1/users/$($User.Id)/roles" (@{ organizationId = $wf.Company; roleIds = @($RoleIds) } | ConvertTo-Json -Compress)).Code "roles of $($User.Username)"
}

function Invoke-WfAs($User, [string] $Method, [string] $Url, $Body = $null, [hashtable] $Extra = @{}) {
    $headers = @{ Authorization = "Bearer $($User.Token)" }
    foreach ($k in $Extra.Keys) { $headers[$k] = $Extra[$k] }
    $json = if ($null -eq $Body) { $null } else { $Body | ConvertTo-Json -Compress -Depth 8 }
    Invoke-Api $Method $Url $json $headers -NoAuth
}

function Assert-WfError($Response, [int] $Status, [string] $Code, [string] $What) {
    Assert-Equal $Status $Response.Code "$What status ($($Response.Body))"
    Assert-True (@($Response.Json.errors | ForEach-Object { $_.code }) -contains $Code) "$What error code $Code ($($Response.Body))"
}

function Get-WfAccount([string] $Code) {
    Get-SqlScalar "select id from acctcfg.ledger_accounts where organization_id = '$($wf.Company)' and code = '$Code';" 'nexora_acct_config'
}

# Creates and submits a balanced two-line journal (salaries / cash) and returns its id.
function Submit-WfJournal([decimal] $Amount, [string] $Unit = $null, $User = $wf.Clerk, [string] $Date = '2026-01-15') {
    $body = [ordered]@{ journalDate = $Date; narration = "RT workflow $wfTag $Amount"; lines = @(
            [ordered]@{ ledgerAccountId = $wf.Salaries; debit = $Amount; credit = 0; description = 'RT' },
            [ordered]@{ ledgerAccountId = $wf.Cash; debit = 0; credit = $Amount; description = 'RT' }) }
    if ($Unit) { $body.organizationUnitId = $Unit }
    $draft = Invoke-WfAs $User POST $wfJournals $body
    Assert-Equal 201 $draft.Code "create draft ($($draft.Body))"
    $submit = Invoke-WfAs $User POST "$wfJournals/$($draft.Json.data.id)/submit" @{ rowVersion = $draft.Json.data.rowVersion }
    Assert-Equal 200 $submit.Code "submit ($($submit.Body))"
    return $draft.Json.data.id
}

function Wait-WfJournal([string] $JournalId, [string] $Status, $User = $wf.Clerk) {
    Wait-Until { (Invoke-WfAs $User GET "$wfJournals/$JournalId").Json.data.status -eq $Status } 30 "journal $JournalId $Status"
    return (Invoke-WfAs $User GET "$wfJournals/$JournalId").Json.data
}

function Get-WfInstanceId([string] $JournalId) {
    Wait-Until { [bool](Get-WfScalar "select id from workflow.approval_instances where transaction_id = '$JournalId' order by created_at desc limit 1;") } 30 "approval instance of $JournalId"
    Get-WfScalar "select id from workflow.approval_instances where transaction_id = '$JournalId' order by created_at desc limit 1;"
}

function Get-WfRowVersion([string] $InstanceId) { Get-WfScalar "select xmin from workflow.approval_instances where id = '$InstanceId';" }

function Invoke-WfDecision($User, [string] $JournalId, [string] $Decision, [string] $Comment = $null) {
    $instance = Get-WfInstanceId $JournalId
    Invoke-WfAs $User POST "$wfApprovals/$instance/$Decision" @{ comment = $Comment; rowVersion = [int64](Get-WfRowVersion $instance) }
}

function New-WfRule([string] $Name, [object[]] $Levels, [decimal] $From = 0, $To = $null, [string] $Unit = $null, [bool] $Independent = $true, [int] $Priority = 100, [string] $Type = 'accounts.journal') {
    # A [string] parameter turns $null into '': send a JSON null for a company-wide rule.
    $unitId = if ($Unit) { $Unit } else { $null }
    $body = [ordered]@{ transactionType = $Type; name = "$Name $wfTag"; organizationUnitId = $unitId; amountFrom = $From; amountTo = $To
        requireIndependentApprover = $Independent; priority = $Priority; levels = @($Levels) }
    Invoke-WfAs $wf.Config POST $wfRules $body
}

function WfLevel([int] $Level, [string] $RoleId) { [ordered]@{ level = $Level; approverRoleId = $RoleId } }

# ---- Set-up: company, branches, chart, year, users -------------------------------------------------------------
$wfTypes = @{}
foreach ($t in (Invoke-Api GET "$UserAdminUrl/api/v1/organization-unit-types").Json.data) { $wfTypes[$t.code] = $t.id }
$wfEnterprise = Get-SqlScalar "select id from useradmin.organization_units where parent_id is null;" 'nexora_useradmin'
$wfCreated = Invoke-Api POST "$UserAdminUrl/api/v1/organizations" (@{ typeId = $wfTypes['COMPANY']; parentId = $wfEnterprise; code = "RT-WF-$wfTag"; name = "RT workflow $wfTag"; baseCurrencyCode = 'USD' } | ConvertTo-Json -Compress)
$wf.Company = $wfCreated.Json.data.id
foreach ($b in 'B1', 'B2') {
    $wf[$b] = (Invoke-Api POST "$UserAdminUrl/api/v1/organizations" (@{ typeId = $wfTypes['BRANCH']; parentId = $wf.Company; code = "RT-WF-$wfTag-$b"; name = "RT workflow branch $b" } | ConvertTo-Json -Compress)).Json.data.id
}

Write-Host "`n[WF] Workflow (approvals)" -ForegroundColor Cyan

Invoke-TestCase 'WF-00' 'Set-up: company with two branches, chart, FY2026; configurator, clerks and approvers with their own roles' {
    Assert-True ([bool]$wf.Company -and [bool]$wf.B1 -and [bool]$wf.B2) "company and branches created ($($wfCreated.Body))"
    $wf.Config = New-WfUser 'config' @('workflow.rule.view', 'workflow.rule.configure', 'config.setting.view', 'config.setting.configure', 'accounts.coa.view', 'accounts.coa.deactivate',
        'accounts.coa.apply-template', 'accounts.year.view', 'accounts.year.create', 'accounts.period.open', 'accounts.period.close')
    Assert-Equal 200 (Invoke-WfAs $wf.Config POST "$GatewayUrl/api/v1/accounts/chart/apply-template" @{ templateCode = 'STANDARD-IFRS' }).Code 'chart applied'
    Assert-Equal 201 (Invoke-WfAs $wf.Config POST "$GatewayUrl/api/v1/accounts/years" @{ code = 'FY2026'; startDate = '2026-01-01' }).Code 'FY2026 created'
    $wf.Cash = Get-WfAccount '1111'; $wf.Salaries = Get-WfAccount '6100'
    $wf.Clerk = New-WfUser 'clerk' $wfClerkPermissions
    $wf.Clerk2 = New-WfUser 'clerk2' $wfClerkPermissions
    $wf.A = New-WfUser 'appra' $wfApproverPermissions
    $wf.B = New-WfUser 'apprb' $wfApproverPermissions
}

Invoke-TestCase 'WF-01' 'Workflow starts: tables and partial indexes in schema workflow; four workflow permissions registered by nexora-workflow' {
    Assert-Equal 'approval_instances,approval_rule_levels,approval_rules,approval_steps,organizations,processed_integration_events' ((Invoke-Sql "select table_name from information_schema.tables where table_schema = 'workflow' order by table_name;" -Scalar -Database 'nexora_workflow') -join ',') 'workflow tables'
    Assert-Equal '3' (Get-WfScalar "select count(*) from pg_indexes where schemaname = 'workflow' and indexname in ('ix_approval_rules_selection','ix_approval_instances_pending','ux_approval_steps_instance_user');") 'partial indexes'
    Wait-Until { (Get-SqlScalar "select string_agg(key, ',' order by key) from useradmin.permissions where owner_service = 'nexora-workflow' and active;" 'nexora_useradmin') -eq 'workflow.approval.decide,workflow.approval.view,workflow.rule.configure,workflow.rule.view' } 60 'workflow permissions registered'
}

Invoke-TestCase 'WF-02' 'No rule and approval not required: the journal is approved automatically and an AutoApproved instance is stored for the trail' {
    $id = Submit-WfJournal 100
    $j = Wait-WfJournal $id 'Approved'
    Assert-Equal 'system:workflow' @($j.history)[-1].changedBy 'approved by the Workflow answer'
    Assert-Equal 'AutoApproved||1' (Get-WfScalar "select status||'|'||coalesce(rule_id::text,'')||'|'||current_level from workflow.approval_instances where transaction_id = '$id';") 'AutoApproved instance without a rule'
    Wait-Until { (Get-SqlScalar "select count(*) from audit.audit_records where action = 'workflow.approval.auto-approved' and new_values->>'transactionId' = '$id';" 'nexora_audit') -eq '1' } 30 'auto-approval audited'
}

Invoke-TestCase 'WF-03' 'approval-required true and no rule: the journal is rejected with workflow.no_rule; back to false afterwards' {
    $set = Invoke-WfAs $wf.Config PUT "$ConfigUrl/api/v1/settings/accounts.journal.approval-required" @{ scope = 'Organization'; value = $true }
    Assert-Equal 200 $set.Code "approval required for the company ($($set.Body))"
    try {
        $id = Submit-WfJournal 150
        $j = Wait-WfJournal $id 'Rejected'
        Assert-True ($j.rejectionComment -like 'No approval rule applies*') "rejection comment ($($j.rejectionComment))"
        Wait-Until { (Get-SqlScalar "select new_values->>'reasonCode' from audit.audit_records where action = 'accounts.journal.rejected' and entity_id = '$id';" 'nexora_audit') -eq 'workflow.no_rule' } 30 'rejection audited with the reason code'
    }
    finally { Invoke-WfAs $wf.Config DELETE "$ConfigUrl/api/v1/settings/accounts.journal.approval-required?scope=Organization" | Out-Null }
}

Invoke-TestCase 'WF-04' 'Rules: validation (type, levels, roles, amounts, branch), create audited, overlapping rule with the same priority 409, deactivate / reactivate' {
    Assert-WfError (New-WfRule 'bad type' @(WfLevel 1 $wf.A.RoleId) -Type 'purchase.order') 400 'workflow.rule_invalid' 'unknown transaction type'
    Assert-WfError (New-WfRule 'gap' @((WfLevel 1 $wf.A.RoleId), (WfLevel 3 $wf.B.RoleId))) 400 'workflow.rule_invalid' 'levels with a gap'
    Assert-WfError (New-WfRule 'no role' @(WfLevel 1 ([guid]::NewGuid().ToString()))) 400 'workflow.role_unknown' 'unknown role'
    Assert-WfError (New-WfRule 'range' @(WfLevel 1 $wf.A.RoleId) -From 500 -To 100) 400 'workflow.rule_invalid' 'upper bound below the lower bound'
    Assert-WfError (New-WfRule 'foreign branch' @(WfLevel 1 $wf.A.RoleId) -Unit $wfEnterprise) 400 'workflow.unit_invalid' 'branch outside the company'
    $r1 = New-WfRule 'R1 small' @(WfLevel 1 $wf.A.RoleId) -From 0 -To 1000
    Assert-Equal 201 $r1.Code "R1 ($($r1.Body))"
    $wf.R1 = $r1.Json.data.id
    Assert-Equal "1|$($wf.A.RoleId)|1" "$(@($r1.Json.data.levels).Count)|$(@($r1.Json.data.levels)[0].approverRoleId)|$(@($r1.Json.data.levels)[0].activeHolders)" 'one level, its role has one holder'
    Assert-WfError (New-WfRule 'R1 twin' @(WfLevel 1 $wf.B.RoleId) -From 500 -To 2000) 409 'workflow.rule_ambiguous' 'overlapping range, same unit and priority'
    foreach ($spec in @(@('R2', 'R2 large', @((WfLevel 1 $wf.A.RoleId), (WfLevel 2 $wf.B.RoleId)), 1000, $null, $true), @('R3', 'R3 branch', @(WfLevel 1 $wf.B.RoleId), 0, $wf.B1, $true),
            @('R4', 'R4 small company', @(WfLevel 1 $wf.Clerk.RoleId), 0, $wf.B2, $false))) {
        $r = New-WfRule $spec[1] $spec[2] -From $spec[3] -Unit $spec[4] -Independent $spec[5]
        Assert-Equal 201 $r.Code "$($spec[0]) ($($r.Body))"
        $wf[$spec[0]] = $r.Json.data.id
    }
    $rule = (Invoke-WfAs $wf.Config GET "$wfRules/$($wf.R1)").Json.data
    $off = Invoke-WfAs $wf.Config POST "$wfRules/$($wf.R1)/deactivate" @{ rowVersion = $rule.rowVersion }
    Assert-Equal 'False' "$($off.Json.data.active)" "deactivated ($($off.Body))"
    $on = Invoke-WfAs $wf.Config POST "$wfRules/$($wf.R1)/reactivate" @{ rowVersion = $off.Json.data.rowVersion }
    Assert-Equal 'True' "$($on.Json.data.active)" "reactivated ($($on.Body))"
    Wait-Until { ((Invoke-Sql "select action from audit.audit_records where entity_id = '$($wf.R1)' order by sequence_number;" -Scalar -Database 'nexora_audit') -join ',') -eq 'workflow.rule.created,workflow.rule.deactivated,workflow.rule.reactivated' } 30 'rule changes audited'
}

Invoke-TestCase 'WF-05' 'Rule selection: amount ranges pick R1 / R2, a branch rule beats the company rules; the journal waits Under approval' {
    $wf.J1 = Submit-WfJournal 100
    $wf.J2 = Submit-WfJournal 100 $wf.B1
    $wf.J3 = Submit-WfJournal 5000
    foreach ($pair in @(@($wf.J1, $wf.R1, 1), @($wf.J2, $wf.R3, 1), @($wf.J3, $wf.R2, 2))) {
        $j = Wait-WfJournal $pair[0] 'UnderApproval'
        Assert-Equal "$($pair[1])|Pending" (Get-WfScalar "select rule_id||'|'||status from workflow.approval_instances where transaction_id = '$($pair[0])';") "rule of journal $($j.draftNumber)"
        Assert-True (@($j.history)[-1].comment -like "Approval started ($($pair[2]) level*") "history comment ($(@($j.history)[-1].comment))"
    }
}

Invoke-TestCase 'WF-06' 'Decisions: the initiator cannot decide (403), a user without the level role cannot (403); after the role is granted it works without a new login' {
    Assert-WfError (Invoke-WfDecision $wf.Clerk $wf.J1 'approve') 403 'workflow.initiator_cannot_decide' 'initiator approves own journal'
    Assert-WfError (Invoke-WfDecision $wf.B $wf.J1 'approve') 403 'workflow.not_approver' 'approver without the level role'
    Set-WfRoles $wf.B @($wf.B.RoleId, $wf.A.RoleId)
    $ok = Invoke-WfDecision $wf.B $wf.J1 'approve' 'fine'
    Assert-Equal 200 $ok.Code "approve after the role grant ($($ok.Body))"
    Assert-Equal 'Approved' $ok.Json.data.status 'single-level rule completed'
    $j = Wait-WfJournal $wf.J1 'Approved'
    Assert-Equal $wf.B.Id (Get-SqlScalar "select array_to_string(approved_by_user_ids, ',') from engine.journals where id = '$($wf.J1)';" 'nexora_acct_engine') 'approver stored on the journal'
    Wait-Until { (Get-SqlScalar "select count(*) from audit.audit_records where action = 'workflow.approval.approved' and entity_id = '$(Get-WfInstanceId $wf.J1)';" 'nexora_audit') -eq '1' } 30 'decision audited'
}

Invoke-TestCase 'WF-07' 'Two levels: different users must approve; the level-1 approver deciding level 2 gets 403 workflow.already_decided' {
    $l1 = Invoke-WfDecision $wf.A $wf.J3 'approve'
    Assert-Equal '200|Pending|2' "$($l1.Code)|$($l1.Json.data.status)|$($l1.Json.data.currentLevel)" "level 1 approved ($($l1.Body))"
    Set-WfRoles $wf.A @($wf.A.RoleId, $wf.B.RoleId)
    Assert-WfError (Invoke-WfDecision $wf.A $wf.J3 'approve') 403 'workflow.already_decided' 'same user on level 2'
    Assert-Equal 'UnderApproval' (Invoke-WfAs $wf.Clerk GET "$wfJournals/$($wf.J3)").Json.data.status 'journal still waits'
    Assert-Equal 200 (Invoke-WfDecision $wf.B $wf.J3 'approve').Code 'level 2 by another user'
    Wait-WfJournal $wf.J3 'Approved' | Out-Null
    Assert-Equal "$($wf.A.Id),$($wf.B.Id)|true" (Get-SqlScalar "select array_to_string(approved_by_user_ids, ',')||'|'||independent_approval_required from engine.journals where id = '$($wf.J3)';" 'nexora_acct_engine') 'approvers level by level, independence flag'
}

Invoke-TestCase 'WF-08' 'Independence off (R4, branch B2): the initiator holding the level role may approve the own journal' {
    $id = Submit-WfJournal 80 $wf.B2
    Wait-WfJournal $id 'UnderApproval' | Out-Null
    $r = Invoke-WfDecision $wf.Clerk $id 'approve'
    Assert-Equal 200 $r.Code "initiator approves ($($r.Body))"
    Assert-Equal 'f' (Get-SqlScalar "select independent_approval_required from engine.journals where id = '$id';" 'nexora_acct_engine') 'not independent'
    Wait-WfJournal $id 'Approved' | Out-Null
}

Invoke-TestCase 'WF-09' 'Reject: a comment of 5-1000 characters is required (400); the journal becomes Rejected with the comment' {
    Assert-WfError (Invoke-WfDecision $wf.B $wf.J2 'reject') 400 'workflow.comment_required' 'reject without a comment'
    Assert-WfError (Invoke-WfDecision $wf.B $wf.J2 'reject' 'no') 400 'workflow.comment_required' 'comment too short'
    $r = Invoke-WfDecision $wf.B $wf.J2 'reject' 'Wrong cost centre, please correct.'
    Assert-Equal 'Rejected' $r.Json.data.status "rejected ($($r.Body))"
    $j = Wait-WfJournal $wf.J2 'Rejected'
    Assert-Equal 'Wrong cost centre, please correct.' $j.rejectionComment 'comment on the journal'
    Wait-Until { (Get-SqlScalar "select count(*) from audit.audit_records where action = 'workflow.approval.rejected' and entity_id = '$(Get-WfInstanceId $wf.J2)';" 'nexora_audit') -eq '1' } 30 'rejection audited'
}

Invoke-TestCase 'WF-10' 'Withdraw: only the initiator (403 journal.not_initiator); journal back to Draft, instance Withdrawn; a decision afterwards 409' {
    $id = Submit-WfJournal 200
    $j = Wait-WfJournal $id 'UnderApproval'
    Assert-WfError (Invoke-WfAs $wf.Clerk2 POST "$wfJournals/$id/withdraw" @{ rowVersion = $j.rowVersion }) 403 'journal.not_initiator' 'another clerk withdraws'
    $w = Invoke-WfAs $wf.Clerk POST "$wfJournals/$id/withdraw" @{ rowVersion = $j.rowVersion }
    Assert-Equal 'Draft' $w.Json.data.status "withdrawn ($($w.Body))"
    Wait-Until { (Get-WfScalar "select status from workflow.approval_instances where transaction_id = '$id';") -eq 'Withdrawn' } 30 'instance withdrawn'
    Assert-WfError (Invoke-WfDecision $wf.A $id 'approve') 409 'workflow.not_pending' 'approve a withdrawn approval'
    Assert-Equal 'Draft' (Invoke-WfAs $wf.Clerk GET "$wfJournals/$id").Json.data.status 'journal stays Draft'
}

Invoke-TestCase 'WF-11' 'Duplicate ApprovalRequestedV1 creates one instance; two simultaneous approvals of one level: one succeeds, one 409' {
    $capture = "rt-capture-wf-$wfTag"
    New-CaptureQueue $capture $wfRequestedExchange
    try {
        $id = Submit-WfJournal 300
        Wait-WfJournal $id 'UnderApproval' | Out-Null
        $message = $null
        Wait-Until { $script:wfMsg = @(Get-CapturedMessages $capture | Where-Object { $_.Text -like "*$id*" }) | Select-Object -First 1; $null -ne $script:wfMsg } 20 'request captured'
        Send-ToEventQueue $script:wfMsg ([guid]::NewGuid().ToString()) $null $wfRequestedQueue
        Start-Sleep -Seconds 3
        Assert-Equal '1' (Get-WfScalar "select count(*) from workflow.approval_instances where transaction_id = '$id';") 'one instance for the submission'
    }
    finally { Remove-CaptureQueue $capture }
    $instance = Get-WfInstanceId $id
    $version = [int64](Get-WfRowVersion $instance)
    Add-Type -AssemblyName System.Net.Http
    $client = New-Object System.Net.Http.HttpClient
    try {
        $tasks = foreach ($user in $wf.A, $wf.B) {
            $request = New-Object System.Net.Http.HttpRequestMessage ([System.Net.Http.HttpMethod]::Post), "$wfApprovals/$instance/approve"
            $request.Headers.Authorization = New-Object System.Net.Http.Headers.AuthenticationHeaderValue 'Bearer', $user.Token
            $request.Content = New-Object System.Net.Http.StringContent ((@{ comment = 'race'; rowVersion = $version } | ConvertTo-Json -Compress)), ([Text.Encoding]::UTF8), 'application/json'
            $client.SendAsync($request)
        }
        [System.Threading.Tasks.Task]::WaitAll([System.Threading.Tasks.Task[]]@($tasks))
        $codes = @($tasks | ForEach-Object { [int]$_.Result.StatusCode } | Sort-Object)
        Assert-Equal '200,409' ($codes -join ',') 'one approval wins, the other conflicts'
    }
    finally { $client.Dispose() }
    Wait-WfJournal $id 'Approved' | Out-Null
    Assert-Equal '1' (Get-WfScalar "select count(*) from workflow.approval_steps where instance_id = '$instance';") 'one step stored'
}

Invoke-TestCase 'WF-12' 'My approvals: only items the caller may decide now, within the data scope; history lists own decisions' {
    $wf.J7 = Submit-WfJournal 120 $wf.B1
    Wait-WfJournal $wf.J7 'UnderApproval' | Out-Null
    $instance = Get-WfInstanceId $wf.J7
    $mine = { param($User) @((Invoke-WfAs $User GET "$wfApprovals/mine?pageSize=100").Json.data.items | ForEach-Object id) }
    Assert-True ((& $mine $wf.B) -contains $instance) 'holder of the B1 rule role sees it'
    $item = @((Invoke-WfAs $wf.B GET "$wfApprovals/mine?pageSize=100").Json.data.items | Where-Object id -eq $instance)[0]
    Assert-Equal (Get-SqlScalar "select display_name from useradmin.users where id = '$($wf.Clerk.Id)';" 'nexora_useradmin') $item.initiatorName 'submitter name from User Administration'
    Assert-True (-not ((& $mine $wf.Clerk) -contains $instance)) 'initiator does not see it'
    $scoped = New-WfUser 'scoped' $wfApproverPermissions
    Set-WfRoles $scoped @($scoped.RoleId, $wf.B.RoleId)
    $scope = Invoke-Api PUT "$UserAdminUrl/api/v1/users/$($scoped.Id)/data-scopes?organizationId=$($wf.Company)" (@{ scopes = @(@{ scopeType = 'Unit'; unitId = $wf.B2; includeDescendants = $true }) } | ConvertTo-Json -Compress -Depth 5)
    Assert-Equal 200 $scope.Code "data scope B2 ($($scope.Body))"
    $wf.Scoped = $scoped
    Assert-True (-not ((& $mine $scoped) -contains $instance)) 'role holder outside the branch does not see it'
    Assert-Equal 404 (Invoke-WfDecision $scoped $wf.J7 'approve').Code 'and cannot decide it'
    $history = @((Invoke-WfAs $wf.B GET "$wfApprovals/history?pageSize=100").Json.data.items | ForEach-Object id)
    Assert-True ($history -contains (Get-WfInstanceId $wf.J1)) 'own decision in the history'
    $trail = @((Invoke-WfAs $wf.Clerk GET "$wfApprovals/by-transaction/accounts.journal/$($wf.J3)").Json.data)
    Assert-Equal '1|2|Approved' "$($trail.Count)|$(@($trail[0].steps).Count)|$($trail[0].status)" 'approval trail of J3'
}

Invoke-TestCase 'WF-13' 'Pending checks (Engine PostingStatus): closing January with pending journals 409 period.pending_journals; deactivating a used account 409 coa.account_in_use' {
    $periodId = Get-SqlScalar "select id from acctcfg.financial_periods where organization_id = '$($wf.Company)' and name = 'Jan 2026';" 'nexora_acct_config'
    $version = { [int64](Get-SqlScalar "select xmin from acctcfg.financial_periods where id = '$periodId';" 'nexora_acct_config') }
    Assert-Equal 'SoftClosed' (Invoke-WfAs $wf.Config POST "$GatewayUrl/api/v1/accounts/periods/$periodId/soft-close" @{ rowVersion = (& $version) }).Json.data.status 'soft-close January'
    try {
        $close = Invoke-WfAs $wf.Config POST "$GatewayUrl/api/v1/accounts/periods/$periodId/close" @{ rowVersion = (& $version) }
        Assert-WfError $close 409 'period.pending_journals' 'close with pending journals'
        Assert-True ($close.Body -match 'under approval [1-9]') "counts in the message ($($close.Body))"
    }
    finally { Invoke-WfAs $wf.Config POST "$GatewayUrl/api/v1/accounts/periods/$periodId/open" @{ rowVersion = (& $version) } | Out-Null }
    $account = (Invoke-WfAs $wf.Config GET "$GatewayUrl/api/v1/accounts/chart/accounts/$($wf.Salaries)").Json.data
    Assert-WfError (Invoke-WfAs $wf.Config POST "$GatewayUrl/api/v1/accounts/chart/accounts/$($wf.Salaries)/deactivate" @{ rowVersion = $account.rowVersion }) 409 'coa.account_in_use' 'deactivate an account of pending journals'
}

Invoke-TestCase 'WF-15' 'System Administrator (next_step 2026-11-24): decides without the level role (override step, audited), still blocked on the own journal and on a second level' {
    $sysRole = Get-SqlScalar "select id from useradmin.roles where code = 'SYSTEM_ADMINISTRATOR';" 'nexora_useradmin'
    $wf.Admin = New-WfUser 'sysadm' @('workflow.approval.view')
    Set-WfRoles $wf.Admin @($sysRole)
    $own = Submit-WfJournal 90 $null $wf.Admin
    Wait-WfJournal $own 'UnderApproval' $wf.Admin | Out-Null
    Assert-WfError (Invoke-WfDecision $wf.Admin $own 'approve') 403 'workflow.initiator_cannot_decide' 'System Administrator approves the own journal'
    $two = Submit-WfJournal 4000
    Wait-WfJournal $two 'UnderApproval' | Out-Null
    $instance = Get-WfInstanceId $two
    Assert-True (@((Invoke-WfAs $wf.Admin GET "$wfApprovals/mine?pageSize=100").Json.data.items | ForEach-Object id) -contains $instance) 'listed in My approvals without the level role'
    $l1 = Invoke-WfDecision $wf.Admin $two 'approve' 'admin override'
    Assert-Equal '200|Pending|2' "$($l1.Code)|$($l1.Json.data.status)|$($l1.Json.data.currentLevel)" "level 1 by the System Administrator ($($l1.Body))"
    Assert-Equal 'True' "$(@($l1.Json.data.steps)[0].override)" 'step marked as override in the answer'
    Assert-Equal 't' (Get-WfScalar "select system_override from workflow.approval_steps where instance_id = '$instance' and level = 1;") 'override stored'
    Assert-WfError (Invoke-WfDecision $wf.Admin $two 'approve') 403 'workflow.already_decided' 'System Administrator on level 2 as well'
    Wait-Until { (Get-SqlScalar "select new_values->>'override' from audit.audit_records where action = 'workflow.approval.approved' and entity_id = '$instance';" 'nexora_audit') -eq 'true' } 30 'override audited'
    Assert-Equal 'f' (Get-WfScalar "select system_override from workflow.approval_steps where instance_id = '$(Get-WfInstanceId $wf.J3)' and level = 1;") 'ordinary decisions are not overrides'
}

Invoke-TestCase 'WF-16' 'System Administrator limited to branch B2 by data scope still sees and decides a B1 approval; an ordinary role holder limited to B2 still cannot' {
  try {
    $scope = Invoke-Api PUT "$UserAdminUrl/api/v1/users/$($wf.Admin.Id)/data-scopes?organizationId=$($wf.Company)" (@{ scopes = @(@{ scopeType = 'Unit'; unitId = $wf.B2; includeDescendants = $true }) } | ConvertTo-Json -Compress -Depth 5)
    Assert-Equal 200 $scope.Code "data scope B2 for the System Administrator ($($scope.Body))"
    $id = Submit-WfJournal 110 $wf.B1
    Wait-WfJournal $id 'UnderApproval' | Out-Null
    $instance = Get-WfInstanceId $id
    Wait-Until { @((Invoke-WfAs $wf.Admin GET "$wfApprovals/mine?pageSize=100").Json.data.items | ForEach-Object id) -contains $instance } 30 'B1 approval listed for the B2-scoped System Administrator'
    Assert-Equal 200 (Invoke-WfAs $wf.Admin GET "$wfApprovals/$instance").Code 'details readable'
    $ok = Invoke-WfDecision $wf.Admin $id 'approve'
    Assert-Equal '200|Approved' "$($ok.Code)|$($ok.Json.data.status)" "approved outside the data scope ($($ok.Body))"
    Wait-WfJournal $id 'Approved' | Out-Null
    $plain = Submit-WfJournal 115 $wf.B1
    Wait-WfJournal $plain 'UnderApproval' | Out-Null
    Assert-Equal 404 (Invoke-WfDecision $wf.Scoped $plain 'approve').Code 'ordinary B2-scoped role holder still cannot decide B1'
    $wf.PlainB1 = $plain
  }
  finally {
    # The System Administrator test user must not stay a holder: "last System Administrator" counts holders system-wide (AZ-07 / AZ-14).
    if ($wf.Admin) { Set-WfRoles $wf.Admin @($wf.Admin.RoleId) }
  }
}

Invoke-TestCase 'WF-17' 'Bulk approval: per-item outcomes (approved, not approver, already decided, stale version, unknown), one step and one audit record per approval; validation 400' {
    $appr = New-WfUser 'bulk' $wfApproverPermissions
    Set-WfRoles $appr @($appr.RoleId, $wf.A.RoleId)
    $ja = Submit-WfJournal 101; $jb = Submit-WfJournal 102; $jc = Submit-WfJournal 103
    foreach ($j in $ja, $jb, $jc) { Wait-WfJournal $j 'UnderApproval' | Out-Null }
    $ia = Get-WfInstanceId $ja; $ib = Get-WfInstanceId $jb; $ic = Get-WfInstanceId $jc
    $done = Get-WfInstanceId $wf.J1
    $unknown = [guid]::NewGuid().ToString()
    $items = @(
        @{ instanceId = $ia; rowVersion = [int64](Get-WfRowVersion $ia) },
        @{ instanceId = $ib; rowVersion = [int64](Get-WfRowVersion $ib) },
        @{ instanceId = $ic; rowVersion = 1 },
        @{ instanceId = (Get-WfInstanceId $wf.PlainB1); rowVersion = [int64](Get-WfRowVersion (Get-WfInstanceId $wf.PlainB1)) },
        @{ instanceId = $done; rowVersion = [int64](Get-WfRowVersion $done) },
        @{ instanceId = $unknown; rowVersion = 1 })
    $r = Invoke-WfAs $appr POST "$wfApprovals/bulk-approve" @{ items = $items; comment = 'bulk ok' }
    Assert-Equal 200 $r.Code "bulk approve ($($r.Body))"
    Assert-Equal '6|2|4' "$($r.Json.data.requested)|$($r.Json.data.approvedCount)|$($r.Json.data.failedCount)" 'counts'
    $codes = @{}
    foreach ($o in $r.Json.data.items) { $codes[$o.instanceId] = if ($o.approved) { "ok:$($o.status)" } else { $o.code } }
    Assert-Equal 'ok:Approved|ok:Approved|concurrency_conflict|workflow.not_approver|workflow.not_pending|not_found' "$($codes[$ia])|$($codes[$ib])|$($codes[$ic])|$($codes[(Get-WfInstanceId $wf.PlainB1)])|$($codes[$done])|$($codes[$unknown])" 'outcome per item'
    foreach ($j in $ja, $jb) { Wait-WfJournal $j 'Approved' | Out-Null }
    Assert-Equal 'UnderApproval' (Invoke-WfAs $wf.Clerk GET "$wfJournals/$jc").Json.data.status 'stale item untouched'
    Assert-Equal '1|1' "$(Get-WfScalar "select count(*) from workflow.approval_steps where instance_id = '$ia';")|$(Get-WfScalar "select count(*) from workflow.approval_steps where instance_id = '$ib';")" 'one step per approved item'
    Wait-Until { (Get-SqlScalar "select count(*) from audit.audit_records where action = 'workflow.approval.approved' and entity_id in ('$ia','$ib');" 'nexora_audit') -eq '2' } 30 'one audit record per approval'
    $again = Invoke-WfAs $appr POST "$wfApprovals/bulk-approve" @{ items = @(@{ instanceId = $ia; rowVersion = [int64](Get-WfRowVersion $ia) }) }
    Assert-Equal 'False|workflow.not_pending' "$(@($again.Json.data.items)[0].approved)|$(@($again.Json.data.items)[0].code)" 'no second approval of the same item'
    Assert-Equal '1' (Get-WfScalar "select count(*) from workflow.approval_steps where instance_id = '$ia';") 'still one step'
    Assert-WfError (Invoke-WfAs $appr POST "$wfApprovals/bulk-approve" @{ items = @() }) 400 'workflow.bulk_invalid' 'empty request'
    Assert-WfError (Invoke-WfAs $appr POST "$wfApprovals/bulk-approve" @{ items = @(@{ instanceId = $ic; rowVersion = 1 }, @{ instanceId = $ic; rowVersion = 1 }) }) 400 'workflow.bulk_invalid' 'duplicate item'
    Assert-Equal 403 (Invoke-WfAs $wf.Config POST "$wfApprovals/bulk-approve" @{ items = @(@{ instanceId = $ic; rowVersion = 1 }) }).Code 'without workflow.approval.decide'
}

if ($IncludeOutageTests) {
    Invoke-TestCase 'WF-14' 'Outage: User Administration down -> a decision answers 503 and nothing changes; Engine down -> a period close answers 503' {
        Assert-Equal 200 (Invoke-WfAs $wf.B GET "$wfApprovals/mine").Code 'warm the permission cache'
        $uaStopped = $false
        try {
            Stop-TestService $script:userAdmin
            $uaStopped = $true
            Wait-Until { -not (Test-NexoraPortInUse 7122) } 30 'User Administration stopped'
            $r = Invoke-WfDecision $wf.B $wf.J7 'approve'
            Assert-Equal 503 $r.Code "decision while User Administration is down ($($r.Body))"
            Assert-Equal 'Pending' (Get-WfScalar "select status from workflow.approval_instances where transaction_id = '$($wf.J7)';") 'instance unchanged'
        }
        finally {
            if ($uaStopped) {
                $script:userAdmin = Start-TestService 'useradmin' (Join-Path $NexoraApiRoot 'src\Services\UserAdmin\Nexora.UserAdmin.Api') 7121 $testRetries
                Wait-Until { (Invoke-Api GET "$UserAdminUrl/health/ready" -NoAuth).Code -eq 200 } 90 'User Administration readiness after restart'
            }
        }
        $engineStopped = $false
        $periodId = Get-SqlScalar "select id from acctcfg.financial_periods where organization_id = '$($wf.Company)' and name = 'Jan 2026';" 'nexora_acct_config'
        $version = { [int64](Get-SqlScalar "select xmin from acctcfg.financial_periods where id = '$periodId';" 'nexora_acct_config') }
        Invoke-WfAs $wf.Config POST "$GatewayUrl/api/v1/accounts/periods/$periodId/soft-close" @{ rowVersion = (& $version) } | Out-Null
        try {
            Stop-TestService $script:engineService
            $engineStopped = $true
            Wait-Until { -not (Test-NexoraPortInUse 7162) } 30 'Engine stopped'
            Assert-WfError (Invoke-WfAs $wf.Config POST "$GatewayUrl/api/v1/accounts/periods/$periodId/close" @{ rowVersion = (& $version) }) 503 'dependency_unavailable' 'close while the Engine is down'
            Assert-Equal 'SoftClosed' (Get-SqlScalar "select status from acctcfg.financial_periods where id = '$periodId';" 'nexora_acct_config') 'period stays SoftClosed'
        }
        finally {
            if ($engineStopped) {
                $script:engineService = Start-TestService 'engine' (Join-Path $NexoraApiRoot 'src\Services\AccountingEngine\Nexora.AccountingEngine.Api') 7161 $testRetries
                Wait-Until { (Invoke-Api GET "$EngineUrl/health/ready" -NoAuth).Code -eq 200 } 90 'Engine readiness after restart'
            }
            Invoke-WfAs $wf.Config POST "$GatewayUrl/api/v1/accounts/periods/$periodId/open" @{ rowVersion = (& $version) } | Out-Null
        }
    }
}
