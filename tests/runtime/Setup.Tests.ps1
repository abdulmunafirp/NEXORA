<#
.SYNOPSIS
    Temporary setup account runtime tests: C1 regression (RG-01 / RG-07 / RG-08) and C2 Identity setup session,
    removal, Notification and gateway; C3 web application token reading; C4 fresh installation end to end (SU-01..SU-10)
    on throw-away databases and an own RabbitMQ vhost (TemporarySuperAdmin_Analysis.md, D4).
    Dot-sourced by Invoke-RuntimeTests.ps1.

.DESCRIPTION
    Runs against the live User Administration service on the Development database. On Development the sample
    hierarchy exists, so no setup account may ever be created: the column and marker stay empty and the bootstrap
    administrator is unchanged. The setup endpoints accept only setup-session tokens; the admin token and tokens
    without the setup claim are refused. A forged setup-session token (TokenForge) is refused by every normal
    endpoint (no organisation claim) and, because no setup account exists, by the setup endpoints too.
    The full first-time flow (SU-01..SU-10) runs on throw-away databases in checkpoint C4.

    Author: admin@nexroa.com
    Copyright: (c) 2026 NEXORA
#>

$setupDb = 'nexora_useradmin'
$setupApi = "$UserAdminUrl/api/v1/setup"

function Assert-SetupErrorCode($Response, [int] $Status, [string] $Code, [string] $What) {
    Assert-Equal $Status $Response.Code "$What status ($($Response.Body))"
    Assert-True (@($Response.Json.errors | ForEach-Object { $_.code }) -contains $Code) "$What error code $Code (got $(@($Response.Json.errors | ForEach-Object { $_.code }) -join ','))"
}

# Setup-session token for the admin's own identity, signed with the active key (TokenForge case 'setup-session').
function Get-SetupSessionToken {
    $manifest = Get-Content (Join-Path $NexoraStateDir 'keys\keys.json') -Raw | ConvertFrom-Json
    $active = @($manifest.keys | Where-Object { $_.keyId -eq $manifest.activeKeyId })[0]
    $claims = ConvertFrom-Jwt $script:Token 1
    $prev = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    $out = dotnet run --no-build --project (Join-Path $PSScriptRoot 'TokenForge') -- $active.privateKeyPath $active.keyId $claims.iss $claims.aud $claims.sub $claims.sid $claims.org 2>&1
    $ErrorActionPreference = $prev
    foreach ($l in $out) { if ("$l" -match '^setup-session=(.*)$') { return $Matches[1] } }
    throw 'TokenForge did not print a setup-session token.'
}

Write-Host "`n-- Temporary setup account (C1 regression) --" -ForegroundColor Cyan

Invoke-TestCase 'SA-RG01' 'Schema added; no setup account or marker on Development; bootstrap admin unchanged' {
    Assert-Equal 1 ([int](Get-SqlScalar "select count(*) from information_schema.columns where table_schema = 'useradmin' and table_name = 'users' and column_name = 'temporary_setup';" $setupDb)) 'users.temporary_setup column'
    Assert-Equal 1 ([int](Get-SqlScalar "select count(*) from information_schema.tables where table_schema = 'useradmin' and table_name = 'setup_state';" $setupDb)) 'setup_state table'
    Assert-Equal 0 ([int](Get-SqlScalar 'select count(*) from useradmin.users where temporary_setup;' $setupDb)) 'temporary setup users'
    Assert-Equal 0 ([int](Get-SqlScalar 'select count(*) from useradmin.setup_state;' $setupDb)) 'setup_state rows'
    Assert-Equal 'admin' (Get-SqlScalar 'select string_agg(username, '','') from useradmin.users where system_defined;' $setupDb) 'system-defined users'
    Assert-Equal 0 ([int](Get-SqlScalar "select count(*) from useradmin.users where username = 'setup-admin';" $setupDb)) 'setup-admin username'
    # The marker table holds one row at most.
    $bad = Invoke-Sql "insert into useradmin.setup_state (id, setup_account_id, setup_account_created_at) values (2, gen_random_uuid(), now());" -Database $setupDb -AllowFailure
    Assert-True ($bad.Code -ne 0 -and $bad.Output -match 'ck_setup_state_singleton') "setup_state singleton check rejects id 2 ($($bad.Output))"
    Assert-Equal 0 ([int](Get-SqlScalar 'select count(*) from useradmin.setup_state;' $setupDb)) 'setup_state rows after rejected insert'
}

Invoke-TestCase 'SA-RG08' 'Setup endpoints refuse normal tokens (admin 403) and anonymous callers (401)' {
    Assert-Equal 403 (Invoke-Api GET "$setupApi/status").Code 'admin GET status'
    $body = @{ enterprise = @{ code = 'RT-SETUP-ENT'; name = 'x' }; company = @{ code = 'RT-SETUP-CO'; name = 'y'; baseCurrencyCode = 'USD' } } | ConvertTo-Json -Compress
    Assert-Equal 403 (Invoke-Api POST "$setupApi/organization" $body).Code 'admin POST organization'
    Assert-Equal 401 (Invoke-Api GET "$setupApi/status" -NoAuth).Code 'anonymous GET status'
    Assert-Equal 401 (Invoke-Api POST "$setupApi/organization" $body -NoAuth).Code 'anonymous POST organization'
    Assert-Equal 0 ([int](Get-SqlScalar "select count(*) from useradmin.organization_units where code in ('RT-SETUP-ENT','RT-SETUP-CO');" $setupDb)) 'no units created'
}

