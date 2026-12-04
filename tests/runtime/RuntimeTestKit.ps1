<#
.SYNOPSIS
    Helpers for the NEXORA runtime (live-stack) test suites. Dot-sourced by Invoke-RuntimeTests.ps1.

.DESCRIPTION
    These are runtime/integration checks against the running local stack (PostgreSQL, the NEXORA RabbitMQ
    node, Garnet, Sample service, gateway). They are not unit tests (CLAUDE.md forbids unit tests at this stage).

    Author: admin@nexroa.com
    Copyright: (c) 2026 NEXORA
#>

. (Join-Path $PSScriptRoot '..\..\tools\local-dev\common.ps1')
Set-StrictMode -Off   # tests probe optional JSON properties (common.ps1 enables strict mode)
$ErrorActionPreference = 'Stop'

$script:SampleUrl      = 'http://localhost:7101'
$script:AuditUrl       = 'http://localhost:7131'
$script:UserAdminUrl   = 'http://localhost:7121'
$script:ConfigUrl      = 'http://localhost:7141'
$script:AcctCfgUrl     = 'http://localhost:7151'
$script:EngineUrl      = 'http://localhost:7161'
$script:WorkflowUrl    = 'http://localhost:7171'
$script:ReportingUrl   = 'http://localhost:7181'
$script:AuditExchange  = 'Nexora.Contracts.IntegrationEvents.Audit.AuditRecordedV1'
$script:AuditQueue     = "nexora-audit.$script:AuditExchange"
$script:GatewayUrl     = "http://localhost:$NexoraGatewayPort"
$script:EventExchange  = 'Nexora.Contracts.IntegrationEvents.Sample.SampleItemCreatedV1'
$script:EventQueue     = "nexora-sample.$script:EventExchange"
$script:Psql           = 'C:\Program Files\PostgreSQL\18\bin\psql.exe'
$script:TestRunDir     = Join-Path $env:TEMP 'nexora-runtime-tests'
# Phase 3 C7: Notification service; emails of a run go to its Pickup folder (Development transport).
$script:NotificationUrl        = 'http://localhost:7191'
$script:NotificationProject    = Join-Path $NexoraApiRoot 'src\Services\Notification\Nexora.Notification.Api'
$script:NotificationPickupDir  = Join-Path $script:TestRunDir 'mail-pickup'

# Phase 3 C9: Document service; files of a run go to its own storage folder.
$script:DocumentUrl            = 'http://localhost:7201'
$script:DocumentProject        = Join-Path $NexoraApiRoot 'src\Services\Document\Nexora.Document.Api'
$script:DocumentStorageDir     = Join-Path $script:TestRunDir 'documents'

<#
.SYNOPSIS
    Start settings of the Document service in tests: the run's storage folder, the Development scanner, 1 s scan polling
    and 1 s message retries.
#>
function Get-DocumentTestSettings {
    @{
        ASPNETCORE_ENVIRONMENT                    = 'Development'
        Messaging__ScheduledRetryDelaysSeconds__0 = '1'
        Messaging__ScheduledRetryDelaysSeconds__1 = '1'
        Messaging__ScheduledRetryDelaysSeconds__2 = '1'
        Messaging__ScheduledRetryDelaysSeconds__3 = '1'
        Documents__Storage__Root                  = $script:DocumentStorageDir
        Documents__ScanPollSeconds                = '1'
    }
}

<#
.SYNOPSIS
    Start settings of the Notification service in tests: Pickup folder of the run, 1 s message retries, short email
    poll / retry delays and contacts poll. -Smtp points the transport at a closed local port (NT-15 delivery failure).
