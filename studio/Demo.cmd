@echo off
setlocal EnableExtensions DisableDelayedExpansion
pushd "%~dp0" || exit /b 1
set "PQ_APP=app"
set "PHOTOQUEUE_DATA="
set "PHOTOQUEUE_PORT="
if not exist "%PQ_APP%\PhotoQueue.Studio.exe" goto incomplete
if not exist "%PQ_APP%\Samples\361001\0001.jpg" goto incomplete
if not exist "%PQ_APP%\wwwroot\defense\short.html" goto incomplete
if not exist "%PQ_APP%\wwwroot\mini\index.html" goto incomplete
if /I "%~1"=="--no-open" goto headless
"%PQ_APP%\PhotoQueue.Studio.exe" --isolated --open
goto done
:headless
"%PQ_APP%\PhotoQueue.Studio.exe" --isolated
:done
set "PQ_RC=%errorlevel%"
popd
exit /b %PQ_RC%
:incomplete
echo PhotoQueue Studio 1.2.0 is incomplete. Extract the entire distribution.
if /I not "%~1"=="--no-open" pause
popd
exit /b 1
