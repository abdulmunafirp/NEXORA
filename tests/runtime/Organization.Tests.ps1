<#
.SYNOPSIS
    User Administration runtime tests: organisation module and bootstrap user (OrganizationManagement.md §2,
    UserManagement.md §1.5; Sprint 2 checkpoint C3). Dot-sourced by Invoke-RuntimeTests.ps1.

.DESCRIPTION
    Runs against the live User Administration (7121/7122) and Audit (7131) services. Test units use unique codes
    per run (RT-<tag>-...) under the Development sample company NEXORA-TRADING / legal entity NEXORA-HOLDINGS and
    stay in the local database (units are deactivated, never deleted). Users for the assignment and projection tests
    are inserted directly in SQL because the user API arrives in Sprint 3.

    Author: admin@nexroa.com
    Copyright: (c) 2026 NEXORA
#>

$uaDb = 'nexora_useradmin'
$orgTag = [guid]::NewGuid().ToString('N').Substring(0, 6).ToUpperInvariant()
$orgApi = "$UserAdminUrl/api/v1/organizations"

function Get-UaScalar([string] $Sql) { Get-SqlScalar $Sql $uaDb }

function Get-TypeIds {
    $r = Invoke-Api GET "$UserAdminUrl/api/v1/organization-unit-types"
    Assert-Equal 200 $r.Code 'unit types status'
    $map = @{}
    foreach ($t in $r.Json.data) { $map[$t.code] = $t }
    return $map
}

function Get-UnitId([string] $Code) { Get-UaScalar "select id from useradmin.organization_units where code = '$Code';" }

function New-Unit([string] $TypeCode, [string] $ParentId, [string] $Code, [string] $Name, [string] $Currency = $null, [string] $BaseUrl = $orgApi, [hashtable] $Headers = $null) {
    # PowerShell turns a $null [string] parameter into '', so the parent is only sent when there is one.
    $body = [ordered]@{ typeId = $script:Types[$TypeCode].id; code = $Code; name = $Name }
    if ($ParentId) { $body.parentId = $ParentId }
    if ($Currency) { $body.baseCurrencyCode = $Currency }
    Invoke-Api POST $BaseUrl ($body | ConvertTo-Json -Compress) $Headers
}

function Get-Unit([string] $Id) { (Invoke-Api GET "$orgApi/$Id").Json.data }

function Set-UnitStatus([string] $Id, [string] $Action) {
    $unit = Get-Unit $Id
    Invoke-Api POST "$orgApi/$Id/$Action" (@{ rowVersion = $unit.rowVersion } | ConvertTo-Json -Compress)
}

function Assert-ErrorCode($Response, [int] $Status, [string] $Code, [string] $What) {
    Assert-Equal $Status $Response.Code "$What status ($($Response.Body))"
    Assert-True (@($Response.Json.errors | ForEach-Object { $_.code }) -contains $Code) "$What error code $Code (got $(@($Response.Json.errors | ForEach-Object { $_.code }) -join ','))"
}

function Ensure-Exchange([string] $Name) {
    Invoke-Mq PUT "/exchanges/nexora/$(ConvertTo-UriPart $Name)" @{ type = 'fanout'; durable = $true; auto_delete = $false } | Out-Null
}

function New-SqlUser([string] $Username, [string] $OrganizationId, [bool] $Active = $true) {
    $id = [guid]::NewGuid().ToString()
    Invoke-Sql @"
insert into useradmin.users (id, username, email, first_name, last_name, display_name, active, identity_status, system_defined, created_at, created_by)
values ('$id', '$Username', '$Username@rt.nexora.local', 'RT', 'User', 'RT User', $($Active.ToString().ToLower()), 'Pending', false, now(), 'runtime-tests');
insert into useradmin.user_organizations (id, user_id, organization_id, is_default, created_at, created_by)
values ('$([guid]::NewGuid())', '$id', '$OrganizationId', true, now(), 'runtime-tests');
"@ -Database $uaDb | Out-Null
    return $id
}

Write-Host "`n[OR] User Administration: organisations and bootstrap user" -ForegroundColor Cyan
$script:Types = Get-TypeIds
# Shared ids are looked up before the tests, so one failed assertion cannot leave the later tests without them.
$or = @{
    AdminId  = Get-UaScalar "select id from useradmin.users where system_defined;"
    Company  = Get-UnitId 'NEXORA-TRADING'
    Holdings = Get-UnitId 'NEXORA-HOLDINGS'
    Hq       = Get-UnitId 'HQ'
    Fin      = Get-UnitId 'FIN'
}

