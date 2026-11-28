// Win32 Native Window Embedder for Real External VS Code, RStudio, and Beekeeper Studio
// Launches the real desktop applications pointed at the active game save folder / farm.sqlite / .Rproj
// and embeds their OS window directly inside The Farmer Was Replaced's screen below our native top bar.
//
// Supports 3 live modes (switchable from the in-game top bar):
//   - DockedOverlay (default): Borderless WS_POPUP owned by Unity's HWND via GWLP_HWNDPARENT and tracked
//     pixel-for-pixel below the 42px Unity top bar. Gives 100% hardware-accelerated Chromium/Electron/Qt
//     rendering with zero white-screen or keyboard focus bugs.
//   - NativeChild: True Win32 SetParent(childHwnd, gameHwnd) with WS_CHILD style.
//   - PopOut: Restores full native OS titlebar & resizable frame for multi-monitor workflows.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using UnityEngine;

namespace JavaFarmer.Plugin.NativeUI
{
    public enum StudioEmbedMode
    {
        DockedOverlay = 0,
        NativeChild = 1,
        PopOut = 2
    }

    public sealed class Win32StudioEmbedder : IDisposable
    {
        private sealed class StudioSession
        {
            public StudioScreenKind Kind;
            public string ExecutablePath;
            public string ExpectedExeName;
            public Process Process;
            public HashSet<IntPtr> PreLaunchWindows = new HashSet<IntPtr>();
            public IntPtr Hwnd = IntPtr.Zero;
            public IntPtr OriginalStyle;
            public IntPtr OriginalExStyle;
            public bool StyleSaved;
            public bool Embedded;
            public StudioEmbedMode AppliedMode;
            public float LaunchTime;
            public string StatusText = "";
        }

        private readonly Dictionary<StudioScreenKind, StudioSession> sessions =
            new Dictionary<StudioScreenKind, StudioSession>();

        private IntPtr gameHwnd = IntPtr.Zero;
        private StudioScreenKind currentActive = StudioScreenKind.None;
        private RectInt lastAppliedRect;
        private StudioEmbedMode embedMode = StudioEmbedMode.DockedOverlay;

        public StudioEmbedMode EmbedMode
        {
            get => embedMode;
            set
            {
                if (embedMode == value) return;
                embedMode = value;
                if (currentActive != StudioScreenKind.None && sessions.TryGetValue(currentActive, out var s) && IsValidWindow(s.Hwnd))
                {
                    ApplyWindowMode(s, embedMode);
                    lastAppliedRect = default;
                }
            }
        }

        public static bool IsWindowsPlatform =>
            Application.platform == RuntimePlatform.WindowsPlayer ||
            Application.platform == RuntimePlatform.WindowsEditor ||
            Path.DirectorySeparatorChar == '\\';

        public string GetStatus(StudioScreenKind kind)
        {
            if (sessions.TryGetValue(kind, out var s))
                return s.StatusText;
            return "";
        }

        public bool IsWindowAttached(StudioScreenKind kind)
        {
            return sessions.TryGetValue(kind, out var s) && IsValidWindow(s.Hwnd);
        }

        public bool IsLaunching(StudioScreenKind kind)
        {
            return sessions.TryGetValue(kind, out var s) && !IsValidWindow(s.Hwnd) &&
                   Time.unscaledTime - s.LaunchTime < 25f;
        }

        public void EnsureGameWindow()
        {
            if (!IsWindowsPlatform) return;
            if (IsValidWindow(gameHwnd)) return;

            try
            {
                var p = Process.GetCurrentProcess();
                if (p != null && IsValidWindow(p.MainWindowHandle))
                {
                    gameHwnd = p.MainWindowHandle;
                    return;
                }
            }
            catch { }

            try
            {
                IntPtr active = GetActiveWindow();
                if (IsValidWindow(active))
                    gameHwnd = active;
            }
            catch { }
        }

