@echo off
rem =====================================================================================================================
rem  NEXORA - IIS deployment preparation: builds and publishes every backend service and the web application.
rem
rem  Usage:   Publish-Nexora-IIS.bat [TargetRoot] [PublicUrl]
rem           TargetRoot  folder that holds one folder per IIS site (default C:\Nexora\sites)
rem           PublicUrl   optional, e.g. https://erp.yourcompany.local - build-time fallback of the web application's API
rem                       address; the server's web\env-config.js (written by the IIS guide, Script 6) always wins.
rem
rem  Stages:  1 prerequisites  2 restore  3 Release build (dependency order)  4 publish services to staging
rem           5 web application to staging  6 verify staging  7 copy to TargetRoot (all or nothing)  8 summary
rem
rem  Repeatable: staging (<TargetRoot>\..\staging) is rebuilt on every run. The copy mirrors each component but never
rem  touches the server's own files: appsettings.Production.json, web\web.config and web\env-config.js.
rem  The script never starts, stops or configures IIS. If IIS holds a file open, it stops and asks for iisreset /stop.
rem  It changes no source file, project setting or configuration in the repository.
rem
rem  Keep Windows (CRLF) line endings in this file: with LF-only endings cmd.exe jumps to wrong labels.
rem
rem  Exit code: 0 = every component published, 1 = stopped on an error (see the log under <TargetRoot>\..\publish-logs).
rem
rem  Author:    admin@nexroa.com
rem  Copyright: (c) 2026 NEXORA
rem =====================================================================================================================
setlocal EnableExtensions EnableDelayedExpansion
set "DOTNET_NOLOGO=1"
set "DOTNET_CLI_TELEMETRY_OPTOUT=1"

rem ---- Components (publish order; the solution build in stage 3 already follows project dependencies) ---------------
set "SERVICES=identity useradmin audit configuration acctconfig engine workflow reporting notification document party inventory purchasing sales sample gateway"
set "COMPONENTS=%SERVICES% web"
set "PRJ_identity=src\Services\Identity\Nexora.Identity.Api"
set "PRJ_useradmin=src\Services\UserAdmin\Nexora.UserAdmin.Api"
set "PRJ_audit=src\Services\Audit\Nexora.Audit.Api"
set "PRJ_configuration=src\Services\Configuration\Nexora.Configuration.Api"
set "PRJ_acctconfig=src\Services\AccountingConfig\Nexora.AccountingConfig.Api"
set "PRJ_engine=src\Services\AccountingEngine\Nexora.AccountingEngine.Api"
set "PRJ_workflow=src\Services\Workflow\Nexora.Workflow.Api"
set "PRJ_reporting=src\Services\Reporting\Nexora.Reporting.Api"
set "PRJ_notification=src\Services\Notification\Nexora.Notification.Api"
set "PRJ_document=src\Services\Document\Nexora.Document.Api"
set "PRJ_party=src\Services\Party\Nexora.Party.Api"
set "PRJ_inventory=src\Services\Inventory\Nexora.Inventory.Api"
set "PRJ_purchasing=src\Services\Purchasing\Nexora.Purchasing.Api"
set "PRJ_sales=src\Services\Sales\Nexora.Sales.Api"
set "PRJ_sample=src\Services\Sample\Nexora.Sample.Api"
set "PRJ_gateway=src\Gateway\Nexora.Gateway"
for %%C in (%SERVICES%) do for %%P in ("!PRJ_%%C!") do set "ASM_%%C=%%~nxP"
for %%C in (%COMPONENTS%) do set "ST_%%C=not run"

rem ---- Paths ----------------------------------------------------------------------------------------------------------
for %%I in ("%~dp0..\..") do set "REPO=%%~fI"
rem Vite treats e:\ and E:\ as different folders and would bundle React twice: always use the upper-case drive letter.
for %%D in (A B C D E F G H I J K L M N O P Q R S T U V W X Y Z) do if /i "%REPO:~0,1%"=="%%D" set "REPO=%%D%REPO:~1%"
set "API=%REPO%\Api"
set "SLN=%API%\Nexora.slnx"
set "APP=%REPO%\App"

