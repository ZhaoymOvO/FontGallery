@echo off
setlocal EnableExtensions

set "ROOT_DIR=%~dp0"
set "PROJECT_FILE=%ROOT_DIR%FontGallery\FontGallery.vbproj"
set "RELEASE_DIR=%ROOT_DIR%release"
set "RID=win-x64"
set "NO_PAUSE=0"

if /i "%~1"=="--no-pause" set "NO_PAUSE=1"

if not exist "%PROJECT_FILE%" (
    echo [ERROR] Project file not found: "%PROJECT_FILE%"
    goto :fail
)

where dotnet >nul 2>&1
if errorlevel 1 (
    echo [ERROR] dotnet CLI was not found on PATH.
    goto :fail
)

set "VERSION="
for /f "usebackq delims=" %%V in (`powershell -NoProfile -Command "$x = [xml](Get-Content -Raw -LiteralPath $env:PROJECT_FILE); $n = $x.SelectSingleNode('//PropertyGroup/Version'); if (-not $n) { $n = $x.SelectSingleNode('//PropertyGroup/VersionPrefix') }; if ($n) { $n.InnerText.Trim() }"`) do set "VERSION=%%V"

if not defined VERSION (
    echo [ERROR] Could not read ^<Version^> or ^<VersionPrefix^> from "%PROJECT_FILE%".
    goto :fail
)

set "FD_OUT=%RELEASE_DIR%\FontGallery-%VERSION%-%RID%"
set "SC_OUT=%RELEASE_DIR%\FontGallery-%VERSION%-%RID%-self-contained"

echo ============================================================
echo FontGallery Release Build
echo Version : %VERSION%
echo Target  : %RID%
echo Output  : %FD_OUT%
echo         : %SC_OUT%
echo ============================================================
echo.

if exist "%FD_OUT%" (
    echo Cleaning "%FD_OUT%"...
    rmdir /s /q "%FD_OUT%"
    if errorlevel 1 (
        echo [ERROR] Failed to clean "%FD_OUT%".
        goto :fail
    )
)

if exist "%SC_OUT%" (
    echo Cleaning "%SC_OUT%"...
    rmdir /s /q "%SC_OUT%"
    if errorlevel 1 (
        echo [ERROR] Failed to clean "%SC_OUT%".
        goto :fail
    )
)

echo [1/2] Publishing framework-dependent build...
dotnet publish "%PROJECT_FILE%" ^
    -c Release ^
    -r %RID% ^
    --self-contained false ^
    -o "%FD_OUT%" ^
    -p:DebugType=None ^
    -p:DebugSymbols=false
if errorlevel 1 (
    echo [ERROR] Framework-dependent publish failed.
    goto :fail
)

echo.
echo [2/2] Publishing self-contained single-file build...
dotnet publish "%PROJECT_FILE%" ^
    -c Release ^
    -r %RID% ^
    --self-contained true ^
    -o "%SC_OUT%" ^
    -p:PublishSingleFile=true ^
    -p:IncludeNativeLibrariesForSelfExtract=true ^
    -p:EnableCompressionInSingleFile=true ^
    -p:PublishReadyToRun=true ^
    -p:DebugType=None ^
    -p:DebugSymbols=false
if errorlevel 1 (
    echo [ERROR] Self-contained publish failed.
    goto :fail
)

echo.
echo ============================================================
echo Build succeeded for FontGallery %VERSION% (%RID%)
echo Framework-dependent : "%FD_OUT%"
echo Self-contained      : "%SC_OUT%"
echo ============================================================
set "EXIT_CODE=0"
goto :end

:fail
echo.
echo ============================================================
echo Build failed.
echo ============================================================
set "EXIT_CODE=1"

:end
if "%NO_PAUSE%"=="0" pause
exit /b %EXIT_CODE%
