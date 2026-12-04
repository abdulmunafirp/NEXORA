<#
.SYNOPSIS
    Self-service password reset runtime tests (Phase 3 C8, PasswordSelfServiceReset.md). Dot-sourced by Invoke-RuntimeTests.ps1.

.DESCRIPTION
    PR-00..PR-09: email projection, forgot by username and email (one email with the link, hashed token), no email for
    unknown / inactive / locked / password-less accounts with the identical answer, uniform timing, reset (old password
    refused, new accepted, lockout cleared, sessions revoked, audit, confirmation email), single use / replaced /
    expired links, policy failures keep the link, per-account cap and gateway limit, concurrent resets, no token in
    logs / audit / stored emails. With -IncludeOutageTests: PR-10 Notification down during a request, PR-11 User
    Administration down while Identity back-fills missing email addresses.

    Requests go to Identity directly (7111) so the gateway's per-client limit on /api/auth/password/* does not interfere;
    PR-07 checks that limit through the gateway. Emails are read from the run's Pickup folder.

    Author: admin@nexroa.com
    Copyright: (c) 2026 NEXORA
#>

$prTag = [guid]::NewGuid().ToString('N').Substring(0, 6)
$pr = @{}
$prForgot = "$IdentityUrl/api/auth/password/forgot"
$prReset = "$IdentityUrl/api/auth/password/reset"
$prMessage = 'If the account exists, an email with a reset link has been sent.'

function Get-PrScalar([string] $Sql) { Get-SqlScalar $Sql 'nexora_identity' }

function New-PrUser([string] $Name) {
    $username = "rt.$prTag.$Name"
    $r = Invoke-Api POST "$UserAdminUrl/api/v1/users" (@{ username = $username; email = "$username@RT.nexora.local"; firstName = 'RT'; lastName = $Name; organizationIds = @($pr.Company); defaultOrganizationId = $pr.Company } | ConvertTo-Json -Compress)
    Assert-Equal 201 $r.Code "create $username ($($r.Body))"
    $id = $r.Json.data.id
    Wait-Until { (Get-SqlScalar "select identity_status from useradmin.users where id = '$id';" 'nexora_useradmin') -eq 'Provisioned' } 60 "provisioning of $username"
    $password = New-PolicyPassword
    Invoke-Sql "update identity.user_credentials set password_hash = '$(New-PasswordHashV3 $password)', must_change_password = false where user_id = '$id';" -Database 'nexora_identity' | Out-Null
    Wait-Until { [bool](Get-SqlScalar "select 1 from notification.user_contacts where user_id = '$id';" 'nexora_notification') } 60 "notification contact of $username"
    [pscustomobject]@{ Id = $id; Username = $username; Email = "$username@rt.nexora.local"; Password = $password }
}

function Invoke-PrForgot([string] $Value, [string] $Url = $prForgot) {
    $sw = [Diagnostics.Stopwatch]::StartNew()
    $r = Invoke-Api POST $Url (@{ usernameOrEmail = $Value } | ConvertTo-Json -Compress) -NoAuth
    $r | Add-Member -NotePropertyName Ms -NotePropertyValue $sw.ElapsedMilliseconds -PassThru -Force
}

function Invoke-PrReset([string] $Token, [string] $Password, [string] $Confirm = $Password) {
    Invoke-Api POST $prReset (@{ token = $Token; newPassword = $Password; confirmPassword = $Confirm } | ConvertTo-Json -Compress) -NoAuth
}

function Get-PrTokenCount($User) { [int](Get-PrScalar "select count(*) from identity.password_reset_tokens where user_id = '$($User.Id)';") }

function Get-PrEmailCount($User, [string] $Type = 'identity.password-reset') {
    [int](Get-SqlScalar "select count(*) from notification.email_messages where recipient_user_id = '$($User.Id)' and type_code = '$Type';" 'nexora_notification')
}

