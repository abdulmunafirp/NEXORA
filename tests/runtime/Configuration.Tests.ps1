<#
.SYNOPSIS
    Configuration service runtime tests (ConfigurationSettings.md §2, Sprint 5 C3). Dot-sourced by Invoke-RuntimeTests.ps1.

.DESCRIPTION
    CF-01..CF-09: startup (migration, own catalogue of five definitions, permission catalogue), effective values with
    source (organisation -> global -> default) and numbering preview, set/reset per level with audit (previous/new) and
    SettingChangedV1, validation (numbering format grammar, enum, range, IANA time zone, allowed scope, unknown key),
    permissions per level (configure vs configure-global, denials audited, only the active organisation), optimistic
    concurrency, gRPC GetSettings/GetSettingLayer and ISettingsProvider with Redis eviction on the next read, catalogue
    registration of another service (sensitive, foreign and invalid definitions rejected; unchanged hash ignored; missing
    definitions inactive) and organisation status (values of an inactive organisation not served).

    Test users sign in with a PasswordHasher V3 hash written by SQL; passwords stay in variables and are never printed.

    Author: admin@nexroa.com
    Copyright: (c) 2026 NEXORA
#>

$cfDb = 'nexora_config'
$cfTag = [guid]::NewGuid().ToString('N').Substring(0, 6)
$cf = @{}
$settingsApi = "$ConfigUrl/api/v1/settings"

function Get-CfScalar([string] $Sql) { Get-SqlScalar $Sql $cfDb }

function Assert-CfError($Response, [int] $Code, [string] $ErrorCode, [string] $What) {
    Assert-Equal $Code $Response.Code "$What status ($($Response.Body))"
    Assert-True (@($Response.Json.errors | ForEach-Object code) -contains $ErrorCode) "$What error code $ErrorCode ($($Response.Body))"
}

function Invoke-CfAs($User, [string] $Method, [string] $Url, [string] $Body = $null) {
    if ($null -eq $User) { return Invoke-Api $Method $Url $Body }
    Invoke-Api $Method $Url $Body @{ Authorization = "Bearer $($User.Token)" } -NoAuth
}

function Get-Setting([string] $Key, $User = $null, [string] $BaseUrl = $ConfigUrl) {
    $r = Invoke-CfAs $User GET "$BaseUrl/api/v1/settings/effective"
    Assert-Equal 200 $r.Code "effective settings ($($r.Body))"
    @($r.Json.data.settings | Where-Object key -eq $Key)[0]
}

function Set-Setting([string] $Key, [string] $Scope, $Value, $RowVersion = $null, $User = $null, [string] $OrganizationId = $null) {
    $body = @{ scope = $Scope; value = $Value }
    if ($null -ne $RowVersion) { $body.rowVersion = $RowVersion }
    if ($OrganizationId) { $body.organizationId = $OrganizationId }
    Invoke-CfAs $User PUT "$settingsApi/$Key" ($body | ConvertTo-Json -Compress -Depth 5)
}

function Reset-Setting([string] $Key, [string] $Scope, $User = $null) { Invoke-CfAs $User DELETE "$settingsApi/$Key`?scope=$Scope" }

# Puts a level back to "no value" (tests must be repeatable on the same database).
function Clear-Setting([string] $Key) { foreach ($scope in 'Organization', 'Global') { Reset-Setting $Key $scope | Out-Null } }

