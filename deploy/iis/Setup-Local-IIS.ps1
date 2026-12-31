<#
.SYNOPSIS
    Hosts NEXORA in IIS on a developer machine, on the existing local databases, broker, cache and signing keys.

.DESCRIPTION
    Run Publish-Nexora-IIS.bat first, then:

      1. Setup-Local-IIS.ps1 -Step Configure      normal prompt, as the user who ran configure-secrets.ps1.
         Writes the settings of every published service (from that user's .NET user secrets) and the web site's
         web.config / env-config.js. Run it again after every publish: publishing replaces these settings.

      2. Setup-Local-IIS.ps1 -Step Install        PowerShell as administrator, same Windows user.
         Installs the ASP.NET Core 10 Hosting Bundle when missing, creates a localhost certificate (trusted on this
         machine only, used for gRPC between the services), creates the nexora-* application pools and sites, starts
         them and checks their health. Safe to run again, for example after a restart of the computer.

    E-mail (optional): Setup-Local-IIS.ps1 -Step Email      normal prompt, same Windows user.
      Asks for the SMTP server, sender and password, checks that the server answers, keeps the values in credentials.json
      (per environment) and applies them to the published Notification service, which restarts by itself. Later Configure
      runs apply them again. No administrator rights needed.

    Access from other computers (optional): -Step Install -LanAddress <IPv4 address of this computer>
      Publishes only the web site, on https://<address>:<LanPort>; /api is forwarded to the gateway, which stays loopback
      only like every service. HTTPS is required: browsers refuse the sign-in cookie and crypto.randomUUID on plain http
      outside localhost. Enables the proxy of Application Request Routing (a server-wide IIS setting) and turns the test
      harness endpoints off. The address is remembered for later runs; -LanAddress none closes the access again.
      Other computers must trust <Root>\nexora-lan.cer, otherwise their browser shows a certificate warning.

    Another environment (optional): -Environment Qa | Staging | Prod instead of the default Dev. Remembered for later runs.
      Uses the empty databases of setup-postgres.ps1 -Environment <name> and its own queues (RabbitMQ virtual host),
      cache database, signing key, passwords and document folder. No sample data and no test endpoints. The first start
      creates the temporary account setup-admin; its password is <name>.IdentitySetupAccountPassword in credentials.json.
      Limits on this machine: e-mails are not delivered until -Step Email is done, and without ClamAV on port 3310
      uploaded files stay unscanned and cannot be opened.
      IIS hosts one environment at a time.

    RabbitMQ and Garnet must run first (tools\local-dev\start-rabbitmq.ps1 and start-redis.ps1).
    The services use the same ports as start-all.bat, so run either IIS or start-all.bat, not both.

    Isolation: only nexora-* pools and sites are changed, every binding is loopback only (unless -LanAddress is used), and the script stops without
    changes when another program or site uses a NEXORA port. The hosting environment is Development, because this
    machine has no ClamAV or SMTP server; use docs\deployment\IIS_Hosting_Guide.md for a real server.

    Author: admin@nexroa.com
    Copyright: (c) 2026 NEXORA
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [ValidateSet('Configure', 'Install', 'Email')] [string] $Step,
    [string] $Root = 'C:\Nexora',
    [int] $WebPort = 7001,
    [int] $GatewayPort = 17000,
    [string] $LanAddress = '',
    [int] $LanPort = 7443,
    [ValidateSet('', 'Dev', 'Qa', 'Staging', 'Prod')] [string] $Environment = ''
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

# Name = folder and site suffix; Secrets = UserSecretsId; Grpc 0 = no gRPC endpoint. Identity must stay first.
$services = @(
    @{ Name = 'identity';      Secrets = 'nexora-identity-api';     Http = 7111; Grpc = 0 }
    @{ Name = 'audit';         Secrets = 'nexora-audit-api';        Http = 7131; Grpc = 0 }
    @{ Name = 'useradmin';     Secrets = 'nexora-useradmin-api';    Http = 7121; Grpc = 7122 }
    @{ Name = 'sample';        Secrets = 'nexora-sample-api';       Http = 7101; Grpc = 7102 }
    @{ Name = 'configuration'; Secrets = 'nexora-config-api';       Http = 7141; Grpc = 7142 }
    @{ Name = 'acctconfig';    Secrets = 'nexora-acctcfg-api';      Http = 7151; Grpc = 7152 }
    @{ Name = 'engine';        Secrets = 'nexora-engine-api';       Http = 7161; Grpc = 7162 }
    @{ Name = 'workflow';      Secrets = 'nexora-workflow-api';     Http = 7171; Grpc = 7172 }
    @{ Name = 'reporting';     Secrets = 'nexora-reporting-api';    Http = 7181; Grpc = 7182 }
    @{ Name = 'notification';  Secrets = 'nexora-notification-api'; Http = 7191; Grpc = 7192 }
    @{ Name = 'document';      Secrets = 'nexora-document-api';     Http = 7201; Grpc = 7202 }
    @{ Name = 'party';         Secrets = 'nexora-party-api';        Http = 7211; Grpc = 7212 }
    @{ Name = 'inventory';     Secrets = 'nexora-inventory-api';    Http = 7221; Grpc = 7222 }
    @{ Name = 'purchasing';    Secrets = 'nexora-purchasing-api';   Http = 7231; Grpc = 7232 }
    @{ Name = 'sales';         Secrets = 'nexora-sales-api';        Http = 7241; Grpc = 7242 }
    @{ Name = 'gateway';       Secrets = 'nexora-gateway';          Http = $GatewayPort; Grpc = 0 }
)
$sitesRoot = Join-Path $Root 'sites'
$stateDir  = Join-Path $env:LOCALAPPDATA 'Nexora'
$utf8      = New-Object Text.UTF8Encoding $false

# Access from the network: the parameter, or the address remembered from the last run.
$lanFile = Join-Path $Root 'lan-address.txt'
if (-not $LanAddress -and (Test-Path $lanFile)) { $LanAddress = [IO.File]::ReadAllText($lanFile).Trim() }
if ($LanAddress -eq 'none') { $LanAddress = '' }
if ($LanAddress -and $LanAddress -notmatch '^\d{1,3}(\.\d{1,3}){3}$') { throw "LanAddress must be an IPv4 address or 'none'." }
$lanOrigins = @(if ($LanAddress) { "https://${LanAddress}:$LanPort"; "https://$($env:COMPUTERNAME.ToLowerInvariant()):$LanPort" })

# Environment: the parameter, or the one remembered from the last run.
$environmentFile = Join-Path $Root 'environment.txt'
if (-not $Environment) { $Environment = if (Test-Path $environmentFile) { [IO.File]::ReadAllText($environmentFile).Trim() } else { 'Dev' } }
$isDev = $Environment -eq 'Dev'
$hostEnvironment = @{ Dev = 'Development'; Qa = 'Qa'; Staging = 'Staging'; Prod = 'Production' }[$Environment]
$keyDir = Join-Path $stateDir $(if ($isDev) { 'local-dev\keys' } else { "local-dev\keys-$($Environment.ToLowerInvariant())" })
$documentsDir = if ($isDev) { Join-Path $stateDir 'documents' } else { Join-Path $Root "data\$($Environment.ToLowerInvariant())\documents" }
. (Join-Path $PSScriptRoot '..\..\tools\local-dev\common.ps1')
if (-not $isDev) {
    $dbEnvironment = Get-NexoraDbEnvironment $Environment
    $vhost = "$NexoraRabbitVhost$($dbEnvironment.Suffix)"
}

function Test-EnvironmentReady {
    if ($isDev) { return }
    $missing = @('', 'AuditApp', 'EngineApp', 'PartyApp', 'InventoryApp', 'PurchasingApp', 'SalesApp' | ForEach-Object { "$Environment.${_}PostgresPassword" } | Where-Object { -not (Get-NexoraCredential $_) })
    if ($missing) { throw "The $Environment databases are not set up ($($missing -join ', ')). Run tools\local-dev\setup-postgres.ps1 -Environment $Environment first. Nothing was changed." }
}

# Signing key of a non-Dev environment, so a token from one environment is never valid in another.
function Get-EnvironmentKeyId {
    $existing = Get-ChildItem (Join-Path $keyDir '*.private.pem') -ErrorAction SilentlyContinue | Sort-Object Name -Descending | Select-Object -First 1
    if ($existing) { return $existing.Name -replace '\.private\.pem$', '' }
    $keyId = "nexora-$($Environment.ToLowerInvariant())-$(Get-Date -Format 'yyyyMMdd')"
    $generator = Join-Path $PSScriptRoot '..\..\tools\local-dev\jwt-keygen\JwtKeyGen.cs'
    $previous = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    try { $output = & dotnet run $generator -- $keyDir $keyId 2>&1 | Out-String } finally { $ErrorActionPreference = $previous }
    if (-not (Test-Path (Join-Path $keyDir "$keyId.private.pem"))) { throw "Key generation failed: $output" }
    return $keyId
}

# Dev connection string -> the same service's database, login and password in the selected environment.
function ConvertTo-EnvironmentConnection([string] $Connection) {
    if ($Connection -notmatch 'Database=(?<db>[^;]+);Username=(?<user>[^;]+);Password=[^;]*') { throw 'Unexpected connection string format in the user secrets.' }
    $db = "$($Matches.db)$($dbEnvironment.Suffix)"
    if ($Matches.user -eq $NexoraDbRole) { $user = $dbEnvironment.OwnerRole; $credential = "$Environment.PostgresPassword" }
    elseif ($Matches.user -match '^nexora_([a-z]+)_app$') { $user = "$($dbEnvironment.OwnerRole)_$($Matches[1])_app"; $credential = "$Environment.$($Matches[1].Substring(0,1).ToUpperInvariant())$($Matches[1].Substring(1))AppPostgresPassword" }
    else { throw "Unknown database login in the user secrets." }
    $password = Get-NexoraCredential $credential
    return [regex]::Replace($Connection, 'Database=[^;]+;Username=[^;]+;Password=[^;]*', { "Database=$db;Username=$user;Password=$password" })
}

function Get-ClientSecret([string] $Service) {
    Get-NexoraCredential "$Environment.$($Service.Substring(0,1).ToUpperInvariant())$($Service.Substring(1))ServiceClientSecret" -Create
}

function Set-EnvironmentSettings($Config, [string] $Name, $Secrets, [string] $KeyId, [string] $PublicUrl) {
    Set-ConfigValue $Config 'Authentication:SigningKeys' @([pscustomobject]@{ KeyId = $KeyId; PublicKeyPath = (Join-Path $keyDir "$KeyId.public.pem") })
    Set-ConfigValue $Config 'OpenApi:Enabled' $false
    Set-ConfigValue $Config 'Harness:Enabled' $false
    if ($Name -eq 'gateway') { Set-ConfigValue $Config 'Gateway:Swagger:Enabled' $false; Set-ConfigValue $Config 'Gateway:Swagger:Documents' @(); return }

    foreach ($p in $Secrets.PSObject.Properties | Where-Object { $_.Name -like 'ConnectionStrings:Database*' }) { Set-ConfigValue $Config $p.Name (ConvertTo-EnvironmentConnection $p.Value) }
    $rabbit = "$($Secrets.'ConnectionStrings:RabbitMq')"
    if (-not $rabbit.EndsWith("/$NexoraRabbitVhost")) { throw 'Unexpected RabbitMQ connection format in the user secrets.' }
    Set-ConfigValue $Config 'ConnectionStrings:RabbitMq' "$rabbit$($dbEnvironment.Suffix)"
    Set-ConfigValue $Config 'ConnectionStrings:Redis' "$($Secrets.'ConnectionStrings:Redis'),defaultDatabase=$(@{ Qa = 1; Staging = 2; Prod = 3 }[$Environment])"
    if ($Secrets.PSObject.Properties['ServiceIdentity:ClientSecret']) { Set-ConfigValue $Config 'ServiceIdentity:ClientSecret' (Get-ClientSecret $Name) }

    switch ($Name) {
        'identity' {
            Set-ConfigValue $Config 'Jwt:ActiveKeyId' $KeyId
            Set-ConfigValue $Config "Jwt:SigningKeys:${KeyId}:PrivateKeyPath" (Join-Path $keyDir "$KeyId.private.pem")
            foreach ($client in 'engine', 'reporting', 'notification', 'party', 'inventory', 'purchasing', 'sales') { Set-ConfigValue $Config "ServiceTokens:Clients:nexora-${client}:Secret" (Get-ClientSecret $client) }
            Set-ConfigValue $Config 'Bootstrap:AdminInitialPassword' ''
            Set-ConfigValue $Config 'Bootstrap:SetupAccountInitialPassword' (Get-NexoraCredential "$Environment.IdentitySetupAccountPassword" -Create)
            Set-ConfigValue $Config 'Identity:PasswordReset:ResetUrl' "$PublicUrl/reset-password"
        }
        'useradmin' {
            # No preset administrator and no sample companies: first use goes through setup-admin.
            foreach ($key in 'AdminUsername', 'AdminEmail', 'AdminOrganizationCode') { Set-ConfigValue $Config "Bootstrap:$key" '' }
            Set-ConfigValue $Config 'Seed:SampleBaseCurrency' ''
        }
        'notification' {
            # Until -Step Email is done: deliveries to this address fail and stay visible as failed.
            Set-ConfigValue $Config 'Notification:AppBaseUrl' $PublicUrl
            Set-ConfigValue $Config 'Notification:Email:Mode' 'Smtp'
            Set-ConfigValue $Config 'Notification:Email:PickupDirectory' ''
            Set-ConfigValue $Config 'Notification:Email:Host' '127.0.0.1'
            Set-ConfigValue $Config 'Notification:Email:Port' 25
        }
        'document' {
            Set-ConfigValue $Config 'Documents:Storage:Root' $documentsDir
            Set-ConfigValue $Config 'Documents:Scanner' 'ClamAV'
            Set-ConfigValue $Config 'Documents:ClamAV:Host' '127.0.0.1'
            Set-ConfigValue $Config 'Documents:ClamAV:Port' 3310
        }
    }
}

function Initialize-EnvironmentQueues {
    $vhosts = Invoke-NexoraRabbitCtl @('list_vhosts', '--silent')
    if ($vhosts.ExitCode -ne 0) { throw "RabbitMQ did not answer: $($vhosts.Output)" }
    if ($vhosts.Output -notmatch "(?m)^$vhost\s*$") {
        $result = Invoke-NexoraRabbitCtl @('add_vhost', $vhost)
        if ($result.ExitCode -ne 0) { throw "add_vhost failed: $($result.Output)" }
    }
    $result = Invoke-NexoraRabbitCtl @('set_permissions', '-p', $vhost, $NexoraRabbitUser, '.*', '.*', '.*')
    if ($result.ExitCode -ne 0) { throw "set_permissions failed: $($result.Output)" }
}

function Set-ConfigValue($Object, [string] $Path, $Value) {
    $parts = $Path.Split(':')
    $node = $Object
    for ($i = 0; $i -lt $parts.Length - 1; $i++) {
        $property = $node.PSObject.Properties[$parts[$i]]
        if (-not $property -or $property.Value -isnot [Management.Automation.PSCustomObject]) {
            $node | Add-Member -NotePropertyName $parts[$i] -NotePropertyValue ([pscustomobject]@{}) -Force
        }
        $node = $node.PSObject.Properties[$parts[$i]].Value
    }
    $node | Add-Member -NotePropertyName $parts[-1] -NotePropertyValue $Value -Force
}

# SMTP settings stored by -Step Email for this environment; without them the configuration stays as it is.
function Set-EmailSettings($Config) {
    $smtpHost = Get-NexoraCredential "$Environment.SmtpHost"
    if (-not $smtpHost) { return }
    Set-ConfigValue $Config 'Notification:Email:Mode' 'Smtp'
    Set-ConfigValue $Config 'Notification:Email:PickupDirectory' ''
    Set-ConfigValue $Config 'Notification:Email:Host' $smtpHost
    Set-ConfigValue $Config 'Notification:Email:Port' ([int](Get-NexoraCredential "$Environment.SmtpPort"))
    Set-ConfigValue $Config 'Notification:Email:Security' (Get-NexoraCredential "$Environment.SmtpSecurity")
    Set-ConfigValue $Config 'Notification:Email:UserName' "$(Get-NexoraCredential "$Environment.SmtpUserName")"
    Set-ConfigValue $Config 'Notification:Email:Password' "$(Get-NexoraCredential "$Environment.SmtpPassword")"
    Set-ConfigValue $Config 'Notification:Email:SenderAddress' (Get-NexoraCredential "$Environment.SmtpSenderAddress")
}

function Read-Setting([string] $Label, [string] $Default) {
    $answer = (Read-Host $(if ($Default) { "$Label [$Default]" } else { $Label })).Trim()
    if ($answer) { return $answer }
    return $Default
}

function Invoke-Email {
    $dir = Join-Path $sitesRoot 'notification'
    $settingsFile = Join-Path $dir "appsettings.$hostEnvironment.json"
    if (-not (Test-Path $settingsFile)) { throw "$settingsFile is missing. Run -Step Configure first." }

    Write-Host "E-mail settings of $Environment. Enter keeps the value in brackets."
    $smtpHost = Read-Setting 'SMTP server' (Get-NexoraCredential "$Environment.SmtpHost")
    if (-not $smtpHost) { throw 'An SMTP server is required. Nothing was changed.' }
    $storedPort = Get-NexoraCredential "$Environment.SmtpPort"
    $portText = Read-Setting 'Port' $(if ($storedPort) { $storedPort } else { '587' })
    $port = 0
    if (-not [int]::TryParse($portText, [ref] $port) -or $port -lt 1 -or $port -gt 65535) { throw 'Port must be 1-65535. Nothing was changed.' }
    $storedSecurity = Get-NexoraCredential "$Environment.SmtpSecurity"
    $defaultSecurity = if ($storedSecurity -and $portText -eq $storedPort) { $storedSecurity } elseif ($port -eq 465) { 'SslOnConnect' } else { 'StartTls' }
    $security = Read-Setting 'Security (StartTls, SslOnConnect, StartTlsWhenAvailable, Auto, None)' $defaultSecurity
    if ($security -notin 'StartTls', 'SslOnConnect', 'StartTlsWhenAvailable', 'Auto', 'None') { throw "Unknown security '$security'. Nothing was changed." }
    $userName = Read-Setting 'User name (- when the server needs no sign-in)' (Get-NexoraCredential "$Environment.SmtpUserName")
    if ($userName -eq '-') { $userName = '' }
    $password = ''
    if ($userName) {
        $secure = Read-Host -AsSecureString 'Password (Enter keeps the stored one)'
        $password = (New-Object Net.NetworkCredential '', $secure).Password
        if (-not $password) { $password = Get-NexoraCredential "$Environment.SmtpPassword" }
        if (-not $password) { throw 'A password is required with a user name. Nothing was changed.' }
    }
    $storedSender = Get-NexoraCredential "$Environment.SmtpSenderAddress"
    $sender = Read-Setting 'Sender address' $(if ($storedSender) { $storedSender } else { $userName })
    if ($sender -notmatch '^[^@\s]+@[^@\s]+$') { throw 'The sender must be an e-mail address. Nothing was changed.' }

    $client = New-Object Net.Sockets.TcpClient
    try { $reached = $client.ConnectAsync($smtpHost, $port).Wait(10000) } catch { $reached = $false } finally { $client.Close() }
    if (-not $reached) { throw "${smtpHost}:$port does not answer from this computer (name, port or firewall). Nothing was changed." }

    $values = [ordered]@{ SmtpHost = $smtpHost; SmtpPort = "$port"; SmtpSecurity = $security; SmtpUserName = $userName; SmtpPassword = $password; SmtpSenderAddress = $sender }
    foreach ($name in $values.Keys) { Set-NexoraCredential "$Environment.$name" $values[$name] }

    $config = [IO.File]::ReadAllText($settingsFile) | ConvertFrom-Json
    Set-EmailSettings $config
    [IO.File]::WriteAllText($settingsFile, ($config | ConvertTo-Json -Depth 30), $utf8)
    # A changed web.config makes IIS restart this one application.
    (Get-Item (Join-Path $dir 'web.config')).LastWriteTime = Get-Date
    Start-Sleep -Seconds 5
    $why = Test-Health 7191 90
    if ($why) { throw "Settings saved, but the Notification service is not ready: $why" }
    Write-Host "OK  e-mail ($Environment): ${smtpHost}:$port, sender $sender. The sign-in is checked with the first e-mail." -ForegroundColor Green
}

function Invoke-Native([string] $File, [string[]] $Arguments) {
    $output = & $File @Arguments
    if ($LASTEXITCODE -ne 0) { throw "$File failed ($LASTEXITCODE): $($output -join ' ')" }
}

function Invoke-Configure {
    Test-EnvironmentReady
    $keyId = if ($isDev) { '' } else { Get-EnvironmentKeyId }
    $publicUrl = if ($LanAddress) { $lanOrigins[0] } else { "http://localhost:$WebPort" }
    foreach ($s in $services) {
        $dir = Join-Path $sitesRoot $s.Name
        if (-not (Test-Path $dir)) { throw "$dir is missing. Run Publish-Nexora-IIS.bat first." }

        # Start from the untouched staging copy, so running this step twice gives the same result.
        $published = Join-Path $Root "staging\$($s.Name)\appsettings.Development.json"
        $text = [IO.File]::ReadAllText($published)
        # In IIS the gRPC endpoints (ports 7xx2) need HTTP/2 over TLS; the HTTP endpoints stay as they are.
        $text = $text -replace 'http://localhost:(7\d\d2)\b', 'https://localhost:$1'
        $text = $text -replace 'http://localhost:7001\b', "http://localhost:$WebPort"
        # Application pools have their own profile: keep using the developer's document and mail folders.
        $text = $text.Replace('%LOCALAPPDATA%', $env:LOCALAPPDATA.Replace('\', '\\'))
        $config = $text | ConvertFrom-Json
        $config.PSObject.Properties.Remove('Kestrel')

        $secretsFile = Join-Path $env:APPDATA "Microsoft\UserSecrets\$($s.Secrets)\secrets.json"
        if (-not (Test-Path $secretsFile)) { throw "No user secrets for $($s.Name). Run tools\local-dev\configure-secrets.ps1 first." }
        $secrets = [IO.File]::ReadAllText($secretsFile) | ConvertFrom-Json
        if ($isDev) {
            foreach ($p in $secrets.PSObject.Properties) {
                if (-not $p.Name.StartsWith('Kestrel:')) { Set-ConfigValue $config $p.Name $p.Value }
            }
        }
        else { Set-EnvironmentSettings $config $s.Name $secrets $keyId $publicUrl }
        if ($s.Name -eq 'notification') { Set-EmailSettings $config }
        if ($LanAddress) {
            Set-ConfigValue $config 'Cors:AllowedOrigins' @(@($config.Cors.AllowedOrigins) + $lanOrigins)
            Set-ConfigValue $config 'Harness:Enabled' $false
            if ($s.Name -eq 'gateway') {
                # IIS forwards from loopback; rate limits and logs need the address of the real client.
                Set-ConfigValue $config 'ForwardedHeaders:Enabled' $true
                Set-ConfigValue $config 'ForwardedHeaders:KnownProxies' @('127.0.0.1', '::1')
            }
        }
        [IO.File]::WriteAllText((Join-Path $dir "appsettings.$hostEnvironment.json"), ($config | ConvertTo-Json -Depth 30), $utf8)
        if (-not $isDev) {
            # Leave no Dev passwords in the folder; the gateway needs its routes under the environment's name.
            Copy-Item $published (Join-Path $dir 'appsettings.Development.json') -Force
            if ($s.Name -eq 'gateway') { Copy-Item (Join-Path $dir 'ocelot.Development.json') (Join-Path $dir "ocelot.$hostEnvironment.json") -Force }
        }

        $webConfig = Join-Path $dir 'web.config'
        $xml = New-Object Xml.XmlDocument
        $xml.Load($webConfig)
        $core = $xml.SelectSingleNode('//aspNetCore')
        if (-not $core) { throw "$webConfig has no aspNetCore element." }
        $old = $core.SelectSingleNode('environmentVariables')
        if ($old) { $core.RemoveChild($old) | Out-Null }
        $variables = $core.AppendChild($xml.CreateElement('environmentVariables'))
        $variable = $variables.AppendChild($xml.CreateElement('environmentVariable'))
        $variable.SetAttribute('name', 'ASPNETCORE_ENVIRONMENT')
        $variable.SetAttribute('value', $hostEnvironment)
        $xml.Save($webConfig)
        Write-Host "OK  $($s.Name)"
    }

    $web = Join-Path $sitesRoot 'web'
    $api = "http://localhost:$GatewayPort"
    # With network access the API is called through the web site itself, so one address works for every visitor.
    $apiValue = if ($LanAddress) { 'window.location.origin' } else { "`"$api`"" }
    [IO.File]::WriteAllText((Join-Path $web 'env-config.js'), "window.__NEXORA_CONFIG__ = { apiBaseUrl: $apiValue };`r`n", $utf8)
    $lanRules = if ($LanAddress) { @"
        <rule name="Network visitors to HTTPS" stopProcessing="true">
          <match url=".*" />
          <conditions><add input="{SERVER_PORT}" pattern="^$WebPort$" /><add input="{LOCAL_ADDR}" pattern="^$([regex]::Escape($LanAddress))$" /></conditions>
          <action type="Redirect" url="https://${LanAddress}:$LanPort/{R:0}" redirectType="Temporary" />
        </rule>
        <rule name="API to gateway" stopProcessing="true">
          <match url="^api/.*" />
          <action type="Rewrite" url="http://127.0.0.1:$GatewayPort/{R:0}" />
        </rule>

"@ } else { '' }
    # Same headers, caching and single-page fallback as App\docker\default.conf.template.
    [IO.File]::WriteAllText((Join-Path $web 'web.config'), @"
<?xml version="1.0" encoding="utf-8"?>
<configuration>
  <system.webServer>
    <httpProtocol>
      <customHeaders>
        <add name="Content-Security-Policy" value="default-src 'self'; script-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data:; font-src 'self' data:; connect-src 'self' $api; frame-ancestors 'none'; base-uri 'self'; form-action 'self'" />
        <add name="X-Content-Type-Options" value="nosniff" />
        <add name="X-Frame-Options" value="DENY" />
        <add name="Referrer-Policy" value="strict-origin-when-cross-origin" />
        <add name="Permissions-Policy" value="camera=(), microphone=(), geolocation=()" />
      </customHeaders>
    </httpProtocol>
    <staticContent>
      <clientCache cacheControlMode="DisableCache" />
      <remove fileExtension=".webp" />
      <mimeMap fileExtension=".webp" mimeType="image/webp" />
    </staticContent>
    <rewrite>
      <rules>
$lanRules        <rule name="Screens to index.html" stopProcessing="true">
          <match url="^(?!assets/).*" />
          <conditions logicalGrouping="MatchAll">
            <add input="{REQUEST_FILENAME}" matchType="IsFile" negate="true" />
            <add input="{REQUEST_FILENAME}" matchType="IsDirectory" negate="true" />
          </conditions>
          <action type="Rewrite" url="/index.html" />
        </rule>
      </rules>
    </rewrite>
  </system.webServer>
  <location path="assets">
    <system.webServer>
      <staticContent>
        <clientCache cacheControlMode="UseMaxAge" cacheControlMaxAge="365.00:00:00" />
      </staticContent>
    </system.webServer>
  </location>
</configuration>
"@, $utf8)
    Write-Host 'OK  web'
    if (-not $isDev) { Initialize-EnvironmentQueues; Write-Host "OK  queues ($vhost)" }
    [IO.File]::WriteAllText($environmentFile, $Environment, $utf8)
}

function Test-Health([int] $Port, [int] $Seconds) {
    $deadline = (Get-Date).AddSeconds($Seconds)
    $why = 'no answer'
    do {
        try { Invoke-WebRequest "http://localhost:$Port/health/ready" -UseBasicParsing -TimeoutSec 30 | Out-Null; return $null }
        catch { $why = $_.Exception.Message }
        Start-Sleep -Seconds 2
    } while ((Get-Date) -lt $deadline)
    return $why
}

# Pools change state asynchronously and refuse commands (0x80070425) while starting or stopping: ask until it is done.
function Wait-PoolState([string[]] $Names, [ValidateSet('Started', 'Stopped')] [string] $State, [int] $Seconds = 150) {
    $deadline = (Get-Date).AddSeconds($Seconds)
    $waiting = @($Names)
    while ($true) {
        $waiting = @(foreach ($name in $waiting) {
            $now = (Get-WebAppPoolState $name).Value
            if ($now -eq $State) { continue }
            if ($now -in 'Started', 'Stopped') {
                try { if ($State -eq 'Stopped') { Stop-WebAppPool $name } else { Start-WebAppPool $name } }
                catch { Write-Verbose "${name}: $($_.Exception.Message)" }
            }
            $name
        })
        if (-not $waiting) { return }
        if ((Get-Date) -ge $deadline) { throw "Application pools did not reach '$State' within $Seconds seconds: $($waiting -join ', ')." }
        Start-Sleep -Milliseconds 500
    }
}

# Opens the web site on the network address, or closes it when no address is set. The services are never opened.
function Set-LanAccess([string] $AppId) {
    foreach ($b in @(Get-WebBinding -Name 'nexora-web' | Where-Object { $_.bindingInformation -notmatch '^(127\.0\.0\.1|\[::1\]):' })) {
        $endpoint = $b.bindingInformation.TrimEnd(':')
        Remove-WebBinding -Name 'nexora-web' -Protocol $b.protocol -BindingInformation $b.bindingInformation
        if ($b.protocol -eq 'https' -and ((& netsh http show sslcert "ipport=$endpoint") -join "`n") -match [regex]::Escape($AppId)) {
            Invoke-Native netsh @('http', 'delete', 'sslcert', "ipport=$endpoint")
        }
    }
    if (-not $LanAddress) { return }

    $friendly = "NEXORA network $LanAddress"
    $cert = Get-ChildItem Cert:\LocalMachine\My | Where-Object { $_.FriendlyName -eq $friendly -and $_.HasPrivateKey -and $_.NotAfter -gt (Get-Date).AddDays(30) } | Sort-Object NotAfter -Descending | Select-Object -First 1
    if (-not $cert) {
        # Server certificate only (CA=false), so trusting it on another computer cannot vouch for other sites.
        $cert = New-SelfSignedCertificate -Subject "CN=$LanAddress" -CertStoreLocation Cert:\LocalMachine\My -FriendlyName $friendly -KeyExportPolicy NonExportable -NotAfter (Get-Date).AddYears(1) -TextExtension @("2.5.29.17={text}IPAddress=$LanAddress&DNS=$($env:COMPUTERNAME.ToLowerInvariant())", '2.5.29.37={text}1.3.6.1.5.5.7.3.1', '2.5.29.19={critical}{text}CA=false')
    }
    $cer = Join-Path $Root 'nexora-lan.cer'
    Export-Certificate -Cert $cert -FilePath $cer | Out-Null
    if (-not (Test-Path "Cert:\LocalMachine\Root\$($cert.Thumbprint)")) { Import-Certificate -FilePath $cer -CertStoreLocation Cert:\LocalMachine\Root | Out-Null }

    $endpoint = "${LanAddress}:$LanPort"
    $existing = (& netsh http show sslcert "ipport=$endpoint") -join "`n"
    if ($LASTEXITCODE -eq 0) {
        if ($existing -notmatch [regex]::Escape($AppId)) { throw "Another program registered a certificate on $endpoint." }
        Invoke-Native netsh @('http', 'delete', 'sslcert', "ipport=$endpoint")
    }
    Invoke-Native netsh @('http', 'add', 'sslcert', "ipport=$endpoint", "certhash=$($cert.Thumbprint)", "appid=$AppId", 'certstorename=MY')
    New-WebBinding -Name 'nexora-web' -Protocol https -IPAddress $LanAddress -Port $LanPort
    New-WebBinding -Name 'nexora-web' -Protocol http -IPAddress $LanAddress -Port $WebPort

    if (-not (Get-WebConfigurationProperty -PSPath 'MACHINE/WEBROOT/APPHOST' -Filter 'system.webServer/proxy' -Name enabled).Value) {
        Set-WebConfigurationProperty -PSPath 'MACHINE/WEBROOT/APPHOST' -Filter 'system.webServer/proxy' -Name enabled -Value $true
    }
}

function Invoke-Install {
    $principal = New-Object Security.Principal.WindowsPrincipal ([Security.Principal.WindowsIdentity]::GetCurrent())
    if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) { throw 'Run this step in PowerShell as administrator.' }
    Test-EnvironmentReady
    if (-not (Test-Path (Join-Path $stateDir 'local-dev\keys'))) { throw "$stateDir has no signing keys. Run as the Windows user who set up NEXORA." }
    if (-not (Test-Path (Join-Path $sitesRoot 'web\index.html'))) { throw 'Run Publish-Nexora-IIS.bat first.' }
    Import-Module WebAdministration

    # ---- Nothing is changed until these checks pass ----
    foreach ($port in 5432, 5673, 6379) {
        if (-not (Get-NetTCPConnection -State Listen -LocalPort $port -ErrorAction SilentlyContinue)) { throw "Nothing listens on port $port. Start PostgreSQL, RabbitMQ and Garnet first (tools\local-dev)." }
    }
    $ports = @($services | ForEach-Object { $_.Http; $_.Grpc }) + $WebPort + $(if ($LanAddress) { $LanPort }) | Where-Object { $_ -gt 0 }
    $foreign = @(Get-Website | Where-Object { $_.Name -notlike 'nexora-*' })
    foreach ($site in $foreign) {
        foreach ($b in $site.bindings.Collection) {
            if ($b.bindingInformation -match ':(\d+):[^:]*$' -and $ports -contains [int]$Matches[1]) { throw "IIS site '$($site.Name)' already uses port $($Matches[1]). Nothing was changed." }
        }
    }
    # HTTP.sys (PID 4) owns the ports of our own running sites; any other owner is a different program.
    $busy = @(Get-NetTCPConnection -State Listen -ErrorAction SilentlyContinue | Where-Object { $ports -contains $_.LocalPort -and $_.OwningProcess -ne 4 })
    if ($busy) { throw "Ports in use by other programs: $(($busy.LocalPort | Sort-Object -Unique) -join ', '). Run stop-all.bat if this is start-all.bat. Nothing was changed." }

    if ($LanAddress) {
        if (-not (Get-NetIPAddress -AddressFamily IPv4 -IPAddress $LanAddress -ErrorAction SilentlyContinue)) { throw "$LanAddress is not an address of this computer. Nothing was changed." }
        if (-not (Test-Path "$env:ProgramFiles\IIS\Application Request Routing\requestRouter.dll")) { throw 'IIS Application Request Routing is not installed. Nothing was changed.' }
    }

    # ---- ASP.NET Core Module ----
    if (-not (Test-Path "$env:ProgramFiles\IIS\Asp.Net Core Module\V2\aspnetcorev2.dll")) {
        $running = @($foreign | Where-Object { $_.State -eq 'Started' -and $_.Name -ne 'Default Web Site' })
        if ($running) { throw "Installing the Hosting Bundle restarts IIS and would interrupt: $($running.Name -join ', '). Nothing was changed." }
        Write-Host 'Installing the ASP.NET Core 10 Hosting Bundle ...'
        & winget install --id Microsoft.DotNet.HostingBundle.10 --exact --source winget --silent --accept-source-agreements --accept-package-agreements --disable-interactivity
        if (-not (Test-Path "$env:ProgramFiles\IIS\Asp.Net Core Module\V2\aspnetcorev2.dll")) { throw "The Hosting Bundle was not installed (winget exit code $LASTEXITCODE)." }
        Restart-Service W3SVC -Force
    }

    # ---- Write the settings while the services are stopped, and remember the network choice ----
    & {
        $existingPools = @($services | ForEach-Object { "nexora-$($_.Name)" } | Where-Object { Test-Path "IIS:\AppPools\$_" })
        if ($existingPools) { Wait-PoolState $existingPools Stopped }
        Invoke-Configure
        [IO.File]::WriteAllText($lanFile, $LanAddress, $utf8)
    }

    # ---- Certificate for gRPC on localhost ----
    $friendly = 'NEXORA localhost'
    $cert = Get-ChildItem Cert:\LocalMachine\My | Where-Object { $_.FriendlyName -eq $friendly -and $_.HasPrivateKey -and $_.NotAfter -gt (Get-Date).AddDays(30) } | Sort-Object NotAfter -Descending | Select-Object -First 1
    if (-not $cert) {
        $cert = New-SelfSignedCertificate -DnsName localhost -CertStoreLocation Cert:\LocalMachine\My -FriendlyName $friendly -KeyExportPolicy NonExportable -NotAfter (Get-Date).AddYears(2)
    }
    if (-not (Test-Path "Cert:\LocalMachine\Root\$($cert.Thumbprint)")) {
        $cer = Join-Path $Root 'localhost.cer'
        Export-Certificate -Cert $cert -FilePath $cer | Out-Null
        Import-Certificate -FilePath $cer -CertStoreLocation Cert:\LocalMachine\Root | Out-Null
        Remove-Item $cer
    }

    # ---- Pools, sites and permissions ----
    $appId = '{6c1c7f0e-5b0a-4c53-9d5e-3f1f2a7b9e10}'
    foreach ($s in $services + @{ Name = 'web'; Http = $WebPort; Grpc = 0 }) {
        $name = "nexora-$($s.Name)"
        $pool = "IIS:\AppPools\$name"
        $path = Join-Path $sitesRoot $s.Name
        if (-not (Test-Path $pool)) { New-WebAppPool $name | Out-Null }
        Wait-PoolState $name Stopped
        Set-ItemProperty $pool managedRuntimeVersion ''
        Set-ItemProperty $pool startMode AlwaysRunning
        Set-ItemProperty $pool processModel.idleTimeout ([TimeSpan]::Zero)
        Set-ItemProperty $pool recycling.periodicRestart.time ([TimeSpan]::Zero)
        Invoke-Native icacls @($path, '/grant', "IIS AppPool\${name}:(OI)(CI)RX", '/Q')

        if (-not (Test-Path "IIS:\Sites\$name")) {
            $bindings = @('127.0.0.1', '[::1]' | ForEach-Object { @{ protocol = 'http'; bindingInformation = "${_}:$($s.Http):" } })
            if ($s.Grpc) { $bindings += @('127.0.0.1', '[::1]' | ForEach-Object { @{ protocol = 'https'; bindingInformation = "${_}:$($s.Grpc):" } }) }
            $id = 1 + (Get-Website | Measure-Object -Property id -Maximum).Maximum
            New-Item "IIS:\Sites\$name" -Id $id -Bindings $bindings -PhysicalPath $path | Out-Null
        }
        Set-ItemProperty "IIS:\Sites\$name" applicationPool $name
        Set-ItemProperty "IIS:\Sites\$name" applicationDefaults.preloadEnabled $true
        # Files are read as the pool identity, so no access for IUSR is needed.
        Set-WebConfigurationProperty -PSPath 'MACHINE/WEBROOT/APPHOST' -Location $name -Filter 'system.webServer/security/authentication/anonymousAuthentication' -Name userName -Value ''

        if ($s.Grpc) {
            foreach ($address in '127.0.0.1', '[::1]') {
                $endpoint = "${address}:$($s.Grpc)"
                $existing = (& netsh http show sslcert "ipport=$endpoint") -join "`n"
                if ($LASTEXITCODE -eq 0 -and $existing -match $cert.Thumbprint) { continue }
                if ($LASTEXITCODE -eq 0) {
                    if ($existing -notmatch [regex]::Escape($appId)) { throw "Another program registered a certificate on $endpoint." }
                    Invoke-Native netsh @('http', 'delete', 'sslcert', "ipport=$endpoint")
                }
                Invoke-Native netsh @('http', 'add', 'sslcert', "ipport=$endpoint", "certhash=$($cert.Thumbprint)", "appid=$appId", 'certstorename=MY')
            }
        }
        Write-Host "OK  $name"
    }

    Set-LanAccess $appId

    # Signing keys stay where they are: public keys for every service, the private key for Identity only.
    foreach ($s in $services) {
        foreach ($key in Get-ChildItem (Join-Path $keyDir '*.public.pem')) { Invoke-Native icacls @($key.FullName, '/grant', "IIS AppPool\nexora-$($s.Name):R", '/Q') }
    }
    foreach ($key in Get-ChildItem (Join-Path $keyDir '*.private.pem')) { Invoke-Native icacls @($key.FullName, '/grant', 'IIS AppPool\nexora-identity:R', '/Q') }
    $folders = @{ document = $documentsDir; notification = (Join-Path $stateDir 'local-dev\mail-pickup') }
    foreach ($name in $folders.Keys) {
        New-Item -ItemType Directory -Force $folders[$name] | Out-Null
        Invoke-Native icacls @($folders[$name], '/grant', "IIS AppPool\nexora-${name}:(OI)(CI)M", '/Q')
    }

    # ---- Start: Identity first (its queues must exist before User Administration announces users) ----
    $failed = @()
    foreach ($s in $services) {
        Wait-PoolState "nexora-$($s.Name)" Started
        if ((Get-WebsiteState "nexora-$($s.Name)").Value -ne 'Started') { Start-Website "nexora-$($s.Name)" }
        if ($s.Name -eq 'identity') { Test-Health $s.Http 120 | Out-Null }
    }
    Wait-PoolState 'nexora-web' Started
    if ((Get-WebsiteState 'nexora-web').Value -ne 'Started') { Start-Website 'nexora-web' }
    foreach ($s in $services) {
        $why = Test-Health $s.Http 90
        if ($why) { $failed += $s.Name; Write-Host "FAIL  $($s.Name)  $why" -ForegroundColor Red } else { Write-Host "READY $($s.Name)" -ForegroundColor Green }
    }
    if ($failed) { throw "Not ready: $($failed -join ', '). See Event Viewer > Application, source 'IIS AspNetCore Module V2'." }
    Write-Host "NEXORA ($Environment) is running: http://localhost:$WebPort" -ForegroundColor Green
    if ($LanAddress) { Write-Host "From other computers: https://${LanAddress}:$LanPort" -ForegroundColor Green }
}

if ($Step -eq 'Configure') { Invoke-Configure; return }
if ($Step -eq 'Email') { Invoke-Email; return }

New-Item -ItemType Directory -Force (Join-Path $Root 'logs') | Out-Null
Start-Transcript (Join-Path $Root 'logs\install.log') -Force | Out-Null
try { Invoke-Install }
catch { Write-Host "ERROR: $($_.Exception.Message) (line $($_.InvocationInfo.ScriptLineNumber))" -ForegroundColor Red; exit 1 }
finally { Stop-Transcript | Out-Null }