# The link of the newest sent reset email, read from the Pickup folder (the stored body is redacted).
function Get-PrToken($User, [int] $Expected) {
    $sql = "select replace(id::text, '-', '') from notification.email_messages where recipient_user_id = '$($User.Id)' and type_code = 'identity.password-reset' and status = 'Sent' order by created_at desc limit 1;"
    Wait-Until { (Get-PrEmailCount $User) -ge $Expected -and [bool](Get-SqlScalar $sql 'nexora_notification') -and (Test-Path (Join-Path $NotificationPickupDir "$(Get-SqlScalar $sql 'nexora_notification').eml")) } 60 "reset email $Expected of $($User.Username)"
    $text = Get-Content (Join-Path $NotificationPickupDir "$(Get-SqlScalar $sql 'nexora_notification').eml") -Raw
    $decoded = ($text -replace "=\r?\n", '') -replace '=3D', '='
    $m = [regex]::Match($decoded, 'token=([A-Za-z0-9_\-]{20,})')
    Assert-True $m.Success 'reset link in the email'
    $m.Groups[1].Value
}

function Assert-PrNeutral($Response, [string] $What) {
    Assert-Equal 202 $Response.Code "$What status ($($Response.Body))"
    Assert-Equal $prMessage $Response.Json.message "$What message"
}

function Get-PrAuditReason($User, [string] $Since) {
    Get-SqlScalar "select string_agg(metadata->>'reason', ',' order by occurred_at) from audit.audit_records where action = 'auth.password.reset-requested' and entity_id = '$($User.Id)' and occurred_at >= '$Since';" 'nexora_audit'
}

# ---- Set-up --------------------------------------------------------------------------------------------------------
$prTypes = @{}
foreach ($t in (Invoke-Api GET "$UserAdminUrl/api/v1/organization-unit-types").Json.data) { $prTypes[$t.code] = $t.id }
$prEnterprise = Get-SqlScalar "select id from useradmin.organization_units where parent_id is null;" 'nexora_useradmin'
$prCreated = Invoke-Api POST "$UserAdminUrl/api/v1/organizations" (@{ typeId = $prTypes['COMPANY']; parentId = $prEnterprise; code = "RT-PR-$prTag"; name = "RT reset $prTag"; baseCurrencyCode = 'USD' } | ConvertTo-Json -Compress)
$pr.Company = $prCreated.Json.data.id

Write-Host "`n[PR] Password self-service reset" -ForegroundColor Cyan

Invoke-TestCase 'PR-00' 'Set-up and schema: identity_users.email and password_reset_tokens exist; new users are projected with their email lower-cased' {
    Assert-True ([bool]$pr.Company) "company created ($($prCreated.Body))"
    Assert-Equal '1' (Get-PrScalar "select count(*) from information_schema.columns where table_schema = 'identity' and table_name = 'identity_users' and column_name = 'email';") 'email column'
    Assert-Equal '1' (Get-PrScalar "select count(*) from information_schema.tables where table_schema = 'identity' and table_name = 'password_reset_tokens';") 'token table'
    foreach ($n in 'u1', 'u2', 'u3', 'inactive', 'locked', 'nopw', 'timing', 'outage') { $pr[$n] = New-PrUser $n }
    Wait-Until { (Get-PrScalar "select email from identity.identity_users where user_id = '$($pr.u1.Id)';") -eq $pr.u1.Email } 60 'email projected lower-cased'
}