function New-CfUser([string] $Name, [string[]] $Permissions) {
    $username = "rt.$cfTag.$Name"
    $r = Invoke-Api POST "$UserAdminUrl/api/v1/users" (@{ username = $username; email = "$username@rt.nexora.local"; firstName = 'RT'; lastName = $Name; organizationIds = @($cf.Company); defaultOrganizationId = $cf.Company } | ConvertTo-Json -Compress)
    Assert-Equal 201 $r.Code "create $username ($($r.Body))"
    $id = $r.Json.data.id
    Wait-Until { (Get-SqlScalar "select identity_status from useradmin.users where id = '$id';" 'nexora_useradmin') -eq 'Provisioned' } 30 "provisioning of $username"
    $role = (Invoke-Api POST "$UserAdminUrl/api/v1/roles" (@{ code = "RT_CF_$($cfTag)_$Name".ToUpper(); name = "RT config $cfTag $Name" } | ConvertTo-Json -Compress)).Json.data
    Assert-Equal 200 (Invoke-Api PUT "$UserAdminUrl/api/v1/roles/$($role.id)/permissions" (@{ permissionKeys = @($Permissions); rowVersion = $role.rowVersion } | ConvertTo-Json -Compress)).Code "permissions of $Name"
    Assert-Equal 200 (Invoke-Api PUT "$UserAdminUrl/api/v1/users/$id/roles" (@{ organizationId = $cf.Company; roleIds = @($role.id) } | ConvertTo-Json -Compress)).Code "role of $Name"
    $password = New-PolicyPassword
    Invoke-Sql "update identity.user_credentials set password_hash = '$(New-PasswordHashV3 $password)', must_change_password = false where user_id = '$id';" -Database 'nexora_identity' | Out-Null
    $login = Invoke-Login $username $password
    Assert-Equal 200 $login.Code "login of $username"
    [pscustomobject]@{ Id = $id; Username = $username; Token = $login.Json.data.accessToken }
}

function Get-CfAudit([string] $Action, [string] $Key) {
    [int](Get-SqlScalar "select count(*) from audit.audit_records where action = '$Action' and entity_id = '$Key' and correlation_id like 'rt-cf-$cfTag%';" 'nexora_audit')
}

function Send-ConfigEvent([string] $Type, [hashtable] $Payload) {
    $msg = $script:CfTemplate | ConvertTo-Json -Depth 10 | ConvertFrom-Json
    $full = "Nexora.Contracts.IntegrationEvents.$Type"
    $msg.properties | Add-Member -NotePropertyName type -NotePropertyValue $full -Force
    $Payload.eventId = [guid]::NewGuid().ToString(); $Payload.occurredAt = (Get-Date).ToUniversalTime().ToString('o')
    Send-ToEventQueue $msg ([guid]::NewGuid().ToString()) ($Payload | ConvertTo-Json -Compress -Depth 6) "nexora-config.$full"
}

function Invoke-SettingsProbe($User) {
    $tokenFile = Join-Path $TestRunDir 'token.txt'
    $redisFile = Join-Path $TestRunDir 'redis.txt'
    [IO.File]::WriteAllText($tokenFile, $User.Token)
    [IO.File]::WriteAllText($redisFile, "127.0.0.1:$NexoraRedisPort,password=$(Get-NexoraCredential 'RedisPassword'),abortConnect=false")
    try {
        $prev = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
        $out = dotnet run --no-build --project (Join-Path $PSScriptRoot 'GrpcProbe') -- settings $tokenFile $cf.Company $cf.Holdings $redisFile 2>&1 | Out-String
        $ErrorActionPreference = $prev
    }
    finally { Remove-Item $redisFile -Force -ErrorAction SilentlyContinue }
    $lines = @{}; foreach ($l in ($out -split "`r?`n")) { if ($l -match '^([a-z-]+(:[a-z0-9.-]+)?)=(.*)$') { $lines[$Matches[1]] = $Matches[3] } }
    return $lines
}

Write-Host "`n[CF] Configuration service" -ForegroundColor Cyan

