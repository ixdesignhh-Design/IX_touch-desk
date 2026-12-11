@echo off
setlocal EnableExtensions
cd /d "%~dp0"
title IX TOUCHDESK V3.2
echo ==================================================
echo IX DESIGN / IX AI SOFTWARE - TOUCHDESK V3.2
echo ==================================================

if not exist "lib\Microsoft.Kinect.dll" (
  if exist "C:\Program Files\Microsoft SDKs\Kinect\v1.8\Assemblies\Microsoft.Kinect.dll" copy /Y "C:\Program Files\Microsoft SDKs\Kinect\v1.8\Assemblies\Microsoft.Kinect.dll" "lib\Microsoft.Kinect.dll" >nul
)
if not exist "lib\Microsoft.Kinect.dll" (
  echo [ERROR] Microsoft.Kinect.dll not found.
  pause
  exit /b 1
)
echo [OK] Kinect SDK 1.8 assembly ready.

set "DOTNET=dotnet.exe"
where dotnet.exe >nul 2>nul
if errorlevel 1 if exist "C:\Program Files\dotnet\dotnet.exe" set "DOTNET=C:\Program Files\dotnet\dotnet.exe"

if exist "bin" rmdir /S /Q "bin"
if exist "obj" rmdir /S /Q "obj"
"%DOTNET%" build "IXTouchDesk.csproj" -c Release -p:Platform=x64
if errorlevel 1 (
  echo.
  echo BUILD FAILED
  pause
  exit /b 1
)

set "EXE=bin\x64\Release\net48\IXTouchDesk.exe"
if not exist "%EXE%" (
  echo [ERROR] Build succeeded but %EXE% was not found.
  pause
  exit /b 1
)
echo [OK] Starting IX TouchDesk V3.2
start "" "%EXE%"
