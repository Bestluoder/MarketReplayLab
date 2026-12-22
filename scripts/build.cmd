@echo off
setlocal EnableExtensions

set "ROOT_DIR=%~dp0.."
for %%I in ("%ROOT_DIR%") do set "ROOT_DIR=%%~fI"
set "SOLUTION=%ROOT_DIR%\MarketReplayLab.sln"
set "CONFIGURATION=%~1"

if not defined CONFIGURATION set "CONFIGURATION=Debug"
if /I not "%CONFIGURATION%"=="Debug" if /I not "%CONFIGURATION%"=="Release" (
    echo ERROR: Configuration must be Debug or Release.
    exit /b 2
)

if not "%~2"=="" (
    echo ERROR: Unexpected argument "%~2".
    exit /b 2
)

if not exist "%SOLUTION%" (
    echo ERROR: Solution not found: "%SOLUTION%"
    exit /b 3
)

set "MSBUILD="
for /f "usebackq delims=" %%I in (`powershell.exe -NoProfile -NonInteractive -ExecutionPolicy Bypass -File "%~dp0find-vs2019-tool.ps1" MSBuild`) do if not defined MSBUILD set "MSBUILD=%%I"
if not defined MSBUILD (
    echo ERROR: A Visual Studio 2019-compatible MSBuild installation was not found.
    exit /b 4
)
if not exist "%MSBUILD%" (
    echo ERROR: Located MSBuild path does not exist: "%MSBUILD%"
    exit /b 5
)

echo Building MarketReplayLab.sln: %CONFIGURATION% ^| Any CPU
"%MSBUILD%" "%SOLUTION%" /t:Build /m:1 /nr:false /nologo /verbosity:minimal /consoleloggerparameters:Summary "/p:Configuration=%CONFIGURATION%" "/p:Platform=Any CPU" /p:UseSharedCompilation=false
set "BUILD_EXIT=%ERRORLEVEL%"
if not "%BUILD_EXIT%"=="0" echo ERROR: Build failed with exit code %BUILD_EXIT%.
exit /b %BUILD_EXIT%