        /// <summary>Automatically switches Exclusive Fullscreen to Borderless Windowed before docking a studio window.</summary>
        private static void EnsureBorderlessIfExclusiveFullscreen()
        {
            try
            {
                if (Screen.fullScreenMode == FullScreenMode.ExclusiveFullScreen)
                {
                    Screen.fullScreenMode = FullScreenMode.FullScreenWindow;
                    Log.Info("Switched Exclusive Fullscreen to Borderless Windowed for smooth studio embedding.");
                }
            }
            catch { }
        }

        /// <summary>Closes/detaches existing studio sessions when the player switches to another save slot.</summary>
        public void ResetForSaveSwitch()
        {
            HideAll();
            if (!IsWindowsPlatform)
            {
                sessions.Clear();
                return;
            }
            foreach (var s in sessions.Values)
            {
                try
                {
                    if (IsValidWindow(s.Hwnd))
                        PostMessage(s.Hwnd, WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
                }
                catch { }
            }
            sessions.Clear();
            lastAppliedRect = default;
        }

        /// <summary>
        /// Activates the real desktop studio for <paramref name="kind"/> (launching it if not already running)
        /// and hides any other studio windows.
        /// </summary>
        public bool Activate(StudioScreenKind kind, out string message)
        {
            message = "";
            if (kind != StudioScreenKind.None)
                EnsureBorderlessIfExclusiveFullscreen();
            EnsureGameWindow();
            currentActive = kind;

            // Hide all other embedded studio windows
            foreach (var kv in sessions)
            {
                if (kv.Key != kind && IsValidWindow(kv.Value.Hwnd))
                {
                    if (kv.Value.AppliedMode != StudioEmbedMode.PopOut)
                        ShowWindow(kv.Value.Hwnd, SW_HIDE);
                }
            }

            if (kind == StudioScreenKind.None)
            {
                if (IsValidWindow(gameHwnd))
                    SetForegroundWindow(gameHwnd);
                return true;
            }

            // Sync live farm.sqlite + .vscode/extensions.json + .Rproj + farm_queries.sql before launch/focus
            StudioWorkspaceSync.SyncAll(out _);

            // Reuse existing running window if still alive
            if (sessions.TryGetValue(kind, out var existing) && IsValidWindow(existing.Hwnd))
            {
                if (existing.AppliedMode != embedMode)
                    ApplyWindowMode(existing, embedMode);
                ShowWindow(existing.Hwnd, SW_SHOW);
                SetForegroundWindow(existing.Hwnd);
                lastAppliedRect = default;
                existing.StatusText = StudioWorkspaceSync.StudioDisplayName(kind) + " attached (" + embedMode + ")";
                message = existing.StatusText;
                return true;
            }

            string exe = StudioWorkspaceSync.FindExecutable(kind);
            if (string.IsNullOrEmpty(exe))
            {
                message = StudioWorkspaceSync.StudioDisplayName(kind) + " executable not found.";
                return false;
            }

            return LaunchStudio(kind, exe, out message);
        }

        public void HideAll()
        {
            currentActive = StudioScreenKind.None;
            if (!IsWindowsPlatform) return;
            foreach (var s in sessions.Values)
            {
                if (IsValidWindow(s.Hwnd) && s.AppliedMode != StudioEmbedMode.PopOut)
                    ShowWindow(s.Hwnd, SW_HIDE);
            }
        }

        public void Tick(float topBarHeightPx)
        {
            if (!IsWindowsPlatform || currentActive == StudioScreenKind.None) return;
            EnsureGameWindow();

            if (!sessions.TryGetValue(currentActive, out var session)) return;

            // 1. If we are waiting for Electron/Qt to create its main top-level window, poll EnumWindows
            if (!IsValidWindow(session.Hwnd))
            {
                IntPtr found = FindLaunchedStudioWindow(session);
                if (IsValidWindow(found))
                {
                    session.Hwnd = found;
                    SaveOriginalStyles(session);
                    ApplyWindowMode(session, embedMode);
                    lastAppliedRect = default;
                    session.StatusText = StudioWorkspaceSync.StudioDisplayName(session.Kind) + " embedded (" + embedMode + ")";
                    Log.Info("Embedded real " + StudioWorkspaceSync.StudioDisplayName(session.Kind) + " HWND=0x" + found.ToString("X"));
                }
                else if (Time.unscaledTime - session.LaunchTime > 25f)
                {
                    session.StatusText = "Launched " + Path.GetFileName(session.ExecutablePath) +
                        " — if it opened externally, click Re-Attach.";
                }
                return;
            }

            // 2. Keep docked window synced to Unity's exact client rect below the 42px top bar
            if (session.AppliedMode == StudioEmbedMode.PopOut) return;

            if (!IsValidWindow(gameHwnd) || IsIconic(gameHwnd))
            {
                ShowWindow(session.Hwnd, SW_HIDE);
                return;
            }

            if (!GetClientRect(gameHwnd, out RECT clientRect)) return;
            int clientW = Math.Max(200, clientRect.Right - clientRect.Left);
            int clientH = Math.Max(200, clientRect.Bottom - clientRect.Top);

            // Calibrate Unity logical top-bar height against the actual Windows monitor DPI & Unity pixel height
            float dpiScale = GetWindowDpiScale(gameHwnd);
            float ratioY = Screen.height > 0 ? (float)clientH / Screen.height : 1f;
            float scaledTop = topBarHeightPx * (Mathf.Abs(ratioY - 1f) > 0.05f ? ratioY : dpiScale);
            int topPx = Mathf.Clamp(Mathf.RoundToInt(scaledTop), 32, Math.Max(32, clientH - 120));
            int targetW = clientW;
            int targetH = Math.Max(120, clientH - topPx);

            RectInt desired;
            if (session.AppliedMode == StudioEmbedMode.NativeChild)
            {
                desired = new RectInt(0, topPx, targetW, targetH);
            }
            else
            {
                POINT topLeft = new POINT { X = 0, Y = topPx };
                ClientToScreen(gameHwnd, ref topLeft);
                desired = new RectInt(topLeft.X, topLeft.Y, targetW, targetH);
            }

            if (!IsWindowVisible(session.Hwnd))
                ShowWindow(session.Hwnd, SW_SHOWNOACTIVATE);

            if (desired.x != lastAppliedRect.x || desired.y != lastAppliedRect.y ||
                desired.width != lastAppliedRect.width || desired.height != lastAppliedRect.height)
            {
                lastAppliedRect = desired;
                if (session.AppliedMode == StudioEmbedMode.NativeChild)
                {
                    MoveWindow(session.Hwnd, desired.x, desired.y, desired.width, desired.height, true);
                }
                else
                {
                    SetWindowPos(session.Hwnd, HWND_TOP, desired.x, desired.y, desired.width, desired.height,
                        SWP_NOACTIVATE | SWP_SHOWWINDOW | SWP_NOOWNERZORDER);
                }
            }
        }

        public bool TryReattach(StudioScreenKind kind)
        {
            if (!IsWindowsPlatform) return false;
            if (!sessions.TryGetValue(kind, out var s)) return false;

            // Search all visible windows matching the studio's exe name
            s.PreLaunchWindows.Clear();
            IntPtr found = FindLaunchedStudioWindow(s);
            if (IsValidWindow(found))
            {
                s.Hwnd = found;
                SaveOriginalStyles(s);
                ApplyWindowMode(s, embedMode);
                lastAppliedRect = default;
                s.StatusText = StudioWorkspaceSync.StudioDisplayName(kind) + " re-attached (" + embedMode + ")";
                return true;
            }
            return false;
        }

        private bool LaunchStudio(StudioScreenKind kind, string exePath, out string message)
        {
            try
            {
                string saveDir = StudioWorkspaceSync.GetActiveSaveDirectory();
                string args = BuildLaunchArguments(kind, exePath, saveDir);

                var session = new StudioSession
                {
                    Kind = kind,
                    ExecutablePath = exePath,
                    ExpectedExeName = ResolveExpectedProcessExeName(kind, exePath),
                    LaunchTime = Time.unscaledTime,
                    StatusText = "Launching real " + StudioWorkspaceSync.StudioDisplayName(kind) + "..."
                };

                if (IsWindowsPlatform)
                    SnapshotVisibleWindows(session.PreLaunchWindows);

                bool useShell = exePath.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase) || !IsWindowsPlatform;
                var psi = new ProcessStartInfo
                {
                    FileName = exePath,
                    Arguments = args,
                    WorkingDirectory = saveDir,
                    UseShellExecute = useShell,
                    CreateNoWindow = exePath.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase)
                };

                // Point portable RStudio directly at bundled offline R + tidyverse library when present
                if (kind == StudioScreenKind.RStudio && !useShell)
                {
                    string bundledR = StudioWorkspaceSync.GetBundledRHomeDir();
                    if (!string.IsNullOrEmpty(bundledR))
                    {
                        string rBin = File.Exists(Path.Combine(bundledR, "bin", "x64", "R.exe"))
                            ? Path.Combine(bundledR, "bin", "x64", "R.exe")
                            : Path.Combine(bundledR, "bin", "R.exe");
                        psi.EnvironmentVariables["RSTUDIO_WHICH_R"] = rBin;
                        psi.EnvironmentVariables["R_HOME"] = bundledR;
                    }
                    string bundledRLib = StudioWorkspaceSync.GetBundledRLibraryDir();
                    if (!string.IsNullOrEmpty(bundledRLib))
                    {
                        psi.EnvironmentVariables["R_LIBS_USER"] = bundledRLib;
                    }
                }

                session.Process = Process.Start(psi);
                sessions[kind] = session;

                // Ensure all 13 VS Code language extensions are queued if using a fresh isolated extensions dir
                if (kind == StudioScreenKind.VSCode)
                    TryQueueVsCodeExtensionsIfEmpty(exePath);

                Log.Info("Launched real " + StudioWorkspaceSync.StudioDisplayName(kind) + ": \"" + exePath + "\" " + args);
                message = session.StatusText;
                return true;
            }
            catch (Exception ex)
            {
                message = "Failed to launch " + StudioWorkspaceSync.StudioDisplayName(kind) + ": " + ex.Message;
                Log.Warn(message);
                return false;
            }
        }

