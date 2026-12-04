<#
.SYNOPSIS
    Creates the local JWT signing key pair used by the Identity Service (IdentityAndAuthentication.md §1.3).

.DESCRIPTION
    - Generates an RSA 3072-bit key pair with a key id (kid) under %LOCALAPPDATA%\Nexora\local-dev\keys\:
        <kid>.private.pem  (PKCS#8, Identity Service only)
        <kid>.public.pem   (SubjectPublicKeyInfo, gateway and every service)
    - Records the keys and the active kid in keys\keys.json.
    - Idempotent: when an active key exists nothing is generated. Use -Rotate to add a new key and make it active
      (the previous public key stays listed, so tokens signed with it remain valid until they expire).
    - Keys are never written into the repository. The key paths are written to the services' user secrets by
      configure-secrets.ps1.

    Run it yourself or from the setup flow:
        powershell -ExecutionPolicy Bypass -File tools\local-dev\setup-jwt-keys.ps1 [-Rotate]

    Author: admin@nexroa.com
    Copyright: (c) 2026 NEXORA
#>
param(
    [switch] $Rotate
)

. (Join-Path $PSScriptRoot 'common.ps1')

$keyDir = Join-Path $NexoraStateDir 'keys'
$manifestPath = Join-Path $keyDir 'keys.json'
$generator = Join-Path $PSScriptRoot 'jwt-keygen\JwtKeyGen.cs'

function Get-KeyManifest {
    if (Test-Path $manifestPath) { return Get-Content $manifestPath -Raw | ConvertFrom-Json }
    return [pscustomobject]@{ activeKeyId = $null; keys = @() }
}

Initialize-NexoraStateDir
New-Item -ItemType Directory -Force $keyDir | Out-Null
$manifest = Get-KeyManifest

if ($manifest.activeKeyId -and -not $Rotate) {
    $active = @($manifest.keys) | Where-Object { $_.keyId -eq $manifest.activeKeyId } | Select-Object -First 1
    if ($active -and (Test-Path $active.privateKeyPath) -and (Test-Path $active.publicKeyPath)) {
        Write-NexoraOk "Active signing key '$($manifest.activeKeyId)' already exists; nothing generated (use -Rotate for a new key)"
        return
    }
    throw "keys.json names active key '$($manifest.activeKeyId)' but its files are missing in $keyDir. Restore them or run with -Rotate."
}

$keyId = 'nexora-{0}-{1}' -f (Get-Date -Format 'yyyyMMdd'), ([guid]::NewGuid().ToString('N').Substring(0, 6))
Write-NexoraStep "Generating RSA 3072-bit signing key '$keyId'"

$EAP = $ErrorActionPreference
$ErrorActionPreference = 'Continue'   # 'dotnet run' writes build progress to stderr
try { $output = & dotnet run $generator -- $keyDir $keyId 2>&1 | Out-String }
finally { $ErrorActionPreference = $EAP }
if ($LASTEXITCODE -ne 0) { throw "Key generation failed: $output" }

$privatePath = Join-Path $keyDir "$keyId.private.pem"
$publicPath = Join-Path $keyDir "$keyId.public.pem"
if (-not ((Test-Path $privatePath) -and (Test-Path $publicPath))) { throw "Key files were not created: $output" }

$entry = [pscustomobject]@{
    keyId          = $keyId
    createdAt      = (Get-Date).ToUniversalTime().ToString('o')
    privateKeyPath = $privatePath
    publicKeyPath  = $publicPath
}
$manifest = [pscustomobject]@{ activeKeyId = $keyId; keys = @(@($manifest.keys) + $entry) }
$manifest | ConvertTo-Json -Depth 4 | Set-Content -Path $manifestPath -Encoding UTF8

Write-NexoraOk "Private key: $privatePath"
Write-NexoraOk "Public key : $publicPath"
Write-NexoraOk "Active key id: $keyId (recorded in $manifestPath)"
if ($Rotate) {
    Write-NexoraWarn 'Rotation: run configure-secrets.ps1, restart the gateway and services first, then Identity; remove the old public key after 16 minutes (IdentityAndAuthentication.md §1.3).'
}
