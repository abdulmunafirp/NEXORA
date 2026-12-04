<#
.SYNOPSIS
    User Administration user API runtime tests (UserManagement.md §2, Sprint 3 checkpoint C1). Dot-sourced by
    Invoke-RuntimeTests.ps1.

.DESCRIPTION
    Live-stack checks of the user module: create → Identity provisioning round trip, uniqueness, assignment rules,
    edits with optimistic concurrency, assignment replacement, deactivation / reactivation (Identity sessions and
    login), self-deactivation, search and the own-profile endpoints. Every action is checked in the audit trail.

    Test users log in with a password hash written by SQL (PasswordHasher V3), because the administrator
    "set temporary password" endpoint arrives in checkpoint C2. Passwords stay in variables and are never printed.

    Author: admin@nexroa.com
    Copyright: (c) 2026 NEXORA
#>

$uaDb = 'nexora_useradmin'
$usTag = [guid]::NewGuid().ToString('N').Substring(0, 6)
$usersApi = "$UserAdminUrl/api/v1/users"
$us = @{}

function Get-UsScalar([string] $Sql) { Get-SqlScalar $Sql $uaDb }

function Get-OrgId([string] $Code) { Get-UsScalar "select id from useradmin.organization_units where code = '$Code';" }

function New-ApiUser([string] $Name, [string[]] $Organizations, [string] $Default = $Organizations[0], [string] $BaseUrl = $UserAdminUrl, [string] $Email = $null) {
    $body = @{
        username = "rt.$usTag.$Name"; email = $(if ($Email) { $Email } else { "rt.$usTag.$Name@rt.nexora.local" })
        firstName = 'RT'; lastName = $Name; phone = '+971 4 000 0000'
        organizationIds = @($Organizations); defaultOrganizationId = $Default
    } | ConvertTo-Json -Compress
    Invoke-Api POST "$BaseUrl/api/v1/users" $body
}

function Wait-Provisioned([string] $UserId) {
    Wait-Until { (Get-UsScalar "select identity_status from useradmin.users where id = '$UserId';") -eq 'Provisioned' } 30 "identity provisioning of $UserId"
}

# Gives a provisioned test user a known password (no forced change) so it can log in.
function Set-TestPassword([string] $UserId) {
    $password = New-PolicyPassword
    Invoke-Sql "update identity.user_credentials set password_hash = '$(New-PasswordHashV3 $password)', must_change_password = false where user_id = '$UserId';" -Database 'nexora_identity' | Out-Null
    return $password
}

function Get-User([string] $Id) { (Invoke-Api GET "$usersApi/$Id").Json.data }

function Assert-ApiError($Response, [int] $Code, [string] $ErrorCode, [string] $What) {
    Assert-Equal $Code $Response.Code "$What status ($($Response.Body))"
    Assert-True (@($Response.Json.errors | ForEach-Object code) -contains $ErrorCode) "$What error code $ErrorCode ($($Response.Body))"
}

function Get-UserAudit([string] $Action, [string] $UserId) {
    [int](Get-SqlScalar "select count(*) from audit.audit_records where action = '$Action' and entity_id = '$UserId';" 'nexora_audit')
}

function Get-Organizations-Audit([string] $UserId) {
    (Invoke-Sql "select previous_values::text||' '||new_values::text from audit.audit_records where action = 'admin.user.organizations-changed' and entity_id = '$UserId';" -Scalar -Database 'nexora_audit') -join ' '
}
Write-Host "`n[US] User Administration: users" -ForegroundColor Cyan

