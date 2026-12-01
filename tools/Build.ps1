param(
    [string]$OutputPath,
    [switch]$WinUI,
    [string]$DotNetPath
)

$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path -Parent $PSScriptRoot
if (-not $OutputPath) {
    $OutputPath = if ($WinUI) { 'app\BPbar-WinUI.exe' } else { 'app\BPbar.exe' }
}
$outputFile = if ([IO.Path]::IsPathRooted($OutputPath)) { $OutputPath } else { Join-Path $projectRoot $OutputPath }

if ($WinUI) {
    & (Join-Path $PSScriptRoot 'Publish-WinUI.ps1') -OutputFile $outputFile -DotNetPath $DotNetPath
    return
}

$compilerPath = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $compilerPath)) { throw '.NET Framework C# compiler not found.' }
New-Item -ItemType Directory -Path (Split-Path -Parent $outputFile) -Force | Out-Null
$sourceDirectories = (Join-Path $projectRoot 'src\BPbar.Core'), (Join-Path $projectRoot 'src\BPbar')
$sources = @(Get-ChildItem -LiteralPath $sourceDirectories -Filter '*.cs' -File | ForEach-Object FullName)
$wpfDirectory = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\WPF'
$references = @('System.Windows.Forms.dll','System.Drawing.dll','System.Web.Extensions.dll','System.Xaml.dll', (Join-Path $wpfDirectory 'WindowsBase.dll'), (Join-Path $wpfDirectory 'PresentationCore.dll'), (Join-Path $wpfDirectory 'PresentationFramework.dll')) | ForEach-Object { '/r:' + $_ }
$resource = Join-Path $projectRoot 'src\BPbar\Ui\Theme.xaml'
$viewResources = @(Get-ChildItem -LiteralPath (Join-Path $projectRoot 'src\BPbar\Views') -Filter '*.xaml' | ForEach-Object { '/resource:' + $_.FullName + ',BPbar.Views.' + $_.Name })
$manifest = Join-Path $projectRoot 'src\BPbar\app.manifest'
$arguments = @('/nologo','/target:winexe','/platform:x64','/optimize+','/utf8output',('/out:' + $outputFile),('/win32manifest:' + $manifest),('/resource:' + $resource + ',BPbar.UiTheme.xaml')) + $viewResources + $references + $sources
& $compilerPath @arguments
if ($LASTEXITCODE -ne 0) { throw "Build failed: $LASTEXITCODE" }
Write-Output $outputFile
