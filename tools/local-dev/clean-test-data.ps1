<#
.SYNOPSIS
    Resets the NEXORA local databases to their seeded state by removing test and hand-entered data.

.DESCRIPTION
    Runtime tests and manual checks leave users, roles, organisation units, settings, sample items and audit
    records behind. This script keeps only what migrations and service start-up seed, and removes the rest:

      User Administration  users (except the bootstrap administrator), non-system roles, organisation units,
                           unit types and menu items created through the application (created_by set), and the
                           permissions / catalog registrations of runtime-test services (rt-svc-*)
      Identity             accounts, sessions, tokens and login history of the removed users, failed logins for
                           unknown user names, and sessions whose active organisation was removed
      Configuration        setting values entered through the application, rt-svc-* setting definitions and
                           catalog registrations, and the state of removed organisations
      Accounting Config    the organisation projection rows of removed organisations
      Accounting Engine    all journals with lines, history, GL entries, balances, numbering and posting results (triggers off only inside the cleanup transaction)
                           and the projection rows of removed organisations
      Workflow             all approval rules, instances and decisions, and the projection rows of removed organisations
      Sample               all sample items and the Sample service's dead letters (Sample is a platform demo)
      Audit                the whole audit trail and its chain checkpoints. The append-only triggers are switched
                           off only inside the cleanup transaction and are on again when it commits, so the hash
                           chain restarts cleanly. Removing only some records would break chain verification.

    Kept: the 'admin' bootstrap user, SYSTEM_ADMINISTRATOR, the seeded organisation tree and unit types, the
    standard menu, the real service permission catalogues, currencies and message-inbox bookkeeping.

    Default is a dry run that only prints counts. -Apply backs up each database with pg_dump (schema 'wolverine'
    excluded) to %LOCALAPPDATA%\Nexora\local-dev\backups\<timestamp>, then cleans each database in one
    transaction. Stop the services first (tools\local-dev\stop-all.bat); -Force skips that check.

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File tools\local-dev\clean-test-data.ps1
    powershell -ExecutionPolicy Bypass -File tools\local-dev\clean-test-data.ps1 -Apply

    Author: admin@nexroa.com
    Copyright: (c) 2026 NEXORA
#>
param(
    [switch] $Apply,
    [switch] $Force,
    [string] $PostgresBin = 'C:\Program Files\PostgreSQL\18\bin'
)

. (Join-Path $PSScriptRoot 'common.ps1')
$ErrorActionPreference = 'Stop'

$psql = Join-Path $PostgresBin 'psql.exe'
$pgDump = Join-Path $PostgresBin 'pg_dump.exe'
if (-not (Test-Path $psql)) { throw "psql.exe not found at '$psql'. Pass -PostgresBin." }
if (-not (Test-NexoraPortInUse $NexoraPostgresPort)) { throw "PostgreSQL is not listening on port $NexoraPostgresPort." }
$env:PGPASSWORD = Get-NexoraCredential 'PostgresPassword'

function Invoke-Sql([string] $Database, [string] $Sql, [switch] $Transaction) {
    $arguments = @('-h', 'localhost', '-p', $NexoraPostgresPort, '-U', $NexoraDbRole, '-d', $Database,
        '-v', 'ON_ERROR_STOP=1', '-X', '-q', '-t', '-A', '-F', '|')
    if ($Transaction) { $arguments += '-1' }
    $output = $Sql | & $psql @arguments 2>&1
    if ($LASTEXITCODE -ne 0) { throw "psql failed on ${Database}: $output" }
    return $output
}

function Write-Counts([string] $Database, [string] $Sql) {
    foreach ($line in @(Invoke-Sql $Database $Sql)) {
        if (-not $line) { continue }
        $name, $count = $line -split '\|', 2
        Write-Host ("    {0,-48} {1,7}" -f $name, $count)
    }
}

