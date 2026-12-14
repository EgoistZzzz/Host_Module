param([switch]$Test,[switch]$Package,[switch]$Offline,[switch]$CsOnly)
$ErrorActionPreference='Stop'
$projectRoot=Split-Path -Parent $PSScriptRoot
. (Join-Path $projectRoot 'tools\Build-Common.ps1')
if ($Package -and $CsOnly) { throw '-Package requires the Rust bridge. Remove -CsOnly to create a complete portable package.' }
$logDirectory=Join-Path $projectRoot 'dist\build-logs'
New-Item -ItemType Directory -Path $logDirectory -Force | Out-Null
$stamp=[DateTime]::Now.ToString('yyyyMMdd_HHmmss_fff')+'_'+[Guid]::NewGuid().ToString('N').Substring(0,6)
$logPath=Join-Path $logDirectory ($stamp+'.log')
$reportPath=Join-Path $logDirectory ($stamp+'.json')
$transcript=$false; $completed=$false; $watch=[Diagnostics.Stopwatch]::StartNew()
try {
    $null=Start-Transcript -LiteralPath $logPath; $transcript=$true
    Write-Host 'Checking Windows / .NET / Rust build environment...'
    $null=Get-HostCSharpCompiler
    if (-not $CsOnly) { $rust=Get-HostRustEnvironment; Write-Host $rust.RustVersion; Write-Host $rust.CargoVersion }
    Assert-HostWritableOutput (Join-Path $projectRoot 'MotorHost.exe')
    if (-not $CsOnly) { Assert-HostWritableOutput (Join-Path $projectRoot 'tools\DSLogicBridge.exe') }
    Write-Host 'Building C# application...'
    & (Join-Path $PSScriptRoot 'Build.ps1') -Test:$Test
    if (-not $CsOnly) {
        Write-Host 'Building Rust DSLogic bridge...'
        & (Join-Path $PSScriptRoot 'BuildNative.ps1') -Test:$Test -Offline:$Offline
    }
    if ($Package) {
        Write-Host 'Preparing portable package and source package...'
        & (Join-Path $projectRoot 'tools\Prepare-Release.ps1') -Force -Offline:$Offline
        & (Join-Path $projectRoot 'tools\Prepare-GitHub.ps1') -Force
    }
    $completed=$true
    Write-Host ('BUILD PASS in '+$watch.Elapsed.TotalSeconds.ToString('F1')+' s')
    Write-Host ('Application: '+(Join-Path $projectRoot 'MotorHost.exe'))
    if (-not $CsOnly) { Write-Host ('Bridge: '+(Join-Path $projectRoot 'tools\DSLogicBridge.exe')) }
    if ($Package) { Write-Host ('Packages: '+(Join-Path $projectRoot 'dist')) }
} finally {
    $report=[ordered]@{ Completed=$completed; Test=[bool]$Test; Native=(-not $CsOnly); Package=[bool]$Package; Offline=[bool]$Offline; Seconds=$watch.Elapsed.TotalSeconds; HardwareOpened=$false }
    $report|ConvertTo-Json|Set-Content -LiteralPath $reportPath -Encoding UTF8
    if ($transcript) { $null=Stop-Transcript }
    Write-Host ('Build log: '+$logPath)
}
