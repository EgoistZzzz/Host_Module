param([switch]$Test, [switch]$BuildNative, [switch]$Offline)
$ErrorActionPreference = 'Stop'
$hostRoot = Split-Path -Parent $PSScriptRoot
. (Join-Path $hostRoot 'tools\Build-Common.ps1')
$compiler=Get-HostCSharpCompiler
Assert-HostWritableOutput (Join-Path $hostRoot 'MotorHost.exe')
if ($BuildNative) { & (Join-Path $PSScriptRoot 'BuildNative.ps1') -Test:$Test -Offline:$Offline }
$sourceFiles = @(Get-ChildItem -LiteralPath (Join-Path $hostRoot 'src') -Filter '*.cs' -Recurse | ForEach-Object { $_.FullName })
$options = @('/nologo','/codepage:65001','/langversion:5','/warn:4','/warnaserror+','/optimize+','/platform:x64',
    '/reference:System.dll','/reference:System.Core.dll','/reference:System.Drawing.dll','/reference:System.Windows.Forms.dll','/reference:System.IO.Compression.dll','/reference:System.IO.Compression.FileSystem.dll')
$options += @('/win32icon:' + (Join-Path $hostRoot 'src\Assets\Torque.ico'))
foreach ($art in 'CanWaiting.png','UsartEmpty.png','Torque.ico') {
    $options += @('/resource:' + (Join-Path $hostRoot "src\Assets\$art") + ",MotorHost.$art")
}
$exePath = Join-Path $hostRoot 'MotorHost.exe'
Invoke-HostBuildProcess $compiler ($options+@('/target:winexe','/main:MotorHost.Program',('/win32manifest:' + (Join-Path $hostRoot 'app.manifest')),('/out:' + $exePath))+$sourceFiles) $hostRoot 'C# application build'
Write-Output "Built: $exePath"
if ($Test) {
    $testDirectory = Join-Path $hostRoot 'tests'
    $uiRunner = Join-Path $hostRoot 'HostUiTests.exe'
    Copy-Item -LiteralPath "$exePath.config" -Destination "$uiRunner.config" -Force
    $uiTests = @(Get-ChildItem -LiteralPath (Join-Path $testDirectory 'UI') -Filter '*.cs' | ForEach-Object { $_.FullName })
    Invoke-HostBuildProcess $compiler ($options+@('/target:winexe','/main:MotorHost.UiTests',('/win32manifest:' + (Join-Path $hostRoot 'app.manifest')),('/out:' + $uiRunner))+$sourceFiles+$uiTests) $hostRoot 'UI test build'

    $sharedTests = Join-Path $testDirectory 'LoggingTests.cs'
    foreach ($suite in @('CAN', 'USART')) {
        $outputName = if ($suite -eq 'CAN') { 'HostTests.exe' } else { 'UsartTests.exe' }
        $testExe = Join-Path $testDirectory $outputName
        $suiteSources = @(Get-ChildItem -LiteralPath (Join-Path $testDirectory $suite) -Filter '*.cs' -File | ForEach-Object { $_.FullName })
        $testOptions = @('/target:exe', '/main:HostTests', ('/out:' + $testExe))
        Invoke-HostBuildProcess $compiler ($options + $testOptions + $sourceFiles + $suiteSources + $sharedTests) $hostRoot "$suite test build"
        Invoke-HostBuildProcess $testExe @() $hostRoot "$suite offline tests"
    }
}
