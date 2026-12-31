<#
.SYNOPSIS
    Role and permission runtime tests (RolePermissionManagement.md §2, Sprint 4). Dot-sourced by Invoke-RuntimeTests.ps1.

.DESCRIPTION
    Part 1 (checkpoint C1): permission catalogue registration, System Administrator seeding and protection, roles,
    the permission matrix, user roles per organisation, the last-System-Administrator rule, menu configuration,
    /api/v1/me/permissions and the gRPC PermissionService (AZ-01..AZ-09). Part 2 (C2, AZ-10..AZ-15): catalogues of
    every service, 403 FORBIDDEN + one denial audit per request in every service (HTTP and gRPC), changes effective on
    the next request without a new login, the last System Administrator on deactivation, and (with
    -IncludeOutageTests) Redis down -> gRPC fallback, Redis and User Administration down -> 503 AUTHORIZATION_UNAVAILABLE.

    Catalogue events are built from a captured Wolverine envelope and sent to User Administration's queue. Test users
    sign in with a PasswordHasher V3 hash written by SQL; passwords stay in variables and are never printed.

    Author: admin@nexroa.com
    Copyright: (c) 2026 NEXORA
#>

$azDb = 'nexora_useradmin'
$azTag = [guid]::NewGuid().ToString('N').Substring(0, 6)
$az = @{}
$catalogQueue = 'nexora-useradmin.Nexora.Contracts.IntegrationEvents.Authorization.PermissionCatalogRegisteredV1'

function Get-AzScalar([string] $Sql) { Get-SqlScalar $Sql $azDb }

function Assert-AzError($Response, [int] $Code, [string] $ErrorCode, [string] $What) {
    Assert-Equal $Code $Response.Code "$What status ($($Response.Body))"
    Assert-True (@($Response.Json.errors | ForEach-Object code) -contains $ErrorCode) "$What error code $ErrorCode ($($Response.Body))"
}

function Get-AzAudit([string] $Action, [string] $EntityId) {
    [int](Get-SqlScalar "select count(*) from audit.audit_records where action = '$Action' and entity_id = '$EntityId';" 'nexora_audit')
}

# AZ-07 / AZ-14 need the bootstrap admin to be the only active System Administrator. Another active holder (e.g. a real
# user of this machine) would turn the expected 409 into a real removal / deactivation of the admin, so the test stops
# before changing anything (2026-11-24: AZ-07 removed the admin's role once because user 'abdul' held it too).
function Assert-OnlySystemAdministrator {
    $others = Get-AzScalar ("select string_agg(distinct u.username, ', ') from useradmin.user_roles ur join useradmin.users u on u.id = ur.user_id " +
        "where ur.role_id = '$($az.SysAdmin)' and u.active and u.id <> '$AdminUserId';")
    Assert-True ([string]::IsNullOrEmpty($others)) "precondition: the admin must be the only active System Administrator; also held by: $others (test stopped before changing anything)"
}

function Get-Role([string] $Id) { (Invoke-Api GET "$UserAdminUrl/api/v1/roles/$Id").Json.data }

# A user created through the API, provisioned by Identity, with a known password and a session token.
function New-AzUser([string] $Name) {
    $username = "rt.$azTag.$Name"
    $r = Invoke-Api POST "$UserAdminUrl/api/v1/users" (@{ username = $username; email = "$username@rt.nexora.local"; firstName = 'RT'; lastName = $Name; organizationIds = @($az.Company); defaultOrganizationId = $az.Company } | ConvertTo-Json -Compress)
    Assert-Equal 201 $r.Code "create $username ($($r.Body))"
    $id = $r.Json.data.id
    Wait-Until { (Get-AzScalar "select identity_status from useradmin.users where id = '$id';") -eq 'Provisioned' } 30 "provisioning of $username"
    $password = New-PolicyPassword
    Invoke-Sql "update identity.user_credentials set password_hash = '$(New-PasswordHashV3 $password)', must_change_password = false where user_id = '$id';" -Database 'nexora_identity' | Out-Null
    $login = Invoke-Login $username $password
    Assert-Equal 200 $login.Code "login of $username"
    [pscustomobject]@{ Id = $id; Username = $username; Password = $password; Token = $login.Json.data.accessToken }
}

function Send-Catalogue([string] $Service, [string[]] $Keys, [string] $Hash = ([guid]::NewGuid().ToString('N') + [guid]::NewGuid().ToString('N'))) {
    $msg = $script:AzTemplate | ConvertTo-Json -Depth 10 | ConvertFrom-Json
    $msg.properties | Add-Member -NotePropertyName type -NotePropertyValue 'Nexora.Contracts.IntegrationEvents.Authorization.PermissionCatalogRegisteredV1' -Force
    $payload = @{
        serviceName = $Service; catalogHash = $Hash; permissions = @($Keys | ForEach-Object { @{ key = $_; description = "RT permission $_" } })
        eventId = [guid]::NewGuid().ToString(); occurredAt = (Get-Date).ToUniversalTime().ToString('o')
    }
    Send-ToEventQueue $msg ([guid]::NewGuid().ToString()) ($payload | ConvertTo-Json -Compress -Depth 5) $catalogQueue
    return $Hash
}

Write-Host "`n[AZ] Roles and permissions" -ForegroundColor Cyan

