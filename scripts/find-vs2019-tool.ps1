param(
    [Parameter(Mandatory = $true)]
    [ValidateSet('MSBuild', 'VSTest')]
    [string]$Tool
)

$ErrorActionPreference = 'Stop'
$vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'

if (-not (Test-Path -LiteralPath $vswhere -PathType Leaf)) {
    throw 'Visual Studio Installer vswhere.exe was not found.'
}

$arguments = @(
    '-latest',
    '-products', '*',
    '-version', '[16.0,17.0)'
)

if ($Tool -eq 'MSBuild') {
    $arguments += @(
        '-requires', 'Microsoft.Component.MSBuild',
        '-find', 'MSBuild\**\Bin\MSBuild.exe'
    )
} else {
    $arguments += @(
        '-find', 'Common7\IDE\CommonExtensions\Microsoft\TestWindow\vstest.console.exe'
    )
}

$toolPath = @(& $vswhere @arguments | Where-Object { $_ }) | Select-Object -First 1
if ($LASTEXITCODE -ne 0 -or -not $toolPath) {
    throw "A Visual Studio 2019-compatible $Tool installation was not found."
}
if (-not (Test-Path -LiteralPath $toolPath -PathType Leaf)) {
    throw "Located $Tool path does not exist: $toolPath"
}

$toolPath
