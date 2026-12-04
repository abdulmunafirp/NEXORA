<#
.SYNOPSIS
    Data-table runtime tests (Phase1_DataTable_Plan.md, checkpoint C1). Dot-sourced by Invoke-RuntimeTests.ps1.

.DESCRIPTION
    DT-01..DT-07: server-side sorting (whitelisted fields, stable tie-breaker), column searches, filters and table
    search on the user list, the audit search and the own login history; invalid sort/search parameters (400); the
    export endpoints (users, audit records, own login history, roles, unit types, settings): same criteria as the list,
    export permission enforced by the server (403 without it), every export audited with filters and row count; the
    Export:MaxRows cap (truncated flag) and its startup validation; the six export permissions in the catalogue.

    Test users sign in with a PasswordHasher V3 hash written by SQL; passwords stay in variables and are never printed.

    Author: admin@nexroa.com
    Copyright: (c) 2026 NEXORA
#>

$dtTag = [guid]::NewGuid().ToString('N').Substring(0, 6)
$dt = @{}

function Get-DtScalar([string] $Sql, [string] $Database = 'nexora_useradmin') { Get-SqlScalar $Sql $Database }

function Get-DtCorrelation([string] $Case) { "rt-dt-$dtTag-$Case" }

# Calls an endpoint as the admin (default) or as $User, tagged with a correlation id (so its audit record can be found).
function Invoke-DtApi([string] $Url, [string] $Case, $User = $null) {
    $headers = @{ 'X-Correlation-ID' = (Get-DtCorrelation $Case) }
    if ($null -eq $User) { return Invoke-Api GET $Url $null $headers }
    $headers.Authorization = "Bearer $($User.Token)"
    Invoke-Api GET $Url $null $headers -NoAuth
}

function Get-DtAudit([string] $Action, [string] $Case, [string] $Field = 'rowCount') {
    Get-DtScalar "select coalesce(string_agg(metadata->>'$Field', ','), '') from audit.audit_records where action = '$Action' and correlation_id = '$(Get-DtCorrelation $Case)';" 'nexora_audit'
}

function Wait-DtAudit([string] $Action, [string] $Case, [string] $Expected, [string] $Field = 'rowCount') {
    Wait-Until { (Get-DtAudit $Action $Case $Field) -eq $Expected } 30 "audit record $Action ($Field = $Expected)"
}

function Assert-DtError($Response, [int] $Code, [string] $ErrorCode, [string] $What) {
    Assert-Equal $Code $Response.Code "$What status ($($Response.Body))"
    Assert-True (@($Response.Json.errors | ForEach-Object code) -contains $ErrorCode) "$What error code $ErrorCode ($($Response.Body))"
}

function Assert-Ordered([object[]] $Values, [switch] $Descending, [string] $What) {
    for ($i = 1; $i -lt $Values.Count; $i++) {
        $ok = if ($Descending) { $Values[$i - 1] -ge $Values[$i] } else { $Values[$i - 1] -le $Values[$i] }
        Assert-True $ok "$What order at position $i ('$($Values[$i - 1])' then '$($Values[$i])')"
    }
}

function New-DtUser([string] $Name, [string] $DisplayFirst) {
    $username = "rt.$dtTag.$Name"
    $body = @{ username = $username; email = "$username@rt.nexora.local"; firstName = $DisplayFirst; lastName = "DT$dtTag"; organizationIds = @($dt.Company); defaultOrganizationId = $dt.Company }
    $r = Invoke-Api POST "$UserAdminUrl/api/v1/users" ($body | ConvertTo-Json -Compress)
    Assert-Equal 201 $r.Code "create $username ($($r.Body))"
    $id = $r.Json.data.id
    Wait-Until { (Get-DtScalar "select identity_status from useradmin.users where id = '$id';") -eq 'Provisioned' } 30 "provisioning of $username"
    [pscustomobject]@{ Id = $id; Username = $username }
}

# A user whose role has the view permissions of every table but no export permission.
function Connect-DtViewer($User) {
    $role = (Invoke-Api POST "$UserAdminUrl/api/v1/roles" (@{ code = "RT_DT_VIEW_$dtTag".ToUpper(); name = "RT data table viewer $dtTag" } | ConvertTo-Json -Compress)).Json.data
    $keys = @('admin.user.view', 'admin.role.view', 'admin.organization.view', 'audit.record.view', 'config.setting.view')
    Assert-Equal 200 (Invoke-Api PUT "$UserAdminUrl/api/v1/roles/$($role.id)/permissions" (@{ permissionKeys = $keys; rowVersion = $role.rowVersion } | ConvertTo-Json -Compress)).Code 'viewer permissions'
    Assert-Equal 200 (Invoke-Api PUT "$UserAdminUrl/api/v1/users/$($User.Id)/roles" (@{ organizationId = $dt.Company; roleIds = @($role.id) } | ConvertTo-Json -Compress)).Code 'viewer role'
    $password = New-PolicyPassword
    Invoke-Sql "update identity.user_credentials set password_hash = '$(New-PasswordHashV3 $password)', must_change_password = false where user_id = '$($User.Id)';" -Database 'nexora_identity' | Out-Null
    Assert-Equal 401 (Invoke-Login $User.Username "$password-wrong").Code 'one failed login (own history)'
    $login = Invoke-Login $User.Username $password
    Assert-Equal 200 $login.Code "login of $($User.Username)"
    $User | Add-Member -NotePropertyName Token -NotePropertyValue $login.Json.data.accessToken -Force
    return $User
}