Invoke-TestCase 'US-01' 'Create through the gateway: 201 Pending, Identity provisions within one round trip, audited, no password yet' {
    $us.Company = Get-OrgId 'NEXORA-TRADING'
    $r = New-ApiUser 'alpha' @($us.Company) -BaseUrl $GatewayUrl
    Assert-Equal 201 $r.Code "create ($($r.Body))"
    $user = $r.Json.data
    Assert-Equal "rt.$usTag.alpha|Pending|true|RT alpha" "$($user.username)|$($user.identityStatus)|$($user.active)|$($user.displayName)" 'created user'
    Assert-Equal "NEXORA-TRADING|True" "$(@($user.organizations)[0].code)|$(@($user.organizations)[0].isDefault)" 'assignment'
    Assert-Equal "/api/v1/users/$($user.id)" (($r.Head -split "`n" | Where-Object { $_ -match '^Location:' }) -replace '^Location:\s*', '').Trim() 'Location header'
    Wait-Provisioned $user.id
    Assert-Equal "rt.$usTag.alpha|true|true|$($us.Company)" (Get-SqlScalar "select u.username||'|'||u.active||'|'||c.must_change_password||'|'||array_to_string(u.organization_ids, ',') from identity.identity_users u join identity.user_credentials c using (user_id) where u.user_id = '$($user.id)';" 'nexora_identity') 'Identity copy'
    Assert-Equal '' (Get-SqlScalar "select coalesce(password_hash, '') from identity.user_credentials where user_id = '$($user.id)';" 'nexora_identity') 'no password until a temporary one is set'
    $login = Invoke-Login $user.username 'Any-Passw0rd!x'
    Assert-Equal 401 $login.Code 'login without a password'
    Assert-Equal 'PasswordNotSet' (Get-SqlScalar "select result from identity.login_attempts where user_id = '$($user.id)' order by occurred_at desc limit 1;" 'nexora_identity') 'history reason'
    Wait-Until { (Get-UserAudit 'admin.user.created' $user.id) -eq 1 } 30 'creation audited'
    $values = Get-SqlScalar "select new_values::text from audit.audit_records where action = 'admin.user.created' and entity_id = '$($user.id)';" 'nexora_audit'
    Assert-True ($values -match $us.Company -and $values -notmatch '(?i)passw') 'audit new values carry the assignment and no password field'
    Assert-Equal $AdminUserId (Get-SqlScalar "select user_id from audit.audit_records where action = 'admin.user.created' and entity_id = '$($user.id)';" 'nexora_audit') 'acting user is the administrator'
    $us.Alpha = $user
}

Invoke-TestCase 'US-02' 'Uniqueness and format: duplicate username or email in any case -> 409; invalid username or email -> 400' {
    $dupUser = Invoke-Api POST $usersApi (@{ username = "RT.$usTag.ALPHA"; email = "other.$usTag@rt.nexora.local"; firstName = 'RT'; lastName = 'dup'; organizationIds = @($us.Company); defaultOrganizationId = $us.Company } | ConvertTo-Json -Compress)
    Assert-ApiError $dupUser 409 'user.username_duplicate' 'username in another case'
    $dupMail = New-ApiUser 'beta' @($us.Company) -Email "RT.$usTag.ALPHA@RT.NEXORA.LOCAL"
    Assert-ApiError $dupMail 409 'user.email_duplicate' 'email in another case'
    $badName = Invoke-Api POST $usersApi (@{ username = 'a b'; email = "bad.$usTag@rt.nexora.local"; firstName = 'RT'; lastName = 'bad'; organizationIds = @($us.Company); defaultOrganizationId = $us.Company } | ConvertTo-Json -Compress)
    Assert-ApiError $badName 400 'user.username_invalid' 'invalid username'
    Assert-ApiError (New-ApiUser 'gamma' @($us.Company) -Email 'not-an-email') 400 'user.email_invalid' 'invalid email'
}

Invoke-TestCase 'US-03' 'Assignments: only active financial entities; the default must be assigned; at least one -> 400 otherwise' {
    $co2 = Invoke-Api POST "$UserAdminUrl/api/v1/organizations" (@{ typeId = (Get-UsScalar "select id from useradmin.organization_unit_types where code = 'COMPANY';"); parentId = (Get-OrgId 'NEXORA-HOLDINGS'); code = "RT-$usTag-CO2"; name = 'RT second company'; baseCurrencyCode = 'USD' } | ConvertTo-Json -Compress)
    Assert-Equal 201 $co2.Code "second company ($($co2.Body))"
    $us.Company2 = $co2.Json.data.id
    $co3 = Invoke-Api POST "$UserAdminUrl/api/v1/organizations" (@{ typeId = $co2.Json.data.typeId; parentId = $co2.Json.data.parentId; code = "RT-$usTag-CO3"; name = 'RT inactive company'; baseCurrencyCode = 'USD' } | ConvertTo-Json -Compress)
    Assert-Equal 200 (Invoke-Api POST "$UserAdminUrl/api/v1/organizations/$($co3.Json.data.id)/deactivate" (@{ rowVersion = $co3.Json.data.rowVersion } | ConvertTo-Json -Compress)).Code 'deactivate the third company'
    Assert-ApiError (New-ApiUser 'branch' @((Get-OrgId 'HQ'))) 400 'user.organization_invalid' 'branch (not a financial entity)'
    Assert-ApiError (New-ApiUser 'inactive' @($co3.Json.data.id)) 400 'user.organization_invalid' 'inactive company'
    Assert-ApiError (New-ApiUser 'unknown' @([guid]::NewGuid().ToString())) 400 'user.organization_invalid' 'unknown organisation'
    Assert-ApiError (New-ApiUser 'nodefault' @($us.Company) -Default $us.Company2) 400 'user.default_organization_not_assigned' 'default outside the set'
    $none = Invoke-Api POST $usersApi (@{ username = "rt.$usTag.none"; email = "rt.$usTag.none@rt.nexora.local"; firstName = 'RT'; lastName = 'none'; organizationIds = @(); defaultOrganizationId = $us.Company } | ConvertTo-Json -Compress)
    Assert-ApiError $none 400 'user.organization_required' 'no organisation'
}

