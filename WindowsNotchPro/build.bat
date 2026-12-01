@echo off
setlocal enabledelayedexpansion

set "VERSION=3.3.0"
set "RELEASE_NAME=NOVA-v%VERSION%-win-x64"
set "RELEASE_DIR=%~dp0%RELEASE_NAME%"
set "RELEASE_ZIP=%~dp0%RELEASE_NAME%.zip"

echo ================================================================
echo  NOVA v%VERSION% — Portable Windows x64 Release Builder
echo  Output: %RELEASE_NAME%\ (NOVA.exe + NotchNative.dll + icon.ico + python\ + web\)
echo ================================================================

:: 1. Compile native\NotchNative.dll if cl.exe or gcc.exe is installed
echo.
echo [1/5] Checking for C compiler (NotchNative.dll) ...

where cl.exe >nul 2>nul
if %ERRORLEVEL%==0 (
    echo       Detected MSVC cl.exe
    cl.exe /nologo /O2 /LD /DNOTCH_NATIVE_EXPORTS native\notch_native.c /Fe:native\NotchNative.dll user32.lib crypt32.lib advapi32.lib
    if errorlevel 1 goto :build_failed
    del /q notch_native.obj native\NotchNative.exp native\NotchNative.lib 2>nul
    echo       [OK] native\NotchNative.dll compiled cleanly.
    goto :native_done
)

where gcc.exe >nul 2>nul
if %ERRORLEVEL%==0 (
    echo       Detected MinGW-w64 gcc.exe
    gcc.exe -O2 -shared -DNOTCH_NATIVE_EXPORTS -o native\NotchNative.dll native\notch_native.c -luser32 -lcrypt32 -ladvapi32 -lm
    if errorlevel 1 goto :build_failed
    echo       [OK] native\NotchNative.dll compiled cleanly.
    goto :native_done
)

echo       [INFO] Using built-in Win32 P/Invoke fallback (no C compiler detected).

:native_done

:: 2. Verify .NET 8 SDK
echo.
echo [2/5] Checking .NET 8 SDK ...
where dotnet >nul 2>nul
if errorlevel 1 (
    echo [ERROR] .NET 8 SDK not found.
    echo         Install once in PowerShell: winget install Microsoft.DotNet.SDK.8
    pause
    exit /b 1
)
dotnet --version

:: 3. Publish NOVA.exe (self-contained single-file win-x64 with zero debug symbols)
echo.
echo [3/5] Building NOVA.exe (v%VERSION%) ...
if exist "%~dp0_stage" rmdir /s /q "%~dp0_stage"

dotnet publish WindowsNotchPro.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=None -p:DebugSymbols=false -o "%~dp0_stage" --nologo
if errorlevel 1 (
    echo.
    echo       [INFO] Online single-file publish skipped; building offline zero-NuGet NOVA.exe ...
    if exist "%~dp0_stage" rmdir /s /q "%~dp0_stage"
    dotnet publish WindowsNotchPro.csproj -c Release -p:DebugType=None -p:DebugSymbols=false -o "%~dp0_stage" --nologo
    if errorlevel 1 goto :build_failed
)

:: 4. Assemble clean portable folder (no obj/ or .pdb clutter)
echo.
echo [4/5] Assembling %RELEASE_NAME%\ ...
if exist "%RELEASE_DIR%" rmdir /s /q "%RELEASE_DIR%"
mkdir "%RELEASE_DIR%"
mkdir "%RELEASE_DIR%\python"
mkdir "%RELEASE_DIR%\web"

if exist "%~dp0_stage\NOVA.exe" (
    copy /Y "%~dp0_stage\*" "%RELEASE_DIR%\" >nul
)
if exist "%~dp0native\NotchNative.dll" (
    copy /Y "%~dp0native\NotchNative.dll" "%RELEASE_DIR%\NotchNative.dll" >nul
)
if exist "%~dp0icon.ico" (
    copy /Y "%~dp0icon.ico" "%RELEASE_DIR%\icon.ico" >nul
)
del /s /q "%RELEASE_DIR%\*.pdb" 2>nul

if exist "%~dp0python" xcopy /E /I /Y "%~dp0python\*" "%RELEASE_DIR%\python\" >nul
if exist "%~dp0..\python" xcopy /E /I /Y "%~dp0..\python\*" "%RELEASE_DIR%\python\" >nul
if exist "%~dp0..\dist" xcopy /E /I /Y "%~dp0..\dist\*" "%RELEASE_DIR%\web\" >nul

if not exist "%RELEASE_DIR%\web\index.html" (
    echo ^<!doctype html^>^<html^>^<body style="background:#06080e;color:#f8fafc;font-family:Segoe UI"^>^<h2^>NOVA v%VERSION% Web Assets^</h2^>^</body^>^</html^> > "%RELEASE_DIR%\web\index.html"
)

if exist "%~dp0_stage" rmdir /s /q "%~dp0_stage"

:: 5. Package NOVA-v3.2.0-win-x64.zip and compute SHA-256
echo.
echo [5/5] Packaging %RELEASE_NAME%.zip ...
if exist "%RELEASE_ZIP%" del /q "%RELEASE_ZIP%"
powershell -NoProfile -Command "Compress-Archive -Path '%RELEASE_DIR%' -DestinationPath '%RELEASE_ZIP%' -Force; (Get-FileHash '%RELEASE_ZIP%' -Algorithm SHA256).Hash"

echo.
echo ================================================================
echo  BUILD COMPLETE!
echo  Portable folder : %RELEASE_DIR%
echo  Release archive : %RELEASE_ZIP%
echo    - NOVA.exe
echo    - NotchNative.dll (when C compiler present)
echo    - icon.ico
echo    - python\
echo    - web\
echo ================================================================
start "" explorer.exe "%RELEASE_DIR%"
start "" "%RELEASE_DIR%\NOVA.exe"
exit /b 0

:build_failed
echo.
echo [ERROR] Build failed. Inspect compiler messages above.
pause
exit /b 1
