param([switch]$Test, [switch]$BuildNative, [switch]$Offline)
$ErrorActionPreference = 'Stop'
$hostRoot = $PSScriptRoot
. (Join-Path $hostRoot 'tools\Build-Common.ps1')
$compiler=Get-HostCSharpCompiler
Assert-HostWritableOutput (Join-Path $hostRoot 'MotorHost.exe')
if ($BuildNative) { & (Join-Path $hostRoot 'BuildNative.ps1') -Test:$Test -Offline:$Offline }
$sourceFiles = @(Get-ChildItem -LiteralPath (Join-Path $hostRoot 'src') -Filter '*.cs' -Recurse | ForEach-Object { $_.FullName })
$options = @('/nologo','/codepage:65001','/langversion:5','/warn:4','/warnaserror+','/optimize+','/platform:x64',
    '/reference:System.dll','/reference:System.Core.dll','/reference:System.Drawing.dll','/reference:System.Windows.Forms.dll','/reference:System.IO.Compression.dll','/reference:System.IO.Compression.FileSystem.dll')
$exePath = Join-Path $hostRoot 'MotorHost.exe'
Invoke-HostBuildProcess $compiler ($options+@('/target:winexe','/main:MotorHost.Program',('/win32manifest:' + (Join-Path $hostRoot 'app.manifest')),('/out:' + $exePath))+$sourceFiles) $hostRoot 'C# application build'
Write-Output "Built: $exePath"
if ($Test) {
    $testDirectory = Join-Path $hostRoot 'tests'
    $testExe = Join-Path $testDirectory 'HostTests.exe'
    Invoke-HostBuildProcess $compiler ($options+@('/target:exe','/main:HostTests',('/out:' + $testExe))+$sourceFiles+@((Join-Path $testDirectory 'Tests.cs'),(Join-Path $testDirectory 'LoggingTests.cs'))) $hostRoot 'CAN test build'
    Invoke-HostBuildProcess $testExe @() $hostRoot 'CAN offline tests'
    $usartTests = Join-Path $testDirectory 'UsartTests.exe'
    $usartTestSources=@('USART\Tests.cs','USART\DslogicTests.cs','USART\DynamicChannelTests.cs','USART\ScopePlotTests.cs','USART\TimerTimeTests.cs','LoggingTests.cs') | ForEach-Object { Join-Path $testDirectory $_ }
    Invoke-HostBuildProcess $compiler ($options+@('/target:exe','/main:HostTests',('/out:' + $usartTests))+$sourceFiles+$usartTestSources) $hostRoot 'USART test build'
    Invoke-HostBuildProcess $usartTests @() $hostRoot 'USART offline tests'

}
