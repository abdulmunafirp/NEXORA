<#
.SYNOPSIS
    Creates the NEXORA login roles and service databases of one environment (Dev, Qa, Staging or Prod) on an
    existing PostgreSQL 18 service.

.DESCRIPTION
    - Prompts for the PostgreSQL admin password (never stored, never logged).
    - -Environment Dev (the default) creates exactly what earlier versions created:
        role 'nexora' (LOGIN, no superuser/createdb/createrole), the databases nexora_identity, nexora_audit, ...
        (owner 'nexora'), the Audit runtime role 'nexora_audit_app' (CONNECT on 'nexora_audit') and the
        Accounting Engine runtime role 'nexora_engine_app' (CONNECT on 'nexora_acct_engine'), the Party
        runtime role 'nexora_party_app' (CONNECT on 'nexora_party', Phase 4 C1) and the Inventory runtime role
        'nexora_inventory_app' (CONNECT on 'nexora_inventory', Phase 4 C3) and the Purchasing runtime role
        'nexora_purchasing_app' (CONNECT on 'nexora_purchasing', Phase 4 C5) and the Sales runtime role
        'nexora_sales_app' (CONNECT on 'nexora_sales', Phase 4 C8a).
    - -Environment Qa | Staging | Prod creates a separate set with its own logins and passwords:
        databases nexora_identity_qa, nexora_audit_qa, ... owned by 'nexora_qa'; runtime logins
        'nexora_qa_audit_app', 'nexora_qa_engine_app', 'nexora_qa_party_app' and 'nexora_qa_inventory_app'. The migrations grant
        table rights to 'nexora_audit_app' / 'nexora_engine_app' / 'nexora_party_app' / 'nexora_inventory_app'; the environment's runtime logins join these as members
        (inherit their table rights, cannot switch to them) and may connect only to their own databases. On a
        server without Dev, the four are created as permission groups that cannot sign in.
    - Generated passwords are stored only in %LOCALAPPDATA%\Nexora\local-dev\credentials.json
      (Dev: PostgresPassword, ...; other environments: Qa.PostgresPassword, ...).
    - Production on the same server as another environment is allowed only after a warning and typing SHARE.
      So is Dev together with another environment: the audit and engine logins of Qa, Staging and Prod then
      inherit the Dev logins' rights and can also open the Dev audit and engine databases (Dev test data).
    - Safe to run again: existing NEXORA roles and databases are kept, only missing ones are created.
    - Only creates objects. It never alters or drops an existing role or database that NEXORA did not
      create: if a NEXORA role exists without a stored NEXORA credential, the script stops.

    Run it yourself in a terminal (it is interactive):
        powershell -ExecutionPolicy Bypass -File tools\local-dev\setup-postgres.ps1
        powershell -ExecutionPolicy Bypass -File tools\local-dev\setup-postgres.ps1 -Environment Qa

    Author: admin@nexroa.com
    Copyright: (c) 2026 NEXORA
#>
param(
    [ValidateSet('Dev', 'Qa', 'Staging', 'Prod')]
    [string] $Environment = 'Dev',
    [string] $AdminUser = 'postgres',
    [string] $PostgresBin = 'C:\Program Files\PostgreSQL\18\bin',
    [int] $Port = 0
)

. (Join-Path $PSScriptRoot 'common.ps1')

if ($Port -le 0) { $Port = $NexoraPostgresPort }
$envDb = Get-NexoraDbEnvironment $Environment
$permissionGroupMarker = 'NEXORA runtime permission group'

$psql = Join-Path $PostgresBin 'psql.exe'
if (-not (Test-Path $psql)) { throw "psql.exe not found at '$psql'. Pass -PostgresBin." }
if (-not (Test-NexoraPortInUse $Port)) { throw "PostgreSQL is not listening on port $Port." }

Write-NexoraStep "Environment: $($envDb.Name) (owner '$($envDb.OwnerRole)', databases $($envDb.Databases[0]) ...)"
Write-NexoraStep "Connecting to PostgreSQL on localhost:$Port as '$AdminUser'"
$secure = Read-Host -AsSecureString "Password for PostgreSQL user '$AdminUser' (not stored)"
$bstr = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($secure)
$env:PGPASSWORD = [Runtime.InteropServices.Marshal]::PtrToStringBSTR($bstr)
[Runtime.InteropServices.Marshal]::ZeroFreeBSTR($bstr)

