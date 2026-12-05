# SPDX-License-Identifier: MIT
param([switch]$CoreOnly, [switch]$WinUI, [string]$DotNetPath)

$ErrorActionPreference = 'Stop'
if ($CoreOnly -and $WinUI) { throw 'Choose either -CoreOnly or -WinUI.' }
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

if (!$WinUI) {
    $work = Join-Path $projectRoot 'intermediates/mewui-trial'
    $results = Join-Path $verification 'mewui'
    $testBuild = Join-Path $work 'view-tests'
    $binary = Join-Path $results 'BPbar.exe'
    & (Join-Path $PSScriptRoot 'Publish-MewUI.ps1') -OutputFile $binary -DotNetPath $sdk
    $previousPackages = $env:NUGET_PACKAGES
    Push-Location -LiteralPath $projectRoot
    try {
        if (!$previousPackages) { $env:NUGET_PACKAGES = Join-Path $work 'packages' }
        if (!$priorCliHome) { $env:DOTNET_CLI_HOME = Join-Path $work 'dotnet-home' }
        & $sdk build tests/MewUiViewTests.csproj -c Release --nologo --artifacts-path $testBuild -o (Join-Path $testBuild 'runner') '-p:MewUITargetFrameworks=net10.0'
        if ($LASTEXITCODE) { throw 'MewUI view test compilation failed.' }
        & $sdk (Join-Path $testBuild 'runner/MewUiViewTests.dll') $results | Tee-Object -FilePath (Join-Path $results 'views.txt')
        if ($LASTEXITCODE) { throw 'MewUI view regression failed.' }
        # The smoke check observes visible Win32 windows. SW_HIDE would also hide
        # the first settings window. The WinExe needs no extra console.
        $smoke = [Diagnostics.ProcessStartInfo]::new($binary, '--smoke')
        $smoke.WorkingDirectory = $results
        $smoke.UseShellExecute = $false
        $smoke.CreateNoWindow = $true
        $smoke.RedirectStandardError = $true
        $runner = [Diagnostics.Process]::Start($smoke)
        try {
            $phaseLog = $runner.StandardError.ReadToEndAsync()
            $finished = $runner.WaitForExit(30000)
            if (!$finished) { $runner.Kill(); $runner.WaitForExit() }
            $phaseLog.GetAwaiter().GetResult() | Set-Content (Join-Path $results 'desktop.txt')
            if (!$finished) { throw 'MewUI desktop smoke test timed out.' }
            if ($runner.ExitCode -ne 0) { throw "MewUI desktop smoke test failed ($($runner.ExitCode))." }
            'MewUI desktop smoke passed.'
        } finally { $runner.Dispose() }
    } finally {
        Pop-Location
        $env:DOTNET_CLI_HOME = $priorCliHome
        $env:NUGET_PACKAGES = $previousPackages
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
