<#
.SYNOPSIS
    Data-scope runtime tests (DataAccessScopes.md §2, Sprint 5). Dot-sourced by Invoke-RuntimeTests.ps1.

.DESCRIPTION
    Part 1 (checkpoint C1, DS-01..DS-07): the scope definition in User Administration - permission keys, GET/PUT
    /api/v1/users/{id}/data-scopes per organisation, validation (types, units inside the organisation's subtree,
    active units, own user, assigned organisation), the effective scope (whole organisation without rows, unit +
    descendants, inactive units ignored, own records), audit with previous/new scopes, UserDataScopeChangedV1, Redis
    eviction (scope change and unit tree change) and the gRPC PermissionService.GetDataScope.

    Part 2 (checkpoint C2, DS-08..DS-15): enforcement - Sample items (reference implementation) filtered by unit, own and
    assigned records; reads outside the scope -> 404; writes outside it -> 403 data_scope.denied + one
    authz.data-scope.denied audit record and nothing committed; no rows -> whole active organisation and nothing of another;
    changes apply on the next request; audit queries limited to the active organisation, records without an organisation
    only for System Administrators (S5-Q1); with -IncludeOutageTests the scope is loaded through gRPC while Redis is down.

    Test users sign in with a PasswordHasher V3 hash written by SQL; passwords stay in variables and are never printed.

    Author: admin@nexroa.com
    Copyright: (c) 2026 NEXORA
#>

$dsDb = 'nexora_useradmin'
$dsTag = [guid]::NewGuid().ToString('N').Substring(0, 6)
$ds = @{}

function Get-DsScalar([string] $Sql) { Get-SqlScalar $Sql $dsDb }

function Assert-DsError($Response, [int] $Code, [string] $ErrorCode, [string] $What) {
    Assert-Equal $Code $Response.Code "$What status ($($Response.Body))"
    Assert-True (@($Response.Json.errors | ForEach-Object code) -contains $ErrorCode) "$What error code $ErrorCode ($($Response.Body))"
}

function Get-DsAudit([string] $EntityId) {
    [int](Get-SqlScalar "select count(*) from audit.audit_records where action = 'admin.user.data-scope-changed' and entity_id = '$EntityId';" 'nexora_audit')
}

# A user created through the API (assigned to NEXORA-TRADING), provisioned by Identity, with a session token.
function New-DsUser([string] $Name) {
    $username = "rt.$dsTag.$Name"
    $r = Invoke-Api POST "$UserAdminUrl/api/v1/users" (@{ username = $username; email = "$username@rt.nexora.local"; firstName = 'RT'; lastName = $Name; organizationIds = @($ds.Company); defaultOrganizationId = $ds.Company } | ConvertTo-Json -Compress)
    Assert-Equal 201 $r.Code "create $username ($($r.Body))"
    $id = $r.Json.data.id
    Wait-Until { (Get-DsScalar "select identity_status from useradmin.users where id = '$id';") -eq 'Provisioned' } 30 "provisioning of $username"
    $password = New-PolicyPassword
    Invoke-Sql "update identity.user_credentials set password_hash = '$(New-PasswordHashV3 $password)', must_change_password = false where user_id = '$id';" -Database 'nexora_identity' | Out-Null
    $login = Invoke-Login $username $password
    Assert-Equal 200 $login.Code "login of $username"
    [pscustomobject]@{ Id = $id; Username = $username; Token = $login.Json.data.accessToken }
}

function Get-Scopes([string] $UserId, [string] $OrganizationId = $ds.Company, [string] $BaseUrl = $UserAdminUrl) {
    Invoke-Api GET "$BaseUrl/api/v1/users/$UserId/data-scopes?organizationId=$OrganizationId"
}

function Set-Scopes([string] $UserId, [object[]] $Scopes, [string] $OrganizationId = $ds.Company) {
    Invoke-Api PUT "$UserAdminUrl/api/v1/users/$UserId/data-scopes?organizationId=$OrganizationId" (@{ scopes = @($Scopes) } | ConvertTo-Json -Compress -Depth 5)
}

function Unit([string] $Id, [bool] $Below = $true) { @{ scopeType = 'Unit'; unitId = $Id; includeDescendants = $Below } }