# Number of audit records of the bootstrap administrator's creation that the audit trail can still contain: 1 when the
# trail reaches back to the creation, 0 when it starts later (trail reset by tools\local-dev\clean-test-data.ps1, or
# partitions dropped by audit retention). The creation must never be recorded twice.
function Get-ExpectedBootstrapAuditCount {
    $created = Get-UaScalar "select to_char(created_at at time zone 'UTC', 'YYYY-MM-DD HH24:MI:SS.US') from useradmin.users where id = '$($or.AdminId)';"
    # recorded_at (accepted by the Audit service), not occurred_at: the audit tests write records with back-dated occurred_at.
    $coversCreation = Get-SqlScalar "select coalesce(min(recorded_at) <= timestamptz '$created+00', false) from audit.audit_records;" 'nexora_audit'
    if ($coversCreation -eq 't') { return '1' } else { return '0' }
}

Invoke-TestCase 'OR-01' 'Startup: reference types and currencies, Development sample hierarchy and bootstrap admin seeded exactly once' {
    foreach ($code in 'ENTERPRISE', 'LEGAL_ENTITY', 'COMPANY', 'BUSINESS_UNIT', 'BRANCH', 'DEPARTMENT', 'WAREHOUSE') { Assert-True $script:Types.ContainsKey($code) "type $code seeded" }
    Assert-True $script:Types['ENTERPRISE'].isRoot 'ENTERPRISE is the root type'
    Assert-True $script:Types['COMPANY'].isFinancialEntity 'COMPANY is the financial entity'
    Assert-True (@($script:Types['BRANCH'].allowedParentTypeIds) -contains $script:Types['COMPANY'].id) 'BRANCH allowed under COMPANY'
    Assert-True ([int](Get-UaScalar 'select count(*) from useradmin.currencies;') -ge 150) 'ISO 4217 currencies seeded'
    Assert-Equal '0|1|2|3|3|4|4' ((Invoke-Sql "select depth from useradmin.organization_units where code in ('NEXORA-GROUP','NEXORA-HOLDINGS','NEXORA-TRADING','HQ','DXB','FIN','WH1') order by depth;" -Scalar -Database $uaDb) -join '|') 'sample hierarchy depths'
    Assert-Equal '1' (Get-UaScalar "select count(*) from useradmin.organization_units where code = 'NEXORA-GROUP';") 'sample root seeded once'
    Assert-Equal 'AED' (Get-UaScalar "select base_currency_code from useradmin.organization_units where code = 'NEXORA-TRADING';") 'sample company base currency from Seed:SampleBaseCurrency'
    $boot = Get-UaScalar "select count(*)||'|'||min(u.username)||'|'||bool_and(u.active)||'|'||min(o.code) from useradmin.users u join useradmin.user_organizations uo on uo.user_id = u.id and uo.is_default join useradmin.organization_units o on o.id = uo.organization_id where u.system_defined;"
    Assert-Equal '1|admin|true|NEXORA-TRADING' $boot 'one bootstrap administrator, default organisation NEXORA-TRADING'
    $expected = Get-ExpectedBootstrapAuditCount
    $what = if ($expected -eq '1') { 'bootstrap creation audited exactly once' } else { 'bootstrap creation not audited twice (audit trail starts after it)' }
    Assert-Equal $expected (Get-SqlScalar "select count(*) from audit.audit_records where action = 'admin.user.created' and entity_id = '$($or.AdminId)';" 'nexora_audit') $what
    Assert-True ($or.Company -and $or.Holdings -and $or.Hq -and $or.Fin) 'sample units NEXORA-TRADING, NEXORA-HOLDINGS, HQ and FIN present'
}

