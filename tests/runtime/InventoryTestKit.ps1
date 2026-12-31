<#
.SYNOPSIS
    Helpers shared by InventoryMasters.Tests.ps1 and BoardRates.Tests.ps1 (Phase 4 C3). Dot-sourced by each suite, so either
    suite also runs alone.

.DESCRIPTION
    Companies with branches, users with one role each, calls with a user's token, error assertions, organisation settings,
    the GrpcProbe commands of the Inventory service and the Inventory service token. Passwords and secrets stay in
    variables and are never printed.

    Author: admin@nexroa.com
    Copyright: (c) 2026 NEXORA
#>

$InvDb = 'nexora_inventory'
$InvApi = "$GatewayUrl/api/v1/inventory"

function Get-InvScalar([string] $Sql) { Get-SqlScalar $Sql $InvDb }

# A company (base currency INR) under the enterprise with the named branches; returns @{ Company; <branch> = id }.
function New-InvCompany([string] $Code, [string] $Name, [string[]] $Branches = @()) {
    $types = @{}
    foreach ($t in (Invoke-Api GET "$UserAdminUrl/api/v1/organization-unit-types").Json.data) { $types[$t.code] = $t.id }
    $enterprise = Get-SqlScalar "select id from useradmin.organization_units where parent_id is null;" 'nexora_useradmin'
    $created = Invoke-Api POST "$UserAdminUrl/api/v1/organizations" (@{ typeId = $types['COMPANY']; parentId = $enterprise; code = $Code; name = $Name; baseCurrencyCode = 'INR' } | ConvertTo-Json -Compress)
    Assert-Equal 201 $created.Code "company $Code ($($created.Body))"
    $result = @{ Company = $created.Json.data.id; Enterprise = $enterprise }
    foreach ($b in $Branches) {
        $r = Invoke-Api POST "$UserAdminUrl/api/v1/organizations" (@{ typeId = $types['BRANCH']; parentId = $result.Company; code = "$Code-$b"; name = "$Name branch $b" } | ConvertTo-Json -Compress)
        Assert-Equal 201 $r.Code "branch $b ($($r.Body))"
        $result[$b] = $r.Json.data.id
    }
    $result
}

# A user of the company with one role holding the permissions; returns Id, Username, Token, RoleId.
function New-InvUser([string] $Tag, [string] $Company, [string] $Name, [string[]] $Permissions) {
    $username = "rt.$Tag.$Name"
    $r = Invoke-Api POST "$UserAdminUrl/api/v1/users" (@{ username = $username; email = "$username@rt.nexora.local"; firstName = 'RT'; lastName = $Name; organizationIds = @($Company); defaultOrganizationId = $Company } | ConvertTo-Json -Compress)
    Assert-Equal 201 $r.Code "create $username ($($r.Body))"
    $id = $r.Json.data.id
    Wait-Until { (Get-SqlScalar "select identity_status from useradmin.users where id = '$id';" 'nexora_useradmin') -eq 'Provisioned' } 60 "provisioning of $username"
    $role = (Invoke-Api POST "$UserAdminUrl/api/v1/roles" (@{ code = "RT_$($Tag)_$Name".ToUpper(); name = "RT $Tag $Name" } | ConvertTo-Json -Compress)).Json.data
    Assert-Equal 200 (Invoke-Api PUT "$UserAdminUrl/api/v1/roles/$($role.id)/permissions" (@{ permissionKeys = @($Permissions); rowVersion = $role.rowVersion } | ConvertTo-Json -Compress)).Code "permissions of $Name"
    Assert-Equal 200 (Invoke-Api PUT "$UserAdminUrl/api/v1/users/$id/roles" (@{ organizationId = $Company; roleIds = @($role.id) } | ConvertTo-Json -Compress)).Code "role of $Name"
    $password = New-PolicyPassword
    Invoke-Sql "update identity.user_credentials set password_hash = '$(New-PasswordHashV3 $password)', must_change_password = false where user_id = '$id';" -Database 'nexora_identity' | Out-Null
    $login = Invoke-Login $username $password
    Assert-Equal 200 $login.Code "login of $username"
    [pscustomobject]@{ Id = $id; Username = $username; Token = $login.Json.data.accessToken; RoleId = $role.id }
}

function Invoke-InvAs($User, [string] $Method, [string] $Url, $Body = $null) {
    $json = if ($null -eq $Body) { $null } else { $Body | ConvertTo-Json -Compress -Depth 8 }
    Invoke-Api $Method $Url $json @{ Authorization = "Bearer $($User.Token)" } -NoAuth
}

