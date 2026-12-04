<#
.SYNOPSIS
    Creates the NEXORA login role and service databases on the existing local PostgreSQL 18 service.

.DESCRIPTION
    - Prompts for the PostgreSQL admin password (never stored, never logged).
    - Creates the role 'nexora' (LOGIN, no superuser/createdb/createrole) with a generated password,
      stored only in %LOCALAPPDATA%\Nexora\local-dev\credentials.json.
    - Creates each NEXORA database (owner 'nexora') if it does not exist.
    - Creates the Audit runtime role 'nexora_audit_app' (LOGIN only, generated password stored only in
      credentials.json) with CONNECT on 'nexora_audit'. Table rights are granted by the Audit migration.
    - Creates the Accounting Engine runtime role 'nexora_engine_app' the same way (CONNECT on 'nexora_acct_engine';
      table rights come with the Engine migrations, Phase 2A).
    - Safe to run again: existing NEXORA roles and databases are kept, only missing ones are created.
    - Only creates objects. It never alters or drops an existing role or database that NEXORA did not
      create: if 'nexora' exists without a stored NEXORA credential, the script stops.

    Run it yourself in a terminal (it is interactive):
        powershell -ExecutionPolicy Bypass -File tools\local-dev\setup-postgres.ps1

    Author: admin@nexroa.com
    Copyright: (c) 2026 NEXORA
#>
param(
    [string] $AdminUser = 'postgres',
    [string] $PostgresBin = 'C:\Program Files\PostgreSQL\18\bin'
)

. (Join-Path $PSScriptRoot 'common.ps1')

$psql = Join-Path $PostgresBin 'psql.exe'
if (-not (Test-Path $psql)) { throw "psql.exe not found at '$psql'. Pass -PostgresBin." }
if (-not (Test-NexoraPortInUse $NexoraPostgresPort)) { throw "PostgreSQL is not listening on port $NexoraPostgresPort." }

Write-NexoraStep "Connecting to PostgreSQL on localhost:$NexoraPostgresPort as '$AdminUser'"
$secure = Read-Host -AsSecureString "Password for PostgreSQL user '$AdminUser' (not stored)"
$bstr = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($secure)
$env:PGPASSWORD = [Runtime.InteropServices.Marshal]::PtrToStringBSTR($bstr)
[Runtime.InteropServices.Marshal]::ZeroFreeBSTR($bstr)

function Invoke-AdminSql([string] $Sql, [string] $Database = 'postgres') {
    $output = $Sql | & $psql -h localhost -p $NexoraPostgresPort -U $AdminUser -d $Database -v ON_ERROR_STOP=1 -X -q -t -A 2>&1
    if ($LASTEXITCODE -ne 0) { throw "psql failed: $output" }
    return ($output | Out-String).Trim()
}

