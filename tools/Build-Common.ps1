function Assert-HostWindows {
    if ([Environment]::OSVersion.Platform -ne [PlatformID]::Win32NT -or -not [Environment]::Is64BitOperatingSystem) {
        throw 'Build requires 64-bit Windows. Download the Windows portable package for normal use.'
    }
}
function Get-HostFileSHA256([string]$path) {
    $stream=[IO.File]::OpenRead($path); $sha=[Security.Cryptography.SHA256]::Create()
    try { return [BitConverter]::ToString($sha.ComputeHash($stream)).Replace('-','') }
    finally { $stream.Dispose(); $sha.Dispose() }
}
function Get-HostCSharpCompiler {
    Assert-HostWindows
    $base = [Microsoft.Win32.RegistryKey]::OpenBaseKey([Microsoft.Win32.RegistryHive]::LocalMachine,[Microsoft.Win32.RegistryView]::Registry64)
    try {
        $key = $base.OpenSubKey('SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full')
        try { $release = if ($null -eq $key) { 0 } else { [int]$key.GetValue('Release',0) } } finally { if ($null -ne $key) { $key.Dispose() } }
    } finally { $base.Dispose() }
    if ($release -lt 528040) { throw '.NET Framework 4.8 or later is required: https://dotnet.microsoft.com/download/dotnet-framework/net48' }
    foreach ($directory in @('Framework64','Framework')) {
        $path = Join-Path $env:WINDIR ('Microsoft.NET\' + $directory + '\v4.0.30319\csc.exe')
        if (Test-Path -LiteralPath $path) { return $path }
    }
    throw 'The .NET Framework C# compiler is missing. Repair/install .NET Framework 4.8.'
}
function Find-HostRustTool([string]$name) {
    $command = Get-Command ($name + '.exe') -ErrorAction SilentlyContinue
    if ($null -ne $command) { return $command.Source }
    $path = Join-Path $env:USERPROFILE ('.cargo\bin\' + $name + '.exe')
    if (Test-Path -LiteralPath $path) { return $path }
    throw ('Rust tool missing: ' + $name + '. Install Rust stable MSVC from https://rust-lang.org/tools/install/ and reopen the terminal.')
}
function Get-HostRustEnvironment {
    Assert-HostWindows
    $cargo = Find-HostRustTool 'cargo'; $rustc = Find-HostRustTool 'rustc'
    $versionText = (& $rustc --version) -join ' '
    if ($LASTEXITCODE -ne 0 -or $versionText -notmatch 'rustc (\d+\.\d+\.\d+)') { throw 'Rust is installed but has no working toolchain. Run: rustup default stable-msvc' }
    if ([version]$Matches[1] -lt [version]'1.85.0') { throw 'Rust edition 2024 needs Rust 1.85 or later. Run: rustup update stable' }
    $cargoVersion = (& $cargo --version) -join ' '
    if ($LASTEXITCODE -ne 0) { throw 'Cargo cannot start. Repair the Rust stable MSVC toolchain.' }
    $target = 'x86_64-pc-windows-msvc'
    $libraryDirectory = (& $rustc --print target-libdir --target $target) -join ''
    if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $libraryDirectory) -or @(Get-ChildItem -LiteralPath $libraryDirectory -Filter 'libstd-*.rlib' -ErrorAction SilentlyContinue).Count -eq 0) {
        throw ('Rust target is missing. Run: rustup target add ' + $target)
    }
    $linker = Get-Command link.exe -ErrorAction SilentlyContinue
    $visualStudio = $null
    $vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
    if (Test-Path -LiteralPath $vswhere) {
        $visualStudio = (& $vswhere -latest -products '*' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath) -join ''
    }
    if ($null -eq $linker -and [string]::IsNullOrWhiteSpace($visualStudio)) {
        throw 'MSVC C++ build tools are missing. Install Visual Studio Build Tools with Desktop development with C++ (MSVC x64/x86 and Windows SDK). https://visualstudio.microsoft.com/visual-cpp-build-tools/'
    }
    $sdkPattern = Join-Path ${env:ProgramFiles(x86)} 'Windows Kits\10\Lib\*\um\x64\kernel32.lib'
    if (@(Get-ChildItem -Path $sdkPattern -File -ErrorAction SilentlyContinue).Count -eq 0) {
        throw 'Windows SDK x64 libraries are missing. Add a Windows 10/11 SDK in Visual Studio Build Tools.'
    }
    return [pscustomobject]@{ Cargo=$cargo; Rustc=$rustc; Target=$target; RustVersion=$versionText; CargoVersion=$cargoVersion }
}
function Assert-HostWritableOutput([string]$path) {
    if (-not (Test-Path -LiteralPath $path)) { return }
    try { $handle = [IO.File]::Open($path,[IO.FileMode]::Open,[IO.FileAccess]::Write,[IO.FileShare]::ReadWrite); $handle.Dispose() }
    catch { throw ('Output is busy or not writable: ' + $path + '. Close the running Host/bridge before rebuilding; the build does not stop user processes.') }
}
function ConvertTo-HostProcessArgument([string]$value) {
    $escaped = [regex]::Replace($value,'(\\*)"','$1$1\"')
    $escaped = [regex]::Replace($escaped,'(\\+)$','$1$1')
    return '"' + $escaped + '"'
}
function Invoke-HostBuildProcess([string]$executable,[string[]]$arguments,[string]$directory,[string]$label) {
    $start = New-Object Diagnostics.ProcessStartInfo
    $start.FileName=$executable; $start.Arguments=($arguments | ForEach-Object { ConvertTo-HostProcessArgument $_ }) -join ' '
    $start.WorkingDirectory=$directory; $start.UseShellExecute=$false; $start.CreateNoWindow=$true
    $start.RedirectStandardOutput=$true; $start.RedirectStandardError=$true
    $process=New-Object Diagnostics.Process; $process.StartInfo=$start
    try {
        $null=$process.Start(); $stdout=$process.StandardOutput.ReadLineAsync(); $stderr=$process.StandardError.ReadLineAsync()
        while ($null -ne $stdout -or $null -ne $stderr) {
            $ready=$false
            if ($null -ne $stdout -and $stdout.IsCompleted) { $line=$stdout.GetAwaiter().GetResult(); if($null -eq $line){$stdout=$null}else{Write-Host $line; $stdout=$process.StandardOutput.ReadLineAsync()}; $ready=$true }
            if ($null -ne $stderr -and $stderr.IsCompleted) { $line=$stderr.GetAwaiter().GetResult(); if($null -eq $line){$stderr=$null}else{Write-Host $line; $stderr=$process.StandardError.ReadLineAsync()}; $ready=$true }
            if (-not $ready) { Start-Sleep -Milliseconds 20 }
        }
        $process.WaitForExit()
        if ($process.ExitCode -ne 0) { throw ($label + ' failed with exit code ' + $process.ExitCode + '. See the compiler output above.') }
    } finally { $process.Dispose() }
}
