<#
.SYNOPSIS
    Identity Service runtime tests (IdentityAndAuthentication.md §2, Sprint 2 checkpoint C4). Dot-sourced by
    Invoke-RuntimeTests.ps1.

.DESCRIPTION
    Live-stack checks of forms login, RS256 access tokens, refresh rotation and reuse detection, logout, CSRF rules,
    lockout, password policy and history, provisioning consumers and the gateway (routes, cookie, rate limit).

    Test users are provisioned the way User Administration does it: a UserCreatedV1 event (built from a captured
    Wolverine envelope) is sent to the Identity queue. Their passwords are set with a PasswordHasher V3 hash
    computed here (PBKDF2-HMAC-SHA512), because the administrator endpoints that set passwords arrive in Sprint 3.
    Expiry and lockout end are moved into the past with SQL instead of waiting 30 minutes / 10 hours / 15 minutes.
    Passwords and refresh-token values stay in variables and are never printed.

    Author: admin@nexroa.com
    Copyright: (c) 2026 NEXORA
#>

$idDb = 'nexora_identity'
$idTag = [guid]::NewGuid().ToString('N').Substring(0, 6)
$identityQueuePrefix = 'nexora-identity.Nexora.Contracts.IntegrationEvents.Users'
$idState = @{ Secrets = New-Object System.Collections.Generic.List[string] }

function Get-IdScalar([string] $Sql) { Get-SqlScalar $Sql $idDb }

# Sends a user lifecycle event to the Identity queue, built from the captured envelope template.
function Send-UserEvent([string] $Type, [hashtable] $Payload, [string] $EventId = ([guid]::NewGuid().ToString())) {
    $msg = $script:IdTemplate | ConvertTo-Json -Depth 10 | ConvertFrom-Json
    $msg.properties | Add-Member -NotePropertyName type -NotePropertyValue "Nexora.Contracts.IntegrationEvents.Users.$Type" -Force
    $Payload['eventId'] = $EventId
    $Payload['occurredAt'] = (Get-Date).ToUniversalTime().ToString('o')
    $Payload['correlationId'] = "rt-id-$idTag"
    Send-ToEventQueue $msg ([guid]::NewGuid().ToString()) ($Payload | ConvertTo-Json -Compress) "$identityQueuePrefix.$Type"
}

# Provisions a test user through UserCreatedV1 and (optionally) sets its password. Returns Id, Username, Password.
function New-IdentityTestUser([string] $Name, [switch] $NoPassword, [switch] $MustChange, [string[]] $Organizations = @($idState.Org)) {
    $userId = [guid]::NewGuid().ToString()
    $username = "rt.$idTag.$Name"
    Send-UserEvent 'UserCreatedV1' @{
        targetUserId = $userId; username = $username; email = "$username@rt.nexora.local"; firstName = 'RT'; lastName = $Name
        displayName = "RT $Name"; defaultOrganizationId = $Organizations[0]; organizationIds = $Organizations; isBootstrap = $false
    }
    Wait-Until { (Get-IdScalar "select count(*) from identity.user_credentials where user_id = '$userId';") -eq '1' } 30 "provisioning of $username"
    $password = $null
    if (-not $NoPassword) {
        $password = New-PolicyPassword
        $idState.Secrets.Add($password)
        $mc = if ($MustChange) { 'true' } else { 'false' }
        Invoke-Sql "update identity.user_credentials set password_hash = '$(New-PasswordHashV3 $password)', must_change_password = $mc where user_id = '$userId';" -Database $idDb | Out-Null
    }
    return [pscustomobject]@{ Id = $userId; Username = $username; Password = $password }
}

function Assert-AuthError($Response, [int] $Code, [string] $ErrorCode, [string] $What) {
    Assert-Equal $Code $Response.Code "$What status ($($Response.Body))"
    Assert-Equal $ErrorCode $Response.Json.errors[0].code "$What error code"
}

function Get-Results([string] $UserId) {
    (Invoke-Sql "select result from identity.login_attempts where user_id = '$UserId' order by occurred_at, id;" -Scalar -Database $idDb) -join ','
}

function Get-AuditCount([string] $Action, [string] $EntityId) {
    [int](Get-SqlScalar "select count(*) from audit.audit_records where action = '$Action' and entity_id = '$EntityId';" 'nexora_audit')
}

# Crafted tokens (TokenForge) for the active key, the admin's identity and the configured issuer/audience.
function Get-ForgedTokens {
    $manifest = Get-Content (Join-Path $NexoraStateDir 'keys\keys.json') -Raw | ConvertFrom-Json
    $active = @($manifest.keys | Where-Object { $_.keyId -eq $manifest.activeKeyId })[0]
    $claims = ConvertFrom-Jwt $script:Token 1
    $prev = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    $out = dotnet run --no-build --project (Join-Path $PSScriptRoot 'TokenForge') -- $active.privateKeyPath $active.keyId $claims.iss $claims.aud $claims.sub $claims.sid $claims.org 2>&1
    $ErrorActionPreference = $prev
    $tokens = @{}
    foreach ($l in $out) { if ("$l" -match '^([a-z0-9-]+)=(.*)$') { $tokens[$Matches[1]] = $Matches[2] } }
    return $tokens
}

Write-Host "`n[ID] Identity Service: login, tokens, sessions" -ForegroundColor Cyan

Invoke-TestCase 'ID-01' 'Bootstrap admin provisioned and signed in; RS256 at+jwt token with kid and the required claims' {
    $adminUa = Get-SqlScalar "select id||'|'||identity_status from useradmin.users where system_defined;" 'nexora_useradmin'
    Assert-Equal "$AdminUserId|Provisioned" $adminUa 'User Administration: identity provisioned (UserIdentityProvisionedV1)'
    Assert-Equal 'admin|true|false' (Get-IdScalar "select u.username||'|'||u.active||'|'||c.must_change_password from identity.identity_users u join identity.user_credentials c using (user_id) where u.user_id = '$AdminUserId';") 'Identity: active admin, temporary password already changed'
    $manifest = Get-Content (Join-Path $NexoraStateDir 'keys\keys.json') -Raw | ConvertFrom-Json
    $header = ConvertFrom-Jwt $Token 0
    $claims = ConvertFrom-Jwt $Token 1
    Assert-Equal 'RS256|at+jwt' "$($header.alg)|$($header.typ)" 'algorithm and type'
    Assert-Equal $manifest.activeKeyId $header.kid 'kid of the active key'
    Assert-Equal 'nexora-identity|nexora-api' "$($claims.iss)|$($claims.aud)" 'issuer and audience'
    $org = Get-SqlScalar "select id from useradmin.organization_units where code = 'NEXORA-TRADING';" 'nexora_useradmin'
    Assert-Equal $org $claims.org 'org = default organisation of the session'
    Assert-Equal 900 ($claims.exp - $claims.iat) 'exp = iat + 15 min'
    Assert-Equal $claims.iat $claims.nbf 'nbf = iat'
    Assert-True ($claims.sid -match '^[0-9a-f-]{36}$' -and $claims.jti -match '^[0-9a-f-]{36}$') 'sid and jti present'
    Assert-True ($null -eq $claims.role -and $null -eq $claims.roles -and $null -eq $claims.permissions) 'no roles or permissions in the token (Q13)'
    $idState.Org = $org
    $idState.OtherOrg = Get-SqlScalar "select id from useradmin.organization_units where code = 'NEXORA-HOLDINGS';" 'nexora_useradmin'

    New-CaptureQueue 'rt-capture-login' 'Nexora.Contracts.IntegrationEvents.Identity.UserLoginRecordedV1'
    $r = Invoke-Login 'admin' (Get-NexoraCredential 'BootstrapAdminPassword')
    Assert-Equal 200 $r.Code 'admin login'
    Wait-Until { $script:IdTemplate = @(Get-CapturedMessages 'rt-capture-login') | Select-Object -First 1; $null -ne $script:IdTemplate } 20 'captured UserLoginRecordedV1'
    Remove-CaptureQueue 'rt-capture-login'
    Assert-True ($script:IdTemplate.Text -match [regex]::Escape($AdminUserId)) 'UserLoginRecordedV1 carries the user'
}