set "TARGET=%~1"
if not defined TARGET set "TARGET=C:\Nexora\sites"
for %%I in ("%TARGET%") do set "TARGET=%%~fI"
if "%TARGET:~-1%"=="\" set "TARGET=%TARGET:~0,-1%"
for %%I in ("%TARGET%\..") do set "BASE=%%~fI"
if "%BASE:~-1%"=="\" set "BASE=%BASE:~0,-1%"
set "STAGE=%BASE%\staging"
set "LOGDIR=%BASE%\publish-logs"
set "PUBLIC_URL=%~2"
set "FAILED_STEP="
set "START_TIME=%TIME%"

for /f "delims=" %%T in ('powershell -NoProfile -Command "Get-Date -Format yyyyMMdd-HHmmss"') do set "STAMP=%%T"
if not defined STAMP set "STAMP=run"
if not exist "%LOGDIR%\" mkdir "%LOGDIR%" >nul 2>&1
if not exist "%LOGDIR%\" (
    echo.
    echo ERROR: cannot create the log folder "%LOGDIR%". Check the path and that you may write there.
    exit /b 1
)
set "LOG=%LOGDIR%\publish-%STAMP%.log"
> "%LOG%" echo NEXORA IIS publish %STAMP%

call :say "=================================================================="
call :say " NEXORA - IIS deployment preparation"
call :say "=================================================================="
call :say " Source      : %REPO%"
call :say " Target      : %TARGET%"
call :say " Staging     : %STAGE%"
call :say " Log file    : %LOG%"
if defined PUBLIC_URL (call :say " Public URL  : %PUBLIC_URL%") else (call :say " Public URL  : not given - the server's env-config.js sets the API address")
call :say ""

rem ---- 1. Prerequisites -----------------------------------------------------------------------------------------------
call :stage "1/8" "Checking prerequisites"
call :check_prerequisites || goto :failed

rem ---- 2. Restore -----------------------------------------------------------------------------------------------------
call :stage "2/8" "Restoring NuGet packages"
dotnet restore "%SLN%" >> "%LOG%" 2>&1 || (call :err "Package restore failed. Check the network connection and the NuGet sources." & goto :failed)
call :ok "packages restored"

rem ---- 3. Build -------------------------------------------------------------------------------------------------------
call :stage "3/8" "Building the solution - Release, in dependency order"
dotnet build "%SLN%" -c Release --no-restore >> "%LOG%" 2>&1 || (call :err "The build failed. The compiler errors are listed below; the full output is in the log." & call :show_errors & goto :failed)
call :ok "solution built: 0 errors"

rem ---- 4. Publish services ----------------------------------------------------------------------------------------------
call :stage "4/8" "Publishing the services to staging"
if exist "%STAGE%\" rmdir /s /q "%STAGE%" >nul 2>&1
if exist "%STAGE%\" (call :err "Cannot empty the staging folder %STAGE%. Close any program that uses it." & goto :failed)
mkdir "%STAGE%" >nul 2>&1
for %%C in (%SERVICES%) do (
    call :publish_service %%C || goto :failed
)

rem ---- 5. Web application ---------------------------------------------------------------------------------------------
call :stage "5/8" "Building the web application"
call :build_web || goto :failed

rem ---- 6. Verify staging ------------------------------------------------------------------------------------------------
call :stage "6/8" "Verifying the published files"
for %%C in (%SERVICES%) do (
    call :verify_service %%C || goto :failed
)
call :verify_web || goto :failed

rem ---- 7. Copy to the deployment folders --------------------------------------------------------------------------------
call :stage "7/8" "Copying to the deployment folders"
call :check_locks || goto :failed
for %%C in (%COMPONENTS%) do (
    call :deploy %%C || goto :failed
)

