<#
.SYNOPSIS
    Writes NEXORA local connection strings, signing-key paths and dev overrides to .NET user secrets and App/.env.local.

.DESCRIPTION
    Reads the generated credentials from %LOCALAPPDATA%\Nexora\local-dev\credentials.json and the JWT key manifest
    from %LOCALAPPDATA%\Nexora\local-dev\keys\keys.json, and sets:
      Sample, Audit, User Administration, Identity, Configuration, Accounting Configuration, Accounting Engine, Workflow, Reporting, Notification, Document, Party, Inventory, Purchasing, Sales : ConnectionStrings (Database / DatabaseOwner /
                       RabbitMq / Redis; Redis holds the shared permission cache in every service and the settings cache)
      Identity       : Jwt:ActiveKeyId + Jwt:SigningKeys:<kid>:PrivateKeyPath (private key path only, never the key)
                       Bootstrap:AdminInitialPassword (temporary password of the bootstrap administrator, generated
                       once and kept in credentials.json as IdentityBootstrapAdminPassword)
                       Bootstrap:SetupAccountInitialPassword (temporary password of the first-time setup account,
                       generated once and kept in credentials.json as IdentitySetupAccountPassword)
      Every service and the gateway : Authentication:SigningKeys:<n>:{KeyId,PublicKeyPath} for every key in the
                       manifest (IdentityAndAuthentication.md §1.3; the old dotnet user-jwts keys are removed)
      Gateway        : Kestrel:Endpoints:Http:Url = http://localhost:17000 (7000 is held by HTTP.sys)
      Frontend       : App/.env.local -> VITE_API_BASE_URL=http://localhost:17000 (git-ignored)
    Secrets are piped to 'dotnet user-secrets set' as JSON through a short-lived file, never passed on the command line.

    Run after setup-postgres.ps1, setup-jwt-keys.ps1, start-rabbitmq.ps1 and start-redis.ps1.

    Author: admin@nexroa.com
    Copyright: (c) 2026 NEXORA
#>

. (Join-Path $PSScriptRoot 'common.ps1')

$sampleProject    = Join-Path $NexoraApiRoot 'src\Services\Sample\Nexora.Sample.Api'
$gatewayProject   = Join-Path $NexoraApiRoot 'src\Gateway\Nexora.Gateway'
$auditProject     = Join-Path $NexoraApiRoot 'src\Services\Audit\Nexora.Audit.Api'
$userAdminProject = Join-Path $NexoraApiRoot 'src\Services\UserAdmin\Nexora.UserAdmin.Api'
$identityProject  = Join-Path $NexoraApiRoot 'src\Services\Identity\Nexora.Identity.Api'
$configProject    = Join-Path $NexoraApiRoot 'src\Services\Configuration\Nexora.Configuration.Api'
$acctCfgProject   = Join-Path $NexoraApiRoot 'src\Services\AccountingConfig\Nexora.AccountingConfig.Api'
$engineProject    = Join-Path $NexoraApiRoot 'src\Services\AccountingEngine\Nexora.AccountingEngine.Api'
$workflowProject  = Join-Path $NexoraApiRoot 'src\Services\Workflow\Nexora.Workflow.Api'
$reportingProject = Join-Path $NexoraApiRoot 'src\Services\Reporting\Nexora.Reporting.Api'
$notificationProject = Join-Path $NexoraApiRoot 'src\Services\Notification\Nexora.Notification.Api'
$documentProject = Join-Path $NexoraApiRoot 'src\Services\Document\Nexora.Document.Api'
$partyProject    = Join-Path $NexoraApiRoot 'src\Services\Party\Nexora.Party.Api'
$inventoryProject = Join-Path $NexoraApiRoot 'src\Services\Inventory\Nexora.Inventory.Api'
$purchasingProject = Join-Path $NexoraApiRoot 'src\Services\Purchasing\Nexora.Purchasing.Api'
$salesProject      = Join-Path $NexoraApiRoot 'src\Services\Sales\Nexora.Sales.Api'