Invoke-TestCase 'SA-RG07' 'A setup-session token is refused by normal APIs (401: no org claim, unchanged) and sees setup closed when no setup account exists' {
    $setup = @{ Authorization = "Bearer $(Get-SetupSessionToken)" }
    Assert-Equal 401 (Invoke-Api GET "$UserAdminUrl/api/v1/users" -Headers $setup -NoAuth).Code 'users list'
    Assert-Equal 401 (Invoke-Api GET "$UserAdminUrl/api/v1/organizations" -Headers $setup -NoAuth).Code 'organisation list'
    # Status is readable with a setup-session token and reports setup closed: there is no setup account.
    $st = Invoke-Api GET "$setupApi/status" -Headers $setup -NoAuth
    Assert-Equal 200 $st.Code "setup status ($($st.Body))"
    Assert-Equal $false $st.Json.data.open 'status open'
    Assert-Equal $false $st.Json.data.callerIsSetupAccount 'status callerIsSetupAccount'
    $body = @{ enterprise = @{ code = 'RT-SETUP-ENT'; name = 'x' }; company = @{ code = 'RT-SETUP-CO'; name = 'y'; baseCurrencyCode = 'USD' } } | ConvertTo-Json -Compress
    Assert-SetupErrorCode (Invoke-Api POST "$setupApi/organization" $body -Headers $setup -NoAuth) 403 'setup.forbidden' 'setup organisation (not the setup account)'
    Assert-Equal 0 ([int](Get-SqlScalar "select count(*) from useradmin.organization_units where code in ('RT-SETUP-ENT','RT-SETUP-CO');" $setupDb)) 'no units created'
    # The admin's normal token still works (the new policy changes nothing for it).
    Assert-Equal 200 (Invoke-Api GET "$UserAdminUrl/api/v1/users").Code 'admin users list'
}

# ---- Checkpoint C2: Identity setup session and removal, Notification, gateway route -----------------------------------
# A synthetic setup account is announced with UserCreatedV1 (IsTemporarySetup, no organisation) straight to its exchange,
# using the envelope of a real UserCreatedV1 captured from a user created through the API. It exists in Identity,
# Notification and Audit only (User Administration never created it), so the setup API answers "closed" for it; the
# full first-time flow through User Administration runs on throw-away databases in checkpoint C4.

$saTag = [guid]::NewGuid().ToString('N').Substring(0, 6)
$saCreatedExchange = 'Nexora.Contracts.IntegrationEvents.Users.UserCreatedV1'
$saRemovedExchange = 'Nexora.Contracts.IntegrationEvents.Users.UserRemovedV1'
$sa = @{ Id = [guid]::NewGuid().ToString(); Username = "rt.setup.$saTag"; Template = $null }

function Get-SaIdScalar([string] $Sql) { Get-SqlScalar $Sql 'nexora_identity' }

# Captures one real UserCreatedV1 (properties and payload casing) by creating a normal user through the API.
function Initialize-SaTemplate {
    if ($sa.Template) { return }
    $capture = "rt-capture-sa-$saTag"
    Invoke-Mq PUT "/exchanges/nexora/$(ConvertTo-UriPart $saCreatedExchange)" @{ type = 'fanout'; durable = $true; auto_delete = $false } | Out-Null
    New-CaptureQueue $capture $saCreatedExchange
    try {
        $company = Get-SqlScalar "select id from useradmin.organization_units where code = 'NEXORA-TRADING';" $setupDb
        $username = "rt.sa.$saTag.template"
        $r = Invoke-Api POST "$UserAdminUrl/api/v1/users" (@{ username = $username; email = "$username@rt.nexora.local"; firstName = 'RT'; lastName = 'Template'; organizationIds = @($company); defaultOrganizationId = $company } | ConvertTo-Json -Compress)
        Assert-Equal 201 $r.Code "template user ($($r.Body))"
        Wait-Until { $script:saCaptured = @(Get-CapturedMessages $capture); $script:saCaptured.Count -gt 0 } 30 'UserCreatedV1 captured'
        $sa.Template = $script:saCaptured[0]
    }
    finally { Remove-CaptureQueue $capture }
}

# Publishes an event of the Users namespace with the captured envelope (message id, type names and casing adjusted).
function Send-SaEvent([string] $Exchange, [string] $TypeName, [System.Collections.IDictionary] $Body) {
    Initialize-SaTemplate
    $props = $sa.Template.properties | ConvertTo-Json -Depth 8 | ConvertFrom-Json
    $messageId = [guid]::NewGuid().ToString()
    $oldId = $props.message_id
    $props.message_id = $messageId
    foreach ($h in @($props.headers.PSObject.Properties)) {
        if ($h.Value -is [string]) {
            if ($h.Value -eq $oldId) { $props.headers.($h.Name) = $messageId }
            elseif ($h.Value -like '*UserCreatedV1*') { $props.headers.($h.Name) = $h.Value.Replace('UserCreatedV1', $TypeName) }
        }
    }
    if ($props.type -like '*UserCreatedV1*') { $props.type = $props.type.Replace('UserCreatedV1', $TypeName) }
    $json = $Body | ConvertTo-Json -Compress -Depth 6
    if ($sa.Template.Text -notmatch '"targetUserId"') { $json = [regex]::Replace($json, '"([a-z])([A-Za-z]*)":', { param($m) '"' + $m.Groups[1].Value.ToUpper() + $m.Groups[2].Value + '":' }) }
    Invoke-Mq PUT "/exchanges/nexora/$(ConvertTo-UriPart $Exchange)" @{ type = 'fanout'; durable = $true; auto_delete = $false } | Out-Null
    $r = Invoke-Mq POST "/exchanges/nexora/$(ConvertTo-UriPart $Exchange)/publish" @{ properties = $props; routing_key = ''; payload = [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($json)); payload_encoding = 'base64' }
    Assert-True ([bool]$r.routed) "$TypeName was not routed (consumer queues bound?)"
}