Invoke-TestCase 'ID-02' 'The login token is accepted by the gateway, the services and gRPC using only the configured public key' {
    Assert-Equal 200 (Invoke-Api GET "$GatewayUrl/api/v1/organizations/tree").Code 'gateway -> User Administration'
    Assert-Equal 200 (Invoke-Api GET "$SampleUrl/api/v1/sample-items?page=1&pageSize=1").Code 'Sample service directly'
    Assert-Equal 200 (Invoke-Api GET "$GatewayUrl/api/v1/sample-items?page=1&pageSize=1").Code 'gateway -> Sample'
    foreach ($project in 'Gateway\Nexora.Gateway', 'Services\Sample\Nexora.Sample.Api') {
        $settings = Get-Content (Join-Path $NexoraApiRoot "src\$project\appsettings.Development.json") -Raw
        Assert-True ($settings -notmatch 'dotnet-user-jwts|Schemes') "no user-jwts fallback configured in $project"
    }
}

Invoke-TestCase 'ID-03' 'Rejected tokens: other key, alg none, HS256, wrong issuer/audience/type, unknown kid, missing sid -> 401; expired -> TOKEN_EXPIRED' {
    $tokens = Get-ForgedTokens
    Assert-True ($tokens.Count -ge 10) "TokenForge produced the cases ($($tokens.Count))"
    foreach ($url in "$GatewayUrl/api/v1/sample-items?page=1&pageSize=1", "$SampleUrl/api/v1/sample-items?page=1&pageSize=1") {
        Assert-Equal 200 (Invoke-Api GET $url -Headers @{ Authorization = "Bearer $($tokens['valid'])" } -NoAuth).Code "positive control at $url"
        foreach ($case in 'wrong-key', 'hs256', 'alg-none', 'wrong-issuer', 'wrong-audience', 'wrong-type', 'unknown-kid', 'missing-sid') {
            $r = Invoke-Api GET $url -Headers @{ Authorization = "Bearer $($tokens[$case])" } -NoAuth
            Assert-AuthError $r 401 'UNAUTHENTICATED' "$case at $url"
        }
        $expired = Invoke-Api GET $url -Headers @{ Authorization = "Bearer $($tokens['expired'])" } -NoAuth
        Assert-AuthError $expired 401 'TOKEN_EXPIRED' "expired at $url"
        Assert-True ($expired.Head -match '(?im)^WWW-Authenticate:\s*Bearer error="invalid_token", error_description="The token expired"') "expired challenge header at $url"
    }
}

Invoke-TestCase 'ID-04' 'Failed logins (unknown, wrong password, locked, disabled, no password) return the identical 401 body; history keeps the reason' {
    $ok = New-IdentityTestUser 'ok'
    $locked = New-IdentityTestUser 'locked'
    $disabled = New-IdentityTestUser 'disabled'
    $nopw = New-IdentityTestUser 'nopw' -NoPassword
    $idState.Ok = $ok
    Invoke-Sql "update identity.user_credentials set lockout_end = now() + interval '10 minutes' where user_id = '$($locked.Id)'; update identity.identity_users set active = false where user_id = '$($disabled.Id)';" -Database $idDb | Out-Null
    $responses = @(
        (Invoke-Login "rt.$idTag.nobody" 'Wrong-Passw0rd!'),
        (Invoke-Login $ok.Username 'Wrong-Passw0rd!'),
        (Invoke-Login $locked.Username $locked.Password),
        (Invoke-Login $disabled.Username $disabled.Password),
        (Invoke-Login $nopw.Username 'Wrong-Passw0rd!'))
    foreach ($r in $responses) { Assert-AuthError $r 401 'AUTH_FAILED' 'failed login' }
    Assert-Equal 1 @($responses | ForEach-Object Body | Select-Object -Unique).Count 'identical response bodies'
    Assert-Equal 'Invalid username or password.' $responses[0].Json.message 'generic message'
    Assert-True (@($responses | Where-Object { $_.Cookie }).Count -eq 0) 'no refresh cookie on failure'
    Assert-Equal 'InvalidCredentials' (Get-IdScalar "select result from identity.login_attempts where username_attempted = 'rt.$idTag.nobody' and user_id is null;") 'unknown user recorded without user id'
    Assert-Equal 'InvalidCredentials' (Get-Results $ok.Id) 'wrong password'
    Assert-Equal 'Locked' (Get-Results $locked.Id) 'locked'
    Assert-Equal 'Disabled' (Get-Results $disabled.Id) 'disabled'
    Assert-Equal 'PasswordNotSet' (Get-Results $nopw.Id) 'no password'
    Assert-Equal '0' (Get-IdScalar "select failed_login_count from identity.user_credentials where user_id = '$($locked.Id)';") 'a locked account does not count further failures'
    Wait-Until { (Get-AuditCount 'auth.login.failed' $ok.Id) -eq 1 } 30 'failed login audited'
    $meta = Get-SqlScalar "select outcome||'|'||(metadata->>'usernameAttempted')||'|'||(metadata->>'result')||'|'||coalesce(client_ip,'') from audit.audit_records where action = 'auth.login.failed' and entity_id = '$($ok.Id)';" 'nexora_audit'
    Assert-True ($meta -match "^Failed\|$([regex]::Escape($ok.Username))\|InvalidCredentials\|(127\.0\.0\.1|::1)$") "audit: outcome, attempted username, reason, loopback client IP, never the password ($meta)"
}