function Set-UserSecrets([string] $Project, [hashtable] $Values) {
    # Windows PowerShell 5.1 pipes to native commands in a form 'user-secrets' cannot parse, so the JSON
    # goes through a short-lived file in the private state folder and cmd's 'type'.
    Initialize-NexoraStateDir
    $tmp = Join-Path $NexoraStateDir ("secrets-{0}.json" -f [guid]::NewGuid().ToString('N'))
    try {
        [IO.File]::WriteAllText($tmp, ($Values | ConvertTo-Json -Compress), (New-Object Text.UTF8Encoding $false))
        $ErrorActionPreference = 'Continue'
        $out = cmd /c "type `"$tmp`" | dotnet user-secrets set --project `"$Project`"" 2>&1
        if ($LASTEXITCODE -ne 0) { throw "user-secrets set failed for ${Project}: $out" }
    }
    finally { Remove-Item $tmp -Force -ErrorAction SilentlyContinue }
}

function Get-UserSecrets([string] $Project) {
    $raw = (dotnet user-secrets list --json --project $Project 2>&1 | Out-String)
    $match = [regex]::Match($raw, '//BEGIN\s*(?<json>\{.*\})\s*//END', 'Singleline')
    $table = @{}
    if ($match.Success) {
        $obj = $match.Groups['json'].Value | ConvertFrom-Json
        foreach ($p in $obj.PSObject.Properties) { $table[$p.Name] = "$($p.Value)" }
    }
    return $table
}

# Removes every user secret whose name starts with one of the prefixes (stale keys from earlier runs).
function Remove-UserSecrets([string] $Project, [string[]] $Prefixes) {
    $removed = 0
    foreach ($name in @((Get-UserSecrets $Project).Keys)) {
        if (@($Prefixes | Where-Object { $name.StartsWith($_) }).Count -gt 0) {
            $prev = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
            dotnet user-secrets remove $name --project $Project 2>&1 | Out-Null
            $ErrorActionPreference = $prev
            $removed++
        }
    }
    return $removed
}

$creds = Get-NexoraCredentials
$missing = @('PostgresPassword', 'AuditAppPostgresPassword', 'RabbitMqPassword', 'RedisPassword') | Where-Object { -not $creds.ContainsKey($_) }
if ($missing) { throw "Missing credentials: $($missing -join ', '). Run setup-postgres.ps1, start-rabbitmq.ps1 and start-redis.ps1 first." }
$rabbitConnection = "amqp://${NexoraRabbitUser}:$($creds.RabbitMqPassword)@127.0.0.1:$NexoraRabbitAmqpPort/$NexoraRabbitVhost"
$redisConnection = "127.0.0.1:$NexoraRedisPort,password=$($creds.RedisPassword),abortConnect=false"
function Get-DbConnection([string] $Database, [string] $Role = $NexoraDbRole, [string] $Password = $creds.PostgresPassword) {
    # Pool cap: the local PostgreSQL allows 100 connections for every NEXORA service together (each service has an EF and a
    # Wolverine pool). Bursts (e.g. 50 parallel postings) then wait for a pooled connection instead of exhausting the server.
    "Host=localhost;Port=$NexoraPostgresPort;Database=$Database;Username=$Role;Password=$Password;Maximum Pool Size=$NexoraDbMaxPoolSize"
}

$manifestPath = Join-Path $NexoraStateDir 'keys\keys.json'
if (-not (Test-Path $manifestPath)) { throw "No JWT signing key found ($manifestPath). Run setup-jwt-keys.ps1 first." }
$manifest = Get-Content $manifestPath -Raw | ConvertFrom-Json
$activeKey = @($manifest.keys | Where-Object { $_.keyId -eq $manifest.activeKeyId }) | Select-Object -First 1
if (-not $activeKey -or -not (Test-Path $activeKey.privateKeyPath)) { throw "The active key '$($manifest.activeKeyId)' is missing. Run setup-jwt-keys.ps1." }

Write-NexoraStep 'Sample service connection strings'
Set-UserSecrets $sampleProject @{
    'ConnectionStrings:Database' = (Get-DbConnection 'nexora_sample')
    'ConnectionStrings:RabbitMq' = $rabbitConnection
    'ConnectionStrings:Redis'    = $redisConnection
}
Write-NexoraOk 'Database, RabbitMq, Redis set'

# Audit (AuditTrail.md §1.2): the runtime login may only read/append audit data; migrations and partition
# maintenance use the database owner through ConnectionStrings:DatabaseOwner.
Write-NexoraStep 'Audit service connection strings'
Set-UserSecrets $auditProject @{
    'ConnectionStrings:Database'      = (Get-DbConnection $NexoraAuditDatabase $NexoraAuditAppRole $creds.AuditAppPostgresPassword)
    'ConnectionStrings:DatabaseOwner' = (Get-DbConnection $NexoraAuditDatabase)
    'ConnectionStrings:RabbitMq'      = $rabbitConnection
    'ConnectionStrings:Redis'         = $redisConnection
}
Write-NexoraOk "Database ($NexoraAuditAppRole), DatabaseOwner ($NexoraDbRole), RabbitMq, Redis (permission cache) set"

