param([switch]$Force)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'Build-Common.ps1')
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
$projectRoot = [IO.Path]::GetFullPath((Split-Path -Parent $PSScriptRoot))
$destination = Join-Path $projectRoot 'dist'
$archivePath = Join-Path $destination 'Host_Module-source.zip'
if ((Test-Path -LiteralPath $archivePath) -and -not $Force) { throw 'Source ZIP exists. Use -Force to replace the generated package.' }
$paths = New-Object 'System.Collections.Generic.SortedSet[string]' ([StringComparer]::Ordinal)
foreach ($name in @('.gitignore','.gitattributes','.editorconfig','README.md','CONTRIBUTING.md','THIRD_PARTY_NOTICES.md','AGENTS.md','PROJECT_MEMORY.md','tools/Build.ps1','tools/BuildAll.ps1','tools/BuildNative.ps1','Build.cmd','Start.cmd','app.manifest','MotorHost.exe.config')) {
    if (-not (Test-Path -LiteralPath (Join-Path $projectRoot $name))) { throw ('Required input missing: ' + $name) }; $null = $paths.Add($name)
}
foreach ($name in @('LICENSE','LICENSE.md','LICENSE.txt','COPYING','NOTICE')) { if (Test-Path -LiteralPath (Join-Path $projectRoot $name)) { $null = $paths.Add($name) } }
$rules = @{
    'src' = '\.cs$|^src/Assets/(Torque\.ico|CanWaiting\.png|UsartEmpty\.png)$'
    '.github' = '\.(yml|yaml|md)$'
    'native' = '(^|/)(Cargo\.toml|Cargo\.lock|REFERENCE\.md|LICENSE[^/]*|COPYING[^/]*)$|\.rs$'
    'tests' = '(^tests/[^/]+\.(cs|py)$)|(^tests/(CAN|USART|UI)/[^/]+\.cs$)|(^tests/data/[^/]+$)'
    'docs' = '^docs/([^/]+\.md|images/[^/]+\.(png|jpg))$'
    'tools' = '^tools/[^/]+\.ps1$'
}
foreach ($folder in $rules.Keys) {
    foreach ($file in Get-ChildItem -LiteralPath (Join-Path $projectRoot $folder) -Recurse -File -Force) {
        $relative = $file.FullName.Substring($projectRoot.Length + 1).Replace('\','/')
        if ($relative -match '(^|/)(target|results|logs|\.git)(/|$)') { continue }
        if ($relative -match $rules[$folder]) {
            if ($file.Attributes.HasFlag([IO.FileAttributes]::ReparsePoint)) { throw ('Reparse input is not supported: ' + $relative) }
            $null = $paths.Add($relative)
        }
    }
}
New-Item -ItemType Directory -Path $destination -Force | Out-Null
$partial = Join-Path $destination ('Host_Module-source.' + [Guid]::NewGuid().ToString('N') + '.partial')
$manifest = New-Object 'System.Collections.Generic.List[object]'
try {
$zip = [IO.Compression.ZipFile]::Open($partial, [IO.Compression.ZipArchiveMode]::Create)
try {
    foreach ($relative in $paths) {
        $bytes = [IO.File]::ReadAllBytes((Join-Path $projectRoot $relative)); $sha = [Security.Cryptography.SHA256]::Create()
        try { $hash = [BitConverter]::ToString($sha.ComputeHash($bytes)).Replace('-','') } finally { $sha.Dispose() }
        $manifest.Add([pscustomobject]@{ Path = $relative; Length = $bytes.LongLength; Sha256 = $hash })
        $entry = $zip.CreateEntry($relative, [IO.Compression.CompressionLevel]::Optimal); $stream = $entry.Open()
        try { $stream.Write($bytes,0,$bytes.Length) } finally { $stream.Dispose() }
    }
    $entry = $zip.CreateEntry('SOURCE-MANIFEST.json'); $writer = New-Object IO.StreamWriter($entry.Open(), ([Text.UTF8Encoding]::new($true)))
    try { $writer.Write(($manifest | ConvertTo-Json -Depth 4)) } finally { $writer.Dispose() }
} finally { $zip.Dispose() }
$zip = [IO.Compression.ZipFile]::OpenRead($partial)
try {
    foreach ($item in $manifest) {
        $entry = $zip.GetEntry($item.Path); if ($null -eq $entry -or $entry.Length -ne $item.Length) { throw ('ZIP length mismatch: ' + $item.Path) }
        $stream = $entry.Open(); $sha = [Security.Cryptography.SHA256]::Create()
        try { $hash = [BitConverter]::ToString($sha.ComputeHash($stream)).Replace('-','') } finally { $stream.Dispose(); $sha.Dispose() }
        if ($hash -ne $item.Sha256) { throw ('ZIP checksum mismatch: ' + $item.Path) }
    }
} finally { $zip.Dispose() }
if (Test-Path -LiteralPath $archivePath) { [IO.File]::Replace($partial,$archivePath,[System.Management.Automation.Language.NullString]::Value) } else { [IO.File]::Move($partial,$archivePath) }
} finally {
    if (Test-Path -LiteralPath $partial) { Remove-Item -LiteralPath $partial -Force }
}
$manifest.Path | Set-Content -LiteralPath (Join-Path $destination 'Host_Module-source-files.txt') -Encoding UTF8
$hash = Get-HostFileSHA256 $archivePath
$checksums = @(); foreach ($name in @('Host_Module-source.zip','Host_Module-windows-x64.zip')) { $path=Join-Path $destination $name; if(Test-Path -LiteralPath $path) { $checksums += ((Get-HostFileSHA256 $path) + '  ' + $name) } }
$checksums | Set-Content -LiteralPath (Join-Path $destination 'SHA256SUMS.txt') -Encoding ASCII
Write-Output ('Source package: ' + $archivePath)
Write-Output ('Files: ' + $manifest.Count + '; bytes: ' + (Get-Item -LiteralPath $archivePath).Length)
Write-Output ('SHA256: ' + $hash)
