# SPDX-License-Identifier: MIT
param([Parameter(Mandatory)][string]$OutputPath, [string]$DotNetPath)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'Resolve-BuildDirectory.ps1')
$projectRoot = Resolve-BuildDirectory (Split-Path -Parent $PSScriptRoot)
$outputFile = if ([IO.Path]::IsPathRooted($OutputPath)) { $OutputPath } else { Join-Path $projectRoot $OutputPath }
if ([IO.Path]::GetExtension($outputFile) -ne '.exe') { throw 'Choose an .exe output path.' }
$sdk = if ($DotNetPath) { (Get-Item -LiteralPath $DotNetPath).FullName } else { (Get-Command dotnet.exe -ErrorAction Stop).Source }

$aotWork = Join-Path $projectRoot 'intermediates\winui-native-aot'
# Only package files from this publish. Settings and diagnostic records from earlier runs are private.
$work = Join-Path $aotWork ('single-exe\build-' + [Guid]::NewGuid().ToString('N'))
$payload = Join-Path $work 'payload'
$archive = Join-Path $work 'payload.zip'
$launcher = Join-Path $work 'launcher'
$priorCliHome = $env:DOTNET_CLI_HOME
$priorPackages = $env:NUGET_PACKAGES
Push-Location -LiteralPath $projectRoot
try {
    if (-not $priorCliHome) { $env:DOTNET_CLI_HOME = Join-Path $aotWork 'dotnet-home' }
    if (-not $priorPackages) { $env:NUGET_PACKAGES = Join-Path $aotWork 'packages' }
    $common = @('-c', 'Release', '-r', 'win-x64', '-p:RestoreLockedMode=true', '--nologo')
    & $sdk publish src/BPbar.WinUI/BPbar.WinUI.csproj @common -p:Platform=x64 -p:PublishAot=true "-p:BuildWorkDirectory=$work/winui/" -o $payload
    if ($LASTEXITCODE -ne 0) { throw "WinUI Native AOT publish failed: $LASTEXITCODE" }
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    [IO.Compression.ZipFile]::CreateFromDirectory($payload, $archive)

    & $sdk publish src/BPbar.Launcher/BPbar.Launcher.csproj @common "-p:BPbarPayloadArchive=$archive" `
        "-p:BaseIntermediateOutputPath=$work/launcher-obj/" "-p:BaseOutputPath=$work/launcher-bin/" -o $launcher
    if ($LASTEXITCODE -ne 0) { throw "Native AOT launcher publish failed: $LASTEXITCODE" }

    $destination = New-Item -ItemType Directory -Force -Path (Split-Path -Parent $outputFile)
    $temporary = Join-Path $destination.FullName ([Guid]::NewGuid().ToString('N') + '.tmp')
    try {
        Copy-Item -LiteralPath (Join-Path $launcher 'BPbar-WinUI-NativeAOT.exe') -Destination $temporary
        if ([IO.File]::Exists($outputFile)) { [IO.File]::Replace($temporary, $outputFile, [NullString]::Value) }
        else { [IO.File]::Move($temporary, $outputFile) }
    } finally { [IO.File]::Delete($temporary) }
    Write-Output $outputFile
} finally {
    $env:DOTNET_CLI_HOME = $priorCliHome
    $env:NUGET_PACKAGES = $priorPackages
    Pop-Location
}