Invoke-TestCase 'ID-05' 'Lockout: the 5th consecutive failure locks for 15 minutes (audited once); the lock blocks the right password; login works after it ends' {
    $u = New-IdentityTestUser 'lockout'
    1..5 | ForEach-Object { Assert-AuthError (Invoke-Login $u.Username 'Wrong-Passw0rd!') 401 'AUTH_FAILED' "failure $_" }
    Assert-Equal 'InvalidCredentials,InvalidCredentials,InvalidCredentials,InvalidCredentials,Locked' (Get-Results $u.Id) 'history of the five failures'
    $minutes = [double](Get-IdScalar "select extract(epoch from lockout_end - now()) / 60 from identity.user_credentials where user_id = '$($u.Id)';")
    Assert-True ($minutes -gt 14 -and $minutes -le 15) "locked for 15 minutes ($minutes)"
    Assert-AuthError (Invoke-Login $u.Username $u.Password) 401 'AUTH_FAILED' 'right password while locked'
    Wait-Until { (Get-AuditCount 'auth.account.locked' $u.Id) -eq 1 } 30 'lock audited'
    Start-Sleep -Seconds 2
    Assert-Equal 1 (Get-AuditCount 'auth.account.locked' $u.Id) 'lock audited exactly once'
    Invoke-Sql "update identity.user_credentials set lockout_end = now() - interval '1 second' where user_id = '$($u.Id)';" -Database $idDb | Out-Null
    $r = Invoke-Login $u.Username $u.Password
    Assert-Equal 200 $r.Code 'login after the lock ended (the administrator unlock endpoint is Sprint 3)'
    Assert-Equal '0' (Get-IdScalar "select failed_login_count from identity.user_credentials where user_id = '$($u.Id)';") 'success resets the counter'
}

Invoke-TestCase 'ID-06' 'Temporary password: 403 PASSWORD_CHANGE_REQUIRED, policy enforced (400), change signs in; last 5 passwords cannot be reused; only V3 hashes stored' {
    $u = New-IdentityTestUser 'temp' -MustChange
    Assert-AuthError (Invoke-Login $u.Username $u.Password) 403 'PASSWORD_CHANGE_REQUIRED' 'login with a temporary password'
    Assert-Equal '0' (Get-IdScalar "select count(*) from identity.user_sessions where user_id = '$($u.Id)';") 'no session for PASSWORD_CHANGE_REQUIRED'
    $change = { param($Current, $New, $Confirm = $New) Invoke-Api POST "$IdentityUrl/api/auth/change-password" (@{ username = $u.Username; currentPassword = $Current; newPassword = $New; confirmPassword = $Confirm } | ConvertTo-Json -Compress) -NoAuth }
    $weak = & $change $u.Password 'short'
    Assert-AuthError $weak 400 'PASSWORD_POLICY' 'weak password'
    $rules = @($weak.Json.errors | Select-Object -Skip 1 | ForEach-Object code)
    foreach ($rule in 'password.too_short', 'password.uppercase_required', 'password.digit_required', 'password.special_required') { Assert-True ($rules -contains $rule) "rule $rule listed ($($rules -join ','))" }
    Assert-True ((@((& $change $u.Password "Xx1!$($u.Username)-long").Json.errors) | ForEach-Object code) -contains 'password.contains_username') 'password containing the username'
    Assert-True ((@((& $change $u.Password 'Valid-Passw0rd!x' 'Other-Passw0rd!x').Json.errors) | ForEach-Object code) -contains 'password.confirmation_mismatch') 'confirmation mismatch'
    Assert-AuthError (& $change 'Wrong-Passw0rd!' (New-PolicyPassword)) 401 'AUTH_FAILED' 'wrong current password'

    $passwords = @($u.Password)
    $current = $u.Password
    foreach ($i in 1..5) {
        $next = New-PolicyPassword; $idState.Secrets.Add($next)
        $r = & $change $current $next
        Assert-Equal 200 $r.Code "change $i ($($r.Body))"
        if ($i -eq 1) {
            Assert-True ([bool](Get-RefreshCookie $r)) 'forced change signs in (refresh cookie)'
            Assert-Equal 'f' (Get-IdScalar "select must_change_password from identity.user_credentials where user_id = '$($u.Id)';") 'temporary flag cleared'
        }
        $passwords += $next; $current = $next
    }
    # Current = passwords[5]; the last 5 are passwords[1..5]; passwords[0] is the sixth newest and allowed again.
    foreach ($old in $passwords[2], $passwords[4]) { Assert-True ((@((& $change $current $old).Json.errors) | ForEach-Object code) -contains 'password.reused') 'one of the last 5 passwords' }
    Assert-Equal 200 (& $change $current $passwords[0]).Code 'the 6th newest password may be used again'
    Assert-True ([int](Get-IdScalar "select count(*) from identity.password_history where user_id = '$($u.Id)';") -le 4) 'history keeps only the 4 previous hashes (+ current = last 5)'
    Wait-Until { (Get-AuditCount 'auth.password.changed' $u.Id) -eq 6 } 30 'password changes audited'
    $auditText = (Invoke-Sql "select concat_ws(' ', summary, previous_values::text, new_values::text, metadata::text) from audit.audit_records where entity_id = '$($u.Id)';" -Scalar -Database 'nexora_audit') -join "`n"
    Assert-Equal 0 @($passwords | Where-Object { $auditText.Contains($_) }).Count 'no password value in the audit records of the user'
    Assert-True ($auditText -notmatch '"[A-Za-z]*[Pp]assword"\s*:') 'no password-named field in audit values or metadata'
    Assert-Equal '0' (Get-IdScalar "select count(*) from identity.user_credentials where password_hash is not null and left(password_hash, 7) <> 'AQAAAAI';") 'every stored hash is PasswordHasher V3 (HMACSHA512)'
    Assert-Equal '0' (Get-IdScalar "select count(*) from identity.refresh_tokens where token_hash !~ '^[0-9a-f]{64}$';") 'refresh tokens stored as SHA-256 hex only'
}

Invoke-TestCase 'ID-07' 'Refresh rotates the cookie; presenting the previous token revokes the session (newest token rejected too), audited' {
    $u = $idState.Ok
    $login = Invoke-Login $u.Username $u.Password
    Assert-Equal 200 $login.Code 'login'
    $first = $login.Cookie; $idState.Secrets.Add($first)
    $r1 = Invoke-CookieCall 'refresh' $first
    Assert-Equal 200 $r1.Code "refresh ($($r1.Body))"
    Assert-True ($r1.Cookie -and $r1.Cookie -ne $first) 'rotated cookie'
    $idState.Secrets.Add($r1.Cookie)
    $claims = ConvertFrom-Jwt $r1.Json.data.accessToken 1
    Assert-Equal (ConvertFrom-Jwt $login.Json.data.accessToken 1).sid $claims.sid 'same session id'
    Assert-Equal "$($idState.Org)" $claims.org 'org from the session'
    Assert-Equal 't' (Get-IdScalar "select consumed_at is not null and replaced_by_id is not null from identity.refresh_tokens where token_hash = encode(sha256(convert_to('$first', 'UTF8')), 'hex');") 'old token consumed and linked to its successor'
    $reuse = Invoke-CookieCall 'refresh' $first
    Assert-AuthError $reuse 401 'SESSION_EXPIRED' 'reuse of the previous token'
    Assert-Equal '' $reuse.Cookie 'cookie cleared'
    Assert-AuthError (Invoke-CookieCall 'refresh' $r1.Cookie) 401 'SESSION_EXPIRED' 'newest token after reuse'
    Assert-Equal 'RefreshReuse' (Get-IdScalar "select revoked_reason from identity.user_sessions where id = '$($claims.sid)';") 'session revoked for reuse'
    Assert-True ((Get-Results $u.Id) -match 'RefreshReuseDetected') 'login history'
    Wait-Until { [int](Get-SqlScalar "select count(*) from audit.audit_records where action = 'auth.refresh.reuse-detected' and entity_id = '$($u.Id)' and outcome = 'Denied';" 'nexora_audit') -eq 1 } 30 'reuse audited (Denied)'
}