Invoke-TestCase 'CF-01' 'Startup: migration, own catalogue (5 definitions, owner nexora-config) and permission catalogue registered; seeds as specified' {
    $cf.Company = Get-SqlScalar "select id from useradmin.organization_units where code = 'NEXORA-TRADING';" 'nexora_useradmin'
    $cf.Holdings = Get-SqlScalar "select id from useradmin.organization_units where code = 'NEXORA-HOLDINGS';" 'nexora_useradmin'
    Assert-True ((Get-CfScalar 'select string_agg(migration_id, '','') from __ef_migrations_history;') -match 'InitialCreate') 'InitialCreate migration'
    Wait-Until { (Get-CfScalar "select count(*) from config.setting_definitions where owner_service = 'nexora-config' and active;") -eq '5' } 60 'five own definitions'
    $rows = (Invoke-Sql "select key||'|'||data_type||'|'||default_value::text||'|'||allow_global||'|'||allow_organization from config.setting_definitions where owner_service = 'nexora-config' order by key;" -Scalar -Database $cfDb | ForEach-Object { "$_".Trim() }) -join ';'
    Assert-Equal 'general.date-format|Enum|"dd/MM/yyyy"|true|true;general.time-zone|String|"UTC"|true|true;numbering.journal.format|NumberingFormat|"JV-{FY}-{SEQ:6}"|false|true;numbering.voucher.format|NumberingFormat|"{TYPE}-{FY}-{SEQ:6}"|false|true;security.login-history-retention-days|Integer|365|true|false' $rows 'seed definitions (PostgreSQL 18 prints concatenated booleans as true/false)'
    Wait-Until { (Get-SqlScalar "select count(*) from useradmin.permissions where owner_service = 'nexora-config' and active;" 'nexora_useradmin') -eq '4' } 60 'config.* permissions registered in User Administration (incl. config.setting.export)'
    foreach ($key in 'general.date-format', 'general.time-zone', 'numbering.journal.format', 'numbering.voucher.format', 'security.login-history-retention-days') { Clear-Setting $key }
}

Invoke-TestCase 'CF-02' 'Effective values through the gateway: every active key with source Default, the default value and a numbering preview' {
    $r = Invoke-Api GET "$GatewayUrl/api/v1/settings/effective"
    Assert-Equal 200 $r.Code "effective through the gateway ($($r.Body))"
    Assert-Equal "$($cf.Company)" "$($r.Json.data.organizationId)" 'organisation of the token'
    $journal = @($r.Json.data.settings | Where-Object key -eq 'numbering.journal.format')[0]
    Assert-Equal 'Default|JV-{FY}-{SEQ:6}|JV-2026-000001' "$($journal.source)|$($journal.effectiveValue)|$($journal.preview)" 'journal format: default, value and preview'
    Assert-Equal 'numbering' $journal.module 'module from the key'
    Assert-Equal 365 (@($r.Json.data.settings | Where-Object key -eq 'security.login-history-retention-days')[0].effectiveValue) 'retention default'
    Assert-CfError (Invoke-Api GET "$settingsApi/effective?organizationId=$($cf.Holdings)") 403 'FORBIDDEN' 'another organisation than the active one'
}