rem ---- 8. Summary -----------------------------------------------------------------------------------------------------
call :summary
call :say ""
call :say "RESULT: SUCCESS - every component is published to %TARGET%"
call :say "Next: run the IIS guide's Script 6 (settings) if this is a new server, then iisreset /start and Script 7."
endlocal & exit /b 0

:failed
for %%C in (%COMPONENTS%) do if /i "!ST_%%C!"=="publishing" set "ST_%%C=FAILED"
call :summary
call :say ""
call :say "RESULT: FAILED at stage !FAILED_STEP!"
call :say "Nothing was copied to %TARGET% unless the failure happened during stage 7 - see the summary above."
call :say "Full log: %LOG%"
endlocal & exit /b 1

rem =====================================================================================================================
rem  Subroutines
rem =====================================================================================================================

:check_prerequisites
if not exist "%SLN%" (call :err "Solution not found: %SLN%. Run this file from deploy\iis inside the NEXORA source folder." & exit /b 1)
if not exist "%APP%\package.json" (call :err "Web application not found: %APP%\package.json" & exit /b 1)
if not exist "%APP%\package-lock.json" (call :err "Missing %APP%\package-lock.json - needed for a repeatable npm ci." & exit /b 1)
if /i "%TARGET%"=="%STAGE%" (call :err "The target folder cannot be named 'staging' next to the staging folder." & exit /b 1)
if /i "%TARGET%"=="%LOGDIR%" (call :err "The target folder cannot be the log folder." & exit /b 1)

where dotnet >nul 2>&1 || (call :err "The .NET SDK - dotnet - was not found. Install the .NET 10 SDK." & exit /b 1)
set "SDKVER="
pushd "%API%"
dotnet --version >nul 2>&1 && for /f "delims=" %%V in ('dotnet --version') do set "SDKVER=%%V"
popd
if not defined SDKVER (call :err "No .NET SDK matches Api\global.json - SDK 10.0.100 or a later 10.0 feature band. Install the .NET 10 SDK." & exit /b 1)
for /f "tokens=1 delims=." %%M in ("%SDKVER%") do set "SDKMAJOR=%%M"
if %SDKMAJOR% LSS 10 (call :err "The .NET SDK %SDKVER% is too old; the .NET 10 SDK is required." & exit /b 1)
call :ok ".NET SDK %SDKVER%"

where node >nul 2>&1 || (call :err "Node.js was not found. Install Node.js 22 LTS." & exit /b 1)
where npm >nul 2>&1 || (call :err "npm was not found. Reinstall Node.js 22 LTS." & exit /b 1)
set "NODEVER="
for /f "delims=" %%V in ('node --version') do set "NODEVER=%%V"
for /f "tokens=1,2 delims=v." %%A in ("%NODEVER%") do (set "NODEMAJ=%%A" & set "NODEMIN=%%B")
set "NODE_OK=0"
if %NODEMAJ% GTR 22 set "NODE_OK=1"
if %NODEMAJ% EQU 22 if %NODEMIN% GEQ 12 set "NODE_OK=1"
if %NODEMAJ% EQU 20 if %NODEMIN% GEQ 19 set "NODE_OK=1"
if "%NODE_OK%"=="0" (call :err "Node.js %NODEVER% is not supported; install Node.js 22.12 or later." & exit /b 1)
call :ok "Node.js %NODEVER%"

