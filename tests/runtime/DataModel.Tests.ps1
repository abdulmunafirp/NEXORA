<#
.SYNOPSIS
    Data-model standardisation runtime tests (Phase1_NextStep2_Plan.md, next_step.md 2026-11-21). Dot-sourced by
    Invoke-RuntimeTests.ps1.

.DESCRIPTION
    DM-01..DM-04: boolean `active` instead of status/is_active (API and database); `system_defined` instead of
    is_system_bootstrap; Code fields stored as typed and unique ignoring case; reusable addresses (address types,
    addresses + organization_unit_addresses with foreign keys, replace semantics, validation, audit, concurrency).
    Self-contained: works on the seeded hierarchy (HQ) and cleans up by deactivating what it creates.

    Author: admin@nexroa.com
    Copyright: (c) 2026 NEXORA
#>

$dmTag = [guid]::NewGuid().ToString('N').Substring(0, 6)
$dmUnits = "$GatewayUrl/api/v1/organizations"

function Get-DmScalar([string] $Sql) { Get-SqlScalar $Sql 'nexora_useradmin' }

function Assert-DmError($Response, [int] $Code, [string] $ErrorCode, [string] $What) {
    Assert-Equal $Code $Response.Code "$What status ($($Response.Body))"
    Assert-True (@($Response.Json.errors | ForEach-Object code) -contains $ErrorCode) "$What error code $ErrorCode ($($Response.Body))"
}

# A department under the seeded HQ branch, with optional addresses.
function New-DmUnit([string] $Code, [object[]] $Addresses = @()) {
    $typeId = Get-DmScalar "select id from useradmin.organization_unit_types where code = 'DEPARTMENT';"
    $hq = Get-DmScalar "select id from useradmin.organization_units where code = 'HQ';"
    $body = @{ typeId = $typeId; parentId = $hq; code = $Code; name = "RT DM $Code"; addresses = @($Addresses) }
    Invoke-Api POST $dmUnits ($body | ConvertTo-Json -Compress -Depth 5)
}

function Update-DmUnit($Unit, $Addresses, [long] $RowVersion = $Unit.rowVersion) {
    $body = [ordered]@{ name = $Unit.name; legalName = $Unit.legalName; registrationNumber = $Unit.registrationNumber; baseCurrencyCode = $null; rowVersion = $RowVersion }
    if ($null -ne $Addresses) { $body.addresses = @($Addresses) }
    Invoke-Api PUT "$dmUnits/$($Unit.id)" ($body | ConvertTo-Json -Compress -Depth 5)
}

function Remove-DmUnit([string] $Id) {
    $unit = (Invoke-Api GET "$dmUnits/$Id").Json.data
    Invoke-Api POST "$dmUnits/$Id/deactivate" (@{ rowVersion = $unit.rowVersion } | ConvertTo-Json -Compress) | Out-Null
}

Invoke-TestCase 'DM-01' 'Activation flag: boolean active in the API (no status/isActive) and the database (no status/is_active columns); active filter and sort' {
    $columns = Get-DmScalar "select string_agg(table_schema||'.'||table_name||'.'||column_name, ',') from information_schema.columns where table_schema in ('useradmin') and column_name in ('status', 'is_active');"
    Assert-Equal '' "$columns" 'no status / is_active columns left in useradmin'
    foreach ($db in @(@('nexora_identity', 'identity'), @('nexora_config', 'config'))) {
        Assert-Equal '0' (Get-SqlScalar "select count(*) from information_schema.columns where table_schema = '$($db[1])' and column_name = 'is_active';" $db[0]) "no is_active column in $($db[1])"
    }
    $users = Invoke-Api GET "$GatewayUrl/api/v1/users?active=true&sortBy=active&pageSize=5"
    Assert-Equal 200 $users.Code "active filter and sort ($($users.Body))"
    $row = @($users.Json.data.items)[0]
    Assert-True ($row.active -is [bool] -and $row.active) 'list row has a boolean active = true'
    Assert-True ($null -eq $row.PSObject.Properties['status']) 'list row has no status field'
    Assert-Equal 400 (Invoke-Api GET "$GatewayUrl/api/v1/users?active=maybe").Code 'invalid active flag'
    $role = @((Invoke-Api GET "$GatewayUrl/api/v1/roles").Json.data | Where-Object code -eq 'SYSTEM_ADMINISTRATOR')[0]
    Assert-True ($role.active -is [bool] -and $null -eq $role.PSObject.Properties['status']) 'role has a boolean active and no status'
    $menu = @((Invoke-Api GET "$GatewayUrl/api/v1/menu-items").Json.data)[0]
    Assert-True ($menu.active -is [bool] -and $null -eq $menu.PSObject.Properties['isActive']) 'menu item has active, not isActive'
}

