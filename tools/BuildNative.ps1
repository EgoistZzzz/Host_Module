param([switch]$Test,[switch]$Offline)
$ErrorActionPreference = 'Stop'
$projectRoot=Split-Path -Parent $PSScriptRoot
. (Join-Path $projectRoot 'tools\Build-Common.ps1')
$rust=Get-HostRustEnvironment
$manifest=Join-Path $projectRoot 'native\Cargo.toml'
$targetDirectory=Join-Path $projectRoot 'native\target'
$bridgePath=Join-Path $projectRoot 'tools\DSLogicBridge.exe'
Assert-HostWritableOutput $bridgePath
$common=@('--locked','--manifest-path',$manifest,'--target',$rust.Target,'--target-dir',$targetDirectory)
if ($Offline) { $common += '--offline' }
if ($Test) { Invoke-HostBuildProcess $rust.Cargo (@('test')+$common) $projectRoot 'Rust tests' }
Invoke-HostBuildProcess $rust.Cargo (@('build','--release','-p','dslogic-bridge')+$common) $projectRoot 'Rust bridge build'
$bridgeOutput = Join-Path $projectRoot 'tools'
New-Item -ItemType Directory -Path $bridgeOutput -Force | Out-Null
Copy-Item -LiteralPath (Join-Path $targetDirectory ($rust.Target+'\release\dslogic-bridge.exe')) -Destination $bridgePath -Force
Write-Output "Built: $(Join-Path $bridgeOutput 'DSLogicBridge.exe')"
