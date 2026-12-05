# SPDX-License-Identifier: MIT
param([Parameter(Mandatory)][string]$OutputFile, [string]$DotNetPath)
$ErrorActionPreference = 'Stop'
if ([IO.Path]::GetExtension($OutputFile) -ne '.exe') { throw 'Choose an .exe output path.' }
. (Join-Path $PSScriptRoot 'Resolve-BuildDirectory.ps1')
$repo = Resolve-BuildDirectory (Split-Path -Parent $PSScriptRoot)
$work = Join-Path $repo 'intermediates/mewui-trial'
$project = Join-Path $repo 'src/BPbar.MewUI/BPbar.MewUI.csproj'
$sdk = if ($DotNetPath) { (Get-Item -LiteralPath $DotNetPath).FullName } else { (Get-Command dotnet.exe).Source }
& (Join-Path $PSScriptRoot 'Initialize-MewUISource.ps1')
$oldHome = $env:DOTNET_CLI_HOME
$oldPackages = $env:NUGET_PACKAGES
Push-Location -LiteralPath $repo
try {
    if (!$oldHome) { $env:DOTNET_CLI_HOME = Join-Path $work 'dotnet-home' }
    if (!$oldPackages) { $env:NUGET_PACKAGES = Join-Path $work 'packages' }
    $publishDir = Join-Path $work 'publish'
    & $sdk publish $project -c Release --nologo --artifacts-path (Join-Path $work 'artifacts') -o $publishDir '-p:MewUITargetFrameworks=net10.0'
    if ($LASTEXITCODE) { throw "MewUI publish failed ($LASTEXITCODE)." }
    $binary = Get-Item -LiteralPath (Join-Path $publishDir 'BPbar.exe')
    $destination = Split-Path -Parent $OutputFile
    New-Item -ItemType Directory -Force -Path $destination | Out-Null
    $resolved = Join-Path (Resolve-BuildDirectory $destination) ([IO.Path]::GetFileName($OutputFile))
    if ($binary.FullName -ne $resolved) { Copy-Item -LiteralPath $binary.FullName -Destination $resolved -Force }
    Write-Output $OutputFile
} finally {
    Pop-Location
    $env:DOTNET_CLI_HOME = $oldHome
    $env:NUGET_PACKAGES = $oldPackages
}
