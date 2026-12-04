<#
.SYNOPSIS
    UI refinement runtime tests (Phase1_NextStep_Plan.md, checkpoint C1). Dot-sourced by Invoke-RuntimeTests.ps1.

.DESCRIPTION
    UR-01..UR-06: the user list's row version (row deactivate/reactivate with optimistic concurrency); the display
    preferences endpoint (date format and time zone for any signed-in user, following organisation/global changes);
    profile pictures (signature check, size limit, own vs other users, audit without image data); the Audit service's
    user directory (names in search, detail and export, search and sort by user, display-name updates) and its resync
    when the directory is empty at start-up.

    Test users sign in with a PasswordHasher V3 hash written by SQL; passwords stay in variables and are never printed.

    Author: admin@nexroa.com
    Copyright: (c) 2026 NEXORA
#>

$urTag = [guid]::NewGuid().ToString('N').Substring(0, 6)
$ur = @{}
# 1 × 1 transparent PNG.
$urPng = 'iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg=='

function Get-UrScalar([string] $Sql, [string] $Database = 'nexora_useradmin') { Get-SqlScalar $Sql $Database }

function Invoke-UrAs($User, [string] $Method, [string] $Url, [string] $Body = $null) {
    if ($null -eq $User) { return Invoke-Api $Method $Url $Body }
    Invoke-Api $Method $Url $Body @{ Authorization = "Bearer $($User.Token)" } -NoAuth
}

function Assert-UrError($Response, [int] $Code, [string] $ErrorCode, [string] $What) {
    Assert-Equal $Code $Response.Code "$What status ($($Response.Body))"
    Assert-True (@($Response.Json.errors | ForEach-Object code) -contains $ErrorCode) "$What error code $ErrorCode ($($Response.Body))"
}

# A user with the given permissions (no role when empty) who is signed in.
function New-UrUser([string] $Name, [string[]] $Permissions) {
    $username = "rt.$urTag.$Name"
    $body = @{ username = $username; email = "$username@rt.nexora.local"; firstName = 'RT'; lastName = $Name; organizationIds = @($ur.Company); defaultOrganizationId = $ur.Company }
    $r = Invoke-Api POST "$UserAdminUrl/api/v1/users" ($body | ConvertTo-Json -Compress)
    Assert-Equal 201 $r.Code "create $username ($($r.Body))"
    $id = $r.Json.data.id
    Wait-Until { (Get-UrScalar "select identity_status from useradmin.users where id = '$id';") -eq 'Provisioned' } 30 "provisioning of $username"
    if ($Permissions.Count -gt 0) {
        $role = (Invoke-Api POST "$UserAdminUrl/api/v1/roles" (@{ code = "RT_UR_$($urTag)_$Name".ToUpper(); name = "RT ui $urTag $Name" } | ConvertTo-Json -Compress)).Json.data
        Assert-Equal 200 (Invoke-Api PUT "$UserAdminUrl/api/v1/roles/$($role.id)/permissions" (@{ permissionKeys = $Permissions; rowVersion = $role.rowVersion } | ConvertTo-Json -Compress)).Code "permissions of $Name"
        Assert-Equal 200 (Invoke-Api PUT "$UserAdminUrl/api/v1/users/$id/roles" (@{ organizationId = $ur.Company; roleIds = @($role.id) } | ConvertTo-Json -Compress)).Code "role of $Name"
    }
    $password = New-PolicyPassword
    Invoke-Sql "update identity.user_credentials set password_hash = '$(New-PasswordHashV3 $password)', must_change_password = false where user_id = '$id';" -Database 'nexora_identity' | Out-Null
    $login = Invoke-Login $username $password
    Assert-Equal 200 $login.Code "login of $username"
    [pscustomobject]@{ Id = $id; Username = $username; Token = $login.Json.data.accessToken }
}

function Get-UrAuditMetadata([string] $Action, [string] $EntityId) {
    Get-UrScalar "select coalesce(metadata::text, '') from audit.audit_records where action = '$Action' and entity_id = '$EntityId' order by sequence_number desc limit 1;" 'nexora_audit'
}

function Set-OrgDateFormat($Value) {
    if ($null -eq $Value) { return Invoke-Api DELETE "$ConfigUrl/api/v1/settings/general.date-format?scope=Organization" }
    $current = (Invoke-Api GET "$ConfigUrl/api/v1/settings/effective").Json.data.settings | Where-Object key -eq 'general.date-format'
    $body = @{ scope = 'Organization'; value = $Value }
    if ($current.organization) { $body.rowVersion = $current.organization.rowVersion }
    Invoke-Api PUT "$ConfigUrl/api/v1/settings/general.date-format" ($body | ConvertTo-Json -Compress)
}