function Get-AuditWindow {
    $to = (Get-Date).ToUniversalTime().AddMinutes(5).ToString('o')
    $from = (Get-Date).ToUniversalTime().AddHours(-2).ToString('o')
    "from=$([uri]::EscapeDataString($from))&to=$([uri]::EscapeDataString($to))"
}

Write-Host "`n[DT] Data tables: sorting, searching, filtering and export" -ForegroundColor Cyan

Invoke-TestCase 'DT-01' 'User list: sort by whitelisted fields (stable paging), column searches, identity status filter, invalid parameters 400' {
    $dt.Company = Get-DtScalar "select id from useradmin.organization_units where code = 'NEXORA-TRADING';"
    # Display names sort in the opposite order to the usernames.
    $dt.Alpha = New-DtUser 'alpha' 'Zulu'
    $dt.Bravo = New-DtUser 'bravo' 'Yankee'
    $dt.Charlie = New-DtUser 'charlie' 'Xray'
    $users = "$GatewayUrl/api/v1/users"

    $r = Invoke-Api GET "$users`?username=$dtTag&sortBy=username&sortDirection=desc"
    Assert-Equal 200 $r.Code "sorted list ($($r.Body))"
    Assert-Equal 3 $r.Json.data.totalCount 'column search on username'
    Assert-Equal "rt.$dtTag.charlie,rt.$dtTag.bravo,rt.$dtTag.alpha" (@($r.Json.data.items | ForEach-Object username) -join ',') 'username descending'

    $r = Invoke-Api GET "$users`?search=$dtTag&sortBy=displayName"
    Assert-Equal "rt.$dtTag.charlie,rt.$dtTag.bravo,rt.$dtTag.alpha" (@($r.Json.data.items | ForEach-Object username) -join ',') 'display name ascending (Xray, Yankee, Zulu)'

    Assert-Equal "rt.$dtTag.bravo" (@((Invoke-Api GET "$users`?displayName=yankee%20dt$dtTag").Json.data.items | ForEach-Object username) -join ',') 'column search on display name (case-insensitive)'
    Assert-Equal "rt.$dtTag.alpha" (@((Invoke-Api GET "$users`?email=alpha&username=$dtTag").Json.data.items | ForEach-Object username) -join ',') 'column search on email'
    Assert-Equal 3 (Invoke-Api GET "$users`?username=$dtTag&identityStatus=Provisioned").Json.data.totalCount 'identity status filter'
    Assert-Equal 0 (Invoke-Api GET "$users`?username=$dtTag&identityStatus=Pending").Json.data.totalCount 'identity status filter (none pending)'
    Assert-Equal 0 (Invoke-Api GET "$users`?username=$dtTag%25").Json.data.totalCount 'search wildcards are matched literally'

    $pages = foreach ($p in 1..3) { (Invoke-Api GET "$users`?username=$dtTag&sortBy=active&pageSize=1&pageNumber=$p").Json.data.items[0].username }
    Assert-Equal 3 (@($pages | Sort-Object -Unique)).Count 'equal sort keys page without repeats (id tie-breaker)'

    Assert-DtError (Invoke-Api GET "$users`?sortBy=passwordHash") 400 'sort_invalid' 'unknown sort field'
    Assert-DtError (Invoke-Api GET "$users`?sortDirection=up") 400 'sort_invalid' 'unknown sort direction'
    Assert-Equal 400 (Invoke-Api GET "$users`?search=$('x' * 201)").Code 'search longer than 200 characters'
    Assert-DtError (Invoke-Api GET "$users`?identityStatus=Unknown") 400 'user.identity_status_invalid' 'unknown identity status'
}