Invoke-TestCase 'US-04' 'Edit: profile and default change, Identity copy updated, audited with previous/new; username immutable; stale row version and taken email -> 409' {
    $user = Get-User $us.Alpha.id
    $body = @{ username = 'ignored.rename'; email = "rt.$usTag.alpha2@rt.nexora.local"; firstName = 'Alpha'; lastName = 'Tester'; phone = '+971 4 111 1111'; defaultOrganizationId = $us.Company; rowVersion = $user.rowVersion } | ConvertTo-Json -Compress
    $r = Invoke-Api PUT "$usersApi/$($user.id)" $body
    Assert-Equal 200 $r.Code "edit ($($r.Body))"
    Assert-Equal "rt.$usTag.alpha|Alpha Tester|rt.$usTag.alpha2@rt.nexora.local" "$($r.Json.data.username)|$($r.Json.data.displayName)|$($r.Json.data.email)" 'username unchanged, profile changed'
    Assert-True ($r.Json.data.rowVersion -ne $user.rowVersion) 'row version changed'
    Wait-Until { (Get-SqlScalar "select display_name from identity.identity_users where user_id = '$($user.id)';" 'nexora_identity') -eq 'Alpha Tester' } 30 'UserUpdatedV1 reached Identity'
    Wait-Until { (Get-UserAudit 'admin.user.updated' $user.id) -eq 1 } 30 'edit audited'
    $diff = Get-SqlScalar "select (previous_values->>'firstName')||'|'||(new_values->>'firstName')||'|'||(new_values ? 'username')::text from audit.audit_records where action = 'admin.user.updated' and entity_id = '$($user.id)';" 'nexora_audit'
    Assert-Equal 'RT|Alpha|false' $diff 'changed fields only, previous and new'
    Assert-ApiError (Invoke-Api PUT "$usersApi/$($user.id)" $body) 409 'concurrency_conflict' 'stale row version'
    $other = New-ApiUser 'delta' @($us.Company)
    Assert-Equal 201 $other.Code "second user ($($other.Body))"
    $us.Delta = $other.Json.data
    $fresh = Get-User $user.id
    $taken = @{ email = $us.Delta.email.ToUpper(); firstName = 'Alpha'; lastName = 'Tester'; phone = $null; defaultOrganizationId = $us.Company; rowVersion = $fresh.rowVersion } | ConvertTo-Json -Compress
    Assert-ApiError (Invoke-Api PUT "$usersApi/$($user.id)" $taken) 409 'user.email_duplicate' 'email of another user'
}