function New-SaEventBody([hashtable] $Fields) {
    $body = [ordered]@{}
    foreach ($k in $Fields.Keys) { $body[$k] = $Fields[$k] }
    $body.eventId = [guid]::NewGuid().ToString(); $body.occurredAt = (Get-Date).ToUniversalTime().ToString('o')
    $body.correlationId = "rt-sa-$saTag"; $body.organizationId = $null; $body.userId = $script:AdminUserId
    $body
}

Invoke-TestCase 'SA-C2-01' 'Identity schema: identity_users.temporary_setup added, false for every user; the admin token keeps org and has no setup claim' {
    Assert-Equal '1' (Get-SaIdScalar "select count(*) from information_schema.columns where table_schema = 'identity' and table_name = 'identity_users' and column_name = 'temporary_setup';") 'identity_users.temporary_setup column'
    Assert-Equal '0' (Get-SaIdScalar 'select count(*) from identity.identity_users where temporary_setup;') 'temporary setup identities'
    $claims = ConvertFrom-Jwt $script:Token 1
    Assert-True ([bool]$claims.org) 'admin token carries org'
    Assert-True ($null -eq $claims.nexora_setup) 'admin token has no nexora_setup claim'
}

Invoke-TestCase 'SA-C2-02' 'Gateway routes /api/v1/setup/*: admin token 403 (not 404), anonymous 401' {
    Assert-Equal 403 (Invoke-Api GET "$GatewayUrl/api/v1/setup/status").Code 'gateway setup status with the admin token'
    Assert-Equal 401 (Invoke-Api GET "$GatewayUrl/api/v1/setup/status" -NoAuth).Code 'gateway setup status anonymous'
}

Invoke-TestCase 'SA-C2-03' 'UserCreatedV1 with IsTemporarySetup: Identity provisions the flag and the temporary password from Bootstrap:SetupAccountInitialPassword; Notification keeps a contact' {
    $body = New-SaEventBody @{ targetUserId = $sa.Id; username = $sa.Username; email = "$($sa.Username)@rt.nexora.local"; firstName = 'Setup'; lastName = 'RT'; displayName = 'Setup RT'
        defaultOrganizationId = $null; organizationIds = @(); isBootstrap = $false; isTemporarySetup = $true }
    Send-SaEvent $saCreatedExchange 'UserCreatedV1' $body
    Wait-Until { (Get-SaIdScalar "select count(*) from identity.identity_users where user_id = '$($sa.Id)';") -eq '1' } 30 'setup identity provisioned'
    Assert-Equal 'true|0' (Get-SaIdScalar "select temporary_setup || '|' || cardinality(organization_ids) from identity.identity_users where user_id = '$($sa.Id)';") 'flag and no organisation'
    Assert-Equal 'true|true' (Get-SaIdScalar "select (password_hash is not null) || '|' || must_change_password from identity.user_credentials where user_id = '$($sa.Id)';") 'temporary password set, change required'
    Wait-Until { (Get-SqlScalar "select count(*) from notification.user_contacts where user_id = '$($sa.Id)';" 'nexora_notification') -eq '1' } 30 'notification contact'
}

Invoke-TestCase 'SA-C2-04' 'Setup session: forced change, token without org and with nexora_setup; normal APIs 401 (no org claim); setup API reachable (closed: not a User Administration setup account)' {
    $initial = Get-NexoraCredential 'IdentitySetupAccountPassword'
    Assert-True ([bool]$initial) 'IdentitySetupAccountPassword in credentials.json (configure-secrets.ps1)'
    $r = Invoke-Login $sa.Username $initial
    Assert-Equal 403 $r.Code 'first login status'
    Assert-Equal 'PASSWORD_CHANGE_REQUIRED' $r.Json.errors[0].code 'first login requires a change'
    $sa.Password = New-PolicyPassword
    $c = Invoke-Api POST "$IdentityUrl/api/auth/change-password" (@{ username = $sa.Username; currentPassword = $initial; newPassword = $sa.Password; confirmPassword = $sa.Password } | ConvertTo-Json -Compress) -NoAuth
    Assert-Equal 200 $c.Code "forced change signs in ($($c.Body))"
    $login = Invoke-Login $sa.Username $sa.Password
    Assert-Equal 200 $login.Code 'login to a setup session'
    $claims = ConvertFrom-Jwt $login.Json.data.accessToken 1
    Assert-Equal $sa.Id $claims.sub 'sub'
    Assert-True ($null -eq $claims.org) 'no org claim'
    Assert-Equal 'true' "$($claims.nexora_setup)" 'nexora_setup claim'
    Assert-Equal '00000000-0000-0000-0000-000000000000' (Get-SaIdScalar "select string_agg(distinct active_organization_id::text, ',') from identity.user_sessions where user_id = '$($sa.Id)' and revoked_at is null;") 'session organisation is empty'
    Wait-Until { [int](Get-SqlScalar "select count(*) from audit.audit_records where action = 'auth.login.succeeded' and entity_id = '$($sa.Id)' and metadata::text like '%setupSession%';" 'nexora_audit') -ge 1 } 30 'setup login audited'
    $h = @{ Authorization = "Bearer $($login.Json.data.accessToken)" }
    Assert-Equal 401 (Invoke-Api GET "$GatewayUrl/api/v1/users" -Headers $h -NoAuth).Code 'users list through the gateway (no org claim)'
    Assert-Equal 401 (Invoke-Api GET "$GatewayUrl/api/v1/organizations" -Headers $h -NoAuth).Code 'organisations through the gateway (no org claim)'
    Assert-Equal 401 (Invoke-Api GET "$UserAdminUrl/api/v1/users" -Headers $h -NoAuth).Code 'users list directly (no org claim)'
    $st = Invoke-Api GET "$GatewayUrl/api/v1/setup/status" -Headers $h -NoAuth
    Assert-Equal 200 $st.Code "setup status through the gateway ($($st.Body))"
    Assert-Equal $false $st.Json.data.open 'setup closed for an account User Administration does not know'
    $sa.Token = $login.Json.data.accessToken
}

