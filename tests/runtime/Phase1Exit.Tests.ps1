<#
.SYNOPSIS
    Phase 1 exit criteria (docs/sprints/Phase1_Overview.md §5, S5-Q6). Dot-sourced by Invoke-RuntimeTests.ps1.

.DESCRIPTION
    One named test per exit criterion (EX-01..EX-10). The suite stands on its own: it creates its users through the
    public APIs (User Administration create, Identity temporary password, forced change), its own branch, role and
    items, and repeats the minimal assertion where another suite already proves a criterion in depth.

    The suite runs with -Suite Phase1Exit (or as part of All). Passwords and refresh-token values stay in variables and
    are never printed; EX-10 also checks that none of them reached an audit record.

    Author: admin@nexroa.com
    Copyright: (c) 2026 NEXORA
#>

$exTag = [guid]::NewGuid().ToString('N').Substring(0, 6)
$ex = @{ Secrets = New-Object System.Collections.Generic.List[string] }
$ex.Company = Get-SqlScalar "select id from useradmin.organization_units where code = 'NEXORA-TRADING';" 'nexora_useradmin'
$ex.DXB = Get-SqlScalar "select id from useradmin.organization_units where code = 'DXB';" 'nexora_useradmin'

function Assert-ExError($Response, [int] $Code, [string] $ErrorCode, [string] $What) {
    Assert-Equal $Code $Response.Code "$What status ($($Response.Body))"
    Assert-True (@($Response.Json.errors | ForEach-Object code) -contains $ErrorCode) "$What error code $ErrorCode ($($Response.Body))"
}

function Invoke-ExAs($User, [string] $Method, [string] $Url, [string] $Body = $null) {
    Invoke-Api $Method $Url $Body @{ Authorization = "Bearer $($User.Token)" } -NoAuth
}

# Gateway login; the gateway limits logins to 10/min/IP (Q11), so a 429 left by an earlier suite waits for the window.
function Invoke-GatewayLogin([string] $Username, [string] $Password) {
    $r = Invoke-Login $Username $Password -BaseUrl $GatewayUrl
    if ($r.Code -eq 429) {
        Start-Sleep -Seconds 61
        $r = Invoke-Login $Username $Password -BaseUrl $GatewayUrl
    }
    return $r
}

# The way an administrator onboards a user: create (User Administration) -> provisioned (Identity) -> temporary
# password (shown once) -> forced change at first login. Returns Id, Username, Password and a session token.
function New-ExUser([string] $Name) {
    $username = "rt.$exTag.$Name"
    $r = Invoke-Api POST "$GatewayUrl/api/v1/users" (@{ username = $username; email = "$username@rt.nexora.local"; firstName = 'RT'; lastName = $Name; organizationIds = @($ex.Company); defaultOrganizationId = $ex.Company } | ConvertTo-Json -Compress)
    Assert-Equal 201 $r.Code "create $username ($($r.Body))"
    $id = $r.Json.data.id
    Wait-Until { (Get-SqlScalar "select identity_status from useradmin.users where id = '$id';" 'nexora_useradmin') -eq 'Provisioned' } 30 "provisioning of $username"
    $temp = (Invoke-Api POST "$GatewayUrl/api/v1/identity/users/$id/temporary-password").Json.data.temporaryPassword
    Assert-True ([bool]$temp) "temporary password for $username"
    $ex.Secrets.Add($temp)
    $user = [pscustomobject]@{ Id = $id; Username = $username; Password = $null; Token = $null }
    Complete-ForcedChange $user $temp
    return $user
}

function Complete-ForcedChange($User, [string] $Temporary) {
    $new = New-PolicyPassword; $ex.Secrets.Add($new)
    $c = Invoke-Api POST "$IdentityUrl/api/auth/change-password" (@{ username = $User.Username; currentPassword = $Temporary; newPassword = $new; confirmPassword = $new } | ConvertTo-Json -Compress) -NoAuth
    Assert-Equal 200 $c.Code "forced change of $($User.Username) ($($c.Body))"
    $User.Password = $new
    $User.Token = $c.Json.data.accessToken
}

function Get-ExAuditCount([string] $Action, [string] $UserId) {
    [int](Get-SqlScalar "select count(*) from audit.audit_records where action = '$Action' and (entity_id = '$UserId' or user_id = '$UserId');" 'nexora_audit')
}

