@echo off
rem Double-click to start Replayflow. Builds it first if that has not been done yet.
if exist "%~dp0dist\Replayflow.exe" goto start

echo Replayflow is being built. This is only necessary once.
powershell -ExecutionPolicy Bypass -File "%~dp0build.ps1"
if errorlevel 1 (
    pause
    exit /b 1
)

:start
start "" "%~dp0dist\Replayflow.exe"
