<#
.SYNOPSIS
    Notification runtime tests (Phase 3 C7, Notifications.md). Dot-sourced by Invoke-RuntimeTests.ps1.

.DESCRIPTION
    NT-00..NT-14: catalogue and seed, contacts projection and backfill, User Administration UserDirectory (service token
    only), approval notifications (level holders, submitter and earlier deciders excluded, completion / rejection to the
    submitter, nothing for auto-approval), posting exceptions (permission holders, coalescing, discards ignored),
    NotificationRequestedV1 (user ids, permission, idempotency, malformed request dead-lettered), email preferences and the
    mandatory type, the company email switch and missing addresses, the inbox (own rows, current company, read / read-all
    / archive, unread count with pollSeconds), templates (company override, reset, validation, conflict, preview, audit),
    HTML encoding, permissions and masking, menu items. With -IncludeOutageTests: NT-15 SMTP unreachable (retries, Failed,
    administrator retry), NT-16 Notification down while an approval starts, NT-17 User Administration down while a notification for
    permission holders arrives.

    Each run creates its own company (standard chart, FY2026) and users; emails are read from the run's Pickup folder.

    Author: admin@nexroa.com
    Copyright: (c) 2026 NEXORA
#>

$ntTag = [guid]::NewGuid().ToString('N').Substring(0, 6)
$nt = @{}
$ntDb = 'nexora_notification'
$ntBase = "$GatewayUrl/api/v1/notifications"
$ntJournals = "$GatewayUrl/api/v1/accounts/journals"
$ntApprovals = "$GatewayUrl/api/v1/workflow/approvals"
$ntRequestExchange = 'Nexora.Contracts.IntegrationEvents.Notifications.NotificationRequestedV1'
$ntUserUpdatedExchange = 'Nexora.Contracts.IntegrationEvents.Users.UserUpdatedV1'
$ntClerkPermissions = @('accounts.journal.view', 'accounts.journal.create', 'accounts.journal.edit', 'accounts.journal.submit', 'workflow.approval.view', 'workflow.approval.decide')
$ntApproverPermissions = @('accounts.journal.view', 'workflow.approval.view', 'workflow.approval.decide')

function Get-NtScalar([string] $Sql) { Get-SqlScalar $Sql $ntDb }

function New-NtUser([string] $Name, [string[]] $Permissions) {
    $username = "rt.$ntTag.$Name"
    $r = Invoke-Api POST "$UserAdminUrl/api/v1/users" (@{ username = $username; email = "$username@rt.nexora.local"; firstName = 'RT'; lastName = $Name; organizationIds = @($nt.Company); defaultOrganizationId = $nt.Company } | ConvertTo-Json -Compress)
    Assert-Equal 201 $r.Code "create $username ($($r.Body))"
    $id = $r.Json.data.id
    Wait-Until { (Get-SqlScalar "select identity_status from useradmin.users where id = '$id';" 'nexora_useradmin') -eq 'Provisioned' } 60 "provisioning of $username"
    $role = (Invoke-Api POST "$UserAdminUrl/api/v1/roles" (@{ code = "RT_NT_$($ntTag)_$Name".ToUpper(); name = "RT notify $ntTag $Name" } | ConvertTo-Json -Compress)).Json.data
    if (@($Permissions).Count -gt 0) {
        Assert-Equal 200 (Invoke-Api PUT "$UserAdminUrl/api/v1/roles/$($role.id)/permissions" (@{ permissionKeys = @($Permissions); rowVersion = $role.rowVersion } | ConvertTo-Json -Compress)).Code "permissions of $Name"
    }
    $user = [pscustomobject]@{ Id = $id; Username = $username; Email = "$username@rt.nexora.local"; Token = $null; RoleId = $role.id }
    Set-NtRoles $user @($role.id)
    $password = New-PolicyPassword
    Invoke-Sql "update identity.user_credentials set password_hash = '$(New-PasswordHashV3 $password)', must_change_password = false where user_id = '$id';" -Database 'nexora_identity' | Out-Null
    $login = Invoke-Login $username $password
    Assert-Equal 200 $login.Code "login of $username"
    $user.Token = $login.Json.data.accessToken
    return $user
}

function Set-NtRoles($User, [string[]] $RoleIds) {
    Assert-Equal 200 (Invoke-Api PUT "$UserAdminUrl/api/v1/users/$($User.Id)/roles" (@{ organizationId = $nt.Company; roleIds = @($RoleIds) } | ConvertTo-Json -Compress)).Code "roles of $($User.Username)"
}

function Invoke-NtAs($User, [string] $Method, [string] $Url, $Body = $null) {
    $json = if ($null -eq $Body) { $null } else { $Body | ConvertTo-Json -Compress -Depth 8 }
    Invoke-Api $Method $Url $json @{ Authorization = "Bearer $($User.Token)" } -NoAuth
}

function Assert-NtError($Response, [int] $Status, [string] $Code, [string] $What) {
    Assert-Equal $Status $Response.Code "$What status ($($Response.Body))"
    Assert-True (@($Response.Json.errors | ForEach-Object { $_.code }) -contains $Code) "$What error code $Code ($($Response.Body))"
}

function Get-NtAccount([string] $Code) { Get-SqlScalar "select id from acctcfg.ledger_accounts where organization_id = '$($nt.Company)' and code = '$Code';" 'nexora_acct_config' }

# Count of in-app notifications of a type for a user in the test company.
function Get-NtCount($User, [string] $Type, [string] $Extra = '') {
    [int](Get-NtScalar "select count(*) from notification.notifications where recipient_user_id = '$($User.Id)' and type_code = '$Type' and organization_id = '$($nt.Company)' $Extra;")
}