function Get-ExForgedTokens([string] $AccessToken) {
    $manifest = Get-Content (Join-Path $NexoraStateDir 'keys\keys.json') -Raw | ConvertFrom-Json
    $active = @($manifest.keys | Where-Object { $_.keyId -eq $manifest.activeKeyId })[0]
    $c = ConvertFrom-Jwt $AccessToken 1
    $prev = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    $out = dotnet run --no-build --project (Join-Path $PSScriptRoot 'TokenForge') -- $active.privateKeyPath $active.keyId $c.iss $c.aud $c.sub $c.sid $c.org 2>&1
    $ErrorActionPreference = $prev
    $tokens = @{}
    foreach ($l in $out) { if ("$l" -match '^([a-z0-9-]+)=(.*)$') { $tokens[$Matches[1]] = $Matches[2] } }
    return $tokens
}

function Get-ErrorSignature($Response) { "$($Response.Code)|$($Response.Json.errors[0].code)|$($Response.Json.errors[0].message)" }

Write-Host "`n[EX] Phase 1 exit criteria" -ForegroundColor Cyan

Invoke-TestCase 'EX-01' 'Login (gateway, as the React form does) returns an RS256 JWT from Identity; the gateway and every service validate signature, issuer, audience, lifetime and algorithm' {
    $ex.Main = New-ExUser 'main'
    $r = Invoke-GatewayLogin $ex.Main.Username $ex.Main.Password
    Assert-Equal 200 $r.Code "login through the gateway ($($r.Body))"
    $ex.Secrets.Add($r.Cookie)
    $ex.Main.Token = $r.Json.data.accessToken
    $manifest = Get-Content (Join-Path $NexoraStateDir 'keys\keys.json') -Raw | ConvertFrom-Json
    $h = ConvertFrom-Jwt $ex.Main.Token 0; $c = ConvertFrom-Jwt $ex.Main.Token 1
    Assert-Equal "RS256|at+jwt|$($manifest.activeKeyId)" "$($h.alg)|$($h.typ)|$($h.kid)" 'algorithm, type and key id'
    Assert-Equal "nexora-identity|nexora-api|900|$($ex.Main.Id)" "$($c.iss)|$($c.aud)|$($c.exp - $c.iat)|$($c.sub)" 'issuer, audience, 15-minute lifetime, subject'
    # 200 = accepted; 403 = accepted (authenticated) but the new user holds no permission yet.
    $targets = [ordered]@{ "$GatewayUrl/api/v1/me" = 200; "$UserAdminUrl/api/v1/me" = 200; "$IdentityUrl/api/v1/me/login-history" = 200
        "$SampleUrl/api/v1/sample-items" = 403; "$AuditUrl/api/v1/audit/records" = 403; "$ConfigUrl/api/v1/settings/effective" = 403 }
    foreach ($url in $targets.Keys) { Assert-Equal $targets[$url] (Invoke-ExAs $ex.Main GET $url).Code "valid token at $url" }
    $forged = Get-ExForgedTokens $ex.Main.Token
    foreach ($case in 'wrong-key', 'alg-none', 'hs256', 'wrong-issuer', 'wrong-audience', 'expired') { Assert-True ([bool]$forged[$case]) "TokenForge produced the $case token" }
    foreach ($url in $targets.Keys) {
        foreach ($case in 'wrong-key', 'alg-none', 'hs256', 'wrong-issuer', 'wrong-audience', 'expired') {
            Assert-Equal 401 (Invoke-Api GET $url -Headers @{ Authorization = "Bearer $($forged[$case])" } -NoAuth).Code "$case token at $url"
        }
    }
}

Invoke-TestCase 'EX-02' 'Locked and deactivated users are refused with the same generic message as a wrong password' {
    $generic = Get-ErrorSignature (Invoke-Login "rt.$exTag.nobody" 'Wrong-Passw0rd!x')
    Assert-True ($generic -match '^401\|AUTH_FAILED\|') "generic failure ($generic)"
    $ex.Locked = New-ExUser 'locked'
    1..5 | ForEach-Object { Assert-Equal $generic (Get-ErrorSignature (Invoke-Login $ex.Locked.Username 'Wrong-Passw0rd!x')) "wrong password $_" }
    Assert-Equal $generic (Get-ErrorSignature (Invoke-Login $ex.Locked.Username $ex.Locked.Password)) 'locked user with the right password'
    Assert-Equal 'Locked' (Get-SqlScalar "select result from identity.login_attempts where user_id = '$($ex.Locked.Id)' order by occurred_at desc, id desc limit 1;" 'nexora_identity') 'history keeps the reason'
    $d = New-ExUser 'deactivated'
    $rowVersion = (Invoke-Api GET "$GatewayUrl/api/v1/users/$($d.Id)").Json.data.rowVersion
    Assert-Equal 200 (Invoke-Api POST "$GatewayUrl/api/v1/users/$($d.Id)/deactivate" (@{ reason = 'Phase 1 exit check'; rowVersion = $rowVersion } | ConvertTo-Json -Compress)).Code 'deactivate'
    Wait-Until { (Get-SqlScalar "select active from identity.identity_users where user_id = '$($d.Id)';" 'nexora_identity') -eq 'f' } 30 'Identity learns the deactivation'
    Assert-Equal $generic (Get-ErrorSignature (Invoke-Login $d.Username $d.Password)) 'deactivated user with the right password'
    Wait-Until { (Get-SqlScalar "select count(*) from identity.user_sessions where user_id = '$($d.Id)' and revoked_at is null;" 'nexora_identity') -eq '0' } 30 'every session of the deactivated user revoked'
}