function Assert-InvError($Response, [int] $Status, [string] $Code, [string] $What) {
    Assert-Equal $Status $Response.Code "$What status ($($Response.Body))"
    Assert-True (@($Response.Json.errors | ForEach-Object { $_.code }) -contains $Code) "$What error code $Code ($($Response.Body))"
}

# Sets (or, with $null, removes) an organisation-level setting of the user's company. Replacing an existing value needs its
# row version (optimistic concurrency, CF-06), read from the effective settings.
function Set-InvSetting($User, [string] $Key, $Value) {
    $api = "$ConfigUrl/api/v1/settings/$Key"
    if ($null -eq $Value) { return Invoke-InvAs $User DELETE "$($api)?scope=Organization" }
    $body = @{ scope = 'Organization'; value = $Value }
    $current = @((Invoke-InvAs $User GET "$ConfigUrl/api/v1/settings/effective").Json.data.settings | Where-Object key -eq $Key)[0]
    if ($current -and $current.organization) { $body.rowVersion = $current.organization.rowVersion }
    Invoke-InvAs $User PUT $api $body
}

# Runs a GrpcProbe command of the Inventory service with the token and returns the result lines as a hashtable.
function Invoke-InvProbe([string] $Command, [string] $Token, [string[]] $ProbeArgs) {
    $tokenFile = Join-Path $env:TEMP "nexora-rt-inv-$([guid]::NewGuid().ToString('N')).txt"
    Set-Content -Path $tokenFile -Value $Token -NoNewline
    try {
        $out = dotnet run --no-build --project (Join-Path $PSScriptRoot 'GrpcProbe') -- $Command $tokenFile @ProbeArgs 2>&1 | Out-String
    } finally { Remove-Item $tokenFile -ErrorAction SilentlyContinue }
    $map = @{}
    foreach ($line in ($out -split "`r?`n")) { if ($line -match '^([a-z-]+)=(.*)$') { $map[$Matches[1]] = $Matches[2] } }
    $map
}

# The service token of the Inventory client itself (it holds no inventory.* permission).
function Get-InvServiceToken {
    $secret = Get-NexoraCredential 'InventoryServiceClientSecret'
    Assert-True ([bool]$secret) 'InventoryServiceClientSecret provisioned by configure-secrets.ps1'
    $t = Invoke-Api POST "$IdentityUrl/api/auth/service-token" (@{ clientId = 'nexora-inventory'; clientSecret = $secret } | ConvertTo-Json -Compress) -NoAuth
    Assert-Equal 200 $t.Code "service token of nexora-inventory ($($t.Json.message))"
    $t.Json.data.accessToken
}

# Waits until User Administration knows the Inventory permission keys (catalogue registration at start-up).
# The inventory.* keys of C3 (masters, rates) and C4 (stock), in key order; Phase 4 C11b (E-C11-11): + the service-only inventory.accounting.reconcile.
$InvPermissionKeys = 'inventory.accounting.reconcile,inventory.adjustment.approve,inventory.adjustment.create,inventory.adjustment.post,inventory.cost.view,inventory.count.manage,inventory.master.configure,inventory.master.view,inventory.melt.approve,inventory.melt.create,inventory.melt.post,inventory.rate.approve,inventory.rate.configure,inventory.rate.lock,inventory.rate.view,inventory.receipt.create,inventory.reporting.feed,inventory.stock.export,inventory.stock.reserve,inventory.stock.view,inventory.tag.create,inventory.tag.print,inventory.transfer.create,inventory.transfer.receive'

function Wait-InvCatalogue {
    Wait-Until { (Get-SqlScalar "select string_agg(key, ',' order by key collate `"C`") from useradmin.permissions where key like 'inventory.%' and owner_service = 'nexora-inventory' and active;" 'nexora_useradmin') -eq $InvPermissionKeys } 60 'the 24 inventory.* permissions (Phase 4 C12b: + inventory.reporting.feed)'
}

# A number as invariant text without trailing zeros (13260.00 -> 13260, 13260.45 -> 13260.45).
function Format-InvNumber($Value) { ([decimal]$Value).ToString('0.####', [Globalization.CultureInfo]::InvariantCulture) }

# Time as ISO 8601 UTC with milliseconds.
function Format-InvTime([DateTime] $Utc) { $Utc.ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ss.fffZ', [Globalization.CultureInfo]::InvariantCulture) }