Write-NexoraStep 'User Administration connection strings'
Set-UserSecrets $userAdminProject @{
    'ConnectionStrings:Database' = (Get-DbConnection 'nexora_useradmin')
    'ConnectionStrings:RabbitMq' = $rabbitConnection
    'ConnectionStrings:Redis'    = $redisConnection
}
Write-NexoraOk 'Database, RabbitMq, Redis (permission cache) set'

# Identity (IdentityAndAuthentication.md §1.3, §1.9): only the path of the private key goes into user secrets.
Write-NexoraStep 'Identity service connection strings, private key path and bootstrap password'
$bootstrapPassword = Get-NexoraCredential 'IdentityBootstrapAdminPassword' -Create
# Temporary first-time setup account (TemporarySetupAccount.md): its initial password, used only on an installation
# without any organisation and user (never on the Development database, which seeds its sample hierarchy).
$setupAccountPassword = Get-NexoraCredential 'IdentitySetupAccountPassword' -Create
# Service identity (P2B-Q17): one generated client secret, stored in credentials.json and in the user secrets of
# Identity (ServiceTokens:Clients:nexora-engine:Secret) and the Accounting Engine (ServiceIdentity:ClientSecret).
$engineClientSecret = Get-NexoraCredential 'EngineServiceClientSecret' -Create
# Phase 3 (ReportingProjections.md §1.7): the Reporting service reads the Engine ledger feed and the chart with its own client.
$reportingClientSecret = Get-NexoraCredential 'ReportingServiceClientSecret' -Create
# Phase 3 C7 (Notifications.md): the Notification service resolves recipients through User Administration with its own client.
$notificationClientSecret = Get-NexoraCredential 'NotificationServiceClientSecret' -Create
# Phase 4 C1 (PartyMaster.md §1.1): the Party service checks accounts, tax regions and organisations with its own client.
$partyClientSecret = Get-NexoraCredential 'PartyServiceClientSecret' -Create
# Phase 4 C3 (InventoryMasters.md 1.1): the Inventory service reads tax codes, parties, organisations and settings with its own client.
$inventoryClientSecret = Get-NexoraCredential 'InventoryServiceClientSecret' -Create
# Phase 4 C5 (SupplierBills.md 1.1): the Purchasing service reads parties, tax, periods, inventory masters and rates with its own client.
$purchasingClientSecret = Get-NexoraCredential 'PurchasingServiceClientSecret' -Create
# Phase 4 C8a (SalesOrders.md): the Sales service reads parties, tax, periods, inventory masters and rates and locks rates with its own client.
$salesClientSecret = Get-NexoraCredential 'SalesServiceClientSecret' -Create
Remove-UserSecrets $identityProject @('Jwt:SigningKeys:') | Out-Null
Set-UserSecrets $identityProject @{
    'ConnectionStrings:Database'                                 = (Get-DbConnection 'nexora_identity')
    'ConnectionStrings:RabbitMq'                                 = $rabbitConnection
    'ConnectionStrings:Redis'                                    = $redisConnection
    'Jwt:ActiveKeyId'                                            = $activeKey.keyId
    "Jwt:SigningKeys:$($activeKey.keyId):PrivateKeyPath"         = $activeKey.privateKeyPath
    'Bootstrap:AdminInitialPassword'                             = $bootstrapPassword
    'Bootstrap:SetupAccountInitialPassword'                      = $setupAccountPassword
    'ServiceTokens:Clients:nexora-engine:Secret'                 = $engineClientSecret
    'ServiceTokens:Clients:nexora-reporting:Secret'              = $reportingClientSecret
    'ServiceTokens:Clients:nexora-notification:Secret'           = $notificationClientSecret
    'ServiceTokens:Clients:nexora-party:Secret'                  = $partyClientSecret
    'ServiceTokens:Clients:nexora-inventory:Secret'              = $inventoryClientSecret
    'ServiceTokens:Clients:nexora-purchasing:Secret'             = $purchasingClientSecret
    'ServiceTokens:Clients:nexora-sales:Secret'                  = $salesClientSecret
}
Write-NexoraOk "Database, RabbitMq, Redis, active key $($activeKey.keyId), bootstrap and setup-account passwords, service client secrets set"

