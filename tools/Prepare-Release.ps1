param([switch]$Force, [switch]$Offline)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
$projectRoot = [IO.Path]::GetFullPath((Split-Path -Parent $PSScriptRoot))
$outputDirectory = Join-Path $projectRoot 'dist'
$outputPath = Join-Path $outputDirectory 'Host_Module-windows-x64.zip'
if ((Test-Path -LiteralPath $outputPath) -and -not $Force) { throw 'Portable ZIP exists. Use -Force to replace the generated package.' }
$files = New-Object 'System.Collections.Generic.SortedDictionary[string,byte[]]' ([StringComparer]::Ordinal)
function AddReleaseBytes([string]$relative, [byte[]]$bytes) {
    if ($relative.StartsWith('/') -or $relative.Contains('..') -or $relative.Contains(':')) { throw 'Unsafe ZIP entry' }
    $files.Add($relative,$bytes)
}
function AddReleaseFile([string]$relative, [string]$path) {
    if (-not (Test-Path -LiteralPath $path -PathType Leaf)) { throw ('Required package input missing: ' + $relative + '. Build the application and native bridge first.') }
    if ((Get-Item -LiteralPath $path).Attributes.HasFlag([IO.FileAttributes]::ReparsePoint)) { throw ('Reparse input: ' + $relative) }
    AddReleaseBytes $relative ([IO.File]::ReadAllBytes($path))
}
foreach ($relative in @('MotorHost.exe','MotorHost.exe.config','Start.cmd','tools/DSLogicBridge.exe','THIRD_PARTY_NOTICES.md','native/REFERENCE.md','native/Cargo.lock','docs/TIMER_CNT-TimeAxis.md','docs/DEVELOPMENT.md','docs/SDK.md','docs/QUICKSTART.md','docs/PROTOCOL.md','docs/BUILD.md','CONTRIBUTING.md')) {
    AddReleaseFile $relative (Join-Path $projectRoot $relative)
}
$vendorDll = Join-Path $projectRoot 'ControlCANFD.dll'
if (Test-Path -LiteralPath $vendorDll -PathType Leaf) {
    AddReleaseFile 'ControlCANFD.dll' $vendorDll
    $sha = [Security.Cryptography.SHA256]::Create()
    try { $digest = [BitConverter]::ToString($sha.ComputeHash($files['ControlCANFD.dll'])).Replace('-','') }
    finally { $sha.Dispose() }
    if ($digest -ne '990276C7B922B6B40B16C264D198A2035DD5715309F40472760CBA8B64CFCF18') {
        throw 'Unexpected ControlCANFD.dll. Verify the x64 vendor file before packaging.'
    }
} else { Write-Warning 'Packaging without the optional ControlCANFD.dll' }
foreach ($image in Get-ChildItem -LiteralPath (Join-Path $projectRoot 'docs/images') -File | Where-Object { $_.Extension -in '.png','.jpg' }) {
    AddReleaseFile ('docs/images/' + $image.Name) $image.FullName
}
$quickstart = [IO.File]::ReadAllText((Join-Path $projectRoot 'docs/QUICKSTART.md')).Replace('(SDK.md)','(docs/SDK.md)').Replace('(DEVELOPMENT.md)','(docs/DEVELOPMENT.md)').Replace('(images/','(docs/images/').Replace('(TIMER_CNT-TimeAxis.md)','(docs/TIMER_CNT-TimeAxis.md)').Replace('(../THIRD_PARTY_NOTICES.md)','(THIRD_PARTY_NOTICES.md)')
AddReleaseBytes 'README.md' ([Text.UTF8Encoding]::new($true).GetBytes($quickstart))
if (Get-Command pwsh -ErrorAction SilentlyContinue) {
    $htmlPath = Join-Path $outputDirectory 'Guide.html'
    & pwsh -NoProfile -File (Join-Path $PSScriptRoot 'Build-Guide.ps1') -OutputPath $htmlPath
    if ($LASTEXITCODE -ne 0) { throw 'HTML guide generation failed' }
    AddReleaseFile 'Guide.html' $htmlPath
}
foreach ($name in @('LICENSE','LICENSE.md','LICENSE.txt','COPYING','NOTICE')) { if (Test-Path -LiteralPath (Join-Path $projectRoot $name)) { AddReleaseFile $name (Join-Path $projectRoot $name) } }
. (Join-Path $PSScriptRoot 'Build-Common.ps1')
$cargoPath=Find-HostRustTool 'cargo'
$metadataArguments = @('metadata','--locked','--format-version','1','--filter-platform','x86_64-pc-windows-msvc','--manifest-path',(Join-Path $projectRoot 'native/Cargo.toml'))
if ($Offline) { $metadataArguments += '--offline' }
$metadataText = & $cargoPath @metadataArguments
if ($LASTEXITCODE -ne 0) { throw 'Dependency metadata unavailable. Run tools/BuildNative.ps1 to restore/build the locked dependencies first.' }
$metadata = ($metadataText -join "`n") | ConvertFrom-Json
$rootPackage = @($metadata.packages | Where-Object name -eq 'dslogic-bridge')[0]
if ($null -eq $rootPackage) { throw 'Bridge package missing from metadata' }
$nodes = @{}; foreach ($node in $metadata.resolve.nodes) { $nodes[$node.id] = $node }
$seen = New-Object 'System.Collections.Generic.HashSet[string]'
$queue = New-Object 'System.Collections.Generic.Queue[string]'; $queue.Enqueue($rootPackage.id)
while ($queue.Count) {
    $id = $queue.Dequeue(); if (-not $seen.Add($id)) { continue }
    foreach ($dependency in $nodes[$id].deps) { $queue.Enqueue($dependency.pkg) }
}
$dependencies = New-Object 'System.Collections.Generic.List[object]'
foreach ($package in $metadata.packages | Where-Object { $seen.Contains($_.id) -and $_.source } | Sort-Object name,version) {
    $directory = Split-Path -Parent $package.manifest_path
    $licenseFiles = @(Get-ChildItem -LiteralPath $directory -File | Where-Object { $_.Name -match '^(LICENSE|COPYING|NOTICE)' })
    if ($package.license_file) { $licenseFiles += Get-Item -LiteralPath (Join-Path $directory $package.license_file) }
    $licenseFiles = @($licenseFiles | Sort-Object FullName -Unique)
    if ($licenseFiles.Count -eq 0) { throw ('License text missing for ' + $package.name + ' ' + $package.version) }
    $paths = @()
    foreach ($licenseFile in $licenseFiles) {
        $relative = 'third-party/' + $package.name + '-' + $package.version + '/' + $licenseFile.Name
        AddReleaseFile $relative $licenseFile.FullName; $paths += $relative
    }
    $dependencies.Add([pscustomobject]@{ Name=$package.name; Version=$package.version; License=$package.license; Repository=$package.repository; LicenseFiles=$paths })
}
AddReleaseBytes 'DEPENDENCIES.json' ([Text.UTF8Encoding]::new($true).GetBytes(($dependencies | ConvertTo-Json -Depth 5)))
$manifest = New-Object 'System.Collections.Generic.List[object]'
foreach ($relative in $files.Keys) {
    $sha = [Security.Cryptography.SHA256]::Create()
    try { $hash = [BitConverter]::ToString($sha.ComputeHash($files[$relative])).Replace('-','') } finally { $sha.Dispose() }
    $manifest.Add([pscustomobject]@{ Path=$relative; Length=$files[$relative].LongLength; Sha256=$hash })
}
AddReleaseBytes 'MANIFEST.json' ([Text.UTF8Encoding]::new($true).GetBytes(($manifest | ConvertTo-Json -Depth 4)))
New-Item -ItemType Directory -Path $outputDirectory -Force | Out-Null
$partial = Join-Path $outputDirectory ('Host_Module-windows-x64.' + [Guid]::NewGuid().ToString('N') + '.partial')
try {
    $zip = [IO.Compression.ZipFile]::Open($partial,[IO.Compression.ZipArchiveMode]::Create)
    try {
        foreach ($relative in $files.Keys) {
            $entry = $zip.CreateEntry($relative,[IO.Compression.CompressionLevel]::Optimal); $stream = $entry.Open()
            try { $stream.Write($files[$relative],0,$files[$relative].Length) } finally { $stream.Dispose() }
        }
    } finally { $zip.Dispose() }
    $zip = [IO.Compression.ZipFile]::OpenRead($partial)
    try {
        foreach ($item in $manifest) {
            $entry = $zip.GetEntry($item.Path); if ($null -eq $entry -or $entry.Length -ne $item.Length) { throw ('ZIP length mismatch: ' + $item.Path) }
            $stream = $entry.Open(); $sha = [Security.Cryptography.SHA256]::Create()
            try { $hash = [BitConverter]::ToString($sha.ComputeHash($stream)).Replace('-','') } finally { $stream.Dispose(); $sha.Dispose() }
            if ($hash -ne $item.Sha256) { throw ('ZIP hash mismatch: ' + $item.Path) }
        }
    } finally { $zip.Dispose() }
    if (Test-Path -LiteralPath $outputPath) { [IO.File]::Replace($partial,$outputPath,[System.Management.Automation.Language.NullString]::Value) } else { [IO.File]::Move($partial,$outputPath) }
} finally { if (Test-Path -LiteralPath $partial) { Remove-Item -LiteralPath $partial -Force } }
$hash = Get-HostFileSHA256 $outputPath
($hash + '  Host_Module-windows-x64.zip') | Set-Content -LiteralPath (Join-Path $outputDirectory 'Host_Module-windows-x64.sha256') -Encoding ASCII
$checksums = @(); foreach ($name in @('Host_Module-source.zip','Host_Module-windows-x64.zip')) { $path=Join-Path $outputDirectory $name; if(Test-Path -LiteralPath $path) { $checksums += ((Get-HostFileSHA256 $path) + '  ' + $name) } }
$checksums | Set-Content -LiteralPath (Join-Path $outputDirectory 'SHA256SUMS.txt') -Encoding ASCII
Write-Output ('Portable package: ' + $outputPath)
Write-Output ('Files: ' + $files.Count + '; dependency notices: ' + $dependencies.Count + '; bytes: ' + (Get-Item -LiteralPath $outputPath).Length)
Write-Output ('SHA256: ' + $hash)