function Submit-NtJournal([decimal] $Amount, $User = $nt.Clerk) {
    $body = [ordered]@{ journalDate = '2026-01-15'; narration = "RT notify $ntTag $Amount"; lines = @(
            [ordered]@{ ledgerAccountId = $nt.Salaries; debit = $Amount; credit = 0; description = 'RT' },
            [ordered]@{ ledgerAccountId = $nt.Cash; debit = 0; credit = $Amount; description = 'RT' }) }
    $draft = Invoke-NtAs $User POST $ntJournals $body
    Assert-Equal 201 $draft.Code "create draft ($($draft.Body))"
    $submit = Invoke-NtAs $User POST "$ntJournals/$($draft.Json.data.id)/submit" @{ rowVersion = $draft.Json.data.rowVersion }
    Assert-Equal 200 $submit.Code "submit ($($submit.Body))"
    [pscustomobject]@{ Id = $draft.Json.data.id; Reference = $draft.Json.data.number }
}

function Get-NtInstance([string] $JournalId) {
    $sql = "select id from workflow.approval_instances where transaction_id = '$JournalId' order by created_at desc limit 1;"
    Wait-Until { [bool](Get-SqlScalar $sql 'nexora_workflow') } 30 "approval instance of $JournalId"
    Get-SqlScalar $sql 'nexora_workflow'
}

function Invoke-NtDecision($User, [string] $JournalId, [string] $Decision, [string] $Comment = $null) {
    $instance = Get-NtInstance $JournalId
    $version = [int64](Get-SqlScalar "select xmin from workflow.approval_instances where id = '$instance';" 'nexora_workflow')
    $r = Invoke-NtAs $User POST "$ntApprovals/$instance/$Decision" @{ comment = $Comment; rowVersion = $version }
    Assert-Equal 200 $r.Code "$Decision ($($r.Body))"
    return $instance
}

# Publishes one posting failure through the Sample harness (an invoice of an unknown customer becomes a posting exception).
function Send-NtPostingFailure([string] $Number) {
    $doc = @{ organizationUnitId = $nt.Company; sourceModule = 'Sales'; sourceDocumentType = 'RtDocument'; sourceDocumentId = "$Number-$ntTag"; documentNumber = "$Number-$ntTag"; documentDate = '2026-01-20'
              narration = "RT $Number"; partyId = [guid]::NewGuid().ToString(); paymentMethod = 'CASH'; dueDate = '2026-02-19' }
    $payload = @{ organizationId = $nt.Company; document = $doc; grossAmount = 100; netAmount = 100; taxAmount = 0; discountAmount = 0 }
    $r = Invoke-Api POST "$SampleUrl/api/v1/dev/accounting-events" (@{ contract = 'SalesInvoicePostedV1'; payload = $payload } | ConvertTo-Json -Compress -Depth 8)
    Assert-Equal 200 $r.Code "harness publish ($($r.Body))"
    $id = $r.Json.data.eventId
    Wait-Until { (Get-SqlScalar "select outcome from engine.processed_accounting_events where source_event_id = '$id';" 'nexora_acct_engine') -eq 'Exception' } 60 "posting exception of $Number"
    return $id
}

# A captured Wolverine message (UserUpdatedV1) whose properties serve as the template for test NotificationRequestedV1 messages.
function Initialize-NtMessageTemplate {
    if ($nt.Template) { return }
    $capture = "rt-capture-nt-$ntTag"
    Invoke-Mq PUT "/exchanges/nexora/$(ConvertTo-UriPart $ntUserUpdatedExchange)" @{ type = 'fanout'; durable = $true; auto_delete = $false } | Out-Null
    New-CaptureQueue $capture $ntUserUpdatedExchange
    try {
        $u = (Invoke-Api GET "$UserAdminUrl/api/v1/users/$($nt.Outsider.Id)").Json.data
        $r = Invoke-Api PUT "$UserAdminUrl/api/v1/users/$($nt.Outsider.Id)" (@{ email = $u.email; firstName = $u.firstName; lastName = "$($u.lastName)x"; phone = $u.phone; defaultOrganizationId = $nt.Company; rowVersion = $u.rowVersion } | ConvertTo-Json -Compress)
        Assert-Equal 200 $r.Code "user update for the message template ($($r.Body))"
        Wait-Until { $script:ntCaptured = @(Get-CapturedMessages $capture); $script:ntCaptured.Count -gt 0 } 30 'UserUpdatedV1 captured'
        $nt.Template = $script:ntCaptured[0]
    }
    finally { Remove-CaptureQueue $capture }
}

# Publishes a NotificationRequestedV1 (payload in the captured message's JSON casing) to its exchange; returns the event id.
function Send-NtRequest([string] $Type, [object[]] $Users = @(), [string] $Permission = $null, [hashtable] $Model = @{}, [string] $EventId = [guid]::NewGuid().ToString(), $Organization = $nt.Company) {
    Initialize-NtMessageTemplate
    $props = $nt.Template.properties | ConvertTo-Json -Depth 8 | ConvertFrom-Json
    $messageId = [guid]::NewGuid().ToString()
    $oldId = $props.message_id
    $props.message_id = $messageId
    foreach ($h in @($props.headers.PSObject.Properties)) {
        if ($h.Value -is [string]) {
            if ($h.Value -eq $oldId) { $props.headers.($h.Name) = $messageId }
            elseif ($h.Value -like '*UserUpdatedV1*') { $props.headers.($h.Name) = $h.Value.Replace('Users.UserUpdatedV1', 'Notifications.NotificationRequestedV1').Replace('UserUpdatedV1', 'NotificationRequestedV1') }
        }
    }
    if ($props.type -like '*UserUpdatedV1*') { $props.type = $props.type.Replace('Users.UserUpdatedV1', 'Notifications.NotificationRequestedV1').Replace('UserUpdatedV1', 'NotificationRequestedV1') }
    $camel = $nt.Template.Text -match '"targetUserId"'
    $body = [ordered]@{ typeCode = $Type; recipientUserIds = @($Users | ForEach-Object { $_ }); recipientPermission = $Permission; model = $Model; link = $null
        eventId = $EventId; occurredAt = (Get-Date).ToUniversalTime().ToString('o'); correlationId = "rt-nt-$ntTag"; organizationId = $Organization; userId = $null }
    $json = $body | ConvertTo-Json -Compress -Depth 6
    if (-not $camel) { $json = [regex]::Replace($json, '"([a-z])([A-Za-z]*)":', { param($m) '"' + $m.Groups[1].Value.ToUpper() + $m.Groups[2].Value + '":' }) }
    $r = Invoke-Mq POST "/exchanges/nexora/$(ConvertTo-UriPart $ntRequestExchange)/publish" @{ properties = $props; routing_key = ''; payload = [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($json)); payload_encoding = 'base64' }
    Assert-True ([bool]$r.routed) 'NotificationRequestedV1 was not routed (Notification queue bound?)'
    return [pscustomobject]@{ EventId = $EventId; MessageId = $messageId }
}