#>
function Get-NotificationTestSettings([switch] $Smtp, [int] $SmtpPort = 2) {
    $settings = @{
        ASPNETCORE_ENVIRONMENT                         = 'Development'
        # Retries 1 / 3 / 10 / 30 s: long enough for NT-17's User Administration restart, short for the rest.
        Messaging__ScheduledRetryDelaysSeconds__0      = '1'
        Messaging__ScheduledRetryDelaysSeconds__1      = '3'
        Messaging__ScheduledRetryDelaysSeconds__2      = '10'
        Messaging__ScheduledRetryDelaysSeconds__3      = '30'
        Notification__Email__PickupDirectory           = $script:NotificationPickupDir
        Notification__Email__PollSeconds               = '1'
        Notification__Email__RetryDelaysSeconds__0     = '2'
        Notification__Email__RetryDelaysSeconds__1     = '2'
        Notification__Email__RetryDelaysSeconds__2     = '2'
        Notification__ContactSyncPollSeconds           = '2'
    }
    if ($Smtp) {
        $settings['Notification__Email__Mode'] = 'Smtp'
        $settings['Notification__Email__Host'] = '127.0.0.1'
        $settings['Notification__Email__Port'] = "$SmtpPort"
        $settings['Notification__Email__Security'] = 'None'
        $settings['Notification__Email__TimeoutSeconds'] = '3'
    }
    return $settings
}
$script:Results        = New-Object System.Collections.Generic.List[object]
$script:Token          = $null
$script:TokenIssuedAt  = $null
$script:AdminUserId    = $null
$script:IdentityUrl    = 'http://localhost:7111'
$script:FrontendOrigin = 'http://localhost:7001'
$script:RefreshCookie  = '__Secure-nexora_rt'
$script:TokenRenewMinutes = 10   # access tokens live 15 minutes; a full run is longer

# ---- Test framework ---------------------------------------------------------------------------
function Invoke-TestCase([string] $Id, [string] $Name, [scriptblock] $Body) {
    $sw = [Diagnostics.Stopwatch]::StartNew()
    try {
        Update-TestToken
        & $Body
        $script:Results.Add([pscustomobject]@{ Id = $Id; Name = $Name; Result = 'PASS'; Seconds = [math]::Round($sw.Elapsed.TotalSeconds, 1); Detail = '' })
        Write-Host ("  PASS  {0,-6} {1}" -f $Id, $Name) -ForegroundColor Green
    }
    catch {
        $detail = $_.Exception.Message
        $script:Results.Add([pscustomobject]@{ Id = $Id; Name = $Name; Result = 'FAIL'; Seconds = [math]::Round($sw.Elapsed.TotalSeconds, 1); Detail = $detail })
        Write-Host ("  FAIL  {0,-6} {1}`n        {2}" -f $Id, $Name, $detail) -ForegroundColor Red
    }
}

function Assert-True([bool] $Condition, [string] $Message) { if (-not $Condition) { throw "Assertion failed: $Message" } }
function Assert-Equal($Expected, $Actual, [string] $Message) {
    if ("$Expected" -ne "$Actual") { throw "Assertion failed: $Message (expected '$Expected', got '$Actual')" }
}

function Wait-Until([scriptblock] $Condition, [int] $TimeoutSeconds = 60, [string] $What = 'condition') {
    $deadline = (Get-Date).AddSeconds($TimeoutSeconds)
    while ((Get-Date) -lt $deadline) {
        if (& $Condition) { return }
        Start-Sleep -Milliseconds 750
    }
    throw "Timed out after $TimeoutSeconds s waiting for $What"
}

# ---- HTTP (curl.exe: reliable status/body handling on Windows PowerShell 5.1) -----------------
function Invoke-Api([string] $Method, [string] $Url, [string] $Body = $null, [hashtable] $Headers = $null, [switch] $NoAuth) {
    $curlArgs = @('-s', '-i', '-X', $Method)
    if (-not $NoAuth) { $curlArgs += @('-H', "Authorization: Bearer $script:Token") }
    if ($Headers) { foreach ($k in $Headers.Keys) { $curlArgs += @('-H', "${k}: $($Headers[$k])") } }
    if ($Body) {
        $tmp = Join-Path $script:TestRunDir ("body-{0}.json" -f [guid]::NewGuid().ToString('N'))
        [IO.File]::WriteAllText($tmp, $Body)
        $curlArgs += @('-H', 'Content-Type: application/json', '--data-binary', "@$tmp")
    }
    $sw = [Diagnostics.Stopwatch]::StartNew()
    $raw = (& curl.exe @curlArgs $Url) -join "`n"
    $elapsed = $sw.ElapsedMilliseconds
    if ($Body) { Remove-Item $tmp -ErrorAction SilentlyContinue }
    $parts = $raw -split "`n`r?`n", 2
    $head = $parts[0]
    $content = if ($parts.Count -gt 1) { $parts[1].Trim() } else { '' }
    $json = $null
    if ($content.StartsWith('{')) { try { $json = $content | ConvertFrom-Json } catch { $json = $null } }
    [pscustomobject]@{
        Code    = $(if ($head -match 'HTTP/\S+\s+(\d+)') { [int]$Matches[1] } else { 0 })
        Corr    = $(if ($head -match '(?im)^X-Correlation-ID:\s*(\S+)') { $Matches[1] } else { $null })
        Head    = $head
        Body    = $content
        Json    = $json
        Ms      = $elapsed
    }
}