function Invoke-DsProbe($User, [string] $OtherUserId) {
    $tokenFile = Join-Path $TestRunDir 'token.txt'
    [IO.File]::WriteAllText($tokenFile, $User.Token)
    $prev = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    $out = dotnet run --no-build --project (Join-Path $PSScriptRoot 'GrpcProbe') -- datascope $tokenFile $User.Id $ds.Company $OtherUserId $ds.Holdings 2>&1 | Out-String
    $ErrorActionPreference = $prev
    $lines = @{}; foreach ($l in ($out -split "`r?`n")) { if ($l -match '^([a-z-]+)=(.*)$') { $lines[$Matches[1]] = $Matches[2] } }
    return $lines
}

function New-DsUnit([string] $TypeCode, [string] $ParentId, [string] $Code) {
    $typeId = Get-DsScalar "select id from useradmin.organization_unit_types where code = '$TypeCode';"
    $r = Invoke-Api POST "$UserAdminUrl/api/v1/organizations" (@{ typeId = $typeId; parentId = $ParentId; code = $Code; name = "RT $Code" } | ConvertTo-Json -Compress)
    Assert-Equal 201 $r.Code "create unit $Code ($($r.Body))"
    return $r.Json.data
}

function Set-DsUnitStatus([string] $Id, [string] $Action) {
    $unit = (Invoke-Api GET "$UserAdminUrl/api/v1/organizations/$Id").Json.data
    $r = Invoke-Api POST "$UserAdminUrl/api/v1/organizations/$Id/$Action" (@{ rowVersion = $unit.rowVersion } | ConvertTo-Json -Compress)
    Assert-Equal 200 $r.Code "$Action unit ($($r.Body))"
}

function Set-CacheProbe([string] $UserId) {
    foreach ($kind in 'scope', 'perm') { Assert-Equal 'OK' (Invoke-Redis @('SET', "nexora:${kind}:${UserId}:$($ds.Company)", 'rt-probe', 'EX', '120')) "seed $kind cache entry" }
}

function Test-CacheEntry([string] $Kind, [string] $UserId) { (Invoke-Redis @('EXISTS', "nexora:${Kind}:${UserId}:$($ds.Company)")) -eq '1' }

Write-Host "`n[DS] Data scopes" -ForegroundColor Cyan

Invoke-TestCase 'DS-01' 'Permission keys admin.data-scope.view/edit registered by User Administration; table with the unique key (user, organisation, type, unit), NULL unit not distinct' {
    $ds.Company = Get-DsScalar "select id from useradmin.organization_units where code = 'NEXORA-TRADING';"
    $ds.Holdings = Get-DsScalar "select id from useradmin.organization_units where code = 'NEXORA-HOLDINGS';"
    foreach ($code in 'HQ', 'DXB', 'FIN', 'WH1') { $ds[$code] = Get-DsScalar "select id from useradmin.organization_units where code = '$code';" }
    foreach ($key in 'admin.data-scope.view', 'admin.data-scope.edit') {
        Assert-Equal 'nexora-useradmin|true' (Get-DsScalar "select owner_service||'|'||active from useradmin.permissions where key = '$key';") "owner of $key"
    }
    $index = Get-DsScalar "select indexdef from pg_indexes where schemaname = 'useradmin' and tablename = 'user_data_scopes' and indexname = 'ix_user_data_scopes_user_id_organization_id_scope_type_unit_id';"
    Assert-True ($index -match 'UNIQUE' -and $index -match 'NULLS NOT DISTINCT') "unique index with NULLS NOT DISTINCT ($index)"
}

Invoke-TestCase 'DS-02' 'GET without rows: whole organisation (Q7); unassigned organisation -> 400; unknown user -> 404; through the gateway' {
    $ds.Clerk = New-DsUser 'scoped'
    $r = Get-Scopes $ds.Clerk.Id -BaseUrl $GatewayUrl
    Assert-Equal 200 $r.Code "GET through the gateway ($($r.Body))"
    Assert-Equal 0 @($r.Json.data.scopes).Count 'no rows'
    Assert-Equal 'True|0|False|False' "$($r.Json.data.effective.allUnits)|$(@($r.Json.data.effective.units).Count)|$($r.Json.data.effective.ownOnly)|$($r.Json.data.effective.assignedOnly)" 'effective: all units'
    Assert-DsError (Get-Scopes $ds.Clerk.Id $ds.Holdings) 400 'data_scope.organization_not_assigned' 'organisation not assigned'
    Assert-Equal 404 (Get-Scopes ([guid]::NewGuid().ToString())).Code 'unknown user'
}