Invoke-TestCase 'AZ-01' 'Startup: System Administrator seeded and held by the bootstrap admin; own catalogue registered; menu seeded; route registry copies identical' {
    $az.Company = Get-AzScalar "select id from useradmin.organization_units where code = 'NEXORA-TRADING';"
    $az.Holdings = Get-AzScalar "select id from useradmin.organization_units where code = 'NEXORA-HOLDINGS';"
    $az.SysAdmin = Get-AzScalar "select id from useradmin.roles where code = 'SYSTEM_ADMINISTRATOR';"
    Assert-Equal 'true|true|true' (Get-AzScalar "select is_system||'|'||grants_all||'|'||active from useradmin.roles where code = 'SYSTEM_ADMINISTRATOR';") 'protected grants-all role'
    Assert-Equal '1' (Get-AzScalar "select count(*) from useradmin.user_roles where user_id = '$AdminUserId' and role_id = '$($az.SysAdmin)' and organization_id = '$($az.Company)';") 'bootstrap admin holds System Administrator in NEXORA-TRADING'
    Assert-Equal '25|25' (Get-AzScalar "select r.permission_count||'|'||(select count(*) from useradmin.permissions where owner_service = 'nexora-useradmin' and active) from useradmin.permission_catalog_registrations r where r.service_name = 'nexora-useradmin';") 'User Administration catalogue registered (25 keys incl. admin.data-scope.view/edit since Sprint 5, admin.user/role/organization.export since the data-table work and admin.directory.resolve since Phase 3 C7, all active)'
    $codes = (Invoke-Sql "select code from useradmin.menu_items order by code;" -Scalar -Database $azDb) -join ','
    foreach ($code in 'overview', 'administration', 'administration.users', 'administration.organizations', 'administration.roles', 'administration.audit-log', 'administration.settings', 'administration.menu') { Assert-True ($codes -split ',' -contains $code) "menu item $code" }
    $app = Get-Content (Join-Path $NexoraRepoRoot 'App\src\app\routes.json') -Raw
    $embedded = Get-Content (Join-Path $NexoraApiRoot 'src\Services\UserAdmin\Nexora.UserAdmin.Infrastructure\Navigation\routes.json') -Raw
    Assert-True ($app -ceq $embedded) 'App/src/app/routes.json and the User Administration copy are identical (S4-Q2)'
}

Invoke-TestCase 'AZ-02' '/api/v1/me/permissions: the System Administrator gets every active key and the full menu; an unassigned organisation gets nothing' {
    $r = Invoke-Api GET "$GatewayUrl/api/v1/me/permissions"
    Assert-Equal 200 $r.Code "me/permissions ($($r.Body))"
    $active = [int](Get-AzScalar 'select count(*) from useradmin.permissions where active;')
    Assert-Equal $active @($r.Json.data.permissions).Count 'every active permission'
    Assert-Equal "$($az.Company)" "$($r.Json.data.organizationId)" 'organisation of the token'
    $admin = @($r.Json.data.menu | Where-Object code -eq 'administration')
    # Sprint 5 items (audit log, settings, menu) are visible once their permission is registered and active; their
    # owners (Audit, Configuration, Notification since Phase 3 C7) register asynchronously, so the expectation follows the catalogue state.
    $expected = @('administration.organizations', 'administration.users', 'administration.roles')
    foreach ($item in @(@('administration.audit-log', 'audit.record.view'), @('administration.settings', 'config.setting.view'), @('administration.menu', 'admin.menu.configure'),
            @('administration.notification-templates', 'notification.template.view'), @('administration.email-log', 'notification.delivery.view'),
            @('administration.party-migration', 'parties.migration.run'))) {
        if ((Get-AzScalar "select count(*) from useradmin.permissions where key = '$($item[1])' and active;") -eq '1') { $expected += $item[0] }
    }
    Assert-Equal ($expected -join ',') (($admin.children | ForEach-Object code) -join ',') 'Administration sub-menu in order'
    Assert-True ($expected -contains 'administration.menu') 'menu configuration item (own permission) is always present'
    $other = Invoke-Api GET "$GatewayUrl/api/v1/me/permissions?organizationId=$($az.Holdings)"
    Assert-Equal 0 @($other.Json.data.permissions).Count 'no permissions in an organisation the user is not assigned to'
    Assert-Equal 'overview' ((@($other.Json.data.menu) | ForEach-Object code) -join ',') 'only items without a permission remain'
}

