@echo off
setlocal enabledelayedexpansion

set "VERSION=3.4.1"
set "RELEASE_NAME=WindowsNotch-v%VERSION%-win-x64"
set "RELEASE_DIR=%~dp0%RELEASE_NAME%"
set "RELEASE_ZIP=%~dp0%RELEASE_NAME%.zip"

echo ================================================================
echo  Windows Notch v%VERSION% — Portable Windows x64 Builder
echo  Output: %RELEASE_NAME%\WindowsNotch.exe
echo ================================================================

where dotnet >nul 2>nul
if errorlevel 1 (
    echo [ERROR] .NET 8 SDK not found. Install via: winget install Microsoft.DotNet.SDK.8
    pause
    exit /b 1
)

if exist "%~dp0_stage_wn" rmdir /s /q "%~dp0_stage_wn"
dotnet publish "%~dp0WindowsNotch\WindowsNotch.csproj" -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=None -p:DebugSymbols=false -o "%~dp0_stage_wn" --nologo
if errorlevel 1 (
    echo [ERROR] dotnet publish failed.
    pause
    exit /b 1
)

if exist "%RELEASE_DIR%" rmdir /s /q "%RELEASE_DIR%"
mkdir "%RELEASE_DIR%"
copy /Y "%~dp0_stage_wn\WindowsNotch.exe" "%RELEASE_DIR%\WindowsNotch.exe" >nul
if exist "%~dp0WindowsNotch\icon.ico" copy /Y "%~dp0WindowsNotch\icon.ico" "%RELEASE_DIR%\icon.ico" >nul
if exist "%~dp0LICENSE" copy /Y "%~dp0LICENSE" "%RELEASE_DIR%\LICENSE" >nul
if exist "%~dp0WINDOWS_NOTCH_GUIDE.md" copy /Y "%~dp0WINDOWS_NOTCH_GUIDE.md" "%RELEASE_DIR%\WINDOWS_NOTCH_GUIDE.md" >nul
if exist "%~dp0_stage_wn" rmdir /s /q "%~dp0_stage_wn"

if exist "%RELEASE_ZIP%" del /q "%RELEASE_ZIP%"
powershell -NoProfile -Command "Compress-Archive -Path '%RELEASE_DIR%' -DestinationPath '%RELEASE_ZIP%' -Force; (Get-FileHash '%RELEASE_ZIP%' -Algorithm SHA256).Hash"

echo [OK] Built %RELEASE_DIR%\WindowsNotch.exe
start "" "%RELEASE_DIR%\WindowsNotch.exe"
exit /b 0
