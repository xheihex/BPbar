param(
    [string]$OutputPath,
    [switch]$WinUI, # Retained for existing commands.
    [string]$DotNetPath
)

$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path -Parent $PSScriptRoot
if (-not $OutputPath) {
    $OutputPath = if ($WinUI) { 'app\BPbar-WinUI.exe' } else { 'app\BPbar.exe' }
}
$outputFile = if ([IO.Path]::IsPathRooted($OutputPath)) { $OutputPath } else { Join-Path $projectRoot $OutputPath }
$publisher = if ($WinUI) { 'Publish-WinUI.ps1' } else { 'Publish-Portable.ps1' }
& (Join-Path $PSScriptRoot $publisher) -OutputFile $outputFile -DotNetPath $DotNetPath