# ---- Identity: login, tokens, refresh cookie (IdentityAndAuthentication.md) ---------------------
# Passwords and refresh-token values are only held in variables; they are never printed.

# Value of the refresh cookie set by a response: the token, '' when the response clears it, $null when not set.
function Get-RefreshCookie($Response) {
    if ($Response.Head -match "(?im)^Set-Cookie:\s*$([regex]::Escape($script:RefreshCookie))=([^;\r\n]*)") { return $Matches[1] }
    return $null
}

function Get-SetCookieLine($Response) {
    ($Response.Head -split "`n" | Where-Object { $_ -match "^Set-Cookie:\s*$([regex]::Escape($script:RefreshCookie))=" } | Select-Object -First 1)
}

function Invoke-Login([string] $Username, [string] $Password, [string] $BaseUrl = $script:IdentityUrl, [hashtable] $Headers = $null) {
    $r = Invoke-Api POST "$BaseUrl/api/auth/login" (@{ username = $Username; password = $Password } | ConvertTo-Json -Compress) $Headers -NoAuth
    $r | Add-Member -NotePropertyName Cookie -NotePropertyValue (Get-RefreshCookie $r) -PassThru
}

# POST /api/auth/{refresh|logout} with the refresh cookie, the CSRF header and the frontend origin (each optional).
function Invoke-CookieCall([string] $Action, [string] $Cookie, [string] $BaseUrl = $script:IdentityUrl, [switch] $NoCsrf, [string] $Origin = $script:FrontendOrigin) {
    $h = @{}
    if (-not $NoCsrf) { $h['X-NEXORA-CSRF'] = '1' }
    if ($Origin) { $h['Origin'] = $Origin }
    if ($Cookie) { $h['Cookie'] = "$($script:RefreshCookie)=$Cookie" }
    $r = Invoke-Api POST "$BaseUrl/api/auth/$Action" $null $h -NoAuth
    $r | Add-Member -NotePropertyName Cookie -NotePropertyValue (Get-RefreshCookie $r) -PassThru
}

# Decodes part 0 (header) or 1 (payload) of a JWT.
function ConvertFrom-Jwt([string] $Jwt, [int] $Part) {
    $s = $Jwt.Split('.')[$Part].Replace('-', '+').Replace('_', '/')
    switch ($s.Length % 4) { 2 { $s += '==' } 3 { $s += '=' } }
    [Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($s)) | ConvertFrom-Json
}

