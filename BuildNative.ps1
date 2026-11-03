param([switch]$Test,[switch]$Offline)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'tools\Build-Common.ps1')
$rust=Get-HostRustEnvironment
$manifest=Join-Path $PSScriptRoot 'native\Cargo.toml'
$targetDirectory=Join-Path $PSScriptRoot 'native\target'
$bridgePath=Join-Path $PSScriptRoot 'tools\DSLogicBridge.exe'
Assert-HostWritableOutput $bridgePath
$common=@('--locked','--manifest-path',$manifest,'--target',$rust.Target,'--target-dir',$targetDirectory)
if ($Offline) { $common += '--offline' }
if ($Test) { Invoke-HostBuildProcess $rust.Cargo (@('test')+$common) $PSScriptRoot 'Rust tests' }
Invoke-HostBuildProcess $rust.Cargo (@('build','--release','-p','dslogic-bridge')+$common) $PSScriptRoot 'Rust bridge build'
$bridgeOutput = Join-Path $PSScriptRoot 'tools'
New-Item -ItemType Directory -Path $bridgeOutput -Force | Out-Null
Copy-Item -LiteralPath (Join-Path $targetDirectory ($rust.Target+'\release\dslogic-bridge.exe')) -Destination $bridgePath -Force
Write-Output "Built: $(Join-Path $bridgeOutput 'DSLogicBridge.exe')"