Invoke-TestCase 'EX-03' 'After an administrator reset the user must change the password before signing in' {
    $old = $ex.Main.Password
    $temp = (Invoke-Api POST "$GatewayUrl/api/v1/identity/users/$($ex.Main.Id)/temporary-password").Json.data.temporaryPassword
    $ex.Secrets.Add($temp)
    Assert-ExError (Invoke-Login $ex.Main.Username $old) 401 'AUTH_FAILED' 'old password'
    Assert-ExError (Invoke-Login $ex.Main.Username $temp) 403 'PASSWORD_CHANGE_REQUIRED' 'temporary password'
    Complete-ForcedChange $ex.Main $temp
    Assert-Equal 200 (Invoke-Login $ex.Main.Username $ex.Main.Password).Code 'login with the new password'
}

Invoke-TestCase 'EX-04' 'Refresh tokens rotate; presenting a used refresh token revokes the session' {
    $login = Invoke-Login $ex.Main.Username $ex.Main.Password; $ex.Secrets.Add($login.Cookie)
    $next = Invoke-CookieCall 'refresh' $login.Cookie; $ex.Secrets.Add($next.Cookie)
    Assert-Equal 200 $next.Code "refresh ($($next.Body))"
    Assert-True ($next.Cookie -and $next.Cookie -ne $login.Cookie) 'new refresh token'
    $sid = (ConvertFrom-Jwt $login.Json.data.accessToken 1).sid
    Assert-Equal $sid (ConvertFrom-Jwt $next.Json.data.accessToken 1).sid 'same session'
    Assert-ExError (Invoke-CookieCall 'refresh' $login.Cookie) 401 'SESSION_EXPIRED' 'reuse of the used token'
    Assert-ExError (Invoke-CookieCall 'refresh' $next.Cookie) 401 'SESSION_EXPIRED' 'the newest token after the reuse'
    Assert-Equal 'RefreshReuse' (Get-SqlScalar "select revoked_reason from identity.user_sessions where id = '$sid';" 'nexora_identity') 'session revoked'
}

Invoke-TestCase 'EX-05' 'Logout revokes the refresh token' {
    $login = Invoke-Login $ex.Main.Username $ex.Main.Password; $ex.Secrets.Add($login.Cookie)
    $out = Invoke-CookieCall 'logout' $login.Cookie
    Assert-Equal 204 $out.Code 'logout'
    Assert-True ((Get-SetCookieLine $out) -match '(?i)max-age=0') 'cookie cleared'
    Assert-ExError (Invoke-CookieCall 'refresh' $login.Cookie) 401 'SESSION_EXPIRED' 'refresh after logout'
    Assert-Equal 'Logout' (Get-SqlScalar "select revoked_reason from identity.user_sessions where id = '$((ConvertFrom-Jwt $login.Json.data.accessToken 1).sid)';" 'nexora_identity') 'session revoked'
}