# PasswordHasher V3 format: 0x01 | PRF (2 = HMACSHA512) | iterations | salt length | salt | 256-bit subkey, big-endian.
function New-PasswordHashV3([string] $Password, [int] $Iterations = 210000) {
    $salt = New-Object byte[] 16
    [Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($salt)
    $kdf = New-Object Security.Cryptography.Rfc2898DeriveBytes($Password, $salt, $Iterations, [Security.Cryptography.HashAlgorithmName]::SHA512)
    $subkey = $kdf.GetBytes(32)
    $bytes = New-Object byte[] 61
    $bytes[0] = 1
    $offset = 1
    foreach ($n in 2, $Iterations, 16) {
        $be = [BitConverter]::GetBytes([uint32]$n); [Array]::Reverse($be)
        [Array]::Copy($be, 0, $bytes, $offset, 4); $offset += 4
    }
    [Array]::Copy($salt, 0, $bytes, 13, 16)
    [Array]::Copy($subkey, 0, $bytes, 29, 32)
    return [Convert]::ToBase64String($bytes)
}

# A random password that satisfies the policy (length, character classes, no username).
function New-PolicyPassword { do { $p = (New-NexoraPassword 20) + 'aZ7!' } while ($p -match 'admin|rt\.'); return $p }

function Set-TestToken([string] $AccessToken) {
    $script:Token = $AccessToken
    $script:TokenIssuedAt = Get-Date
    $script:AdminUserId = (ConvertFrom-Jwt $AccessToken 1).sub
}

<#
  Signs the runner in as the bootstrap administrator through the Identity Service. The first run on a fresh
  database performs the forced password change (temporary password IdentityBootstrapAdminPassword from
  configure-secrets.ps1) and keeps the new password in credentials.json as BootstrapAdminPassword.
#>
function Connect-TestAdmin {
    Wait-Until { (Get-SqlScalar "select count(*) from identity.identity_users where username = 'admin';" 'nexora_identity') -eq '1' } 120 'bootstrap admin provisioned in Identity'
    $stored = Get-NexoraCredential 'BootstrapAdminPassword'
    if ($stored) {
        $r = Invoke-Login 'admin' $stored
        if ($r.Code -eq 200) { Set-TestToken $r.Json.data.accessToken; return }
    }
    $initial = Get-NexoraCredential 'IdentityBootstrapAdminPassword'
    $r = Invoke-Login 'admin' $initial
    if ($r.Code -ne 403 -or $r.Json.errors[0].code -ne 'PASSWORD_CHANGE_REQUIRED') { throw "Bootstrap admin login failed: $($r.Code) $($r.Json.errors[0].code)" }
    $new = New-PolicyPassword
    $body = @{ username = 'admin'; currentPassword = $initial; newPassword = $new; confirmPassword = $new } | ConvertTo-Json -Compress
    $c = Invoke-Api POST "$script:IdentityUrl/api/auth/change-password" $body -NoAuth
    if ($c.Code -ne 200) { throw "Forced password change of the bootstrap admin failed: $($c.Code) $($c.Json.errors[0].code)" }
    Set-NexoraCredential 'BootstrapAdminPassword' $new
    Set-TestToken $c.Json.data.accessToken
}

# Logs in again when the current token is older than $TokenRenewMinutes.
function Update-TestToken {
    if ($null -eq $script:TokenIssuedAt -or ((Get-Date) - $script:TokenIssuedAt).TotalMinutes -lt $script:TokenRenewMinutes) { return }
    $r = Invoke-Login 'admin' (Get-NexoraCredential 'BootstrapAdminPassword')
    if ($r.Code -ne 200) { throw "Token renewal failed: $($r.Code) $($r.Json.errors[0].code)" }
    Set-TestToken $r.Json.data.accessToken
}

# Sample items belong to an organisation unit since Sprint 5 (DataAccessScopes.md §1.3); the tests use the seeded HQ
# branch of NEXORA-TRADING (the admin's organisation; the admin has no scope rows, so every unit is allowed).
function Get-SampleUnitId {
    if (-not $script:SampleUnitId) { $script:SampleUnitId = Get-SqlScalar "select id from useradmin.organization_units where code = 'HQ';" 'nexora_useradmin' }
    return $script:SampleUnitId
}

function New-SampleItemBody([string] $Name, [string] $UnitId = (Get-SampleUnitId)) { @{ name = $Name; organizationUnitId = $UnitId } | ConvertTo-Json -Compress }

function New-SampleItem([string] $Name, [string] $CorrelationId = $null, [string] $BaseUrl = $script:SampleUrl) {
    $headers = @{}
    if ($CorrelationId) { $headers['X-Correlation-ID'] = $CorrelationId }
    $r = Invoke-Api POST "$BaseUrl/api/v1/sample-items" (New-SampleItemBody $Name) $headers
    Assert-Equal 201 $r.Code "create '$Name' returned $($r.Body)"
    return $r.Json.data.id
}

function Get-ItemStatus([string] $ItemId) { Get-SqlScalar "select status from sample.sample_items where id = '$ItemId';" }

# ---- PostgreSQL ------------------------------------------------------------------------------
# -Database/-Role select another NEXORA database or login (the audit runtime role uses its own credential).
# -AllowFailure returns @{ Code; Output } instead of throwing, for tests that expect the database to refuse.
function Invoke-Sql([string] $Sql, [switch] $Scalar, [string] $Database = 'nexora_sample', [string] $Role = $NexoraDbRole, [switch] $AllowFailure) {
    $env:PGPASSWORD = switch ($Role) {
        $NexoraAuditAppRole { Get-NexoraCredential 'AuditAppPostgresPassword' }
        $NexoraEngineAppRole { Get-NexoraCredential 'EngineAppPostgresPassword' }
        default { Get-NexoraCredential 'PostgresPassword' }
    }
    try {
        $psqlArgs = @('-h', 'localhost', '-p', "$NexoraPostgresPort", '-U', $Role, '-d', $Database, '-X', '-q', '-v', 'ON_ERROR_STOP=1')
        if ($Scalar) { $psqlArgs += @('-t', '-A') }
        $prev = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
        $out = $Sql | & $script:Psql @psqlArgs 2>&1
        $code = $LASTEXITCODE; $ErrorActionPreference = $prev
        if ($AllowFailure) { return [pscustomobject]@{ Code = $code; Output = (($out | ForEach-Object { "$_" }) -join ' ') } }
        if ($code -ne 0) { throw "psql failed: $($out -join ' ')" }
        return $out
    }
    finally { Remove-Item Env:\PGPASSWORD -ErrorAction SilentlyContinue }
}

function Get-SqlScalar([string] $Sql, [string] $Database = 'nexora_sample') { ((Invoke-Sql $Sql -Scalar -Database $Database) | Out-String).Trim() }

# Temporarily breaks the consumer: the handler's processed-event insert fails, so every attempt throws.
function Set-ConsumerFailure([bool] $Enabled) {
    if ($Enabled) { Invoke-Sql 'REVOKE INSERT ON sample.processed_integration_events FROM nexora;' | Out-Null }
    else { Invoke-Sql 'GRANT INSERT ON sample.processed_integration_events TO nexora;' | Out-Null }
}

function Get-DeadLetterIdForItem([string] $ItemId) {
    Get-SqlScalar "select id from wolverine.wolverine_dead_letters where encode(body, 'escape') like '%$ItemId%' limit 1;"
}

function Get-EventIdForItem([string] $ItemId) {
    $body = Get-SqlScalar "select encode(body, 'escape') from wolverine.wolverine_incoming_envelopes where encode(body, 'escape') like '%$ItemId%' limit 1;"
    if ($body -match '"eventId":"([0-9a-f-]{36})"') { return $Matches[1] }
    return $null
}

function Get-ProcessedCount([string] $EventId) {
    [int](Get-SqlScalar "select count(*) from sample.processed_integration_events where event_id = '$EventId';")
}

# ---- Redis (NEXORA Garnet on 127.0.0.1:6379) ---------------------------------------------------------------------------
# Minimal RESP client for cache assertions (e.g. an evicted key is gone). Authenticates with the generated password from
# credentials.json, which is never printed. Returns the reply as a string (integer/bulk/simple) or $null.
function Invoke-Redis([string[]] $Command) {
    $client = New-Object System.Net.Sockets.TcpClient('127.0.0.1', $NexoraRedisPort)
    try {
        $stream = $client.GetStream()
        $reader = New-Object System.IO.StreamReader($stream, [Text.Encoding]::UTF8)
        $send = {
            param([string[]] $Parts)
            $sb = New-Object Text.StringBuilder
            [void]$sb.Append("*$($Parts.Count)`r`n")
            foreach ($p in $Parts) { [void]$sb.Append("`$$([Text.Encoding]::UTF8.GetByteCount($p))`r`n$p`r`n") }
            $bytes = [Text.Encoding]::UTF8.GetBytes($sb.ToString())
            $stream.Write($bytes, 0, $bytes.Length)
            $line = $reader.ReadLine()
            switch ($line[0]) {
                '+' { return $line.Substring(1) }
                ':' { return $line.Substring(1) }
                '-' { throw "Redis error: $($line.Substring(1))" }
                '$' { $len = [int]$line.Substring(1); if ($len -lt 0) { return $null }; if ($len -eq 0) { [void]$reader.ReadLine(); return '' }; $buf = New-Object char[] ($len + 2); [void]$reader.ReadBlock($buf, 0, $len + 2); return (-join $buf[0..($len - 1)]) }
                default { return $line }
            }
        }
        [void](& $send @('AUTH', (Get-NexoraCredential 'RedisPassword')))
        return & $send $Command
    }
    finally { $client.Dispose() }
}

# ---- RabbitMQ management API (NEXORA node only) -------------------------------------------------
function Invoke-Mq([string] $Method, [string] $Path, $Body = $null) {
    $pw = Get-NexoraCredential 'RabbitMqPassword'
    $auth = @{ Authorization = 'Basic ' + [Convert]::ToBase64String([Text.Encoding]::ASCII.GetBytes("${NexoraRabbitUser}:$pw")) }
    $json = if ($null -ne $Body) { $Body | ConvertTo-Json -Depth 10 -Compress } else { $null }
    Invoke-RestMethod -Method $Method -Uri "http://127.0.0.1:$NexoraRabbitMgmtPort/api$Path" -Headers $auth -Body $json -ContentType 'application/json'
}

function ConvertTo-UriPart([string] $Value) { [Uri]::EscapeDataString($Value) }

# Binds a temporary queue to the event exchange so tests can capture the raw RabbitMQ message.
function New-CaptureQueue([string] $Name, [string] $Exchange = $script:EventExchange) {
    Invoke-Mq PUT "/queues/nexora/$Name" @{ durable = $false; auto_delete = $false } | Out-Null
    Invoke-Mq POST "/bindings/nexora/e/$(ConvertTo-UriPart $Exchange)/q/$Name" @{ routing_key = '' } | Out-Null
}

function Remove-CaptureQueue([string] $Name) { try { Invoke-Mq DELETE "/queues/nexora/$Name" | Out-Null } catch { } }

# Reads every message from a capture queue (removing them) and returns them with the decoded payload text.
function Get-CapturedMessages([string] $Queue) {
    $messages = Invoke-Mq POST "/queues/nexora/$Queue/get" @{ count = 200; ackmode = 'ack_requeue_false'; encoding = 'base64' }
    foreach ($m in @($messages)) {
        if ($null -eq $m) { continue }
        $m | Add-Member -NotePropertyName Text -NotePropertyValue ([Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($m.payload))) -PassThru
    }
}

function Get-CapturedMessage([string] $Queue, [string] $ItemId) {
    $messages = Invoke-Mq POST "/queues/nexora/$Queue/get" @{ count = 50; ackmode = 'ack_requeue_false'; encoding = 'base64' }
    foreach ($m in @($messages)) {
        $text = [Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($m.payload))
        if ($text -like "*$ItemId*") { return $m }
    }
    return $null
}

# Publishes a captured message straight to the service queue, optionally under a new message id.
function Send-ToEventQueue($Message, [string] $MessageId = $null, [string] $Payload = $null, [string] $Queue = $script:EventQueue) {
    $props = $Message.properties | ConvertTo-Json -Depth 8 | ConvertFrom-Json
    if ($MessageId) { $props.message_id = $MessageId; $props.headers.'conversation-id' = $MessageId }
    $body = if ($Payload) { [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($Payload)) } else { $Message.payload }
    $r = Invoke-Mq POST '/exchanges/nexora/amq.default/publish' @{ properties = $props; routing_key = $Queue; payload = $body; payload_encoding = 'base64' }
    Assert-True ([bool]$r.routed) 'message was not routed to the service queue'
}

# ---- Service processes ------------------------------------------------------------------------
function Start-TestService([string] $Name, [string] $Project, [int] $Port, [hashtable] $Environment) {
    if (Test-NexoraPortInUse $Port) { throw "Port $Port is already in use by $(Get-NexoraPortOwner $Port). Stop that process first." }
    $saved = @{}
    foreach ($k in $Environment.Keys) { $saved[$k] = [Environment]::GetEnvironmentVariable($k, 'Process'); [Environment]::SetEnvironmentVariable($k, $Environment[$k], 'Process') }
    try {
        $log = Join-Path $script:TestRunDir "$Name.log"
        $proc = Start-Process dotnet -ArgumentList 'run', '--no-build', '--no-launch-profile', '--project', $Project `
            -WorkingDirectory $NexoraApiRoot -WindowStyle Hidden -PassThru -RedirectStandardOutput $log -RedirectStandardError "$log.err"
    }
    finally { foreach ($k in $Environment.Keys) { [Environment]::SetEnvironmentVariable($k, $saved[$k], 'Process') } }
    $deadline = (Get-Date).AddSeconds(120)
    while (-not (Test-NexoraPortInUse $Port)) {
        if ($proc.HasExited) { throw "$Name exited during startup (exit code $($proc.ExitCode); see $log)" }
        if ((Get-Date) -gt $deadline) { throw "$Name did not start on port $Port (see $log)" }
        Start-Sleep -Milliseconds 500
    }
    return $proc
}

function Stop-TestService($Process) {
    if ($null -eq $Process) { return }
    Get-CimInstance Win32_Process -Filter "ParentProcessId=$($Process.Id)" | ForEach-Object { Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue }
    Stop-Process -Id $Process.Id -Force -ErrorAction SilentlyContinue
}

function Get-ServiceLog([string] $Name) { Get-Content (Join-Path $script:TestRunDir "$Name.log") -ErrorAction SilentlyContinue }
