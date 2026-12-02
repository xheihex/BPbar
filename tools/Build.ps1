param(
    [string]$OutputPath,
    [switch]$WinUI, # Retained for existing commands.
    [string]$DotNetPath
)

$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path -Parent $PSScriptRoot
if (-not $OutputPath) { $OutputPath = 'app\BPbar-WinUI.exe' }
$outputFile = if ([IO.Path]::IsPathRooted($OutputPath)) { $OutputPath } else { Join-Path $projectRoot $OutputPath }
& (Join-Path $PSScriptRoot 'Publish-WinUI.ps1') -OutputFile $outputFile -DotNetPath $DotNetPath