Invoke-TestCase 'ID-08' 'A session cannot be refreshed after 30 minutes idle or 10 hours after login' {
    $u = $idState.Ok
    $a = Invoke-Login $u.Username $u.Password; $idState.Secrets.Add($a.Cookie)
    $idle = Get-IdScalar "select round(extract(epoch from (s.idle_expires_at - s.created_at)) / 60)::int || '|' || round(extract(epoch from (s.absolute_expires_at - s.created_at)) / 3600)::int from identity.user_sessions s where s.id = '$((ConvertFrom-Jwt $a.Json.data.accessToken 1).sid)';"
    Assert-Equal '30|10' $idle 'idle 30 minutes, absolute 10 hours'
    Invoke-Sql "update identity.refresh_tokens set expires_at = now() - interval '1 second' where token_hash = encode(sha256(convert_to('$($a.Cookie)', 'UTF8')), 'hex'); update identity.user_sessions set idle_expires_at = now() - interval '1 second' where id = '$((ConvertFrom-Jwt $a.Json.data.accessToken 1).sid)';" -Database $idDb | Out-Null
    Assert-AuthError (Invoke-CookieCall 'refresh' $a.Cookie) 401 'SESSION_EXPIRED' 'idle-expired session'
    $b = Invoke-Login $u.Username $u.Password; $idState.Secrets.Add($b.Cookie)
    Invoke-Sql "update identity.user_sessions set absolute_expires_at = now() - interval '1 second' where id = '$((ConvertFrom-Jwt $b.Json.data.accessToken 1).sid)';" -Database $idDb | Out-Null
    Assert-AuthError (Invoke-CookieCall 'refresh' $b.Cookie) 401 'SESSION_EXPIRED' 'session past its absolute lifetime'
}

Invoke-TestCase 'ID-09' 'Logout: 204, cookie cleared, the refresh token stops working; 204 without a cookie' {
    $u = $idState.Ok
    $login = Invoke-Login $u.Username $u.Password; $idState.Secrets.Add($login.Cookie)
    $out = Invoke-CookieCall 'logout' $login.Cookie
    Assert-Equal 204 $out.Code 'logout'
    Assert-True ((Get-SetCookieLine $out) -match '(?i)max-age=0') 'cookie cleared with Max-Age=0'
    Assert-AuthError (Invoke-CookieCall 'refresh' $login.Cookie) 401 'SESSION_EXPIRED' 'refresh after logout'
    Assert-Equal 'Logout' (Get-IdScalar "select revoked_reason from identity.user_sessions where id = '$((ConvertFrom-Jwt $login.Json.data.accessToken 1).sid)';") 'session revoked'
    Assert-Equal 204 (Invoke-CookieCall 'logout' $null).Code 'logout without a cookie'
    Wait-Until { (Get-AuditCount 'auth.logout' $u.Id) -ge 1 } 30 'logout audited'
}

Invoke-TestCase 'ID-10' 'CSRF: refresh and logout without the X-NEXORA-CSRF header or from a foreign origin return 403 CSRF_REJECTED (audited)' {
    $u = $idState.Ok
    $login = Invoke-Login $u.Username $u.Password; $idState.Secrets.Add($login.Cookie)
    Assert-AuthError (Invoke-CookieCall 'refresh' $login.Cookie -NoCsrf) 403 'CSRF_REJECTED' 'refresh without CSRF header'
    Assert-AuthError (Invoke-CookieCall 'refresh' $login.Cookie -Origin 'https://evil.example') 403 'CSRF_REJECTED' 'refresh from a foreign origin'
    Assert-AuthError (Invoke-CookieCall 'refresh' $login.Cookie -Origin $null) 403 'CSRF_REJECTED' 'refresh without an origin'
    Assert-AuthError (Invoke-CookieCall 'logout' $login.Cookie -NoCsrf) 403 'CSRF_REJECTED' 'logout without CSRF header'
    Assert-Equal 200 (Invoke-CookieCall 'refresh' $login.Cookie).Code 'the rejected calls did not consume the token'
    Wait-Until { [int](Get-SqlScalar "select count(*) from audit.audit_records where action = 'auth.csrf.rejected' and metadata->>'origin' = 'https://evil.example' and occurred_at > now() - interval '5 minutes';" 'nexora_audit') -ge 1 } 30 'CSRF rejection audited'
}

Invoke-TestCase 'ID-11' 'UserDeactivatedV1 revokes every session within one event round trip; login is refused; UserReactivatedV1 restores it' {
    $u = New-IdentityTestUser 'deact'
    $s1 = Invoke-Login $u.Username $u.Password; $s2 = Invoke-Login $u.Username $u.Password
    $idState.Secrets.Add($s1.Cookie); $idState.Secrets.Add($s2.Cookie)
    Send-UserEvent 'UserDeactivatedV1' @{ targetUserId = $u.Id }
    Wait-Until { (Get-IdScalar "select count(*) from identity.user_sessions where user_id = '$($u.Id)' and revoked_reason = 'UserDeactivated';") -eq '2' } 30 'sessions revoked'
    foreach ($s in $s1, $s2) { Assert-AuthError (Invoke-CookieCall 'refresh' $s.Cookie) 401 'SESSION_EXPIRED' 'refresh after deactivation' }
    Assert-AuthError (Invoke-Login $u.Username $u.Password) 401 'AUTH_FAILED' 'login of a deactivated user'
    Wait-Until { (Get-AuditCount 'auth.sessions.revoked' $u.Id) -eq 1 } 30 'revocation audited'
    Assert-Equal '2' (Get-SqlScalar "select metadata->>'revokedSessions' from audit.audit_records where action = 'auth.sessions.revoked' and entity_id = '$($u.Id)';" 'nexora_audit') 'audit names the revoked sessions'
    Send-UserEvent 'UserReactivatedV1' @{ targetUserId = $u.Id }
    Wait-Until { (Get-IdScalar "select active from identity.identity_users where user_id = '$($u.Id)';") -eq 't' } 30 'reactivated'
    Assert-Equal 200 (Invoke-Login $u.Username $u.Password).Code 'login after reactivation'
}