Invoke-TestCase 'US-05' 'Replace assignments: second company as default (exactly one default row), Identity copy updated, audited; stale -> 409' {
    $user = Get-User $us.Alpha.id
    $body = @{ organizationIds = @($us.Company, $us.Company2); defaultOrganizationId = $us.Company2; rowVersion = $user.rowVersion } | ConvertTo-Json -Compress
    $r = Invoke-Api PUT "$usersApi/$($user.id)/organizations" $body
    Assert-Equal 200 $r.Code "replace ($($r.Body))"
    Assert-Equal "$($us.Company2)" "$($r.Json.data.defaultOrganizationId)" 'new default'
    Assert-Equal '2|1' (Get-UsScalar "select count(*)||'|'||count(*) filter (where is_default) from useradmin.user_organizations where user_id = '$($user.id)';") 'two assignments, one default'
    Assert-ApiError (Invoke-Api PUT "$usersApi/$($user.id)/organizations" $body) 409 'concurrency_conflict' 'stale row version'
    Wait-Until { (Get-SqlScalar "select cardinality(organization_ids)||'|'||default_organization_id from identity.identity_users where user_id = '$($user.id)';" 'nexora_identity') -eq "2|$($us.Company2)" } 30 'Identity assignments updated'
    $user = Get-User $user.id
    $back = Invoke-Api PUT "$usersApi/$($user.id)/organizations" (@{ organizationIds = @($us.Company); defaultOrganizationId = $us.Company; rowVersion = $user.rowVersion } | ConvertTo-Json -Compress)
    Assert-Equal 200 $back.Code "back to one company ($($back.Body))"
    Assert-Equal '1|1' (Get-UsScalar "select count(*)||'|'||count(*) filter (where is_default) from useradmin.user_organizations where user_id = '$($user.id)';") 'one assignment, one default'
    Wait-Until { (Get-UserAudit 'admin.user.organizations-changed' $user.id) -eq 2 } 30 'assignment changes audited'
    Assert-True ((Get-Organizations-Audit $user.id) -match [regex]::Escape($us.Company2)) 'previous/new sets recorded'
}


Invoke-TestCase 'US-06' 'Deactivate: reason required, status Inactive, Identity revokes the sessions and refuses login, audited; repeat -> 409' {
    $uid = $us.Delta.id
    Wait-Provisioned $uid
    $password = Set-TestPassword $uid
    $login = Invoke-Login $us.Delta.username $password
    Assert-Equal 200 $login.Code 'login before deactivation'
    # The login reaches User Administration asynchronously (UserLoginRecordedV1 -> last_login_at) and changes the row
    # version; read the user only after it is recorded, or the deactivation can meet a stale row version (409).
    Wait-Until { (Get-SqlScalar "select (last_login_at is not null)::text from useradmin.users where id = '$uid';" 'nexora_useradmin') -eq 'true' } 30 'login recorded by User Administration'
    $user = Get-User $uid
    Assert-ApiError (Invoke-Api POST "$usersApi/$uid/deactivate" (@{ reason = 'short'; rowVersion = $user.rowVersion } | ConvertTo-Json -Compress)) 400 'user.deactivation_reason_invalid' 'reason too short'
    $r = Invoke-Api POST "$usersApi/$uid/deactivate" (@{ reason = 'Left the company (runtime test)'; rowVersion = $user.rowVersion } | ConvertTo-Json -Compress)
    Assert-Equal 200 $r.Code "deactivate ($($r.Body))"
    Assert-Equal 'false|Left the company (runtime test)' "$($r.Json.data.active)|$($r.Json.data.deactivatedReason)" 'status and reason'
    Wait-Until { (Get-SqlScalar "select revoked_reason from identity.user_sessions where id = '$((ConvertFrom-Jwt $login.Json.data.accessToken 1).sid)';" 'nexora_identity') -eq 'UserDeactivated' } 30 'session revoked by Identity'
    Assert-Equal 401 (Invoke-CookieCall 'refresh' $login.Cookie).Code 'refresh after deactivation'
    Assert-Equal 'AUTH_FAILED' (Invoke-Login $us.Delta.username $password).Json.errors[0].code 'login refused (generic)'
    Assert-ApiError (Invoke-Api POST "$usersApi/$uid/deactivate" (@{ reason = 'Left the company again'; rowVersion = $r.Json.data.rowVersion } | ConvertTo-Json -Compress)) 409 'user.already_inactive' 'already inactive'
    Wait-Until { (Get-UserAudit 'admin.user.deactivated' $uid) -eq 1 } 30 'deactivation audited'
    $us.DeltaPassword = $password
}

Invoke-TestCase 'US-07' 'An administrator cannot deactivate their own account (409)' {
    $admin = Get-User $AdminUserId
    Assert-ApiError (Invoke-Api POST "$usersApi/$AdminUserId/deactivate" (@{ reason = 'Trying to lock myself out'; rowVersion = $admin.rowVersion } | ConvertTo-Json -Compress)) 409 'user.self_deactivation' 'self-deactivation'
    Assert-Equal 'true' (Get-User $AdminUserId).active 'admin still active'
}

