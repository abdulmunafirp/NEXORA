<#
.SYNOPSIS
    Shared settings and helpers for the NEXORA native local development scripts.

.DESCRIPTION
    Dot-source this file from the other scripts. It defines the isolated NEXORA ports,
    the local state directory (outside the repository) and credential helpers.

    Isolation rules (see docs/implementation/Local_Development_Setup.md):
      - Never modify an existing Windows service, configuration, database or port.
      - Every NEXORA process binds to loopback only.
      - Generated credentials live in the user profile, never in the repository.

    Author: admin@nexroa.com
    Copyright: (c) 2026 NEXORA
#>

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

# ---- Ports (all loopback) ----------------------------------------------------------------
$script:NexoraPostgresPort      = 5432   # shared PostgreSQL 18 service; NEXORA uses its own role + databases
$script:NexoraRabbitAmqpPort    = 5673   # Lighthouse Nexus broker uses 5671 (TLS) and 25672 (distribution)
$script:NexoraRabbitMgmtPort    = 15673
$script:NexoraRabbitDistPort    = 25673
$script:NexoraEpmdPort          = 4370   # private epmd; the shared epmd on 4369 is not used
$script:NexoraRedisPort         = 6379
$script:NexoraGatewayPort       = 17000  # 7000 is reserved by Windows HTTP.sys on this machine

# ---- Names -------------------------------------------------------------------------------
$script:NexoraDbRole            = 'nexora'
$script:NexoraDatabases         = @('nexora_sample', 'nexora_identity', 'nexora_useradmin', 'nexora_audit', 'nexora_config',
                                    'nexora_acct_config', 'nexora_acct_engine', 'nexora_workflow', 'nexora_reporting',
                                    'nexora_notification', 'nexora_document')
# Accounting Engine runtime login (PostingEngine.md §1.3, Phase2A_Database_Design.md §4.6): created with the Phase 2A
# databases so the postgres admin password is entered once; table rights come with the Engine migrations (C5/C8).
$script:NexoraEngineDatabase    = 'nexora_acct_engine'
$script:NexoraEngineAppRole     = 'nexora_engine_app'
# Connections per pool and service in the local connection strings (PostgreSQL max_connections = 100 for all services).
$script:NexoraDbMaxPoolSize     = 8
# Audit runtime login: INSERT/SELECT on the audit tables only (table rights granted by the Audit migration).
# Migrations run as $NexoraDbRole (owner) through ConnectionStrings:DatabaseOwner (AuditTrail.md §1.2).
$script:NexoraAuditDatabase     = 'nexora_audit'
$script:NexoraAuditAppRole      = 'nexora_audit_app'
# '@localhost' keeps node-to-CLI traffic on loopback (the machine host name resolves to a LAN address).
$script:NexoraRabbitNodeName    = 'nexora@localhost'
$script:NexoraRabbitUser        = 'nexora'
$script:NexoraRabbitVhost       = 'nexora'

# ---- Paths -------------------------------------------------------------------------------
$script:NexoraStateDir          = Join-Path $env:LOCALAPPDATA 'Nexora\local-dev'
$script:NexoraCredentialsFile   = Join-Path $script:NexoraStateDir 'credentials.json'
$script:NexoraRepoRoot          = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$script:NexoraApiRoot           = Join-Path $script:NexoraRepoRoot 'Api'

function Initialize-NexoraStateDir {
    if (-not (Test-Path $script:NexoraStateDir)) {
        New-Item -ItemType Directory -Path $script:NexoraStateDir | Out-Null
    }
}