Invoke-TestCase 'AZ-03' 'Catalogue registration: new keys active, unchanged hash ignored, missing keys inactive, foreign and invalid keys rejected' {
    New-CaptureQueue 'rt-capture-az' $AuditExchange
    $warm = Invoke-Api POST "$UserAdminUrl/api/v1/roles" (@{ code = "RT_WARM_$azTag"; name = "RT warm $azTag" } | ConvertTo-Json -Compress)
    Assert-Equal 201 $warm.Code "warm-up role ($($warm.Body))"
    Wait-Until { $script:AzTemplate = @(Get-CapturedMessages 'rt-capture-az') | Select-Object -First 1; $null -ne $script:AzTemplate } 20 'captured envelope template'
    Remove-CaptureQueue 'rt-capture-az'
    $service = "rt-svc-$azTag"; $view = "rt$azTag.item.view"; $edit = "rt$azTag.item.edit"
    $hash = Send-Catalogue $service @($view, $edit, 'admin.user.view', 'Not.A.Key')
    Wait-Until { (Get-AzScalar "select count(*) from useradmin.permissions where owner_service = '$service' and active;") -eq '2' } 30 'two keys registered'
    Assert-Equal 'nexora-useradmin' (Get-AzScalar "select owner_service from useradmin.permissions where key = 'admin.user.view';") 'a key owned by another service is not taken over'
    Assert-Equal '0' (Get-AzScalar "select count(*) from useradmin.permissions where key = 'Not.A.Key';") 'invalid key ignored'
    $first = Get-AzScalar "select registered_at from useradmin.permission_catalog_registrations where service_name = '$service';"
    Send-Catalogue $service @($view, $edit) $hash | Out-Null
    Start-Sleep -Seconds 3
    Assert-Equal $first (Get-AzScalar "select registered_at from useradmin.permission_catalog_registrations where service_name = '$service';") 'unchanged hash ignored (S4-Q1)'
    Send-Catalogue $service @($view) | Out-Null
    Wait-Until { (Get-AzScalar "select active from useradmin.permissions where key = '$edit';") -eq 'f' } 30 'removed key becomes inactive'
    Assert-Equal 't' (Get-AzScalar "select active from useradmin.permissions where key = '$view';") 'remaining key stays active'
    $az.View = $view; $az.Edit = $edit
}

Invoke-TestCase 'AZ-04' 'Roles: create (mixed-case code stored as typed), duplicates 409 (code ignoring case), rename with concurrency check; System Administrator protected (409)' {
    $r = Invoke-Api POST "$GatewayUrl/api/v1/roles" (@{ code = " Rt_Clerk_$azTag "; name = "RT Clerk $azTag"; description = 'Runtime test role' } | ConvertTo-Json -Compress)
    Assert-Equal 201 $r.Code "create ($($r.Body))"
    Assert-True ($r.Json.data.code -ceq "Rt_Clerk_$azTag") "code stored exactly as typed, only trimmed (got '$($r.Json.data.code)')"
    Assert-Equal 'false|true' "$($r.Json.data.isSystem)|$($r.Json.data.active)" 'not system, active'
    $az.Role = $r.Json.data
    Assert-AzError (Invoke-Api POST "$UserAdminUrl/api/v1/roles" (@{ code = "RT_CLERK_$($azTag.ToUpper())"; name = 'Other' } | ConvertTo-Json -Compress)) 409 'role.code_duplicate' 'duplicate code in another letter case'
    Assert-AzError (Invoke-Api POST "$UserAdminUrl/api/v1/roles" (@{ code = "RT_OTHER_$azTag"; name = "rt clerk $azTag".ToUpper() } | ConvertTo-Json -Compress)) 409 'role.name_duplicate' 'duplicate name in another case'
    Assert-AzError (Invoke-Api POST "$UserAdminUrl/api/v1/roles" (@{ code = 'x'; name = 'Bad code' } | ConvertTo-Json -Compress)) 400 'role.code_invalid' 'invalid code'
    $body = @{ name = "RT Clerk $azTag (renamed)"; description = 'Renamed'; rowVersion = $az.Role.rowVersion } | ConvertTo-Json -Compress
    Assert-Equal 200 (Invoke-Api PUT "$UserAdminUrl/api/v1/roles/$($az.Role.id)" $body).Code 'rename'
    Assert-AzError (Invoke-Api PUT "$UserAdminUrl/api/v1/roles/$($az.Role.id)" $body) 409 'concurrency_conflict' 'stale row version'
    $sys = Get-Role $az.SysAdmin
    Assert-AzError (Invoke-Api PUT "$UserAdminUrl/api/v1/roles/$($az.SysAdmin)" (@{ name = 'Root'; rowVersion = $sys.rowVersion } | ConvertTo-Json -Compress)) 409 'role.system_protected' 'rename System Administrator'
    Assert-AzError (Invoke-Api POST "$UserAdminUrl/api/v1/roles/$($az.SysAdmin)/deactivate" (@{ rowVersion = $sys.rowVersion } | ConvertTo-Json -Compress)) 409 'role.system_protected' 'deactivate System Administrator'
    Assert-AzError (Invoke-Api PUT "$UserAdminUrl/api/v1/roles/$($az.SysAdmin)/permissions" (@{ permissionKeys = @('admin.user.view'); rowVersion = $sys.rowVersion } | ConvertTo-Json -Compress)) 409 'role.system_protected' 'change System Administrator permissions'
    Assert-AzError (Invoke-Api POST "$UserAdminUrl/api/v1/roles/$($az.SysAdmin)/copy" (@{ code = "RT_ROOT_$azTag"; name = "RT root $azTag" } | ConvertTo-Json -Compress)) 409 'role.system_protected' 'copy System Administrator'
    Wait-Until { (Get-AzAudit 'admin.role.created' $az.Role.id) -eq 1 -and (Get-AzAudit 'admin.role.updated' $az.Role.id) -eq 1 } 30 'role changes audited'
}

