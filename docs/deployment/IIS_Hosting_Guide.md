# NEXORA — Hosting on IIS: Step-by-Step Guide

Updated 2026-12-05: the build step is now one batch file, and a new installation is set up with a temporary setup
account (no organisation needs to exist beforehand).

Follow the 9 steps in order on the server, signed in as an administrator. Run every PowerShell script in
**PowerShell → Run as administrator**. The scripts are at the bottom of this page.

## Before you start

- Windows Server 2022 or newer
- An SSL certificate (`.pfx`) for the site name users will type, e.g. `erp.yourcompany.local`
- Your email (SMTP) server details
- The NEXORA source folder copied to `C:\Source\NEXORA`

## Steps

1. **Turn on IIS.** Run Script 1. Open `http://localhost` in a browser and check the IIS welcome page appears.
2. **Install the add-ons**, with default options: ASP.NET Core 10 Hosting Bundle, .NET 10 SDK, Node.js 22,
   IIS URL Rewrite, IIS Application Request Routing. Restart the server.
3. **Turn on forwarding.** In IIS Manager (`inetmgr`), click the server name → **Application Request Routing Cache** →
   **Server Proxy Settings** → tick **Enable proxy** → **Apply**.
4. **Install the helper programs** as Windows services: PostgreSQL 18, RabbitMQ 4.1, Memurai (cache, port 6379, with a
   password of letters and digits only) and ClamAV (port 3310). Then run Script 2 and Script 3. Save every password they show or create.
5. **Build NEXORA.** Open **Command Prompt → Run as administrator** and type:

   ```
   C:\Source\NEXORA\deploy\iis\Publish-Nexora-IIS.bat
   ```

   Wait until the last line says **RESULT: SUCCESS** (about 5 to 10 minutes). It creates the ready-to-run folders under
   `C:\Nexora\sites`. If it says **RESULT: FAILED**, read the **ERROR** line above it (see *If something fails*).
6. **Create the IIS sites.** Edit the first two lines of Script 5 (your site name and `.pfx` path), then run it.
7. **Fill in the settings.** Edit the lines at the top of Script 6, then run it. Write down the
   **temporary password for setup-admin** it prints, and keep it private.
8. **Start and check.** Run Script 7. All lines must say **OK**.
9. **First-time setup.** Follow *First-time setup* below, once, on the new installation.

Done: NEXORA is running on IIS.

## First-time setup (temporary setup account)

A brand-new NEXORA has no companies and no users. At its first start it creates one temporary account, **setup-admin**,
that can do one thing: create the first organisation. You then use it to create the real administrator, and NEXORA
deletes **setup-admin** by itself. Do these steps once, in this order.

**A. Sign in as setup-admin**

1. Open `https://erp.yourcompany.local` in a browser.
2. Username: `setup-admin`. Password: the temporary password Script 6 printed.
3. NEXORA asks for a new password. Choose a strong one and write it down — you need it again in part C.

**B. Create the first organisation and company**

1. The **First-time setup** page opens by itself.
2. Under **Enterprise**, type a **Code** (letters, digits, `-` and `_` only, e.g. `YOURGROUP`) and a **Name**
   (e.g. `Your Group`). **Legal name** is optional.
3. Under **First company**, type a different **Code** (e.g. `YOURCO`) and a **Name** (e.g. `Your Company LLC`).
   **Legal name** and **Registration number** are optional.
4. **Base currency**: three letters, e.g. `AED`, `USD` or `EUR`. Choose carefully — it cannot be changed once
   accounting data exists.
5. Click **Create organisation**, then **Sign in again**.

**C. Create the permanent administrator**

1. Sign in again as `setup-admin` with the password you chose in part A. You now see the normal NEXORA screens.
2. Go to **Administration → Users** and click **New user**. Fill in the username, email, first and last name, choose
   the company under **Organisations** (also as **Default organisation**), and click **Create user**.
3. Open the new user. On the **Roles** tab, tick **System Administrator** for the company and click **Save roles**.
4. On the **Security** tab, click **Set temporary password**, then **Set temporary password** again. Copy the
   password shown (it is shown only once) and click **I have copied it**. If the button is grey, wait a few seconds:
   the login account is still being created.