Write-Host "`n[UR] UI refinements: row actions, display preferences, profile pictures, audit user names" -ForegroundColor Cyan

Invoke-TestCase 'UR-01' 'User list rows carry the row version: deactivate/reactivate from the list; a stale version is refused (409)' {
    $ur.Company = Get-UrScalar "select id from useradmin.organization_units where code = 'NEXORA-TRADING';"
    $ur.Plain = New-UrUser 'plain' @()
    # New-UrUser signs the user in; the login is projected asynchronously (UserLoginRecordedV1 → last_login_at) and
    # changes the row version. Read the row only after that, or the deactivate below rightly answers 409.
    Wait-Until { (Get-UrScalar "select count(*) from useradmin.users where id = '$($ur.Plain.Id)' and last_login_at is not null;") -eq '1' } 30 'login projection of the plain user'
    $row = @((Invoke-Api GET "$GatewayUrl/api/v1/users?username=rt.$urTag.plain").Json.data.items)[0]
    Assert-True ($null -ne $row.rowVersion -and [long]$row.rowVersion -gt 0) "list row has a row version ($($row | ConvertTo-Json -Compress))"
    $deactivate = "$UserAdminUrl/api/v1/users/$($row.id)/deactivate"
    $r = Invoke-Api POST $deactivate (@{ reason = 'Runtime test of row actions'; rowVersion = [long]$row.rowVersion } | ConvertTo-Json -Compress)
    Assert-Equal 200 $r.Code "deactivate with the list's row version ($($r.Body))"
    Assert-UrError (Invoke-Api POST "$UserAdminUrl/api/v1/users/$($row.id)/reactivate" (@{ rowVersion = [long]$row.rowVersion } | ConvertTo-Json -Compress)) 409 'concurrency_conflict' 'reactivate with the stale row version'
    $fresh = @((Invoke-Api GET "$GatewayUrl/api/v1/users?username=rt.$urTag.plain").Json.data.items)[0]
    Assert-Equal 'false' $fresh.active 'list shows the new status'
    Assert-Equal 200 (Invoke-Api POST "$UserAdminUrl/api/v1/users/$($row.id)/reactivate" (@{ rowVersion = [long]$fresh.rowVersion } | ConvertTo-Json -Compress)).Code 'reactivate with the current row version'
}

Invoke-TestCase 'UR-02' 'Display preferences: any signed-in user reads the date format and time zone; organisation changes apply at once' {
    $ur.NoRole = New-UrUser 'norole' @()
    Assert-Equal 403 (Invoke-UrAs $ur.NoRole GET "$GatewayUrl/api/v1/settings/effective").Code 'effective settings still need config.setting.view'
    $r = Invoke-UrAs $ur.NoRole GET "$GatewayUrl/api/v1/settings/display"
    Assert-Equal 200 $r.Code "display preferences without any permission ($($r.Body))"
    Assert-Equal "$($ur.Company)" "$($r.Json.data.organizationId)" 'active organisation'
    Assert-True ([string]$r.Json.data.timeZone -ne '') 'time zone present'
    try {
        Assert-Equal 200 (Set-OrgDateFormat 'yyyy-MM-dd').Code 'organisation date format set'
        Assert-Equal 'yyyy-MM-dd' (Invoke-UrAs $ur.NoRole GET "$GatewayUrl/api/v1/settings/display").Json.data.dateFormat 'new format served immediately'
    }
    finally { Set-OrgDateFormat $null | Out-Null }
    Assert-True ((Invoke-UrAs $ur.NoRole GET "$GatewayUrl/api/v1/settings/display").Json.data.dateFormat -ne 'yyyy-MM-dd') 'reset falls back to global/default'
}