        private static string BuildLaunchArguments(StudioScreenKind kind, string exePath, string saveDir)
        {
            switch (kind)
            {
                case StudioScreenKind.VSCode:
                {
                    string userData = StudioWorkspaceSync.GetVsCodeUserDataDir();
                    string extDir = StudioWorkspaceSync.GetVsCodeExtensionsDir();
                    // --new-window + dedicated --user-data-dir guarantees a dedicated embeddable VS Code window
                    // while --extensions-dir loads all installed language extensions (Java, R, SQL, Python, C/C++, C#, Rust, Zig, JS).
                    return string.Format(
                        "--new-window --disable-workspace-trust --user-data-dir \"{0}\" --extensions-dir \"{1}\" \"{2}\"",
                        userData, extDir, saveDir);
                }
                case StudioScreenKind.RStudio:
                {
                    string rproj = StudioWorkspaceSync.GetRProjPath();
                    return File.Exists(rproj) ? "\"" + rproj + "\"" : "\"" + saveDir + "\"";
                }
                case StudioScreenKind.Beekeeper:
                {
                    string sqlite = StudioWorkspaceSync.GetSqlitePath();
                    return "\"" + sqlite + "\"";
                }
                default:
                    return "";
            }
        }

        private static void TryQueueVsCodeExtensionsIfEmpty(string codeExePath)
        {
            // Only log guidance — never make outbound network calls from inside the game process itself
            // (setup-studios.ps1 pre-installs all 13 official language extensions cleanly outside the game).
            try
            {
                string extDir = StudioWorkspaceSync.GetVsCodeExtensionsDir();
                if (!Directory.Exists(extDir) || Directory.GetDirectories(extDir).Length == 0)
                {
                    Log.Info("VS Code extensions dir is empty (" + extDir + "). Run setup-studios.ps1 to pre-install all 13 official language extensions.");
                }
            }
            catch { }
        }