Invoke-TestCase 'DM-02' 'system_defined replaces is_system_bootstrap: column renamed with data kept, API field systemDefined' {
    Assert-Equal '0' (Get-DmScalar "select count(*) from information_schema.columns where table_schema = 'useradmin' and table_name = 'users' and column_name = 'is_system_bootstrap';") 'old column gone'
    $adminId = Get-DmScalar "select id from useradmin.users where system_defined;"
    Assert-Equal $AdminUserId $adminId 'the bootstrap administrator is still the (only) system-defined user'
    $user = (Invoke-Api GET "$GatewayUrl/api/v1/users/$adminId").Json.data
    Assert-True ($user.systemDefined -eq $true -and $null -eq $user.PSObject.Properties['isSystemBootstrap']) 'API returns systemDefined = true and no isSystemBootstrap'
}

Invoke-TestCase 'DM-03' 'Code fields: organisation codes stored as typed (no upper-casing), unique ignoring case' {
    $code = "Rt-Dm-$dmTag"
    $r = New-DmUnit $code
    Assert-Equal 201 $r.Code "create ($($r.Body))"
    Assert-True ($r.Json.data.code -ceq $code) "code kept as typed (got '$($r.Json.data.code)')"
    Assert-DmError (New-DmUnit $code.ToUpperInvariant()) 409 'organization.code_duplicate' 'same code in upper case'
    Assert-Equal "1" (Get-DmScalar "select count(*) from pg_indexes where schemaname = 'useradmin' and indexname = 'ux_organization_units_code_ci';") 'case-insensitive unique index present'
    Remove-DmUnit $r.Json.data.id

    $menu = "$GatewayUrl/api/v1/menu-items"
    $adminNode = @((Invoke-Api GET $menu).Json.data | Where-Object code -eq 'administration')[0]
    $item = @{ parentId = $adminNode.id; code = " Rt.Dm.$dmTag "; title = 'RT DM item'; icon = 'StarOutlined'; route = '/administration/users'; permissionKey = 'admin.user.view'; sortOrder = 98 }
    $created = Invoke-Api POST $menu ($item | ConvertTo-Json -Compress)
    Assert-Equal 200 $created.Code "menu code with surrounding spaces accepted ($($created.Body))"
    $node = @(@($created.Json.data | Where-Object code -eq 'administration')[0].children | Where-Object code -eq "rt.dm.$dmTag")[0]
    Assert-True ($node.code -ceq "Rt.Dm.$dmTag") "menu code trimmed, letter case kept (got '$($node.code)')"
    Invoke-Api POST "$menu/$($node.id)/deactivate" (@{ rowVersion = $node.rowVersion } | ConvertTo-Json -Compress) | Out-Null
}

Invoke-TestCase 'DM-05' 'Duplicate keys under concurrency: simultaneous creates of one code in different letter cases -> exactly one 201, the rest 409 organization.code_duplicate, never 500' {
    Add-Type -AssemblyName System.Net.Http
    $client = New-Object System.Net.Http.HttpClient
    $client.DefaultRequestHeaders.Authorization = New-Object System.Net.Http.Headers.AuthenticationHeaderValue('Bearer', $script:Token)
    $typeId = Get-DmScalar "select id from useradmin.organization_unit_types where code = 'DEPARTMENT';"
    $hq = Get-DmScalar "select id from useradmin.organization_units where code = 'HQ';"
    $variants = @("RT-RACE-$dmTag", "rt-race-$dmTag", "Rt-Race-$dmTag", "RT-race-$dmTag", "rt-RACE-$dmTag", "rT-rAcE-$dmTag", "Rt-RACE-$dmTag", "rt-Race-$dmTag")
    # Each request carries the same code in another letter case; they are sent together so several pass the
    # handler's duplicate check and the unique index on lower(code) decides.
    $tasks = foreach ($code in $variants) {
        $json = @{ typeId = $typeId; parentId = $hq; code = $code; name = "RT DM race $code" } | ConvertTo-Json -Compress
        $client.PostAsync($dmUnits, (New-Object System.Net.Http.StringContent($json, [Text.Encoding]::UTF8, 'application/json')))
    }
    [Threading.Tasks.Task]::WaitAll([Threading.Tasks.Task[]]@($tasks))
    $results = @($tasks | ForEach-Object { [pscustomobject]@{ Code = [int]$_.Result.StatusCode; Body = $_.Result.Content.ReadAsStringAsync().Result } })
    $summary = ($results | Group-Object Code | Sort-Object Name | ForEach-Object { "$($_.Name)x$($_.Count)" }) -join ','
    Assert-Equal 0 @($results | Where-Object Code -ge 500).Count "no server error ($summary)"
    Assert-Equal 1 @($results | Where-Object Code -eq 201).Count "exactly one create succeeds ($summary)"
    foreach ($r in @($results | Where-Object Code -eq 409)) { Assert-True ($r.Body -like '*organization.code_duplicate*') "409 carries organization.code_duplicate ($($r.Body))" }
    Assert-Equal '1' (Get-DmScalar "select count(*) from useradmin.organization_units where lower(code) = lower('RT-RACE-$dmTag');") 'one unit stored'
    $client.Dispose()
    Remove-DmUnit (Get-DmScalar "select id from useradmin.organization_units where lower(code) = lower('RT-RACE-$dmTag');")
}