if defined PUBLIC_URL (
    echo(!PUBLIC_URL!| findstr /r /i /c:"^https*://[^ ]*$" >nul || (call :err "PublicUrl must start with http:// or https:// and contain no spaces." & exit /b 1)
)

rem A running development server keeps files in App\node_modules open, and npm ci would fail half-way.
set "NX_APP=%APP%"
powershell -NoProfile -Command "$p = Get-CimInstance Win32_Process -Filter 'Name = ''node.exe''' | Where-Object { $_.CommandLine -and $_.CommandLine.IndexOf($env:NX_APP, [StringComparison]::OrdinalIgnoreCase) -ge 0 }; if ($p) { exit 1 }"
if errorlevel 1 (call :err "A Node.js program - e.g. the development server npm run dev - is running from %APP%. Stop it first." & exit /b 1)

if not exist "%TARGET%\" mkdir "%TARGET%" >nul 2>&1
if not exist "%TARGET%\" (call :err "Cannot create the target folder %TARGET%. Run as administrator or choose another folder." & exit /b 1)
> "%TARGET%\.nexora-write-test" echo test 2>nul
if not exist "%TARGET%\.nexora-write-test" (call :err "Cannot write to %TARGET%. Run as administrator or choose another folder." & exit /b 1)
del "%TARGET%\.nexora-write-test" >nul 2>&1
call :ok "target folder is writable"
exit /b 0

:publish_service
set "N=%~1"
set "ST_%N%=publishing"
call :say "  - %N%"
dotnet publish "%API%\!PRJ_%N%!\!ASM_%N%!.csproj" -c Release --no-build -o "%STAGE%\%N%" >> "%LOG%" 2>&1 || (set "ST_%N%=FAILED" & call :err "Publishing %N% failed." & call :show_errors & exit /b 1)
set "ST_%N%=published"
exit /b 0

:build_web
set "ST_web=publishing"
if defined PUBLIC_URL set "VITE_API_BASE_URL=%PUBLIC_URL%"
pushd "%APP%"
call :say "  - npm ci - clean install of the locked packages"
call npm ci --no-audit --no-fund >> "%LOG%" 2>&1
if errorlevel 1 (popd & set "ST_web=FAILED" & call :err "npm ci failed. Check the network connection and that no program uses App\node_modules." & call :show_errors & exit /b 1)
call :say "  - npm run build - type check and production build"
call npm run build >> "%LOG%" 2>&1
if errorlevel 1 (popd & set "ST_web=FAILED" & call :err "The web application build failed." & call :show_errors & exit /b 1)
popd
set "NX_APP=%APP%"
powershell -NoProfile -Command "$n = @(Get-ChildItem (Join-Path $env:NX_APP 'dist\assets\*.js') | Select-String -Pattern '__CLIENT_INTERNALS_DO_NOT_USE_OR_WARN_USERS_THEY_CANNOT_UPGRADE=' -List).Count; if ($n -gt 1) { exit 1 }"
if errorlevel 1 (set "ST_web=FAILED" & call :err "The web application contains more than one copy of React and would not start." & exit /b 1)
robocopy "%APP%\dist" "%STAGE%\web" /MIR /R:2 /W:2 /NFL /NDL /NP /NJH /NJS >> "%LOG%" 2>&1
if errorlevel 8 (set "ST_web=FAILED" & call :err "Copying the web application to staging failed." & exit /b 1)
set "ST_web=published"
exit /b 0

:verify_service
set "N=%~1"
set "D=%STAGE%\%N%"
set "A=!ASM_%N%!"
for %%F in ("%A%.dll" "%A%.deps.json" "%A%.runtimeconfig.json" "web.config" "appsettings.json" "appsettings.Development.json") do (
    if not exist "%D%\%%~F" (set "ST_%N%=FAILED" & call :err "%N%: %%~F is missing in %D%." & exit /b 1)
)
findstr /i /c:"AspNetCoreModuleV2" "%D%\web.config" >nul || (set "ST_%N%=FAILED" & call :err "%N%: web.config does not use the ASP.NET Core Module V2." & exit /b 1)
findstr /i /c:"%A%.dll" "%D%\web.config" >nul || (set "ST_%N%=FAILED" & call :err "%N%: web.config does not start %A%.dll." & exit /b 1)
if /i "%N%"=="gateway" (
    for %%F in ("ocelot.json" "ocelot.Development.json") do (
        if not exist "%D%\%%~F" (set "ST_%N%=FAILED" & call :err "gateway: %%~F is missing." & exit /b 1)
    )
)
set "ST_%N%=verified"
call :ok "%N%"
exit /b 0

:verify_web
set "D=%STAGE%\web"
for %%F in ("index.html" "env-config.js") do (
    if not exist "%D%\%%~F" (set "ST_web=FAILED" & call :err "web: %%~F is missing in %D%." & exit /b 1)
)
if not exist "%D%\assets\" (set "ST_web=FAILED" & call :err "web: the assets folder is missing in %D%." & exit /b 1)
findstr /i /c:"env-config.js" "%D%\index.html" >nul || (set "ST_web=FAILED" & call :err "web: index.html does not load env-config.js." & exit /b 1)
set "ST_web=verified"
call :ok "web"
exit /b 0

:check_locks
rem A running IIS site keeps its .dll files open; copying over them would leave a half-updated site.
set "NX_TARGET=%TARGET%"
powershell -NoProfile -Command "$locked = @(Get-ChildItem -LiteralPath $env:NX_TARGET -Recurse -File -Include *.dll,*.exe -ErrorAction SilentlyContinue | Where-Object { try { $s = [IO.File]::Open($_.FullName, 'Open', 'ReadWrite', 'None'); $s.Close(); $false } catch { $true } } | Select-Object -First 5); foreach ($f in $locked) { Write-Host ('      in use: ' + $f.FullName) }; if ($locked.Count -gt 0) { exit 1 }"
if errorlevel 1 (call :err "Files in %TARGET% are in use - IIS is probably running NEXORA. Run iisreset /stop, then run this file again. Nothing was copied." & exit /b 1)
call :ok "no file in the target is in use"
exit /b 0

:deploy
set "N=%~1"
set "KEEP=appsettings.Production.json"
if /i "%N%"=="web" set "KEEP=appsettings.Production.json web.config env-config.js"
robocopy "%STAGE%\%N%" "%TARGET%\%N%" /MIR /XF %KEEP% /XD logs /R:2 /W:2 /NFL /NDL /NP /NJH /NJS >> "%LOG%" 2>&1
if errorlevel 8 (set "ST_%N%=FAILED" & call :err "Copying %N% to %TARGET%\%N% failed." & exit /b 1)
rem env-config.js is kept on the server; a first deployment still needs the published default.
if /i "%N%"=="web" if not exist "%TARGET%\web\env-config.js" copy /y "%STAGE%\web\env-config.js" "%TARGET%\web\env-config.js" >nul
set "ST_%N%=deployed"
call :ok "%N%  ->  %TARGET%\%N%"
exit /b 0

:summary
call :say ""
call :say "------------------------------------------------------------------"
call :say " Summary"
call :say "------------------------------------------------------------------"
for %%C in (%COMPONENTS%) do (
    set "LINE=   %%C                    "
    call :say "!LINE:~0,20! !ST_%%C!"
)
call :say " Started  : %START_TIME%"
call :say " Finished : %TIME%"
exit /b 0

:show_errors
set "NX_LOG=%LOG%"
powershell -NoProfile -Command "Select-String -LiteralPath $env:NX_LOG -Pattern ': error |error TS\d+|npm ERR!|npm error' | Select-Object -Last 15 | ForEach-Object { Write-Host ('      ' + $_.Line.Trim()) }"
exit /b 0

:stage
set "FAILED_STEP=%~1 %~2"
call :say ""
call :say "[%~1] %~2"
exit /b 0

:ok
call :say "      OK   %~1"
exit /b 0

:err
call :say "      ERROR  %~1"
exit /b 0

:say
rem Delayed expansion prints the text as it is, so paths and messages may contain > & ( ) without being parsed.
set "MSG=%~1"
echo(!MSG!
>> "%LOG%" echo(!MSG!
exit /b 0
