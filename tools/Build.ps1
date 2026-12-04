param(
    [string]$OutputPath,
    [switch]$WinUI, # Retained for existing commands.
    [string]$DotNetPath,
    [switch]$NativeAotSingleFile
)

$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path -Parent $PSScriptRoot
if ($NativeAotSingleFile) {
    if (-not $OutputPath) { $OutputPath = 'app\BPbar-WinUI-NativeAOT.exe' }
    & (Join-Path $PSScriptRoot 'Publish-AotSingleFile.ps1') -OutputPath $OutputPath -DotNetPath $DotNetPath
    return
}
if (-not $OutputPath) { $OutputPath = 'app\BPbar-WinUI.exe' }
$outputFile = if ([IO.Path]::IsPathRooted($OutputPath)) { $OutputPath } else { Join-Path $projectRoot $OutputPath }
& (Join-Path $PSScriptRoot 'Publish-WinUI.ps1') -OutputFile $outputFile -DotNetPath $DotNetPath