Invoke-TestCase 'SA-C2-05' 'UserRemovedV1: Identity deletes user, credential and sessions (audited); Notification deletes the contact; the account can no longer sign in' {
    Send-SaEvent $saRemovedExchange 'UserRemovedV1' (New-SaEventBody @{ targetUserId = $sa.Id })
    Wait-Until { (Get-SaIdScalar "select count(*) from identity.identity_users where user_id = '$($sa.Id)';") -eq '0' } 30 'identity removed'
    Assert-Equal '0|0|0' (Get-SaIdScalar "select (select count(*) from identity.user_credentials where user_id = '$($sa.Id)') || '|' || (select count(*) from identity.user_sessions where user_id = '$($sa.Id)') || '|' || (select count(*) from identity.login_attempts where user_id = '$($sa.Id)');") 'credential, sessions, attempts cascaded'
    Wait-Until { (Get-SqlScalar "select count(*) from notification.user_contacts where user_id = '$($sa.Id)';" 'nexora_notification') -eq '0' } 30 'notification contact removed'
    Wait-Until { [int](Get-SqlScalar "select count(*) from audit.audit_records where action = 'auth.user.removed' and entity_id = '$($sa.Id)';" 'nexora_audit') -eq 1 } 30 'removal audited'
    $r = Invoke-Login $sa.Username $sa.Password
    Assert-Equal 401 $r.Code 'login after removal'
    Assert-Equal 'AUTH_FAILED' $r.Json.errors[0].code 'generic failure after removal'
    # A repeat of the event is harmless (idempotent: unknown user only marks the event).
    Send-SaEvent $saRemovedExchange 'UserRemovedV1' (New-SaEventBody @{ targetUserId = $sa.Id })
    Assert-Equal 1 ([int](Get-SqlScalar "select count(*) from audit.audit_records where action = 'auth.user.removed' and entity_id = '$($sa.Id)';" 'nexora_audit')) 'no second removal record'
}

# ---- Checkpoint C3: web application reads the setup session (accessToken.ts through Node) ----------------------------
# The /setup page itself is not driven in a browser here (no browser checks at this stage); the token reading that
# decides between the application and the setup page is checked with the real tokens of this run.

function Get-SaClaimScenarios {
    if ($script:saClaimScenarios) { return $script:saClaimScenarios }
    $file = Join-Path $TestRunDir "sa-tokens-$saTag.json"
    [IO.File]::WriteAllText($file, (@{ admin = $script:Token; setup = $sa.Token } | ConvertTo-Json -Compress))
    try {
        $prev = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
        $out = & node (Join-Path $PSScriptRoot 'SetupClaims.scenarios.mjs') (Join-Path $NexoraRepoRoot 'App') $file 2>&1 | Out-String
        $ErrorActionPreference = $prev
    }
    finally { Remove-Item $file -ErrorAction SilentlyContinue }
    $map = @{}
    try { foreach ($s in ($out | ConvertFrom-Json).results) { $map[$s.id] = $s } } catch { $map['_output'] = $out }
    $script:saClaimScenarios = $map
    return $map
}

function Assert-SaClaimScenario([string] $Id) {
    $map = Get-SaClaimScenarios
    Assert-True ($null -ne $sa.Token) 'setup-session token from SA-C2-04'
    $s = $map[$Id]
    Assert-True ($null -ne $s) "scenario $Id reported ($($map['_output']))"
    Assert-True ([bool]$s.ok) "scenario $Id ($($s.message))"
}

Invoke-TestCase 'SA-C3-01' 'Web app: a normal token is read as before (organisation, not a setup session)' { Assert-SaClaimScenario 'SC-01' }
Invoke-TestCase 'SA-C3-02' 'Web app: the real setup-session token gives a session without organisation marked as setup session (routed to /setup only)' { Assert-SaClaimScenario 'SC-02' }
Invoke-TestCase 'SA-C3-03' 'Web app: a token without org and without nexora_setup="true" is still refused (no session)' { Assert-SaClaimScenario 'SC-03' }
Invoke-TestCase 'SA-C3-04' 'Web app: a token with an organisation is always a normal session; sub still required' { Assert-SaClaimScenario 'SC-04' }

# ---- Checkpoint C4: fresh installation, end to end (decision D4) -----------------------------------------------------
# A second Identity (7611) and User Administration (7621 / 7622) run against the throw-away databases
# nexora_identity_setuptest / nexora_useradmin_setuptest and their own RabbitMQ vhost nexora_setuptest, like a new
# production installation: no sample hierarchy (Seed:SampleBaseCurrency empty) and no bootstrap administrator
# (Bootstrap:AdminUsername empty). Both databases and the vhost are emptied at the start of every run; the main
# services and databases are never touched. Audit is not part of the throw-away installation: its records are read from
# a capture queue on the AuditRecordedV1 exchange of the vhost.

