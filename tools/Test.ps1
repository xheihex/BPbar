# SPDX-License-Identifier: MIT
param([switch]$CoreOnly)

$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path -Parent $PSScriptRoot
$compilerPath = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $compilerPath)) { throw '.NET Framework C# compiler not found.' }
$coreSourceDirectory = Join-Path $projectRoot 'src\BPbar.Core'
$coreSources = @(Get-ChildItem -LiteralPath $coreSourceDirectory -Filter '*.cs' -File | ForEach-Object FullName)
$testDirectory = Join-Path $projectRoot 'intermediates\verification\protocol'
New-Item -ItemType Directory -Path $testDirectory -Force | Out-Null
$testExe = Join-Path $testDirectory 'EarbudBatteryProtocolTests.exe'
$arguments = @('/nologo','/target:exe','/platform:x64','/utf8output',('/out:' + $testExe),
    (Join-Path $coreSourceDirectory 'RfcommBatteryReader.cs'),
    (Join-Path $projectRoot 'tests\EarbudBatteryProtocolTests.cs'))
& $compilerPath @arguments
if ($LASTEXITCODE -ne 0) { throw "Test compilation failed: $LASTEXITCODE" }
& $testExe | Tee-Object -FilePath (Join-Path $testDirectory 'results.txt')
if ($LASTEXITCODE -ne 0) { throw "Protocol tests failed: $LASTEXITCODE" }

$coreDirectory = Join-Path $projectRoot 'intermediates\verification\core'
New-Item -ItemType Directory -Path $coreDirectory -Force | Out-Null
$coreExe = Join-Path $coreDirectory 'CoreTests.exe'
$arguments = @('/noconfig','/nologo','/target:exe','/platform:x64','/utf8output',('/out:' + $coreExe),
    '/r:System.dll','/r:System.Core.dll') + $coreSources + (Join-Path $projectRoot 'tests\CoreTests.cs')
& $compilerPath @arguments
if ($LASTEXITCODE -ne 0) { throw "Core test compilation failed: $LASTEXITCODE" }
& $coreExe | Tee-Object -FilePath (Join-Path $coreDirectory 'results.txt')
if ($LASTEXITCODE -ne 0) { throw "Core tests failed: $LASTEXITCODE" }
if ($CoreOnly) { return }

$displayDirectory = Join-Path $projectRoot 'intermediates\verification\display'
New-Item -ItemType Directory -Path $displayDirectory -Force | Out-Null
$displayExe = Join-Path $displayDirectory 'DisplayTests.exe'
$displaySources = @(Get-ChildItem -LiteralPath (Join-Path $projectRoot 'src\BPbar') -Filter '*.cs' | ForEach-Object FullName)
$wpfDirectory = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\WPF'
$references = @('System.Windows.Forms.dll','System.Drawing.dll','System.Web.Extensions.dll','System.Xaml.dll',(Join-Path $wpfDirectory 'WindowsBase.dll'),(Join-Path $wpfDirectory 'PresentationCore.dll'),(Join-Path $wpfDirectory 'PresentationFramework.dll')) | ForEach-Object { '/r:' + $_ }
$viewResources = @(Get-ChildItem -LiteralPath (Join-Path $projectRoot 'src\BPbar\Views') -Filter '*.xaml' | ForEach-Object { '/resource:' + $_.FullName + ',BPbar.Views.' + $_.Name })
$resource = Join-Path $projectRoot 'src\BPbar\Ui\Theme.xaml'
$arguments = @('/nologo','/target:exe','/main:DisplayTests','/platform:x64','/utf8output',('/out:' + $displayExe),('/resource:' + $resource + ',BPbar.UiTheme.xaml')) + $viewResources + $references + $coreSources + $displaySources + (Join-Path $projectRoot 'tests\DisplayTests.cs') + (Join-Path $projectRoot 'tests\WpfUiTests.cs')
& $compilerPath @arguments
if ($LASTEXITCODE -ne 0) { throw "Display test compilation failed: $LASTEXITCODE" }
& $displayExe $displayDirectory | Tee-Object -FilePath (Join-Path $displayDirectory 'results.txt')
if ($LASTEXITCODE -ne 0) { throw "Display tests failed: $LASTEXITCODE" }