Invoke-TestCase 'EX-06' 'Missing, invalid or expired tokens get 401, missing permissions get 403; the SPA retries once after a 401, then signs out, and shows access denied for 403' {
    $url = "$GatewayUrl/api/v1/users"
    Assert-ExError (Invoke-Api GET $url -NoAuth) 401 'UNAUTHENTICATED' 'no token'
    Assert-ExError (Invoke-Api GET $url -Headers @{ Authorization = 'Bearer not-a-token' } -NoAuth) 401 'UNAUTHENTICATED' 'invalid token'
    $login = Invoke-Login $ex.Main.Username $ex.Main.Password; $ex.Secrets.Add($login.Cookie)
    $ex.Main.Token = $login.Json.data.accessToken
    Assert-ExError (Invoke-ExAs $ex.Main GET $url) 403 'FORBIDDEN' 'valid token without the permission'
    $src = Join-Path $NexoraRepoRoot 'App\src'
    $http = Get-Content (Join-Path $src 'shared\api\httpClient.ts') -Raw
    Assert-True ($http -match 'refreshAfterUnauthorized' -and $http -match 'onSessionExpired' -and $http -match 'retries exactly once') 'HTTP client: one refresh + retry after a 401, then session expired'
    Assert-True ((Get-Content (Join-Path $src 'domains\authentication\components\RequireAuth.tsx') -Raw) -match 'sessionExpired') 'expired session -> login page with the notice'
    Assert-True ((Get-Content (Join-Path $src 'domains\authentication\components\RequirePermission.tsx') -Raw) -match "Navigate to=""/access-denied""") 'page without the permission -> access-denied page'
    Assert-True ((Get-Content (Join-Path $src 'shared\errors\AppError.ts') -Raw) -match "403:\s*'forbidden'") 'API 403 -> "no permission" message'
}

Invoke-TestCase 'EX-07' 'No token in browser storage; the refresh cookie is HttpOnly; Secure; SameSite=Strict and never in a response body' {
    $r = Invoke-GatewayLogin $ex.Main.Username $ex.Main.Password
    Assert-Equal 200 $r.Code "login through the gateway ($($r.Body))"
    $ex.Secrets.Add($r.Cookie)
    $line = Get-SetCookieLine $r
    foreach ($attr in 'httponly', 'secure', 'samesite=strict', 'path=/api/auth') { Assert-True ($line -match "(?i);\s*$([regex]::Escape($attr))") "cookie attribute $attr" }
    Assert-True ($r.Body -notmatch [regex]::Escape($r.Cookie)) 'the refresh token is not in the body'
    $offending = @(Get-ChildItem (Join-Path $NexoraRepoRoot 'App\src') -Recurse -File -Include *.ts, *.tsx |
        Select-String -Pattern '\b(localStorage|sessionStorage|indexedDB)\b|document\.cookie' |
        Where-Object { $_.Line.Trim() -notmatch '^(//|\*|/\*)' })
    Assert-Equal 0 $offending.Count "no browser storage or readable cookies in the SPA ($(($offending | ForEach-Object { "$($_.Filename):$($_.LineNumber)" }) -join ', '))"
    Assert-True ((Get-Content (Join-Path $NexoraRepoRoot 'App\src\domains\authentication\services\JwtFormAuthService.ts') -Raw) -match 'private session: AuthSession \| null') 'access token held in memory only'
}

Invoke-TestCase 'EX-08' 'Menus and APIs follow role permissions (changes apply on the next request); a 403 is audited' {
    $mine = Invoke-ExAs $ex.Main GET "$GatewayUrl/api/v1/me/permissions"
    Assert-Equal '0|overview' "$(@($mine.Json.data.permissions).Count)|$((@($mine.Json.data.menu) | ForEach-Object code) -join ',')" 'no role: no permissions, only the item without a permission'
    Assert-ExError (Invoke-ExAs $ex.Main GET "$GatewayUrl/api/v1/users") 403 'FORBIDDEN' 'users API without the permission'
    Wait-Until { [int](Get-SqlScalar "select count(*) from audit.audit_records where action = 'authz.permission.denied' and user_id = '$($ex.Main.Id)' and entity_id = 'admin.user.view';" 'nexora_audit') -ge 1 } 30 '403 audited'
    $role = (Invoke-Api POST "$GatewayUrl/api/v1/roles" (@{ code = "RT_EX_$exTag"; name = "RT exit $exTag" } | ConvertTo-Json -Compress)).Json.data
    $set = Invoke-Api PUT "$GatewayUrl/api/v1/roles/$($role.id)/permissions" (@{ permissionKeys = @('admin.user.view', 'sample.item.view', 'sample.item.create'); rowVersion = $role.rowVersion } | ConvertTo-Json -Compress)
    Assert-Equal 200 $set.Code "role permissions ($($set.Body))"
    Assert-Equal 200 (Invoke-Api PUT "$GatewayUrl/api/v1/users/$($ex.Main.Id)/roles" (@{ organizationId = $ex.Company; roleIds = @($role.id) } | ConvertTo-Json -Compress)).Code 'grant the role'
    $after = Invoke-ExAs $ex.Main GET "$GatewayUrl/api/v1/me/permissions"
    Assert-Equal 'admin.user.view,sample.item.create,sample.item.view' (@($after.Json.data.permissions) -join ',') 'permissions of the role (same token)'
    Assert-True (@(@($after.Json.data.menu | Where-Object code -eq 'administration').children | ForEach-Object code) -contains 'administration.users') 'Users menu item now visible'
    Assert-True (-not (@(@($after.Json.data.menu | Where-Object code -eq 'administration').children | ForEach-Object code) -contains 'administration.roles')) 'Roles menu item still hidden'
    Assert-Equal 200 (Invoke-ExAs $ex.Main GET "$GatewayUrl/api/v1/users").Code 'users API with the permission'
}

