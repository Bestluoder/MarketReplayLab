@echo off
setlocal EnableExtensions

set "ROOT_DIR=%~dp0.."
for %%I in ("%ROOT_DIR%") do set "ROOT_DIR=%%~fI"
set "SOLUTION=%ROOT_DIR%\MarketReplayLab.sln"

echo [1/6] Checking repository and required files...
for /f "delims=" %%I in ('git -C "%ROOT_DIR%" rev-parse --show-toplevel 2^>nul') do set "GIT_ROOT=%%I"
if not defined GIT_ROOT (
    echo ERROR: Repository root could not be resolved.
    exit /b 11
)
for %%I in ("%GIT_ROOT%") do set "GIT_ROOT=%%~fI"
if /I not "%GIT_ROOT%"=="%ROOT_DIR%" (
    echo ERROR: Script root "%ROOT_DIR%" does not match Git root "%GIT_ROOT%".
    exit /b 12
)

for %%F in (
    "MarketReplayLab.sln"
    ".gitignore"
    "README.md"
    "ROADMAP.md"
    "AGENTS.md"
    "AUTOMATION_POLICY.md"
    "LEARNING_LOG.md"
    "src\MarketReplayLab.Core\MarketReplayLab.Core.csproj"
    "src\MarketReplayLab.Infrastructure\MarketReplayLab.Infrastructure.csproj"
    "src\MarketReplayLab.Wpf\MarketReplayLab.Wpf.csproj"
    "tests\MarketReplayLab.Tests\MarketReplayLab.Tests.csproj"
) do if not exist "%ROOT_DIR%\%%~F" (
    echo ERROR: Required file is missing: %%~F
    exit /b 13
)

set "MSBUILD="
for /f "usebackq delims=" %%I in (`powershell.exe -NoProfile -NonInteractive -ExecutionPolicy Bypass -File "%~dp0find-vs2019-tool.ps1" MSBuild`) do if not defined MSBUILD set "MSBUILD=%%I"
if not defined MSBUILD (
    echo ERROR: A Visual Studio 2019-compatible MSBuild installation was not found.
    exit /b 14
)

echo [2/6] NuGet restore not required; the solution has no package dependencies.

echo [3/6] Building Debug ^| Any CPU...
call "%~dp0build.cmd" Debug
if errorlevel 1 (
    echo ERROR: Debug build failed.
    exit /b 15
)

echo [4/6] Running MSTest...
call "%~dp0test.cmd" Debug
if errorlevel 1 (
    echo ERROR: Tests failed.
    exit /b 16
)

echo [5/6] Checking Git whitespace...
git -C "%ROOT_DIR%" diff --check
if errorlevel 1 (
    echo ERROR: git diff --check failed.
    exit /b 17
)
git -C "%ROOT_DIR%" diff --cached --check
if errorlevel 1 (
    echo ERROR: git diff --cached --check failed.
    exit /b 18
)

echo [6/6] Checking for version-control-visible build artifacts...
powershell.exe -NoProfile -NonInteractive -ExecutionPolicy Bypass -Command "$root = '%ROOT_DIR%'; $paths = @(& git -C $root ls-files; & git -C $root ls-files --others --exclude-standard); $bad = @($paths | Where-Object { $_ -match '(^|/)(bin|obj|\.vs|TestResults|\.artifacts|packages)(/|$)' }); if ($bad.Count -gt 0) { Write-Error ('Build artifacts are visible to Git: ' + ($bad -join ', ')); exit 1 }"
if errorlevel 1 (
    echo ERROR: Build artifacts are tracked or not ignored.
    exit /b 19
)

echo FINAL PASS
exit /b 0