# Configuration (ConfigurationSettings.md): Redis holds the shared settings cache layers and the permission cache.
Write-NexoraStep 'Configuration service connection strings'
Set-UserSecrets $configProject @{
    'ConnectionStrings:Database' = (Get-DbConnection 'nexora_config')
    'ConnectionStrings:RabbitMq' = $rabbitConnection
    'ConnectionStrings:Redis'    = $redisConnection
}
Write-NexoraOk 'Database, RabbitMq, Redis (settings and permission cache) set'

# Accounting Configuration (Phase 2A, ChartOfAccounts.md): Redis holds the shared permission cache.
Write-NexoraStep 'Accounting Configuration service connection strings'
Set-UserSecrets $acctCfgProject @{
    'ConnectionStrings:Database' = (Get-DbConnection 'nexora_acct_config')
    'ConnectionStrings:RabbitMq' = $rabbitConnection
    'ConnectionStrings:Redis'    = $redisConnection
}
Write-NexoraOk 'Database, RabbitMq, Redis (permission cache) set'

# Accounting Engine (Phase 2A, PostingEngine.md §1.3): runtime login nexora_engine_app (no UPDATE/DELETE on GL rows),
# migrations as the owner through ConnectionStrings:DatabaseOwner.
Write-NexoraStep 'Accounting Engine connection strings (runtime role + owner)'
$enginePassword = Get-NexoraCredential 'EngineAppPostgresPassword'
if (-not $enginePassword) { throw 'No EngineAppPostgresPassword in credentials.json. Run setup-postgres.ps1 first.' }
Set-UserSecrets $engineProject @{
    'ConnectionStrings:Database'      = (Get-DbConnection 'nexora_acct_engine' $NexoraEngineAppRole $enginePassword)
    'ConnectionStrings:DatabaseOwner' = (Get-DbConnection 'nexora_acct_engine')
    'ConnectionStrings:RabbitMq'      = $rabbitConnection
    'ConnectionStrings:Redis'         = $redisConnection
    'ServiceIdentity:ClientSecret'    = $engineClientSecret
}
Write-NexoraOk "Database ($NexoraEngineAppRole), DatabaseOwner, RabbitMq, Redis, service client secret set"

# Workflow (Phase 2A, ApprovalWorkflow.md): Redis holds the shared permission cache.
Write-NexoraStep 'Workflow service connection strings'
Set-UserSecrets $workflowProject @{
    'ConnectionStrings:Database' = (Get-DbConnection 'nexora_workflow')
    'ConnectionStrings:RabbitMq' = $rabbitConnection
    'ConnectionStrings:Redis'    = $redisConnection
}
Write-NexoraOk 'Database, RabbitMq, Redis (permission cache) set'

# Reporting (Phase 3, ReportingProjections.md): a rebuildable read store (owner role); its service client reads the ledger feed.
Write-NexoraStep 'Reporting service connection strings and service client secret'
Set-UserSecrets $reportingProject @{
    'ConnectionStrings:Database'   = (Get-DbConnection 'nexora_reporting')
    'ConnectionStrings:RabbitMq'   = $rabbitConnection
    'ConnectionStrings:Redis'      = $redisConnection
    'ServiceIdentity:ClientSecret' = $reportingClientSecret
}
Write-NexoraOk 'Database, RabbitMq, Redis (permission cache), service client secret set'

# Notification (Phase 3 C7, Notifications.md): own store (owner role) and service client. The SMTP password is optional:
# local runs use the Pickup folder (Notification:Email:Mode = Pickup); set NotificationSmtpPassword in credentials.json
# only when a real SMTP server is configured.
Write-NexoraStep 'Notification service connection strings and service client secret'
$notificationSecrets = @{
    'ConnectionStrings:Database'   = (Get-DbConnection 'nexora_notification')
    'ConnectionStrings:RabbitMq'   = $rabbitConnection
    'ConnectionStrings:Redis'      = $redisConnection
    'ServiceIdentity:ClientSecret' = $notificationClientSecret
}
$smtpPassword = Get-NexoraCredential 'NotificationSmtpPassword'
if ($smtpPassword) { $notificationSecrets['Notification:Email:Password'] = $smtpPassword }
Set-UserSecrets $notificationProject $notificationSecrets

