<#
.SYNOPSIS
    Pre-allocates and prefetches the core binary assets of VS Code, RStudio (+ R & tidyverse),
    and Beekeeper Studio into physical Windows RAM via Win32 PrefetchVirtualMemory so studio
    startup and environment switching stay sub-millisecond.

.DESCRIPTION
    Can be run standalone (e.g., at Windows login or right before launching JavaFarmer.exe).
    The mod also performs this exact pre-loading automatically inside the game via
    StudioMemoryPreloader.cs + background pre-warming in Win32StudioEmbedder.cs.

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File scripts/prewarm-studios-ram.ps1
    powershell -ExecutionPolicy Bypass -File scripts/prewarm-studios-ram.ps1 -MaxBudgetMB 3072 -HoldMappingsSeconds 120
#>
[CmdletBinding()]
param(
    [string]$StudiosDir = "",
    [int]$MaxBudgetMB = 0,          # 0 = Unlimited (uses all available free RAM minus ReserveFreeMB)
    [int]$ReserveFreeMB = 512,
    [int]$HoldMappingsSeconds = 0
)

$ErrorActionPreference = "Stop"

# Auto-discover studios directory if not provided
if ([string]::IsNullOrWhiteSpace($StudiosDir)) {
    $candidates = @(
        (Join-Path $PSScriptRoot "studios"),
        (Join-Path (Split-Path $PSScriptRoot -Parent) "studios")
    )

    $localCache = Join-Path $env:LOCALAPPDATA "JavaFarmer"
    if (Test-Path $localCache) {
        Get-ChildItem -Path $localCache -Directory -ErrorAction SilentlyContinue | ForEach-Object {
            $candidates += (Join-Path $_.FullName "BepInEx\plugins\JavaFarmer\studios")
        }
    }

    foreach ($c in $candidates) {
        if (Test-Path $c) { $StudiosDir = $c; break }
    }
}

if ([string]::IsNullOrWhiteSpace($StudiosDir) -or -not (Test-Path $StudiosDir)) {
    Write-Error "Could not locate portable studios directory. Pass -StudiosDir '<path>\studios'."
    exit 1
}

# Add Win32 PrefetchVirtualMemory + Memory-Mapped helper
$nativeCode = @"
using System;
using System.IO;
using System.Runtime.InteropServices;

public static class JavaFarmerWin32Prefetch {
    private static readonly IntPtr INVALID_HANDLE_VALUE = new IntPtr(-1);
    private const uint GENERIC_READ = 0x80000000;
    private const uint FILE_SHARE_ALL = 0x07;
    private const uint OPEN_EXISTING = 3;
    private const uint FILE_FLAG_SEQUENTIAL_SCAN = 0x08000000;
    private const uint PAGE_READONLY = 0x02;
    private const uint FILE_MAP_READ = 0x0004;

    [StructLayout(LayoutKind.Sequential)]
    private struct WIN32_MEMORY_RANGE_ENTRY {
        public IntPtr VirtualAddress;
        public UIntPtr NumberOfBytes;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr GetCurrentProcess();

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateFileW(string lpFileName, uint dwDesiredAccess, uint dwShareMode, IntPtr lpSec, uint dwDisp, uint dwFlags, IntPtr hTemplate);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateFileMappingW(IntPtr hFile, IntPtr lpAttr, uint flProtect, uint maxHigh, uint maxLow, string lpName);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr MapViewOfFile(IntPtr hMap, uint dwAccess, uint offHigh, uint offLow, UIntPtr numBytes);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool UnmapViewOfFile(IntPtr lpBaseAddress);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool PrefetchVirtualMemory(IntPtr hProcess, UIntPtr count, ref WIN32_MEMORY_RANGE_ENTRY entry, uint flags);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr hObject);

    public static long PrefetchFile(string path, bool keepView, out IntPtr hFileOut, out IntPtr hMapOut, out IntPtr viewOut) {
        hFileOut = IntPtr.Zero;
        hMapOut = IntPtr.Zero;
        viewOut = IntPtr.Zero;

        var fi = new FileInfo(path);
        if (!fi.Exists || fi.Length <= 0 || fi.Length > 536870912L) return 0;

        IntPtr hFile = CreateFileW(path, GENERIC_READ, FILE_SHARE_ALL, IntPtr.Zero, OPEN_EXISTING, FILE_FLAG_SEQUENTIAL_SCAN, IntPtr.Zero);
        if (hFile == INVALID_HANDLE_VALUE || hFile == IntPtr.Zero) return 0;

        IntPtr hMap = CreateFileMappingW(hFile, IntPtr.Zero, PAGE_READONLY, 0, 0, null);
        if (hMap == IntPtr.Zero) { CloseHandle(hFile); return 0; }

        IntPtr view = MapViewOfFile(hMap, FILE_MAP_READ, 0, 0, UIntPtr.Zero);
        if (view == IntPtr.Zero) { CloseHandle(hMap); CloseHandle(hFile); return 0; }

        var range = new WIN32_MEMORY_RANGE_ENTRY {
            VirtualAddress = view,
            NumberOfBytes = new UIntPtr((ulong)fi.Length)
        };
        bool ok = PrefetchVirtualMemory(GetCurrentProcess(), new UIntPtr(1), ref range, 0);

        if (keepView) {
            hFileOut = hFile;
            hMapOut = hMap;
            viewOut = view;
        } else {
            UnmapViewOfFile(view);
            CloseHandle(hMap);
            CloseHandle(hFile);
        }

        return ok ? fi.Length : 0;
    }