        private static string ResolveExpectedProcessExeName(StudioScreenKind kind, string exePath)
        {
            if (kind == StudioScreenKind.VSCode) return "Code.exe";
            if (kind == StudioScreenKind.RStudio) return "rstudio.exe";
            string file = Path.GetFileName(exePath) ?? "";
            return string.IsNullOrEmpty(file) ? "Beekeeper Studio.exe" : file;
        }

        private IntPtr FindLaunchedStudioWindow(StudioSession session)
        {
            IntPtr matchedByPid = IntPtr.Zero;
            IntPtr matchedByImage = IntPtr.Zero;
            int targetPid = 0;
            try { if (session.Process != null && !session.Process.HasExited) targetPid = session.Process.Id; } catch { }

            string expectedExe = session.ExpectedExeName ?? "";

            EnumWindows((hWnd, lParam) =>
            {
                if (hWnd == gameHwnd) return true;
                if (session.PreLaunchWindows.Contains(hWnd)) return true;
                if (!IsWindowVisible(hWnd)) return true;
                if (GetWindowTextLength(hWnd) <= 0) return true;

                // Ignore tiny helper/tooltip/splash windows
                if (!GetWindowRect(hWnd, out RECT r)) return true;
                if (r.Right - r.Left < 240 || r.Bottom - r.Top < 160) return true;

                GetWindowThreadProcessId(hWnd, out uint pid);
                if (targetPid != 0 && (int)pid == targetPid)
                {
                    matchedByPid = hWnd;
                    return false;
                }

                // Electron (VS Code / Beekeeper / RStudio) frequently spawns a sibling main process
                string procExe = GetProcessExeName(pid);
                if (!string.IsNullOrEmpty(procExe) &&
                    (procExe.Equals(expectedExe, StringComparison.OrdinalIgnoreCase) ||
                     (session.Kind == StudioScreenKind.Beekeeper && procExe.IndexOf("beekeeper", StringComparison.OrdinalIgnoreCase) >= 0) ||
                     (session.Kind == StudioScreenKind.VSCode && procExe.IndexOf("Code", StringComparison.OrdinalIgnoreCase) >= 0) ||
                     (session.Kind == StudioScreenKind.RStudio && procExe.IndexOf("rstudio", StringComparison.OrdinalIgnoreCase) >= 0)))
                {
                    matchedByImage = hWnd;
                    return false;
                }

                return true;
            }, IntPtr.Zero);

            return matchedByPid != IntPtr.Zero ? matchedByPid : matchedByImage;
        }