function Invoke-AdminSql([string] $Sql, [string] $Database = 'postgres') {
    $output = $Sql | & $psql -h localhost -p $Port -U $AdminUser -d $Database -v ON_ERROR_STOP=1 -X -q -t -A 2>&1
    if ($LASTEXITCODE -ne 0) { throw "psql failed: $output" }
    return ($output | Out-String).Trim()
}

function Test-NexoraLogin([string] $Role, [string] $Password, [string] $Database) {
    $env:PGPASSWORD = $Password
    $check = 'SELECT current_user;' | & $psql -h localhost -p $Port -U $Role -d $Database -X -q -t -A 2>&1
    if ($LASTEXITCODE -ne 0) { throw "Login as '$Role' to '$Database' failed: $check" }
}

# Creates a NEXORA login role once; an existing role is accepted only when its NEXORA credential is stored.
function Initialize-LoginRole([string] $Role, [string] $CredentialName, [string] $Options) {
    $exists = (Invoke-AdminSql "SELECT 1 FROM pg_roles WHERE rolname = '$Role';") -eq '1'
    $password = Get-NexoraCredential $CredentialName
    $isOwnGroup = $exists -and ((Invoke-AdminSql "SELECT coalesce(shobj_description(oid, 'pg_authid'), '') FROM pg_roles WHERE rolname = '$Role' AND NOT rolcanlogin;") -eq $permissionGroupMarker)
    if ($isOwnGroup -and -not $password) {
        # Dev on a server where another environment came first: the permission group this script created
        # becomes the Dev login (it already holds the migrations' table rights; CONNECT stays per database).
        $password = Get-NexoraCredential $CredentialName -Create
        Write-NexoraStep "Enabling sign-in for permission group '$Role' (Dev login)"
        Invoke-AdminSql "ALTER ROLE $Role LOGIN PASSWORD '$password'; COMMENT ON ROLE $Role IS NULL;" | Out-Null
        Write-NexoraOk 'Role enabled'
        return $password
    }
    if ($exists -and -not $password) {
        throw "Role '$Role' already exists but no NEXORA credential '$CredentialName' is stored. It may belong to another application; the script will not modify it. Resolve manually."
    }
    if (-not $exists) {
        $password = Get-NexoraCredential $CredentialName -Create
        Write-NexoraStep "Creating role '$Role'"
        Invoke-AdminSql "CREATE ROLE $Role LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION $Options PASSWORD '$password';" | Out-Null
        Write-NexoraOk 'Role created'
    }
    else {
        Write-NexoraOk "Role '$Role' already exists (created by NEXORA setup)"
    }
    return $password
}

# The roles the migrations grant table rights to. Accepted when it is the Dev login (its credential is stored
# here) or a group this script created; created as a group that cannot sign in when missing.
function Initialize-PermissionGroup([string] $Group, [string] $DevCredentialName) {
    $row = Invoke-AdminSql "SELECT rolcanlogin::text || '|' || coalesce(shobj_description(oid, 'pg_authid'), '') FROM pg_roles WHERE rolname = '$Group';"
    if (-not $row) {
        Write-NexoraStep "Creating permission group '$Group' (cannot sign in)"
        Invoke-AdminSql "CREATE ROLE $Group NOLOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOINHERIT; COMMENT ON ROLE $Group IS '$permissionGroupMarker';" | Out-Null
        Write-NexoraOk 'Group created'
        return
    }
    $canLogin, $comment = $row.Split('|', 2)
    if ($canLogin -eq 'true' -and (Get-NexoraCredential $DevCredentialName)) {
        Write-NexoraOk "Permission group '$Group' is the Dev login on this server (created by NEXORA setup)"
    }
    elseif ($canLogin -eq 'false' -and $comment -eq $permissionGroupMarker) {
        Write-NexoraOk "Permission group '$Group' already exists (created by NEXORA setup)"
    }
    else {
        throw "Role '$Group' exists but was not created by NEXORA setup on this machine. The script will not modify it."
    }
}