function Get-NtProbe([string] $Token) {
    $file = Join-Path $TestRunDir "nt-token-$ntTag.txt"
    Set-Content -Path $file -Value $Token -NoNewline
    try { $out = dotnet run --no-build --project (Join-Path $PSScriptRoot 'GrpcProbe') -- directory $file $nt.Company $nt.A.RoleId 'accounts.posting-exception.view' 2>&1 | Out-String }
    finally { Remove-Item $file -ErrorAction SilentlyContinue }
    $lines = @{}
    foreach ($line in ($out -split "`r?`n")) { if ($line -match '^([a-z]+)=(.*)$') { $lines[$Matches[1]] = $Matches[2] } }
    $lines
}

function Get-NtServiceToken([string] $ClientId, [string] $SecretName) {
    $secret = Get-NexoraCredential $SecretName
    Assert-True ([bool]$secret) "$SecretName provisioned by configure-secrets.ps1"
    $t = Invoke-Api POST "$IdentityUrl/api/auth/service-token" (@{ clientId = $ClientId; clientSecret = $secret } | ConvertTo-Json -Compress) -NoAuth
    Assert-Equal 200 $t.Code "service token of $ClientId"
    $t.Json.data.accessToken
}

# Stop-TestService returns before Windows has released the port; wait for it before starting another instance.
function Stop-NtNotificationService {
    Stop-TestService $script:notificationService
    Wait-Until { -not (Test-NexoraPortInUse 7191) -and -not (Test-NexoraPortInUse 7192) } 60 'Notification ports released'
}

function Wait-NtNotificationService {
    Wait-Until { (Invoke-Api GET "$NotificationUrl/health/ready" -NoAuth).Code -eq 200 } 90 'Notification readiness'
}

# ---- Set-up: company, chart, year ----------------------------------------------------------------------------------
$ntTypes = @{}
foreach ($t in (Invoke-Api GET "$UserAdminUrl/api/v1/organization-unit-types").Json.data) { $ntTypes[$t.code] = $t.id }
$ntEnterprise = Get-SqlScalar "select id from useradmin.organization_units where parent_id is null;" 'nexora_useradmin'
$ntCreated = Invoke-Api POST "$UserAdminUrl/api/v1/organizations" (@{ typeId = $ntTypes['COMPANY']; parentId = $ntEnterprise; code = "RT-NT-$ntTag"; name = "RT notify $ntTag"; baseCurrencyCode = 'USD' } | ConvertTo-Json -Compress)
$nt.Company = $ntCreated.Json.data.id

Write-Host "`n[NT] Notifications" -ForegroundColor Cyan

Invoke-TestCase 'NT-00' 'Set-up and start-up: company, chart, FY2026, users; Notification tables, 4 permissions and 2 settings registered; 9 types and 16 global templates seeded' {
    Assert-True ([bool]$nt.Company) "company created ($($ntCreated.Body))"
    $nt.Config = New-NtUser 'config' @('workflow.rule.view', 'workflow.rule.configure', 'config.setting.view', 'config.setting.configure', 'accounts.coa.view', 'accounts.coa.apply-template',
        'accounts.year.view', 'accounts.year.create', 'notification.template.view', 'notification.template.configure', 'notification.delivery.view', 'notification.delivery.retry')
    Assert-Equal 200 (Invoke-NtAs $nt.Config POST "$GatewayUrl/api/v1/accounts/chart/apply-template" @{ templateCode = 'STANDARD-IFRS' }).Code 'chart applied'
    Assert-Equal 201 (Invoke-NtAs $nt.Config POST "$GatewayUrl/api/v1/accounts/years" @{ code = 'FY2026'; startDate = '2026-01-01' }).Code 'FY2026 created'
    $nt.Cash = Get-NtAccount '1111'; $nt.Salaries = Get-NtAccount '6100'
    $nt.Clerk = New-NtUser 'clerk' $ntClerkPermissions
    $nt.A = New-NtUser 'appra' $ntApproverPermissions
    $nt.B = New-NtUser 'apprb' $ntApproverPermissions
    $nt.Viewer = New-NtUser 'viewer' @('accounts.posting-exception.view', 'accounts.posting-exception.discard')
    $nt.Outsider = New-NtUser 'outsider' @()
    Assert-Equal 'contact_sync_state,email_messages,notification_templates,notification_types,notifications,processed_integration_events,user_contacts,user_preferences' ((Invoke-Sql "select table_name from information_schema.tables where table_schema = 'notification' order by table_name;" -Scalar -Database $ntDb) -join ',') 'notification tables'
    Wait-Until { (Get-SqlScalar "select string_agg(key, ',' order by key) from useradmin.permissions where owner_service = 'nexora-notification' and key like 'notification.%' and active;" 'nexora_useradmin') -eq 'notification.delivery.retry,notification.delivery.view,notification.template.configure,notification.template.view' } 60 'notification permissions registered'
    Wait-Until { (Get-SqlScalar "select string_agg(key||':'||data_type||':'||default_value::text, ',' order by key) from config.setting_definitions where owner_service = 'nexora-notification' and active;" 'nexora_config') -eq 'notification.email.enabled:Boolean:true,notification.poll-seconds:Integer:60' } 60 'notification settings registered'
    Assert-Equal '9|2' (Get-NtScalar "select count(*)||'|'||count(*) filter (where mandatory) from notification.notification_types;") 'types (two mandatory security types since C8; document.infected since C9)'
    Assert-Equal '16' (Get-NtScalar "select count(*) from notification.notification_templates where organization_id is null;") 'global templates'
    Assert-Equal 'true' (Get-SqlScalar "select active::text from useradmin.permissions where key = 'admin.directory.resolve';" 'nexora_useradmin') 'directory permission registered by User Administration'
}