Invoke-TestCase 'OR-02' 'Parent rules from unit types: Branch under Department -> 400; second root -> 409; Branch under Company -> 201 (gateway)' {
    Assert-ErrorCode (New-Unit 'BRANCH' $or.Fin "RT-$orgTag-BAD" 'Bad branch') 400 'organization.parent_type_not_allowed' 'branch under department'
    Assert-ErrorCode (New-Unit 'ENTERPRISE' $null "RT-$orgTag-ROOT" 'Second root') 409 'organization.root_exists' 'second active root'
    Assert-ErrorCode (New-Unit 'ENTERPRISE' $or.Company "RT-$orgTag-ROOT2" 'Root with parent') 400 'organization.root_has_no_parent' 'root type with a parent'
    Assert-ErrorCode (New-Unit 'BRANCH' $null "RT-$orgTag-ORPHAN" 'Orphan') 400 'organization.parent_required' 'branch without parent'
    $r = New-Unit 'BRANCH' $or.Company "RT-$orgTag-B1" 'RT branch' -BaseUrl "$GatewayUrl/api/v1/organizations"
    Assert-Equal 201 $r.Code "branch under company through the gateway ($($r.Body))"
    Assert-Equal "/api/v1/organizations/$($r.Json.data.id)" (($r.Head -split "`n" | Where-Object { $_ -match '^Location:' }) -replace '^Location:\s*', '').Trim() 'Location header'
    $companyDepth = [int](Get-UaScalar "select depth from useradmin.organization_units where id = '$($or.Company)';")
    Assert-Equal ($companyDepth + 1) $r.Json.data.depth 'depth is one below the company'
    Assert-True ($r.Json.data.path.EndsWith("$($r.Json.data.id)/")) 'materialised path ends with the unit id'
}

Invoke-TestCase 'OR-03' 'Currency rules: Company without currency -> 400; Branch with currency -> 400; unknown currency -> 400' {
    Assert-ErrorCode (New-Unit 'COMPANY' $or.Holdings "RT-$orgTag-NOCUR" 'No currency') 400 'organization.base_currency_required' 'company without base currency'
    Assert-ErrorCode (New-Unit 'BRANCH' $or.Company "RT-$orgTag-CURBR" 'Branch with currency' 'AED') 400 'organization.base_currency_not_allowed' 'branch with base currency'
    Assert-ErrorCode (New-Unit 'COMPANY' $or.Holdings "RT-$orgTag-BADCUR" 'Unknown currency' 'ZZZ') 400 'organization.currency_unknown' 'unknown currency'
}

Invoke-TestCase 'OR-04' 'Codes: stored as typed (letter case kept), format checked (400), unique ignoring case (409)' {
    $r = New-Unit 'COMPANY' $or.Holdings "RT-$orgTag-CO" 'RT company' 'usd'
    Assert-Equal 201 $r.Code "company create ($($r.Body))"
    Assert-True ($r.Json.data.code -ceq "RT-$orgTag-CO") "code stored as typed (got '$($r.Json.data.code)')"
    $mixed = New-Unit 'BRANCH' $r.Json.data.id "Rt-$orgTag-Mixed" 'RT mixed-case branch'
    Assert-Equal 201 $mixed.Code "mixed-case code accepted ($($mixed.Body))"
    Assert-True ($mixed.Json.data.code -ceq "Rt-$orgTag-Mixed") "mixed-case code not converted (got '$($mixed.Json.data.code)')"
    Assert-ErrorCode (New-Unit 'BRANCH' $r.Json.data.id "rt-$($orgTag.ToLower())-mixed" 'Duplicate in lower case') 409 'organization.code_duplicate' 'duplicate code in another letter case'
    Assert-Equal 200 (Set-UnitStatus $mixed.Json.data.id 'deactivate').Code 'mixed-case branch deactivated again (keeps the later deactivation tests unchanged)'
    Assert-Equal 'USD' $r.Json.data.baseCurrencyCode 'currency stored upper-case'
    $or.TestCompany = $r.Json.data.id
    Assert-ErrorCode (New-Unit 'BRANCH' $or.TestCompany "RT $orgTag !" 'Bad code') 400 'organization.code_invalid' 'invalid characters in code'
    Assert-ErrorCode (New-Unit 'BRANCH' $or.TestCompany "RT-$orgTag-CO" 'Duplicate') 409 'organization.code_duplicate' 'duplicate code'
}