Invoke-TestCase 'UR-03' 'Profile pictures: own upload/read/remove; type checked by file signature; size limit; others need admin.user.view; audited without image data' {
    $me = "$GatewayUrl/api/v1/me/avatar"
    $u = $ur.NoRole
    Assert-Equal 404 (Invoke-UrAs $u GET $me).Code 'no picture yet'
    $r = Invoke-UrAs $u PUT $me (@{ contentType = 'image/png'; data = $urPng } | ConvertTo-Json -Compress)
    Assert-Equal 200 $r.Code "upload ($($r.Body))"
    $get = Invoke-UrAs $u GET $me
    Assert-Equal 200 $get.Code 'own picture'
    Assert-True ($get.Head -match '(?im)^Content-Type:\s*image/png') 'served as image/png'
    Assert-True ($get.Head -match '(?im)^X-Content-Type-Options:\s*nosniff') 'never sniffed'
    Assert-UrError (Invoke-UrAs $u PUT $me (@{ contentType = 'image/jpeg'; data = $urPng } | ConvertTo-Json -Compress)) 400 'avatar.type_invalid' 'declared type differs from the file'
    $text = [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes('<svg onload="alert(1)"/>'))
    Assert-UrError (Invoke-UrAs $u PUT $me (@{ contentType = 'image/png'; data = $text } | ConvertTo-Json -Compress)) 400 'avatar.type_invalid' 'not an image'
    Assert-UrError (Invoke-UrAs $u PUT $me (@{ contentType = 'image/svg+xml'; data = $text } | ConvertTo-Json -Compress)) 400 'avatar.type_invalid' 'SVG not accepted'
    Assert-UrError (Invoke-UrAs $u PUT $me (@{ contentType = 'image/png'; data = 'not base64!' } | ConvertTo-Json -Compress)) 400 'avatar.data_invalid' 'invalid base64'
    $big = [byte[]]::new(210000); [Array]::Copy([Convert]::FromBase64String($urPng), $big, 67)
    Assert-UrError (Invoke-UrAs $u PUT $me (@{ contentType = 'image/png'; data = [Convert]::ToBase64String($big) } | ConvertTo-Json -Compress)) 400 'avatar.too_large' 'larger than Profile:MaxAvatarBytes'
    Assert-Equal 200 (Invoke-Api GET "$GatewayUrl/api/v1/users/$($u.Id)/avatar").Code 'administrator reads another user''s picture'
    Assert-UrError (Invoke-UrAs $u GET "$GatewayUrl/api/v1/users/$($ur.Plain.Id)/avatar") 403 'FORBIDDEN' 'other users'' pictures need admin.user.view'
    Wait-Until { (Get-UrAuditMetadata 'admin.user.avatar-changed' $u.Id) -ne '' } 30 'upload audited'
    $metadata = Get-UrAuditMetadata 'admin.user.avatar-changed' $u.Id
    Assert-True ($metadata -match '"bytes"' -and $metadata -notmatch [regex]::Escape($urPng.Substring(0, 20))) "audit metadata without image data ($metadata)"
    Assert-Equal 200 (Invoke-UrAs $u DELETE $me).Code 'remove'
    Assert-Equal 404 (Invoke-UrAs $u GET $me).Code 'gone'
    Wait-Until { [int](Get-UrScalar "select count(*) from audit.audit_records where action = 'admin.user.avatar-removed' and entity_id = '$($u.Id)';" 'nexora_audit') -ge 1 } 30 'removal audited'
}

