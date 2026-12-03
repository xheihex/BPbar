# SPDX-License-Identifier: MIT
param([switch]$CoreOnly, [switch]$WinUI, [string]$DotNetPath, [switch]$PortableUI)

$ErrorActionPreference = 'Stop'
if (@($CoreOnly, $WinUI, $PortableUI).Where({ $_ }).Count -gt 1) { throw 'Choose one test mode.' }
. (Join-Path $PSScriptRoot 'Resolve-BuildDirectory.ps1')
$projectRoot = Resolve-BuildDirectory (Split-Path -Parent $PSScriptRoot)
$sdk = if ($DotNetPath) { (Get-Item -LiteralPath $DotNetPath).FullName } else { (Get-Command dotnet.exe -ErrorAction Stop).Source }
$verification = Join-Path $projectRoot 'intermediates\verification'
$coreDirectory = Join-Path $verification 'core'
$coreProject = Join-Path $projectRoot 'tests\CoreTests.csproj'

$priorCliHome = $env:DOTNET_CLI_HOME
try {
    if (-not $priorCliHome) { $env:DOTNET_CLI_HOME = Join-Path $coreDirectory 'dotnet-home' }
    Push-Location -LiteralPath $projectRoot
    try {
        $arguments = @('build', $coreProject, '-c', 'Release', '--nologo', '--output', $coreDirectory,
            "-p:BaseIntermediateOutputPath=$coreDirectory/obj/")
        & $sdk @arguments
        if ($LASTEXITCODE -ne 0) { throw "Core test compilation failed: $LASTEXITCODE" }
    } finally {
        Pop-Location
    }
} finally {
    $env:DOTNET_CLI_HOME = $priorCliHome
}

$coreExe = Join-Path $coreDirectory 'CoreTests.exe'
$priorDotNetRoot = $env:DOTNET_ROOT_X64
try {
    # Use the runtime next to the selected SDK when it is outside PATH.
    $env:DOTNET_ROOT_X64 = Split-Path -Parent $sdk
    foreach ($suite in 'protocol', 'core') {
        $suiteDirectory = Join-Path $verification $suite
        New-Item -ItemType Directory -Path $suiteDirectory -Force | Out-Null
        & $coreExe $suite | Tee-Object -FilePath (Join-Path $suiteDirectory 'results.txt')
        if ($LASTEXITCODE -ne 0) { throw "$suite tests failed: $LASTEXITCODE" }
    }
} finally {
    $env:DOTNET_ROOT_X64 = $priorDotNetRoot
}
if ($CoreOnly) { return }

if ($PortableUI) {
    $portableDirectory = Join-Path $verification 'portable-ui'
    $portableExe = Join-Path $portableDirectory 'BPbar.exe'
    $portableLog = Join-Path $portableDirectory 'results.txt'
    & (Join-Path $PSScriptRoot 'Publish-Portable.ps1') -TestSuite -OutputFile $portableExe -DotNetPath $sdk
    Set-Content -LiteralPath $portableLog -Value ''
    $runner = Start-Process -FilePath $portableExe -WorkingDirectory $portableDirectory -WindowStyle Hidden -PassThru
    try {
        if (-not $runner.WaitForExit(120000)) {
            $runner.Kill()
            throw 'Portable UI tests timed out.'
        }
        $results = Get-Content -LiteralPath $portableLog -Encoding utf8
        $results
        if ($runner.ExitCode -ne 0 -or $results[-1] -notmatch '^Portable UI assertions: ([1-9][0-9]*)/\1 passed\.$') {
            throw "Portable UI tests failed: $($runner.ExitCode)"
        }
    } finally {
        $runner.Dispose()
    }
    return
}

$winuiDirectory = Join-Path $verification 'winui'
$winuiExe = Join-Path $winuiDirectory 'BPbar-WinUI.exe'
$winuiLog = Join-Path $winuiDirectory 'results.txt'
& (Join-Path $PSScriptRoot 'Publish-WinUI.ps1') -TestSuite -OutputFile $winuiExe -DotNetPath $sdk
Set-Content -LiteralPath $winuiLog -Value ''
$priorExtraction = $env:DOTNET_BUNDLE_EXTRACT_BASE_DIR
try {
    $env:DOTNET_BUNDLE_EXTRACT_BASE_DIR = Join-Path $winuiDirectory 'bundle'
    $runner = Start-Process -FilePath $winuiExe -WorkingDirectory $winuiDirectory -WindowStyle Hidden -PassThru
    try {
        if (-not $runner.WaitForExit(120000)) {
            $runner.Kill()
            throw 'WinUI tests timed out.'
        }
        $results = Get-Content -LiteralPath $winuiLog -Encoding utf8
        $results
        if ($runner.ExitCode -ne 0 -or $results[-1] -notmatch '^WinUI assertions: ([1-9][0-9]*)/\1 passed\.$') {
            throw "WinUI tests failed: $($runner.ExitCode)"
        }
    } finally {
        $runner.Dispose()
    }
} finally {
    $env:DOTNET_BUNDLE_EXTRACT_BASE_DIR = $priorExtraction
}
