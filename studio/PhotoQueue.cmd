@echo off
setlocal EnableExtensions DisableDelayedExpansion
pushd "%~dp0" || exit /b 1
set "PQ_OPT="
if /I "%~1"=="--no-open" set "PQ_OPT=-NoOpen"
"%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe" -NoLogo -NoProfile -NonInteractive -File "%~dp0Studio.ps1" -Action Start %PQ_OPT%
set "PQ_RC=%errorlevel%"
if not "%PQ_RC%"=="0" if not defined PQ_OPT pause
popd
exit /b %PQ_RC%