Invoke-TestCase 'PR-01' 'Forgot by username and by email (any case): 202, one reset email each with a working link format; only SHA-256 hashes stored; the newer link replaces the older' {
    Assert-PrNeutral (Invoke-PrForgot $pr.u1.Username.ToUpper()) 'by username'
    $pr.TokenA = Get-PrToken $pr.u1 1
    Assert-PrNeutral (Invoke-PrForgot $pr.u1.Email.ToUpper()) 'by email'
    $pr.TokenB = Get-PrToken $pr.u1 2
    Assert-True ($pr.TokenA -ne $pr.TokenB) 'two different links'
    Assert-Equal 2 (Get-PrTokenCount $pr.u1) 'two token rows'
    $hashes = @(Invoke-Sql "select token_hash from identity.password_reset_tokens where user_id = '$($pr.u1.Id)';" -Scalar -Database 'nexora_identity')
    Assert-True (@($hashes | Where-Object { $_ -match '^[0-9a-f]{64}$' }).Count -eq 2 -and $hashes -notcontains $pr.TokenA -and $hashes -notcontains $pr.TokenB) 'only hashes stored'
    Assert-Equal '1' (Get-PrScalar "select count(*) from identity.password_reset_tokens where user_id = '$($pr.u1.Id)' and invalidated_at is not null;") 'older link invalidated'
}

Invoke-TestCase 'PR-02' 'Unknown, inactive, locked and password-less accounts: the same 202 answer, no token, no email; the audit records the reason' {
    $since = (Get-Date).ToUniversalTime().AddSeconds(-2).ToString('o')
    $rv = (Invoke-Api GET "$UserAdminUrl/api/v1/users/$($pr.inactive.Id)").Json.data.rowVersion
    Assert-Equal 200 (Invoke-Api POST "$UserAdminUrl/api/v1/users/$($pr.inactive.Id)/deactivate" (@{ reason = 'RT reset test'; rowVersion = $rv } | ConvertTo-Json -Compress)).Code 'deactivate'
    Wait-Until { (Get-PrScalar "select active::text from identity.identity_users where user_id = '$($pr.inactive.Id)';") -eq 'false' } 30 'inactive in Identity'
    Invoke-Sql "update identity.user_credentials set lockout_end = now() + interval '10 minutes' where user_id = '$($pr.locked.Id)'; update identity.user_credentials set password_hash = null where user_id = '$($pr.nopw.Id)';" -Database 'nexora_identity' | Out-Null
    Assert-PrNeutral (Invoke-PrForgot "rt.$prTag.nobody") 'unknown username'
    Assert-PrNeutral (Invoke-PrForgot "nobody.$prTag@rt.nexora.local") 'unknown email'
    foreach ($u in $pr.inactive, $pr.locked, $pr.nopw) { Assert-PrNeutral (Invoke-PrForgot $u.Username) $u.Username }
    Start-Sleep -Seconds 3
    foreach ($u in $pr.inactive, $pr.locked, $pr.nopw) {
        Assert-Equal 0 (Get-PrTokenCount $u) "no token for $($u.Username)"
        Assert-Equal 0 (Get-PrEmailCount $u) "no email for $($u.Username)"
    }
    Wait-Until { (Get-PrAuditReason $pr.inactive $since) -eq 'inactive' -and (Get-PrAuditReason $pr.locked $since) -eq 'locked' -and (Get-PrAuditReason $pr.nopw $since) -eq 'no_password' } 30 'reasons audited'
    Wait-Until { [int](Get-SqlScalar "select count(*) from audit.audit_records where action = 'auth.password.reset-requested' and metadata->>'reason' = 'unknown' and occurred_at >= '$since' and metadata->>'usernameAttempted' in ('rt.$prTag.nobody', 'n***@rt.nexora.local');" 'nexora_audit') -ge 2 } 30 'unknown requests audited'
    Assert-Equal "n***@rt.nexora.local" (Get-SqlScalar "select metadata->>'usernameAttempted' from audit.audit_records where action = 'auth.password.reset-requested' and metadata->>'usernameAttempted' like 'n***@%' and occurred_at >= '$since' limit 1;" 'nexora_audit') 'typed email masked'
}

