@echo off
setlocal
cd /d "%~dp0"
set "app=native\NeuroPet.App.exe"
set "pending=.native-update"
set "updater=%~dp0tools\native_update.ps1"
if /I "%~1"=="--status" goto status
if /I "%~1"=="--rollback" goto rollback
if exist "%pending%\transaction.txt" goto apply
if exist "%pending%\ready.txt" if exist "%app%" goto apply
goto after_apply

:apply
powershell.exe -NoProfile -File "%updater%" -Action Apply
if errorlevel 1 goto update_failed
:after_apply
if /I "%~1"=="--apply-only" exit /b 0
if exist "%pending%\startup.txt" (
  powershell.exe -NoProfile -File "%updater%" -Action Launch
  if errorlevel 1 goto update_failed
  exit /b 0
)
if exist "%app%" goto run
dotnet publish "src\NeuroPet.App\NeuroPet.App.csproj" -c Release -p:NativeOnly=true -m:1 -o native
if errorlevel 1 (
  echo Could not build Evil Pet. Check the .NET SDK and the assets folder.
  pause
  exit /b 1
)
if exist "%pending%\ready.txt" del /q "%pending%\ready.txt"
:run
start "" "%app%"
exit /b 0

:status
powershell.exe -NoProfile -File "%updater%" -Action Status
if errorlevel 1 exit /b 1
exit /b 0

:rollback
powershell.exe -NoProfile -File "%updater%" -Action Rollback
if errorlevel 1 exit /b 1
exit /b 0

:update_failed
echo Update deferred or failed. Exit the pet normally and try again.
if /I "%~1"=="--apply-only" exit /b 2
pause
exit /b 2