Invoke-TestCase 'AZ-05' 'Permission matrix: replace the set (active keys only), audited with added/removed keys and RolePermissionsChangedV1; copy; deactivate/reactivate' {
    $exchange = 'Nexora.Contracts.IntegrationEvents.Authorization.RolePermissionsChangedV1'
    Invoke-Mq PUT "/exchanges/nexora/$(ConvertTo-UriPart $exchange)" @{ type = 'fanout'; durable = $true; auto_delete = $false } | Out-Null   # same declaration as Wolverine
    New-CaptureQueue 'rt-capture-roleperm' $exchange
    $role = Get-Role $az.Role.id
    $keys = @('admin.user.view', 'admin.user.assign-roles', 'admin.organization.view', $az.View)
    $r = Invoke-Api PUT "$UserAdminUrl/api/v1/roles/$($role.id)/permissions" (@{ permissionKeys = $keys; rowVersion = $role.rowVersion } | ConvertTo-Json -Compress)
    Assert-Equal 200 $r.Code "replace ($($r.Body))"
    Assert-Equal (($keys | Sort-Object) -join ',') (($r.Json.data.permissionKeys | Sort-Object) -join ',') 'granted keys'
    Assert-AzError (Invoke-Api PUT "$UserAdminUrl/api/v1/roles/$($role.id)/permissions" (@{ permissionKeys = @('no.such.key'); rowVersion = $r.Json.data.rowVersion } | ConvertTo-Json -Compress)) 400 'role.permission_invalid' 'unknown key'
    Assert-AzError (Invoke-Api PUT "$UserAdminUrl/api/v1/roles/$($role.id)/permissions" (@{ permissionKeys = @($keys + $az.Edit); rowVersion = $r.Json.data.rowVersion } | ConvertTo-Json -Compress)) 400 'role.permission_invalid' 'inactive key cannot be added'
    Wait-Until { (Get-AzAudit 'admin.role.permissions-changed' $role.id) -eq 1 } 30 'matrix change audited'
    Assert-True ((Get-SqlScalar "select new_values->>'added' from audit.audit_records where action = 'admin.role.permissions-changed' and entity_id = '$($role.id)';" 'nexora_audit') -match 'admin\.user\.assign-roles') 'added keys recorded'
    Wait-Until { @(Get-CapturedMessages 'rt-capture-roleperm' | Where-Object { $_.Text -like "*$($role.id)*" }).Count -ge 1 } 20 'RolePermissionsChangedV1 published'
    Remove-CaptureQueue 'rt-capture-roleperm'
    $copy = Invoke-Api POST "$UserAdminUrl/api/v1/roles/$($role.id)/copy" (@{ code = "RT_COPY_$azTag"; name = "RT copy $azTag" } | ConvertTo-Json -Compress)
    Assert-Equal 201 $copy.Code "copy ($($copy.Body))"
    Assert-Equal (($keys | Sort-Object) -join ',') (($copy.Json.data.permissionKeys | Sort-Object) -join ',') 'copy has the same keys'
    $c = $copy.Json.data
    $off = Invoke-Api POST "$UserAdminUrl/api/v1/roles/$($c.id)/deactivate" (@{ rowVersion = $c.rowVersion } | ConvertTo-Json -Compress)
    Assert-Equal 'false' $off.Json.data.active 'deactivated'
    Assert-Equal 'true' (Invoke-Api POST "$UserAdminUrl/api/v1/roles/$($c.id)/reactivate" (@{ rowVersion = $off.Json.data.rowVersion } | ConvertTo-Json -Compress)).Json.data.active 'reactivated'
    $off2 = Invoke-Api POST "$UserAdminUrl/api/v1/roles/$($c.id)/deactivate" (@{ rowVersion = (Get-Role $c.id).rowVersion } | ConvertTo-Json -Compress)
    $az.InactiveRole = $off2.Json.data.id
}