5. Sign out. Sign in as the new administrator with that temporary password and choose their own password.
   This first sign-in is required — **setup-admin** is only removed after it.

**D. Remove the temporary account**

1. In PowerShell (as administrator) run `iisreset`.
2. NEXORA now deletes **setup-admin** for good and records it in the audit trail. It will never be created again.
3. Run Script 8 to delete the setup password from the settings.
4. Check: signing in as `setup-admin` now fails with the normal message **Invalid username or password.**

From now on, sign in only with the permanent administrator and the users they create.

## If something fails

- **Script 7 shows FAIL and *Invalid URI: The hostname could not be parsed*:** the RabbitMQ password contains a
  character such as `@ : / # ?` and Script 6 was an older version. Run the current Script 6 again (it encodes the
  password), then Script 7.
- **Script 3 fails:**
  - *'rabbitmqctl' is not recognized*: you ran the old version of Script 3; use the one below, which finds RabbitMQ itself.
  - *Authentication failed* or *unable to connect to node*: the command tool and the RabbitMQ service use different
    Erlang cookies. Run `Copy-Item C:\Windows\System32\config\systemprofile\.erlang.cookie $env:USERPROFILE -Force`,
    then run Script 3 again. If it still fails, check the RabbitMQ service is running (`Get-Service RabbitMQ`).
  - *vhost_already_exists* or *user_already_exists*: Script 3 already ran before; this is fine. If you no longer know
    the password, run `& $ctl change_password nexora <new password>` (after the first three lines of Script 3).
- **The batch file says RESULT: FAILED:**
  - *ERROR … was not found / not supported*: install the missing program from step 2, open a new Command Prompt and
    run it again.
  - *ERROR Files … are in use*: run `iisreset /stop`, run the batch file again, then `iisreset /start`.
  - *ERROR A Node.js program … is running*: close that program (or restart the server) and run it again.
  - Any other error: send the log file named on the screen (`C:\Nexora\publish-logs\…`) to the development team.
    Nothing is changed in `C:\Nexora\sites` when the build fails.
- **Error page or FAIL:** open **Event Viewer → Windows Logs → Application** and look for **IIS AspNetCore Module**
  messages.
- **Wrong password message:** fix it in Script 6 and run Script 6 again, then `iisreset`.
- **setup-admin cannot sign in on a new installation:** check that Script 6 printed a setup password before the first
  `iisreset`. **setup-admin** is only created when the database is empty; if anything was set up before, ask the
  development team.
- **The First-time setup page does not open, or says setup is closed:** the first organisation already exists. Sign in
  again; **setup-admin** then works as a normal administrator until part D.
- **setup-admin is still there after `iisreset`:** the permanent administrator must have the **System Administrator**
  role in the company and must have signed in once (part C, step 5). Do that, then run `iisreset` again.
- **Large files cannot be uploaded:** IIS accepts requests up to about 30 MB by default, so attachments larger than
  that are refused even though NEXORA allows up to 50 MB. Ask the development team if you need larger files.

## Updating to a new version

1. Copy the new NEXORA source folder to `C:\Source\NEXORA`.
2. Run `iisreset /stop`.
3. Run the batch file from step 5. Your settings (`appsettings.Production.json`, the web site's `web.config` and
   `env-config.js`) are kept.
4. Run `iisreset /start`, then Script 7.

Do not run Script 6 again for an update. If you ever do, run Script 8 afterwards.

## Scripts

<details><summary>Script 1 — Turn on IIS</summary>

```powershell
Install-WindowsFeature Web-Server, Web-WebSockets, Web-AppInit, Web-Mgmt-Console
```

</details>

<details><summary>Script 2 — Databases and sign-in keys</summary>