Invoke-TestCase 'OR-05' 'Deactivation: blocked by active children and by active user assignments (409); succeeds afterwards; reactivation needs an active parent' {
    $branch = (New-Unit 'BRANCH' $or.TestCompany "RT-$orgTag-CO-BR" 'RT company branch').Json.data.id
    Assert-ErrorCode (Set-UnitStatus $or.TestCompany 'deactivate') 409 'organization.has_active_children' 'deactivate parent with active child'
    $r = Set-UnitStatus $branch 'deactivate'
    Assert-Equal 200 $r.Code "deactivate child ($($r.Body))"
    Assert-Equal 'false' $r.Json.data.active 'child inactive'
    $or.TestUser = New-SqlUser "rt.$($orgTag.ToLower()).user" $or.TestCompany
    Assert-ErrorCode (Set-UnitStatus $or.TestCompany 'deactivate') 409 'organization.has_active_users' 'deactivate company with an active assigned user'
    Invoke-Sql "update useradmin.users set active = false where id = '$($or.TestUser)';" -Database $uaDb | Out-Null
    New-CaptureQueue 'rt-capture-orgstatus' 'Nexora.Contracts.IntegrationEvents.Organizations.OrganizationStatusChangedV1'
    $r = Set-UnitStatus $or.TestCompany 'deactivate'
    Assert-Equal 200 $r.Code "deactivate company after children and users ($($r.Body))"
    Assert-ErrorCode (Set-UnitStatus $branch 'reactivate') 409 'organization.parent_inactive' 'reactivate child of an inactive parent'
    Assert-Equal 200 (Set-UnitStatus $or.TestCompany 'reactivate').Code 'reactivate company'
    Assert-Equal 200 (Set-UnitStatus $branch 'reactivate').Code 'reactivate child'
    Wait-Until { $script:OrStatusMsgs = @(Get-CapturedMessages 'rt-capture-orgstatus'); @($script:OrStatusMsgs | Where-Object { $_.Text -like "*$($or.TestCompany)*" }).Count -ge 2 } 20 'OrganizationStatusChangedV1 events'
    Remove-CaptureQueue 'rt-capture-orgstatus'
    $statuses = @($script:OrStatusMsgs | Where-Object { $_.Text -like "*$($or.TestCompany)*" } | ForEach-Object { ($_.Text | ConvertFrom-Json).status })
    Assert-Equal 'Inactive,Active' ($statuses -join ',') 'status events for the company, in order'
    $or.Branch = $branch
}

Invoke-TestCase 'OR-06' 'Create/edit/status changes are audited with previous and new values and the request correlation id' {
    $corr = "rt-or06-$orgTag"
    $unit = Get-Unit $or.TestCompany
    $body = @{ name = 'RT company renamed'; legalName = 'RT Company LLC'; registrationNumber = $null; baseCurrencyCode = 'USD'; rowVersion = $unit.rowVersion } | ConvertTo-Json -Compress
    $r = Invoke-Api PUT "$orgApi/$($or.TestCompany)" $body @{ 'X-Correlation-ID' = $corr }
    Assert-Equal 200 $r.Code "update ($($r.Body))"
    Wait-Until { [int](Get-SqlScalar "select count(*) from audit.audit_records where correlation_id = '$corr';" 'nexora_audit') -eq 1 } 30 'update audit record'
    $row = Get-SqlScalar "select action||'|'||category||'|'||(previous_values->>'name')||'|'||(new_values->>'name')||'|'||coalesce(previous_values->>'legalName','null')||'|'||(new_values->>'legalName')||'|'||(new_values ? 'baseCurrencyCode')::text from audit.audit_records where correlation_id = '$corr';" 'nexora_audit'
    Assert-Equal 'admin.organization.updated|Organization|RT company|RT company renamed|null|RT Company LLC|false' $row 'only changed fields, previous and new'
    $actions = (Invoke-Sql "select action from audit.audit_records where entity_id = '$($or.TestCompany)' order by sequence_number;" -Scalar -Database 'nexora_audit') -join ','
    Assert-Equal 'admin.organization.created,admin.organization.deactivated,admin.organization.reactivated,admin.organization.updated' $actions 'audit trail of the test company'
    Assert-Equal 'true|false' (Get-SqlScalar "select (previous_values->>'active')||'|'||(new_values->>'active') from audit.audit_records where entity_id = '$($or.TestCompany)' and action = 'admin.organization.deactivated';" 'nexora_audit') 'status change values'
}