Invoke-TestCase 'CF-03' 'Resolution organisation -> global -> default with the right source; reset falls back a level; changes audited with previous/new and SettingChangedV1 published' {
    $exchange = 'Nexora.Contracts.IntegrationEvents.Configuration.SettingChangedV1'
    Invoke-Mq PUT "/exchanges/nexora/$(ConvertTo-UriPart $exchange)" @{ type = 'fanout'; durable = $true; auto_delete = $false } | Out-Null
    New-CaptureQueue 'rt-capture-setting' $exchange
    New-CaptureQueue 'rt-capture-cf-audit' $AuditExchange
    $h = @{ 'X-Correlation-ID' = "rt-cf-$cfTag-03" }
    $g = Invoke-Api PUT "$settingsApi/general.date-format" (@{ scope = 'Global'; value = 'yyyy-MM-dd' } | ConvertTo-Json -Compress) $h
    Assert-Equal 200 $g.Code "set global ($($g.Body))"
    Assert-Equal 'Global|yyyy-MM-dd' "$($g.Json.data.source)|$($g.Json.data.effectiveValue)" 'global value effective'
    $o = Invoke-Api PUT "$settingsApi/general.date-format" (@{ scope = 'Organization'; value = 'MM/dd/yyyy' } | ConvertTo-Json -Compress) $h
    Assert-Equal 'Organization|MM/dd/yyyy|yyyy-MM-dd' "$($o.Json.data.source)|$($o.Json.data.effectiveValue)|$($o.Json.data.global.value)" 'organisation value wins, global kept'
    Assert-Equal 'Global|yyyy-MM-dd' (@(Reset-Setting 'general.date-format' 'Organization') | ForEach-Object { "$($_.Json.data.source)|$($_.Json.data.effectiveValue)" }) 'reset organisation -> global'
    Assert-Equal 'Default|dd/MM/yyyy' (@(Reset-Setting 'general.date-format' 'Global') | ForEach-Object { "$($_.Json.data.source)|$($_.Json.data.effectiveValue)" }) 'reset global -> default'
    Assert-Equal 404 (Reset-Setting 'general.date-format' 'Global').Code 'reset without a value -> 404'
    # Reading a capture queue consumes its messages, so they are collected across polls.
    $script:CfAudit = @(); $script:CfEvents = @()
    Wait-Until { $script:CfAudit += @(Get-CapturedMessages 'rt-capture-cf-audit'); @($script:CfAudit | Where-Object { $_.Text -like '*config.setting.changed*' -and $_.Text -like '*general.date-format*' }).Count -ge 2 } 30 'two change audit records published'
    Wait-Until { (Get-SqlScalar "select count(*) from audit.audit_records where action in ('config.setting.changed','config.setting.reset') and entity_id = 'general.date-format' and correlation_id = 'rt-cf-$cfTag-03';" 'nexora_audit') -eq '2' } 30 'changes audited'
    Assert-Equal 'Global|null|"yyyy-MM-dd"' (Get-SqlScalar "select (new_values->>'scope')||'|'||coalesce(previous_values->>'value','null')||'|'||(new_values->'value')::text from audit.audit_records where action = 'config.setting.changed' and entity_id = 'general.date-format' and correlation_id = 'rt-cf-$cfTag-03' and new_values->>'scope' = 'Global';" 'nexora_audit') 'audit: scope, previous and new value'
    $script:CfTemplate = $script:CfAudit | Select-Object -First 1   # Wolverine envelope template for crafted events (CF-08, CF-09)
    Remove-CaptureQueue 'rt-capture-cf-audit'
    Wait-Until { $script:CfEvents += @(Get-CapturedMessages 'rt-capture-setting'); @($script:CfEvents | Where-Object { $_.Text -like '*general.date-format*' }).Count -ge 4 } 20 'SettingChangedV1 for each of the four changes'
    Remove-CaptureQueue 'rt-capture-setting'
}

