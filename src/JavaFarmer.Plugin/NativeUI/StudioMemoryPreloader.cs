// OS-Level RAM Pre-Loader & Working-Set Protector for JavaFarmer.Plugin
// 1. On startup (frame 1), streams the core binary assets (.exe, .dll, .asar, .pak, .bin, .node,
//    .rdb, .rdx, farm.sqlite) of VS Code, RStudio (+ R & tidyverse), and Beekeeper Studio into
//    physical RAM via Win32 PrefetchVirtualMemory / MemoryMappedFile + sequential reads so the
//    studios boot straight from RAM instead of contending on cold disk I/O.
// 2. Protects the working sets of pre-warmed hidden studio processes so Windows Memory Manager
//    does not page them out to pagefile.sys during gameplay, keeping switching sub-millisecond.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace JavaFarmer.Plugin.NativeUI
{
    public sealed class PreloadReport
    {
        public int FilesLoaded;
        public long BytesLoaded;
        public long BudgetBytes;
        public long ElapsedMs;
        public bool UsedWin32Prefetch;
    }

    public static class StudioMemoryPreloader
    {
        public const int BudgetUnlimitedMB = -1;
        public const int BudgetOffMB = 0;

        private const long MinSystemReserveBytes = 512L * 1024L * 1024L; // Keep >= 512 MB emergency reserve for OS + Unity
        private const long DefaultMaxPreloadBytes = long.MaxValue; // Unlimited by default: use as much free RAM as needed
        private const long MaxSingleFileBytes = 2048L * 1024L * 1024L; // Up to 2 GB per single asset
        private const int ReadBufferBytes = 4 * 1024 * 1024; // 4 MB high-throughput sequential read buffer

        /// <summary>
        /// Configured RAM preload budget in MB: -1 = Unlimited (default), 0 = Off, or explicit MB cap (4096, 8192, 16384, 32768).
        /// </summary>
        public static int ConfiguredBudgetMB { get; set; } = BudgetUnlimitedMB;
        public static Action<int> SaveBudgetMB;

        private static readonly HashSet<string> CoreBinaryExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".exe", ".dll", ".asar", ".pak", ".bin", ".node", ".dat", ".rdb", ".rdx", ".sqlite"
        };

        private static readonly HashSet<string> ExtendedAssetExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".wasm", ".jar", ".js", ".mjs", ".cjs", ".pyd", ".so", ".css", ".json", ".r", ".rds"
        };

        private static readonly string[] HighPriorityNames =
        {
            "code.exe",
            "python.exe",
            "uv.exe",
            "rstudio.exe",
            "rsession.exe",
            "rsession-utf8.exe",
            "beekeeper studio.exe",
            "beekeeper-studio.exe",
            "r.dll",
            "rgraphapp.dll",
            "rblas.dll",
            "rlapack.dll",
            "ffmpeg.dll",
            "v8_context_snapshot.bin",
            "snapshot_blob.bin",
            "resources.pak",
            "chrome_100_percent.pak",
            "icudtl.dat",
            "app.asar",
            "farm.sqlite"
        };

        private static readonly object syncRoot = new object();
        private static CancellationTokenSource cts;
        private static Thread workerThread;
        private static PreloadReport lastReport;
        private static bool started;

        public static PreloadReport LastReport
        {
            get { lock (syncRoot) return lastReport; }
        }

        public static bool IsRunning
        {
            get { lock (syncRoot) return workerThread != null && workerThread.IsAlive; }
        }

        public static string FormatBudgetLabel(int budgetMB)
        {
            if (budgetMB < 0) return "Unlimited";
            if (budgetMB == 0) return "Off";
            if (budgetMB >= 1024 && budgetMB % 1024 == 0) return (budgetMB / 1024) + " GB";
            return budgetMB + " MB";
        }

        public static int NextBudgetPresetMB(int currentMB)
        {
            if (currentMB < 0) return 4096;
            if (currentMB == BudgetOffMB) return BudgetUnlimitedMB;
            if (currentMB < 4096) return 4096;
            if (currentMB < 8192) return 8192;
            if (currentMB < 16384) return 16384;
            if (currentMB < 32768) return 32768;
            if (currentMB == 32768) return BudgetOffMB;
            return BudgetUnlimitedMB;
        }

        /// <summary>Starts asynchronous background RAM pre-loading on game startup (idempotent).</summary>
        public static void StartAsync(string pluginDir, string activeSaveDir = null)
        {
            lock (syncRoot)
            {
                if (started) return;
                started = true;
                LaunchWorkerLocked(pluginDir, activeSaveDir);
            }
        }

        /// <summary>Cancels any previous preload pass and immediately re-runs with the updated ConfiguredBudgetMB.</summary>
        public static void RestartAsync(string pluginDir, string activeSaveDir = null)
        {
            lock (syncRoot)
            {
                try { cts?.Cancel(); } catch { }
                try { cts?.Dispose(); } catch { }
                cts = null;
                workerThread = null;
                started = true;
                if (ConfiguredBudgetMB == BudgetOffMB)
                {
                    lastReport = new PreloadReport { BudgetBytes = 0 };
                    return;
                }
                LaunchWorkerLocked(pluginDir, activeSaveDir);
            }
        }

        private static void LaunchWorkerLocked(string pluginDir, string activeSaveDir)
        {
            cts = new CancellationTokenSource();
            var token = cts.Token;
            int budgetMB = ConfiguredBudgetMB;

            workerThread = new Thread(() =>
            {
                try
                {
                    if (budgetMB == BudgetOffMB)
                    {
                        lock (syncRoot) lastReport = new PreloadReport { BudgetBytes = 0 };
                        Log.Info("StudioMemoryPreloader: disabled by user config (Off).");
                        return;
                    }

                    long availBytes = QueryAvailablePhysicalMemoryBytes();
                    long maxCap = budgetMB < 0 ? DefaultMaxPreloadBytes : (long)budgetMB * 1024L * 1024L;
                    long budget = ComputePreloadBudgetBytes(availBytes, maxCap);
                    if (budget <= 0)
                    {
                        Log.Info("StudioMemoryPreloader: skipped (low available RAM).");
                        return;
                    }

                    bool includeExtended = budgetMB < 0 || budgetMB > 2560;
                    string studiosRoot = Path.Combine(pluginDir ?? ".", "studios");
                    var assets = DiscoverCoreBinaryAssets(studiosRoot, activeSaveDir, includeExtended);
                    if (assets.Count == 0) return;

                    var report = PreloadAssetsIntoRam(assets, budget, token);
                    lock (syncRoot) lastReport = report;

                    double mb = report.BytesLoaded / (1024.0 * 1024.0);
                    Log.Info(string.Format(
                        "StudioMemoryPreloader: preloaded {0} studio assets ({1:F1} MB / budget {2}) into RAM in {3} ms{4}.",
                        report.FilesLoaded,
                        mb,
                        FormatBudgetLabel(budgetMB),
                        report.ElapsedMs,
                        report.UsedWin32Prefetch ? " [PrefetchVirtualMemory]" : " [SequentialScan]"));
                }
                catch (Exception ex)
                {
                    Log.Warn("StudioMemoryPreloader stopped: " + ex.Message);
                }
            })
            {
                Name = "JavaFarmer_StudioRamPreloader",
                IsBackground = true,
                Priority = ThreadPriority.BelowNormal
            };
            workerThread.Start();
        }

        public static void StopAndRelease()
        {
            lock (syncRoot)
            {
                try { cts?.Cancel(); } catch { }
                try { cts?.Dispose(); } catch { }
                cts = null;
                workerThread = null;
                started = false;
            }
        }

        // ------------------------------------------------------------------ Pure Testable Planning Logic

        public static bool IsCoreBinaryAsset(string filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath)) return false;
            string ext = Path.GetExtension(filePath);
            return !string.IsNullOrEmpty(ext) && CoreBinaryExtensions.Contains(ext);
        }

        public static bool IsPreloadableAsset(string filePath, bool includeExtended)
        {
            if (IsCoreBinaryAsset(filePath)) return true;
            if (!includeExtended || string.IsNullOrWhiteSpace(filePath)) return false;
            string ext = Path.GetExtension(filePath);
            return !string.IsNullOrEmpty(ext) && ExtendedAssetExtensions.Contains(ext);
        }

        /// <summary>
        /// Assigns load priority so the hottest executables, Electron snapshots, ASAR archives,
        /// R runtime DLLs, and live farm.sqlite enter RAM first before secondary extension JS/WASM/JAR files.
        /// </summary>
        public static int ComputeAssetPriority(string filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath)) return 0;
            string name = Path.GetFileName(filePath).ToLowerInvariant();
            for (int i = 0; i < HighPriorityNames.Length; i++)
            {
                if (name == HighPriorityNames[i])
                    return 1000 - i * 10;
            }
            if (name.Contains("beekeeper") && name.EndsWith(".exe")) return 950;
            string ext = Path.GetExtension(name);
            if (ext == ".asar" || ext == ".pak" || ext == ".bin") return 600;
            if (ext == ".exe") return 550;
            if (ext == ".dll" || ext == ".node" || ext == ".so" || ext == ".pyd") return 450;
            if (ext == ".wasm" || ext == ".jar") return 400;
            if (ext == ".rdb" || ext == ".rdx" || ext == ".rds") return 350;
            if (ext == ".dat" || ext == ".sqlite") return 300;
            if (ext == ".js" || ext == ".mjs" || ext == ".cjs") return 220;
            return 100;
        }

        /// <summary>
        /// Computes how many bytes can safely be pre-loaded into RAM while reserving a 512 MB emergency
        /// buffer for the OS and Unity. Pass long.MaxValue for Unlimited (all available RAM).
        /// </summary>
        public static long ComputePreloadBudgetBytes(long availablePhysicalBytes, long maxCapBytes = DefaultMaxPreloadBytes)
        {
            if (availablePhysicalBytes <= MinSystemReserveBytes || maxCapBytes <= 0)
                return 0;
            long safe = availablePhysicalBytes - MinSystemReserveBytes;
            return safe < maxCapBytes ? safe : maxCapBytes;
        }

        /// <summary>
        /// Walks studios/ (vscode, rstudio, r, r-library, beekeeper, vscode-extensions) and optional
        /// active save folder, returning studio files sorted by startup priority.
        /// </summary>
        public static List<string> DiscoverCoreBinaryAssets(string studiosRoot, string activeSaveDir = null, bool includeExtended = false)
        {
            var found = new List<(string Path, int Priority, long Length)>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            void AddIfAsset(string path)
            {
                if (!IsPreloadableAsset(path, includeExtended)) return;
                if (!seen.Add(path)) return;
                try
                {
                    var fi = new FileInfo(path);
                    if (!fi.Exists || fi.Length <= 0 || fi.Length > MaxSingleFileBytes) return;
                    found.Add((path, ComputeAssetPriority(path), fi.Length));
                }
                catch { }
            }

            if (!string.IsNullOrWhiteSpace(activeSaveDir))
                AddIfAsset(Path.Combine(activeSaveDir, "farm.sqlite"));

            if (!string.IsNullOrWhiteSpace(studiosRoot) && Directory.Exists(studiosRoot))
            {
                string[] subdirs = { "vscode", "python", "uv", "beekeeper", "rstudio", "r", "r-library", "vscode-extensions" };
                int depth = includeExtended ? 10 : 5;
                foreach (var sub in subdirs)
                {
                    string dir = Path.Combine(studiosRoot, sub);
                    if (!Directory.Exists(dir)) continue;
                    WalkDirSafe(dir, AddIfAsset, maxDepth: depth);
                }
            }

            found.Sort((a, b) =>
            {
                int cmp = b.Priority.CompareTo(a.Priority);
                return cmp != 0 ? cmp : b.Length.CompareTo(a.Length);
            });

            var result = new List<string>(found.Count);
            foreach (var item in found) result.Add(item.Path);
            return result;
        }

        private static void WalkDirSafe(string dir, Action<string> onFile, int maxDepth)
        {
            if (maxDepth < 0) return;
            try
            {
                foreach (var file in Directory.GetFiles(dir))
                    onFile(file);
                if (maxDepth == 0) return;
                foreach (var sub in Directory.GetDirectories(dir))
                {
                    string name = Path.GetFileName(sub);
                    if (string.Equals(name, "locales", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(name, "tests", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(name, "doc", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(name, "help", StringComparison.OrdinalIgnoreCase))
                        continue;
                    WalkDirSafe(sub, onFile, maxDepth - 1);
                }
            }
            catch { }
        }

        /// <summary>
        /// Streams prioritized binary assets into the OS page cache / virtual memory up to budgetBytes.
        /// Uses Win32 PrefetchVirtualMemory on Windows (with sequential read fallback everywhere).
        /// </summary>
        public static PreloadReport PreloadAssetsIntoRam(IList<string> assetPaths, long budgetBytes, CancellationToken token)
        {
            var sw = Stopwatch.StartNew();
            var report = new PreloadReport { BudgetBytes = budgetBytes };
            if (assetPaths == null || assetPaths.Count == 0 || budgetBytes <= 0)
            {
                sw.Stop();
                report.ElapsedMs = sw.ElapsedMilliseconds;
                return report;
            }

            bool isWin = Win32StudioEmbedder.IsWindowsPlatform;
            byte[] buffer = new byte[ReadBufferBytes];

            for (int i = 0; i < assetPaths.Count; i++)
            {
                if (token.IsCancellationRequested) break;
                if (report.BytesLoaded >= budgetBytes) break;

                string path = assetPaths[i];
                try
                {
                    long remaining = budgetBytes - report.BytesLoaded;
                    var fi = new FileInfo(path);
                    if (!fi.Exists || fi.Length <= 0 || fi.Length > remaining) continue;

                    long prefetched = 0;
                    if (isWin && TryWin32PrefetchFile(path, fi.Length))
                    {
                        prefetched = fi.Length;
                        report.UsedWin32Prefetch = true;
                    }
                    else
                    {
                        prefetched = SequentialWarmRead(path, buffer, remaining, token);
                    }

                    if (prefetched > 0)
                    {
                        report.BytesLoaded += prefetched;
                        report.FilesLoaded++;
                    }
                }
                catch { }
            }

            sw.Stop();
            report.ElapsedMs = sw.ElapsedMilliseconds;
            return report;
        }

        private static long SequentialWarmRead(string path, byte[] buffer, long maxBytes, CancellationToken token)
        {
            long total = 0;
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, ReadBufferBytes, FileOptions.SequentialScan))
            {
                int read;
                while (total < maxBytes && !token.IsCancellationRequested &&
                       (read = fs.Read(buffer, 0, (int)Math.Min(buffer.Length, maxBytes - total))) > 0)
                {
                    total += read;
                }
            }
            return total;
        }

        /// <summary>
        /// Raises the soft minimum working-set floor of a running studio process (VS Code / RStudio / Beekeeper)
        /// so Windows Memory Manager keeps its pages resident in physical RAM while hidden on the Farm screen.
        /// </summary>
        public static bool ProtectStudioProcessWorkingSet(uint pid, long minWorkingSetBytes = 512L * 1024L * 1024L, long maxWorkingSetBytes = 8192L * 1024L * 1024L)
        {
            if (!Win32StudioEmbedder.IsWindowsPlatform || pid == 0 || ConfiguredBudgetMB == BudgetOffMB) return false;
            IntPtr hProc = OpenProcess(PROCESS_SET_QUOTA | PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
            if (hProc == IntPtr.Zero) return false;
            try
            {
                // Soft minimum (QUOTA_LIMITS_HARDWS_MIN_DISABLE = 2, MAX_DISABLE = 8): asks Windows to keep
                // all studio pages hot in physical RAM without hard-failing if system memory gets tight.
                return SetProcessWorkingSetSizeEx(
                    hProc,
                    new UIntPtr((ulong)Math.Max(128L * 1024L * 1024L, minWorkingSetBytes)),
                    new UIntPtr((ulong)Math.Max(minWorkingSetBytes * 2L, maxWorkingSetBytes)),
                    QUOTA_LIMITS_HARDWS_MIN_DISABLE | QUOTA_LIMITS_HARDWS_MAX_DISABLE);
            }
            catch
            {
                return false;
            }
            finally
            {
                CloseHandle(hProc);
            }
        }

        private static bool TryWin32PrefetchFile(string path, long fileLength)
        {
            if (fileLength <= 0 || fileLength > MaxSingleFileBytes) return false;
            IntPtr hFile = INVALID_HANDLE_VALUE;
            IntPtr hMap = IntPtr.Zero;
            IntPtr view = IntPtr.Zero;
            try
            {
                hFile = CreateFileW(path, GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE,
                    IntPtr.Zero, OPEN_EXISTING, FILE_FLAG_SEQUENTIAL_SCAN, IntPtr.Zero);
                if (hFile == INVALID_HANDLE_VALUE || hFile == IntPtr.Zero) return false;

                hMap = CreateFileMappingW(hFile, IntPtr.Zero, PAGE_READONLY, 0, 0, null);
                if (hMap == IntPtr.Zero) return false;

                view = MapViewOfFile(hMap, FILE_MAP_READ, 0, 0, UIntPtr.Zero);
                if (view == IntPtr.Zero) return false;

                var range = new WIN32_MEMORY_RANGE_ENTRY
                {
                    VirtualAddress = view,
                    NumberOfBytes = new UIntPtr((ulong)fileLength)
                };

                return PrefetchVirtualMemory(GetCurrentProcess(), new UIntPtr(1), ref range, 0);
            }
            catch
            {
                return false;
            }
            finally
            {
                if (view != IntPtr.Zero) UnmapViewOfFile(view);
                if (hMap != IntPtr.Zero) CloseHandle(hMap);
                if (hFile != INVALID_HANDLE_VALUE && hFile != IntPtr.Zero) CloseHandle(hFile);
            }
        }

        private static long QueryAvailablePhysicalMemoryBytes()
        {
            const long FallbackAvailableBytes = 16L * 1024L * 1024L * 1024L;
            if (!Win32StudioEmbedder.IsWindowsPlatform)
                return FallbackAvailableBytes;
            try
            {
                var mem = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf(typeof(MEMORYSTATUSEX)) };
                if (GlobalMemoryStatusEx(ref mem))
                    return (long)Math.Min(mem.ullAvailPhys, (ulong)long.MaxValue);
            }
            catch { }
            return FallbackAvailableBytes;
        }

        // ------------------------------------------------------------------ Win32 P/Invoke

        private static readonly IntPtr INVALID_HANDLE_VALUE = new IntPtr(-1);
        private const uint GENERIC_READ = 0x80000000;
        private const uint FILE_SHARE_READ = 0x00000001;
        private const uint FILE_SHARE_WRITE = 0x00000002;
        private const uint FILE_SHARE_DELETE = 0x00000004;
        private const uint OPEN_EXISTING = 3;
        private const uint FILE_FLAG_SEQUENTIAL_SCAN = 0x08000000;
        private const uint PAGE_READONLY = 0x02;
        private const uint FILE_MAP_READ = 0x0004;

        private const uint PROCESS_SET_QUOTA = 0x0100;
        private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
        private const uint QUOTA_LIMITS_HARDWS_MIN_DISABLE = 0x00000002;
        private const uint QUOTA_LIMITS_HARDWS_MAX_DISABLE = 0x00000008;

        [StructLayout(LayoutKind.Sequential)]
        private struct WIN32_MEMORY_RANGE_ENTRY
        {
            public IntPtr VirtualAddress;
            public UIntPtr NumberOfBytes;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MEMORYSTATUSEX
        {
            public uint dwLength;
            public uint dwMemoryLoad;
            public ulong ullTotalPhys;
            public ulong ullAvailPhys;
            public ulong ullTotalPageFile;
            public ulong ullAvailPageFile;
            public ulong ullTotalVirtual;
            public ulong ullAvailVirtual;
            public ulong ullAvailExtendedVirtual;
        }

        [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr GetCurrentProcess();
        [DllImport("kernel32.dll", SetLastError = true)] private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);
        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)] private static extern IntPtr CreateFileW(string lpFileName, uint dwDesiredAccess, uint dwShareMode, IntPtr lpSecurityAttributes, uint dwCreationDisposition, uint dwFlagsAndAttributes, IntPtr hTemplateFile);
        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)] private static extern IntPtr CreateFileMappingW(IntPtr hFile, IntPtr lpFileMappingAttributes, uint flProtect, uint dwMaximumSizeHigh, uint dwMaximumSizeLow, string lpName);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr MapViewOfFile(IntPtr hFileMappingObject, uint dwDesiredAccess, uint dwFileOffsetHigh, uint dwFileOffsetLow, UIntPtr dwNumberOfBytesToMap);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern bool UnmapViewOfFile(IntPtr lpBaseAddress);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern bool PrefetchVirtualMemory(IntPtr hProcess, UIntPtr NumberOfEntries, ref WIN32_MEMORY_RANGE_ENTRY VirtualAddresses, uint Flags);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr OpenProcess(uint dwDesiredAccess, bool bInheritHandle, uint dwProcessId);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern bool SetProcessWorkingSetSizeEx(IntPtr hProcess, UIntPtr dwMinimumWorkingSetSize, UIntPtr dwMaximumWorkingSetSize, uint Flags);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern bool CloseHandle(IntPtr hObject);
    }
}
