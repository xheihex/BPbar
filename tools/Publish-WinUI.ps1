# SPDX-License-Identifier: MIT
param(
    [Parameter(Mandatory)][string]$OutputFile,
    [string]$DotNetPath,
    [switch]$TestSuite
)

$ErrorActionPreference = 'Stop'
$applicationFile = 'BPbar-WinUI.exe'
if ([IO.Path]::GetFileName($OutputFile) -ne $applicationFile) {
    throw "Choose an output directory and keep the filename $applicationFile so WinUI can load its resources."
}

function Resolve-BuildDirectory([string]$Path) {
    $directory = Get-Item -LiteralPath $Path
    $fullPath = $directory.FullName
    # NuGet replaces files atomically. Use the target volume when an ancestor is a junction.
    while ($directory) {
        if ($directory.LinkType -in 'Junction', 'SymbolicLink') {
            $target = @($directory.Target)[0]
            if (-not [IO.Path]::IsPathRooted($target)) { $target = Join-Path $directory.Parent.FullName $target }
            $physical = Resolve-BuildDirectory $target
            $relative = $fullPath.Substring($directory.FullName.Length).TrimStart([char[]]@('\', '/'))
            if ($relative) { return Join-Path $physical $relative }
            return $physical
        }
        $directory = $directory.Parent
    }
    return $fullPath
}

$projectRoot = Resolve-BuildDirectory (Split-Path -Parent $PSScriptRoot)
$work = Join-Path $projectRoot 'intermediates\winui3-redesign'
$publish = Join-Path $work $(if ($TestSuite) { 'tests\publish' } else { 'publish' })
if ($DotNetPath) {
    $sdk = (Get-Item -LiteralPath $DotNetPath).FullName
} else {
    $sdk = (Get-Command dotnet.exe -ErrorAction Stop).Source
}

$priorCliHome = $env:DOTNET_CLI_HOME
$priorPackages = $env:NUGET_PACKAGES
try {
    if (-not $priorCliHome) { $env:DOTNET_CLI_HOME = Join-Path $work 'dotnet-home' }
    if (-not $priorPackages) { $env:NUGET_PACKAGES = Join-Path $work 'packages' }
    Push-Location -LiteralPath (Join-Path $projectRoot 'src\BPbar.WinUI')
    try {
        $arguments = @('publish', 'BPbar.WinUI.csproj', '-c', 'Release', '-p:Platform=x64', '-p:RestoreLockedMode=true', '-o', $publish, '--nologo')
        if ($TestSuite) { $arguments += '-p:BPbarWinUiTests=true' }
        & $sdk @arguments
        if ($LASTEXITCODE -ne 0) { throw "WinUI publish failed: $LASTEXITCODE" }
    } finally {
        Pop-Location
    }

    $bundle = Join-Path $publish $applicationFile
    if (-not (Test-Path -LiteralPath $bundle -PathType Leaf)) { throw "WinUI publish did not produce $applicationFile." }
    $destination = Split-Path -Parent $OutputFile
    New-Item -ItemType Directory -Path $destination -Force | Out-Null
    $physicalOutput = Join-Path (Resolve-BuildDirectory $destination) $applicationFile
    if ($bundle -ne $physicalOutput) {
        Copy-Item -LiteralPath $bundle -Destination $physicalOutput -Force
    }
    Write-Output $OutputFile
} finally {
    $env:DOTNET_CLI_HOME = $priorCliHome
    $env:NUGET_PACKAGES = $priorPackages
}