Invoke-TestCase 'OR-07' 'Events: OrganizationCreatedV1 and OrganizationUpdatedV1 carry the unit, changed fields and correlation id' {
    foreach ($e in 'OrganizationCreatedV1', 'OrganizationUpdatedV1') { Ensure-Exchange "Nexora.Contracts.IntegrationEvents.Organizations.$e"; New-CaptureQueue "rt-capture-$($e.ToLower())" "Nexora.Contracts.IntegrationEvents.Organizations.$e" }
    try {
        $corr = "rt-or07-$orgTag"
        $created = New-Unit 'DEPARTMENT' $or.TestCompany "RT-$orgTag-DEP" 'RT department' -Headers @{ 'X-Correlation-ID' = $corr }
        Assert-Equal 201 $created.Code "department create ($($created.Body))"
        $id = $created.Json.data.id
        $body = @{ name = 'RT department renamed'; rowVersion = $created.Json.data.rowVersion } | ConvertTo-Json -Compress
        Assert-Equal 200 (Invoke-Api PUT "$orgApi/$id" $body).Code 'rename department'
        Wait-Until { $script:OrCreated = @(Get-CapturedMessages 'rt-capture-organizationcreatedv1') | Where-Object { $_.Text -like "*$id*" } | Select-Object -First 1; $null -ne $script:OrCreated } 20 'OrganizationCreatedV1'
        Wait-Until { $script:OrUpdated = @(Get-CapturedMessages 'rt-capture-organizationupdatedv1') | Where-Object { $_.Text -like "*$id*" } | Select-Object -First 1; $null -ne $script:OrUpdated } 20 'OrganizationUpdatedV1'
        $c = $script:OrCreated.Text | ConvertFrom-Json
        Assert-Equal "RT-$orgTag-DEP|DEPARTMENT|$($or.TestCompany)|False|$corr" "$($c.code)|$($c.typeCode)|$($c.parentId)|$($c.isFinancialEntity)|$($c.correlationId)" 'created event payload'
        $u = $script:OrUpdated.Text | ConvertFrom-Json
        Assert-Equal 'RT department renamed|name' "$($u.name)|$(@($u.changedFields) -join ',')" 'updated event payload'
        $script:OrStatusTemplate = $script:OrCreated
    }
    finally { foreach ($e in 'organizationcreatedv1', 'organizationupdatedv1') { Remove-CaptureQueue "rt-capture-$e" } }
}

Invoke-TestCase 'OR-08' 'Optimistic concurrency: a stale row version returns 409 concurrency_conflict; the current one succeeds' {
    $unit = Get-Unit $or.Branch
    $body = @{ name = 'RT branch v2'; rowVersion = $unit.rowVersion } | ConvertTo-Json -Compress
    $first = Invoke-Api PUT "$orgApi/$($or.Branch)" $body
    Assert-Equal 200 $first.Code "first update ($($first.Body))"
    Assert-True ($first.Json.data.rowVersion -ne $unit.rowVersion) 'row version changes on update'
    $stale = Invoke-Api PUT "$orgApi/$($or.Branch)" (@{ name = 'RT branch v3'; rowVersion = $unit.rowVersion } | ConvertTo-Json -Compress)
    Assert-ErrorCode $stale 409 'concurrency_conflict' 'stale update'
    Assert-Equal 'RT branch v2' (Get-Unit $or.Branch).name 'stale update not applied'
}

Invoke-TestCase 'OR-09' 'gRPC OrganizationService: GetOrganization, GetDescendants (full subtree) and IsUserAssigned' {
    $tokenFile = Join-Path $TestRunDir 'token.txt'
    [IO.File]::WriteAllText($tokenFile, $script:Token)
    $prev = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    $out = dotnet run --no-build --project (Join-Path $PSScriptRoot 'GrpcProbe') -- organization $tokenFile $or.Company $or.AdminId $or.Hq 2>&1 | Out-String
    $ErrorActionPreference = $prev
    $lines = @{}; foreach ($l in ($out -split "`r?`n")) { if ($l -match '^([a-z-]+)=(.*)$') { $lines[$Matches[1]] = $Matches[2] } }
    Assert-Equal 'OK:NEXORA-TRADING:COMPANY:True:AED:2' $lines['get'] 'GetOrganization'
    Assert-Equal 'NotFound' $lines['get-unknown'] 'unknown id'
    Assert-Equal 'InvalidArgument' $lines['get-invalid'] 'invalid id'
    Assert-Equal 'Unauthenticated' $lines['get-anonymous'] 'anonymous call'
    $expected = @(Invoke-Sql "select code from useradmin.organization_units where path like (select path from useradmin.organization_units where code = 'NEXORA-TRADING') || '%' order by path;" -Scalar -Database $uaDb) -join ','
    Assert-Equal "OK:$expected" $lines['descendants'] 'GetDescendants returns the full subtree ordered by path'
    Assert-True ($lines['descendants'] -match 'HQ' -and $lines['descendants'] -match 'WH1') 'subtree includes branches, department and warehouse'
    Assert-Equal 'OK:True' $lines['assigned'] 'bootstrap admin assigned to NEXORA-TRADING'
    Assert-Equal 'OK:False' $lines['assigned-non-financial'] 'assignment check is for financial entities only'
    Assert-Equal 'OK:False' $lines['assigned-unknown-user'] 'unknown user'
}