# ---- Safety: services must be stopped ----------------------------------------------------------------------------
$servicePorts = @(7101, 7111, 7121, 7131, 7141, 7151, 7161, 7171, $NexoraGatewayPort)
$running = @($servicePorts | Where-Object { Test-NexoraPortInUse $_ })
if ($Apply -and $running -and -not $Force) {
    throw "Services are still listening on port(s) $($running -join ', '). Run tools\local-dev\stop-all.bat first (or pass -Force)."
}

# ---- What to keep (read from User Administration, used by the other databases) ---------------------------------
$ua = 'nexora_useradmin'
$keptUsers = (Invoke-Sql $ua "select coalesce(string_agg(quote_literal(id::text), ','), '') from useradmin.users where system_defined") -join ''
$keptOrgs = (Invoke-Sql $ua "select coalesce(string_agg(quote_literal(id::text), ','), '') from useradmin.organization_units where created_by is null") -join ''
if (-not $keptUsers) { throw 'No bootstrap administrator found in useradmin.users. Nothing was changed.' }
if (-not $keptOrgs) { throw 'No seeded organisation units found in useradmin.organization_units. Nothing was changed.' }

$createdOrgs = "select id from useradmin.organization_units where created_by is not null"
$createdTypes = "select id from useradmin.organization_unit_types where created_by is not null"
$testPermissions = "select id from useradmin.permissions where owner_service like 'rt-svc-%'"