Invoke-TestCase 'DS-03' 'PUT validation: type, unit required/not allowed, unit outside the subtree or unknown, own user (409), unassigned organisation' {
    $id = $ds.Clerk.Id
    Assert-DsError (Set-Scopes $id @(@{ scopeType = 'Branch'; unitId = $ds.HQ })) 400 'data_scope.type_invalid' 'unknown type'
    Assert-DsError (Set-Scopes $id @(@{ scopeType = 'Unit' })) 400 'data_scope.unit_required' 'Unit without a unit'
    Assert-DsError (Set-Scopes $id @(@{ scopeType = 'OwnRecords'; unitId = $ds.HQ })) 400 'data_scope.unit_not_allowed' 'OwnRecords with a unit'
    Assert-DsError (Set-Scopes $id @(Unit $ds.Holdings)) 400 'data_scope.unit_invalid' 'unit above the organisation (outside its subtree)'
    Assert-DsError (Set-Scopes $id @(Unit ([guid]::NewGuid().ToString()))) 400 'data_scope.unit_invalid' 'unknown unit'
    Assert-DsError (Set-Scopes $AdminUserId @(@{ scopeType = 'OwnRecords' })) 409 'data_scope.self_assignment' 'own data scope'
    Assert-DsError (Set-Scopes $id @(@{ scopeType = 'OwnRecords' }) $ds.Holdings) 400 'data_scope.organization_not_assigned' 'organisation not assigned'
    Assert-Equal '0' (Get-DsScalar "select count(*) from useradmin.user_data_scopes where user_id = '$id';") 'nothing stored'
}

Invoke-TestCase 'DS-04' 'PUT: rows stored (duplicates collapsed), effective units expanded (HQ + below, DXB alone), own records; audited with previous/new and UserDataScopeChangedV1; unchanged PUT not audited; include flag updated in place' {
    $exchange = 'Nexora.Contracts.IntegrationEvents.Authorization.UserDataScopeChangedV1'
    Invoke-Mq PUT "/exchanges/nexora/$(ConvertTo-UriPart $exchange)" @{ type = 'fanout'; durable = $true; auto_delete = $false } | Out-Null   # same declaration as Wolverine
    New-CaptureQueue 'rt-capture-scope' $exchange
    $id = $ds.Clerk.Id
    $scopes = @((Unit $ds.HQ), (Unit $ds.DXB $false), @{ scopeType = 'ownrecords' }, (Unit $ds.HQ))
    $r = Set-Scopes $id $scopes
    Assert-Equal 200 $r.Code "replace ($($r.Body))"
    Assert-Equal 3 @($r.Json.data.scopes).Count 'three rows (duplicate HQ collapsed, type normalised)'
    $hqTree = @(Invoke-Sql "select code from useradmin.organization_units where active and path like (select path from useradmin.organization_units where code = 'HQ') || '%';" -Scalar -Database $dsDb | ForEach-Object { "$_".Trim() } | Where-Object { $_ })
    Assert-True ($hqTree -contains 'FIN') 'HQ subtree contains its department FIN'
    Assert-Equal ((@($hqTree + 'DXB') | Sort-Object) -join ',') ((@($r.Json.data.effective.units) | ForEach-Object code | Sort-Object) -join ',') 'HQ with every active unit below it, DXB without its warehouse'
    Assert-Equal 'False|True' "$($r.Json.data.effective.allUnits)|$($r.Json.data.effective.ownOnly)" 'restricted to units, own records only'
    Wait-Until { (Get-DsAudit $id) -eq 1 } 30 'scope change audited'
    Assert-Equal '[]|["OwnRecords", "Unit DXB", "Unit HQ (+ below)"]' (Get-SqlScalar "select (previous_values->'scopes')::text||'|'||(new_values->'scopes')::text from audit.audit_records where action = 'admin.user.data-scope-changed' and entity_id = '$id';" 'nexora_audit') 'previous and new scopes'
    Wait-Until { @(Get-CapturedMessages 'rt-capture-scope' | Where-Object { $_.Text -like "*$id*" }).Count -ge 1 } 20 'UserDataScopeChangedV1 published'
    Remove-CaptureQueue 'rt-capture-scope'
    Assert-Equal 200 (Set-Scopes $id $scopes).Code 'same set again'
    Start-Sleep -Seconds 2
    Assert-Equal 1 (Get-DsAudit $id) 'unchanged set is not audited again'
    $dxbRow = Get-DsScalar "select id from useradmin.user_data_scopes where user_id = '$id' and unit_id = '$($ds.DXB)';"
    $r = Set-Scopes $id @((Unit $ds.HQ), (Unit $ds.DXB), @{ scopeType = 'OwnRecords' })
    Assert-Equal ((@($hqTree + 'DXB' + 'WH1') | Sort-Object) -join ',') ((@($r.Json.data.effective.units) | ForEach-Object code | Sort-Object) -join ',') 'DXB now includes its warehouse'
    Assert-Equal "$dxbRow|true" (Get-DsScalar "select id||'|'||include_descendants from useradmin.user_data_scopes where user_id = '$id' and unit_id = '$($ds.DXB)';") 'same row updated in place'
}