Invoke-TestCase 'OR-10' 'Unit types: add a type; financial flag, used parent and deactivation are protected once in use; single root type' {
    $code = "RT_TEAM_$orgTag"
    $r = Invoke-Api POST "$UserAdminUrl/api/v1/organization-unit-types" (@{ code = $code; name = 'RT Team'; isFinancialEntity = $false; sortOrder = 99; allowedParentTypeIds = @($script:Types['DEPARTMENT'].id, $script:Types['BRANCH'].id) } | ConvertTo-Json -Compress)
    Assert-Equal 201 $r.Code "create type ($($r.Body))"
    $type = $r.Json.data
    $script:Types[$code] = $type
    $rootTry = Invoke-Api POST "$UserAdminUrl/api/v1/organization-unit-types" (@{ code = "RT_ROOT_$orgTag"; name = 'RT Root'; isFinancialEntity = $false; sortOrder = 1; allowedParentTypeIds = @() } | ConvertTo-Json -Compress)
    Assert-ErrorCode $rootTry 400 'organization.root_type_exists' 'second root type'
    $unit = New-Unit $code $or.Branch "RT-$orgTag-TEAM" 'RT team'
    Assert-Equal 201 $unit.Code "unit of the new type ($($unit.Body))"
    $flag = Invoke-Api PUT "$UserAdminUrl/api/v1/organization-unit-types/$($type.id)" (@{ name = 'RT Team'; isFinancialEntity = $true; sortOrder = 99; allowedParentTypeIds = $type.allowedParentTypeIds; rowVersion = $type.rowVersion } | ConvertTo-Json -Compress)
    Assert-ErrorCode $flag 409 'organization.type_in_use' 'financial flag of a type in use'
    $dropParent = Invoke-Api PUT "$UserAdminUrl/api/v1/organization-unit-types/$($type.id)" (@{ name = 'RT Team'; isFinancialEntity = $false; sortOrder = 99; allowedParentTypeIds = @($script:Types['DEPARTMENT'].id); rowVersion = $type.rowVersion } | ConvertTo-Json -Compress)
    Assert-ErrorCode $dropParent 409 'organization.type_parent_in_use' 'removing a parent type that units use'
    $deact = Invoke-Api POST "$UserAdminUrl/api/v1/organization-unit-types/$($type.id)/deactivate" (@{ rowVersion = $type.rowVersion } | ConvertTo-Json -Compress)
    Assert-ErrorCode $deact 409 'organization.type_in_use' 'deactivating a type in use'
    $rename = Invoke-Api PUT "$UserAdminUrl/api/v1/organization-unit-types/$($type.id)" (@{ name = 'RT Team (renamed)'; isFinancialEntity = $false; sortOrder = 98; allowedParentTypeIds = $type.allowedParentTypeIds; rowVersion = $type.rowVersion } | ConvertTo-Json -Compress)
    Assert-Equal 200 $rename.Code "rename type ($($rename.Body))"
    Wait-Until { [int](Get-SqlScalar "select count(*) from audit.audit_records where entity_id = '$($type.id)' and action = 'admin.organization-type.updated';" 'nexora_audit') -eq 1 } 30 'type update audited'
}