Invoke-TestCase 'PR-03' 'Timing: answers for an existing account and an unknown one take the minimum duration and differ by less than 250 ms on average' {
    $known = @(); $unknown = @()
    foreach ($i in 1..3) { $known += (Invoke-PrForgot $pr.timing.Username).Ms; $unknown += (Invoke-PrForgot "rt.$prTag.ghost$i").Ms }
    $k = ($known | Measure-Object -Average).Average; $u = ($unknown | Measure-Object -Average).Average
    Assert-True (($known + $unknown | Measure-Object -Minimum).Minimum -ge 380) "minimum duration (known $($known -join '/') ms, unknown $($unknown -join '/') ms)"
    Assert-True ([math]::Abs($k - $u) -lt 250) "similar timing (known $k ms, unknown $u ms)"
}

Invoke-TestCase 'PR-04' 'Reset with the link: 200; old password refused, new accepted; lockout cleared; earlier sessions revoked; audited; confirmation email (redacted after sending)' {
    $login = Invoke-Login $pr.u1.Username $pr.u1.Password
    Assert-Equal 200 $login.Code "login before the reset ($($login.Body))"
    $cookie = Get-RefreshCookie $login
    Invoke-Sql "update identity.user_credentials set lockout_end = now() + interval '10 minutes', failed_login_count = 2 where user_id = '$($pr.u1.Id)';" -Database 'nexora_identity' | Out-Null
    $new = New-PolicyPassword
    $r = Invoke-PrReset $pr.TokenB $new
    Assert-Equal 200 $r.Code "reset ($($r.Body))"
    Assert-Equal '|0' (Get-PrScalar "select coalesce(lockout_end::text, '')||'|'||failed_login_count from identity.user_credentials where user_id = '$($pr.u1.Id)';") 'lockout cleared'
    Assert-Equal 401 (Invoke-Login $pr.u1.Username $pr.u1.Password).Code 'old password refused'
    Assert-Equal 200 (Invoke-Login $pr.u1.Username $new).Code 'new password accepted'
    Assert-Equal 401 (Invoke-CookieCall 'refresh' $cookie).Code 'earlier session revoked'
    Assert-True ([int](Get-PrScalar "select count(*) from identity.user_sessions where user_id = '$($pr.u1.Id)' and revoked_reason = 'PasswordReset';") -ge 1) 'revoked with reason PasswordReset'
    $pr.u1.Password = $new
    Wait-Until { (Get-SqlScalar "select outcome from audit.audit_records where action = 'auth.password.reset' and entity_id = '$($pr.u1.Id)' order by occurred_at desc limit 1;" 'nexora_audit') -eq 'Succeeded' } 30 'reset audited'
    Wait-Until { (Get-SqlScalar "select status||'|'||body_redacted::text||'|'||body_text from notification.email_messages where recipient_user_id = '$($pr.u1.Id)' and type_code = 'identity.password-changed';" 'nexora_notification') -eq 'Sent|true|[redacted]' } 60 'confirmation email sent and redacted'
}

Invoke-TestCase 'PR-05' 'Single use: the used link, the replaced link and an expired link answer 400 password_reset.invalid_token' {
    foreach ($t in $pr.TokenB, $pr.TokenA, 'not-a-token-at-all-000000000') {
        $r = Invoke-PrReset $t (New-PolicyPassword)
        Assert-Equal 400 $r.Code "refused ($($r.Body))"
        Assert-True (@($r.Json.errors | ForEach-Object code) -contains 'password_reset.invalid_token') 'invalid token code'
    }
    Assert-PrNeutral (Invoke-PrForgot $pr.u1.Username) 'third request'
    $c = Get-PrToken $pr.u1 3
    Invoke-Sql "update identity.password_reset_tokens set expires_at = now() - interval '1 minute' where user_id = '$($pr.u1.Id)' and used_at is null and invalidated_at is null;" -Database 'nexora_identity' | Out-Null
    $r = Invoke-PrReset $c (New-PolicyPassword)
    Assert-True ($r.Code -eq 400 -and @($r.Json.errors | ForEach-Object code) -contains 'password_reset.invalid_token') "expired link refused ($($r.Body))"
    Wait-Until { [int](Get-SqlScalar "select count(*) from audit.audit_records where action = 'auth.password.reset' and outcome = 'Failed' and entity_id = '$($pr.u1.Id)' and metadata->>'reason' in ('already_used','replaced','expired');" 'nexora_audit') -ge 3 } 30 'refusals audited'
}