Invoke-TestCase 'DS-05' 'Redis eviction: a scope change and a unit created/deactivated below a scoped unit remove nexora:scope (and nexora:perm) of the affected users, incl. whole-organisation users' {
    $id = $ds.Clerk.Id
    Set-CacheProbe $id
    Assert-Equal 200 (Set-Scopes $id @((Unit $ds.HQ), (Unit $ds.DXB))).Code 'change scope (own records removed)'
    Assert-True (-not (Test-CacheEntry 'scope' $id)) 'scope entry evicted after the scope change'
    Assert-True (-not (Test-CacheEntry 'perm' $id)) 'permission entry evicted with it'
    Set-CacheProbe $id
    Set-CacheProbe $AdminUserId   # whole-organisation user: caches every active unit of the organisation (C6 fix)
    $unit = New-DsUnit 'DEPARTMENT' $ds.HQ "RT-DS-$($dsTag.ToUpper())"
    $ds.NewUnit = $unit.id
    Assert-True (-not (Test-CacheEntry 'scope' $id)) 'scope entry evicted after a unit was created below HQ'
    Assert-True (-not (Test-CacheEntry 'scope' $AdminUserId)) 'scope entry of a whole-organisation user evicted too (new unit usable at once)'
    Assert-True (@((Get-Scopes $id).Json.data.effective.units | ForEach-Object code) -contains $unit.code) 'new unit is inside the HQ (+ below) scope'
    Set-CacheProbe $id
    Set-DsUnitStatus $unit.id 'deactivate'
    Assert-True (-not (Test-CacheEntry 'scope' $id)) 'scope entry evicted after the unit was deactivated'
    Assert-True (-not (@((Get-Scopes $id).Json.data.effective.units | ForEach-Object code) -contains $unit.code)) 'inactive unit no longer in the effective scope'
    Set-DsUnitStatus $unit.id 'reactivate'
}

Invoke-TestCase 'DS-06' 'Inactive units: a stored row may stay (ignored in evaluation), a new row may not reference one; only inactive units listed -> empty unit set (fail closed)' {
    $id = $ds.Clerk.Id
    Assert-Equal 200 (Set-Scopes $id @((Unit $ds.NewUnit $false))).Code 'scope to the new department only'
    Set-DsUnitStatus $ds.NewUnit 'deactivate'
    $r = Get-Scopes $id
    Assert-Equal 'false' "$(@($r.Json.data.scopes)[0].unitActive)" 'stored row shows the inactive unit'
    Assert-Equal 'False|0' "$($r.Json.data.effective.allUnits)|$(@($r.Json.data.effective.units).Count)" 'no unit allowed (not the whole organisation)'
    Assert-Equal 200 (Set-Scopes $id @((Unit $ds.NewUnit $false), @{ scopeType = 'AssignedRecords' })).Code 'keeping the stored inactive row is allowed'
    $other = New-DsUser 'second'
    $ds.Second = $other
    Assert-DsError (Set-Scopes $other.Id @((Unit $ds.NewUnit))) 400 'data_scope.unit_invalid' 'a new row cannot reference an inactive unit'
    Set-DsUnitStatus $ds.NewUnit 'reactivate'
    Assert-Equal 200 (Set-Scopes $id @((Unit $ds.HQ), @{ scopeType = 'OwnRecords' })).Code 'back to HQ + own records'
}