        private void SaveOriginalStyles(StudioSession s)
        {
            if (s.StyleSaved || !IsValidWindow(s.Hwnd)) return;
            s.OriginalStyle = GetWindowLongPtrCompat(s.Hwnd, GWL_STYLE);
            s.OriginalExStyle = GetWindowLongPtrCompat(s.Hwnd, GWL_EXSTYLE);
            s.StyleSaved = true;
        }

        private void ApplyWindowMode(StudioSession s, StudioEmbedMode mode)
        {
            if (!IsWindowsPlatform || !IsValidWindow(s.Hwnd)) return;
            EnsureGameWindow();
            SaveOriginalStyles(s);

            if (mode == StudioEmbedMode.PopOut)
            {
                SetParent(s.Hwnd, IntPtr.Zero);
                SetWindowLongPtrCompat(s.Hwnd, GWLP_HWNDPARENT, IntPtr.Zero);
                SetWindowLongPtrCompat(s.Hwnd, GWL_STYLE, s.OriginalStyle);
                SetWindowLongPtrCompat(s.Hwnd, GWL_EXSTYLE, s.OriginalExStyle);
                SetWindowPos(s.Hwnd, IntPtr.Zero, 80, 60, 1280, 820,
                    SWP_FRAMECHANGED | SWP_SHOWWINDOW | SWP_NOZORDER);
                s.AppliedMode = StudioEmbedMode.PopOut;
                s.Embedded = false;
                return;
            }

            long origStyle = s.OriginalStyle.ToInt64();
            long stripped = origStyle & ~(WS_CAPTION | WS_THICKFRAME | WS_MINIMIZEBOX | WS_MAXIMIZEBOX | WS_SYSMENU);

            if (mode == StudioEmbedMode.NativeChild && IsValidWindow(gameHwnd))
            {
                SetWindowLongPtrCompat(s.Hwnd, GWLP_HWNDPARENT, IntPtr.Zero);
                long childStyle = (stripped & ~WS_POPUP) | WS_CHILD | WS_VISIBLE;
                SetWindowLongPtrCompat(s.Hwnd, GWL_STYLE, new IntPtr(childStyle));
                SetParent(s.Hwnd, gameHwnd);
                SetWindowPos(s.Hwnd, IntPtr.Zero, 0, 42, 800, 600, SWP_FRAMECHANGED | SWP_SHOWWINDOW);
                s.AppliedMode = StudioEmbedMode.NativeChild;
                s.Embedded = true;
            }
            else
            {
                // DockedOverlay: borderless WS_POPUP owned by gameHwnd — full Chromium/Qt GPU acceleration!
                SetParent(s.Hwnd, IntPtr.Zero);
                long popupStyle = (stripped & ~WS_CHILD) | WS_POPUP | WS_VISIBLE;
                SetWindowLongPtrCompat(s.Hwnd, GWL_STYLE, new IntPtr(popupStyle));
                if (IsValidWindow(gameHwnd))
                    SetWindowLongPtrCompat(s.Hwnd, GWLP_HWNDPARENT, gameHwnd);
                SetWindowPos(s.Hwnd, HWND_TOP, 0, 42, 800, 600, SWP_FRAMECHANGED | SWP_SHOWWINDOW);
                s.AppliedMode = StudioEmbedMode.DockedOverlay;
                s.Embedded = true;
            }
        }