Invoke-TestCase 'EX-09' 'A branch-scoped user sees and writes only their branch data' {
    $typeId = Get-SqlScalar "select id from useradmin.organization_unit_types where code = 'BRANCH';" 'nexora_useradmin'
    $branch = Invoke-Api POST "$GatewayUrl/api/v1/organizations" (@{ typeId = $typeId; parentId = $ex.Company; code = "RT-EX$exTag-BR"; name = "RT exit branch $exTag" } | ConvertTo-Json -Compress)
    Assert-Equal 201 $branch.Code "branch ($($branch.Body))"
    $ex.Branch = $branch.Json.data.id
    $own = Invoke-Api POST "$SampleUrl/api/v1/sample-items" (New-SampleItemBody "RT EX $exTag branch" $ex.Branch)
    $other = Invoke-Api POST "$SampleUrl/api/v1/sample-items" (New-SampleItemBody "RT EX $exTag DXB" $ex.DXB)
    Assert-Equal '201|201' "$($own.Code)|$($other.Code)" 'items created by the administrator in the branch and in DXB'
    $scope = Invoke-Api PUT "$GatewayUrl/api/v1/users/$($ex.Main.Id)/data-scopes?organizationId=$($ex.Company)" (@{ scopes = @(@{ scopeType = 'Unit'; unitId = $ex.Branch; includeDescendants = $true }) } | ConvertTo-Json -Compress -Depth 5)
    Assert-Equal 200 $scope.Code "scope: the branch only ($($scope.Body))"
    $list = Invoke-ExAs $ex.Main GET "$GatewayUrl/api/v1/sample-items?pageSize=100"
    Assert-Equal "200|1|$($own.Json.data.id)" "$($list.Code)|$($list.Json.data.totalCount)|$(@($list.Json.data.items)[0].id)" 'the list holds exactly the branch item'
    Assert-ExError (Invoke-ExAs $ex.Main GET "$GatewayUrl/api/v1/sample-items/$($other.Json.data.id)") 404 'not_found' 'DXB item by id'
    Assert-ExError (Invoke-ExAs $ex.Main POST "$GatewayUrl/api/v1/sample-items" (New-SampleItemBody "RT EX $exTag denied" $ex.DXB)) 403 'data_scope.denied' 'create in DXB'
    Assert-Equal 201 (Invoke-ExAs $ex.Main POST "$GatewayUrl/api/v1/sample-items" (New-SampleItemBody "RT EX $exTag own" $ex.Branch)).Code 'create in the branch'
}