Invoke-TestCase 'NT-01' 'Contacts: created users are projected with email and company; update, deactivate and reactivate apply; a deleted contact returns with the requested re-read (ListContacts backfill)' {
    foreach ($u in $nt.Clerk, $nt.A, $nt.B, $nt.Viewer, $nt.Outsider, $nt.Config) {
        Wait-Until { (Get-NtScalar "select email||'|'||active::text||'|'||('$($nt.Company)' = any(organization_ids))::text from notification.user_contacts where user_id = '$($u.Id)';") -eq "$($u.Email)|true|true" } 60 "contact of $($u.Username)"
    }
    $rv = (Invoke-Api GET "$UserAdminUrl/api/v1/users/$($nt.Outsider.Id)").Json.data.rowVersion
    Assert-Equal 200 (Invoke-Api POST "$UserAdminUrl/api/v1/users/$($nt.Outsider.Id)/deactivate" (@{ reason = 'RT notification contacts'; rowVersion = $rv } | ConvertTo-Json -Compress)).Code 'deactivate'
    Wait-Until { (Get-NtScalar "select active::text from notification.user_contacts where user_id = '$($nt.Outsider.Id)';") -eq 'false' } 30 'deactivated contact'
    $rv = (Invoke-Api GET "$UserAdminUrl/api/v1/users/$($nt.Outsider.Id)").Json.data.rowVersion
    Assert-Equal 200 (Invoke-Api POST "$UserAdminUrl/api/v1/users/$($nt.Outsider.Id)/reactivate" (@{ rowVersion = $rv } | ConvertTo-Json -Compress)).Code 'reactivate'
    Wait-Until { (Get-NtScalar "select active::text from notification.user_contacts where user_id = '$($nt.Outsider.Id)';") -eq 'true' } 30 'reactivated contact'
    Invoke-Sql "delete from notification.user_contacts where user_id = '$($nt.Outsider.Id)'; insert into notification.contact_sync_state (id, requested_at) values (1, now()) on conflict (id) do update set requested_at = excluded.requested_at;" -Database $ntDb | Out-Null
    Wait-Until { (Get-NtScalar "select email from notification.user_contacts where user_id = '$($nt.Outsider.Id)';") -eq $nt.Outsider.Email } 60 'contact restored by the directory re-read'
    Assert-Equal '' (Get-NtScalar "select coalesce(requested_at::text, '') from notification.contact_sync_state where id = 1;") 're-read request completed'
}

Invoke-TestCase 'NT-02' 'UserDirectory: the Notification service token resolves role holders, permission holders and contacts; a user token and a service token without admin.directory.resolve are refused' {
    $ok = Get-NtProbe (Get-NtServiceToken 'nexora-notification' 'NotificationServiceClientSecret')
    Assert-True ($ok.roles -like "OK:*$($nt.A.Id)*") "role holders ($($ok.roles))"
    Assert-True ($ok.permission -like "OK:*$($nt.Viewer.Id)*" -and $ok.permission -notlike "*$($nt.Clerk.Id)*") "permission holders ($($ok.permission))"
    Assert-True ($ok.contacts -like 'OK:*') "contacts ($($ok.contacts))"
    $user = Get-NtProbe $nt.Clerk.Token
    Assert-Equal 'PermissionDenied|PermissionDenied|PermissionDenied' "$($user.roles)|$($user.permission)|$($user.contacts)" 'user token refused'
    $other = Get-NtProbe (Get-NtServiceToken 'nexora-reporting' 'ReportingServiceClientSecret')
    Assert-Equal 'PermissionDenied' $other.roles 'service token without the key refused'
}

Invoke-TestCase 'NT-03' 'Approval level 1: the holders of the level''s role are notified in-app and by email (.eml in the Pickup folder); the submitter, who holds the role too, is not' {
    Set-NtRoles $nt.Clerk @($nt.Clerk.RoleId, $nt.A.RoleId)
    Set-NtRoles $nt.A @($nt.A.RoleId, $nt.B.RoleId)
    $rule = Invoke-NtAs $nt.Config POST "$GatewayUrl/api/v1/workflow/rules" ([ordered]@{ transactionType = 'accounts.journal'; name = "RT notify $ntTag"; organizationUnitId = $null; amountFrom = 100; amountTo = $null
            requireIndependentApprover = $true; priority = 100; levels = @([ordered]@{ level = 1; approverRoleId = $nt.A.RoleId }, [ordered]@{ level = 2; approverRoleId = $nt.B.RoleId }) })
    Assert-Equal 201 $rule.Code "rule ($($rule.Body))"
    $nt.J1 = Submit-NtJournal 500
    Wait-Until { (Get-NtCount $nt.A 'approval.requested') -eq 1 } 60 'approver A notified'
    Assert-Equal 0 (Get-NtCount $nt.Clerk 'approval.requested') 'submitter not notified'
    Assert-Equal 0 (Get-NtCount $nt.B 'approval.requested') 'level-2 approver not notified yet'
    $title = Get-NtScalar "select title from notification.notifications where recipient_user_id = '$($nt.A.Id)' and type_code = 'approval.requested';"
    Assert-True ($title -like '*Journal*waits for your approval') "in-app title ($title)"
    Wait-Until { (Get-NtScalar "select status from notification.email_messages where recipient_user_id = '$($nt.A.Id)' and type_code = 'approval.requested';") -eq 'Sent' } 60 'email sent'
    $emailId = (Get-NtScalar "select replace(id::text, '-', '') from notification.email_messages where recipient_user_id = '$($nt.A.Id)' and type_code = 'approval.requested';")
    $eml = Join-Path $NotificationPickupDir "$emailId.eml"
    Assert-True (Test-Path $eml) ".eml written to the Pickup folder ($eml)"
    $text = Get-Content $eml -Raw
    Assert-True ($text -match [regex]::Escape($nt.A.Email) -and $text -match 'Subject: Approval requested') 'email to A with the subject'
}