Invoke-TestCase 'CF-04' 'Validation: numbering format grammar, enum, range, IANA time zone, allowed scope per setting, unknown key and scope' {
    $cases = @(
        @{ K = 'numbering.journal.format'; S = 'Organization'; V = 'JV-{FY}'; C = 'setting.value_invalid'; W = 'numbering format without {SEQ}' },
        @{ K = 'numbering.journal.format'; S = 'Organization'; V = 'JV-{XX}-{SEQ:6}'; C = 'setting.value_invalid'; W = 'unknown token' },
        @{ K = 'numbering.journal.format'; S = 'Organization'; V = 'JV-{SEQ:2}'; C = 'setting.value_invalid'; W = '{SEQ:n} with n < 3' },
        @{ K = 'numbering.journal.format'; S = 'Organization'; V = 'JV {SEQ:6}'; C = 'setting.value_invalid'; W = 'space in a literal' },
        @{ K = 'numbering.journal.format'; S = 'Organization'; V = '{SEQ:4}-{SEQ:4}'; C = 'setting.value_invalid'; W = 'two {SEQ} tokens' },
        @{ K = 'general.date-format'; S = 'Global'; V = 'dd.MM.yyyy'; C = 'setting.value_invalid'; W = 'enum value not listed' },
        @{ K = 'security.login-history-retention-days'; S = 'Global'; V = 10; C = 'setting.value_invalid'; W = 'integer below the minimum' },
        @{ K = 'general.time-zone'; S = 'Global'; V = 'Mars/Olympus'; C = 'setting.value_invalid'; W = 'unknown time zone' },
        @{ K = 'numbering.journal.format'; S = 'Global'; V = 'JV-{SEQ:6}'; C = 'setting.scope_not_allowed'; W = 'numbering at global level' },
        @{ K = 'security.login-history-retention-days'; S = 'Organization'; V = 400; C = 'setting.scope_not_allowed'; W = 'retention per organisation' },
        @{ K = 'general.date-format'; S = 'Branch'; V = 'dd/MM/yyyy'; C = 'setting.scope_invalid'; W = 'unknown scope' })
    foreach ($c in $cases) { Assert-CfError (Set-Setting $c.K $c.S $c.V) 400 $c.C $c.W }
    Assert-Equal 404 (Set-Setting 'no.such-key' 'Global' 'x').Code 'unknown key'
    $ok = Set-Setting 'numbering.journal.format' 'Organization' 'JV/{BRANCH}/{YYYY}{MM}-{SEQ:5}'
    Assert-Equal "200|JV/HQ/202601-00001" "$($ok.Code)|$($ok.Json.data.preview)" 'a valid format is stored with its preview'
    Assert-Equal 200 (Set-Setting 'general.time-zone' 'Global' 'Asia/Dubai').Code 'a valid IANA time zone'
    Clear-Setting 'numbering.journal.format'; Clear-Setting 'general.time-zone'
}

Invoke-TestCase 'CF-05' 'Permissions per level: configure without configure-global changes organisation values only (global -> 403 audited); view only -> 403; the level decides, not the endpoint' {
    $cf.Org = New-CfUser 'org' @('config.setting.view', 'config.setting.configure')
    $cf.Viewer = New-CfUser 'view' @('config.setting.view')
    $o = Set-Setting 'general.date-format' 'Organization' 'yyyy-MM-dd' -User $cf.Org
    Assert-Equal 200 $o.Code "organisation value with config.setting.configure ($($o.Body))"
    Assert-CfError (Set-Setting 'general.date-format' 'Global' 'yyyy-MM-dd' -User $cf.Org) 403 'FORBIDDEN' 'global value without config.setting.configure-global'
    Wait-Until { (Get-SqlScalar "select count(*) from audit.audit_records where action = 'authz.permission.denied' and user_id = '$($cf.Org.Id)' and entity_id = 'config.setting.configure-global';" 'nexora_audit') -eq '1' } 30 'denial audited once'
    Assert-CfError (Set-Setting 'general.date-format' 'Organization' 'dd/MM/yyyy' -User $cf.Viewer) 403 'FORBIDDEN' 'view only'
    Assert-Equal 200 (Invoke-CfAs $cf.Viewer GET "$settingsApi/effective").Code 'view only can read'
    Assert-CfError (Set-Setting 'general.date-format' 'Organization' 'dd/MM/yyyy' -OrganizationId $cf.Holdings) 403 'FORBIDDEN' 'organisation other than the active one'
    Clear-Setting 'general.date-format'
}

Invoke-TestCase 'CF-06' 'Optimistic concurrency: replacing a value needs its row version; a stale row version -> 409 concurrency_conflict' {
    $first = Set-Setting 'general.time-zone' 'Organization' 'Asia/Dubai'
    Assert-Equal 200 $first.Code "first value ($($first.Body))"
    $version = $first.Json.data.organization.rowVersion
    Assert-CfError (Set-Setting 'general.time-zone' 'Organization' 'Europe/London') 409 'concurrency_conflict' 'replace without row version'
    $second = Set-Setting 'general.time-zone' 'Organization' 'Europe/London' $version
    Assert-Equal 'Europe/London' "$($second.Json.data.effectiveValue)" 'replaced with the current row version'
    Assert-CfError (Set-Setting 'general.time-zone' 'Organization' 'Asia/Tokyo' $version) 409 'concurrency_conflict' 'stale row version'
    Clear-Setting 'general.time-zone'
}

