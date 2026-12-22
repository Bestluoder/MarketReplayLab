@echo off
setlocal EnableExtensions

set "ROOT_DIR=%~dp0.."
for %%I in ("%ROOT_DIR%") do set "ROOT_DIR=%%~fI"
set "CONFIGURATION=%~1"
if not defined CONFIGURATION set "CONFIGURATION=Debug"
if /I not "%CONFIGURATION%"=="Debug" if /I not "%CONFIGURATION%"=="Release" (
    echo ERROR: Configuration must be Debug or Release.
    exit /b 2
)

call "%~dp0build.cmd" "%CONFIGURATION%"
if errorlevel 1 (
    echo ERROR: Test project build failed.
    exit /b 3
)

set "TEST_DLL=%ROOT_DIR%\tests\MarketReplayLab.Tests\bin\%CONFIGURATION%\MarketReplayLab.Tests.dll"
if not exist "%TEST_DLL%" (
    echo ERROR: Test assembly not found: "%TEST_DLL%"
    exit /b 4
)

set "VSTEST="
for /f "usebackq delims=" %%I in (`powershell.exe -NoProfile -NonInteractive -ExecutionPolicy Bypass -File "%~dp0find-vs2019-tool.ps1" VSTest`) do if not defined VSTEST set "VSTEST=%%I"
if not defined VSTEST (
    echo ERROR: A Visual Studio 2019-compatible VSTest console was not found.
    exit /b 5
)
if not exist "%VSTEST%" (
    echo ERROR: Located VSTest path does not exist: "%VSTEST%"
    exit /b 6
)

set "RESULTS_DIR=%ROOT_DIR%\.artifacts\TestResults"
set "TRX_NAME=Day0-%CONFIGURATION%.trx"
set "TRX_FILE=%RESULTS_DIR%\%TRX_NAME%"
if not exist "%RESULTS_DIR%" mkdir "%RESULTS_DIR%"
if errorlevel 1 (
    echo ERROR: Could not create test results directory.
    exit /b 7
)
if exist "%TRX_FILE%" del /q "%TRX_FILE%"

"%VSTEST%" "%TEST_DLL%" /ResultsDirectory:"%RESULTS_DIR%" /Logger:"trx;LogFileName=%TRX_NAME%"
set "TEST_EXIT=%ERRORLEVEL%"
if not "%TEST_EXIT%"=="0" (
    echo ERROR: VSTest failed with exit code %TEST_EXIT%.
    exit /b %TEST_EXIT%
)
if not exist "%TRX_FILE%" (
    echo ERROR: VSTest did not create the expected TRX result.
    exit /b 8
)

powershell.exe -NoProfile -NonInteractive -ExecutionPolicy Bypass -Command "$doc = [xml](Get-Content -Raw -LiteralPath '%TRX_FILE%'); $total = [int]$doc.TestRun.ResultSummary.Counters.total; if ($total -lt 1) { Write-Error 'No tests were discovered.'; exit 1 }; Write-Host ('Confirmed tests discovered: {0}' -f $total)"
if errorlevel 1 (
    echo ERROR: The test run did not execute any tests.
    exit /b 9
)

exit /b 0
