# SPDX-License-Identifier: MIT
param(
    [Parameter(Mandatory)][string]$Executable,
    [ValidateRange(5, 55)][int]$TimeoutSeconds = 45
)

$ErrorActionPreference = 'Stop'
$source = (Get-Item -LiteralPath $Executable).FullName
if ([IO.Path]::GetExtension($source) -ne '.exe') { throw 'Choose the published BPbar executable.' }

$existing = $null
if ([Threading.Mutex]::TryOpenExisting('Local\FreeClipBattery-V1', [ref]$existing)) {
    $existing.Dispose()
    throw 'Exit the running BPbar instance before testing the isolated release.'
}

. (Join-Path $PSScriptRoot 'Resolve-BuildDirectory.ps1')
$projectRoot = Resolve-BuildDirectory (Split-Path -Parent $PSScriptRoot)
$runRoot = Join-Path $projectRoot (Join-Path 'intermediates\verification\portable' ([Guid]::NewGuid().ToString('N')))
$appDirectory = Join-Path $runRoot 'app'
$workingDirectory = Join-Path $runRoot 'foreign-working-directory'
$tempDirectory = Join-Path $runRoot 'temp'
$extraction = Join-Path $runRoot 'would-extract'
$dotnetRoot = Join-Path $runRoot 'missing-dotnet'
foreach ($directory in $appDirectory, $workingDirectory, $tempDirectory) {
    New-Item -ItemType Directory -Path $directory -Force | Out-Null
}

$app = Join-Path $appDirectory ([IO.Path]::GetFileName($source))
Copy-Item -LiteralPath $source -Destination $app
$settingsFile = Join-Path $appDirectory 'settings.json'
$legacySettings = '{"SeparateIcons":false,"Theme":"Dark","HideDisconnected":true,"PollSeconds":120,"RemovedDeviceAddresses":["FFFFFFFFFFFE"]}'

function Start-IsolatedProcess([string]$Argument) {
    Start-Process -FilePath $app -ArgumentList $Argument -WorkingDirectory $workingDirectory -WindowStyle Hidden -PassThru
}

function Invoke-Diagnostic([string]$Argument) {
    $runner = Start-IsolatedProcess $Argument
    try {
        if (-not $runner.WaitForExit($TimeoutSeconds * 1000)) { throw "Timed out running $Argument." }
        return $runner.ExitCode
    } finally {
        if (-not $runner.HasExited) { $runner.Kill() }
        $runner.Dispose()
    }
}

function Assert-AppFiles([string[]]$Expected) {
    $actual = @(Get-ChildItem -Force -LiteralPath $appDirectory | Select-Object -ExpandProperty Name)
    if (Compare-Object $Expected $actual) { throw "Unexpected deployment directory contents: $($actual -join ', ')" }
}

function Read-StartupValues {
    $startup = Get-ItemProperty -LiteralPath 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -ErrorAction SilentlyContinue
    return [pscustomobject]@{ BPbar = $startup.BPbar; FreeClipBattery = $startup.FreeClipBattery }
}

function Read-SettingsDuringRefresh {
    if (-not (Test-Path -LiteralPath $settingsFile -PathType Leaf)) { return $null }
    $share = [IO.FileShare]::ReadWrite -bor [IO.FileShare]::Delete
    $stream = [IO.File]::Open($settingsFile, [IO.FileMode]::Open, [IO.FileAccess]::Read, $share)
    try {
        $reader = New-Object IO.StreamReader $stream
        try { return $reader.ReadToEnd() | ConvertFrom-Json }
        finally { $reader.Dispose() }
    } finally { $stream.Dispose() }
}

function Test-BackgroundRefresh {
    $runner = Start-IsolatedProcess '--background'
    try {
        $timer = [Diagnostics.Stopwatch]::StartNew()
        do {
            if ($runner.HasExited) { throw "BPbar exited during startup with code $($runner.ExitCode)." }
            $settings = Read-SettingsDuringRefresh
            if ($null -ne $settings -and $null -ne $settings.PSObject.Properties['EarbudAddress']) { break }
            if ($timer.Elapsed.TotalSeconds -ge $TimeoutSeconds) { throw 'The first background refresh did not save settings.' }
            Start-Sleep -Milliseconds 200
        } while ($true)

        $forbiddenModules = 'clr.dll', 'coreclr.dll', 'hostfxr.dll', 'hostpolicy.dll', 'Microsoft.UI.Xaml.dll', 'Microsoft.WindowsAppRuntime.Bootstrap.dll'
        $modules = @($runner.Modules | Where-Object { $_.ModuleName -in $forbiddenModules })
        if ($modules.Count) { throw "Unexpected runtime modules: $($modules.ModuleName -join ', ')" }
        Assert-AppFiles @([IO.Path]::GetFileName($app), 'settings.json')
        return $settings
    } finally {
        # Only terminate the process created by this test.
        if (-not $runner.HasExited) { $runner.Kill(); [void]$runner.WaitForExit(5000) }
        $runner.Dispose()
    }
}