    public static void ReleaseView(IntPtr hFile, IntPtr hMap, IntPtr view) {
        if (view != IntPtr.Zero) UnmapViewOfFile(view);
        if (hMap != IntPtr.Zero) CloseHandle(hMap);
        if (hFile != IntPtr.Zero) CloseHandle(hFile);
    }
}
"@

if (-not ("JavaFarmerWin32Prefetch" -as [type])) {
    Add-Type -TypeDefinition $nativeCode -Language CSharp
}

# Compute safe RAM budget from free physical memory (MaxBudgetMB <= 0 means Unlimited)
$os = Get-CimInstance Win32_OperatingSystem
$freeMB = [math]::Floor($os.FreePhysicalMemory / 1024)
$availAfterReserveMB = [math]::Max(0, $freeMB - $ReserveFreeMB)
$safeBudgetMB = if ($MaxBudgetMB -le 0) { $availAfterReserveMB } else { [math]::Min($MaxBudgetMB, $availAfterReserveMB) }
if ($safeBudgetMB -le 0) {
    Write-Warning "Available RAM ($freeMB MB) is below the ${ReserveFreeMB} MB safety reserve. Skipping RAM preload."
    exit 0
}
[long]$budgetBytes = [long]$safeBudgetMB * 1024L * 1024L

$coreExtensions = @(".exe", ".dll", ".asar", ".pak", ".bin", ".node", ".dat", ".rdb", ".rdx", ".wasm", ".jar", ".js", ".mjs", ".cjs", ".pyd", ".so", ".css", ".json", ".rds")
$subdirs = @("vscode", "beekeeper", "rstudio", "r", "r-library", "vscode-extensions")
$priorityNames = @(
    "code.exe", "rstudio.exe", "rsession.exe", "rsession-utf8.exe",
    "beekeeper studio.exe", "r.dll", "rgraphapp.dll", "ffmpeg.dll",
    "v8_context_snapshot.bin", "snapshot_blob.bin", "resources.pak",
    "chrome_100_percent.pak", "icudtl.dat", "app.asar"
)

$candidates = New-Object System.Collections.Generic.List[object]
foreach ($sub in $subdirs) {
    $dir = Join-Path $StudiosDir $sub
    if (-not (Test-Path $dir)) { continue }
    Get-ChildItem -Path $dir -Recurse -File -ErrorAction SilentlyContinue | ForEach-Object {
        $ext = $_.Extension.ToLowerInvariant()
        if ($coreExtensions -contains $ext -and $_.Length -gt 0 -and $_.Length -le 2147483648) {
            $nameLower = $_.Name.ToLowerInvariant()
            $prio = if ($priorityNames -contains $nameLower) { 1000 }
                    elseif ($ext -in @(".asar", ".pak", ".bin")) { 600 }
                    elseif ($ext -eq ".exe") { 550 }
                    elseif ($ext -in @(".dll", ".node", ".so", ".pyd")) { 450 }
                    elseif ($ext -in @(".wasm", ".jar")) { 400 }
                    elseif ($ext -in @(".rdb", ".rdx", ".rds")) { 350 }
                    else { 220 }
            $candidates.Add([pscustomobject]@{ Path = $_.FullName; Length = $_.Length; Priority = $prio })
        }
    }
}

$ordered = $candidates | Sort-Object -Property @{Expression="Priority";Descending=$true}, @{Expression="Length";Descending=$true}
Write-Host "[JavaFarmer] Pre-loading core studio binaries into RAM from '$StudiosDir' (Budget: $safeBudgetMB MB, Free RAM: $freeMB MB)..."

$sw = [System.Diagnostics.Stopwatch]::StartNew()
[long]$loadedBytes = 0
$loadedFiles = 0
$heldViews = New-Object System.Collections.Generic.List[object]
$keepViews = $HoldMappingsSeconds -gt 0

foreach ($item in $ordered) {
    if ($loadedBytes + $item.Length -gt $budgetBytes) { continue }
    $hf = [IntPtr]::Zero
    $hm = [IntPtr]::Zero
    $vw = [IntPtr]::Zero
    $n = [JavaFarmerWin32Prefetch]::PrefetchFile($item.Path, $keepViews, [ref]$hf, [ref]$hm, [ref]$vw)
    if ($n -gt 0) {
        $loadedBytes += $n
        $loadedFiles++
        if ($keepViews) {
            $heldViews.Add([pscustomobject]@{ File = $hf; Map = $hm; View = $vw })
        }
    }
}

$sw.Stop()
$mb = [math]::Round($loadedBytes / 1MB, 1)
$rate = if ($sw.Elapsed.TotalSeconds -gt 0.001) { [math]::Round($mb / $sw.Elapsed.TotalSeconds, 0) } else { 0 }
Write-Host "[JavaFarmer] Loaded $loadedFiles core binary assets ($mb MB) into RAM in $($sw.ElapsedMilliseconds) ms ($rate MB/s)."

if ($keepViews -and $heldViews.Count -gt 0) {
    Write-Host "[JavaFarmer] Pinning mapped binary views in RAM for $HoldMappingsSeconds seconds..."
    try {
        Start-Sleep -Seconds $HoldMappingsSeconds
    } finally {
        foreach ($h in $heldViews) {
            [JavaFarmerWin32Prefetch]::ReleaseView($h.File, $h.Map, $h.View)
        }
    }
}
