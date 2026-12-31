@echo off
rem ============================================================================================
rem  NEXORA - stop the services, gateway and frontend started by start-all.bat (or any other way).
rem  Stops whatever process listens on the NEXORA ports, so it also works when the windows are
rem  hosted by Windows Terminal (window-title matching does not) and for services started by hand.
rem  Their console windows stay open; close them or reuse them.
rem
rem  Add "infra" to also stop RabbitMQ and Redis:  stop-all.bat infra
rem
rem  Author: admin@nexroa.com
rem  Copyright: (c) 2026 NEXORA
rem ============================================================================================
setlocal
powershell -NoProfile -ExecutionPolicy Bypass -Command ^
  "$ports = [ordered]@{ Identity = 7111; Audit = 7131; UserAdmin = 7121; Sample = 7101; Configuration = 7141; AcctConfig = 7151; Engine = 7161; Workflow = 7171; Reporting = 7181; Notification = 7191; Document = 7201; Party = 7211; Inventory = 7221; Purchasing = 7231; Sales = 7241; Gateway = 17000; Frontend = 7001 };" ^
  "foreach ($name in $ports.Keys) {" ^
  "  $conn = Get-NetTCPConnection -State Listen -LocalPort $ports[$name] -ErrorAction SilentlyContinue | Select-Object -First 1;" ^
  "  if ($conn) { try { Stop-Process -Id $conn.OwningProcess -Force -ErrorAction Stop; Write-Host ('Stopped {0} (port {1})' -f $name, $ports[$name]) }" ^
  "    catch { Write-Host ('Could not stop {0} (port {1}): {2} Run this from an elevated prompt if the service was started as administrator.' -f $name, $ports[$name], $_.Exception.Message) -ForegroundColor Yellow } }" ^
  "}"

if /i "%~1"=="infra" (
    powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0stop-rabbitmq.ps1"
    powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0stop-redis.ps1"
)
echo Done.
