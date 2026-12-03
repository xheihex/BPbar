# SPDX-License-Identifier: MIT
param(
    [Parameter(Mandatory)][string]$OutputFile,
    [string]$DotNetPath,
    [switch]$TestSuite
)

$ErrorActionPreference = 'Stop'
if ([IO.Path]::GetExtension($OutputFile) -ne '.exe') {
    throw 'Choose an .exe output path.'
}

. (Join-Path $PSScriptRoot 'Resolve-BuildDirectory.ps1')
$projectRoot = Resolve-BuildDirectory (Split-Path -Parent $PSScriptRoot)
$work = Join-Path $projectRoot 'intermediates\portable-single-exe'
$build = if ($TestSuite) { Join-Path $work 'ui-tests' } else { $work }
$publish = Join-Path $build 'publish'
$project = Join-Path $projectRoot 'src\BPbar.Portable\BPbar.Portable.csproj'
$sdk = if ($DotNetPath) { (Get-Item -LiteralPath $DotNetPath).FullName } else { (Get-Command dotnet.exe -ErrorAction Stop).Source }

$priorCliHome = $env:DOTNET_CLI_HOME
$priorPackages = $env:NUGET_PACKAGES
$priorDevCertificate = $env:DOTNET_GENERATE_ASPNET_CERTIFICATE
try {
    if (-not $priorCliHome) { $env:DOTNET_CLI_HOME = Join-Path $work 'dotnet-home' }
    if (-not $priorPackages) { $env:NUGET_PACKAGES = Join-Path $work 'packages' }
    $env:DOTNET_GENERATE_ASPNET_CERTIFICATE = 'false'
    Push-Location -LiteralPath $projectRoot
    try {
        $arguments = @('publish', $project, '-c', 'Release', '--nologo', '-o', $publish,
            "-p:BaseIntermediateOutputPath=$build/obj/", "-p:BaseOutputPath=$build/bin/")
        if ($TestSuite) { $arguments += '-p:BPbarPortableUiTests=true' }
        & $sdk @arguments
        if ($LASTEXITCODE -ne 0) { throw "BPbar Native AOT publish failed: $LASTEXITCODE" }
    } finally {
        Pop-Location
    }

    $binary = Join-Path $publish 'BPbar.exe'
    if (-not (Test-Path -LiteralPath $binary -PathType Leaf)) { throw 'Native AOT publish did not produce BPbar.exe.' }
    $destination = Split-Path -Parent $OutputFile
    New-Item -ItemType Directory -Path $destination -Force | Out-Null
    $physicalOutput = Join-Path (Resolve-BuildDirectory $destination) ([IO.Path]::GetFileName($OutputFile))
    if ($binary -ne $physicalOutput) {
        Copy-Item -LiteralPath $binary -Destination $physicalOutput -Force
    }
    Write-Output $OutputFile
} finally {
    $env:DOTNET_CLI_HOME = $priorCliHome
    $env:NUGET_PACKAGES = $priorPackages
    $env:DOTNET_GENERATE_ASPNET_CERTIFICATE = $priorDevCertificate
}
