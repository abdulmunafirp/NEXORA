<#
.SYNOPSIS
    Static checks of the frontend security and architecture rules (IdentityAndAuthentication.md §1.13, frontend
    Baseline). Complements `npm run lint` (30-line functions, no console) and `npm run build` (strict types).

.DESCRIPTION
    Scans App/src (TypeScript/TSX, comment lines ignored) and fails when:
      - a token could be persisted or exposed: localStorage, sessionStorage, document.cookie, indexedDB
      - unsafe DOM/code APIs are used: dangerouslySetInnerHTML, innerHTML/outerHTML assignment, eval, new Function
      - /api/auth/* is called outside domains/authentication/services (only AuthService knows the login mechanism)
      - fetch( is used outside shared/api/httpClient.ts (UI and services go through the HTTP client)
      - credentials: 'include' appears outside the HTTP client (cookies only for the auth calls)
      - app/routes.json differs from User Administration's embedded copy, or a page in app/router/routeConfig.tsx is
        missing from routes.json or declares a different permission, or a routes.json route has no page (route
        registry, S4-Q2)
      - a menu screen has no help content or no help icon, the help registry names a non-menu route, or the
        dashboard / a shell-only page shows the help icon (Phase1_ScreenHelp_Plan.md)
    Exit code = number of violations. Not a unit test (CLAUDE.md): a static rule check, like lint.

    Usage: powershell -ExecutionPolicy Bypass -File tests\frontend\Check-FrontendRules.ps1

    Author: admin@nexroa.com
    Copyright: (c) 2026 NEXORA
#>
$ErrorActionPreference = 'Stop'
$src = (Resolve-Path (Join-Path $PSScriptRoot '..\..\App\src')).Path

$rules = @(
    @{ Name = 'browser storage or readable cookies'; Pattern = '\b(localStorage|sessionStorage|indexedDB)\b|document\.cookie'; Allowed = @() },
    @{ Name = 'unsafe HTML or dynamic code'; Pattern = 'dangerouslySetInnerHTML|\.(innerHTML|outerHTML)\s*=|\beval\s*\(|new\s+Function\s*\('; Allowed = @() },
    @{ Name = '/api/auth called outside the authentication service'; Pattern = '/api/auth'; Allowed = @('domains\authentication\services\') },
    @{ Name = 'fetch outside the HTTP client'; Pattern = '\bfetch\s*\('; Allowed = @('shared\api\httpClient.ts') },
    @{ Name = "credentials 'include' outside the HTTP client"; Pattern = "credentials\s*:\s*'include'"; Allowed = @('shared\api\httpClient.ts') }
)

$violations = New-Object System.Collections.Generic.List[string]
$files = Get-ChildItem $src -Recurse -File -Include *.ts, *.tsx
foreach ($file in $files) {
    $relative = $file.FullName.Substring($src.Length + 1)
    $lines = @(Get-Content $file.FullName)
    for ($i = 0; $i -lt $lines.Count; $i++) {
        $line = $lines[$i].Trim()
        if ($line -match '^(//|\*|/\*|\{/\*)') { continue }   # comments may name the forbidden APIs
        foreach ($rule in $rules) {
            if ($line -notmatch $rule.Pattern) { continue }
            if (@($rule.Allowed | Where-Object { $relative.StartsWith($_) -or $relative -eq $_ }).Count -gt 0) { continue }
            $violations.Add("${relative}:$($i + 1): $($rule.Name): $line")
        }
    }
}

# ---- Route registry (RolePermissionManagement.md §1.2, S4-Q2) ---------------------------------------------------------
# app/routes.json is the source; User Administration embeds a byte-identical copy to validate menu routes. Every page in
# app/router/routeConfig.tsx (except the shell-only pages) must be listed there with the same permission.
$registryPath = Join-Path $src 'app\routes.json'
$embeddedPath = (Resolve-Path (Join-Path $PSScriptRoot '..\..\Api\src\Services\UserAdmin\Nexora.UserAdmin.Infrastructure\Navigation\routes.json')).Path
if ((Get-FileHash $registryPath).Hash -ne (Get-FileHash $embeddedPath).Hash) {
    $violations.Add("app\routes.json: route registry differs from the User Administration copy ($embeddedPath)")
}
$registry = @{}
foreach ($entry in (Get-Content $registryPath -Raw | ConvertFrom-Json).routes) { $registry[$entry.path] = "$($entry.permission)" }
$routeConfig = Get-Content (Join-Path $src 'app\router\routeConfig.tsx') -Raw
$shellOnly = @([regex]::Match($routeConfig, 'shellOnlyRoutes[^=]*=\s*\[([^\]]*)\]').Groups[1].Value | Select-String -Pattern "'([^']+)'" -AllMatches | ForEach-Object { $_.Matches } | ForEach-Object { $_.Groups[1].Value })
$implemented = New-Object System.Collections.Generic.HashSet[string]
foreach ($match in [regex]::Matches($routeConfig, "(?s)path:\s*'([^']+)'(.*?)(?=path:\s*'|\];)")) {
    $path = $match.Groups[1].Value
    [void]$implemented.Add($path)
    if ($shellOnly -contains $path) { continue }
    $permission = [regex]::Match($match.Groups[2].Value, "requiredPermission:\s*'([^']+)'").Groups[1].Value
    if (-not $registry.ContainsKey($path)) { $violations.Add("app\router\routeConfig.tsx: route '$path' is not listed in app\routes.json"); continue }
    if ($registry[$path] -cne $permission) {
        $violations.Add("app\router\routeConfig.tsx: route '$path' requires '$permission' but app\routes.json says '$($registry[$path])'")
    }
}
foreach ($path in $registry.Keys) {
    if (-not $implemented.Contains($path)) { $violations.Add("app\routes.json: route '$path' has no page in app\router\routeConfig.tsx") }
}

# ---- Screen help (Phase1_ScreenHelp_Plan.md) ---------------------------------------------------------------------------
# Every menu screen (routes.json without the Overview dashboard '/') needs help content in domains\help\helpRegistry.ts
# and shows <ScreenHelpButton /> in its page; the registry names menu routes only, and non-menu pages (the dashboard,
# shell-only pages) never show the help icon.
function Get-PageFile([string] $path) {
    $module = [regex]::Match($routeConfig, "(?s)path:\s*'$([regex]::Escape($path))'.*?import\('@/([^']+)'\)").Groups[1].Value
    if (-not $module) { return $null }
    return Join-Path $src ($module.Replace('/', '\') + '.tsx')
}
$helpRegistry = Get-Content (Join-Path $src 'domains\help\helpRegistry.ts') -Raw
$helpRoutes = @([regex]::Matches($helpRegistry, "(?m)^\s*'(/[^']*)'\s*:") | ForEach-Object { $_.Groups[1].Value })
$menuRoutes = @($registry.Keys | Where-Object { $_ -ne '/' })
foreach ($path in $menuRoutes) {
    if ($helpRoutes -notcontains $path) { $violations.Add("domains\help\helpRegistry.ts: menu screen '$path' has no help content") }
    $pageFile = Get-PageFile $path
    if ($pageFile -and -not ((Get-Content $pageFile -Raw) -match '<ScreenHelpButton')) {
        $violations.Add("$($pageFile.Substring($src.Length + 1)): menu screen '$path' does not show <ScreenHelpButton /> in its page header")
    }
}
foreach ($path in $helpRoutes) {
    if ($menuRoutes -notcontains $path) { $violations.Add("domains\help\helpRegistry.ts: '$path' is not a menu screen (only menu screens get help)") }
}
foreach ($path in @('/') + $shellOnly) {
    $pageFile = Get-PageFile $path
    if ($pageFile -and ((Get-Content $pageFile -Raw) -match 'ScreenHelpButton')) {
        $violations.Add("$($pageFile.Substring($src.Length + 1)): '$path' is not a menu screen and must not show the help icon")
    }
}

Write-Host "Frontend rule check: $($files.Count) files scanned, route registry: $($registry.Count) routes, screen help: $($helpRoutes.Count) menu screens" -ForegroundColor Cyan
if ($violations.Count -eq 0) {
    Write-Host '  0 violations' -ForegroundColor Green
}
else {
    $violations | ForEach-Object { Write-Host "  $_" -ForegroundColor Red }
}
exit $violations.Count