Invoke-TestCase 'EX-10' 'All security events are in the audit trail (Security category, outcome, no secret values)' {
    # Events not produced by EX-01..EX-09: organisation switch (with a CSRF rejection), session revocation, unlock.
    $co = Invoke-Api POST "$GatewayUrl/api/v1/organizations" (@{ typeId = (Get-SqlScalar "select id from useradmin.organization_unit_types where code = 'COMPANY';" 'nexora_useradmin'); parentId = (Get-SqlScalar "select id from useradmin.organization_units where code = 'NEXORA-HOLDINGS';" 'nexora_useradmin'); code = "RT-EX$exTag-CO"; name = "RT exit company $exTag"; baseCurrencyCode = 'USD' } | ConvertTo-Json -Compress)
    Assert-Equal 201 $co.Code "second company ($($co.Body))"
    $rowVersion = (Invoke-Api GET "$GatewayUrl/api/v1/users/$($ex.Main.Id)").Json.data.rowVersion
    Assert-Equal 200 (Invoke-Api PUT "$GatewayUrl/api/v1/users/$($ex.Main.Id)/organizations" (@{ organizationIds = @($ex.Company, $co.Json.data.id); defaultOrganizationId = $ex.Company; rowVersion = $rowVersion } | ConvertTo-Json -Compress)).Code 'assign the second company'
    Wait-Until { (Get-SqlScalar "select array_length(organization_ids, 1) from identity.identity_users where user_id = '$($ex.Main.Id)';" 'nexora_identity') -eq '2' } 30 'Identity knows both organisations'
    $s = Invoke-Login $ex.Main.Username $ex.Main.Password; $ex.Secrets.Add($s.Cookie)
    $h = @{ Authorization = "Bearer $($s.Json.data.accessToken)"; Origin = $FrontendOrigin; Cookie = "$RefreshCookie=$($s.Cookie)"; 'X-Correlation-ID' = "rt-ex-$exTag-csrf" }
    $body = @{ organizationId = $co.Json.data.id } | ConvertTo-Json -Compress
    Assert-ExError (Invoke-Api POST "$GatewayUrl/api/auth/switch-organization" $body $h -NoAuth) 403 'CSRF_REJECTED' 'switch without the CSRF header'
    $h['X-NEXORA-CSRF'] = '1'; $h.Remove('X-Correlation-ID')
    $switched = Invoke-Api POST "$GatewayUrl/api/auth/switch-organization" $body $h -NoAuth
    Assert-Equal 200 $switched.Code "switch ($($switched.Body))"
    Assert-Equal 200 (Invoke-Api POST "$GatewayUrl/api/v1/identity/users/$($ex.Main.Id)/sessions/revoke").Code 'revoke sessions'
    Assert-Equal 200 (Invoke-Api POST "$GatewayUrl/api/v1/identity/users/$($ex.Locked.Id)/unlock").Code 'unlock'

    $expected = [ordered]@{
        'auth.login.succeeded' = $ex.Main.Id; 'auth.login.failed' = $ex.Locked.Id; 'auth.account.locked' = $ex.Locked.Id; 'auth.account.unlocked' = $ex.Locked.Id
        'auth.password.reset' = $ex.Main.Id; 'auth.password.changed' = $ex.Main.Id; 'auth.refresh.reuse-detected' = $ex.Main.Id; 'auth.logout' = $ex.Main.Id
        'auth.organization.switched' = $ex.Main.Id; 'auth.sessions.revoked' = $ex.Main.Id; 'authz.permission.denied' = $ex.Main.Id; 'authz.data-scope.denied' = $ex.Main.Id
    }
    $missing = @()
    try { Wait-Until { $script:exMissing = @($expected.Keys | Where-Object { (Get-ExAuditCount $_ $expected[$_]) -lt 1 }); $script:exMissing.Count -eq 0 } 45 'security events' }
    catch { $missing = $script:exMissing }
    Assert-Equal '' ($missing -join ',') 'every security event audited'
    Wait-Until { [int](Get-SqlScalar "select count(*) from audit.audit_records where action = 'auth.csrf.rejected' and correlation_id = 'rt-ex-$exTag-csrf';" 'nexora_audit') -eq 1 } 30 'CSRF rejection audited'
    $ids = "'$($ex.Main.Id)','$($ex.Locked.Id)'"
    Assert-Equal 'Security' (Get-SqlScalar "select string_agg(distinct category, ',') from audit.audit_records where action like 'auth%' and (entity_id in ($ids) or user_id in ($ids));" 'nexora_audit') 'all in the Security category'
    $outcomes = [ordered]@{ 'auth.login.succeeded' = 'Succeeded'; 'auth.login.failed' = 'Failed'; 'auth.account.locked' = 'Failed'; 'auth.refresh.reuse-detected' = 'Denied'; 'authz.permission.denied' = 'Denied'; 'authz.data-scope.denied' = 'Denied' }
    foreach ($action in $outcomes.Keys) {
        Assert-Equal $outcomes[$action] (Get-SqlScalar "select string_agg(distinct outcome, ',') from audit.audit_records where action = '$action' and (entity_id in ($ids) or user_id in ($ids));" 'nexora_audit') "outcome of $action"
    }
    $text = (Invoke-Sql "select coalesce(previous_values::text,'')||coalesce(new_values::text,'')||coalesce(metadata::text,'')||summary from audit.audit_records where entity_id in ($ids) or user_id in ($ids);" -Scalar -Database 'nexora_audit') -join "`n"
    $leaked = @($ex.Secrets | Where-Object { $_ -and $text.Contains($_) }).Count
    Assert-Equal 0 $leaked 'no password or refresh token in any audit record of the exit users'
}