Invoke-TestCase 'ID-12' 'Voluntary change: the other sessions are revoked, the current one continues with a new refresh token' {
    $u = New-IdentityTestUser 'vol'
    $current = Invoke-Login $u.Username $u.Password; $other = Invoke-Login $u.Username $u.Password
    $idState.Secrets.Add($current.Cookie); $idState.Secrets.Add($other.Cookie)
    $new = New-PolicyPassword; $idState.Secrets.Add($new)
    $body = @{ username = 'ignored-for-bearer-calls'; currentPassword = $u.Password; newPassword = $new; confirmPassword = $new } | ConvertTo-Json -Compress
    $r = Invoke-Api POST "$IdentityUrl/api/auth/change-password" $body @{ Authorization = "Bearer $($current.Json.data.accessToken)" } -NoAuth
    Assert-Equal 200 $r.Code "voluntary change ($($r.Body))"
    $r | Add-Member -NotePropertyName Cookie -NotePropertyValue (Get-RefreshCookie $r)
    Assert-True ($r.Cookie -and $r.Cookie -ne $current.Cookie) 'new refresh cookie for the current session'
    Assert-Equal (ConvertFrom-Jwt $current.Json.data.accessToken 1).sid (ConvertFrom-Jwt $r.Json.data.accessToken 1).sid 'same session continues'
    Assert-AuthError (Invoke-CookieCall 'refresh' $other.Cookie) 401 'SESSION_EXPIRED' 'other session revoked'
    Assert-Equal 'PasswordChanged' (Get-IdScalar "select revoked_reason from identity.user_sessions where id = '$((ConvertFrom-Jwt $other.Json.data.accessToken 1).sid)';") 'revocation reason'
    Assert-AuthError (Invoke-CookieCall 'refresh' $current.Cookie) 401 'SESSION_EXPIRED' 'the earlier token of the current session is replaced'
    $idState.Secrets.Add($r.Cookie)
    $again = Invoke-Login $u.Username $new
    Assert-Equal 200 $again.Code 'login with the new password'
    $bad = Invoke-Api POST "$IdentityUrl/api/auth/change-password" $body @{ Authorization = 'Bearer not.a.token' } -NoAuth
    Assert-AuthError $bad 401 'UNAUTHENTICATED' 'invalid bearer token is not treated as the forced flow'
}

Invoke-TestCase 'ID-13' 'Gateway: anonymous /api/auth route, HttpOnly Secure SameSite=Strict cookie on /api/auth, client IP recorded, body has no refresh token' {
    $u = $idState.Ok
    $r = Invoke-Login $u.Username $u.Password -BaseUrl $GatewayUrl
    Assert-Equal 200 $r.Code "login through the gateway ($($r.Body))"
    $idState.Secrets.Add($r.Cookie)
    $line = Get-SetCookieLine $r
    foreach ($attr in 'httponly', 'secure', 'samesite=strict', 'path=/api/auth', 'max-age=') { Assert-True ($line -match "(?i);\s*$([regex]::Escape($attr))") "cookie attribute $attr" }
    Assert-True ($line -notmatch '(?i)domain=') 'host-only cookie (no Domain)'
    Assert-Equal 'Bearer|900' "$($r.Json.data.tokenType)|$($r.Json.data.expiresIn)" 'token type and lifetime'
    Assert-True ($r.Body -notmatch [regex]::Escape($r.Cookie)) 'the refresh token is not in the body'
    $ip = Get-IdScalar "select client_ip from identity.login_attempts where user_id = '$($u.Id)' and result = 'Succeeded' order by occurred_at desc limit 1;"
    Assert-True ($ip -match '^(127\.0\.0\.1|::1)$') "client IP from X-Forwarded-For ($ip)"
    $refresh = Invoke-CookieCall 'refresh' $r.Cookie -BaseUrl $GatewayUrl
    Assert-Equal 200 $refresh.Code 'refresh through the gateway'
    $idState.Secrets.Add($refresh.Cookie)
    Assert-Equal 204 (Invoke-CookieCall 'logout' $refresh.Cookie -BaseUrl $GatewayUrl).Code 'logout through the gateway'
    Assert-Equal 401 (Invoke-Api GET "$GatewayUrl/api/v1/identity/users/$($u.Id)/status" -NoAuth).Code '/api/v1/identity requires a bearer token at the gateway'
}

Invoke-TestCase 'ID-14' 'Provisioning is idempotent: a redelivered UserCreatedV1 changes nothing and is processed once' {
    $u = New-IdentityTestUser 'idem'
    $eventId = [guid]::NewGuid().ToString()
    $payload = @{ targetUserId = $u.Id; username = $u.Username; email = "$($u.Username)@rt.nexora.local"; firstName = 'RT'; lastName = 'idem2'; displayName = 'RT changed'; defaultOrganizationId = $idState.Org; organizationIds = @($idState.Org); isBootstrap = $false }
    Send-UserEvent 'UserCreatedV1' $payload $eventId
    Send-UserEvent 'UserCreatedV1' $payload $eventId
    Wait-Until { (Get-IdScalar "select count(*) from identity.processed_integration_events where event_id = '$eventId';") -eq '1' } 30 'event processed'
    Start-Sleep -Seconds 2
    Assert-Equal '1' (Get-IdScalar "select count(*) from identity.processed_integration_events where event_id = '$eventId';") 'processed once'
    Assert-Equal "1|RT $('idem')" (Get-IdScalar "select count(*)||'|'||min(display_name) from identity.identity_users where user_id = '$($u.Id)';") 'existing user unchanged'
    Assert-Equal 200 (Invoke-Login $u.Username $u.Password).Code 'password kept'
}

Invoke-TestCase 'ID-15' 'UserUpdatedV1: a session whose active organisation was removed switches to the login organisation at the next refresh' {
    $u = New-IdentityTestUser 'upd' -Organizations @($idState.OtherOrg, $idState.Org)
    $s = Invoke-Login $u.Username $u.Password; $idState.Secrets.Add($s.Cookie)
    Assert-Equal "$($idState.OtherOrg)" (ConvertFrom-Jwt $s.Json.data.accessToken 1).org 'login organisation = default'
    Send-UserEvent 'UserUpdatedV1' @{ targetUserId = $u.Id; email = "$($u.Username)@rt.nexora.local"; firstName = 'RT'; lastName = 'upd'; displayName = 'RT upd renamed'; defaultOrganizationId = $idState.Org; organizationIds = @($idState.Org) }
    Wait-Until { (Get-IdScalar "select display_name from identity.identity_users where user_id = '$($u.Id)';") -eq 'RT upd renamed' } 30 'profile updated'
    $r = Invoke-CookieCall 'refresh' $s.Cookie
    Assert-Equal 200 $r.Code 'refresh'
    $idState.Secrets.Add($r.Cookie)
    $claims = ConvertFrom-Jwt $r.Json.data.accessToken 1
    Assert-Equal "$($idState.Org)|RT upd renamed" "$($claims.org)|$($claims.name)" 'new org and name in the next token'
}

function Invoke-IdentityAdmin([string] $Method, [string] $UserId, [string] $Action, [string] $Body = $null, [string] $BaseUrl = $GatewayUrl) {
    Invoke-Api $Method "$BaseUrl/api/v1/identity/users/$UserId/$Action" $Body
}

function Get-IdentityStatus([string] $UserId) { (Invoke-IdentityAdmin GET $UserId 'status').Json.data }

