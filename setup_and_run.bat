@echo off
setlocal EnableExtensions
cd /d "%~dp0"
title IX TOUCHDESK V5.0 BETA
echo ==================================================
echo IX DESIGN / IX AI SOFTWARE - TOUCHDESK V5.0 BETA
echo ==================================================
rem Usage: setup_and_run.bat            build (incremental) + run
rem        setup_and_run.bat clean      delete bin\ obj\ first
rem        setup_and_run.bat --simulate run without a Kinect (synthetic data)

set "ARGS="
set "CLEAN=0"
for %%A in (%*) do (
  if /I "%%~A"=="clean" (set "CLEAN=1") else (set "ARGS=%%~A")
)

if not exist "lib" mkdir "lib"
if not exist "lib\Microsoft.Kinect.dll" (
  if exist "C:\Program Files\Microsoft SDKs\Kinect\v1.8\Assemblies\Microsoft.Kinect.dll" copy /Y "C:\Program Files\Microsoft SDKs\Kinect\v1.8\Assemblies\Microsoft.Kinect.dll" "lib\Microsoft.Kinect.dll" >nul
)
if not exist "lib\Microsoft.Kinect.dll" (
  echo [ERROR] Microsoft.Kinect.dll not found. Install Kinect for Windows SDK 1.8.
  pause
  exit /b 1
)
echo [OK] Kinect SDK 1.8 assembly ready.

set "DOTNET=dotnet.exe"
where dotnet.exe >nul 2>nul
if errorlevel 1 if exist "C:\Program Files\dotnet\dotnet.exe" set "DOTNET=C:\Program Files\dotnet\dotnet.exe"

if "%CLEAN%"=="1" (
  if exist "bin" rmdir /S /Q "bin"
  if exist "obj" rmdir /S /Q "obj"
)
"%DOTNET%" build "IXTouchDesk.csproj" -c Release -p:Platform=x64
if errorlevel 1 (
  echo.
  echo BUILD FAILED - try: setup_and_run.bat clean
  pause
  exit /b 1
)

set "EXE=bin\x64\Release\net48\IXTouchDesk.exe"
if not exist "%EXE%" (
  echo [ERROR] Build succeeded but %EXE% was not found.
  pause
  exit /b 1
)
echo [OK] Starting IX TouchDesk V5.0 BETA %ARGS%
echo      Logs + telemetry: %LOCALAPPDATA%\IXTouchDesk\logs
start "" "%EXE%" %ARGS%