Invoke-TestCase 'AZ-06' 'User roles per organisation: assigned organisation only, active roles only, not your own; audited with UserRolesChangedV1' {
    $az.Clerk = New-AzUser 'clerk'
    $url = "$UserAdminUrl/api/v1/users/$($az.Clerk.Id)/roles"
    $r = Invoke-Api PUT $url (@{ organizationId = $az.Company; roleIds = @($az.Role.id) } | ConvertTo-Json -Compress)
    Assert-Equal 200 $r.Code "grant ($($r.Body))"
    Assert-Equal "Rt_Clerk_$azTag|NEXORA-TRADING" "$(@($r.Json.data)[0].roleCode)|$(@($r.Json.data)[0].organizationCode)" 'granted role and organisation'
    Assert-AzError (Invoke-Api PUT $url (@{ organizationId = $az.Holdings; roleIds = @($az.Role.id) } | ConvertTo-Json -Compress)) 400 'role.organization_not_assigned' 'organisation not assigned to the user'
    Assert-AzError (Invoke-Api PUT $url (@{ organizationId = $az.Company; roleIds = @($az.Role.id, $az.InactiveRole) } | ConvertTo-Json -Compress)) 400 'role.role_invalid' 'inactive role'
    Assert-AzError (Invoke-Api PUT "$UserAdminUrl/api/v1/users/$AdminUserId/roles" (@{ organizationId = $az.Company; roleIds = @() } | ConvertTo-Json -Compress)) 409 'role.self_assignment' 'own roles'
    Assert-Equal 1 @((Invoke-Api GET "$GatewayUrl/api/v1/users/$($az.Clerk.Id)/roles").Json.data).Count 'GET through the gateway'
    Wait-Until { (Get-AzAudit 'admin.user.roles-changed' $az.Clerk.Id) -eq 1 } 30 'role change audited'
    Assert-Equal "[]|[`"Rt_Clerk_$azTag`"]" (Get-SqlScalar "select (previous_values->'roles')::text||'|'||(new_values->'roles')::text from audit.audit_records where action = 'admin.user.roles-changed' and entity_id = '$($az.Clerk.Id)';" 'nexora_audit') 'previous and new roles'
    $mine = Invoke-Api GET "$GatewayUrl/api/v1/me/permissions" -Headers @{ Authorization = "Bearer $($az.Clerk.Token)" } -NoAuth
    Assert-Equal (('admin.organization.view', 'admin.user.assign-roles', 'admin.user.view', $az.View | Sort-Object) -join ',') (@($mine.Json.data.permissions) -join ',') 'effective permissions of the clerk'
    Assert-Equal 'administration.organizations,administration.users' ((@($mine.Json.data.menu | Where-Object code -eq 'administration').children | ForEach-Object code) -join ',') 'menu filtered to the clerk (no Roles)'
}

Invoke-TestCase 'AZ-07' 'Last System Administrator: cannot be removed from its last active holder (409); with a second holder the role can be removed' {
    Assert-OnlySystemAdministrator
    $url = "$UserAdminUrl/api/v1/users/$AdminUserId/roles"
    $r = Invoke-Api PUT $url (@{ organizationId = $az.Company; roleIds = @() } | ConvertTo-Json -Compress) @{ Authorization = "Bearer $($az.Clerk.Token)" } -NoAuth
    Assert-AzError $r 409 'role.last_system_administrator' 'remove System Administrator from the only holder'
    Assert-Equal '1' (Get-AzScalar "select count(*) from useradmin.user_roles where user_id = '$AdminUserId' and role_id = '$($az.SysAdmin)';") 'admin keeps the role'
    $second = New-AzUser 'root'
    Assert-Equal 200 (Invoke-Api PUT "$UserAdminUrl/api/v1/users/$($second.Id)/roles" (@{ organizationId = $az.Company; roleIds = @($az.SysAdmin) } | ConvertTo-Json -Compress)).Code 'grant System Administrator to a second user'
    Assert-Equal 200 (Invoke-Api PUT "$UserAdminUrl/api/v1/users/$($second.Id)/roles" (@{ organizationId = $az.Company; roleIds = @() } | ConvertTo-Json -Compress)).Code 'remove it again (the admin still holds it)'
}

Invoke-TestCase 'AZ-08' 'Menu configuration: routes from the registry and registered keys only, no cycles; changes audited; inactive items leave the user menu' {
    $menu = "$UserAdminUrl/api/v1/menu-items"
    $tree = (Invoke-Api GET $menu).Json.data
    $adminNode = @($tree | Where-Object code -eq 'administration')[0]
    $item = @{ parentId = $adminNode.id; code = "Rt.$azTag"; title = 'RT item'; icon = 'StarOutlined'; route = '/administration/users'; permissionKey = 'admin.user.view'; sortOrder = 99 }
    $with = { param([string] $Name, [string] $Value) $copy = $item.Clone(); $copy[$Name] = $Value; $copy | ConvertTo-Json -Compress }
    Assert-AzError (Invoke-Api POST $menu (& $with 'route' '/no/such/route')) 400 'menu.route_unknown' 'unknown route'
    Assert-AzError (Invoke-Api POST $menu (& $with 'permissionKey' 'no.such.key')) 400 'menu.permission_unknown' 'unknown permission'
    $created = Invoke-Api POST $menu ($item | ConvertTo-Json -Compress)
    Assert-Equal 200 $created.Code "create ($($created.Body))"
    $node = @(@($created.Json.data | Where-Object code -eq 'administration')[0].children | Where-Object code -eq "rt.$azTag")[0]
    Assert-True ($node.code -ceq "Rt.$azTag") "upper-case letters in the menu code accepted and kept (got '$($node.code)')"
    Assert-AzError (Invoke-Api POST $menu (& $with 'code' "rt.$($azTag.ToUpper())".ToLower())) 409 'menu.code_duplicate' 'duplicate menu code in another letter case'
    Assert-AzError (Invoke-Api PUT "$menu/$($adminNode.id)" (@{ parentId = $node.id; title = 'Administration'; icon = 'SettingOutlined'; sortOrder = 100; rowVersion = $adminNode.rowVersion } | ConvertTo-Json -Compress)) 400 'menu.parent_invalid' 'cycle (parent below the item)'
    Assert-True (@((Invoke-Api GET "$GatewayUrl/api/v1/me/permissions").Json.data.menu | Where-Object code -eq 'administration').children.code -contains "rt.$azTag") 'new item visible'
    Assert-Equal 200 (Invoke-Api POST "$menu/$($node.id)/deactivate" (@{ rowVersion = $node.rowVersion } | ConvertTo-Json -Compress)).Code 'deactivate'
    Assert-True (-not (@((Invoke-Api GET "$GatewayUrl/api/v1/me/permissions").Json.data.menu | Where-Object code -eq 'administration').children.code -contains "rt.$azTag")) 'inactive item hidden'
    Wait-Until { (Get-AzAudit 'admin.menu.created' $node.id) -eq 1 -and (Get-AzAudit 'admin.menu.deactivated' $node.id) -eq 1 } 30 'menu changes audited'
}

Invoke-TestCase 'AZ-09' 'gRPC PermissionService: own permissions; another user -> PermissionDenied; anonymous -> Unauthenticated' {
    $tokenFile = Join-Path $TestRunDir 'token.txt'
    [IO.File]::WriteAllText($tokenFile, $az.Clerk.Token)
    $prev = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    $out = dotnet run --no-build --project (Join-Path $PSScriptRoot 'GrpcProbe') -- permissions $tokenFile $az.Clerk.Id $az.Company $AdminUserId 2>&1 | Out-String
    $ErrorActionPreference = $prev
    $lines = @{}; foreach ($l in ($out -split "`r?`n")) { if ($l -match '^([a-z-]+)=(.*)$') { $lines[$Matches[1]] = $Matches[2] } }
    Assert-True ($lines['own'] -like 'OK:4:*') "own permissions ($($lines['own']))"
    Assert-Equal 'PermissionDenied' $lines['other-user'] 'another user'
    Assert-Equal 'Unauthenticated' $lines['anonymous'] 'no token'
    Assert-Equal 'InvalidArgument' $lines['invalid'] 'invalid id'
}

# ---- Part 2 (C2): runtime enforcement in every service ---------------------------------------------------------------

function Invoke-As($User, [string] $Method, [string] $Url, [string] $Body = $null) {
    Invoke-Api $Method $Url $Body @{ Authorization = "Bearer $($User.Token)" } -NoAuth
}

function Get-DenialCount([string] $UserId, [string] $Permission, [string] $Route = $null) {
    $routeFilter = if ($Route) { " and metadata->>'route' = '$Route'" } else { '' }
    [int](Get-SqlScalar "select count(*) from audit.audit_records where action = 'authz.permission.denied' and user_id = '$UserId' and entity_id = '$Permission'$routeFilter;" 'nexora_audit')
}

function Set-RolePermissions([string] $RoleId, [string[]] $Keys) {
    $r = Invoke-Api PUT "$UserAdminUrl/api/v1/roles/$RoleId/permissions" (@{ permissionKeys = @($Keys); rowVersion = (Get-Role $RoleId).rowVersion } | ConvertTo-Json -Compress)
    Assert-Equal 200 $r.Code "set permissions of $RoleId ($($r.Body))"
}

Invoke-TestCase 'AZ-10' 'Catalogues of Sample, Audit and Identity registered with their owners; platform keys shared without conflicts; grant-all off everywhere' {
    foreach ($svc in 'nexora-sample', 'nexora-audit', 'nexora-identity') {
        Wait-Until { (Get-AzScalar "select count(*) from useradmin.permission_catalog_registrations where service_name = '$svc';") -eq '1' } 60 "catalogue of $svc"
    }
    $owners = @{ 'sample.item.view' = 'nexora-sample'; 'sample.item.create' = 'nexora-sample'; 'audit.record.view' = 'nexora-audit'; 'audit.integrity.verify' = 'nexora-audit'
        'admin.session.revoke' = 'nexora-identity'; 'admin.login-history.view' = 'nexora-identity'; 'admin.user.reset-password' = 'nexora-identity'
        'admin.user.view' = 'nexora-useradmin'; 'platform.dead-letter.view' = 'nexora-useradmin' }
    foreach ($key in $owners.Keys) { Assert-Equal "$($owners[$key])|true" (Get-AzScalar "select owner_service||'|'||active from useradmin.permissions where key = '$key';") "owner of $key" }
    Assert-True (-not (Get-ServiceLog 'useradmin' | Select-String -SimpleMatch 'platform.dead-letter' | Select-String -SimpleMatch 'owned by')) 'shared platform keys are not reported as ownership conflicts'
    foreach ($svc in 'sample', 'audit', 'identity', 'useradmin') {
        Assert-True (-not (Get-ServiceLog $svc | Select-String -SimpleMatch 'DevelopmentGrantAll is ON')) "grant-all off in $svc"
    }
}

Invoke-TestCase 'AZ-11' 'A user without roles gets 403 FORBIDDEN on Sample, Audit, Identity and User Administration (and through the gateway); each denial audited once with route and permission' {
    $az.NoRole = New-AzUser 'norole'
    $u = $az.NoRole
    $cases = @(
        @{ Url = "$SampleUrl/api/v1/sample-items"; Permission = 'sample.item.view'; Route = '/api/v1/sample-items' },
        @{ Url = "$AuditUrl/api/v1/audit/records"; Permission = 'audit.record.view'; Route = '/api/v1/audit/records' },
        @{ Url = "$IdentityUrl/api/v1/identity/users/$AdminUserId/status"; Permission = 'admin.user.view'; Route = '/api/v1/identity/users/{userId:guid}/status' },
        @{ Url = "$UserAdminUrl/api/v1/users"; Permission = 'admin.user.view'; Route = '/api/v1/users' },
        @{ Url = "$GatewayUrl/api/v1/organizations"; Permission = 'admin.organization.view'; Route = '/api/v1/organizations' })
    foreach ($c in $cases) { Assert-AzError (Invoke-As $u GET $c.Url) 403 'FORBIDDEN' "GET $($c.Url)" }
    foreach ($c in $cases) {
        Wait-Until { (Get-DenialCount $u.Id $c.Permission $c.Route) -ge 1 } 30 "denial of $($c.Route) audited"
    }
    Start-Sleep -Seconds 2
    foreach ($c in $cases) { Assert-Equal 1 (Get-DenialCount $u.Id $c.Permission $c.Route) "exactly one record for $($c.Route)" }
    Assert-Equal 'Security|Denied|nexora-sample' (Get-SqlScalar "select category||'|'||outcome||'|'||source_service from audit.audit_records where action = 'authz.permission.denied' and user_id = '$($u.Id)' and entity_id = 'sample.item.view';" 'nexora_audit') 'category, outcome and source of the denial record'
    Assert-Equal "$($az.Company)" (Get-SqlScalar "select organization_id from audit.audit_records where action = 'authz.permission.denied' and user_id = '$($u.Id)' and entity_id = 'audit.record.view';" 'nexora_audit') 'organisation of the token recorded'
}

Invoke-TestCase 'AZ-12' 'gRPC: a user without the permission gets PermissionDenied from the Sample gRPC service (audited); anonymous stays Unauthenticated' {
    $tokenFile = Join-Path $TestRunDir 'token.txt'
    [IO.File]::WriteAllText($tokenFile, $az.NoRole.Token)
    $prev = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    $out = dotnet run --no-build --project (Join-Path $PSScriptRoot 'GrpcProbe') -- $tokenFile ([guid]::NewGuid().ToString()) 2>&1 | Out-String
    $ErrorActionPreference = $prev
    $lines = @{}; foreach ($l in ($out -split "`r?`n")) { if ($l -match '^([a-z-]+)=(.*)$') { $lines[$Matches[1]] = $Matches[2] } }
    Assert-Equal 'PermissionDenied' $lines['existing'] "gRPC call without sample.item.view ($out)"
    Assert-Equal 'Unauthenticated' $lines['anonymous'] 'anonymous gRPC call'
    Wait-Until { (Get-DenialCount $az.NoRole.Id 'sample.item.view' '/nexora.sample.v1.SampleItems/GetSampleItem') -ge 1 } 30 'gRPC denial audited with the method path'
}

Invoke-TestCase 'AZ-13' 'Changes apply on the next request without a new login: grant role, change matrix, deactivate/reactivate role, deactivate user (still-valid token -> 403)' {
    $u = $az.NoRole
    $r = Invoke-Api POST "$UserAdminUrl/api/v1/roles" (@{ code = "RT_VIEWER_$azTag"; name = "RT viewer $azTag" } | ConvertTo-Json -Compress)
    Assert-Equal 201 $r.Code "create viewer role ($($r.Body))"
    $role = $r.Json.data.id
    Set-RolePermissions $role @('sample.item.view', 'admin.user.view')
    Assert-Equal 403 (Invoke-As $u GET "$SampleUrl/api/v1/sample-items").Code 'still denied before the role is granted (cached empty set)'
    Assert-Equal 200 (Invoke-Api PUT "$UserAdminUrl/api/v1/users/$($u.Id)/roles" (@{ organizationId = $az.Company; roleIds = @($role) } | ConvertTo-Json -Compress)).Code 'grant the role'
    Assert-Equal 200 (Invoke-As $u GET "$SampleUrl/api/v1/sample-items").Code 'Sample allowed right after the grant'
    Assert-Equal 200 (Invoke-As $u GET "$IdentityUrl/api/v1/identity/users/$AdminUserId/status").Code 'Identity allowed right after the grant'
    Set-RolePermissions $role @('admin.user.view')
    Assert-Equal 403 (Invoke-As $u GET "$SampleUrl/api/v1/sample-items").Code 'Sample denied after the permission is removed from the role'
    Assert-Equal 200 (Invoke-As $u GET "$UserAdminUrl/api/v1/users").Code 'remaining permission still granted'
    Assert-Equal 'false' (Invoke-Api POST "$UserAdminUrl/api/v1/roles/$role/deactivate" (@{ rowVersion = (Get-Role $role).rowVersion } | ConvertTo-Json -Compress)).Json.data.active 'deactivate the role'
    Assert-Equal 403 (Invoke-As $u GET "$UserAdminUrl/api/v1/users").Code 'denied after the role is deactivated'
    Assert-Equal 'true' (Invoke-Api POST "$UserAdminUrl/api/v1/roles/$role/reactivate" (@{ rowVersion = (Get-Role $role).rowVersion } | ConvertTo-Json -Compress)).Json.data.active 'reactivate the role'
    Assert-Equal 200 (Invoke-As $u GET "$UserAdminUrl/api/v1/users").Code 'allowed again after reactivation'
    $user = (Invoke-Api GET "$UserAdminUrl/api/v1/users/$($u.Id)").Json.data
    Assert-Equal 200 (Invoke-Api POST "$UserAdminUrl/api/v1/users/$($u.Id)/deactivate" (@{ reason = 'Runtime test C2 deactivation'; rowVersion = $user.rowVersion } | ConvertTo-Json -Compress)).Code 'deactivate the user'
    Assert-AzError (Invoke-As $u GET "$UserAdminUrl/api/v1/users") 403 'FORBIDDEN' 'still-valid token of a deactivated user'
    Assert-AzError (Invoke-As $u GET "$GatewayUrl/api/v1/identity/users/$AdminUserId/status") 403 'FORBIDDEN' 'same token on Identity through the gateway'
}

Invoke-TestCase 'AZ-14' 'Last System Administrator cannot be deactivated (409); another holder can be deactivated while the admin keeps the role' {
    Assert-OnlySystemAdministrator
    Set-RolePermissions $az.Role.id @('admin.user.view', 'admin.user.assign-roles', 'admin.organization.view', 'admin.user.deactivate')
    $admin = (Invoke-Api GET "$UserAdminUrl/api/v1/users/$AdminUserId").Json.data
    $r = Invoke-As $az.Clerk POST "$UserAdminUrl/api/v1/users/$AdminUserId/deactivate" (@{ reason = 'RT last admin'; rowVersion = $admin.rowVersion } | ConvertTo-Json -Compress)
    Assert-AzError $r 409 'role.last_system_administrator' 'deactivate the only System Administrator'
    Assert-Equal 't' (Get-AzScalar "select active from useradmin.users where id = '$AdminUserId';") 'admin still active'
    $other = New-AzUser 'root2'
    Assert-Equal 200 (Invoke-Api PUT "$UserAdminUrl/api/v1/users/$($other.Id)/roles" (@{ organizationId = $az.Company; roleIds = @($az.SysAdmin) } | ConvertTo-Json -Compress)).Code 'grant System Administrator to a second user'
    $second = (Invoke-Api GET "$UserAdminUrl/api/v1/users/$($other.Id)").Json.data
    Assert-Equal 200 (Invoke-As $az.Clerk POST "$UserAdminUrl/api/v1/users/$($other.Id)/deactivate" (@{ reason = 'RT second admin'; rowVersion = $second.rowVersion } | ConvertTo-Json -Compress)).Code 'a non-last holder can be deactivated'
}

if ($IncludeOutageTests) {
    Invoke-TestCase 'AZ-15' 'Outage: Redis down -> still decided through gRPC; User Administration also down -> 503 AUTHORIZATION_UNAVAILABLE, not audited' {
        $redisStopped = $false; $uaStopped = $false
        try {
            Assert-Equal 200 (Invoke-Api GET "$SampleUrl/api/v1/sample-items").Code 'warm-up (cached)'
            & powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $NexoraRepoRoot 'tools\local-dev\stop-redis.ps1') | Out-Null
            $redisStopped = $true
            Assert-Equal 200 (Invoke-Api GET "$SampleUrl/api/v1/sample-items").Code 'System Administrator allowed with Redis down (gRPC)'
            Assert-AzError (Invoke-As $az.Clerk GET "$SampleUrl/api/v1/sample-items") 403 'FORBIDDEN' 'clerk denied with Redis down (gRPC)'
            Assert-Equal 200 (Invoke-As $az.Clerk GET "$UserAdminUrl/api/v1/users").Code 'User Administration decides in-process with Redis down'
            Stop-TestService $script:userAdmin
            $uaStopped = $true
            Wait-Until { -not (Test-NexoraPortInUse 7122) } 30 'User Administration stopped'
            $before = Get-DenialCount $AdminUserId 'sample.item.view'
            $r = Invoke-Api GET "$SampleUrl/api/v1/sample-items"
            Assert-AzError $r 503 'AUTHORIZATION_UNAVAILABLE' 'Redis and User Administration down'
            Assert-AzError (Invoke-Api GET "$GatewayUrl/api/v1/audit/records") 503 'AUTHORIZATION_UNAVAILABLE' 'same through the gateway (Audit)'
            Start-Sleep -Seconds 3
            Assert-Equal $before (Get-DenialCount $AdminUserId 'sample.item.view') '503 is not audited as a denial'
            Assert-True (@(Get-ServiceLog 'sample' | Select-String -SimpleMatch 'could not be determined').Count -ge 1) '503 logged by Sample'
        }
        finally {
            if ($redisStopped) { & powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $NexoraRepoRoot 'tools\local-dev\start-redis.ps1') | Out-Null }
            if ($uaStopped) {
                $script:userAdmin = Start-TestService 'useradmin' (Join-Path $NexoraApiRoot 'src\Services\UserAdmin\Nexora.UserAdmin.Api') 7121 $testRetries
                Wait-Until { (Invoke-Api GET "$UserAdminUrl/health/ready" -NoAuth).Code -eq 200 } 90 'User Administration readiness after restart'
            }
        }
        Wait-Until { (Invoke-Api GET "$SampleUrl/health/ready" -NoAuth).Code -eq 200 } 60 'Sample readiness after Redis restart'
        # Sample's gRPC channel to User Administration stays in its reconnect backoff for a while after the restart.
        Wait-Until { (Invoke-Api GET "$SampleUrl/api/v1/sample-items").Code -eq 200 } 90 'allowed again after recovery'
    }
}