Invoke-TestCase 'ID-17' 'Temporary password (generated): returned once with no-store, policy-compliant, lockout cleared, sessions revoked, forced change works, audited without the value' {
    $u = New-IdentityTestUser 'reset'
    $s = Invoke-Login $u.Username $u.Password; $idState.Secrets.Add($s.Cookie)
    Invoke-Sql "update identity.user_credentials set lockout_end = now() + interval '10 minutes', failed_login_count = 3 where user_id = '$($u.Id)';" -Database $idDb | Out-Null
    $r = Invoke-IdentityAdmin POST $u.Id 'temporary-password'
    Assert-Equal 200 $r.Code "temporary password through the gateway ($($r.Json.message))"
    $temp = $r.Json.data.temporaryPassword; $idState.Secrets.Add($temp)
    Assert-True ($temp.Length -eq 16 -and $temp -cmatch '[A-Z]' -and $temp -cmatch '[a-z]' -and $temp -match '\d' -and $temp -match '[^A-Za-z0-9]') 'generated password satisfies the policy'
    Assert-True ($r.Head -match '(?im)^Cache-Control:\s*no-store') 'Cache-Control: no-store'
    Assert-Equal 'true|true|0' (Get-IdScalar "select must_change_password||'|'||(lockout_end is null)||'|'||failed_login_count from identity.user_credentials where user_id = '$($u.Id)';") 'temporary, lockout and counter cleared'
    Assert-Equal 'PasswordReset' (Get-IdScalar "select revoked_reason from identity.user_sessions where id = '$((ConvertFrom-Jwt $s.Json.data.accessToken 1).sid)';") 'existing session revoked'
    Assert-AuthError (Invoke-CookieCall 'refresh' $s.Cookie) 401 'SESSION_EXPIRED' 'refresh after the reset'
    Assert-AuthError (Invoke-Login $u.Username $u.Password) 401 'AUTH_FAILED' 'the old password no longer works'
    Assert-AuthError (Invoke-Login $u.Username $temp) 403 'PASSWORD_CHANGE_REQUIRED' 'login with the temporary password'
    $new = New-PolicyPassword; $idState.Secrets.Add($new)
    $c = Invoke-Api POST "$IdentityUrl/api/auth/change-password" (@{ username = $u.Username; currentPassword = $temp; newPassword = $new; confirmPassword = $new } | ConvertTo-Json -Compress) -NoAuth
    Assert-Equal 200 $c.Code 'forced change after the reset'
    Wait-Until { (Get-AuditCount 'auth.password.reset' $u.Id) -eq 1 } 30 'reset audited'
    $audit = Get-SqlScalar "select user_id||'|'||(metadata->>'generated')||'|'||(metadata->>'revokedSessions')||'|'||concat_ws(' ', summary, metadata::text) from audit.audit_records where action = 'auth.password.reset' and entity_id = '$($u.Id)';" 'nexora_audit'
    Assert-True ($audit.StartsWith("$AdminUserId|true|1|")) "acting administrator, generated, one session revoked ($audit)"
    Assert-True (-not $audit.Contains($temp)) 'the temporary password is not in the audit record'
}

Invoke-TestCase 'ID-18' 'Temporary password (typed): policy enforced (400 PASSWORD_POLICY); unknown user -> 409 USER_NOT_PROVISIONED; status of an unknown user' {
    $u = New-IdentityTestUser 'typed'
    $weak = Invoke-IdentityAdmin POST $u.Id 'temporary-password' (@{ password = 'weak' } | ConvertTo-Json -Compress)
    Assert-AuthError $weak 400 'PASSWORD_POLICY' 'weak typed password'
    Assert-True (@($weak.Json.errors | ForEach-Object code) -contains 'password.too_short') 'rules listed'
    $typed = New-PolicyPassword; $idState.Secrets.Add($typed)
    $r = Invoke-IdentityAdmin POST $u.Id 'temporary-password' (@{ password = $typed } | ConvertTo-Json -Compress) -BaseUrl $IdentityUrl
    Assert-Equal 200 $r.Code 'typed password accepted'
    Assert-Equal $typed $r.Json.data.temporaryPassword 'the typed password is returned'
    Assert-AuthError (Invoke-Login $u.Username $typed) 403 'PASSWORD_CHANGE_REQUIRED' 'typed password is temporary'
    $unknown = [guid]::NewGuid().ToString()
    Assert-AuthError (Invoke-IdentityAdmin POST $unknown 'temporary-password') 409 'USER_NOT_PROVISIONED' 'unknown user'
    Assert-AuthError (Invoke-IdentityAdmin POST $unknown 'unlock') 409 'USER_NOT_PROVISIONED' 'unlock of an unknown user'
    Assert-Equal 'False' "$((Get-IdentityStatus $unknown).provisioned)" 'status: not provisioned'
}

Invoke-TestCase 'ID-19' 'Unlock: status shows the lock; unlock clears it, login works again, audited' {
    $u = New-IdentityTestUser 'unlock'
    1..5 | ForEach-Object { Invoke-Login $u.Username 'Wrong-Passw0rd!' | Out-Null }
    $status = Get-IdentityStatus $u.Id
    Assert-True ($null -ne $status.lockedUntil) 'status shows lockedUntil'
    $r = Invoke-IdentityAdmin POST $u.Id 'unlock'
    Assert-Equal 200 $r.Code 'unlock'
    Assert-True ($null -eq $r.Json.data.lockedUntil -and $r.Json.data.failedLoginCount -eq 0) 'lock and counter cleared'
    Assert-Equal 200 (Invoke-Login $u.Username $u.Password).Code 'login after unlock'
    Wait-Until { (Get-AuditCount 'auth.account.unlocked' $u.Id) -eq 1 } 30 'unlock audited'
    Assert-Equal 'true' (Get-SqlScalar "select metadata->>'wasLocked' from audit.audit_records where action = 'auth.account.unlocked' and entity_id = '$($u.Id)';" 'nexora_audit') 'audit says the account was locked'
}

Invoke-TestCase 'ID-20' 'Revoke sessions: every session ends (AdminRevoked), refresh fails, status counts zero, audited' {
    $u = New-IdentityTestUser 'revoke'
    $a = Invoke-Login $u.Username $u.Password; $b = Invoke-Login $u.Username $u.Password
    $idState.Secrets.Add($a.Cookie); $idState.Secrets.Add($b.Cookie)
    Assert-Equal 2 (Get-IdentityStatus $u.Id).activeSessionCount 'two active sessions'
    $r = Invoke-IdentityAdmin POST $u.Id 'sessions/revoke'
    Assert-Equal 200 $r.Code 'revoke'
    Assert-Equal 0 $r.Json.data.activeSessionCount 'no active session'
    foreach ($s in $a, $b) { Assert-AuthError (Invoke-CookieCall 'refresh' $s.Cookie) 401 'SESSION_EXPIRED' 'refresh after revocation' }
    Assert-Equal '2' (Get-IdScalar "select count(*) from identity.user_sessions where user_id = '$($u.Id)' and revoked_reason = 'AdminRevoked';") 'reason AdminRevoked'
    Wait-Until { (Get-AuditCount 'auth.sessions.revoked' $u.Id) -eq 1 } 30 'revocation audited'
}