Invoke-TestCase 'CF-07' 'gRPC GetSettings / GetSettingLayer and ISettingsProvider: same effective values; a change evicts nexora:cfg:{org} and is visible on the next read; other organisation -> PermissionDenied; anonymous -> Unauthenticated' {
    Update-TestToken
    $admin = [pscustomobject]@{ Token = $script:Token }
    Assert-Equal 200 (Set-Setting 'general.date-format' 'Organization' 'yyyy-MM-dd').Code 'organisation value'
    $lines = Invoke-SettingsProbe $admin
    Assert-Equal 'Organization:"yyyy-MM-dd"' $lines['grpc:general.date-format'] 'gRPC effective value and source'
    Assert-Equal 'Default:"UTC"' $lines['grpc:general.time-zone'] 'gRPC default'
    Assert-Equal 'PermissionDenied' $lines['grpc-other-org'] 'another organisation'
    Assert-Equal 'Unauthenticated' $lines['grpc-anonymous'] 'no token'
    Assert-Equal "OK:$(Get-CfScalar 'select count(*) from config.setting_definitions where active;')" $lines['layer-global'] 'global layer has every active definition'
    Assert-Equal 'Organization:"yyyy-MM-dd"' $lines['provider:general.date-format'] 'ISettingsProvider: organisation value'
    Assert-Equal 'Default:365' $lines['provider:security.login-history-retention-days'] 'ISettingsProvider: default'
    Assert-Equal '1' (Invoke-Redis @('EXISTS', "nexora:cfg:$($cf.Company)")) 'organisation layer cached in Redis'
    Assert-Equal '1' (Invoke-Redis @('EXISTS', 'nexora:cfg:global')) 'global layer cached in Redis'
    $current = (Get-Setting 'general.date-format').organization.rowVersion
    Assert-Equal 200 (Set-Setting 'general.date-format' 'Organization' 'MM/dd/yyyy' $current).Code 'change the organisation value'
    Assert-Equal '0' (Invoke-Redis @('EXISTS', "nexora:cfg:$($cf.Company)")) 'organisation layer evicted after the change'
    Assert-Equal 'Organization:"MM/dd/yyyy"' (Invoke-SettingsProbe $admin)['provider:general.date-format'] 'ISettingsProvider sees the change on the next read'
    Assert-Equal 200 (Set-Setting 'general.time-zone' 'Global' 'Asia/Dubai').Code 'global value'
    Assert-Equal '0' (Invoke-Redis @('EXISTS', 'nexora:cfg:global')) 'global layer evicted after a global change'
    Assert-Equal 'Global:"Asia/Dubai"' (Invoke-SettingsProbe $admin)['provider:general.time-zone'] 'ISettingsProvider sees the global change'
    Clear-Setting 'general.date-format'; Clear-Setting 'general.time-zone'
}