# Document (Phase 3 C9, DocumentManagement.md): own store (owner role); files under %LOCALAPPDATA%\Nexora\documents in Development.
Write-NexoraStep 'Document service connection strings'
Set-UserSecrets $documentProject @{
    'ConnectionStrings:Database' = (Get-DbConnection 'nexora_document')
    'ConnectionStrings:RabbitMq' = $rabbitConnection
    'ConnectionStrings:Redis'    = $redisConnection
}
Write-NexoraOk 'Database, RabbitMq, Redis (permission and settings cache) set'

# Party (Phase 4 C1, Phase4_Database_Design.md §2.1): runtime login nexora_party_app, migrations and seeders as the owner
# through ConnectionStrings:DatabaseOwner; its service client calls Accounting Configuration, the Engine and User Administration.
Write-NexoraStep 'Party service connection strings (runtime role + owner) and service client secret'
$partyPassword = Get-NexoraCredential 'PartyAppPostgresPassword'
if (-not $partyPassword) { throw 'No PartyAppPostgresPassword in credentials.json. Run setup-postgres.ps1 first.' }
Set-UserSecrets $partyProject @{
    'ConnectionStrings:Database'      = (Get-DbConnection $NexoraPartyDatabase $NexoraPartyAppRole $partyPassword)
    'ConnectionStrings:DatabaseOwner' = (Get-DbConnection $NexoraPartyDatabase)
    'ConnectionStrings:RabbitMq'      = $rabbitConnection
    'ConnectionStrings:Redis'         = $redisConnection
    'ServiceIdentity:ClientSecret'    = $partyClientSecret
}
Write-NexoraOk "Database ($NexoraPartyAppRole), DatabaseOwner, RabbitMq, Redis, service client secret set"
Write-NexoraOk ('Database, RabbitMq, Redis (permission cache), service client secret set' + $(if ($smtpPassword) { ', SMTP password set' } else { '' }))

# Inventory (Phase 4 C3, Phase4_Database_Design.md 8.9): runtime login nexora_inventory_app, migrations as the owner through
# ConnectionStrings:DatabaseOwner; its service client calls Accounting Configuration, Party, User Administration and Configuration.
Write-NexoraStep 'Inventory service connection strings (runtime role + owner) and service client secret'
$inventoryPassword = Get-NexoraCredential 'InventoryAppPostgresPassword'
if (-not $inventoryPassword) { throw 'No InventoryAppPostgresPassword in credentials.json. Run setup-postgres.ps1 first.' }
Set-UserSecrets $inventoryProject @{
    'ConnectionStrings:Database'      = (Get-DbConnection $NexoraInventoryDatabase $NexoraInventoryAppRole $inventoryPassword)
    'ConnectionStrings:DatabaseOwner' = (Get-DbConnection $NexoraInventoryDatabase)
    'ConnectionStrings:RabbitMq'      = $rabbitConnection
    'ConnectionStrings:Redis'         = $redisConnection
    'ServiceIdentity:ClientSecret'    = $inventoryClientSecret
}
Write-NexoraOk "Database ($NexoraInventoryAppRole), DatabaseOwner, RabbitMq, Redis, service client secret set"

# Purchasing (Phase 4 C5, Phase4_Database_Design.md 12.6): runtime login nexora_purchasing_app, migrations as the owner through
# ConnectionStrings:DatabaseOwner; its service client calls Party, Accounting Configuration, Inventory, User Administration and Configuration.
Write-NexoraStep 'Purchasing service connection strings (runtime role + owner) and service client secret'
$purchasingPassword = Get-NexoraCredential 'PurchasingAppPostgresPassword'
if (-not $purchasingPassword) { throw 'No PurchasingAppPostgresPassword in credentials.json. Run setup-postgres.ps1 first.' }
Set-UserSecrets $purchasingProject @{
    'ConnectionStrings:Database'      = (Get-DbConnection $NexoraPurchasingDatabase $NexoraPurchasingAppRole $purchasingPassword)
    'ConnectionStrings:DatabaseOwner' = (Get-DbConnection $NexoraPurchasingDatabase)
    'ConnectionStrings:RabbitMq'      = $rabbitConnection
    'ConnectionStrings:Redis'         = $redisConnection
    'ServiceIdentity:ClientSecret'    = $purchasingClientSecret
}
Write-NexoraOk "Database ($NexoraPurchasingAppRole), DatabaseOwner, RabbitMq, Redis, service client secret set"