Invoke-TestCase 'UR-04' 'Audit user directory: names in search, detail and export; search and sort by user; display-name changes follow' {
    $u = $ur.NoRole
    Wait-Until { (Get-UrScalar "select username from audit.user_directory where user_id = '$($u.Id)';" 'nexora_audit') -eq $u.Username } 30 'new user in the directory (UserCreatedV1)'
    $window = "from=$([uri]::EscapeDataString((Get-Date).ToUniversalTime().AddHours(-2).ToString('o')))&to=$([uri]::EscapeDataString((Get-Date).ToUniversalTime().AddMinutes(5).ToString('o')))"
    $r = Invoke-Api GET "$AuditUrl/api/v1/audit/records?$window&userId=$($u.Id)&pageSize=100"
    Assert-True (@($r.Json.data.items).Count -gt 0) "records of the user ($($r.Body))"
    Assert-True (@($r.Json.data.items | Where-Object { $_.username -ne $u.Username }).Count -eq 0) 'every row shows the username'
    $detail = Invoke-Api GET "$AuditUrl/api/v1/audit/records/$(@($r.Json.data.items)[0].id)"
    Assert-Equal $u.Username $detail.Json.data.username 'detail shows the username'
    $byName = Invoke-Api GET "$AuditUrl/api/v1/audit/records?$window&search=$($u.Username)&pageSize=100"
    Assert-True (@($byName.Json.data.items | Where-Object userId -eq $u.Id).Count -gt 0) 'table search finds records by acting username'
    $sorted = Invoke-Api GET "$AuditUrl/api/v1/audit/records?$window&sortBy=user&sortDirection=asc&pageSize=100"
    Assert-Equal 200 $sorted.Code "sort by user ($($sorted.Body))"
    # The database collation decides the order of names; check it against the database itself, and that rows without a
    # known user come last in ascending order.
    $known = @($sorted.Json.data.items | ForEach-Object { [bool]$_.username })
    $firstUnknown = [array]::IndexOf($known, $false)
    Assert-True ($firstUnknown -lt 0 -or @($known[$firstUnknown..($known.Count - 1)] | Where-Object { $_ }).Count -eq 0) 'rows without a known user sort last'
    $names = @($sorted.Json.data.items | Where-Object { $_.username } | ForEach-Object username | Select-Object -Unique)
    if ($names.Count -gt 1) {
        $list = ($names | ForEach-Object { "('$_')" }) -join ','
        $dbOrder = @(Invoke-Sql "select n from (values $list) v(n) order by n;" -Scalar -Database 'nexora_audit' | ForEach-Object { "$_".Trim() } | Where-Object { $_ })
        Assert-Equal ($dbOrder -join ',') ($names -join ',') 'usernames in database collation order'
    }
    $e = Invoke-Api GET "$AuditUrl/api/v1/audit/records/export?$window&userId=$($u.Id)"
    Assert-True (@($e.Json.data.rows | Where-Object { $_.username -ne $u.Username }).Count -eq 0) 'export rows carry the username'

    $user = (Invoke-Api GET "$UserAdminUrl/api/v1/users/$($u.Id)").Json.data
    $update = @{ email = $user.email; firstName = 'Renamed'; lastName = $user.lastName; phone = $user.phone; defaultOrganizationId = $user.defaultOrganizationId; rowVersion = $user.rowVersion }
    Assert-Equal 200 (Invoke-Api PUT "$UserAdminUrl/api/v1/users/$($u.Id)" ($update | ConvertTo-Json -Compress)).Code 'rename'
    Wait-Until { (Get-UrScalar "select display_name from audit.user_directory where user_id = '$($u.Id)';" 'nexora_audit') -like 'Renamed*' } 30 'display name follows UserUpdatedV1'
}

Invoke-TestCase 'UR-05' 'Directory resync: an empty directory at start-up is refilled from User Administration (UserDirectoryEntriesV1)' {
    $auditProject = Join-Path $NexoraApiRoot 'src\Services\Audit\Nexora.Audit.Api'
    $expected = [int](Get-UrScalar 'select count(*) from useradmin.users;')
    Stop-TestService $script:auditService
    Wait-Until { -not (Test-NexoraPortInUse 7131) } 30 'Audit stopped'
    try {
        Invoke-Sql 'delete from audit.user_directory;' -Database 'nexora_audit' | Out-Null
        $script:auditService = Start-TestService 'audit-resync' $auditProject 7131 $testRetries
        Wait-Until { (Invoke-Api GET "$AuditUrl/health/ready" -NoAuth).Code -eq 200 } 60 'Audit readiness'
        Wait-Until { [int](Get-UrScalar 'select count(*) from audit.user_directory;' 'nexora_audit') -ge $expected } 60 "directory refilled ($expected users)"
        Assert-Equal 'admin' (Get-UrScalar "select d.username from audit.user_directory d where d.user_id = '$((Get-UrScalar 'select id from useradmin.users where system_defined;'))';" 'nexora_audit') 'bootstrap administrator present'
    }
    finally {
        Stop-TestService $script:auditService
        Wait-Until { -not (Test-NexoraPortInUse 7131) } 30 'Audit stopped'
        $script:auditService = Start-TestService 'audit' $auditProject 7131 $testRetries
        Wait-Until { (Invoke-Api GET "$AuditUrl/health/ready" -NoAuth).Code -eq 200 } 60 'Audit readiness'
    }
}

Invoke-TestCase 'UR-06' 'Audit runtime role may read, insert and update the directory but not delete from it' {
    $grants = Get-UrScalar "select string_agg(privilege_type, ',' order by privilege_type) from information_schema.role_table_grants where grantee = 'nexora_audit_app' and table_schema = 'audit' and table_name = 'user_directory';" 'nexora_audit'
    Assert-Equal 'INSERT,SELECT,UPDATE' $grants 'least privilege on audit.user_directory'
}
