param(
    [string]$ArchiveName = ('development-history-' + (Get-Date -Format 'yyyyMMdd-HHmmss')),
    [switch]$RemoveArchived
)
$ErrorActionPreference = 'Stop'
if ($PSVersionTable.PSEdition -eq 'Core') {
    # Use the same .NET Framework runtime as this Windows application.
    $arguments = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $PSCommandPath, '-ArchiveName', $ArchiveName)
    if ($RemoveArchived) { $arguments += '-RemoveArchived' }
    & powershell.exe @arguments
    if ($LASTEXITCODE -ne 0) { throw "History archive failed: $LASTEXITCODE" }
    return
}
$projectRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..')).TrimEnd('\')
if ($ArchiveName -notmatch '^[A-Za-z0-9_-]+$') { throw 'ArchiveName must be a simple file name.' }
$archiveRoot = Join-Path $projectRoot 'archive'
New-Item -ItemType Directory -Path $archiveRoot -Force | Out-Null
$archivePath = Join-Path $archiveRoot ($ArchiveName + '.zip')
$partialPath = $archivePath + '.partial'
if ((Test-Path -LiteralPath $archivePath) -or (Test-Path -LiteralPath $partialPath)) { throw 'Archive already exists; choose a new name.' }
$latestRoot = (Join-Path $projectRoot 'tests\results\latest').TrimEnd('\') + '\'
$sources = New-Object 'System.Collections.Generic.List[string]'
foreach ($relative in @('backup', 'tests\results', 'logs', 'tests\logs')) {
    $directory = Join-Path $projectRoot $relative
    if (!(Test-Path -LiteralPath $directory)) { continue }
    foreach ($file in Get-ChildItem -LiteralPath $directory -Recurse -File -Force) {
        if ($file.FullName.StartsWith($latestRoot, [StringComparison]::OrdinalIgnoreCase)) { continue }
        $sources.Add($file.FullName)
    }
}
foreach ($relative in @('tests\HostTests.exe', 'tests\UsartTests.exe')) {
    $file = Join-Path $projectRoot $relative
    if (Test-Path -LiteralPath $file) { $sources.Add($file) }
}
if ($sources.Count -eq 0) { throw 'No development history to archive.' }
# Validate every resolved path and its ancestors before any removal. Do not
# follow junctions/symlinks or operate outside this checkout.
foreach ($path in $sources) {
    $full = [IO.Path]::GetFullPath($path)
    if (!$full.StartsWith($projectRoot + '\', [StringComparison]::OrdinalIgnoreCase)) { throw "Outside project: $full" }
    $item = Get-Item -LiteralPath $full -Force
    while ($null -ne $item -and $item.FullName -ne $projectRoot) {
        if (($item.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) { throw "Reparse point is not supported: $($item.FullName)" }
        $item = Get-Item -LiteralPath ([IO.Path]::GetDirectoryName($item.FullName)) -Force
    }
}
Add-Type -AssemblyName System.IO.Compression
Add-Type -TypeDefinition @'
using System;
using System.IO;
using System.IO.Compression;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
public sealed class HistoryEntry {
    public string Path, Sha256;
    public long Length, LastWriteUtcTicks;
}
public sealed class HistoryRemoval {
    public int Removed;
    public long Bytes;
    public List<string> Retained = new List<string>();
}
public static class HostHistoryArchive {
    static string Hex(byte[] hash) { return BitConverter.ToString(hash).Replace("-", ""); }
    public static List<HistoryEntry> Create(string output, string root, string[] paths) {
        var records = new List<HistoryEntry>(); var buffer = new byte[131072];
        using (var file = new FileStream(output, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
        using (var zip = new ZipArchive(file, ZipArchiveMode.Create)) {
            foreach (string path in paths) {
                var info = new FileInfo(path);
                var record = new HistoryEntry { Path = path.Substring(root.Length + 1).Replace('\\', '/'),
                    Length = info.Length, LastWriteUtcTicks = info.LastWriteTimeUtc.Ticks };
                var entry = zip.CreateEntry(record.Path, CompressionLevel.Optimal);
                entry.LastWriteTime = new DateTimeOffset(info.LastWriteTimeUtc);
                using (var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var target = entry.Open())
                using (var sha = SHA256.Create()) {
                    long remaining = record.Length;
                    while (remaining > 0) {
                        int count = input.Read(buffer, 0, (int)Math.Min(buffer.Length, remaining));
                        if (count == 0) throw new IOException("File changed while archiving: " + record.Path);
                        target.Write(buffer, 0, count); sha.TransformBlock(buffer, 0, count, buffer, 0); remaining -= count;
                    }
                    sha.TransformFinalBlock(new byte[0], 0, 0); record.Sha256 = Hex(sha.Hash);
                }
                records.Add(record);
                if (records.Count % 500 == 0) Console.WriteLine("Archived " + records.Count + " files");
            }
        }
        return records;
    }
    public static void AddManifest(string archive, string manifest) {
        using (var file = new FileStream(archive, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        using (var zip = new ZipArchive(file, ZipArchiveMode.Update))
        using (var stream = zip.CreateEntry("MANIFEST.json", CompressionLevel.Optimal).Open()) {
            byte[] bytes = new UTF8Encoding(false).GetBytes(manifest); stream.Write(bytes, 0, bytes.Length);
        }
    }
    public static void Verify(string archive, List<HistoryEntry> records) {
        using (var file = File.OpenRead(archive))
        using (var zip = new ZipArchive(file, ZipArchiveMode.Read)) {
            if (zip.Entries.Count != records.Count + 1) throw new IOException("Unexpected archive entry count");
            int count = 0;
            foreach (var record in records) {
                var entry = zip.GetEntry(record.Path);
                if (entry == null || entry.Length != record.Length) throw new IOException("Missing archive entry: " + record.Path);
                using (var input = entry.Open()) using (var sha = SHA256.Create())
                    if (Hex(sha.ComputeHash(input)) != record.Sha256) throw new IOException("Archive hash mismatch: " + record.Path);
                if (++count % 500 == 0) Console.WriteLine("Verified " + count + " files");
            }
        }
    }
    public static HistoryRemoval Remove(string root, List<HistoryEntry> records) {
        var result = new HistoryRemoval(); string prefix = root.TrimEnd('\\') + "\\";
        foreach (var record in records) {
            string path = System.IO.Path.GetFullPath(System.IO.Path.Combine(root, record.Path.Replace('/', '\\')));
            if (!path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) throw new IOException("Unsafe removal path");
            try {
                var info = new FileInfo(path);
                if (!info.Exists || info.Length != record.Length || info.LastWriteTimeUtc.Ticks != record.LastWriteUtcTicks) {
                    result.Retained.Add(record.Path); continue;
                }
                // Deny writers while rechecking; open/changed logs are retained.
                // Delete is allowed for this handle so removal happens under the lock.
                using (var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
                using (var sha = SHA256.Create()) {
                    if (Hex(sha.ComputeHash(input)) != record.Sha256) { result.Retained.Add(record.Path); continue; }
                    File.Delete(path);
                }
                result.Removed++; result.Bytes += record.Length;
            } catch (IOException) { result.Retained.Add(record.Path); }
              catch (UnauthorizedAccessException) { result.Retained.Add(record.Path); }
        }
        return result;
    }
}
'@ -ReferencedAssemblies System.IO.Compression
$records = [HostHistoryArchive]::Create($partialPath, $projectRoot, $sources.ToArray())
$manifest = [ordered]@{ Project = $projectRoot; Created = [DateTimeOffset]::Now.ToString('o'); Entries = $records }
[HostHistoryArchive]::AddManifest($partialPath, ($manifest | ConvertTo-Json -Depth 5 -Compress))
[HostHistoryArchive]::Verify($partialPath, $records)
Move-Item -LiteralPath $partialPath -Destination $archivePath
$removal = $null
if ($RemoveArchived) {
    $removal = [HostHistoryArchive]::Remove($projectRoot, $records)
    # Only remove verified, now-empty development directories; new files and
    # active logs remain in place. All paths came from the checked roots above.
    foreach ($relative in @('backup', 'tests\results', 'tests\logs')) {
        $directory = Join-Path $projectRoot $relative
        if (!(Test-Path -LiteralPath $directory)) { continue }
        $directories = @(Get-ChildItem -LiteralPath $directory -Recurse -Directory -Force | Sort-Object { $_.FullName.Length } -Descending)
        foreach ($candidate in $directories) {
            if (!$candidate.FullName.StartsWith($projectRoot + '\', [StringComparison]::OrdinalIgnoreCase)) { throw 'Unsafe directory removal' }
            if (!(Get-ChildItem -LiteralPath $candidate.FullName -Force | Select-Object -First 1)) { Remove-Item -LiteralPath $candidate.FullName }
        }
        if ($relative -ne 'tests\results' -and !(Get-ChildItem -LiteralPath $directory -Force | Select-Object -First 1)) { Remove-Item -LiteralPath $directory }
    }
}
$report = [ordered]@{
    Archive = $archivePath; Sha256 = (Get-FileHash -LiteralPath $archivePath -Algorithm SHA256).Hash
    Files = $records.Count; OriginalBytes = ($records | Measure-Object Length -Sum).Sum
    ArchiveBytes = (Get-Item -LiteralPath $archivePath).Length; Verified = $true; Removal = $removal
}
$report | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $archiveRoot ($ArchiveName + '.json')) -Encoding UTF8
$report | ConvertTo-Json -Depth 3