Invoke-TestCase 'NT-04' 'Two levels with the independence rule: approving level 1 notifies the level-2 role holders except the user who decided level 1' {
    Invoke-NtDecision $nt.A $nt.J1.Id 'approve' 'Level 1 ok' | Out-Null
    Wait-Until { (Get-NtCount $nt.B 'approval.requested') -eq 1 } 60 'approver B notified for level 2'
    Start-Sleep -Seconds 2
    Assert-Equal 1 (Get-NtCount $nt.A 'approval.requested') 'A (holds the level-2 role, decided level 1) not notified again'
}

Invoke-TestCase 'NT-05' 'Completion notifies the submitter once; auto-approval (below the rule) notifies nobody; rejection notifies the submitter with the comment' {
    Invoke-NtDecision $nt.B $nt.J1.Id 'approve' 'Level 2 ok' | Out-Null
    Wait-Until { (Get-NtCount $nt.Clerk 'approval.completed') -eq 1 } 60 'submitter notified of the approval'
    $auto = Submit-NtJournal 50
    Wait-Until { (Invoke-NtAs $nt.Clerk GET "$ntJournals/$($auto.Id)").Json.data.status -eq 'Approved' } 30 'auto-approved journal'
    Start-Sleep -Seconds 3
    Assert-Equal 1 (Get-NtCount $nt.Clerk 'approval.completed') 'auto-approval not notified'
    $nt.J2 = Submit-NtJournal 600
    Wait-Until { (Get-NtCount $nt.A 'approval.requested') -eq 2 } 60 'A notified for the second journal'
    Invoke-NtDecision $nt.A $nt.J2.Id 'reject' 'RT missing invoice' | Out-Null
    Wait-Until { (Get-NtCount $nt.Clerk 'approval.rejected') -eq 1 } 60 'submitter notified of the rejection'
    Assert-True ((Get-NtScalar "select body from notification.notifications where recipient_user_id = '$($nt.Clerk.Id)' and type_code = 'approval.rejected';") -like '*RT missing invoice*') 'comment in the notification'
}

Invoke-TestCase 'NT-06' 'Posting exceptions: holders of accounts.posting-exception.view are notified (not others); three failures coalesce into one unread notification (count 3) and one email; a discard raises nothing' {
    $first = Send-NtPostingFailure 'NTINV1'
    Wait-Until { (Get-NtCount $nt.Viewer 'posting.exception') -eq 1 } 60 'viewer notified'
    Assert-Equal 0 (Get-NtCount $nt.Clerk 'posting.exception') 'clerk (no permission) not notified'
    Send-NtPostingFailure 'NTINV2' | Out-Null
    Send-NtPostingFailure 'NTINV3' | Out-Null
    Wait-Until { (Get-NtScalar "select count from notification.notifications where recipient_user_id = '$($nt.Viewer.Id)' and type_code = 'posting.exception';") -eq '3' } 60 'coalesced count 3'
    Assert-Equal 1 (Get-NtCount $nt.Viewer 'posting.exception') 'still one notification'
    Assert-Equal '1' (Get-NtScalar "select count(*) from notification.email_messages where recipient_user_id = '$($nt.Viewer.Id)' and type_code = 'posting.exception';") 'one email'
    Assert-True ((Get-NtScalar "select title from notification.notifications where recipient_user_id = '$($nt.Viewer.Id)' and type_code = 'posting.exception';") -like '*(3)*') 'title shows the count'
    $exId = Get-SqlScalar "select id from engine.posting_exceptions where source_event_id = '$first' order by created_at desc limit 1;" 'nexora_acct_engine'
    $ex = (Invoke-NtAs $nt.Viewer GET "$GatewayUrl/api/v1/accounts/posting-exceptions/$exId").Json.data
    Assert-True ($null -ne $ex) 'exception listed'
    Assert-Equal 200 (Invoke-NtAs $nt.Viewer POST "$GatewayUrl/api/v1/accounts/posting-exceptions/$($ex.id)/discard" @{ reason = 'RT notification discard test'; rowVersion = $ex.rowVersion }).Code 'discard'
    Start-Sleep -Seconds 4
    Assert-Equal '3' (Get-NtScalar "select count from notification.notifications where recipient_user_id = '$($nt.Viewer.Id)' and type_code = 'posting.exception';") 'discard not notified'
}

Invoke-TestCase 'NT-07' 'NotificationRequestedV1: by user ids and by permission; a duplicate request id creates nothing new; an unknown type is dead-lettered' {
    $req = Send-NtRequest 'report.ready' @($nt.Clerk.Id) -Model @{ reportName = 'RT ledger'; fileName = "rt-$ntTag.csv"; expiresAt = '2026-12-05' }
    Wait-Until { (Get-NtCount $nt.Clerk 'report.ready') -eq 1 } 60 'requested notification by user id'
    Send-NtRequest 'report.ready' @($nt.Clerk.Id) -Model @{ reportName = 'RT ledger'; fileName = "rt-$ntTag.csv"; expiresAt = '2026-12-05' } -EventId $req.EventId | Out-Null
    Send-NtRequest 'projection.drift' -Permission 'accounts.posting-exception.view' -Model @{ companyName = "RT notify $ntTag"; differences = '2' } | Out-Null
    Wait-Until { (Get-NtCount $nt.Viewer 'projection.drift') -eq 1 } 60 'requested notification by permission'
    Assert-Equal 0 (Get-NtCount $nt.Clerk 'projection.drift') 'not sent to users without the permission'
    Assert-Equal 1 (Get-NtCount $nt.Clerk 'report.ready') 'duplicate request ignored'
    $bad = Send-NtRequest 'rt.unknown-type' @($nt.Clerk.Id)
    Wait-Until { [int](Get-NtScalar "select count(*) from wolverine.wolverine_dead_letters where body::text like '%$($bad.EventId)%' or id::text = '$($bad.MessageId)';") -ge 1 } 60 'unknown type dead-lettered'
}