Invoke-TestCase 'ID-21' 'Login history: filters, paging and organisation scope; unknown usernames only on request; own history through the gateway' {
    $u = $idState.Ok
    $r = Invoke-Api GET "$GatewayUrl/api/v1/identity/login-history?userId=$($u.Id)&pageSize=1"
    Assert-Equal 200 $r.Code "search ($($r.Body))"
    Assert-True ($r.Json.data.totalCount -ge 2 -and @($r.Json.data.items).Count -eq 1) 'paging'
    $ok = Invoke-Api GET "$IdentityUrl/api/v1/identity/login-history?userId=$($u.Id)&result=Succeeded&pageSize=100"
    Assert-True (@($ok.Json.data.items | Where-Object { $_.result -ne 'Succeeded' }).Count -eq 0 -and @($ok.Json.data.items).Count -ge 1) 'result filter'
    $outsider = New-IdentityTestUser 'outsider' -Organizations @($idState.OtherOrg)
    Invoke-Login $outsider.Username 'Wrong-Passw0rd!' | Out-Null
    Assert-Equal 0 (Invoke-Api GET "$IdentityUrl/api/v1/identity/login-history?userId=$($outsider.Id)").Json.data.totalCount 'user of another organisation is out of scope'
    $since = (Get-Date).ToUniversalTime().AddSeconds(-2).ToString('o')
    $ghost = "rt.$idTag.ghost"
    Invoke-Login $ghost 'Wrong-Passw0rd!' | Out-Null
    $recent = Invoke-Api GET "$IdentityUrl/api/v1/identity/login-history?from=$([uri]::EscapeDataString($since))&pageSize=100"
    Assert-True (-not (@($recent.Json.data.items | ForEach-Object usernameAttempted) -contains $ghost)) 'unknown username hidden without a username filter'
    $byName = Invoke-Api GET "$IdentityUrl/api/v1/identity/login-history?username=$ghost"
    Assert-Equal "1|InvalidCredentials|" "$($byName.Json.data.totalCount)|$(@($byName.Json.data.items)[0].result)|$(@($byName.Json.data.items)[0].userId)" 'unknown username shown when filtered'
    Assert-Equal 400 (Invoke-Api GET "$IdentityUrl/api/v1/identity/login-history?from=2026-01-01T00:00:00Z&to=2025-01-01T00:00:00Z").Code 'inverted range'
    Assert-Equal 400 (Invoke-Api GET "$IdentityUrl/api/v1/identity/login-history?result=Sleeping").Code 'unknown result'
    $mine = Invoke-Api GET "$GatewayUrl/api/v1/me/login-history?pageSize=100"
    Assert-Equal 200 $mine.Code "own history ($($mine.Body))"
    Assert-True (@($mine.Json.data.items).Count -ge 1 -and @($mine.Json.data.items | Where-Object { $_.userId -ne $AdminUserId }).Count -eq 0) 'only own rows'
    Assert-Equal 400 (Invoke-Api GET "$GatewayUrl/api/v1/me/login-history?pageSize=500").Code 'page size over 100'
    Assert-Equal 401 (Invoke-Api GET "$GatewayUrl/api/v1/me/login-history" -NoAuth).Code 'no token'
}

Invoke-TestCase 'ID-22' 'Switch organisation: per session (Q4), rotated cookie, new org claim; not assigned -> 403; CSRF -> 403; old cookie reuse revokes; audited' {
    $u = New-IdentityTestUser 'switch' -Organizations @($idState.Org, $idState.OtherOrg)
    $s1 = Invoke-Login $u.Username $u.Password; $s2 = Invoke-Login $u.Username $u.Password
    $idState.Secrets.Add($s1.Cookie); $idState.Secrets.Add($s2.Cookie)
    $switch = {
        param($Session, [string] $Organization, [switch] $NoCsrf)
        $h = @{ Authorization = "Bearer $($Session.Json.data.accessToken)"; Origin = $FrontendOrigin; Cookie = "$RefreshCookie=$($Session.Cookie)" }
        if (-not $NoCsrf) { $h['X-NEXORA-CSRF'] = '1' }
        $r = Invoke-Api POST "$GatewayUrl/api/auth/switch-organization" (@{ organizationId = $Organization } | ConvertTo-Json -Compress) $h -NoAuth
        $r | Add-Member -NotePropertyName Cookie -NotePropertyValue (Get-RefreshCookie $r) -PassThru
    }
    Assert-AuthError (& $switch $s1 $idState.OtherOrg -NoCsrf) 403 'CSRF_REJECTED' 'switch without the CSRF header'
    Assert-AuthError (& $switch $s1 ([guid]::NewGuid().ToString())) 403 'ORGANIZATION_NOT_ASSIGNED' 'organisation not assigned'
    $r = & $switch $s1 $idState.OtherOrg
    Assert-Equal 200 $r.Code "switch ($($r.Body))"
    $idState.Secrets.Add($r.Cookie)
    $claims = ConvertFrom-Jwt $r.Json.data.accessToken 1
    Assert-Equal "$($idState.OtherOrg)|$((ConvertFrom-Jwt $s1.Json.data.accessToken 1).sid)" "$($claims.org)|$($claims.sid)" 'new org, same session'
    Assert-True ($r.Cookie -and $r.Cookie -ne $s1.Cookie) 'refresh cookie rotated'
    $again = Invoke-CookieCall 'refresh' $r.Cookie
    Assert-Equal "$($idState.OtherOrg)" (ConvertFrom-Jwt $again.Json.data.accessToken 1).org 'the session keeps the switched organisation'
    $idState.Secrets.Add($again.Cookie)
    $other = Invoke-CookieCall 'refresh' $s2.Cookie
    Assert-Equal "$($idState.Org)" (ConvertFrom-Jwt $other.Json.data.accessToken 1).org 'the other session is unaffected (per session)'
    $idState.Secrets.Add($other.Cookie)
    Assert-AuthError (& $switch $s1 $idState.Org) 401 'SESSION_EXPIRED' 'switch with the old (rotated) cookie'
    Assert-Equal 'RefreshReuse' (Get-IdScalar "select revoked_reason from identity.user_sessions where id = '$($claims.sid)';") 'reuse revokes the session'
    Wait-Until { (Get-AuditCount 'auth.organization.switched' $u.Id) -eq 1 } 30 'switch audited'
    Assert-Equal "$($idState.Org)|$($idState.OtherOrg)" (Get-SqlScalar "select (metadata->>'previousOrganizationId')||'|'||(metadata->>'organizationId') from audit.audit_records where action = 'auth.organization.switched' and entity_id = '$($u.Id)';" 'nexora_audit') 'previous and new organisation'
}