Invoke-TestCase 'DT-02' 'User export: same criteria and order as the list, admin.user.export enforced (403), export audited with filters and row count' {
    $r = Invoke-DtApi "$GatewayUrl/api/v1/users/export?username=$dtTag&sortBy=username" '02'
    Assert-Equal 200 $r.Code "export through the gateway ($($r.Body))"
    Assert-Equal "rt.$dtTag.alpha,rt.$dtTag.bravo,rt.$dtTag.charlie" (@($r.Json.data.rows | ForEach-Object username) -join ',') 'rows in the requested order'
    Assert-Equal '3|False|10000' "$($r.Json.data.totalCount)|$($r.Json.data.truncated)|$($r.Json.data.maxRows)" 'total, not truncated, configured cap'
    Wait-DtAudit 'admin.user.exported' '02' '3'
    Assert-Equal $dtTag (Get-DtAudit 'admin.user.exported' '02' 'username') 'filters recorded in the audit metadata'

    $dt.Viewer = Connect-DtViewer $dt.Alpha
    Assert-Equal 200 (Invoke-DtApi "$UserAdminUrl/api/v1/users?username=$dtTag" '02v' $dt.Viewer).Code 'viewer may list'
    Assert-DtError (Invoke-DtApi "$UserAdminUrl/api/v1/users/export?username=$dtTag" '02v' $dt.Viewer) 403 'FORBIDDEN' 'export without admin.user.export'
    Assert-DtError (Invoke-DtApi "$UserAdminUrl/api/v1/users/export?sortBy=nope" '02x') 400 'sort_invalid' 'export validates like the list'
}

Invoke-TestCase 'DT-03' 'Audit search: sort by occurredAt/outcome, table search, invalid sort 400; export with the same criteria, permission enforced, audited' {
    $window = Get-AuditWindow
    $records = "$AuditUrl/api/v1/audit/records"
    Wait-Until { (Invoke-Api GET "$records`?$window&search=$dtTag").Json.data.totalCount -ge 3 } 30 'creation records of the test users are searchable'

    $r = Invoke-Api GET "$records`?$window&search=$dtTag&pageSize=100"
    Assert-True (@($r.Json.data.items | Where-Object { "$($_.summary) $($_.action) $($_.entityId) $($_.username)" -notmatch [regex]::Escape($dtTag) }).Count -eq 0) 'every hit contains the search text (summary, action, entity id or acting username)'
    $asc = Invoke-Api GET "$records`?$window&search=$dtTag&sortBy=occurredAt&sortDirection=asc&pageSize=100"
    Assert-Ordered (@($asc.Json.data.items | ForEach-Object { [DateTimeOffset]$_.occurredAt })) -What 'occurredAt ascending'
    $byOutcome = Invoke-Api GET "$records`?$window&sortBy=outcome&sortDirection=desc&pageSize=100"
    Assert-Ordered (@($byOutcome.Json.data.items | ForEach-Object outcome)) -Descending -What 'outcome descending'
    Assert-DtError (Invoke-Api GET "$records`?$window&sortBy=recordHash") 400 'sort_invalid' 'unknown audit sort field'

    $e = Invoke-DtApi "$GatewayUrl/api/v1/audit/records/export?$window&search=$dtTag&sortBy=occurredAt&sortDirection=asc" '03'
    Assert-Equal 200 $e.Code "audit export ($($e.Body))"
    Assert-Equal "$($e.Json.data.totalCount)" "$(@($e.Json.data.rows).Count)" 'all matching rows exported (below the cap)'
    Assert-Equal 'False' "$($e.Json.data.truncated)" 'not truncated'
    Wait-DtAudit 'audit.records.exported' '03' "$($e.Json.data.totalCount)"
    Assert-DtError (Invoke-DtApi "$AuditUrl/api/v1/audit/records/export?$window" '03v' $dt.Viewer) 403 'FORBIDDEN' 'export without audit.record.export'
}

Invoke-TestCase 'DT-04' 'Own login history: result filter, sort, search; export of own rows only (no extra permission), audited' {
    $mine = "$GatewayUrl/api/v1/me/login-history"
    $r = Invoke-DtApi "$mine`?sortBy=result&sortDirection=asc" '04' $dt.Viewer
    Assert-Equal 200 $r.Code "own history ($($r.Body))"
    Assert-Equal 'InvalidCredentials,Succeeded' (@($r.Json.data.items | ForEach-Object result) -join ',') 'failed and successful login, sorted by result'
    Assert-Equal 'Succeeded' (@((Invoke-DtApi "$mine`?result=Succeeded" '04' $dt.Viewer).Json.data.items | ForEach-Object result) -join ',') 'result filter'
    Assert-Equal 0 (Invoke-DtApi "$mine`?search=no-such-browser-$dtTag" '04' $dt.Viewer).Json.data.totalCount 'table search (IP address / browser)'
    Assert-DtError (Invoke-DtApi "$mine`?sortBy=userAgentHash" '04' $dt.Viewer) 400 'sort_invalid' 'unknown sort field'

    $e = Invoke-DtApi "$mine/export?sortBy=occurredAt&sortDirection=desc" '04e' $dt.Viewer
    Assert-Equal 200 $e.Code "own export through the gateway ($($e.Body))"
    Assert-Equal 2 @($e.Json.data.rows).Count 'both own attempts'
    Assert-True (@($e.Json.data.rows | Where-Object { "$($_.userId)" -ne "$($dt.Viewer.Id)" }).Count -eq 0) 'only own rows'
    Wait-DtAudit 'auth.login-history.exported' '04e' '2'
}