Invoke-TestCase 'NT-08' 'Preferences: email off for Approvals suppresses approval emails (preference); a mandatory type (identity.password-reset) is queued despite an opt-out' {
    $prefs = Invoke-NtAs $nt.Clerk PUT "$ntBase/preferences" @{ preferences = @(@{ category = 'Approvals'; emailEnabled = $false }) }
    Assert-Equal 200 $prefs.Code "preferences ($($prefs.Body))"
    Assert-True (@($prefs.Json.data | Where-Object { $_.category -eq 'Security' -and $_.locked }).Count -eq 1) 'Security locked'
    $j3 = Submit-NtJournal 700
    Wait-Until { (Get-NtCount $nt.A 'approval.requested') -eq 3 } 60 'A notified for the third journal'
    Invoke-NtDecision $nt.A $j3.Id 'reject' 'RT preference test' | Out-Null
    Wait-Until { (Get-NtCount $nt.Clerk 'approval.rejected') -eq 2 } 60 'rejection notified in-app'
    Assert-Equal 'Suppressed|preference' (Get-NtScalar "select status||'|'||suppress_reason from notification.email_messages where recipient_user_id = '$($nt.Clerk.Id)' and type_code = 'approval.rejected' order by created_at desc limit 1;") 'email suppressed by preference'
    Invoke-Sql "insert into notification.user_preferences (user_id, category, email_enabled) values ('$($nt.Clerk.Id)', 'Security', false) on conflict do nothing;" -Database $ntDb | Out-Null
    Send-NtRequest 'identity.password-reset' @($nt.Clerk.Id) -Model @{ userName = 'RT clerk'; resetLink = 'http://localhost:7001/reset-password?token=rt'; expiresMinutes = '30' } -Organization $null | Out-Null
    Wait-Until { (Get-NtScalar "select status from notification.email_messages where recipient_user_id = '$($nt.Clerk.Id)' and type_code = 'identity.password-reset';") -in 'Queued', 'Sent' } 60 'mandatory email queued'
    Assert-Equal '0' (Get-NtScalar "select count(*) from notification.notifications where recipient_user_id = '$($nt.Clerk.Id)' and type_code = 'identity.password-reset';") 'email-only type has no in-app row'
}

Invoke-TestCase 'NT-09' 'notification.email.enabled = false for the company suppresses emails (disabled); a contact without an address is suppressed (no_address)' {
    $set = Invoke-NtAs $nt.Config PUT "$ConfigUrl/api/v1/settings/notification.email.enabled" @{ scope = 'Organization'; value = $false }
    Assert-Equal 200 $set.Code "email switched off ($($set.Body))"
    try {
        Send-NtRequest 'report.ready' @($nt.B.Id) -Model @{ reportName = 'RT disabled'; fileName = 'x.csv'; expiresAt = '2026-12-05' } | Out-Null
        Wait-Until { (Get-NtScalar "select status||'|'||suppress_reason from notification.email_messages where recipient_user_id = '$($nt.B.Id)' and type_code = 'report.ready';") -eq 'Suppressed|disabled' } 60 'suppressed: disabled'
        Assert-Equal 1 (Get-NtCount $nt.B 'report.ready') 'in-app notification still created'
    }
    finally { Invoke-NtAs $nt.Config DELETE "$ConfigUrl/api/v1/settings/notification.email.enabled?scope=Organization" | Out-Null }
    Invoke-Sql "update notification.user_contacts set email = '' where user_id = '$($nt.Outsider.Id)';" -Database $ntDb | Out-Null
    Send-NtRequest 'report.ready' @($nt.Outsider.Id) -Model @{ reportName = 'RT no address'; fileName = 'x.csv'; expiresAt = '2026-12-05' } | Out-Null
    Wait-Until { (Get-NtScalar "select status||'|'||suppress_reason from notification.email_messages where recipient_user_id = '$($nt.Outsider.Id)' and type_code = 'report.ready';") -eq 'Suppressed|no_address' } 60 'suppressed: no address'
}