Invoke-TestCase 'PR-06' 'Policy: too short, mismatch and the current password are refused with password.* codes; the link still works afterwards' {
    Assert-PrNeutral (Invoke-PrForgot $pr.u2.Username) 'request'
    $t = Get-PrToken $pr.u2 1
    $short = Invoke-PrReset $t 'Ab1!'
    Assert-True ($short.Code -eq 400 -and @($short.Json.errors | ForEach-Object code) -contains 'PASSWORD_POLICY') "too short ($($short.Body))"
    $mismatch = Invoke-PrReset $t (New-PolicyPassword) (New-PolicyPassword)
    Assert-True (@($mismatch.Json.errors | ForEach-Object code) -contains 'password.confirmation_mismatch') "mismatch ($($mismatch.Body))"
    $reused = Invoke-PrReset $t $pr.u2.Password
    Assert-True (@($reused.Json.errors | ForEach-Object code) -contains 'password.reused') "current password ($($reused.Body))"
    $ok = Invoke-PrReset $t (New-PolicyPassword)
    Assert-Equal 200 $ok.Code "the link still works ($($ok.Body))"
}

Invoke-TestCase 'PR-07' 'Limits: the 4th request of an account within an hour sends nothing (throttled); the gateway answers 429 after 5 forgot requests a minute from one client' {
    $since = (Get-Date).ToUniversalTime().AddSeconds(-2).ToString('o')
    $before = Get-PrTokenCount $pr.u1
    Assert-PrNeutral (Invoke-PrForgot $pr.u1.Username) '4th request'
    Assert-Equal $before (Get-PrTokenCount $pr.u1) 'no new token'
    Wait-Until { (Get-PrAuditReason $pr.u1 $since) -eq 'throttled' } 30 'throttled audited'
    $codes = foreach ($i in 1..7) { (Invoke-PrForgot "rt.$prTag.flood$i" "$GatewayUrl/api/auth/password/forgot").Code }
    Assert-True (@($codes | Where-Object { $_ -eq 429 }).Count -ge 1 -and $codes[0] -eq 202) "gateway limit ($($codes -join ','))"
}

Invoke-TestCase 'PR-08' 'Concurrency: two resets with the same link at once - exactly one succeeds' {
    Assert-PrNeutral (Invoke-PrForgot $pr.u3.Username) 'request'
    $t = Get-PrToken $pr.u3 1
    Add-Type -AssemblyName System.Net.Http
    $client = New-Object System.Net.Http.HttpClient
    try {
        $tasks = foreach ($i in 1..2) {
            $body = @{ token = $t; newPassword = (New-PolicyPassword); confirmPassword = $null }
            $body.confirmPassword = $body.newPassword
            $client.PostAsync($prReset, (New-Object System.Net.Http.StringContent(($body | ConvertTo-Json -Compress), [Text.Encoding]::UTF8, 'application/json')))
        }
        [Threading.Tasks.Task]::WaitAll([Threading.Tasks.Task[]]$tasks)
        $codes = @($tasks | ForEach-Object { [int]$_.Result.StatusCode } | Sort-Object)
    }
    finally { $client.Dispose() }
    Assert-Equal '200,400' ($codes -join ',') 'one winner'
}