Set `$environment` on the first line to `Qa`, `Staging` or `Prod` (use the same value in Script 6). Each environment
gets its own databases (for example `nexora_identity_prod`) and its own passwords. Asks for the `postgres` password.
The passwords it creates are saved in `%LOCALAPPDATA%\Nexora\local-dev\credentials.json` with the environment in
front of the name (for example `Prod.PostgresPassword`); you need them in Script 6. Note the `activeKeyId` in
`C:\Nexora\keys\keys.json`. If Production would share the database server with another environment (or the
environment would share it with the developers' Dev databases), the script warns and continues only when you type
`SHARE` (a separate server for Production is recommended). It may also
note that `max_connections` should be raised when several environments share one server.

```powershell
$environment = 'Prod'    # Qa, Staging or Prod
cd C:\Source\NEXORA
powershell -ExecutionPolicy Bypass -File tools\local-dev\setup-postgres.ps1 -Environment $environment
powershell -ExecutionPolicy Bypass -File tools\local-dev\setup-jwt-keys.ps1
New-Item -ItemType Directory -Force C:\Nexora\keys, C:\Nexora\logs, C:\Nexora\data\documents | Out-Null
Copy-Item "$env:LOCALAPPDATA\Nexora\local-dev\keys\*" C:\Nexora\keys\
```

</details>

<details><summary>Script 3 — Message queue user</summary>

Run in **PowerShell → Run as administrator** on the server where RabbitMQ is installed. It asks for a new password
for the RabbitMQ user `nexora`: use only letters and digits, and save it (Script 6 asks for it as *RabbitMQ password*).
Each line must print a *done* message, not an error.

```powershell
$sbin = Get-ChildItem 'C:\Program Files\RabbitMQ Server' -Directory -Filter 'rabbitmq_server-*' | Sort-Object Name -Descending | Select-Object -First 1
if (-not $sbin) { throw 'RabbitMQ is not installed in C:\Program Files\RabbitMQ Server' }
$ctl = Join-Path $sbin.FullName 'sbin\rabbitmqctl.bat'
$rabbitPassword = Read-Host 'New password for RabbitMQ user nexora (letters and digits only)'
& $ctl add_vhost nexora
& $ctl add_user nexora $rabbitPassword
& $ctl set_permissions -p nexora nexora '.*' '.*' '.*'
```

</details>

<details><summary>Build — the batch file (replaces the former Script 4)</summary>

`C:\Source\NEXORA\deploy\iis\Publish-Nexora-IIS.bat [TargetRoot] [PublicUrl]`

- `TargetRoot` (optional): where the site folders go. Default `C:\Nexora\sites`.
- `PublicUrl` (optional): e.g. `https://erp.yourcompany.local`. Not needed: Script 6 sets the address on the server.

What it does, stopping at the first error:

1. Checks the .NET 10 SDK, Node.js 22.12 or later, npm, and that the target folder can be written.
2. Restores the packages and builds the whole solution in Release.
3. Publishes the 12 services (identity, useradmin, audit, configuration, acctconfig, engine, workflow, reporting,
   notification, document, sample, gateway) and builds the web site into `C:\Nexora\staging`.
4. Checks every published folder.
5. Only if everything passed: copies each folder to `C:\Nexora\sites\<name>`, keeping the server's own files.
   It never starts, stops or changes IIS.
6. Prints a summary (one line per part) and writes a log to `C:\Nexora\publish-logs`.

</details>

<details><summary>Script 5 — Create the IIS sites</summary>

Safe to run again: what already exists is kept, only what is missing is created. It never stops or changes other
IIS sites; if another site already uses a port NEXORA needs, it lists it and changes nothing. The *PFX password* is
the password of your certificate file (ask whoever gave you the `.pfx`).

```powershell
$publicName = 'erp.yourcompany.local'
$pfxPath    = 'C:\Certs\erp.pfx'
Import-Module WebAdministration
$sites = @(@('gateway',17000,0), @('identity',7111,0), @('useradmin',7121,7122), @('audit',7131,0), @('configuration',7141,7142), @('acctconfig',7151,7152), @('engine',7161,7162), @('workflow',7171,7172), @('reporting',7181,7182), @('notification',7191,7192), @('document',7201,7202), @('sample',7101,7102))
$ports = @($sites | ForEach-Object { $_[1]; $_[2] } | Where-Object { $_ -gt 0 })
$clash = foreach ($site in Get-Website | Where-Object { $_.Name -notlike 'nexora-*' }) {
  foreach ($b in $site.bindings.Collection) {
    if ($b.bindingInformation -match ':(\d+):([^:]*)$' -and (($ports -contains [int]$Matches[1]) -or ($Matches[1] -eq '443' -and $Matches[2] -eq $publicName))) { "  $($site.Name): $($b.protocol) $($b.bindingInformation)" }
  }
}
if ($clash) { $clash; throw 'The IIS sites above already use ports NEXORA needs. Nothing was changed. Send this list to the development team.' }
$local = Get-ChildItem Cert:\LocalMachine\My | Where-Object { $_.FriendlyName -eq 'NEXORA localhost' -and $_.NotAfter -gt (Get-Date).AddDays(30) } | Sort-Object NotAfter -Descending | Select-Object -First 1
if (-not $local) {
  $local = New-SelfSignedCertificate -DnsName localhost -CertStoreLocation Cert:\LocalMachine\My -FriendlyName 'NEXORA localhost' -NotAfter (Get-Date).AddYears(5)
  Export-Certificate -Cert $local -FilePath C:\Nexora\keys\localhost.cer | Out-Null
  Import-Certificate -FilePath C:\Nexora\keys\localhost.cer -CertStoreLocation Cert:\LocalMachine\Root | Out-Null
}
$public = Import-PfxCertificate -FilePath $pfxPath -CertStoreLocation Cert:\LocalMachine\My -Password (Read-Host -AsSecureString 'PFX password') | Where-Object HasPrivateKey | Select-Object -First 1
if (-not $public) { throw "No certificate with a private key found in $pfxPath" }
foreach ($s in $sites + ,@('web',0,0)) {
  $pool = "nexora-$($s[0])"
  if (-not (Test-Path "IIS:\AppPools\$pool")) { New-WebAppPool $pool | Out-Null }
  Set-ItemProperty "IIS:\AppPools\$pool" -Name managedRuntimeVersion -Value ''
  Set-ItemProperty "IIS:\AppPools\$pool" -Name startMode -Value AlwaysRunning
  Set-ItemProperty "IIS:\AppPools\$pool" -Name processModel.idleTimeout -Value '00:00:00'
  Set-ItemProperty "IIS:\AppPools\$pool" -Name recycling.periodicRestart.time -Value '00:00:00'
  icacls "C:\Nexora\sites\$($s[0])" /grant "IIS AppPool\${pool}:(OI)(CI)RX" | Out-Null
}
foreach ($s in $sites) {
  $name = "nexora-$($s[0])"
  if (-not (Test-Path "IIS:\Sites\$name")) { New-Website -Name $name -PhysicalPath "C:\Nexora\sites\$($s[0])" -ApplicationPool $name -Port $s[1] -HostHeader localhost | Out-Null }
  if ($s[2] -gt 0) {
    if (-not (Get-WebBinding -Name $name -Protocol https)) { New-WebBinding -Name $name -Protocol https -Port $s[2] -HostHeader localhost }
    if (-not (Test-Path "IIS:\SslBindings\0.0.0.0!$($s[2])")) { (Get-WebBinding -Name $name -Protocol https).AddSslCertificate($local.Thumbprint, 'My') }
  }
  Set-ItemProperty "IIS:\Sites\$name" -Name applicationDefaults.preloadEnabled -Value $true
  Write-Host "OK  $name"
}
if (-not (Test-Path 'IIS:\Sites\nexora-web')) { New-Website -Name nexora-web -PhysicalPath C:\Nexora\sites\web -ApplicationPool nexora-web -Port 443 -Ssl -HostHeader $publicName -SslFlags 1 | Out-Null }
if (-not (Test-Path "IIS:\SslBindings\!443!$publicName")) { (Get-WebBinding -Name nexora-web -Protocol https).AddSslCertificate($public.Thumbprint, 'My') }
Write-Host 'OK  nexora-web'
icacls C:\Nexora\logs /grant "IIS_IUSRS:(OI)(CI)M" | Out-Null
icacls C:\Nexora\data\documents /grant "IIS AppPool\nexora-document:(OI)(CI)M" | Out-Null
icacls C:\Nexora\keys /inheritance:r /grant "Administrators:(OI)(CI)F" "SYSTEM:(OI)(CI)F" | Out-Null
icacls "C:\Nexora\keys\*.public.pem" /grant "IIS_IUSRS:R" | Out-Null
icacls "C:\Nexora\keys\*.private.pem" /grant "IIS AppPool\nexora-identity:R" | Out-Null
```

</details>

<details><summary>Script 6 — Fill in the settings</summary>

Change the lines under *1*, then paste the whole script. Run it as the same Windows user who ran Script 2: it reads
the three database passwords from that user's `credentials.json` (it asks for them only if they are not there), asks
for the RabbitMQ, cache and SMTP passwords, and prints the temporary password for **setup-admin**
(used once, in *First-time setup*).

```powershell
# ---- 1. Change these lines ----
$environment = 'Prod'                           # the same value as in Script 2: Qa, Staging or Prod
$publicUrl  = 'https://erp.yourcompany.local'
$keyId      = 'nexora-20261204-ab12cd'          # activeKeyId from C:\Nexora\keys\keys.json
$smtpHost   = 'smtp.yourcompany.com'; $smtpPort = 587
$smtpUser   = 'nexora@yourcompany.com'; $mailFrom = 'no-reply@yourcompany.com'
$sitesRoot  = 'C:\Nexora\sites'
$rabbitPort = 5672; $rabbitVhost = 'nexora'     # RabbitMQ from Script 3 (change only if told to)
# ---- 2. Leave the rest unchanged ----
function Ask([string] $label) { $s = Read-Host -AsSecureString $label; [Runtime.InteropServices.Marshal]::PtrToStringBSTR([Runtime.InteropServices.Marshal]::SecureStringToBSTR($s)) }
function NewSecret { -join ((48..57) + (65..90) + (97..122) | Get-Random -Count 32 | ForEach-Object { [char]$_ }) }
function SetValue($obj, [string] $path, $value) {
  $parts = $path.Split(':'); $node = $obj
  foreach ($p in $parts[0..($parts.Length - 2)]) { if ($null -eq $node.$p) { $node | Add-Member -NotePropertyName $p -NotePropertyValue ([pscustomobject]@{}) -Force }; $node = $node.$p }
  $node | Add-Member -NotePropertyName $parts[-1] -NotePropertyValue $value -Force
}
$sfx = if ($environment -eq 'Dev') { '' } else { '_' + $environment.ToLower() }; $pre = if ($environment -eq 'Dev') { '' } else { "$environment." }
$credFile = "$env:LOCALAPPDATA\Nexora\local-dev\credentials.json"
$stored = if (Test-Path $credFile) { Get-Content $credFile -Raw | ConvertFrom-Json } else { $null }
function Stored([string] $name) { if ($stored -and $stored.$name) { Write-Host "Using $name from credentials.json"; $stored.$name } else { Ask $name } }
$pg = Stored "${pre}PostgresPassword"; $pgAudit = Stored "${pre}AuditAppPostgresPassword"; $pgEngine = Stored "${pre}EngineAppPostgresPassword"
$rabbitPw = Ask 'RabbitMQ password'; $redisPw = Ask 'Cache password'; $smtpPw = Ask 'SMTP password'
$engineSecret = NewSecret; $reportingSecret = NewSecret; $notificationSecret = NewSecret
$setupPassword = (NewSecret).Substring(0, 20) + '#7a'
$rabbit = "amqp://nexora:$([Uri]::EscapeDataString($rabbitPw))@127.0.0.1:$rabbitPort/$rabbitVhost"; $redis = "127.0.0.1:6379,password=$redisPw,abortConnect=false"
function Db([string] $name, [string] $user = "nexora$sfx", [string] $pw = $pg) { "Host=localhost;Port=5432;Database=$name$sfx;Username=$user;Password=$pw;Maximum Pool Size=20" }
$databases = @{ identity='nexora_identity'; useradmin='nexora_useradmin'; audit='nexora_audit'; configuration='nexora_config'; acctconfig='nexora_acct_config'; engine='nexora_acct_engine'; workflow='nexora_workflow'; reporting='nexora_reporting'; notification='nexora_notification'; document='nexora_document'; sample='nexora_sample' }
foreach ($name in @('gateway') + $databases.Keys) {
  $dir = Join-Path $sitesRoot $name
  $text = Get-Content (Join-Path $dir 'appsettings.Development.json') -Raw
  $text = $text -replace 'http://localhost:(7\d\d2)\b', 'https://localhost:$1' -replace 'http://localhost:7001', $publicUrl
  $c = $text | ConvertFrom-Json
  $c.PSObject.Properties.Remove('Kestrel')
  SetValue $c 'Authentication:SigningKeys' @([pscustomobject]@{ KeyId = $keyId; PublicKeyPath = "C:\Nexora\keys\$keyId.public.pem" })
  SetValue $c 'Cors:AllowedOrigins' @($publicUrl)
  SetValue $c 'OpenApi:Enabled' $false
  if ($name -eq 'gateway') {
    SetValue $c 'Gateway:Swagger:Enabled' $false; SetValue $c 'ForwardedHeaders:Enabled' $true; SetValue $c 'ForwardedHeaders:KnownProxies' @('127.0.0.1', '::1')
    Copy-Item (Join-Path $dir 'ocelot.Development.json') (Join-Path $dir 'ocelot.Production.json') -Force
  } else {
    SetValue $c 'ConnectionStrings:Database' (Db $databases[$name]); SetValue $c 'ConnectionStrings:RabbitMq' $rabbit; SetValue $c 'ConnectionStrings:Redis' $redis
  }
  switch ($name) {
    'identity' { SetValue $c 'Jwt:ActiveKeyId' $keyId; SetValue $c "Jwt:SigningKeys:${keyId}:PrivateKeyPath" "C:\Nexora\keys\$keyId.private.pem"
      SetValue $c 'Bootstrap:AdminInitialPassword' ''; SetValue $c 'Bootstrap:SetupAccountInitialPassword' $setupPassword
      SetValue $c 'ServiceTokens:Clients:nexora-engine:Secret' $engineSecret; SetValue $c 'ServiceTokens:Clients:nexora-reporting:Secret' $reportingSecret; SetValue $c 'ServiceTokens:Clients:nexora-notification:Secret' $notificationSecret }
    'useradmin' { SetValue $c 'Bootstrap:AdminUsername' ''; SetValue $c 'Bootstrap:AdminEmail' ''; SetValue $c 'Bootstrap:AdminOrganizationCode' '' }
    'audit' { SetValue $c 'ConnectionStrings:Database' (Db 'nexora_audit' "nexora${sfx}_audit_app" $pgAudit); SetValue $c 'ConnectionStrings:DatabaseOwner' (Db 'nexora_audit') }
    'engine' { SetValue $c 'ConnectionStrings:Database' (Db 'nexora_acct_engine' "nexora${sfx}_engine_app" $pgEngine); SetValue $c 'ConnectionStrings:DatabaseOwner' (Db 'nexora_acct_engine'); SetValue $c 'ServiceIdentity:ClientSecret' $engineSecret }
    'reporting' { SetValue $c 'ServiceIdentity:ClientSecret' $reportingSecret }
    'notification' { SetValue $c 'ServiceIdentity:ClientSecret' $notificationSecret; SetValue $c 'Notification:Email:Mode' 'Smtp'; SetValue $c 'Notification:Email:PickupDirectory' ''
      SetValue $c 'Notification:Email:Host' $smtpHost; SetValue $c 'Notification:Email:Port' $smtpPort; SetValue $c 'Notification:Email:UserName' $smtpUser; SetValue $c 'Notification:Email:Password' $smtpPw; SetValue $c 'Notification:Email:SenderAddress' $mailFrom }
    'document' { SetValue $c 'Documents:Storage:Root' 'C:\Nexora\data\documents'; SetValue $c 'Documents:Scanner' 'ClamAV'; SetValue $c 'Documents:ClamAV:Host' 'localhost' }
    'sample' { SetValue $c 'Harness:Enabled' $false }
  }
  [IO.File]::WriteAllText((Join-Path $dir 'appsettings.Production.json'), ($c | ConvertTo-Json -Depth 20), (New-Object Text.UTF8Encoding $false))
  icacls (Join-Path $dir 'appsettings.Production.json') /inheritance:r /grant 'Administrators:F' 'SYSTEM:F' "IIS AppPool\nexora-${name}:R" | Out-Null
  Write-Host "OK  $name"
}
Set-Content (Join-Path $sitesRoot 'web\env-config.js') "window.__NEXORA_CONFIG__ = { apiBaseUrl: '$publicUrl' };" -Encoding UTF8
Set-Content (Join-Path $sitesRoot 'web\web.config') @'
<?xml version="1.0" encoding="utf-8"?>
<configuration><system.webServer><rewrite><rules>
  <rule name="API to gateway" stopProcessing="true"><match url="^(api/.*)" /><action type="Rewrite" url="http://localhost:17000/{R:1}" /></rule>
  <rule name="Screens to index.html" stopProcessing="true"><match url=".*" />
    <conditions logicalGrouping="MatchAll"><add input="{REQUEST_FILENAME}" matchType="IsFile" negate="true" /><add input="{REQUEST_FILENAME}" matchType="IsDirectory" negate="true" /></conditions>
    <action type="Rewrite" url="/index.html" /></rule>
</rules></rewrite></system.webServer></configuration>
'@ -Encoding UTF8
Write-Host "Temporary password for 'setup-admin': $setupPassword" -ForegroundColor Yellow
```

</details>

<details><summary>Script 7 — Start and check</summary>

```powershell
iisreset
Start-Sleep -Seconds 120
$failed = $false
foreach ($p in 7111,7121,7131,7141,7151,7161,7171,7181,7191,7201,7101,17000) {
  try { Invoke-WebRequest "http://localhost:$p/health/ready" -UseBasicParsing -TimeoutSec 15 | Out-Null; Write-Host "OK    $p" -ForegroundColor Green }
  catch {
    $failed = $true; $resp = $_.Exception.Response; $why = $_.Exception.Message
    if ($resp) { $why = "HTTP $([int]$resp.StatusCode) " + (New-Object IO.StreamReader $resp.GetResponseStream()).ReadToEnd() }
    Write-Host "FAIL  $p  $($why.Substring(0, [Math]::Min(300, $why.Length)))" -ForegroundColor Red
  }
}
if ($failed) {
  Write-Host "`nLatest start-up errors (Event Viewer, last 30 minutes):" -ForegroundColor Yellow
  Get-WinEvent -FilterHashtable @{ LogName = 'Application'; ProviderName = 'IIS AspNetCore Module V2', '.NET Runtime'; StartTime = (Get-Date).AddMinutes(-30) } -MaxEvents 40 -ErrorAction SilentlyContinue |
    Where-Object { $_.Message -match 'exited|exception' } | Select-Object -First 3 | ForEach-Object {
      Write-Host "---- $($_.TimeCreated) $(($_.Message -split "`n")[0].Trim())"
      $lines = @($_.Message -split "`n" | Where-Object { $_ -match '"@l":"(Error|Fatal)"|Exception:|Exception\.|^\s+at Nexora' })
      if (-not $lines) { $lines = @($_.Message.Substring(0, [Math]::Min(1500, $_.Message.Length))) }
      $lines | Select-Object -First 12 | ForEach-Object { Write-Host ($_.Substring(0, [Math]::Min(1200, $_.Length))) }
    }
}
```

</details>

<details><summary>Script 8 — Remove the setup password (after First-time setup)</summary>

```powershell
$file = 'C:\Nexora\sites\identity\appsettings.Production.json'
$c = Get-Content $file -Raw | ConvertFrom-Json
$c.Bootstrap.SetupAccountInitialPassword = ''
[IO.File]::WriteAllText($file, ($c | ConvertTo-Json -Depth 20), (New-Object Text.UTF8Encoding $false))
Write-Host 'OK  setup password removed'
```

</details>

---

© 2026 NEXORA. Author: admin@nexroa.com