Invoke-TestCase 'NT-10' 'Inbox: own rows of the current company only (another user''s row 404, another company''s row hidden); read, read-all, archive; unread count with pollSeconds 60' {
    $other = [guid]::NewGuid()
    Invoke-Sql "insert into notification.notifications (id, recipient_user_id, organization_id, type_code, title, body, link, source_key, count, created_at, last_occurred_at) values ('$([guid]::NewGuid())', '$($nt.Clerk.Id)', '$other', 'report.ready', 'RT other company', 'x', null, 'rt-other-$ntTag', 1, now(), now());" -Database $ntDb | Out-Null
    $list = Invoke-NtAs $nt.Clerk GET "$($ntBase)?status=all&pageSize=100"
    Assert-Equal 200 $list.Code "inbox ($($list.Body))"
    Assert-True (@($list.Json.data.items | Where-Object { $_.title -eq 'RT other company' }).Count -eq 0) 'other company hidden'
    Assert-True (@($list.Json.data.items).Count -ge 3) 'own notifications listed'
    $countBefore = (Invoke-NtAs $nt.Clerk GET "$ntBase/unread-count").Json.data
    Assert-Equal 60 $countBefore.pollSeconds 'poll seconds'
    $aRow = Get-NtScalar "select id from notification.notifications where recipient_user_id = '$($nt.A.Id)' limit 1;"
    Assert-Equal 404 (Invoke-NtAs $nt.Clerk POST "$ntBase/$aRow/read").Code "another user's notification"
    $first = @($list.Json.data.items)[0]
    Assert-Equal 200 (Invoke-NtAs $nt.Clerk POST "$ntBase/$($first.id)/read").Code 'mark read'
    Assert-Equal ($countBefore.count - 1) (Invoke-NtAs $nt.Clerk GET "$ntBase/unread-count").Json.data.count 'one fewer unread'
    Assert-Equal 200 (Invoke-NtAs $nt.Clerk POST "$ntBase/read-all").Code 'read all'
    Assert-Equal 0 (Invoke-NtAs $nt.Clerk GET "$ntBase/unread-count").Json.data.count 'nothing unread'
    Assert-Equal 200 (Invoke-NtAs $nt.Clerk POST "$ntBase/$($first.id)/archive").Code 'archive'
    Assert-True (@((Invoke-NtAs $nt.Clerk GET "$($ntBase)?status=archived").Json.data.items | Where-Object { $_.id -eq $first.id }).Count -eq 1) 'archived list'
    Assert-True (@((Invoke-NtAs $nt.Clerk GET "$($ntBase)?status=all&pageSize=100").Json.data.items | Where-Object { $_.id -eq $first.id }).Count -eq 0) 'archived row left the inbox'
}

Invoke-TestCase 'NT-11' 'Templates: list; the company override wins for the company only; invalid placeholder 400; stale row version 409; preview sends nothing; reset restores the standard text; changes audited' {
    $tpl = "$ntBase/templates/approval.requested/Email"
    $list = Invoke-NtAs $nt.Config GET "$ntBase/templates"
    Assert-Equal 200 $list.Code "templates ($($list.Body))"
    Assert-Equal 16 @($list.Json.data).Count 'types x channels'
    Assert-NtError (Invoke-NtAs $nt.Config PUT $tpl @{ subject = 'RT {{nope}}'; bodyText = 'x'; bodyHtml = $null; rowVersion = $null }) 400 'notification.template_invalid' 'unknown placeholder'
    $saved = Invoke-NtAs $nt.Config PUT $tpl @{ subject = 'RT {{reference}} please approve'; bodyText = 'RT body {{amount}} {{link}}'; bodyHtml = '<p>RT {{reference}}</p>'; rowVersion = $null }
    Assert-Equal 200 $saved.Code "save override ($($saved.Body))"
    Assert-True ($saved.Json.data.overridden -and $saved.Json.data.effective.subject -eq 'RT {{reference}} please approve') 'override effective'
    Assert-Equal 'Approval requested: {{transactionType}} {{reference}}' $saved.Json.data.standard.subject 'standard text kept'
    $adminView = (Invoke-Api GET "$NotificationUrl/api/v1/notifications/templates/approval.requested/Email").Json.data
    if ($adminView) { Assert-True (-not $adminView.overridden) 'another company keeps the standard text' }
    $again = Invoke-NtAs $nt.Config PUT $tpl @{ subject = 'RT v2 {{reference}}'; bodyText = 'x'; bodyHtml = $null; rowVersion = [int64]$saved.Json.data.rowVersion }
    Assert-Equal 200 $again.Code "update override ($($again.Body))"
    Assert-Equal 409 (Invoke-NtAs $nt.Config PUT $tpl @{ subject = 'RT v3'; bodyText = 'x'; bodyHtml = $null; rowVersion = [int64]$saved.Json.data.rowVersion }).Code 'stale row version'
    $emails = Get-NtScalar 'select count(*) from notification.email_messages;'
    $preview = Invoke-NtAs $nt.Config POST "$tpl/preview" @{}
    Assert-Equal 200 $preview.Code "preview ($($preview.Body))"
    Assert-Equal 'RT v2 JV-DRAFT-0042' $preview.Json.data.subject 'preview of the saved override with the sample values'
    Assert-Equal $emails (Get-NtScalar 'select count(*) from notification.email_messages;') 'preview sent nothing'
    $reset = Invoke-NtAs $nt.Config DELETE $tpl
    Assert-Equal 200 $reset.Code 'reset'
    Assert-True (-not $reset.Json.data.overridden) 'standard text again'
    Wait-Until { (Get-SqlScalar "select count(*) from audit.audit_records where action in ('notification.template.customised','notification.template.reset') and entity_id = 'approval.requested/Email' and organization_id = '$($nt.Company)';" 'nexora_audit') -eq '3' } 30 'customise (2) and reset audited'
}

Invoke-TestCase 'NT-12' 'HTML encoding: a model value with <script> arrives encoded in the HTML body, verbatim in the plain text' {
    Send-NtRequest 'report.ready' @($nt.A.Id) -Model @{ reportName = '<script>alert(1)</script>'; fileName = 'x.csv'; expiresAt = '2026-12-05' } | Out-Null
    Wait-Until { [bool](Get-NtScalar "select id from notification.email_messages where recipient_user_id = '$($nt.A.Id)' and type_code = 'report.ready';") } 60 'email created'
    $html = Get-NtScalar "select body_html from notification.email_messages where recipient_user_id = '$($nt.A.Id)' and type_code = 'report.ready';"
    Assert-True ($html -like '*&lt;script&gt;*' -and $html -notlike '*<script>*') "HTML encoded ($html)"
}