$startupBefore = Read-StartupValues
$overrides = @{
    DOTNET_ROOT = $dotnetRoot
    DOTNET_ROOT_X64 = $dotnetRoot
    DOTNET_BUNDLE_EXTRACT_BASE_DIR = $extraction
    TEMP = $tempDirectory
    TMP = $tempDirectory
}
$previous = @{}
try {
    foreach ($name in $overrides.Keys) {
        $previous[$name] = [Environment]::GetEnvironmentVariable($name)
        [Environment]::SetEnvironmentVariable($name, $overrides[$name])
    }

    $defaults = Test-BackgroundRefresh
    if ($defaults.Theme -ne 'System' -or $defaults.PollSeconds -ne 60) { throw 'First-run defaults were changed.' }
    Write-Output 'EXE-only background startup and first refresh passed.'

    [IO.File]::WriteAllText($settingsFile, $legacySettings, [Text.Encoding]::Unicode)
    $settings = Test-BackgroundRefresh
    if ($settings.Theme -ne 'Dark' -or $settings.PollSeconds -ne 120 -or $settings.SeparateIcons -or
        -not $settings.HideDisconnected -or ($settings.RemovedDeviceAddresses -join ',') -ne 'FFFFFFFFFFFE') {
        throw 'Existing settings were changed by the background refresh.'
    }
    Write-Output 'Legacy settings passed.'

    $settingsHash = (Get-FileHash -LiteralPath $settingsFile).Hash
    $deviceExit = Invoke-Diagnostic '--devices'
    $snapshotExit = Invoke-Diagnostic '--snapshot'
    if ($deviceExit -ne 0 -or $snapshotExit -notin (0, 2)) {
        throw "Diagnostic exit codes were --devices=$deviceExit and --snapshot=$snapshotExit."
    }
    $devices = Get-Content -Raw -LiteralPath (Join-Path $appDirectory 'devices.json')
    $snapshot = Get-Content -Raw -LiteralPath (Join-Path $appDirectory 'latest.json')
    if (-not $devices.TrimStart().StartsWith('[') -or $snapshot -notmatch '"CheckedUtc"\s*:\s*"/Date\(\d+\)/"' -or
        ($snapshot | ConvertFrom-Json).Values.Count -ne 4) { throw 'Diagnostic JSON schema changed.' }
    if ((Get-FileHash -LiteralPath $settingsFile).Hash -ne $settingsHash) { throw 'Diagnostics changed settings.json.' }
    Assert-AppFiles @([IO.Path]::GetFileName($app), 'settings.json', 'devices.json', 'latest.json')
    Write-Output "Diagnostics passed with exit codes --devices=$deviceExit and --snapshot=$snapshotExit."

    $startupAfter = Read-StartupValues
    if ($startupBefore.BPbar -cne $startupAfter.BPbar -or $startupBefore.FreeClipBattery -cne $startupAfter.FreeClipBattery) {
        throw 'A login startup registration changed without using the setting.'
    }
    foreach ($path in $extraction, $dotnetRoot, (Join-Path $runRoot 'intermediates'), (Join-Path $workingDirectory 'intermediates')) {
        if (Test-Path -LiteralPath $path) { throw "Unexpected directory: $path" }
    }
    foreach ($path in $workingDirectory, $tempDirectory) {
        if (Get-ChildItem -Force -LiteralPath $path) { throw "Unexpected files in $path" }
    }
    Write-Output 'Working directory, temp, bundle and startup-registration checks passed.'
    Write-Output $runRoot
} finally {
    foreach ($name in $previous.Keys) { [Environment]::SetEnvironmentVariable($name, $previous[$name]) }
}