try {
    $version = Invoke-AdminSql 'SHOW server_version;'
    Write-NexoraOk "Connected (server $version)"

    # ---- Other environments on this server (E4) --------------------------------------------
    $present = @(foreach ($name in $NexoraEnvironments) {
        $identityDb = (Get-NexoraDbEnvironment $name).IdentityDatabase
        if ((Invoke-AdminSql "SELECT 1 FROM pg_database WHERE datname = '$identityDb';") -eq '1') { $name }
    })
    $others = @($present | Where-Object { $_ -ne $envDb.Name })
    $isNew = $present -notcontains $envDb.Name
    $sharesWithProd = ($envDb.Name -eq 'Prod' -and $others.Count -gt 0) -or ($envDb.Name -ne 'Prod' -and $others -contains 'Prod')
    # Outside Dev the runtime logins join nexora_audit_app / nexora_engine_app; where those are the Dev logins,
    # the members inherit the Dev logins' rights, including CONNECT on the Dev audit and engine databases.
    $sharesWithDev = ($envDb.Name -eq 'Dev' -and $others.Count -gt 0) -or ($envDb.Name -ne 'Dev' -and $others -contains 'Dev')
    if ($isNew -and ($sharesWithProd -or $sharesWithDev)) {
        Write-NexoraWarn "WARNING: this server already holds the environment(s) $($others -join ', ')."
        if ($sharesWithProd) {
            Write-NexoraWarn 'Production should have its own PostgreSQL server: a heavy query, restore or upgrade for one'
            Write-NexoraWarn 'environment then affects Production too. The logins stay separate either way.'
        }
        if ($sharesWithDev) {
            Write-NexoraWarn "With Dev on the same server, the audit and engine logins of the other environments can also open the"
            Write-NexoraWarn "Dev databases '$NexoraAuditDatabase' and '$NexoraEngineDatabase' (Dev test data). No environment can reach the"
            Write-NexoraWarn 'databases of Qa, Staging or Prod except its own.'
        }
        $answer = Read-Host "Type SHARE to create $($envDb.Name) on this server anyway (anything else stops)"
        if ($answer -cne 'SHARE') { throw 'Stopped: nothing was created.' }
    }

    # ---- Owner role --------------------------------------------------------------------------
    $password = Initialize-LoginRole $envDb.OwnerRole "$($envDb.CredentialPrefix)PostgresPassword" ''

    # ---- Databases -------------------------------------------------------------------------
    foreach ($db in $envDb.Databases) {
        $owner = Invoke-AdminSql "SELECT pg_get_userbyid(datdba) FROM pg_database WHERE datname = '$db';"
        if (-not $owner) {
            Write-NexoraStep "Creating database '$db'"
            Invoke-AdminSql "CREATE DATABASE $db OWNER $($envDb.OwnerRole) ENCODING 'UTF8' TEMPLATE template0;" | Out-Null
            Write-NexoraOk 'Database created'
        }
        elseif ($owner -ne $envDb.OwnerRole) {
            throw "Database '$db' exists and is owned by '$owner', not '$($envDb.OwnerRole)'. The script will not modify it."
        }
        else {
            Write-NexoraOk "Database '$db' already exists"
        }
    }

    # ---- Runtime roles (AuditTrail.md §1.2, PostingEngine.md §1.3) ---------------------------
    # LOGIN only: no superuser, no CREATEDB/CREATEROLE/REPLICATION, does not inherit other roles' rights.
    # Each may only connect to its own database; table rights come with the Audit / Engine / Party / Inventory migrations.
    if ($envDb.Name -ne 'Dev') {
        Initialize-PermissionGroup $NexoraAuditAppRole 'AuditAppPostgresPassword'
        Initialize-PermissionGroup $NexoraEngineAppRole 'EngineAppPostgresPassword'
        Initialize-PermissionGroup $NexoraPartyAppRole 'PartyAppPostgresPassword'
        Initialize-PermissionGroup $NexoraInventoryAppRole 'InventoryAppPostgresPassword'
        Initialize-PermissionGroup $NexoraPurchasingAppRole 'PurchasingAppPostgresPassword'
        Initialize-PermissionGroup $NexoraSalesAppRole 'SalesAppPostgresPassword'
    }
    $auditPassword = Initialize-LoginRole $envDb.AuditAppRole "$($envDb.CredentialPrefix)AuditAppPostgresPassword" 'NOINHERIT'
    $enginePassword = Initialize-LoginRole $envDb.EngineAppRole "$($envDb.CredentialPrefix)EngineAppPostgresPassword" 'NOINHERIT'
    $partyPassword = Initialize-LoginRole $envDb.PartyAppRole "$($envDb.CredentialPrefix)PartyAppPostgresPassword" 'NOINHERIT'
    $inventoryPassword = Initialize-LoginRole $envDb.InventoryAppRole "$($envDb.CredentialPrefix)InventoryAppPostgresPassword" 'NOINHERIT'
    $purchasingPassword = Initialize-LoginRole $envDb.PurchasingAppRole "$($envDb.CredentialPrefix)PurchasingAppPostgresPassword" 'NOINHERIT'
    $salesPassword = Initialize-LoginRole $envDb.SalesAppRole "$($envDb.CredentialPrefix)SalesAppPostgresPassword" 'NOINHERIT'
    if ($envDb.Name -ne 'Dev') {
        # Inherit only the migrations' table rights of the group; SET FALSE: the login cannot switch to the group.
        foreach ($pair in @(@($NexoraAuditAppRole, $envDb.AuditAppRole), @($NexoraEngineAppRole, $envDb.EngineAppRole), @($NexoraPartyAppRole, $envDb.PartyAppRole), @($NexoraInventoryAppRole, $envDb.InventoryAppRole), @($NexoraPurchasingAppRole, $envDb.PurchasingAppRole), @($NexoraSalesAppRole, $envDb.SalesAppRole))) {
            $granted = Invoke-AdminSql "SELECT 1 FROM pg_auth_members WHERE roleid = '$($pair[0])'::regrole AND member = '$($pair[1])'::regrole;"
            if ($granted -ne '1') { Invoke-AdminSql "GRANT $($pair[0]) TO $($pair[1]) WITH INHERIT TRUE, SET FALSE;" | Out-Null }
        }
        Write-NexoraOk "'$($envDb.AuditAppRole)' / '$($envDb.EngineAppRole)' / '$($envDb.PartyAppRole)' / '$($envDb.InventoryAppRole)' use the table rights of '$NexoraAuditAppRole' / '$NexoraEngineAppRole' / '$NexoraPartyAppRole' / '$NexoraInventoryAppRole'"
    }

    # New databases grant CONNECT to PUBLIC by default; NEXORA databases are reachable only by NEXORA roles.
    foreach ($db in $envDb.Databases) {
        Invoke-AdminSql "REVOKE CONNECT ON DATABASE $db FROM PUBLIC;" | Out-Null
    }
    Write-NexoraOk "CONNECT revoked from PUBLIC on $($envDb.Databases -join ', ')"
    Invoke-AdminSql "GRANT CONNECT ON DATABASE $($envDb.AuditDatabase) TO $($envDb.AuditAppRole);" | Out-Null
    Write-NexoraOk "CONNECT on '$($envDb.AuditDatabase)' granted to '$($envDb.AuditAppRole)'"
    Invoke-AdminSql "GRANT CONNECT ON DATABASE $($envDb.EngineDatabase) TO $($envDb.EngineAppRole);" | Out-Null
    Write-NexoraOk "CONNECT on '$($envDb.EngineDatabase)' granted to '$($envDb.EngineAppRole)'"
    Invoke-AdminSql "GRANT CONNECT ON DATABASE $($envDb.PartyDatabase) TO $($envDb.PartyAppRole);" | Out-Null
    Write-NexoraOk "CONNECT on '$($envDb.PartyDatabase)' granted to '$($envDb.PartyAppRole)'"
    Invoke-AdminSql "GRANT CONNECT ON DATABASE $($envDb.InventoryDatabase) TO $($envDb.InventoryAppRole);" | Out-Null
    Write-NexoraOk "CONNECT on '$($envDb.InventoryDatabase)' granted to '$($envDb.InventoryAppRole)'"
    Invoke-AdminSql "GRANT CONNECT ON DATABASE $($envDb.PurchasingDatabase) TO $($envDb.PurchasingAppRole);" | Out-Null
    Write-NexoraOk "CONNECT on '$($envDb.PurchasingDatabase)' granted to '$($envDb.PurchasingAppRole)'"
    Invoke-AdminSql "GRANT CONNECT ON DATABASE $($envDb.SalesDatabase) TO $($envDb.SalesAppRole);" | Out-Null
    Write-NexoraOk "CONNECT on '$($envDb.SalesDatabase)' granted to '$($envDb.SalesAppRole)'"

    # ---- Connection limit (several environments on one server) -----------------------------
    $count = @($present + $envDb.Name | Select-Object -Unique).Count
    $maxConnections = [int](Invoke-AdminSql 'SHOW max_connections;')
    if ($count -gt 1 -and $maxConnections -lt 100 * $count) {
        Write-NexoraWarn "NOTE: $count NEXORA environments on this server, max_connections is $maxConnections."
        Write-NexoraWarn "If they run at the same time, raise max_connections to at least $(100 * $count) (postgresql.conf, then restart PostgreSQL)."
    }

    # ---- Verify the NEXORA logins ----------------------------------------------------------
    foreach ($db in $envDb.Databases) { Test-NexoraLogin $envDb.OwnerRole $password $db }
    Write-NexoraOk "Login as '$($envDb.OwnerRole)' verified on $($envDb.Databases -join ', ')"
    Test-NexoraLogin $envDb.AuditAppRole $auditPassword $envDb.AuditDatabase
    Write-NexoraOk "Login as '$($envDb.AuditAppRole)' verified on '$($envDb.AuditDatabase)'"
    Test-NexoraLogin $envDb.EngineAppRole $enginePassword $envDb.EngineDatabase
    Write-NexoraOk "Login as '$($envDb.EngineAppRole)' verified on '$($envDb.EngineDatabase)'"
    Test-NexoraLogin $envDb.PartyAppRole $partyPassword $envDb.PartyDatabase
    Write-NexoraOk "Login as '$($envDb.PartyAppRole)' verified on '$($envDb.PartyDatabase)'"
    Test-NexoraLogin $envDb.InventoryAppRole $inventoryPassword $envDb.InventoryDatabase
    Write-NexoraOk "Login as '$($envDb.InventoryAppRole)' verified on '$($envDb.InventoryDatabase)'"
    Test-NexoraLogin $envDb.PurchasingAppRole $purchasingPassword $envDb.PurchasingDatabase
    Write-NexoraOk "Login as '$($envDb.PurchasingAppRole)' verified on '$($envDb.PurchasingDatabase)'"
    Test-NexoraLogin $envDb.SalesAppRole $salesPassword $envDb.SalesDatabase
    Write-NexoraOk "Login as '$($envDb.SalesAppRole)' verified on '$($envDb.SalesDatabase)'"
    Write-Host ''
    if ($envDb.Name -eq 'Dev') {
        Write-Host "Next: run tools\local-dev\configure-secrets.ps1 to write the connection strings to user secrets."
    }
    else {
        Write-Host "Done. The passwords are in $NexoraCredentialsFile as $($envDb.CredentialPrefix)PostgresPassword,"
        Write-Host "$($envDb.CredentialPrefix)AuditAppPostgresPassword, $($envDb.CredentialPrefix)EngineAppPostgresPassword, $($envDb.CredentialPrefix)PartyAppPostgresPassword, $($envDb.CredentialPrefix)InventoryAppPostgresPassword, $($envDb.CredentialPrefix)PurchasingAppPostgresPassword and $($envDb.CredentialPrefix)SalesAppPostgresPassword."
        Write-Host "IIS: use `$environment = '$($envDb.Name)' in Script 6 of docs\deployment\IIS_Hosting_Guide.md."
    }
}
finally {
    Remove-Item Env:\PGPASSWORD -ErrorAction SilentlyContinue
}