$su = @{
    IdDb = 'nexora_identity_setuptest'; UaDb = 'nexora_useradmin_setuptest'; Vhost = 'nexora_setuptest'
    IdentityUrl = 'http://localhost:7611'; UserAdminUrl = 'http://localhost:7621'
    Identity = $null; UserAdmin = $null; Starts = 0; AuditQueue = 'su-audit'; Audit = [System.Collections.Generic.List[string]]::new()
    SetupUser = 'setup-admin'; Tag = [guid]::NewGuid().ToString('N').Substring(0, 6)
}

function Get-SuUa([string] $Sql) { Get-SqlScalar $Sql $su.UaDb }
function Get-SuId([string] $Sql) { Get-SqlScalar $Sql $su.IdDb }

# Empties a throw-away database: every schema of the NEXORA role and the migration history (refuses other databases).
function Reset-SuDatabase([string] $Database) {
    if ($Database -notlike '*_setuptest') { throw "Refusing to reset '$Database': not a throw-away *_setuptest database." }
    $sql = @'
DO $$ DECLARE s text; t text; BEGIN
  IF current_database() NOT LIKE '%\_setuptest' THEN RAISE EXCEPTION 'not a setuptest database'; END IF;
  FOR s IN SELECT nspname FROM pg_namespace WHERE nspowner = (SELECT oid FROM pg_roles WHERE rolname = current_user) AND nspname <> 'public' LOOP
    EXECUTE format('DROP SCHEMA %I CASCADE', s);
  END LOOP;
  FOR t IN SELECT tablename FROM pg_tables WHERE schemaname = 'public' LOOP
    EXECUTE format('DROP TABLE public.%I CASCADE', t);
  END LOOP;
END $$;
'@
    $r = Invoke-Sql $sql -Database $Database -AllowFailure
    if ($r.Code -ne 0) { throw "Reset of $Database failed (run tools\local-dev\setup-postgres.ps1 once to create it): $($r.Output)" }
}

# Fresh vhost with the NEXORA user's rights and a capture queue on the audit exchange.
function Reset-SuVhost {
    $v = ConvertTo-UriPart $su.Vhost
    try { Invoke-Mq DELETE "/vhosts/$v" | Out-Null } catch { }
    Invoke-Mq PUT "/vhosts/$v" @{} | Out-Null
    Invoke-Mq PUT "/permissions/$v/$NexoraRabbitUser" @{ configure = '.*'; write = '.*'; read = '.*' } | Out-Null
    $exchange = ConvertTo-UriPart 'Nexora.Contracts.IntegrationEvents.Audit.AuditRecordedV1'
    Invoke-Mq PUT "/exchanges/$v/$exchange" @{ type = 'fanout'; durable = $true; auto_delete = $false } | Out-Null
    Invoke-Mq PUT "/queues/$v/$($su.AuditQueue)" @{ durable = $false; auto_delete = $false } | Out-Null
    Invoke-Mq POST "/bindings/$v/e/$exchange/q/$($su.AuditQueue)" @{ routing_key = '' } | Out-Null
}

# Audit actions published so far by the throw-away installation (payload text of every captured AuditRecordedV1).
function Get-SuAudit {
    $messages = Invoke-Mq POST "/queues/$(ConvertTo-UriPart $su.Vhost)/$($su.AuditQueue)/get" @{ count = 500; ackmode = 'ack_requeue_false'; encoding = 'base64' }
    foreach ($m in @($messages)) { if ($m) { $su.Audit.Add([Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($m.payload))) } }
    return $su.Audit
}