Invoke-TestCase 'DS-07' 'gRPC GetDataScope: own scope (units, own only); no rows -> all units; unassigned organisation and deactivated user -> not granted; another user -> PermissionDenied; anonymous -> Unauthenticated' {
    $lines = Invoke-DsProbe $ds.Clerk $ds.Second.Id
    $parts = "$($lines['own'])".Split(':')
    Assert-Equal 'OK|True|False|True|False|False' "$($parts[0])|$($parts[1])|$($parts[2])|$($parts[4])|$($parts[5])|$($parts[6])" "own scope flags ($($lines['own']))"
    $restUnits = @((Get-Scopes $ds.Clerk.Id).Json.data.effective.units | ForEach-Object id | Sort-Object) -join ','
    Assert-Equal $restUnits (@($parts[3].Split(',') | Sort-Object) -join ',') 'gRPC unit ids equal the effective units of the REST view'
    foreach ($unit in $ds.HQ, $ds.FIN, $ds.NewUnit) { Assert-True ($parts[3].Split(',') -contains $unit) "unit $unit allowed (HQ + below)" }
    Assert-True (-not ($parts[3].Split(',') -contains $ds.DXB)) 'DXB not allowed'
    Assert-Equal 'OK:False:False::False:False:False' $lines['unassigned-org'] 'organisation not assigned: not granted'
    Assert-Equal 'PermissionDenied' $lines['other-user'] 'another user'
    Assert-Equal 'Unauthenticated' $lines['anonymous'] 'no token'
    $whole = "$((Invoke-DsProbe $ds.Second $ds.Clerk.Id)['own'])".Split(':')
    Assert-Equal 'OK|True|True|False|False|False' "$($whole[0])|$($whole[1])|$($whole[2])|$($whole[4])|$($whole[5])|$($whole[6])" 'no rows: whole organisation'
    $active = @(Invoke-Sql "select id from useradmin.organization_units where active and path like (select path from useradmin.organization_units where code = 'NEXORA-TRADING') || '%';" -Scalar -Database $dsDb | ForEach-Object { "$_".Trim() } | Where-Object { $_ } | Sort-Object)
    Assert-Equal ($active -join ',') (@($whole[3].Split(',') | Sort-Object) -join ',') 'with all units, unit_ids lists every active unit of the organisation (write check)'
    $user = (Invoke-Api GET "$UserAdminUrl/api/v1/users/$($ds.Second.Id)").Json.data
    Assert-Equal 200 (Invoke-Api POST "$UserAdminUrl/api/v1/users/$($ds.Second.Id)/deactivate" (@{ reason = 'Runtime test data scope'; rowVersion = $user.rowVersion } | ConvertTo-Json -Compress)).Code 'deactivate the second user'
    Assert-Equal 'OK:False:False::False:False:False' (Invoke-DsProbe $ds.Second $ds.Clerk.Id)['own'] 'deactivated user: not granted (fail closed)'
    Set-DsUnitStatus $ds.NewUnit 'deactivate'   # clean-up: the test department does not stay active below HQ
}

# ---- Part 2 (C2): enforcement in the services ------------------------------------------------------------------------

function Invoke-DsAs($User, [string] $Method, [string] $Url, [string] $Body = $null) {
    Invoke-Api $Method $Url $Body @{ Authorization = "Bearer $($User.Token)" } -NoAuth
}

# $User = $null: as the test administrator (the kit's current, renewed token).
function New-DsItem($User, [string] $Name, [string] $UnitId) {
    $body = @{ name = $Name; organizationUnitId = $UnitId } | ConvertTo-Json -Compress
    if ($null -eq $User) { return Invoke-Api POST "$SampleUrl/api/v1/sample-items" $body }
    Invoke-DsAs $User POST "$SampleUrl/api/v1/sample-items" $body
}

function Get-VisibleItemNames($User) {
    $r = Invoke-DsAs $User GET "$SampleUrl/api/v1/sample-items?pageSize=100"
    Assert-Equal 200 $r.Code "list items ($($r.Body))"
    @($r.Json.data.items | ForEach-Object name | Where-Object { $_ -like "RT DS $dsTag *" })
}

function Get-ScopeDenials([string] $UserId) {
    [int](Get-SqlScalar "select count(*) from audit.audit_records where action = 'authz.data-scope.denied' and user_id = '$UserId';" 'nexora_audit')
}