Invoke-TestCase 'DM-04' 'Addresses: types endpoint; create/replace/keep via organization_unit_addresses (FKs, one per type); validation 400; audit; stale row version 409' {
    $types = (Invoke-Api GET "$dmUnits/address-types").Json.data
    Assert-Equal 'REGISTERED,BILLING,SHIPPING,CORRESPONDENCE' (@($types | ForEach-Object code) -join ',') 'standard address types in display order'
    $registered = @{ addressTypeCode = 'registered'; line1 = ' Building 1, Street 2 '; city = 'Dubai'; countryCode = 'ae' }
    $billing = @{ addressTypeCode = 'BILLING'; line1 = 'PO Box 123'; postalCode = '00000'; countryCode = 'AE' }
    $r = New-DmUnit "RT-DMA-$dmTag" @($registered, $billing)
    Assert-Equal 201 $r.Code "create with two addresses ($($r.Body))"
    $unit = $r.Json.data
    Assert-Equal 'REGISTERED:Building 1, Street 2:AE|BILLING:PO Box 123:AE' ((@($unit.addresses) | ForEach-Object { "$($_.addressTypeCode):$($_.line1):$($_.countryCode)" }) -join '|') 'stored trimmed, type and country upper-case, ordered by type'
    Assert-Equal '2' (Get-DmScalar "select count(*) from useradmin.organization_unit_addresses l join useradmin.addresses a on a.id = l.address_id where l.organization_unit_id = '$($unit.id)';") 'two link rows with their address rows'
    $registeredId = @($unit.addresses)[0].id

    Assert-DmError (Update-DmUnit $unit @($billing, $billing)) 400 'address.type_duplicate' 'same type twice'
    Assert-DmError (Update-DmUnit $unit @(@{ addressTypeCode = 'HOLIDAY'; line1 = 'x' })) 400 'address.type_unknown' 'unknown address type'
    Assert-DmError (Update-DmUnit $unit @(@{ addressTypeCode = 'BILLING'; line1 = 'x'; countryCode = 'UAE' })) 400 'address.country_invalid' 'three-letter country'
    Assert-DmError (Update-DmUnit $unit @(@{ addressTypeCode = 'BILLING'; line1 = ' ' })) 400 'address.line1_required' 'blank line 1'
    $nullEntry = Invoke-Api PUT "$dmUnits/$($unit.id)" ('{"name":"' + $unit.name + '","addresses":[null],"rowVersion":' + $unit.rowVersion + '}')
    Assert-DmError $nullEntry 400 'address.required' 'empty address entry (400, not a server error)'

    $shipping = @{ addressTypeCode = 'SHIPPING'; line1 = 'Warehouse 7'; region = 'Jebel Ali' }
    $changed = Update-DmUnit $unit @(@{ addressTypeCode = 'BILLING'; line1 = 'PO Box 999'; countryCode = 'AE' }, $shipping)
    Assert-Equal 200 $changed.Code "replace: billing changed, shipping added, registered removed ($($changed.Body))"
    Assert-Equal 'BILLING:PO Box 999|SHIPPING:Warehouse 7' ((@($changed.Json.data.addresses) | ForEach-Object { "$($_.addressTypeCode):$($_.line1)" }) -join '|') 'addresses after the replace'
    Assert-Equal '0' (Get-DmScalar "select count(*) from useradmin.addresses where id = '$registeredId';") 'the removed address row is deleted'
    Assert-True ($changed.Json.data.rowVersion -ne $unit.rowVersion) 'an address-only change bumps the unit row version'
    Wait-Until { (Get-SqlScalar "select count(*) from audit.audit_records where action = 'admin.organization.updated' and entity_id = '$($unit.id)' and new_values ? 'addresses';" 'nexora_audit') -eq '1' } 30 'address change audited with previous/new addresses'

    $moved = Update-DmUnit $changed.Json.data @(@{ addressTypeCode = 'BILLING'; line1 = 'PO Box 999'; line2 = 'Dubai' }, $shipping)
    Assert-Equal 200 $moved.Code "billing with line 2 ($($moved.Body))"
    $moved = Update-DmUnit $moved.Json.data @(@{ addressTypeCode = 'BILLING'; line1 = 'PO Box 999'; city = 'Dubai'; countryCode = ' ae ' }, $shipping)
    Assert-Equal 200 $moved.Code "value moved from line 2 to city, country with spaces ($($moved.Body))"
    $billing2 = @($moved.Json.data.addresses | Where-Object addressTypeCode -eq 'BILLING')[0]
    Assert-Equal '|Dubai|AE' "$($billing2.line2)|$($billing2.city)|$($billing2.countryCode)" 'a field move is saved (not lost as "no change"); country trimmed and upper-cased'
    $changed = $moved

    $kept = Update-DmUnit $changed.Json.data $null
    Assert-Equal 200 $kept.Code 'update without addresses'
    Assert-Equal 2 @($kept.Json.data.addresses).Count 'addresses left out = kept'
    Assert-DmError (Update-DmUnit $kept.Json.data @($shipping) $unit.rowVersion) 409 'concurrency_conflict' 'address change with a stale row version'
    Remove-DmUnit $unit.id
}