Invoke-TestCase 'PR-09' 'Secrets: no reset token in the Identity or Notification logs or in audit records; the stored reset emails are redacted' {
    $tokens = @($pr.TokenA, $pr.TokenB)
    Assert-True (@($tokens | Where-Object { $_ }).Count -eq 2) 'tokens captured by PR-01'
    foreach ($log in 'identity', 'notification') {
        $text = (Get-ServiceLog $log) -join "`n"
        foreach ($t in $tokens) { Assert-True (-not $text.Contains($t)) "token not in the $log log" }
    }
    foreach ($t in $tokens) { Assert-Equal '0' (Get-SqlScalar "select count(*) from audit.audit_records where (coalesce(metadata::text,'')||coalesce(new_values::text,'')||summary) like '%$t%';" 'nexora_audit') 'token not audited' }
    $ids = (@($pr.u1, $pr.u2, $pr.u3, $pr.timing) | ForEach-Object { "'$($_.Id)'" }) -join ','
    Assert-True ([int](Get-SqlScalar "select count(*) from notification.email_messages where recipient_user_id in ($ids) and type_code like 'identity.%';" 'nexora_notification') -ge 5) 'security emails of this run exist'
    Assert-Equal '0' (Get-SqlScalar "select count(*) from notification.email_messages where recipient_user_id in ($ids) and type_code like 'identity.%' and status <> 'Queued' and (not body_redacted or body_text <> '[redacted]');" 'nexora_notification') 'security emails of this run redacted'
}

if ($IncludeOutageTests) {
    Invoke-TestCase 'PR-10' 'Outage: Notification stopped during a request - 202 at once, the token is stored, the email follows after the restart' {
        Stop-TestService $script:notificationService
        Wait-Until { -not (Test-NexoraPortInUse 7191) -and -not (Test-NexoraPortInUse 7192) } 60 'Notification ports released'
        try {
            $r = Invoke-PrForgot $pr.outage.Username
            Assert-PrNeutral $r 'request while Notification is down'
            Assert-True ($r.Ms -lt 3000) "answered at once ($($r.Ms) ms)"
            Assert-Equal 1 (Get-PrTokenCount $pr.outage) 'token stored'
        }
        finally {
            $script:notificationService = Start-TestService 'notification-pr10' $NotificationProject 7191 (Get-NotificationTestSettings)
            Wait-Until { (Invoke-Api GET "$NotificationUrl/health/ready" -NoAuth).Code -eq 200 } 90 'Notification readiness'
        }
        Get-PrToken $pr.outage 1 | Out-Null
    }

    Invoke-TestCase 'PR-11' 'Outage: User Administration stopped while Identity starts - the email backfill retries and fills the missing address after the restart' {
        $uaProject = Join-Path $NexoraApiRoot 'src\Services\UserAdmin\Nexora.UserAdmin.Api'
        $idProject = Join-Path $NexoraApiRoot 'src\Services\Identity\Nexora.Identity.Api'
        $idSettings = $testRetries.Clone(); $idSettings['Identity__PasswordReset__BackfillRetrySeconds'] = '3'
        Stop-TestService $script:userAdmin
        Stop-TestService $script:identity
        Wait-Until { -not (Test-NexoraPortInUse 7121) -and -not (Test-NexoraPortInUse 7111) } 60 'ports released'
        Invoke-Sql "update identity.identity_users set email = null where user_id = '$($pr.u3.Id)';" -Database 'nexora_identity' | Out-Null
        try {
            $script:identity = Start-TestService 'identity-pr11' $idProject 7111 $idSettings
            Wait-Until { (Invoke-Api GET "$IdentityUrl/health/ready" -NoAuth).Code -eq 200 } 90 'Identity readiness'
            Start-Sleep -Seconds 5
            Assert-Equal '' (Get-PrScalar "select coalesce(email, '') from identity.identity_users where user_id = '$($pr.u3.Id)';") 'still missing while User Administration is down'
        }
        finally {
            $script:userAdmin = Start-TestService 'useradmin-pr11' $uaProject 7121 $testRetries
            Wait-Until { (Invoke-Api GET "$UserAdminUrl/health/ready" -NoAuth).Code -eq 200 } 90 'User Administration readiness'
        }
        Wait-Until { (Get-PrScalar "select email from identity.identity_users where user_id = '$($pr.u3.Id)';") -eq $pr.u3.Email } 60 'address back-filled'
    }
}