Invoke-TestCase 'DS-08' 'Sample reference: an administrator without scope rows creates items in any active unit of the organisation; a unit of another organisation or an unknown unit -> 403 data_scope.denied (audited), nothing stored' {
    $ds.Items = @{}
    foreach ($code in 'HQ', 'DXB', 'FIN') {
        $r = New-DsItem $null "RT DS $dsTag $code" $ds[$code]
        Assert-Equal 201 $r.Code "create in $code ($($r.Body))"
        Assert-Equal "$($ds.Company)|$($ds[$code])" "$($r.Json.data.organizationId)|$($r.Json.data.organizationUnitId)" "organisation from the token, unit from the request ($code)"
        $ds.Items[$code] = $r.Json.data.id
    }
    $before = Get-ScopeDenials $AdminUserId
    foreach ($bad in @(@{ Unit = $ds.Holdings; What = 'unit of another organisation' }, @{ Unit = [guid]::NewGuid().ToString(); What = 'unknown unit' })) {
        $name = "RT DS $dsTag bad $([guid]::NewGuid().ToString('N').Substring(0, 6))"
        Assert-DsError (New-DsItem $null $name $bad.Unit) 403 'data_scope.denied' $bad.What
        Assert-Equal '0' (Get-SqlScalar "select count(*) from sample.sample_items where name = '$name';") "$($bad.What): nothing stored"
    }
    Wait-Until { (Get-ScopeDenials $AdminUserId) -ge $before + 2 } 30 'both denials audited'
    Assert-Equal 'Security|Denied|nexora-sample|SampleItem' (Get-SqlScalar "select category||'|'||outcome||'|'||source_service||'|'||entity_type from audit.audit_records where action = 'authz.data-scope.denied' and user_id = '$AdminUserId' order by sequence_number desc limit 1;" 'nexora_audit') 'denial record: category, outcome, source and entity'
}

Invoke-TestCase 'DS-09' 'HQ-scoped user: lists only HQ (+ below) items, DXB item by id -> 404 (REST and not disclosed), creating in DXB -> 403 + one authz.data-scope.denied, nothing committed or published; creating in HQ -> 201' {
    $r = Invoke-Api POST "$UserAdminUrl/api/v1/roles" (@{ code = "RT_DS_$dsTag"; name = "RT data scope $dsTag" } | ConvertTo-Json -Compress)
    Assert-Equal 201 $r.Code "role ($($r.Body))"
    $role = $r.Json.data
    $set = Invoke-Api PUT "$UserAdminUrl/api/v1/roles/$($role.id)/permissions" (@{ permissionKeys = @('sample.item.view', 'sample.item.create', 'audit.record.view'); rowVersion = $role.rowVersion } | ConvertTo-Json -Compress)
    Assert-Equal 200 $set.Code "role permissions ($($set.Body))"
    $ds.Role = $role.id
    Assert-Equal 200 (Invoke-Api PUT "$UserAdminUrl/api/v1/users/$($ds.Clerk.Id)/roles" (@{ organizationId = $ds.Company; roleIds = @($role.id) } | ConvertTo-Json -Compress)).Code 'grant the role to the scoped user'
    Assert-Equal 200 (Set-Scopes $ds.Clerk.Id @((Unit $ds.HQ))).Code 'scope: HQ (+ below)'
    Assert-Equal "RT DS $dsTag FIN,RT DS $dsTag HQ" ((Get-VisibleItemNames $ds.Clerk | Sort-Object) -join ',') 'only HQ and its department'
    Assert-Equal 200 (Invoke-DsAs $ds.Clerk GET "$SampleUrl/api/v1/sample-items/$($ds.Items.HQ)").Code 'HQ item by id'
    Assert-DsError (Invoke-DsAs $ds.Clerk GET "$GatewayUrl/api/v1/sample-items/$($ds.Items.DXB)") 404 'not_found' 'DXB item by id through the gateway'
    $before = Get-ScopeDenials $ds.Clerk.Id
    $name = "RT DS $dsTag denied DXB"
    Assert-DsError (New-DsItem $ds.Clerk $name $ds.DXB) 403 'data_scope.denied' 'create in DXB'
    Wait-Until { (Get-ScopeDenials $ds.Clerk.Id) -ge $before + 1 } 30 'denial audited'
    Start-Sleep -Seconds 2
    Assert-Equal ($before + 1) (Get-ScopeDenials $ds.Clerk.Id) 'exactly one denial record'
    Assert-Equal "$($ds.DXB)|$($ds.Company)" (Get-SqlScalar "select (metadata->>'targetUnitId')||'|'||organization_id from audit.audit_records where action = 'authz.data-scope.denied' and user_id = '$($ds.Clerk.Id)' order by sequence_number desc limit 1;" 'nexora_audit') 'target unit and organisation recorded'
    Assert-Equal '0' (Get-SqlScalar "select count(*) from sample.sample_items where name = '$name';") 'nothing stored'
    Assert-Equal '0' (Get-SqlScalar "select count(*) from wolverine.wolverine_outgoing_envelopes where encode(body,'escape') like '%$name%';") 'no event queued for the rejected item'
    $ok = New-DsItem $ds.Clerk "RT DS $dsTag clerk HQ" $ds.HQ
    Assert-Equal 201 $ok.Code "create in HQ ($($ok.Body))"
    $ds.Items.ClerkHq = $ok.Json.data.id
    Wait-Until { (Get-ItemStatus $ds.Items.ClerkHq) -eq 'Acknowledged' } 30 'the consumer (system operation, scope ignored) acknowledges the item'
}

