@echo off
rem The PrintServer command line on Windows (status, queue, job, retry, cancel, continue, user, ...).
rem Run it from a Command Prompt or PowerShell opened as administrator: "printserver status".
rem "printserver https ..." sets up HTTPS (nginx and step-ca) with the options of https-setup.ps1, for example:
rem   printserver https setup -Hostname printserver.lan -CaUrl https://ca.lan:9000 -Fingerprint <sha256>
setlocal
if /i "%~1"=="https" goto https
"%~dp0PrintServer.Host.exe" %*
exit /b %ERRORLEVEL%

:https
shift
set "options="
:collect
if "%~1"=="" goto run
set options=%options% %1
shift
goto collect

:run
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0https-setup.ps1"%options%
exit /b %ERRORLEVEL%
