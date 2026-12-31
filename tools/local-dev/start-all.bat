@echo off
rem ============================================================================================
rem  NEXORA - start the whole local development stack with one double-click.
rem
rem    1. RabbitMQ and Redis (skipped quickly when already running)
rem    2. One build of the backend solution (avoids parallel builds locking the shared DLLs)
rem    3. Identity first (its queues must exist before User Administration announces users),
rem       then Audit, User Administration, Sample, Configuration, Accounting Configuration, Accounting Engine, Workflow, Reporting, Notification, Document, Party, Inventory, Purchasing, Sales and the Gateway
rem    4. The frontend (npm run dev)
rem
rem  Every service opens in its own window titled "NEXORA <name>". Stop them all: stop-all.bat
rem  Skip the frontend:  start-all.bat nofrontend
rem
rem  Author: admin@nexroa.com
rem  Copyright: (c) 2026 NEXORA
rem ============================================================================================
setlocal
set "ROOT=%~dp0..\.."
pushd "%ROOT%"
set "ROOT=%CD%"
popd
set "API=%ROOT%\Api"
set "PS=powershell -NoProfile -ExecutionPolicy Bypass -File"

echo.
echo === Checking for running services ===
%PS% "%~dp0check-not-running.ps1" || goto :failed

echo.
echo === Infrastructure ===
%PS% "%~dp0start-rabbitmq.ps1" || goto :failed
%PS% "%~dp0start-redis.ps1" || goto :failed

echo.
echo === Building the backend ===
dotnet build "%API%\Nexora.slnx" -nologo -v q || goto :failed

echo.
echo === Starting services ===
call :run "Identity"      "src\Services\Identity\Nexora.Identity.Api"
call :wait "Identity" 7111 || goto :failed
call :run "Audit"         "src\Services\Audit\Nexora.Audit.Api"
call :run "UserAdmin"     "src\Services\UserAdmin\Nexora.UserAdmin.Api"
call :run "Sample"        "src\Services\Sample\Nexora.Sample.Api"
call :run "Configuration" "src\Services\Configuration\Nexora.Configuration.Api"
call :run "AcctConfig"    "src\Services\AccountingConfig\Nexora.AccountingConfig.Api"
call :run "Engine"        "src\Services\AccountingEngine\Nexora.AccountingEngine.Api"
call :run "Workflow"      "src\Services\Workflow\Nexora.Workflow.Api"
call :run "Reporting"     "src\Services\Reporting\Nexora.Reporting.Api"
call :run "Notification"  "src\Services\Notification\Nexora.Notification.Api"
call :run "Document"      "src\Services\Document\Nexora.Document.Api"
call :run "Party"         "src\Services\Party\Nexora.Party.Api"
call :run "Inventory"     "src\Services\Inventory\Nexora.Inventory.Api"
call :run "Purchasing"    "src\Services\Purchasing\Nexora.Purchasing.Api"
call :run "Sales"         "src\Services\Sales\Nexora.Sales.Api"
call :run "Gateway"       "src\Gateway\Nexora.Gateway"

if /i not "%~1"=="nofrontend" (
    start "NEXORA Frontend" /d "%ROOT%\App" cmd /k npm run dev
)

echo.
echo All started. Swagger (Development):
echo   Identity       http://localhost:7111/swagger
echo   Audit          http://localhost:7131/swagger
echo   UserAdmin      http://localhost:7121/swagger
echo   Sample         http://localhost:7101/swagger
echo   Configuration  http://localhost:7141/swagger
echo   AcctConfig     http://localhost:7151/swagger
echo   Engine         http://localhost:7161/swagger
echo   Workflow       http://localhost:7171/swagger
echo   Reporting      http://localhost:7181/swagger
echo   Notification   http://localhost:7191/swagger
echo   Document       http://localhost:7201/swagger
echo   Party          http://localhost:7211/swagger
echo   Inventory      http://localhost:7221/swagger
echo   Purchasing     http://localhost:7231/swagger
echo   Sales          http://localhost:7241/swagger
echo   Gateway        http://localhost:17000
echo Stop everything: tools\local-dev\stop-all.bat
exit /b 0

:run
rem %1 = window name, %2 = project folder under Api
start "NEXORA %~1" /d "%API%" cmd /k dotnet run --no-build --project "%~2"
exit /b 0

:wait
rem %1 = name, %2 = port. Waits up to 120 s for /health/live.
echo Waiting for %~1 on port %~2 ...
for /l %%i in (1,1,60) do (
    curl -s -o nul -f "http://localhost:%~2/health/live" && (echo %~1 is up.& exit /b 0)
    rem ping as a 2 s pause: 'timeout' fails when the script runs without an interactive console.
    ping -n 3 127.0.0.1 >nul
)
echo %~1 did not answer on port %~2 within 120 s. Check its window.
exit /b 1

:failed
echo.
echo *** Start-up stopped: the step above failed. ***
pause
exit /b 1