# ---- Per-database cleanup: counts for the dry run, statements for -Apply ----------------------------------------
$steps = @(
    @{
        Database = 'nexora_useradmin'
        Count    = @"
select 'users (non-bootstrap)', count(*) from useradmin.users where not system_defined
union all select 'roles (non-system)', count(*) from useradmin.roles where not is_system
union all select 'organisation units (created)', count(*) from useradmin.organization_units where created_by is not null
union all select 'organisation unit types (created)', count(*) from useradmin.organization_unit_types where created_by is not null
union all select 'menu items (created)', count(*) from useradmin.menu_items where created_by is not null
union all select 'permissions (rt-svc-*)', count(*) from useradmin.permissions where owner_service like 'rt-svc-%'
union all select 'permission catalog registrations (rt-svc-*)', count(*) from useradmin.permission_catalog_registrations where service_name like 'rt-svc-%'
union all select 'addresses of created units', count(*) from useradmin.organization_unit_addresses where organization_unit_id in ($createdOrgs);
"@
        Clean    = @"
delete from useradmin.users where not system_defined;
delete from useradmin.user_roles where role_id in (select id from useradmin.roles where not is_system)
    or organization_id in ($createdOrgs);
delete from useradmin.user_organizations where organization_id in ($createdOrgs);
delete from useradmin.user_data_scopes where organization_id in ($createdOrgs) or unit_id in ($createdOrgs);
delete from useradmin.roles where not is_system;
do `$`$ begin
    loop
        delete from useradmin.menu_items m where m.created_by is not null
            and not exists (select 1 from useradmin.menu_items c where c.parent_id = m.id);
        exit when not found;
    end loop;
    loop
        delete from useradmin.organization_units u where u.created_by is not null
            and not exists (select 1 from useradmin.organization_units c where c.parent_id = u.id);
        exit when not found;
    end loop;
end `$`$;
-- Address links went with their units (cascade); remove the address rows no owner links to any more.
delete from useradmin.addresses a where not exists (select 1 from useradmin.organization_unit_addresses l where l.address_id = a.id);
delete from useradmin.organization_unit_type_parents where type_id in ($createdTypes) or parent_type_id in ($createdTypes);
delete from useradmin.organization_unit_types where created_by is not null;
delete from useradmin.role_permissions where permission_id in ($testPermissions);
delete from useradmin.permissions where owner_service like 'rt-svc-%';
delete from useradmin.permission_catalog_registrations where service_name like 'rt-svc-%';
"@
    },
    @{
        Database = 'nexora_identity'
        Count    = @"
select 'accounts of removed users', count(*) from identity.identity_users where user_id::text not in ($keptUsers)
union all select 'failed logins for unknown user names', count(*) from identity.login_attempts where user_id is null
union all select 'sessions in removed organisations', count(*) from identity.user_sessions
    where user_id::text in ($keptUsers) and active_organization_id is not null and active_organization_id::text not in ($keptOrgs);
"@
        Clean    = @"
delete from identity.identity_users where user_id::text not in ($keptUsers);
delete from identity.login_attempts where user_id is null;
delete from identity.user_sessions where active_organization_id is not null and active_organization_id::text not in ($keptOrgs);
"@
    },
    @{
        Database = 'nexora_config'
        Count    = @"
select 'setting values (entered or rt-svc-*)', count(*) from config.setting_values
    where created_by is not null or definition_id in (select id from config.setting_definitions where owner_service like 'rt-svc-%')
union all select 'setting definitions (rt-svc-*)', count(*) from config.setting_definitions where owner_service like 'rt-svc-%'
union all select 'setting catalog registrations (rt-svc-*)', count(*) from config.setting_catalog_registrations where service_name like 'rt-svc-%'
union all select 'organisation states (removed organisations)', count(*) from config.organization_states where organization_id::text not in ($keptOrgs);
"@
        Clean    = @"
delete from config.setting_values
    where created_by is not null or definition_id in (select id from config.setting_definitions where owner_service like 'rt-svc-%');
delete from config.setting_definitions where owner_service like 'rt-svc-%';
delete from config.setting_catalog_registrations where service_name like 'rt-svc-%';
delete from config.organization_states where organization_id::text not in ($keptOrgs);
"@
    },
    @{
        # Phase 2A (C1): the organisation projection is rebuilt from events and on-demand reads.
        Database = 'nexora_acct_config'
        Count    = @"
select 'organisation projection (removed organisations)', count(*) from acctcfg.organizations where id::text not in ($keptOrgs);
"@
        Clean    = @"
delete from acctcfg.organizations where id::text not in ($keptOrgs);
"@
    },
    @{
        # Phase 2A (C5): journals are protected by triggers (no delete); like the audit trail they are switched off only
        # inside the cleanup transaction and are on again when it commits.
        Database = $NexoraEngineDatabase
        Count    = @"
select 'journals (all)', count(*) from engine.journals
union all select 'gl entries (all)', count(*) from engine.gl_entries
union all select 'number sequences (all)', count(*) from engine.number_sequences
union all select 'journal status history (all)', count(*) from engine.journal_status_history
union all select 'organisation projection (removed organisations)', count(*) from engine.organizations where id::text not in ($keptOrgs);
"@
        Clean    = @"
alter table engine.gl_entries disable trigger user;
alter table engine.posting_requests disable trigger user;
delete from engine.gl_entries;
delete from engine.posting_requests;
delete from engine.account_balances;
delete from engine.number_sequences;
alter table engine.gl_entries enable trigger user;
alter table engine.posting_requests enable trigger user;
alter table engine.journals disable trigger user;
alter table engine.journal_lines disable trigger user;
alter table engine.journal_status_history disable trigger user;
delete from engine.journal_status_history;
delete from engine.journal_lines;
delete from engine.journals;
alter table engine.journals enable trigger user;
alter table engine.journal_lines enable trigger user;
alter table engine.journal_status_history enable trigger user;
delete from engine.organizations where id::text not in ($keptOrgs);
"@
    },
    @{
        # Phase 2A (C7): approval rules, instances and decisions (no triggers; decisions are append-only by code).
        Database = 'nexora_workflow'
        Count    = @"
select 'approval rules (all)', count(*) from workflow.approval_rules
union all select 'approval instances (all)', count(*) from workflow.approval_instances
union all select 'organisation projection (removed organisations)', count(*) from workflow.organizations where id::text not in ($keptOrgs);
"@
        Clean    = @"
delete from workflow.approval_steps;
delete from workflow.approval_instances;
delete from workflow.approval_rule_levels;
delete from workflow.approval_rules;
delete from workflow.organizations where id::text not in ($keptOrgs);
"@
    },
    @{
        Database = 'nexora_sample'
        Count    = @"
select 'sample items', count(*) from sample.sample_items
union all select 'dead letters', count(*) from wolverine.wolverine_dead_letters
union all select 'dead letter history', count(*) from wolverine.wolverine_dead_letter_history;
"@
        Clean    = @"
delete from sample.sample_items;
delete from wolverine.wolverine_dead_letters;
delete from wolverine.wolverine_dead_letter_history;
"@
    },
    @{
        Database = $NexoraAuditDatabase
        Count    = @"
select 'audit records (all)', count(*) from audit.audit_records
union all select 'audit chain checkpoints (all)', count(*) from audit.audit_chain_checkpoints;
"@
        # Triggers are disabled and re-enabled inside the same transaction (-1): on any error everything rolls back.
        Clean    = @"
do `$`$
declare t regclass;
begin
    for t in select 'audit.audit_records'::regclass union all select 'audit.audit_chain_checkpoints'::regclass
             union all select inhrelid::regclass from pg_inherits where inhparent = 'audit.audit_records'::regclass
    loop
        execute format('alter table %s disable trigger user', t);
    end loop;
    truncate audit.audit_records, audit.audit_chain_checkpoints;
    for t in select 'audit.audit_records'::regclass union all select 'audit.audit_chain_checkpoints'::regclass
             union all select inhrelid::regclass from pg_inherits where inhparent = 'audit.audit_records'::regclass
    loop
        execute format('alter table %s enable trigger user', t);
    end loop;
end `$`$;
"@
    }
)