function New-NexoraPassword([int] $Length = 32) {
    $alphabet = 'ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz23456789'
    $bytes = New-Object byte[] $Length
    [System.Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($bytes)
    -join ($bytes | ForEach-Object { $alphabet[$_ % $alphabet.Length] })
}

function Get-NexoraCredentials {
    if (Test-Path $script:NexoraCredentialsFile) {
        $json = Get-Content $script:NexoraCredentialsFile -Raw | ConvertFrom-Json
        $table = @{}
        foreach ($p in $json.PSObject.Properties) { $table[$p.Name] = $p.Value }
        return $table
    }
    return @{}
}

function Set-NexoraCredential([string] $Name, [string] $Value) {
    Initialize-NexoraStateDir
    $creds = Get-NexoraCredentials
    $creds[$Name] = $Value
    $creds | ConvertTo-Json | Set-Content -Path $script:NexoraCredentialsFile -Encoding utf8
}

function Get-NexoraCredential([string] $Name, [switch] $Create) {
    $creds = Get-NexoraCredentials
    if ($creds.ContainsKey($Name) -and $creds[$Name]) { return $creds[$Name] }
    if ($Create) {
        $value = New-NexoraPassword
        Set-NexoraCredential -Name $Name -Value $value
        return $value
    }
    return $null
}

function Test-NexoraPortInUse([int] $Port) {
    $null -ne (Get-NetTCPConnection -State Listen -LocalPort $Port -ErrorAction SilentlyContinue)
}

function Get-NexoraPortOwner([int] $Port) {
    $conn = Get-NetTCPConnection -State Listen -LocalPort $Port -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($null -eq $conn) { return $null }
    $proc = Get-Process -Id $conn.OwningProcess -ErrorAction SilentlyContinue
    if ($proc) { return "$($proc.ProcessName) (PID $($conn.OwningProcess))" }
    return "PID $($conn.OwningProcess)"
}

function Wait-NexoraPort([int] $Port, [int] $TimeoutSeconds = 60) {
    $deadline = (Get-Date).AddSeconds($TimeoutSeconds)
    while ((Get-Date) -lt $deadline) {
        if (Test-NexoraPortInUse $Port) { return $true }
        Start-Sleep -Milliseconds 500
    }
    return $false
}

# ---- RabbitMQ (second, isolated node from the installed binaries) ------------------------
$script:NexoraRabbitBase        = Join-Path $script:NexoraStateDir 'rabbitmq'
$script:NexoraRabbitHome        = Join-Path $script:NexoraRabbitBase 'home'   # private .erlang.cookie lives here

function Get-NexoraRabbitSbin {
    $root = Get-ChildItem 'C:\Program Files\RabbitMQ Server' -Directory -Filter 'rabbitmq_server-*' -ErrorAction SilentlyContinue |
        Sort-Object Name -Descending | Select-Object -First 1
    if (-not $root) { throw 'RabbitMQ Server binaries not found under C:\Program Files\RabbitMQ Server.' }
    return Join-Path $root.FullName 'sbin'
}

function Get-NexoraErlangHome {
    foreach ($candidate in @($env:ERLANG_HOME, 'C:\Program Files\Erlang OTP')) {
        if ($candidate -and (Test-Path (Join-Path $candidate 'bin\erl.exe'))) { return $candidate }
    }
    throw 'Erlang/OTP not found. Set ERLANG_HOME.'
}

<#
  Runs $Action with the NEXORA RabbitMQ environment applied to this process only, then restores
  every variable. HOME/USERPROFILE point to a private folder so the user's existing
  .erlang.cookie (used by the Lighthouse Nexus CLI) is never read or written, and
  ERL_EPMD_PORT selects a private epmd so the shared epmd on 4369 is never used.
#>
function Invoke-WithNexoraRabbitEnv([scriptblock] $Action) {
    $vars = [ordered]@{
        ERLANG_HOME                        = (Get-NexoraErlangHome)
        RABBITMQ_BASE                      = $script:NexoraRabbitBase
        RABBITMQ_CONFIG_FILE               = (Join-Path $script:NexoraRabbitBase 'rabbitmq.conf')
        RABBITMQ_ENABLED_PLUGINS_FILE      = (Join-Path $script:NexoraRabbitBase 'enabled_plugins')
        RABBITMQ_MNESIA_BASE               = (Join-Path $script:NexoraRabbitBase 'db')
        RABBITMQ_LOG_BASE                  = (Join-Path $script:NexoraRabbitBase 'log')
        RABBITMQ_NODENAME                  = $script:NexoraRabbitNodeName
        RABBITMQ_NODE_PORT                 = "$script:NexoraRabbitAmqpPort"
        RABBITMQ_DIST_PORT                 = "$script:NexoraRabbitDistPort"
        ERL_EPMD_PORT                      = "$script:NexoraEpmdPort"
        ERL_EPMD_ADDRESS                   = '127.0.0.1'
        HOMEDRIVE                          = (Split-Path $script:NexoraRabbitHome -Qualifier)
        HOMEPATH                           = (Split-Path $script:NexoraRabbitHome -NoQualifier)
        USERPROFILE                        = $script:NexoraRabbitHome
        HOME                               = $script:NexoraRabbitHome
    }
    $saved = @{}
    foreach ($name in $vars.Keys) {
        $saved[$name] = [Environment]::GetEnvironmentVariable($name, 'Process')
        [Environment]::SetEnvironmentVariable($name, $vars[$name], 'Process')
    }
    try { & $Action }
    finally {
        foreach ($name in $vars.Keys) { [Environment]::SetEnvironmentVariable($name, $saved[$name], 'Process') }
    }
}

function Invoke-NexoraRabbitCtl {
    # Pass CLI arguments as an array, e.g. Invoke-NexoraRabbitCtl @('list_queues', '-p', 'nexora')
    param([Parameter(Mandatory = $true, Position = 0)] [string[]] $Arguments, [string] $InputText)
    $ctl = Join-Path (Get-NexoraRabbitSbin) 'rabbitmqctl.bat'
    Invoke-WithNexoraRabbitEnv {
        $ErrorActionPreference = 'Continue'   # the CLI writes diagnostics to stderr; judge by exit code
        if ($InputText) { $script:NexoraCtlOutput = $InputText | & $ctl -n $script:NexoraRabbitNodeName @Arguments 2>&1 }
        else { $script:NexoraCtlOutput = & $ctl -n $script:NexoraRabbitNodeName @Arguments 2>&1 }
        $script:NexoraCtlExit = $LASTEXITCODE
    }
    return [pscustomobject]@{ ExitCode = $script:NexoraCtlExit; Output = (($script:NexoraCtlOutput | Out-String).Trim()) }
}

function Write-NexoraStep([string] $Message) { Write-Host "==> $Message" -ForegroundColor Cyan }
function Write-NexoraOk([string] $Message)   { Write-Host "    $Message" -ForegroundColor Green }
function Write-NexoraWarn([string] $Message) { Write-Host "    $Message" -ForegroundColor Yellow }