function Test-SuAudit([string] $Action, [string] $Contains = '') {
    @(Get-SuAudit | Where-Object { $_ -match "`"$([regex]::Escape($Action))`"" -and $_.Contains($Contains) }).Count -gt 0
}

function Get-SuSettings([hashtable] $Extra = @{}) {
    $pw = Get-NexoraCredential 'RabbitMqPassword'
    $settings = @{
        ASPNETCORE_ENVIRONMENT = 'Development'
        Messaging__ScheduledRetryDelaysSeconds__0 = '1'; Messaging__ScheduledRetryDelaysSeconds__1 = '1'
        Messaging__ScheduledRetryDelaysSeconds__2 = '1'; Messaging__ScheduledRetryDelaysSeconds__3 = '1'
        ConnectionStrings__RabbitMq = "amqp://${NexoraRabbitUser}:$pw@127.0.0.1:$NexoraRabbitAmqpPort/$($su.Vhost)"
    }
    foreach ($k in $Extra.Keys) { $settings[$k] = $Extra[$k] }
    return $settings
}

function Get-SuDbConnection([string] $Database) {
    "Host=localhost;Port=$NexoraPostgresPort;Database=$Database;Username=$NexoraDbRole;Password=$(Get-NexoraCredential 'PostgresPassword');Maximum Pool Size=$NexoraDbMaxPoolSize"
}

function Start-SuIdentity {
    $settings = Get-SuSettings @{
        Kestrel__Endpoints__Http__Url = $su.IdentityUrl
        ConnectionStrings__Database = (Get-SuDbConnection $su.IdDb)
        Authorization__PermissionServiceAddress = 'http://localhost:7622'
        Identity__PasswordReset__UserDirectoryAddress = 'http://localhost:7622'
    }
    $su.Identity = Start-TestService 'su-identity' (Join-Path $NexoraApiRoot 'src\Services\Identity\Nexora.Identity.Api') 7611 $settings
    Wait-Until { (Invoke-Api GET "$($su.IdentityUrl)/health/ready" -NoAuth).Code -eq 200 } 90 'throw-away Identity readiness'
}

# Starts (or restarts) the throw-away User Administration. $AdminUsername configures a bootstrap administrator (SU-09).
function Start-SuUserAdmin([string] $AdminUsername = '') {
    if ($su.UserAdmin) { Stop-TestService $su.UserAdmin; $su.UserAdmin = $null; Wait-Until { -not (Test-NexoraPortInUse 7621) } 30 'throw-away User Administration stopped' }
    $su.Starts++
    $settings = Get-SuSettings @{
        Kestrel__Endpoints__Http__Url = $su.UserAdminUrl; Kestrel__Endpoints__Grpc__Url = 'http://localhost:7622'
        ConnectionStrings__Database = (Get-SuDbConnection $su.UaDb)
        # A single space means "not set" (an empty environment variable is removed on Windows and the Development value would
        # apply): no bootstrap administrator, no sample hierarchy - a new production installation.
        Bootstrap__AdminUsername = $(if ($AdminUsername) { $AdminUsername } else { ' ' }); Bootstrap__AdminOrganizationCode = ' '; Seed__SampleBaseCurrency = ' '
    }
    $su.UserAdmin = Start-TestService "su-useradmin-$($su.Starts)" (Join-Path $NexoraApiRoot 'src\Services\UserAdmin\Nexora.UserAdmin.Api') 7621 $settings
    Wait-Until { (Invoke-Api GET "$($su.UserAdminUrl)/health/ready" -NoAuth).Code -eq 200 } 90 'throw-away User Administration readiness'
    # The startup initialiser runs after readiness; its setup steps (retire, create) come before the bootstrap step, which
    # always logs a "Bootstrap..." line. Wait for it so the cases judge the state the initialiser left, not the state before.
    $log = Join-Path $TestRunDir "su-useradmin-$($su.Starts).log"
    Wait-Until { (Test-Path $log) -and (Select-String -Path $log -Pattern 'Bootstrap|startup initialisation failed' -Quiet) } 60 'throw-away User Administration startup initialisation'
    Assert-True (-not (Select-String -Path $log -Pattern 'startup initialisation failed' -Quiet)) "startup initialisation succeeded (see $log)"
}

function Stop-SuServices {
    Stop-TestService $su.UserAdmin; Stop-TestService $su.Identity
    $su.UserAdmin = $null; $su.Identity = $null
}

function Invoke-SuLogin([string] $Username, [string] $Password) { Invoke-Login $Username $Password $su.IdentityUrl }

function Invoke-SuAs([string] $Token, [string] $Method, [string] $Url, [string] $Body = $null) {
    Invoke-Api $Method $Url $Body @{ Authorization = "Bearer $Token" } -NoAuth
}

$suSetupId = { Get-SuUa "select id from useradmin.users where temporary_setup;" }

try {
Invoke-TestCase 'SU-01' 'Fresh installation: exactly one setup account (no organisation, not system-defined), marker written, provisioned in Identity, audited; a restart creates no second one' {
    Reset-SuDatabase $su.IdDb; Reset-SuDatabase $su.UaDb; Reset-SuVhost
    Start-SuIdentity
    Start-SuUserAdmin
    Wait-Until { (Get-SuUa "select identity_status from useradmin.users where temporary_setup;") -eq 'Provisioned' } 60 'setup account provisioned'
    Assert-Equal "1|$($su.SetupUser)|false|0" (Get-SuUa "select count(*) || '|' || min(username) || '|' || bool_or(system_defined) || '|' || (select count(*) from useradmin.user_organizations) from useradmin.users;") 'one user: the setup account, no organisation'
    Assert-Equal '0' (Get-SuUa 'select count(*) from useradmin.organization_units;') 'no organisation units'
    $su.SetupId = & $suSetupId
    Assert-Equal "$($su.SetupId)|false" (Get-SuUa "select setup_account_id || '|' || (completed_at is not null) from useradmin.setup_state;") 'marker'
    Assert-Equal 'true|true|true' (Get-SuId "select u.temporary_setup || '|' || (c.password_hash is not null) || '|' || c.must_change_password from identity.identity_users u join identity.user_credentials c on c.user_id = u.user_id where u.user_id = '$($su.SetupId)';") 'Identity: flag, temporary password'
    Wait-Until { Test-SuAudit 'admin.setup.account-created' $su.SetupId } 30 'creation audited'
    Start-SuUserAdmin
    Assert-Equal '1|1' (Get-SuUa 'select (select count(*) from useradmin.users) || ''|'' || (select count(*) from useradmin.setup_state);') 'restart: still one account and one marker'
}

Invoke-TestCase 'SU-02' 'Setup sign-in: password change forced; then a setup token without org and with nexora_setup' {
    $initial = Get-NexoraCredential 'IdentitySetupAccountPassword'
    $r = Invoke-SuLogin $su.SetupUser $initial
    Assert-Equal 403 $r.Code 'first login'
    Assert-Equal 'PASSWORD_CHANGE_REQUIRED' $r.Json.errors[0].code 'change required'
    $su.SetupPassword = New-PolicyPassword
    $c = Invoke-Api POST "$($su.IdentityUrl)/api/auth/change-password" (@{ username = $su.SetupUser; currentPassword = $initial; newPassword = $su.SetupPassword; confirmPassword = $su.SetupPassword } | ConvertTo-Json -Compress) -NoAuth
    Assert-Equal 200 $c.Code "forced change ($($c.Body))"
    $su.SetupToken = $c.Json.data.accessToken
    $claims = ConvertFrom-Jwt $su.SetupToken 1
    Assert-True ($null -eq $claims.org -and "$($claims.nexora_setup)" -eq 'true' -and $claims.sub -eq $su.SetupId) 'setup-session claims'
}

Invoke-TestCase 'SU-03' 'Setup token: every existing API refuses it (401, D-TSA-1); setup status is open for the caller' {
    foreach ($path in '/api/v1/users', '/api/v1/organizations', '/api/v1/roles', '/api/v1/organization-unit-types') {
        Assert-Equal 401 (Invoke-SuAs $su.SetupToken GET "$($su.UserAdminUrl)$path").Code "User Administration $path"
    }
    Assert-Equal 401 (Invoke-SuAs $su.SetupToken GET "$($su.IdentityUrl)/api/v1/identity/users/$($su.SetupId)/status").Code 'Identity API'
    $st = Invoke-SuAs $su.SetupToken GET "$($su.UserAdminUrl)/api/v1/setup/status"
    Assert-Equal 200 $st.Code "status ($($st.Body))"
    Assert-True ($st.Json.data.open -and $st.Json.data.callerIsSetupAccount -and -not $st.Json.data.completed) 'open for the caller'
}

Invoke-TestCase 'SU-04' 'First organisation: rules checked (400); enterprise + company created, setup account assigned with System Administrator, audited; a second call is refused (409 setup.closed)' {
    $url = "$($su.UserAdminUrl)/api/v1/setup/organization"
    $su.Ent = "RT-SU-ENT-$($su.Tag)"; $su.Co = "RT-SU-CO-$($su.Tag)"
    $same = @{ enterprise = @{ code = $su.Ent; name = 'Enterprise' }; company = @{ code = $su.Ent; name = 'Company'; baseCurrencyCode = 'AED' } } | ConvertTo-Json -Compress
    Assert-SetupErrorCode (Invoke-SuAs $su.SetupToken POST $url $same) 400 'setup.codes_equal' 'same codes'
    $noCurrency = @{ enterprise = @{ code = $su.Ent; name = 'Enterprise' }; company = @{ code = $su.Co; name = 'Company' } } | ConvertTo-Json -Compress
    Assert-SetupErrorCode (Invoke-SuAs $su.SetupToken POST $url $noCurrency) 400 'organization.currency_required' 'no currency'
    $body = @{ enterprise = @{ code = $su.Ent; name = 'RT Enterprise'; legalName = 'RT Enterprise LLC' }; company = @{ code = $su.Co; name = 'RT Company'; baseCurrencyCode = 'aed'; registrationNumber = 'RT-1' } } | ConvertTo-Json -Compress
    $r = Invoke-SuAs $su.SetupToken POST $url $body
    Assert-Equal 200 $r.Code "create ($($r.Body))"
    $su.Company = $r.Json.data.companyId
    Assert-Equal "ENTERPRISE|$($su.Ent)||true" (Get-SuUa "select t.code || '|' || u.code || '|' || coalesce(u.parent_id::text, '') || '|' || u.active from useradmin.organization_units u join useradmin.organization_unit_types t on t.id = u.type_id where u.id = '$($r.Json.data.enterpriseId)';") 'enterprise is the root'
    Assert-Equal "$($su.Co)|$($r.Json.data.enterpriseId)|AED" (Get-SuUa "select code || '|' || parent_id || '|' || base_currency_code from useradmin.organization_units where id = '$($su.Company)';") 'company under the enterprise with AED'
    Assert-Equal "$($su.Company)|SYSTEM_ADMINISTRATOR" (Get-SuUa "select uo.organization_id || '|' || (select string_agg(r.code, ',') from useradmin.user_roles ur join useradmin.roles r on r.id = ur.role_id where ur.user_id = uo.user_id) from useradmin.user_organizations uo where uo.user_id = '$($su.SetupId)';") 'assigned with System Administrator'
    Wait-Until { Test-SuAudit 'admin.setup.organization-assigned' $su.SetupId } 30 'assignment audited'
    Assert-SetupErrorCode (Invoke-SuAs $su.SetupToken POST $url $body) 409 'setup.closed' 'second call'
}

Invoke-TestCase 'SU-05' 'Setup account signs in again: normal token with org, no setup claim; works as System Administrator (creates a user and grants System Administrator)' {
    Wait-Until { (Get-SuId "select cardinality(organization_ids) from identity.identity_users where user_id = '$($su.SetupId)';") -eq '1' } 30 'Identity knows the assignment'
    $login = Invoke-SuLogin $su.SetupUser $su.SetupPassword
    Assert-Equal 200 $login.Code 'login'
    $su.AdminToken = $login.Json.data.accessToken
    $claims = ConvertFrom-Jwt $su.AdminToken 1
    Assert-True ($claims.org -eq $su.Company -and $null -eq $claims.nexora_setup) 'normal token for the company'
    Assert-Equal 403 (Invoke-SuAs $su.AdminToken GET "$($su.UserAdminUrl)/api/v1/setup/status").Code 'setup API refuses a normal token'
    $su.PermUser = "rt.su.$($su.Tag).admin"
    $r = Invoke-SuAs $su.AdminToken POST "$($su.UserAdminUrl)/api/v1/users" (@{ username = $su.PermUser; email = "$($su.PermUser)@rt.nexora.local"; firstName = 'Permanent'; lastName = 'Admin'; organizationIds = @($su.Company); defaultOrganizationId = $su.Company } | ConvertTo-Json -Compress)
    Assert-Equal 201 $r.Code "create the permanent administrator ($($r.Body))"
    $su.PermId = $r.Json.data.id
    $role = Get-SuUa "select id from useradmin.roles where code = 'SYSTEM_ADMINISTRATOR';"
    Assert-Equal 200 (Invoke-SuAs $su.AdminToken PUT "$($su.UserAdminUrl)/api/v1/users/$($su.PermId)/roles" (@{ organizationId = $su.Company; roleIds = @($role) } | ConvertTo-Json -Compress)).Code 'grant System Administrator'
    Wait-Until { (Get-SuUa "select identity_status from useradmin.users where id = '$($su.PermId)';") -eq 'Provisioned' } 30 'permanent administrator provisioned'
}

Invoke-TestCase 'SU-06' 'Restart before the permanent administrator has signed in: the setup account is kept' {
    Start-SuUserAdmin
    Assert-Equal $su.SetupId (& $suSetupId) 'setup account still there'
    Assert-Equal 'false' (Get-SuUa 'select (completed_at is not null)::text from useradmin.setup_state;') 'marker not completed'
}

Invoke-TestCase 'SU-07' 'Permanent administrator signed in -> restart: setup account removed from User Administration and Identity (hard delete), marker completed, audited with its name; its sign-in fails generically' {
    $su.PermPassword = New-PolicyPassword
    Invoke-Sql "update identity.user_credentials set password_hash = '$(New-PasswordHashV3 $su.PermPassword)', must_change_password = false where user_id = '$($su.PermId)';" -Database $su.IdDb | Out-Null
    Assert-Equal 200 (Invoke-SuLogin $su.PermUser $su.PermPassword).Code 'permanent administrator signs in'
    Wait-Until { (Get-SuUa "select (last_login_at is not null)::text from useradmin.users where id = '$($su.PermId)';") -eq 'true' } 30 'sign-in recorded in User Administration'
    Start-SuUserAdmin
    Assert-Equal '0' (Get-SuUa "select count(*) from useradmin.users where id = '$($su.SetupId)' or temporary_setup;") 'removed from User Administration'
    Assert-Equal '0' (Get-SuUa "select (select count(*) from useradmin.user_organizations where user_id = '$($su.SetupId)') + (select count(*) from useradmin.user_roles where user_id = '$($su.SetupId)');") 'assignments removed'
    Assert-Equal 'true' (Get-SuUa 'select (completed_at is not null)::text from useradmin.setup_state;') 'marker completed'
    Wait-Until { (Get-SuId "select count(*) from identity.identity_users where user_id = '$($su.SetupId)';") -eq '0' } 30 'removed from Identity'
    Assert-Equal '0' (Get-SuId "select (select count(*) from identity.user_credentials where user_id = '$($su.SetupId)') + (select count(*) from identity.user_sessions where user_id = '$($su.SetupId)');") 'credential and sessions removed'
    Wait-Until { Test-SuAudit 'admin.setup.account-removed' $su.SetupUser } 30 'removal audited with the account name'
    Wait-Until { Test-SuAudit 'auth.user.removed' $su.SetupId } 30 'Identity removal audited'
    $r = Invoke-SuLogin $su.SetupUser $su.SetupPassword
    Assert-True ($r.Code -eq 401 -and $r.Json.errors[0].code -eq 'AUTH_FAILED') "generic failure for the removed account ($($r.Code))"
    Assert-Equal 200 (Invoke-SuLogin $su.PermUser $su.PermPassword).Code 'the permanent administrator still signs in'
}

Invoke-TestCase 'SU-08' 'Further restarts: the setup account is never created again; marker stays completed' {
    Start-SuUserAdmin
    Assert-Equal '0|true|1' (Get-SuUa "select (select count(*) from useradmin.users where temporary_setup) || '|' || (select (completed_at is not null)::text from useradmin.setup_state) || '|' || (select count(*) from useradmin.setup_state);") 'no new setup account'
}

Invoke-TestCase 'SU-09' 'Bootstrap:AdminUsername configured on an empty installation: no setup account and no marker (D2)' {
    Stop-TestService $su.UserAdmin; $su.UserAdmin = $null
    Wait-Until { -not (Test-NexoraPortInUse 7621) } 30 'throw-away User Administration stopped'
    Reset-SuDatabase $su.UaDb
    Start-SuUserAdmin "rt-su-boot-$($su.Tag)"
    Assert-Equal '0|0' (Get-SuUa 'select (select count(*) from useradmin.users where temporary_setup) || ''|'' || (select count(*) from useradmin.setup_state);') 'no setup account, no marker'
}

Invoke-TestCase 'SU-10' 'The setup-account password never appears in the logs of the throw-away or the main services' {
    $secrets = @((Get-NexoraCredential 'IdentitySetupAccountPassword'), $su.SetupPassword) | Where-Object { $_ }
    Assert-True ($secrets.Count -eq 2) 'both passwords known'
    $logs = Get-ChildItem $TestRunDir -File | Where-Object { $_.Name -like '*.log' -or $_.Name -like '*.log.err' }
    foreach ($log in $logs) {
        $text = Get-Content $log.FullName -Raw -ErrorAction SilentlyContinue
        if (-not $text) { continue }
        foreach ($secret in $secrets) { Assert-True (-not $text.Contains($secret)) "no setup password in $($log.Name)" }
    }
}
}
finally { Stop-SuServices }