Invoke-TestCase 'DT-05' 'Role, unit-type and settings exports: complete lists for an exporter, 403 for a viewer, each export audited' {
    $cases = @(
        @{ Url = "$UserAdminUrl/api/v1/roles/export"; Action = 'admin.role.exported'; Case = '05r' },
        @{ Url = "$UserAdminUrl/api/v1/organization-unit-types/export"; Action = 'admin.organization-unit-type.exported'; Case = '05t' },
        @{ Url = "$ConfigUrl/api/v1/settings/export"; Action = 'config.settings.exported'; Case = '05s' }
    )
    foreach ($c in $cases) {
        $r = Invoke-DtApi $c.Url $c.Case
        Assert-Equal 200 $r.Code "$($c.Action) ($($r.Body))"
        Assert-True (@($r.Json.data.rows).Count -gt 0) "$($c.Action): rows"
        Assert-Equal "$($r.Json.data.totalCount)|False" "$(@($r.Json.data.rows).Count)|$($r.Json.data.truncated)" "$($c.Action): complete"
        Wait-DtAudit $c.Action $c.Case "$($r.Json.data.totalCount)"
        Assert-DtError (Invoke-DtApi $c.Url "$($c.Case)v" $dt.Viewer) 403 'FORBIDDEN' "$($c.Action) without the export permission"
    }
}

Invoke-TestCase 'DT-06' 'Export cap: Export:MaxRows=2 cuts the export off and flags it (audited as truncated); an invalid cap stops the service at startup' {
    $configProject = Join-Path $NexoraApiRoot 'src\Services\Configuration\Nexora.Configuration.Api'
    Stop-TestService $script:configService
    Wait-Until { -not (Test-NexoraPortInUse 7141) } 30 'Configuration stopped'
    try {
        $invalid = @{} + $testRetries
        $invalid['Export__MaxRows'] = '0'
        $failed = $false
        try { $script:configService = Start-TestService 'config-invalid-cap' $configProject 7141 $invalid } catch { $failed = $_.Exception.Message -match 'exited during startup' }
        if (-not $failed) { Stop-TestService $script:configService; Wait-Until { -not (Test-NexoraPortInUse 7141) } 30 'Configuration stopped' }
        Assert-True $failed 'Export:MaxRows=0 is rejected at startup'

        $capped = @{} + $testRetries
        $capped['Export__MaxRows'] = '2'
        $script:configService = Start-TestService 'config-capped' $configProject 7141 $capped
        Wait-Until { (Invoke-Api GET "$ConfigUrl/health/ready" -NoAuth).Code -eq 200 } 60 'capped Configuration readiness'
        $r = Invoke-DtApi "$ConfigUrl/api/v1/settings/export" '06'
        Assert-Equal 200 $r.Code "capped export ($($r.Body))"
        Assert-Equal '2|True|2' "$(@($r.Json.data.rows).Count)|$($r.Json.data.truncated)|$($r.Json.data.maxRows)" 'two rows, truncated, cap reported'
        Assert-True ([int]$r.Json.data.totalCount -gt 2) 'total count of all matching rows'
        Wait-DtAudit 'config.settings.exported' '06' 'true' 'truncated'
    }
    finally {
        Stop-TestService $script:configService
        Wait-Until { -not (Test-NexoraPortInUse 7141) } 30 'Configuration stopped'
        $script:configService = Start-TestService 'config' $configProject 7141 $testRetries
        Wait-Until { (Invoke-Api GET "$ConfigUrl/health/ready" -NoAuth).Code -eq 200 } 60 'Configuration readiness'
    }
}

Invoke-TestCase 'DT-07' 'Catalogue: the export permissions are registered by their owners and active' {
    $expected = 'admin.organization.export|nexora-useradmin;admin.role.export|nexora-useradmin;admin.user.export|nexora-useradmin;audit.record.export|nexora-audit;config.setting.export|nexora-config'
    # Phase 1 data-table exports only; later modules' export keys are checked by their own suites (e.g. AC-02).
    $actual = Get-DtScalar "select string_agg(key||'|'||owner_service, ';' order by key) from useradmin.permissions where key like '%.export' and active and owner_service not like 'rt-svc-%' and module in ('admin', 'audit', 'config');"
    Assert-Equal $expected $actual 'export permissions and owners'
}