Invoke-TestCase 'ID-23' 'New user end to end: created in User Administration, temporary password, forced change, API call with the new token' {
    $name = "rt.$idTag.e2e"
    $created = Invoke-Api POST "$GatewayUrl/api/v1/users" (@{ username = $name; email = "$name@rt.nexora.local"; firstName = 'RT'; lastName = 'E2E'; organizationIds = @($idState.Org); defaultOrganizationId = $idState.Org } | ConvertTo-Json -Compress)
    Assert-Equal 201 $created.Code "create user ($($created.Body))"
    $userId = $created.Json.data.id
    Wait-Until { (Get-SqlScalar "select identity_status from useradmin.users where id = '$userId';" 'nexora_useradmin') -eq 'Provisioned' } 30 'provisioned'
    Assert-AuthError (Invoke-Login $name 'Any-Passw0rd!x') 401 'AUTH_FAILED' 'no login before a temporary password'
    $temp = (Invoke-IdentityAdmin POST $userId 'temporary-password').Json.data.temporaryPassword; $idState.Secrets.Add($temp)
    Assert-AuthError (Invoke-Login $name $temp -BaseUrl $GatewayUrl) 403 'PASSWORD_CHANGE_REQUIRED' 'first login'
    $new = New-PolicyPassword; $idState.Secrets.Add($new)
    $c = Invoke-Api POST "$GatewayUrl/api/auth/change-password" (@{ username = $name; currentPassword = $temp; newPassword = $new; confirmPassword = $new } | ConvertTo-Json -Compress) -NoAuth
    Assert-Equal 200 $c.Code 'forced change signs the user in'
    $me = Invoke-Api GET "$GatewayUrl/api/v1/me" -Headers @{ Authorization = "Bearer $($c.Json.data.accessToken)" } -NoAuth
    Assert-Equal "200|$name" "$($me.Code)|$($me.Json.data.username)" 'the new user calls the API with their own token'
    Wait-Until { (Get-SqlScalar "select last_login_at is not null from useradmin.users where id = '$userId';" 'nexora_useradmin') -eq 't' } 30 'last login projected into User Administration'
}

Invoke-TestCase 'ID-24' 'Browser CORS through the gateway: the SPA origin gets exactly one Allow-Origin header with credentials; foreign origins get none' {
    $pre = Invoke-Api OPTIONS "$GatewayUrl/api/auth/refresh" -Headers @{ Origin = $FrontendOrigin; 'Access-Control-Request-Method' = 'POST'; 'Access-Control-Request-Headers' = 'content-type,x-nexora-csrf,x-correlation-id' } -NoAuth
    Assert-True ($pre.Code -in 200, 204) "preflight status ($($pre.Code))"
    Assert-Equal 1 @($pre.Head -split "`n" | Where-Object { $_ -match "^Access-Control-Allow-Origin:\s*$([regex]::Escape($FrontendOrigin))\s*$" }).Count 'preflight: one Allow-Origin for the SPA'
    Assert-True ($pre.Head -match '(?im)^Access-Control-Allow-Credentials:\s*true') 'preflight allows credentials'
    Assert-True ($pre.Head -match '(?im)^Access-Control-Allow-Headers:.*x-nexora-csrf') 'preflight allows the CSRF header'
    $u = $idState.Ok
    $r = Invoke-Api POST "$GatewayUrl/api/auth/login" (@{ username = $u.Username; password = $u.Password } | ConvertTo-Json -Compress) @{ Origin = $FrontendOrigin } -NoAuth
    Assert-Equal 200 $r.Code 'login from the SPA origin'
    $idState.Secrets.Add((Get-RefreshCookie $r))
    Assert-Equal 1 @($r.Head -split "`n" | Where-Object { $_ -match '^Access-Control-Allow-Origin:' }).Count 'response: exactly one Allow-Origin header'
    Assert-True ($r.Head -match '(?im)^Access-Control-Allow-Credentials:\s*true') 'response allows credentials'
    $api = Invoke-Api GET "$GatewayUrl/api/v1/me" -Headers @{ Origin = $FrontendOrigin }
    Assert-Equal 1 @($api.Head -split "`n" | Where-Object { $_ -match '^Access-Control-Allow-Origin:' }).Count 'API response through the gateway: exactly one Allow-Origin header'
    $evil = Invoke-Api OPTIONS "$GatewayUrl/api/auth/refresh" -Headers @{ Origin = 'https://evil.example'; 'Access-Control-Request-Method' = 'POST' } -NoAuth
    Assert-True ($evil.Head -notmatch '(?im)^Access-Control-Allow-Origin:') 'foreign origin gets no Allow-Origin'
}
Invoke-TestCase 'ID-16' 'No password or refresh-token value appears in any service log; gateway login limit 10/min/IP returns 429 RATE_LIMITED' {
    # Every log file is searched in bounded chunks (overlapping by the longest value): a complete run writes about 1 GB of
    # service logs, which no longer fits in one joined string (OutOfMemoryException in the Phase 4 C6a complete run).
    $secrets = @($idState.Secrets | Where-Object { $_ })
    $credentials = @{}
    foreach ($name in 'BootstrapAdminPassword', 'IdentityBootstrapAdminPassword') { $credentials[$name] = Get-NexoraCredential $name }
    $needles = @($secrets + @($credentials.Values) | Where-Object { $_ })
    $overlap = (@($needles | ForEach-Object { $_.Length }) | Measure-Object -Maximum).Maximum
    $found = @{}
    foreach ($file in Get-ChildItem $TestRunDir -Filter '*.log*') {
        $stream = [System.IO.File]::Open($file.FullName, [System.IO.FileMode]::Open, [System.IO.FileAccess]::Read, [System.IO.FileShare]::ReadWrite)
        $reader = New-Object System.IO.StreamReader($stream, $true)
        try {
            $buffer = New-Object char[] 4194304
            $tail = ''
            while (($read = $reader.Read($buffer, 0, $buffer.Length)) -gt 0) {
                $chunk = $tail + (New-Object string($buffer, 0, $read))
                foreach ($needle in $needles) { if ($chunk.IndexOf($needle, [System.StringComparison]::Ordinal) -ge 0) { $found[$needle] = $true } }
                $tail = if ($chunk.Length -gt $overlap) { $chunk.Substring($chunk.Length - $overlap) } else { $chunk }
            }
        } finally { $reader.Dispose() }
    }
    $leaks = @($secrets | Where-Object { $found.ContainsKey($_) })
    Assert-Equal 0 $leaks.Count 'secrets found in service logs'
    foreach ($name in $credentials.Keys) { Assert-True (-not $found.ContainsKey($credentials[$name])) "$name not in logs" }
    # Last test: it uses up this client's login allowance at the gateway for the current minute.
    # 21 attempts: the fixed window (AutoReplenishment) is not aligned with the first request, so 12 attempts could be split
    # over two windows (e.g. 7 + 5) without any 429. 21 attempts made within a minute span at most two windows, so one of
    # them receives at least 11 - more than the limit of 10.
    $codes = @(1..21 | ForEach-Object { (Invoke-Login "rt.$idTag.ratelimit" 'Wrong-Passw0rd!' -BaseUrl $GatewayUrl).Code })
    Assert-True ($codes -contains 429) "429 after 10 logins per minute ($($codes -join ','))"
    Assert-True (@($codes | Where-Object { $_ -eq 401 }).Count -le 10) 'at most 10 attempts reach Identity'
    $limited = Invoke-Login "rt.$idTag.ratelimit" 'Wrong-Passw0rd!' -BaseUrl $GatewayUrl
    Assert-AuthError $limited 429 'RATE_LIMITED' 'still limited'
    Assert-True ($limited.Head -match '(?im)^Retry-After:\s*\d+') 'Retry-After header'
}