Invoke-TestCase 'DS-10' 'No scope rows: every item of the active organisation, none of another organisation (404 by id), not the seed item without organisation' {
    $whole = New-DsUser 'whole'
    Assert-Equal 200 (Invoke-Api PUT "$UserAdminUrl/api/v1/users/$($whole.Id)/roles" (@{ organizationId = $ds.Company; roleIds = @($ds.Role) } | ConvertTo-Json -Compress)).Code 'grant the role'
    $foreign = [guid]::NewGuid().ToString()
    Invoke-Sql "insert into sample.sample_items (id, name, status, created_at, organization_id, organization_unit_id) values ('$foreign', 'RT DS $dsTag foreign', 'Created', now(), '$($ds.Holdings)', '$($ds.Holdings)');" | Out-Null
    Assert-Equal "RT DS $dsTag clerk HQ,RT DS $dsTag DXB,RT DS $dsTag FIN,RT DS $dsTag HQ" ((Get-VisibleItemNames $whole | Sort-Object) -join ',') 'all items of NEXORA-TRADING, not the foreign one'
    Assert-Equal 404 (Invoke-DsAs $whole GET "$SampleUrl/api/v1/sample-items/$foreign").Code 'item of another organisation by id'
    $seed = Get-SqlScalar "select id from sample.sample_items where name = 'Platform foundation check';"
    Assert-Equal 404 (Invoke-DsAs $whole GET "$SampleUrl/api/v1/sample-items/$seed").Code 'seed item without organisation (S5-Q2)'
    Assert-Equal 404 (Invoke-Api GET "$SampleUrl/api/v1/sample-items/$seed").Code 'not even for the administrator'
}

Invoke-TestCase 'DS-11' 'OwnRecords: only items the user created; AssignedRecords: only items assigned to the user; both -> own OR assigned; each change applies on the next request' {
    $id = $ds.Clerk.Id
    Assert-Equal 200 (Set-Scopes $id @(@{ scopeType = 'OwnRecords' })).Code 'scope: own records (all units)'
    Assert-Equal "RT DS $dsTag clerk HQ" ((Get-VisibleItemNames $ds.Clerk) -join ',') 'own item only'
    Assert-Equal 404 (Invoke-DsAs $ds.Clerk GET "$SampleUrl/api/v1/sample-items/$($ds.Items.HQ)").Code "someone else's item by id"
    Invoke-Sql "update sample.sample_items set assigned_to_user_id = '$id' where id = '$($ds.Items.DXB)';" | Out-Null   # no API sets assignments yet (S5-Q3)
    Assert-Equal 200 (Set-Scopes $id @(@{ scopeType = 'AssignedRecords' })).Code 'scope: assigned records'
    Assert-Equal "RT DS $dsTag DXB" ((Get-VisibleItemNames $ds.Clerk) -join ',') 'assigned item only'
    Assert-Equal 200 (Set-Scopes $id @(@{ scopeType = 'OwnRecords' }, @{ scopeType = 'AssignedRecords' })).Code 'scope: own + assigned'
    Assert-Equal "RT DS $dsTag clerk HQ,RT DS $dsTag DXB" ((Get-VisibleItemNames $ds.Clerk | Sort-Object) -join ',') 'own or assigned'
    Assert-Equal 200 (Set-Scopes $id @((Unit $ds.DXB))).Code 'scope: DXB'
    Assert-Equal "RT DS $dsTag DXB" ((Get-VisibleItemNames $ds.Clerk) -join ',') 'DXB only, on the next request with the same token'
}