# Sales (Phase 4 C8a, Phase4_Database_Design.md 18.8): runtime login nexora_sales_app, migrations as the owner through
# ConnectionStrings:DatabaseOwner; its service client calls Party, Accounting Configuration, Inventory, User Administration and Configuration.
Write-NexoraStep 'Sales service connection strings (runtime role + owner) and service client secret'
$salesPassword = Get-NexoraCredential 'SalesAppPostgresPassword'
if (-not $salesPassword) { throw 'No SalesAppPostgresPassword in credentials.json. Run setup-postgres.ps1 first.' }
Set-UserSecrets $salesProject @{
    'ConnectionStrings:Database'      = (Get-DbConnection $NexoraSalesDatabase $NexoraSalesAppRole $salesPassword)
    'ConnectionStrings:DatabaseOwner' = (Get-DbConnection $NexoraSalesDatabase)
    'ConnectionStrings:RabbitMq'      = $rabbitConnection
    'ConnectionStrings:Redis'         = $redisConnection
    'ServiceIdentity:ClientSecret'    = $salesClientSecret
}
Write-NexoraOk "Database ($NexoraSalesAppRole), DatabaseOwner, RabbitMq, Redis, service client secret set"
Write-NexoraStep "Gateway port override ($NexoraGatewayPort)"
Set-UserSecrets $gatewayProject @{ 'Kestrel:Endpoints:Http:Url' = "http://localhost:$NexoraGatewayPort" }
Write-NexoraOk "Gateway will listen on http://localhost:$NexoraGatewayPort"

# Every validator gets every public key of the manifest (old and new during a rotation). The Phase 0 dotnet
# user-jwts keys are removed: tokens now come only from the Identity Service.
Write-NexoraStep 'Public signing keys for the gateway and every service'
$publicKeys = @{}
$i = 0
foreach ($key in @($manifest.keys)) {
    $publicKeys["Authentication:SigningKeys:${i}:KeyId"] = $key.keyId
    $publicKeys["Authentication:SigningKeys:${i}:PublicKeyPath"] = $key.publicKeyPath
    $i++
}
$targets = @(
    @{ Name = 'Gateway'; Project = $gatewayProject }, @{ Name = 'Sample'; Project = $sampleProject },
    @{ Name = 'Audit'; Project = $auditProject }, @{ Name = 'User Administration'; Project = $userAdminProject },
    @{ Name = 'Identity'; Project = $identityProject }, @{ Name = 'Configuration'; Project = $configProject },
    @{ Name = 'Accounting Configuration'; Project = $acctCfgProject }, @{ Name = 'Accounting Engine'; Project = $engineProject },
    @{ Name = 'Workflow'; Project = $workflowProject }, @{ Name = 'Reporting'; Project = $reportingProject },
    @{ Name = 'Notification'; Project = $notificationProject }, @{ Name = 'Document'; Project = $documentProject },
    @{ Name = 'Party'; Project = $partyProject }, @{ Name = 'Inventory'; Project = $inventoryProject },
    @{ Name = 'Purchasing'; Project = $purchasingProject }, @{ Name = 'Sales'; Project = $salesProject })
foreach ($target in $targets) {
    $stale = Remove-UserSecrets $target.Project @('Authentication:SigningKeys:', 'Authentication:Schemes:Bearer:')
    Set-UserSecrets $target.Project $publicKeys
    Write-NexoraOk ("{0}: {1} public key(s) set{2}" -f $target.Name, $i, $(if ($stale) { ", $stale stale entr(ies) removed" } else { '' }))
}

Write-NexoraStep 'Frontend API URL (App/.env.local, git-ignored)'
$envLocal = Join-Path $NexoraRepoRoot 'App\.env.local'
# No BOM: Windows PowerShell's '-Encoding utf8' adds one, and Vite then reads the key as '<BOM>VITE_API_BASE_URL',
# silently falling back to the port in .env.
[IO.File]::WriteAllText($envLocal, "VITE_API_BASE_URL=http://localhost:$NexoraGatewayPort`r`n", (New-Object Text.UTF8Encoding $false))
Write-NexoraOk $envLocal

Write-Host ''
Write-Host 'Tokens now come from the Identity Service: POST http://localhost:17000/api/auth/login.'
Write-Host 'The bootstrap administrator (admin) starts with the temporary password stored in credentials.json'
Write-Host '(IdentityBootstrapAdminPassword) and must change it at the first login.'