Invoke-TestCase 'US-08' 'Reactivate: status Active, Identity accepts the login again, audited; repeat -> 409' {
    $uid = $us.Delta.id
    $user = Get-User $uid
    $r = Invoke-Api POST "$usersApi/$uid/reactivate" (@{ rowVersion = $user.rowVersion } | ConvertTo-Json -Compress)
    Assert-Equal 200 $r.Code "reactivate ($($r.Body))"
    Assert-Equal 'true' $r.Json.data.active 'status'
    Wait-Until { (Get-SqlScalar "select active from identity.identity_users where user_id = '$uid';" 'nexora_identity') -eq 't' } 30 'Identity active'
    Assert-Equal 200 (Invoke-Login $us.Delta.username $us.DeltaPassword).Code 'login after reactivation'
    Assert-ApiError (Invoke-Api POST "$usersApi/$uid/reactivate" (@{ rowVersion = (Get-User $uid).rowVersion } | ConvertTo-Json -Compress)) 409 'user.already_active' 'already active (current row version; the login projection changed it)'
    Wait-Until { (Get-UserAudit 'admin.user.reactivated' $uid) -eq 1 } 30 'reactivation audited'
}

Invoke-TestCase 'US-09' 'Search: text, status and organisation filters, paging; invalid filters -> 400; 401 without a token' {
    $r = Invoke-Api GET "$GatewayUrl/api/v1/users?search=RT.$usTag&pageSize=1"
    Assert-Equal 200 $r.Code "search through the gateway ($($r.Body))"
    Assert-Equal '1|2' "$(@($r.Json.data.items).Count)|$($r.Json.data.totalCount)" 'one item per page, two matches (case-insensitive)'
    $active = Invoke-Api GET "$usersApi`?search=$usTag&active=true&organizationId=$($us.Company)"
    Assert-Equal 2 @($active.Json.data.items).Count 'both active test users in NEXORA-TRADING'
    $other = Invoke-Api GET "$usersApi`?search=$usTag&organizationId=$($us.Company2)"
    Assert-Equal 0 @($other.Json.data.items).Count 'nobody left in the second company'
    Assert-Equal 'rt.' (@($active.Json.data.items)[0].username.Substring(0, 3)) 'ordered by username'
    Assert-Equal 400 (Invoke-Api GET "$usersApi`?active=sleeping").Code 'invalid active flag'
    Assert-Equal 400 (Invoke-Api GET "$usersApi`?pageSize=500").Code 'page size over 100'
    Assert-Equal 401 (Invoke-Api GET "$GatewayUrl/api/v1/users" -NoAuth).Code 'no token'
    Assert-Equal 404 (Invoke-Api GET "$usersApi/$([guid]::NewGuid())").Code 'unknown user'
}

Invoke-TestCase 'US-10' 'Own profile: GET /api/v1/me (assignments, active organisation from the token), PUT names/phone only, audited; stale -> 409' {
    $me = Invoke-Api GET "$GatewayUrl/api/v1/me"
    Assert-Equal 200 $me.Code "me ($($me.Body))"
    $claims = ConvertFrom-Jwt $Token 1
    Assert-Equal "admin|$($claims.org)" "$($me.Json.data.username)|$($me.Json.data.activeOrganizationId)" 'username and active organisation'
    Assert-True (@($me.Json.data.organizations | ForEach-Object code) -contains 'NEXORA-TRADING') 'assigned organisations with codes'
    $phone = "+971 4 $((Get-Random -Minimum 1000000 -Maximum 9999999))"
    $body = @{ firstName = $me.Json.data.firstName; lastName = $me.Json.data.lastName; phone = $phone; email = 'ignored@example.com'; rowVersion = $me.Json.data.rowVersion } | ConvertTo-Json -Compress
    $put = Invoke-Api PUT "$GatewayUrl/api/v1/me" $body
    Assert-Equal 200 $put.Code "update own profile ($($put.Body))"
    Assert-Equal "$phone|$($me.Json.data.email)" "$($put.Json.data.phone)|$($put.Json.data.email)" 'phone changed, email unchanged'
    Assert-ApiError (Invoke-Api PUT "$GatewayUrl/api/v1/me" $body) 409 'concurrency_conflict' 'stale row version'
    Wait-Until { [int](Get-SqlScalar "select count(*) from audit.audit_records where action = 'admin.user.profile-updated' and entity_id = '$AdminUserId' and new_values->>'phone' = '$phone';" 'nexora_audit') -eq 1 } 30 'own profile change audited'
    Assert-Equal 401 (Invoke-Api GET "$GatewayUrl/api/v1/me" -NoAuth).Code 'no token'
}