        private static void SnapshotVisibleWindows(HashSet<IntPtr> set)
        {
            set.Clear();
            EnumWindows((hWnd, lParam) =>
            {
                if (IsWindowVisible(hWnd)) set.Add(hWnd);
                return true;
            }, IntPtr.Zero);
        }

        private static bool IsValidWindow(IntPtr hWnd) => hWnd != IntPtr.Zero && IsWindowsPlatform && IsWindow(hWnd);

        private static string GetProcessExeName(uint pid)
        {
            IntPtr hProc = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
            if (hProc == IntPtr.Zero) return null;
            try
            {
                var sb = new StringBuilder(512);
                int cap = sb.Capacity;
                if (QueryFullProcessImageName(hProc, 0, sb, ref cap))
                    return Path.GetFileName(sb.ToString());
            }
            catch { }
            finally { CloseHandle(hProc); }
            return null;
        }

        public void Dispose()
        {
            if (!IsWindowsPlatform) return;
            foreach (var s in sessions.Values)
            {
                try
                {
                    if (IsValidWindow(s.Hwnd))
                    {
                        if (StudioWorkspaceSync.CloseStudiosOnExit)
                        {
                            PostMessage(s.Hwnd, WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
                        }
                        else
                        {
                            ApplyWindowMode(s, StudioEmbedMode.PopOut);
                        }
                    }
                }
                catch { }
            }
            sessions.Clear();
        }

        // ------------------------------------------------------------------ Win32 P/Invoke

        private const int GWL_STYLE = -16;
        private const int GWL_EXSTYLE = -20;
        private const int GWLP_HWNDPARENT = -8;

        private const long WS_CAPTION = 0x00C00000L;
        private const long WS_THICKFRAME = 0x00040000L;
        private const long WS_MINIMIZEBOX = 0x00020000L;
        private const long WS_MAXIMIZEBOX = 0x00010000L;
        private const long WS_SYSMENU = 0x00080000L;
        private const long WS_CHILD = 0x40000000L;
        private const long WS_POPUP = 0x80000000L;
        private const long WS_VISIBLE = 0x10000000L;

        private const int SW_HIDE = 0;
        private const int SW_SHOW = 5;
        private const int SW_SHOWNOACTIVATE = 4;

        private const uint SWP_NOZORDER = 0x0004;
        private const uint SWP_NOACTIVATE = 0x0010;
        private const uint SWP_FRAMECHANGED = 0x0020;
        private const uint SWP_SHOWWINDOW = 0x0040;
        private const uint SWP_NOOWNERZORDER = 0x0200;

        private const uint WM_CLOSE = 0x0010;
        private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;

        private static readonly IntPtr HWND_TOP = IntPtr.Zero;

        private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT { public int Left, Top, Right, Bottom; }

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT { public int X, Y; }

        [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);
        [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr hWnd);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hWnd);
        [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hWnd);
        [DllImport("user32.dll")] private static extern IntPtr GetActiveWindow();
        [DllImport("user32.dll")] private static extern int GetWindowTextLength(IntPtr hWnd);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);
        [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);
        [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr hWnd, out RECT lpRect);
        [DllImport("user32.dll")] private static extern bool ClientToScreen(IntPtr hWnd, ref POINT lpPoint);
        [DllImport("user32.dll")] private static extern IntPtr SetParent(IntPtr hWndChild, IntPtr hWndNewParent);
        [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
        [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hWnd);
        [DllImport("user32.dll")] private static extern bool MoveWindow(IntPtr hWnd, int X, int Y, int nWidth, int nHeight, bool bRepaint);
        [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);
        [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll", EntryPoint = "GetWindowLong")] private static extern int GetWindowLong32(IntPtr hWnd, int nIndex);
        [DllImport("user32.dll", EntryPoint = "GetWindowLongPtr")] private static extern IntPtr GetWindowLongPtr64(IntPtr hWnd, int nIndex);
        [DllImport("user32.dll", EntryPoint = "SetWindowLong")] private static extern int SetWindowLong32(IntPtr hWnd, int nIndex, int dwNewLong);
        [DllImport("user32.dll", EntryPoint = "SetWindowLongPtr")] private static extern IntPtr SetWindowLongPtr64(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

        [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr OpenProcess(uint dwDesiredAccess, bool bInheritHandle, uint dwProcessId);
        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)] private static extern bool QueryFullProcessImageName(IntPtr hProcess, int dwFlags, StringBuilder lpExeName, ref int lpdwSize);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern bool CloseHandle(IntPtr hObject);

        [DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr hWnd);

        private static float GetWindowDpiScale(IntPtr hWnd)
        {
            try
            {
                if (hWnd == IntPtr.Zero) return 1f;
                uint dpi = GetDpiForWindow(hWnd);
                if (dpi >= 96 && dpi <= 480) return dpi / 96f;
            }
            catch { }
            return 1f;
        }

        private static IntPtr GetWindowLongPtrCompat(IntPtr hWnd, int nIndex) =>
            IntPtr.Size == 8 ? GetWindowLongPtr64(hWnd, nIndex) : new IntPtr(GetWindowLong32(hWnd, nIndex));

        private static IntPtr SetWindowLongPtrCompat(IntPtr hWnd, int nIndex, IntPtr newLong) =>
            IntPtr.Size == 8 ? SetWindowLongPtr64(hWnd, nIndex, newLong) : new IntPtr(SetWindowLong32(hWnd, nIndex, newLong.ToInt32()));
    }
}
