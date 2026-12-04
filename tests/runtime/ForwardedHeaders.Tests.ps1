<#
.SYNOPSIS
    Forwarded-headers runtime tests: per-client rate limiting behind a trusted proxy, spoofing protection and
    fail-fast configuration. Restarts the gateway with different settings, then restores the runner's gateway.
    Dot-sourced by Invoke-RuntimeTests.ps1.

    The test client connects over loopback, so "trusting loopback" simulates a reverse proxy on the same host.

    Author: admin@nexroa.com
    Copyright: (c) 2026 NEXORA
#>

$gatewayProject = Join-Path $NexoraApiRoot 'src\Gateway\Nexora.Gateway'

function Restart-Gateway([hashtable] $Settings) {
    Stop-TestService $script:gateway
    Wait-Until { -not (Test-NexoraPortInUse $NexoraGatewayPort) } 30 'gateway port to be released'
    $environment = @{ ASPNETCORE_ENVIRONMENT = 'Development' }
    foreach ($k in $Settings.Keys) { $environment[$k] = $Settings[$k] }
    $script:gateway = Start-TestService 'gateway' $gatewayProject $NexoraGatewayPort $environment
}

# Sends one concurrent burst: $PerClient requests for each X-Forwarded-For value. Returns allowed / limited counts per client.
# The limiter uses fixed 1-second windows per client and resource (/api/{version}/{resource}); a window starts when the
# gateway receives the partition's first request. Each attempt therefore targets a resource no earlier request used, so
# its window starts with the burst itself – also when the forwarded header is ignored and all requests share one client
# address (FH-03). A burst that completes within 800 ms of its start lies inside one window; a slower one is repeated on
# a new resource. (The former re-alignment to the client's own clock could start a repeat just before the gateway's
# window boundary – 21 allowed instead of 20.) The unknown resource answers 404: allowed = every answer that is not 429.
function Invoke-ClientBurst([string[]] $Clients, [int] $PerClient) {
    Add-Type -AssemblyName System.Net.Http
    Invoke-Api GET "$GatewayUrl/api/v1/me/permissions" | Out-Null   # warm the gateway on another resource
    foreach ($attempt in 1..3) {
        $url = "$GatewayUrl/api/v1/rt-burst-$([guid]::NewGuid().ToString('N'))"
        $start = [DateTime]::UtcNow
        $result = Send-ClientBurst $Clients $PerClient $url
        $took = ([DateTime]::UtcNow - $start).TotalMilliseconds
        if ($took -lt 800) { return $result }
        Write-Host "    burst took $([int]$took) ms (window 1 s) - repeating on a fresh resource" -ForegroundColor DarkYellow
    }
    return $result
}
function Send-ClientBurst([string[]] $Clients, [int] $PerClient, [string] $Url) {
    $client = New-Object System.Net.Http.HttpClient
    try {
        $client.DefaultRequestHeaders.Authorization = New-Object System.Net.Http.Headers.AuthenticationHeaderValue('Bearer', $Token)
        $tasks = @()
        foreach ($ip in $Clients) {
            foreach ($i in 1..$PerClient) {
                $request = New-Object System.Net.Http.HttpRequestMessage([System.Net.Http.HttpMethod]::Get, $Url)
                $request.Headers.Add('X-Forwarded-For', $ip)
                $tasks += [pscustomobject]@{ Client = $ip; Task = $client.SendAsync($request) }
            }
        }
        [Threading.Tasks.Task]::WaitAll([Threading.Tasks.Task[]]@($tasks | ForEach-Object { $_.Task }))
        $result = @{}
        foreach ($ip in $Clients) {
            $codes = @($tasks | Where-Object { $_.Client -eq $ip } | ForEach-Object { [int]$_.Task.Result.StatusCode })
            $result[$ip] = [pscustomobject]@{ Ok = @($codes | Where-Object { $_ -ne 429 }).Count; Limited = @($codes | Where-Object { $_ -eq 429 }).Count }
        }
        return $result
    }
    finally { $client.Dispose() }
}
function Get-LoggedClientIps { @(Get-ServiceLog 'gateway' | Select-String -Pattern '"clientIp":"([^"]+)"' -AllMatches | ForEach-Object { $_.Matches[0].Groups[1].Value } | Sort-Object -Unique) }

$clientA = '203.0.113.10'
$clientB = '203.0.113.20'

Write-Host "`n[FH] Forwarded headers" -ForegroundColor Cyan

Invoke-TestCase 'FH-01' 'Disabled (default): X-Forwarded-For is ignored; all requests share the connection quota' {
    Restart-Gateway @{}   # a fresh limiter: earlier suites already used this client's sample-items window
    $r = Invoke-ClientBurst @($clientA, $clientB) 15
    Assert-Equal 20 ($r[$clientA].Ok + $r[$clientB].Ok) 'allowed across both spoofed clients'
    Assert-Equal 10 ($r[$clientA].Limited + $r[$clientB].Limited) 'rejected'
    Assert-True (-not ((Get-LoggedClientIps) -contains $clientA)) 'forwarded address not used'
}

Invoke-TestCase 'FH-02' 'Enabled behind a trusted proxy: each forwarded client gets its own quota and is logged' {
    Restart-Gateway @{ ForwardedHeaders__Enabled = 'true'; ForwardedHeaders__KnownNetworks__0 = '127.0.0.0/8'; ForwardedHeaders__KnownNetworks__1 = '::1/128' }
    $r = Invoke-ClientBurst @($clientA, $clientB) 25
    foreach ($ip in $clientA, $clientB) {
        Assert-Equal 20 $r[$ip].Ok "allowed for $ip"
        Assert-Equal 5 $r[$ip].Limited "rejected for $ip"
    }
    $logged = Get-LoggedClientIps
    Assert-True (($logged -contains $clientA) -and ($logged -contains $clientB)) "request log clientIp ($($logged -join ', '))"
}

Invoke-TestCase 'FH-03' 'Enabled but the sender is not a trusted proxy: forwarded header ignored (no IP spoofing)' {
    Restart-Gateway @{ ForwardedHeaders__Enabled = 'true'; ForwardedHeaders__KnownNetworks__0 = '10.0.0.0/8' }
    $r = Invoke-ClientBurst @($clientA, $clientB) 15
    Assert-Equal 20 ($r[$clientA].Ok + $r[$clientB].Ok) 'allowed across both spoofed clients'
    Assert-True (-not ((Get-LoggedClientIps) -contains $clientA)) 'spoofed address not used'
}

Invoke-TestCase 'FH-04' 'Enabled without trusted proxies, or with an invalid network: startup fails with a clear message' {
    foreach ($case in @(
            @{ Settings = @{ ForwardedHeaders__Enabled = 'true' }; Expect = 'no KnownProxies or KnownNetworks' },
            @{ Settings = @{ ForwardedHeaders__Enabled = 'true'; ForwardedHeaders__KnownNetworks__0 = '10.0.0.0/99' }; Expect = 'invalid CIDR network' })) {
        $failed = $false
        try { Restart-Gateway $case.Settings } catch { $failed = $_.Exception.Message -match 'exited during startup' }
        Assert-True $failed "gateway refused to start ($($case.Expect))"
        $text = (@(Get-ServiceLog 'gateway') + @(Get-Content (Join-Path $TestRunDir 'gateway.log.err') -ErrorAction SilentlyContinue)) -join "`n"
        Assert-True ($text -match [regex]::Escape($case.Expect)) "startup error names the problem ($($case.Expect))"
        $script:gateway = $null
    }
}

# Restore the runner's default gateway (forwarded headers disabled).
Restart-Gateway @{}
