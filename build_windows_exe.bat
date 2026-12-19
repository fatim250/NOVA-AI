@echo off
setlocal enabledelayedexpansion

set "VERSION=4.6.0"
set "RELEASE_NAME=NOVA-v%VERSION%-win-x64"
set "RELEASE_DIR=%~dp0%RELEASE_NAME%"
set "RELEASE_ZIP=%~dp0%RELEASE_NAME%.zip"

echo ================================================================
echo  NOVA v%VERSION% Unified Edition -- Windows x64 Builder
echo  Output: %RELEASE_NAME%\NOVA.exe + NovaUpdater.exe
echo ================================================================

where dotnet >nul 2>nul
if errorlevel 1 (
    echo [ERROR] .NET 8 SDK not found. Install via: winget install Microsoft.DotNet.SDK.8
    pause
    exit /b 1
)

if exist "%~dp0_stage_nova" rmdir /s /q "%~dp0_stage_nova"
if exist "%~dp0_stage_updater" rmdir /s /q "%~dp0_stage_updater"

echo [1/3] Running Nova.Core unit tests...
dotnet test "%~dp0tests\Nova.Core.Tests\Nova.Core.Tests.csproj" -c Release --nologo
if errorlevel 1 (
    echo [ERROR] Nova.Core tests failed.
    pause
    exit /b 1
)

echo [2/3] Publishing unified NOVA.exe...
dotnet publish "%~dp0WindowsNotchPro\WindowsNotchPro.csproj" -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=None -p:DebugSymbols=false -o "%~dp0_stage_nova" --nologo
if errorlevel 1 (
    echo [ERROR] dotnet publish NOVA failed.
    pause
    exit /b 1
)

echo [3/3] Publishing NovaUpdater.exe...
dotnet publish "%~dp0NovaUpdater\NovaUpdater.csproj" -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=None -p:DebugSymbols=false -o "%~dp0_stage_updater" --nologo
if errorlevel 1 (
    echo [ERROR] dotnet publish NovaUpdater failed.
    pause
    exit /b 1
)

if exist "%RELEASE_DIR%" rmdir /s /q "%RELEASE_DIR%"
mkdir "%RELEASE_DIR%"
copy /Y "%~dp0_stage_nova\NOVA.exe" "%RELEASE_DIR%\NOVA.exe" >nul
copy /Y "%~dp0_stage_updater\NovaUpdater.exe" "%RELEASE_DIR%\NovaUpdater.exe" >nul
if exist "%~dp0WindowsNotchPro\icon.ico" copy /Y "%~dp0WindowsNotchPro\icon.ico" "%RELEASE_DIR%\icon.ico" >nul
if exist "%~dp0LICENSE" copy /Y "%~dp0LICENSE" "%RELEASE_DIR%\LICENSE" >nul
if exist "%~dp0RELEASE_NOTES_v4.6.0.md" copy /Y "%~dp0RELEASE_NOTES_v4.6.0.md" "%RELEASE_DIR%\RELEASE_NOTES_v4.6.0.md" >nul
if exist "%~dp0_stage_nova" rmdir /s /q "%~dp0_stage_nova"
if exist "%~dp0_stage_updater" rmdir /s /q "%~dp0_stage_updater"

if exist "%RELEASE_ZIP%" del /q "%RELEASE_ZIP%"
powershell -NoProfile -Command "Compress-Archive -Path '%RELEASE_DIR%' -DestinationPath '%RELEASE_ZIP%' -Force; (Get-FileHash '%RELEASE_ZIP%' -Algorithm SHA256).Hash"

echo [OK] Built unified %RELEASE_DIR%\NOVA.exe and %RELEASE_ZIP%
exit /b 0