Invoke-TestCase 'NT-13' 'Permissions and masking: templates, log and retry refused without the keys; the log masks addresses and returns no secret' {
    Assert-Equal 403 (Invoke-NtAs $nt.Outsider GET "$ntBase/templates").Code 'templates without the key'
    Assert-Equal 403 (Invoke-NtAs $nt.Outsider GET "$ntBase/emails").Code 'log without the key'
    Assert-Equal 403 (Invoke-NtAs $nt.Outsider POST "$ntBase/emails/$([guid]::NewGuid())/retry").Code 'retry without the key'
    $log = Invoke-NtAs $nt.Config GET "$ntBase/emails?pageSize=100"
    Assert-Equal 200 $log.Code "log ($($log.Body))"
    Assert-True (@($log.Json.data.items).Count -ge 3) 'company emails listed'
    Assert-True (@($log.Json.data.items | Where-Object { $_.recipientMasked -and $_.recipientMasked -notmatch '\*\*\*' }).Count -eq 0) 'addresses masked'
    Assert-True ($log.Body -notmatch [regex]::Escape($nt.A.Email) -and $log.Body -notmatch '(?i)password') 'no full address or secret'
    Assert-Equal 404 (Invoke-NtAs $nt.Config POST "$ntBase/emails/$([guid]::NewGuid())/retry").Code 'unknown email'
    $sent = Get-NtScalar "select id from notification.email_messages where organization_id = '$($nt.Company)' and status = 'Sent' limit 1;"
    Assert-NtError (Invoke-NtAs $nt.Config POST "$ntBase/emails/$sent/retry") 409 'notification.email_not_failed' 'retry of a sent email'
}

Invoke-TestCase 'NT-14' 'Menu: Notification templates (70) and Email delivery log (80) under Administration with the Notification permissions; both routes registered' {
    Assert-Equal 'administration.email-log|/administration/email-log|notification.delivery.view|80,administration.notification-templates|/administration/notification-templates|notification.template.view|70' (
        (Invoke-Sql "select code||'|'||route||'|'||permission_key||'|'||sort_order from useradmin.menu_items where code in ('administration.notification-templates','administration.email-log') order by code;" -Scalar -Database 'nexora_useradmin') -join ',') 'menu items'
    $menu = (Invoke-NtAs $nt.Config GET "$GatewayUrl/api/v1/me/permissions").Json.data.menu
    $routes = @($menu | ForEach-Object { $_; $_.children } | ForEach-Object { $_.route })
    Assert-True ($routes -contains '/administration/notification-templates' -and $routes -contains '/administration/email-log') 'visible to a holder'
}

if ($IncludeOutageTests) {
    Invoke-TestCase 'NT-15' 'Outage: SMTP unreachable - attempts with back-off end Failed; after the transport works again an administrator retry sends it' {
        Stop-NtNotificationService
        $script:notificationService = Start-TestService 'notification-nt15' $NotificationProject 7191 (Get-NotificationTestSettings -Smtp)
        Wait-NtNotificationService
        try {
            Send-NtRequest 'report.ready' @($nt.Config.Id) -Model @{ reportName = 'RT smtp'; fileName = 'x.csv'; expiresAt = '2026-12-05' } | Out-Null
            Wait-Until { (Get-NtScalar "select status||'|'||attempts from notification.email_messages where recipient_user_id = '$($nt.Config.Id)' and type_code = 'report.ready';") -eq 'Failed|4' } 90 'failed after four attempts'
            Assert-True ((Get-NtScalar "select last_error from notification.email_messages where recipient_user_id = '$($nt.Config.Id)' and type_code = 'report.ready';") -ne '') 'last error stored'
        }
        finally {
            Stop-NtNotificationService
            $script:notificationService = Start-TestService 'notification-nt15b' $NotificationProject 7191 (Get-NotificationTestSettings)
            Wait-NtNotificationService
        }
        $id = Get-NtScalar "select id from notification.email_messages where recipient_user_id = '$($nt.Config.Id)' and type_code = 'report.ready';"
        $retry = Invoke-NtAs $nt.Config POST "$ntBase/emails/$id/retry"
        Assert-Equal 200 $retry.Code "retry ($($retry.Body))"
        Wait-Until { (Get-NtScalar "select status from notification.email_messages where id = '$id';") -eq 'Sent' } 60 'sent after the retry'
        Wait-Until { (Get-SqlScalar "select count(*) from audit.audit_records where action = 'notification.email.retried' and entity_id = '$id';" 'nexora_audit') -eq '1' } 30 'retry audited'
    }

    Invoke-TestCase 'NT-16' 'Outage: Notification stopped while an approval starts - after the restart the approver is notified (message waited in the queue)' {
        $before = Get-NtCount $nt.A 'approval.requested'
        Stop-NtNotificationService
        try {
            Submit-NtJournal 800 | Out-Null
            Start-Sleep -Seconds 3
        }
        finally {
            $script:notificationService = Start-TestService 'notification-nt16' $NotificationProject 7191 (Get-NotificationTestSettings)
            Wait-NtNotificationService
        }
        Wait-Until { (Get-NtCount $nt.A 'approval.requested') -eq ($before + 1) } 90 'notified after the restart'
    }

    Invoke-TestCase 'NT-17' 'Outage: User Administration stopped while a notification for permission holders arrives - the message is retried and delivered after the restart' {
        Initialize-NtMessageTemplate
        $before = Get-NtCount $nt.Viewer 'projection.drift'
        $uaProject = Join-Path $NexoraApiRoot 'src\Services\UserAdmin\Nexora.UserAdmin.Api'
        Stop-TestService $script:userAdmin
        try {
            Send-NtRequest 'projection.drift' -Permission 'accounts.posting-exception.view' -Model @{ companyName = "RT notify $ntTag"; differences = '9' } | Out-Null
            Start-Sleep -Seconds 4
            Assert-Equal $before (Get-NtCount $nt.Viewer 'projection.drift') 'nothing delivered while User Administration is down'
        }
        finally {
            $script:userAdmin = Start-TestService 'useradmin-nt17' $uaProject 7121 $testRetries
            Wait-Until { (Invoke-Api GET "$UserAdminUrl/health/ready" -NoAuth).Code -eq 200 } 90 'User Administration readiness'
        }
        Wait-Until { (Get-NtCount $nt.Viewer 'projection.drift') -eq ($before + 1) } 120 'delivered after the restart'
    }
}