Invoke-TestCase 'DS-12' 'Audit queries (S5-Q1): active organisation only; records without an organisation only for a System Administrator (search and by id -> 404); another organisation filter -> nothing' {
    $ghost = "rt.ds.$dsTag.ghost"
    Assert-Equal 401 (Invoke-Login $ghost 'Wrong-password-1!').Code 'failed login of an unknown user (record without organisation)'
    Wait-Until { (Get-SqlScalar "select count(*) from audit.audit_records where action = 'auth.login.failed' and metadata->>'usernameAttempted' = '$ghost';" 'nexora_audit') -eq '1' } 30 'failed login audited'
    $ghostId = Get-SqlScalar "select id from audit.audit_records where action = 'auth.login.failed' and metadata->>'usernameAttempted' = '$ghost';" 'nexora_audit'
    Assert-Equal '' (Get-SqlScalar "select coalesce(organization_id::text, '') from audit.audit_records where id = '$ghostId';" 'nexora_audit') 'the record has no organisation'
    $from = [uri]::EscapeDataString((Get-Date).ToUniversalTime().AddHours(-1).ToString('o')); $to = [uri]::EscapeDataString((Get-Date).ToUniversalTime().AddHours(1).ToString('o'))
    $search = "$AuditUrl/api/v1/audit/records?from=$from&to=$to&action=auth.login.failed&pageSize=100"
    Assert-True (@((Invoke-Api GET $search).Json.data.items | ForEach-Object id) -contains $ghostId) 'System Administrator finds the record without organisation'
    Assert-Equal 200 (Invoke-Api GET "$AuditUrl/api/v1/audit/records/$ghostId").Code 'System Administrator opens it'
    $clerkSearch = Invoke-DsAs $ds.Clerk GET $search
    Assert-Equal 200 $clerkSearch.Code "clerk search ($($clerkSearch.Body))"
    Assert-True (-not (@($clerkSearch.Json.data.items | ForEach-Object id) -contains $ghostId)) 'clerk does not see the record without organisation'
    Assert-Equal 404 (Invoke-DsAs $ds.Clerk GET "$AuditUrl/api/v1/audit/records/$ghostId").Code 'clerk opening it by id -> 404'
    $own = Invoke-DsAs $ds.Clerk GET "$AuditUrl/api/v1/audit/records?from=$from&to=$to&action=authz.data-scope.denied&pageSize=100"
    Assert-True (@($own.Json.data.items | Where-Object { $_.organizationId -eq $ds.Company }).Count -ge 1) 'clerk sees records of the active organisation'
    Assert-True (@($own.Json.data.items | Where-Object { $_.organizationId -ne $ds.Company }).Count -eq 0) 'and nothing else'
    Assert-Equal 0 ([int](Invoke-Api GET "$AuditUrl/api/v1/audit/records?from=$from&to=$to&organizationId=$($ds.Holdings)").Json.data.totalCount) 'filtering by another organisation finds nothing'
}

if ($IncludeOutageTests) {
    Invoke-TestCase 'DS-13' 'Outage: Redis down -> the data scope is loaded through gRPC and still enforced' {
        $redisStopped = $false
        try {
            & powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $NexoraRepoRoot 'tools\local-dev\stop-redis.ps1') | Out-Null
            $redisStopped = $true
            Assert-Equal "RT DS $dsTag DXB" ((Get-VisibleItemNames $ds.Clerk) -join ',') 'DXB-scoped user still filtered with Redis down'
            Assert-DsError (New-DsItem $ds.Clerk "RT DS $dsTag outage HQ" $ds.HQ) 403 'data_scope.denied' 'write outside the scope still refused'
        }
        finally {
            if ($redisStopped) { & powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $NexoraRepoRoot 'tools\local-dev\start-redis.ps1') | Out-Null }
        }
        Wait-Until { (Invoke-Api GET "$SampleUrl/health/ready" -NoAuth).Code -eq 200 } 60 'Sample readiness after Redis restart'
    }
}