Invoke-TestCase 'OR-11' 'Read API: tree, search, children, currencies; 401 without token; 404 for an unknown unit' {
    $tree = Invoke-Api GET "$GatewayUrl/api/v1/organizations/tree"
    Assert-Equal 200 $tree.Code 'tree through the gateway'
    Assert-Equal 'NEXORA-GROUP' @($tree.Json.data)[0].code 'tree root'
    $s = Invoke-Api GET "$orgApi`?search=rt-$($orgTag.ToLower())&typeCode=branch&active=true"
    Assert-Equal 200 $s.Code 'search'
    Assert-True (@($s.Json.data.items | ForEach-Object code) -contains "RT-$orgTag-B1") 'case-insensitive search by code with type and status filters'
    Assert-True (-not (@($s.Json.data.items | ForEach-Object typeCode) | Where-Object { $_ -ne 'BRANCH' })) 'only branches returned'
    $children = Invoke-Api GET "$orgApi/$($or.Company)/children"
    Assert-True (@($children.Json.data | ForEach-Object code) -contains 'HQ') 'children of the company'
    $cur = Invoke-Api GET "$GatewayUrl/api/v1/currencies"
    Assert-True (@($cur.Json.data | ForEach-Object code) -contains 'AED') 'currencies through the gateway'
    Assert-Equal 401 (Invoke-Api GET "$GatewayUrl/api/v1/organizations/tree" -NoAuth).Code 'no token through the gateway'
    Assert-Equal 401 (Invoke-Api GET "$orgApi/tree" -NoAuth).Code 'no token on the service'
    Assert-Equal 404 (Invoke-Api GET "$orgApi/$([guid]::NewGuid())").Code 'unknown unit'
    Assert-Equal 400 (Invoke-Api GET "$orgApi`?pageSize=500").Code 'page size over 100'
}

Invoke-TestCase 'OR-12' 'Identity projections: UserIdentityProvisionedV1 sets Provisioned; UserLoginRecordedV1 keeps the newest login; redelivery is idempotent' {
    $userId = New-SqlUser "rt.$($orgTag.ToLower()).proj" $or.Company
    $template = $script:OrStatusTemplate
    Assert-True ($null -ne $template) 'captured message template from OR-07'
    $send = {
        param([string] $Type, [hashtable] $Payload, [string] $MessageId)
        $msg = $template | ConvertTo-Json -Depth 10 | ConvertFrom-Json
        $msg.properties.type = "Nexora.Contracts.IntegrationEvents.Identity.$Type"
        Send-ToEventQueue $msg $MessageId ($Payload | ConvertTo-Json -Compress) "nexora-useradmin.Nexora.Contracts.IntegrationEvents.Identity.$Type"
    }
    & $send 'UserIdentityProvisionedV1' @{ targetUserId = $userId; eventId = [guid]::NewGuid().ToString(); occurredAt = (Get-Date).ToUniversalTime().ToString('o') } ([guid]::NewGuid().ToString())
    Wait-Until { (Get-UaScalar "select identity_status from useradmin.users where id = '$userId';") -eq 'Provisioned' } 20 'identity status Provisioned'
    $newer = '2026-11-01T10:00:00Z'; $older = '2026-10-01T10:00:00Z'
    $loginEvent = [guid]::NewGuid().ToString()
    & $send 'UserLoginRecordedV1' @{ targetUserId = $userId; loggedInAt = $newer; eventId = $loginEvent; occurredAt = $newer } ([guid]::NewGuid().ToString())
    Wait-Until { (Get-UaScalar "select to_char(last_login_at at time zone 'UTC', 'YYYY-MM-DD HH24:MI') from useradmin.users where id = '$userId';") -eq '2026-11-01 10:00' } 20 'last login projected'
    & $send 'UserLoginRecordedV1' @{ targetUserId = $userId; loggedInAt = $older; eventId = [guid]::NewGuid().ToString(); occurredAt = $older } ([guid]::NewGuid().ToString())
    & $send 'UserLoginRecordedV1' @{ targetUserId = $userId; loggedInAt = $newer; eventId = $loginEvent; occurredAt = $newer } ([guid]::NewGuid().ToString())
    Start-Sleep -Seconds 4
    Assert-Equal '2026-11-01 10:00' (Get-UaScalar "select to_char(last_login_at at time zone 'UTC', 'YYYY-MM-DD HH24:MI') from useradmin.users where id = '$userId';") 'older login ignored'
    Assert-Equal '1' (Get-UaScalar "select count(*) from useradmin.processed_integration_events where event_id = '$loginEvent';") 'redelivered login event processed once'
    Invoke-Sql "update useradmin.users set active = false where id = '$userId';" -Database $uaDb | Out-Null
}