Invoke-TestCase 'CF-08' 'Catalogue of another service: valid definition added; sensitive, foreign-owned and invalid ones rejected (logged); unchanged hash ignored; missing definition inactive with its values kept' {
    $service = "rt-svc-$cfTag"; $key = "rt$cfTag.page-size"; $secret = "rt$cfTag.api-secret"; $bad = "rt$cfTag.bad-default"
    $defs = @(
        @{ key = $key; dataType = 'Integer'; defaultValueJson = '20'; validationJson = '{"min":5,"max":200}'; allowGlobal = $true; allowOrganization = $true; description = 'RT page size'; isSensitive = $false },
        @{ key = $secret; dataType = 'String'; defaultValueJson = '"x"'; validationJson = $null; allowGlobal = $true; allowOrganization = $false; description = 'RT secret'; isSensitive = $true },
        @{ key = 'general.date-format'; dataType = 'String'; defaultValueJson = '"x"'; validationJson = $null; allowGlobal = $true; allowOrganization = $true; description = 'Takeover attempt'; isSensitive = $false },
        @{ key = $bad; dataType = 'Integer'; defaultValueJson = '1'; validationJson = '{"min":5}'; allowGlobal = $true; allowOrganization = $true; description = 'RT invalid default'; isSensitive = $false })
    $hash = [guid]::NewGuid().ToString('N') + [guid]::NewGuid().ToString('N')
    Send-ConfigEvent 'Configuration.SettingCatalogRegisteredV1' @{ serviceName = $service; catalogHash = $hash; definitions = $defs }
    Wait-Until { (Get-CfScalar "select count(*) from config.setting_definitions where owner_service = '$service';") -eq '1' } 30 'one definition registered'
    Assert-Equal "$key|rt$cfTag|true" (Get-CfScalar "select key||'|'||module||'|'||active from config.setting_definitions where owner_service = '$service';") 'only the valid definition (module from the key)'
    Assert-Equal '0' (Get-CfScalar "select count(*) from config.setting_definitions where key in ('$secret', '$bad');") 'sensitive and invalid definitions rejected'
    Assert-Equal 'nexora-config|Enum' (Get-CfScalar "select owner_service||'|'||data_type from config.setting_definitions where key = 'general.date-format';") 'a key owned by another service is not taken over'
    Assert-True (@(Get-ServiceLog 'config' | Select-String -SimpleMatch $secret | Select-String -SimpleMatch 'sensitive').Count -ge 1) 'sensitive definition logged as rejected'
    Assert-Equal 200 (Set-Setting $key 'Global' 50).Code 'value for the new setting'
    $first = Get-CfScalar "select registered_at from config.setting_catalog_registrations where service_name = '$service';"
    Send-ConfigEvent 'Configuration.SettingCatalogRegisteredV1' @{ serviceName = $service; catalogHash = $hash; definitions = @($defs[0]) }
    Start-Sleep -Seconds 3
    Assert-Equal $first (Get-CfScalar "select registered_at from config.setting_catalog_registrations where service_name = '$service';") 'unchanged hash ignored (S5-Q4)'
    Send-ConfigEvent 'Configuration.SettingCatalogRegisteredV1' @{ serviceName = $service; catalogHash = ([guid]::NewGuid().ToString('N') * 2); definitions = @() }
    Wait-Until { (Get-CfScalar "select active from config.setting_definitions where key = '$key';") -eq 'f' } 30 'missing definition becomes inactive'
    Assert-Equal '1' (Get-CfScalar "select count(*) from config.setting_values v join config.setting_definitions d on d.id = v.definition_id where d.key = '$key';") 'its value is kept'
    Assert-True ($null -eq (Get-Setting $key)) 'an inactive definition is not served'
}

Invoke-TestCase 'CF-09' 'Organisation status: values of an organisation reported inactive (OrganizationStatusChangedV1) are kept but not served; reactivated -> served again' {
    Assert-Equal 200 (Set-Setting 'general.date-format' 'Organization' 'yyyy-MM-dd').Code 'organisation value'
    Send-ConfigEvent 'Organizations.OrganizationStatusChangedV1' @{ unitId = $cf.Company; status = 'Inactive' }
    Wait-Until { (Get-CfScalar "select active from config.organization_states where organization_id = '$($cf.Company)';") -eq 'f' } 30 'status recorded'
    Assert-Equal 'Default' (Get-Setting 'general.date-format').source 'organisation value not served while inactive'
    Send-ConfigEvent 'Organizations.OrganizationStatusChangedV1' @{ unitId = $cf.Company; status = 'Active' }
    Wait-Until { (Get-CfScalar "select active from config.organization_states where organization_id = '$($cf.Company)';") -eq 't' } 30 'reactivation recorded'
    Assert-Equal 'Organization' (Get-Setting 'general.date-format').source 'served again'
    Clear-Setting 'general.date-format'
}