# ---- Dry run ----------------------------------------------------------------------------------------------------
Write-NexoraStep $(if ($Apply) { 'Rows to remove' } else { 'Dry run: rows that -Apply would remove' })
foreach ($step in $steps) {
    Write-Host "  $($step.Database)"
    Write-Counts $step.Database $step.Count
}
if (-not $Apply) {
    if ($running) { Write-NexoraWarn "Services are running on port(s) $($running -join ', '); stop them before -Apply." }
    Write-Host ''
    Write-Host 'Nothing was changed. Run again with -Apply to remove these rows.'
    return
}

# ---- Backup -----------------------------------------------------------------------------------------------------
Initialize-NexoraStateDir
$backupDir = Join-Path $env:LOCALAPPDATA ("Nexora\local-dev\backups\{0:yyyyMMdd-HHmmss}" -f (Get-Date))
New-Item -ItemType Directory -Path $backupDir -Force | Out-Null
Write-NexoraStep "Backing up to $backupDir"
foreach ($step in $steps) {
    $file = Join-Path $backupDir "$($step.Database).dump"
    & $pgDump -h localhost -p $NexoraPostgresPort -U $NexoraDbRole -d $step.Database -Fc --exclude-schema=wolverine -f $file 2>&1 | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "pg_dump failed for $($step.Database). Nothing was changed." }
    Write-NexoraOk "$($step.Database).dump"
}

# ---- Clean ------------------------------------------------------------------------------------------------------
Write-NexoraStep 'Removing test data'
foreach ($step in $steps) {
    Invoke-Sql $step.Database $step.Clean -Transaction | Out-Null
    Write-NexoraOk $step.Database
}

Write-NexoraStep 'Remaining rows (should all be 0)'
foreach ($step in $steps) {
    Write-Host "  $($step.Database)"
    Write-Counts $step.Database $step.Count
}
Write-Host ''
Write-Host 'Done. Cached permissions of removed users expire within 10 minutes (or restart Redis: stop-redis.ps1, start-redis.ps1).'
Write-Host "Restore a database if needed: pg_restore -h localhost -U $NexoraDbRole -d <database> --clean <backup file>"