try {
    $version = Invoke-AdminSql 'SHOW server_version;'
    Write-NexoraOk "Connected (server $version)"

    # ---- Role ------------------------------------------------------------------------------
    $roleExists = (Invoke-AdminSql "SELECT 1 FROM pg_roles WHERE rolname = '$NexoraDbRole';") -eq '1'
    $password = Get-NexoraCredential 'PostgresPassword'

    if ($roleExists -and -not $password) {
        throw "Role '$NexoraDbRole' already exists but no NEXORA credential is stored. It may belong to another application; the script will not modify it. Resolve manually or pick a different role name."
    }
    if (-not $roleExists) {
        $password = Get-NexoraCredential 'PostgresPassword' -Create
        Write-NexoraStep "Creating role '$NexoraDbRole'"
        Invoke-AdminSql "CREATE ROLE $NexoraDbRole LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION PASSWORD '$password';" | Out-Null
        Write-NexoraOk 'Role created'
    }
    else {
        Write-NexoraOk "Role '$NexoraDbRole' already exists (created by NEXORA setup)"
    }

    # ---- Databases -------------------------------------------------------------------------
    foreach ($db in $NexoraDatabases) {
        $owner = Invoke-AdminSql "SELECT pg_get_userbyid(datdba) FROM pg_database WHERE datname = '$db';"
        if (-not $owner) {
            Write-NexoraStep "Creating database '$db'"
            Invoke-AdminSql "CREATE DATABASE $db OWNER $NexoraDbRole ENCODING 'UTF8' TEMPLATE template0;" | Out-Null
            Write-NexoraOk 'Database created'
        }
        elseif ($owner -ne $NexoraDbRole) {
            throw "Database '$db' exists and is owned by '$owner', not '$NexoraDbRole'. The script will not modify it."
        }
        else {
            Write-NexoraOk "Database '$db' already exists"
        }
    }

    # ---- Audit runtime role (AuditTrail.md §1.2) --------------------------------------------
    # LOGIN only: no superuser, no CREATEDB/CREATEROLE/REPLICATION, does not inherit other roles' rights.
    # It may only connect to the audit database; table rights (INSERT/SELECT) are granted by the Audit migration.
    $auditRoleExists = (Invoke-AdminSql "SELECT 1 FROM pg_roles WHERE rolname = '$NexoraAuditAppRole';") -eq '1'
    $auditPassword = Get-NexoraCredential 'AuditAppPostgresPassword'
    if ($auditRoleExists -and -not $auditPassword) {
        throw "Role '$NexoraAuditAppRole' already exists but no NEXORA credential is stored. The script will not modify it."
    }
    if (-not $auditRoleExists) {
        $auditPassword = Get-NexoraCredential 'AuditAppPostgresPassword' -Create
        Write-NexoraStep "Creating role '$NexoraAuditAppRole'"
        Invoke-AdminSql "CREATE ROLE $NexoraAuditAppRole LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOINHERIT PASSWORD '$auditPassword';" | Out-Null
        Write-NexoraOk 'Role created'
    }
    else {
        Write-NexoraOk "Role '$NexoraAuditAppRole' already exists (created by NEXORA setup)"
    }
    # ---- Accounting Engine runtime role (PostingEngine.md §1.3) -------------------------------
    # Same rules as the Audit role; table rights (no UPDATE/DELETE on GL rows) come with the Engine migrations.
    $engineRoleExists = (Invoke-AdminSql "SELECT 1 FROM pg_roles WHERE rolname = '$NexoraEngineAppRole';") -eq '1'
    $enginePassword = Get-NexoraCredential 'EngineAppPostgresPassword'
    if ($engineRoleExists -and -not $enginePassword) {
        throw "Role '$NexoraEngineAppRole' already exists but no NEXORA credential is stored. The script will not modify it."
    }
    if (-not $engineRoleExists) {
        $enginePassword = Get-NexoraCredential 'EngineAppPostgresPassword' -Create
        Write-NexoraStep "Creating role '$NexoraEngineAppRole'"
        Invoke-AdminSql "CREATE ROLE $NexoraEngineAppRole LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOINHERIT PASSWORD '$enginePassword';" | Out-Null
        Write-NexoraOk 'Role created'
    }
    else {
        Write-NexoraOk "Role '$NexoraEngineAppRole' already exists (created by NEXORA setup)"
    }

    # New databases grant CONNECT to PUBLIC by default; NEXORA databases are reachable only by NEXORA roles.
    foreach ($db in $NexoraDatabases) {
        Invoke-AdminSql "REVOKE CONNECT ON DATABASE $db FROM PUBLIC;" | Out-Null
    }
    Write-NexoraOk "CONNECT revoked from PUBLIC on $($NexoraDatabases -join ', ')"
    Invoke-AdminSql "GRANT CONNECT ON DATABASE $NexoraAuditDatabase TO $NexoraAuditAppRole;" | Out-Null
    Write-NexoraOk "CONNECT on '$NexoraAuditDatabase' granted to '$NexoraAuditAppRole'"
    Invoke-AdminSql "GRANT CONNECT ON DATABASE $NexoraEngineDatabase TO $NexoraEngineAppRole;" | Out-Null
    Write-NexoraOk "CONNECT on '$NexoraEngineDatabase' granted to '$NexoraEngineAppRole'"

    # ---- Verify the NEXORA logins ----------------------------------------------------------
    $env:PGPASSWORD = $password
    foreach ($db in $NexoraDatabases) {
        $check = 'SELECT current_user;' | & $psql -h localhost -p $NexoraPostgresPort -U $NexoraDbRole -d $db -X -q -t -A 2>&1
        if ($LASTEXITCODE -ne 0) { throw "Login as '$NexoraDbRole' to '$db' failed: $check" }
    }
    Write-NexoraOk "Login as '$NexoraDbRole' verified on $($NexoraDatabases -join ', ')"
    $env:PGPASSWORD = $auditPassword
    $check = 'SELECT current_user;' | & $psql -h localhost -p $NexoraPostgresPort -U $NexoraAuditAppRole -d $NexoraAuditDatabase -X -q -t -A 2>&1
    if ($LASTEXITCODE -ne 0) { throw "Login as '$NexoraAuditAppRole' failed: $check" }
    Write-NexoraOk "Login as '$NexoraAuditAppRole' verified on '$NexoraAuditDatabase'"
    Write-Host ''
    Write-Host "Next: run tools\local-dev\configure-secrets.ps1 to write the connection strings to user secrets."
}
finally {
    Remove-Item Env:\PGPASSWORD -ErrorAction SilentlyContinue
}
