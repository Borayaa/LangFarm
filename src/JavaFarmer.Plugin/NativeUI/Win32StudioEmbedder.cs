// Win32 Native Window Embedder & Instant Pre-Warmer for Real VS Code, RStudio, and Beekeeper Studio
// 1. Pre-warms all three bundled studios silently in the background on game startup (0% opacity GPU warmup -> SW_HIDE)
//    so clicking any studio logo replaces the game screen INSTANTLY (0ms, zero "Launching..." card).
// 2. Locates the exact UnityWndClass game HWND (never BepInEx console), unmaximizes & strips all window chrome
//    and taskbar icons (WS_EX_TOOLWINDOW, no WS_EX_APPWINDOW), sets GWLP_HWNDPARENT = gameHwnd, and continuously
//    enforces bounds & styles every frame so Electron/Qt apps can NEVER escape into a separate window.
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
            public string SaveFolderName;
            public Process Process;
            public HashSet<IntPtr> PreLaunchWindows = new HashSet<IntPtr>();
            public IntPtr Hwnd = IntPtr.Zero;
            public IntPtr OriginalStyle;
            public IntPtr OriginalExStyle;
            public bool StyleSaved;
            public bool Embedded;
            public bool IsPrewarming;
            public bool PrewarmCloaked;
            public bool IsPrewarmed;
            public bool NeedsInitialFocus;
            public float PrewarmDoneTime;
            public float NextRepaintNudgeTime;
            public int RemainingRepaintNudges;
            public bool ForceSoftwareGpu;
            public bool SoftwareRetryAttempted;
            public int LastExitCode;
            public StudioEmbedMode AppliedMode;
            public float LaunchTime;
            public string StatusText = "";
        }

        private readonly Dictionary<StudioScreenKind, StudioSession> sessions =
            new Dictionary<StudioScreenKind, StudioSession>();

        private readonly Queue<StudioScreenKind> prewarmQueue = new Queue<StudioScreenKind>();
        private float nextPrewarmDequeueTime;
        private bool prewarmScheduled;

        private IntPtr gameHwnd = IntPtr.Zero;
        private StudioScreenKind currentActive = StudioScreenKind.None;
        private RectInt lastAppliedRect;
        private float lastTopBarPx = 36f;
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
                    ApplyWindowMode(s, EffectiveEmbedMode(s.Kind, embedMode), lastTopBarPx);
                    lastAppliedRect = default;
                }
            }
        }

        public static bool IsWindowsPlatform =>
            Application.platform == RuntimePlatform.WindowsPlayer ||
            Application.platform == RuntimePlatform.WindowsEditor ||
            Path.DirectorySeparatorChar == '\\';

        /// <summary>
        /// Electron/Chromium apps (VS Code, Beekeeper, modern RStudio) detach or break input under
        /// cross-process SetParent (NativeChild), so non-PopOut modes always use owned borderless
        /// DockedOverlay which seamlessly replaces the full game screen below the 36px top bar.
        /// </summary>
        public static StudioEmbedMode EffectiveEmbedMode(StudioScreenKind kind, StudioEmbedMode requested)
        {
            if (requested == StudioEmbedMode.PopOut) return StudioEmbedMode.PopOut;
            return StudioEmbedMode.DockedOverlay;
        }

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

        public bool IsPrewarmedReady(StudioScreenKind kind)
        {
            return sessions.TryGetValue(kind, out var s) && IsValidWindow(s.Hwnd) && !s.PrewarmCloaked;
        }

        private const float LaunchWaitTimeoutSeconds = 90f;
        private static bool? cachedIsWine;

        public static bool IsRunningUnderWine()
        {
            if (cachedIsWine.HasValue) return cachedIsWine.Value;
            if (!IsWindowsPlatform)
            {
                cachedIsWine = false;
                return false;
            }
            try
            {
                IntPtr hNtdll = GetModuleHandle("ntdll.dll");
                cachedIsWine = hNtdll != IntPtr.Zero && GetProcAddress(hNtdll, "wine_get_version") != IntPtr.Zero;
            }
            catch
            {
                cachedIsWine = false;
            }
            return cachedIsWine.Value;
        }

        public static bool IsUnpackedBeekeeperExecutable(string exePath)
        {
            if (string.IsNullOrWhiteSpace(exePath)) return false;
            try
            {
                string dir = Path.GetDirectoryName(exePath);
                if (string.IsNullOrEmpty(dir)) return false;
                return File.Exists(Path.Combine(dir, "resources", "app.asar"));
            }
            catch { return false; }
        }

        public static bool ShouldUseLayeredCloak(bool isWine)
        {
            // Under Wine/Proton (winex11/winewayland), WS_EX_LAYERED + LWA_ALPHA=0 corrupts
            // Chromium/Electron D3D/ANGLE child swapchains and leaves the viewport blank until resized.
            return !isWine;
        }

        private static bool IsProcessExited(Process proc, out int exitCode)
        {
            exitCode = 0;
            if (proc == null) return false;
            try
            {
                if (!proc.HasExited) return false;
                exitCode = proc.ExitCode;
                return true;
            }
            catch
            {
                return false;
            }
        }

        public bool IsLaunching(StudioScreenKind kind)
        {
            return sessions.TryGetValue(kind, out var s) && !IsValidWindow(s.Hwnd) &&
                   !IsProcessExited(s.Process, out _) &&
                   Time.unscaledTime - s.LaunchTime < LaunchWaitTimeoutSeconds;
        }

        /// <summary>
        /// Queues all bundled/installed studios to warm up silently in the background right after
        /// game boot so switching to VS Code, RStudio, or Beekeeper Studio is 0ms instantaneous.
        /// Staggered cleanly so 3 Electron apps do not stampede CPU and disk simultaneously.
        /// </summary>
        public void SchedulePrewarmAll()
        {
            if (!IsWindowsPlatform || prewarmScheduled) return;
            prewarmScheduled = true;
            prewarmQueue.Clear();
            prewarmQueue.Enqueue(StudioScreenKind.VSCode);
            prewarmQueue.Enqueue(StudioScreenKind.RStudio);
            prewarmQueue.Enqueue(StudioScreenKind.Beekeeper);
            nextPrewarmDequeueTime = Time.unscaledTime + 1.2f;
        }

        public void EnsureGameWindow()
        {
            if (!IsWindowsPlatform) return;
            if (IsValidWindow(gameHwnd) && !IsConsoleWindow(gameHwnd)) return;

            uint myPid = 0;
            try { myPid = (uint)Process.GetCurrentProcess().Id; } catch { }

            IntPtr bestUnity = IntPtr.Zero;
            int bestUnityArea = -1;
            IntPtr bestFallback = IntPtr.Zero;
            int bestFallbackArea = -1;

            if (myPid != 0)
            {
                EnumWindows((hWnd, lParam) =>
                {
                    if (!IsWindow(hWnd)) return true;
                    GetWindowThreadProcessId(hWnd, out uint pid);
                    if (pid != myPid) return true;

                    string cls = GetWindowClassName(hWnd);
                    if (string.Equals(cls, "ConsoleWindowClass", StringComparison.OrdinalIgnoreCase))
                        return true;

                    if (!GetWindowRect(hWnd, out RECT r)) return true;
                    int area = Math.Max(0, r.Right - r.Left) * Math.Max(0, r.Bottom - r.Top);

                    if (string.Equals(cls, "UnityWndClass", StringComparison.OrdinalIgnoreCase))
                    {
                        if (area > bestUnityArea)
                        {
                            bestUnity = hWnd;
                            bestUnityArea = area;
                        }
                    }
                    else if (IsWindowVisible(hWnd) && area > bestFallbackArea)
                    {
                        bestFallback = hWnd;
                        bestFallbackArea = area;
                    }
                    return true;
                }, IntPtr.Zero);
            }

            if (IsValidWindow(bestUnity))
            {
                gameHwnd = bestUnity;
                return;
            }
            if (IsValidWindow(bestFallback))
            {
                gameHwnd = bestFallback;
                return;
            }

            try
            {
                var p = Process.GetCurrentProcess();
                if (p != null && IsValidWindow(p.MainWindowHandle) && !IsConsoleWindow(p.MainWindowHandle))
                {
                    gameHwnd = p.MainWindowHandle;
                    return;
                }
            }
            catch { }

            try
            {
                IntPtr active = GetActiveWindow();
                if (IsValidWindow(active) && !IsConsoleWindow(active))
                    gameHwnd = active;
            }
            catch { }
        }

        private static bool IsConsoleWindow(IntPtr hWnd)
        {
            if (hWnd == IntPtr.Zero) return false;
            return string.Equals(GetWindowClassName(hWnd), "ConsoleWindowClass", StringComparison.OrdinalIgnoreCase);
        }

        private static void EnsureBorderlessIfExclusiveFullscreen()
        {
            try
            {
                if (Screen.fullScreenMode == FullScreenMode.ExclusiveFullScreen)
                {
                    Screen.fullScreenMode = FullScreenMode.FullScreenWindow;
                    Log.Info("Switched Exclusive Fullscreen to Borderless Windowed for seamless studio embedding.");
                }
            }
            catch { }
        }

        public void ResetForSaveSwitch()
        {
            HideAll();
            prewarmQueue.Clear();
            prewarmScheduled = false;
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

        public bool Activate(StudioScreenKind kind, out string message)
        {
            message = "";
            if (kind != StudioScreenKind.None)
                EnsureBorderlessIfExclusiveFullscreen();
            EnsureGameWindow();
            currentActive = kind;

            // Hide all other studio windows instantaneously (<1ms)
            foreach (var kv in sessions)
            {
                if (kv.Key != kind && IsValidWindow(kv.Value.Hwnd))
                {
                    if (kv.Value.AppliedMode != StudioEmbedMode.PopOut && !kv.Value.PrewarmCloaked)
                        ShowWindow(kv.Value.Hwnd, SW_HIDE);
                }
            }

            if (kind == StudioScreenKind.None)
            {
                if (IsValidWindow(gameHwnd))
                    SetForegroundWindow(gameHwnd);
                return true;
            }

            // Instant 0ms reveal if already pre-warmed / attached!
            if (sessions.TryGetValue(kind, out var existing))
            {
                existing.IsPrewarming = false;
                existing.NeedsInitialFocus = true;

                if (IsValidWindow(existing.Hwnd))
                {
                    if (existing.PrewarmCloaked)
                        RemovePrewarmCloak(existing);

                    var effMode = EffectiveEmbedMode(kind, embedMode);
                    ApplyWindowMode(existing, effMode, lastTopBarPx);
                    SnapWindowToGameViewport(existing, lastTopBarPx, activateFocus: true);
                    if (effMode != StudioEmbedMode.PopOut)
                    {
                        ScheduleRepaintNudges(existing);
                        if (TryComputeCurrentViewportRect(lastTopBarPx, out RectInt revealRect))
                            ForceChromiumRepaintNudge(existing.Hwnd, revealRect);
                    }
                    existing.NeedsInitialFocus = false;
                    existing.StatusText = "";
                    message = "";
                    return true;
                }

                // If the studio process already exited (crashed or manually closed), clear it and relaunch immediately
                // instead of locking the user out for 90 seconds!
                bool exited = IsProcessExited(existing.Process, out int exitCode);
                bool isNsisWrapperExit = exited && exitCode == 0 &&
                    kind == StudioScreenKind.Beekeeper && !IsUnpackedBeekeeperExecutable(existing.ExecutablePath);
                if (exited && !isNsisWrapperExit)
                {
                    Log.Warn(StudioWorkspaceSync.StudioDisplayName(kind) + " exited (code " + exitCode + "); relaunching.");
                    sessions.Remove(kind);
                }
                else if (Time.unscaledTime - existing.LaunchTime < LaunchWaitTimeoutSeconds)
                {
                    // Already booting in background prewarm — do NOT spawn a second copy!
                    existing.StatusText = "Opening " + StudioWorkspaceSync.StudioDisplayName(kind) + "...";
                    message = existing.StatusText;
                    return true;
                }
                else
                {
                    sessions.Remove(kind);
                }
            }

            string exe = StudioWorkspaceSync.FindExecutable(kind);
            if (string.IsNullOrEmpty(exe))
            {
                message = StudioWorkspaceSync.StudioDisplayName(kind) + " not bundled in this build.";
                return false;
            }

            return LaunchStudio(kind, exe, prewarm: false, forceSoftwareGpu: false, out message);
        }

        public void HideAll()
        {
            currentActive = StudioScreenKind.None;
            if (!IsWindowsPlatform) return;
            foreach (var s in sessions.Values)
            {
                if (IsValidWindow(s.Hwnd) && s.AppliedMode != StudioEmbedMode.PopOut && !s.PrewarmCloaked)
                    ShowWindow(s.Hwnd, SW_HIDE);
            }
            if (IsValidWindow(gameHwnd))
                SetForegroundWindow(gameHwnd);
        }

        /// <summary>
        /// Runs on EVERY frame (even while playing on the Farm!) to:
        /// 1. Drain the background prewarm queue so all 3 studios warm up silently in memory.
        /// 2. Capture and cloak prewarming studio HWNDs the instant Windows creates them (zero flash, zero focus steal).
        /// 3. Continuously enforce borderless game-screen replacement on the active studio so VS Code / RStudio / Beekeeper
        ///    can NEVER resize, maximize, re-add titlebars, or pop out into a separate window.
        /// </summary>
        public void Tick(float topBarHeightPx)
        {
            if (!IsWindowsPlatform) return;
            lastTopBarPx = topBarHeightPx > 16f ? topBarHeightPx : 36f;
            EnsureGameWindow();

            // 1. Dequeue next studio to pre-warm in the background (staggered 1.8s apart to avoid I/O & CPU stampede)
            if (prewarmQueue.Count > 0 && Time.unscaledTime >= nextPrewarmDequeueTime && IsValidWindow(gameHwnd))
            {
                var nextKind = prewarmQueue.Dequeue();
                nextPrewarmDequeueTime = Time.unscaledTime + 1.8f;
                if (!sessions.ContainsKey(nextKind))
                {
                    string exe = StudioWorkspaceSync.FindExecutable(nextKind);
                    if (!string.IsNullOrEmpty(exe))
                        LaunchStudio(nextKind, exe, prewarm: true, forceSoftwareGpu: false, out _);
                }
            }

            if (sessions.Count == 0) return;

            bool hasViewport = TryComputeCurrentViewportRect(lastTopBarPx, out RectInt viewportRect);

            // 2. Service all sessions (prewarming + background + active)
            List<StudioScreenKind> retrySoftwareKinds = null;
            foreach (var kv in sessions)
            {
                var session = kv.Value;
                bool isActive = session.Kind == currentActive;

                if (!IsValidWindow(session.Hwnd))
                {
                    IntPtr found = FindLaunchedStudioWindow(session);
                    if (IsValidWindow(found))
                    {
                        session.Hwnd = found;
                        SaveOriginalStyles(session);
                        GetWindowThreadProcessId(found, out uint studioPid);
                        if (studioPid != 0)
                            StudioMemoryPreloader.ProtectStudioProcessWorkingSet(studioPid);

                        if (isActive)
                        {
                            session.IsPrewarming = false;
                            session.PrewarmCloaked = false;
                            var effMode = EffectiveEmbedMode(session.Kind, embedMode);
                            ApplyWindowMode(session, effMode, lastTopBarPx);
                            if (effMode != StudioEmbedMode.PopOut && hasViewport)
                            {
                                SnapWindowToRect(session, viewportRect, activateFocus: true);
                                ScheduleRepaintNudges(session);
                                ForceChromiumRepaintNudge(session.Hwnd, viewportRect);
                            }
                            session.NeedsInitialFocus = false;
                            session.StatusText = "";
                            Log.Info("Embedded real " + StudioWorkspaceSync.StudioDisplayName(session.Kind) + " HWND=0x" + found.ToString("X"));
                        }
                        else
                        {
                            // Background pre-warm capture: cloak/park cleanly & return focus to game
                            BeginPrewarmCloak(session, hasViewport ? viewportRect : new RectInt(0, 36, 1280, 720));
                            Log.Info("Pre-warmed real " + StudioWorkspaceSync.StudioDisplayName(session.Kind) + " silently HWND=0x" + found.ToString("X"));
                        }
                    }
                    else if (IsProcessExited(session.Process, out int exitCode))
                    {
                        bool isNsisWrapperExit = exitCode == 0 &&
                            session.Kind == StudioScreenKind.Beekeeper &&
                            !IsUnpackedBeekeeperExecutable(session.ExecutablePath);
                        if (!isNsisWrapperExit)
                        {
                            session.LastExitCode = exitCode;
                            if (!session.SoftwareRetryAttempted && isActive && !string.IsNullOrEmpty(session.ExecutablePath))
                            {
                                session.SoftwareRetryAttempted = true;
                                Log.Warn(StudioWorkspaceSync.StudioDisplayName(session.Kind) + " exited early (code " + exitCode + "); retrying with software rendering (--disable-gpu).");
                                if (retrySoftwareKinds == null) retrySoftwareKinds = new List<StudioScreenKind>();
                                retrySoftwareKinds.Add(session.Kind);
                            }
                            else
                            {
                                session.StatusText = StudioWorkspaceSync.StudioDisplayName(session.Kind) + " exited (code " + exitCode + ") — click tab to retry";
                            }
                        }
                    }
                    continue;
                }

                // Background / inactive studio maintenance
                if (!isActive)
                {
                    if (session.PrewarmCloaked)
                    {
                        // Never let a prewarming studio steal keyboard/mouse focus from the game
                        if (GetForegroundWindow() == session.Hwnd && IsValidWindow(gameHwnd))
                            SetForegroundWindow(gameHwnd);

                        if (Time.unscaledTime >= session.PrewarmDoneTime)
                        {
                            FinishPrewarmCloakToHidden(session);
                        }
                        else if (hasViewport)
                        {
                            // Keep cloaked window parked invisibly behind everything while renderer warms up
                            EnsureCloakedGeometry(session, viewportRect);
                        }
                    }
                    else if (session.AppliedMode != StudioEmbedMode.PopOut && IsWindowVisible(session.Hwnd))
                    {
                        ShowWindow(session.Hwnd, SW_HIDE);
                    }
                    continue;
                }

                // Active studio maintenance: guarantee 100% seamless game-screen replacement
                if (session.PrewarmCloaked)
                {
                    RemovePrewarmCloak(session);
                    ScheduleRepaintNudges(session);
                }

                if (session.AppliedMode == StudioEmbedMode.PopOut)
                    continue;

                if (!IsValidWindow(gameHwnd) || IsIconic(gameHwnd))
                {
                    if (IsWindowVisible(session.Hwnd))
                        ShowWindow(session.Hwnd, SW_HIDE);
                    continue;
                }

                if (!hasViewport) continue;

                // Continuously inspect ACTUAL OS rect, style, owner, and maximized state to defeat Electron drift!
                bool visible = IsWindowVisible(session.Hwnd);
                bool zoomed = IsZoomed(session.Hwnd);
                long curStyle = GetWindowLongPtrCompat(session.Hwnd, GWL_STYLE).ToInt64();
                long curExStyle = GetWindowLongPtrCompat(session.Hwnd, GWL_EXSTYLE).ToInt64();
                IntPtr curOwner = GetWindowLongPtrCompat(session.Hwnd, GWLP_HWNDPARENT);
                GetWindowRect(session.Hwnd, out RECT actual);

                bool drifted = !visible || !session.Embedded || HasStyleOrRectDrifted(
                    actual.Left, actual.Top, actual.Right - actual.Left, actual.Bottom - actual.Top,
                    viewportRect.x, viewportRect.y, viewportRect.width, viewportRect.height,
                    curStyle, curExStyle, curOwner == gameHwnd, zoomed);

                if (drifted)
                {
                    if (zoomed || IsIconic(session.Hwnd))
                        ShowWindow(session.Hwnd, SW_RESTORE);

                    ApplyBorderlessDockedStyles(session);
                    SnapWindowToRect(session, viewportRect, activateFocus: session.NeedsInitialFocus);
                    ForceChromiumRepaintNudge(session.Hwnd, viewportRect);
                    session.NeedsInitialFocus = false;
                }
                else if (session.RemainingRepaintNudges > 0 && Time.unscaledTime >= session.NextRepaintNudgeTime)
                {
                    // Automatic 1px WM_SIZE resize-nudge so Electron/Chromium (VS Code, RStudio, Beekeeper)
                    // immediately paints under Wine/Proton without requiring manual user window resizing!
                    ForceChromiumRepaintNudge(session.Hwnd, viewportRect);
                    session.RemainingRepaintNudges--;
                    session.NextRepaintNudgeTime = Time.unscaledTime + (session.RemainingRepaintNudges >= 2 ? 0.45f : 0.85f);
                }
            }

            if (retrySoftwareKinds != null)
            {
                foreach (var k in retrySoftwareKinds)
                {
                    if (sessions.TryGetValue(k, out var dead) && !string.IsNullOrEmpty(dead.ExecutablePath))
                    {
                        LaunchStudio(k, dead.ExecutablePath, prewarm: false, forceSoftwareGpu: true, out _);
                        if (sessions.TryGetValue(k, out var relaunched))
                            relaunched.SoftwareRetryAttempted = true;
                    }
                }
            }
        }

        public bool TryReattach(StudioScreenKind kind)
        {
            if (!IsWindowsPlatform) return false;
            if (!sessions.TryGetValue(kind, out var s))
            {
                string exe = StudioWorkspaceSync.FindExecutable(kind) ?? "";
                s = new StudioSession
                {
                    Kind = kind,
                    ExecutablePath = exe,
                    ExpectedExeName = ResolveExpectedProcessExeName(kind, exe),
                    SaveFolderName = Path.GetFileName(StudioWorkspaceSync.GetActiveSaveDirectory().TrimEnd('\\', '/')) ?? "",
                    LaunchTime = Time.unscaledTime
                };
                sessions[kind] = s;
            }

            s.PreLaunchWindows.Clear();
            IntPtr found = FindLaunchedStudioWindow(s);
            if (IsValidWindow(found))
            {
                s.Hwnd = found;
                SaveOriginalStyles(s);
                if (s.PrewarmCloaked) RemovePrewarmCloak(s);
                ApplyWindowMode(s, EffectiveEmbedMode(kind, embedMode), lastTopBarPx);
                SnapWindowToGameViewport(s, lastTopBarPx, activateFocus: true);
                s.StatusText = "";
                return true;
            }
            return false;
        }

        private bool LaunchStudio(StudioScreenKind kind, string exePath, bool prewarm, bool forceSoftwareGpu, out string message)
        {
            try
            {
                string saveDir = StudioWorkspaceSync.GetActiveSaveDirectory();
                string args = BuildLaunchArguments(kind, exePath, saveDir, IsRunningUnderWine(), IsUnpackedBeekeeperExecutable(exePath), forceSoftwareGpu);

                var session = new StudioSession
                {
                    Kind = kind,
                    ExecutablePath = exePath,
                    ExpectedExeName = ResolveExpectedProcessExeName(kind, exePath),
                    SaveFolderName = Path.GetFileName(saveDir.TrimEnd('\\', '/')) ?? "",
                    LaunchTime = Time.unscaledTime,
                    IsPrewarming = prewarm,
                    ForceSoftwareGpu = forceSoftwareGpu,
                    NeedsInitialFocus = !prewarm,
                    StatusText = prewarm ? "" : ("Opening " + StudioWorkspaceSync.StudioDisplayName(kind) + "...")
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

                if (kind == StudioScreenKind.VSCode)
                {
                    LiveFarmBridgeServer.EnsureStarted();
                    LiveFarmBridgeServer.WriteConnectionFile(saveDir);
                    StudioWorkspaceSync.EnsureVsCodeWorkspaceFiles(saveDir);
                    StudioWorkspaceSync.EnsureLanguageIntelliSenseStubs(saveDir);
                }

                if (!useShell)
                {
                    bool isWine = IsRunningUnderWine();
                    if (isWine)
                        psi.EnvironmentVariables["ELECTRON_DISABLE_SANDBOX"] = "1";

                    string bundledR = StudioWorkspaceSync.GetBundledRHomeDir();
                    string rBinDir = StudioWorkspaceSync.GetBundledRBinDir();
                    string bundledRLib = StudioWorkspaceSync.GetBundledRLibraryDir();
                    string bundledPyDir = StudioWorkspaceSync.GetBundledPythonDir();
                    string bundledPyExe = StudioWorkspaceSync.GetBundledPythonExePath();
                    string bundledUvDir = StudioWorkspaceSync.GetBundledUvDir();

                    if (kind == StudioScreenKind.RStudio || kind == StudioScreenKind.VSCode)
                    {
                        if (!string.IsNullOrEmpty(bundledR))
                            psi.EnvironmentVariables["R_HOME"] = bundledR;
                        if (!string.IsNullOrEmpty(bundledRLib))
                            psi.EnvironmentVariables["R_LIBS_USER"] = bundledRLib;

                        var prependDirs = new List<string>();
                        if (!string.IsNullOrEmpty(bundledPyDir))
                        {
                            prependDirs.Add(bundledPyDir);
                            string pyScripts = Path.Combine(bundledPyDir, "Scripts");
                            if (Directory.Exists(pyScripts)) prependDirs.Add(pyScripts);
                        }
                        if (!string.IsNullOrEmpty(bundledUvDir))
                            prependDirs.Add(bundledUvDir);
                        if (!string.IsNullOrEmpty(rBinDir))
                            prependDirs.Add(rBinDir);

                        if (prependDirs.Count > 0)
                        {
                            string existingPath = psi.EnvironmentVariables.ContainsKey("PATH")
                                ? psi.EnvironmentVariables["PATH"]
                                : (Environment.GetEnvironmentVariable("PATH") ?? "");
                            var toAdd = new List<string>();
                            foreach (var d in prependDirs)
                            {
                                if (existingPath.IndexOf(d, StringComparison.OrdinalIgnoreCase) < 0)
                                    toAdd.Add(d);
                            }
                            if (toAdd.Count > 0)
                                psi.EnvironmentVariables["PATH"] = string.Join(Path.PathSeparator.ToString(), toAdd) + Path.PathSeparator + existingPath;
                        }

                        if (!string.IsNullOrEmpty(bundledPyExe))
                        {
                            psi.EnvironmentVariables["UV_PYTHON"] = bundledPyExe;
                            psi.EnvironmentVariables["UV_PYTHON_DOWNLOADS"] = "never";
                            psi.EnvironmentVariables["RETICULATE_PYTHON"] = bundledPyExe;
                            psi.EnvironmentVariables["PYTHONIOENCODING"] = "utf-8";
                        }
                    }

                    if (kind == StudioScreenKind.RStudio)
                    {
                        StudioWorkspaceSync.EnsureRStudioDesktopIni();
                        string rTerm = StudioWorkspaceSync.GetBundledRTermPath();
                        if (!string.IsNullOrEmpty(rTerm))
                            psi.EnvironmentVariables["RSTUDIO_WHICH_R"] = rTerm;

                        string rsData = StudioWorkspaceSync.GetRStudioDataDir();
                        psi.EnvironmentVariables["RSTUDIO_CONFIG_HOME"] = rsData;
                        psi.EnvironmentVariables["RSTUDIO_DATA_HOME"] = rsData;
                        psi.EnvironmentVariables["RSTUDIO_DISABLE_CHECK_FOR_UPDATES"] = "1";
                    }
                    else if (kind == StudioScreenKind.Beekeeper && IsUnpackedBeekeeperExecutable(exePath))
                    {
                        string bkData = StudioWorkspaceSync.GetBeekeeperDataDir();
                        psi.EnvironmentVariables["PORTABLE_EXECUTABLE_DIR"] = bkData;
                    }
                }

                session.Process = Process.Start(psi);
                sessions[kind] = session;

                Log.Info((prewarm ? "Pre-warming " : "Launched ") + StudioWorkspaceSync.StudioDisplayName(kind) + ": \"" + exePath + "\" " + args);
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

        public static string BuildLaunchArguments(
            StudioScreenKind kind,
            string exePath,
            string saveDir,
            bool isWine,
            bool isUnpackedBeekeeper)
        {
            return BuildLaunchArguments(kind, exePath, saveDir, isWine, isUnpackedBeekeeper, forceSoftwareGpu: false);
        }

        public static string BuildLaunchArguments(
            StudioScreenKind kind,
            string exePath,
            string saveDir,
            bool isWine,
            bool isUnpackedBeekeeper,
            bool forceSoftwareGpu)
        {
            string wineSandboxFlags = isWine ? "--no-sandbox --disable-gpu-sandbox " : "";
            string softwareGpuFlags = forceSoftwareGpu ? "--disable-gpu --disable-gpu-compositing " : "";
            switch (kind)
            {
                case StudioScreenKind.VSCode:
                {
                    string userData = StudioWorkspaceSync.GetVsCodeUserDataDir();
                    string extDir = StudioWorkspaceSync.GetVsCodeExtensionsDir();
                    // Disable vscjava.vscode-java-debug & java-test (keep redhat.java IntelliSense!)
                    // so clicking VS Code's top-right Play button never spawns a broken OpenJDK JVM
                    // ("Could not find or load main class main") and always runs in The Farmer Was Replaced.
                    return string.Format(
                        "{0}{1}--new-window --disable-workspace-trust --disable-extension vscjava.vscode-java-debug --disable-extension vscjava.vscode-java-test --user-data-dir \"{2}\" --extensions-dir \"{3}\" \"{4}\"",
                        wineSandboxFlags, softwareGpuFlags, userData, extDir, saveDir);
                }
                case StudioScreenKind.RStudio:
                {
                    string rproj = StudioWorkspaceSync.GetRProjPath();
                    string target = File.Exists(rproj) ? "\"" + rproj + "\"" : "\"" + saveDir + "\"";
                    return wineSandboxFlags + softwareGpuFlags + target;
                }
                case StudioScreenKind.Beekeeper:
                {
                    // Beekeeper Studio 5.x/6.x (Electron 32+) frequently stalls its GPU process under Wine/Proton
                    // before showing BrowserWindow unless --disable-gpu --disable-gpu-compositing is set.
                    string bkFlags = (isWine || forceSoftwareGpu)
                        ? "--no-sandbox --disable-gpu-sandbox --disable-gpu --disable-gpu-compositing "
                        : "";
                    string sqlite = StudioWorkspaceSync.GetSqlitePath();
                    if (isUnpackedBeekeeper)
                    {
                        string bkData = StudioWorkspaceSync.GetBeekeeperDataDir();
                        return string.Format("{0}--user-data-dir=\"{1}\" \"{2}\"", bkFlags, bkData, sqlite);
                    }
                    // Single-file NSIS portable wrapper: avoid invalid --user-data-dir flags that can stall NSIS extraction
                    return string.Format("{0}\"{1}\"", bkFlags, sqlite);
                }
                default:
                    return "";
            }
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
            int targetPid = 0;
            try { if (session.Process != null && !session.Process.HasExited) targetPid = session.Process.Id; } catch { }

            var claimedByOther = new HashSet<IntPtr>();
            foreach (var kv in sessions)
            {
                if (kv.Key != session.Kind && kv.Value.Hwnd != IntPtr.Zero)
                    claimedByOther.Add(kv.Value.Hwnd);
            }

            IntPtr bestHwnd = IntPtr.Zero;
            int bestScore = 0;

            EnumWindows((hWnd, lParam) =>
            {
                if (hWnd == gameHwnd || claimedByOther.Contains(hWnd)) return true;
                if (!IsWindowVisible(hWnd)) return true;
                if (GetWindow(hWnd, GW_OWNER) != IntPtr.Zero) return true;
                if (IsWindowCloaked(hWnd)) return true;

                if (!GetWindowRect(hWnd, out RECT r)) return true;
                int w = r.Right - r.Left;
                int h = r.Bottom - r.Top;
                if (w < 240 || h < 160) return true;

                GetWindowThreadProcessId(hWnd, out uint pid);
                string title = GetWindowTitleText(hWnd);
                string cls = GetWindowClassName(hWnd);
                string procExe = GetProcessExeName(pid) ?? "";

                bool pidMatches = targetPid != 0 && (int)pid == targetPid;
                bool isNewWindow = !session.PreLaunchWindows.Contains(hWnd);

                int score = ScoreCandidateWindow(
                    session.Kind,
                    session.ExpectedExeName,
                    session.SaveFolderName,
                    procExe,
                    title,
                    cls,
                    w,
                    h,
                    pidMatches,
                    isNewWindow);

                if (score > bestScore)
                {
                    bestScore = score;
                    bestHwnd = hWnd;
                }

                return true;
            }, IntPtr.Zero);

            return bestHwnd;
        }

        /// <summary>
        /// Pure deterministic candidate scorer for Win32 window capture. Returns 0 for non-matching
        /// windows and higher positive scores for exact main studio windows (unit & fuzz tested).
        /// </summary>
        public static int ScoreCandidateWindow(
            StudioScreenKind kind,
            string expectedExe,
            string saveFolderName,
            string procExe,
            string title,
            string className,
            int width,
            int height,
            bool pidMatches,
            bool isNewWindow)
        {
            if (width < 240 || height < 160) return 0;

            string exeLower = (procExe ?? "").ToLowerInvariant();
            string titleLower = (title ?? "").ToLowerInvariant();
            string clsLower = (className ?? "").ToLowerInvariant();
            string expLower = (expectedExe ?? "").ToLowerInvariant();
            string saveLower = (saveFolderName ?? "").ToLowerInvariant();

            if (clsLower == "consolewindowclass" || clsLower == "unitywndclass" || clsLower == "shell_traywnd")
                return 0;

            bool exeMatch = false;
            bool titleMatch = false;

            if (kind == StudioScreenKind.VSCode)
            {
                exeMatch = exeLower == "code.exe" || exeLower == "code - insiders.exe" ||
                           (!string.IsNullOrEmpty(expLower) && exeLower == expLower);
                titleMatch = titleLower.Contains("visual studio code");
            }
            else if (kind == StudioScreenKind.RStudio)
            {
                exeMatch = exeLower.Contains("rstudio");
                titleMatch = titleLower.Contains("rstudio");
            }
            else if (kind == StudioScreenKind.Beekeeper)
            {
                exeMatch = exeLower.Contains("beekeeper");
                titleMatch = titleLower.Contains("beekeeper");
            }

            if (!pidMatches && !exeMatch && !titleMatch)
                return 0;

            // Ignore pre-existing windows UNLESS they explicitly show our save folder (e.g. VS Code single-instance reuse)
            bool hasSaveInTitle = !string.IsNullOrEmpty(saveLower) && titleLower.Contains(saveLower);
            if (!isNewWindow && !hasSaveInTitle && !pidMatches)
                return 0;

            int score = 100;
            if (isNewWindow) score += 500;
            if (pidMatches) score += 350;
            if (exeMatch) score += 250;
            if (titleMatch) score += 220;
            if (hasSaveInTitle) score += 180;
            if (clsLower == "chrome_widgetwin_1") score += 160;
            else if (clsLower.StartsWith("qt")) score += 120;
            else if (clsLower == "chrome_widgetwin_0") score -= 80; // Helper/hidden Electron host
            if (string.IsNullOrWhiteSpace(title)) score -= 60;
            score += Math.Min(100, (width * height) / 20000);

            return Math.Max(1, score);
        }

        // ------------------------------------------------------------------ Pre-Warm Cloaking & Chromium Repaint Nudges

        private static void ScheduleRepaintNudges(StudioSession s)
        {
            if (s == null) return;
            s.RemainingRepaintNudges = 3;
            s.NextRepaintNudgeTime = Time.unscaledTime + 0.18f;
        }

        /// <summary>
        /// Forces Electron/Chromium/Qt to receive a genuine WM_SIZE dimension transition (W-1 -> W)
        /// and redraw every child Chrome_RenderWidgetHostHWND surface. Fixes blank grey viewports
        /// under Wine/Proton when stripping window chrome or un-hiding pre-warmed studios.
        /// </summary>
        private static void ForceChromiumRepaintNudge(IntPtr hwnd, RectInt desired)
        {
            if (!IsValidWindow(hwnd)) return;
            int nudgeW = Math.Max(200, desired.width - 1);
            uint nudgeFlags = SWP_NOACTIVATE | SWP_NOZORDER | SWP_FRAMECHANGED | SWP_SHOWWINDOW;
            SetWindowPos(hwnd, IntPtr.Zero, desired.x, desired.y, nudgeW, desired.height, nudgeFlags);
            SetWindowPos(hwnd, IntPtr.Zero, desired.x, desired.y, desired.width, desired.height, nudgeFlags);
            RedrawWindow(hwnd, IntPtr.Zero, IntPtr.Zero, RDW_INVALIDATE | RDW_ERASE | RDW_ALLCHILDREN | RDW_UPDATENOW | RDW_FRAME);
            try
            {
                EnumChildWindows(hwnd, (child, _) =>
                {
                    if (IsWindow(child))
                        RedrawWindow(child, IntPtr.Zero, IntPtr.Zero, RDW_INVALIDATE | RDW_ERASE | RDW_UPDATENOW);
                    return true;
                }, IntPtr.Zero);
            }
            catch { }
        }

        private void BeginPrewarmCloak(StudioSession s, RectInt rect)
        {
            if (!IsValidWindow(s.Hwnd)) return;

            if (IsZoomed(s.Hwnd) || IsIconic(s.Hwnd))
                ShowWindow(s.Hwnd, SW_RESTORE);

            bool useLayered = ShouldUseLayeredCloak(IsRunningUnderWine());
            long style = StripFrameStyle(s.OriginalStyle.ToInt64(), StudioEmbedMode.DockedOverlay);
            long ex = StripFrameExStyle(s.OriginalExStyle.ToInt64(), StudioEmbedMode.DockedOverlay);
            if (useLayered)
                ex |= WS_EX_LAYERED | WS_EX_TRANSPARENT;

            SetParent(s.Hwnd, IntPtr.Zero);
            SetWindowLongPtrCompat(s.Hwnd, GWLP_HWNDPARENT, IntPtr.Zero);
            SetWindowLongPtrCompat(s.Hwnd, GWL_STYLE, new IntPtr(style));
            SetWindowLongPtrCompat(s.Hwnd, GWL_EXSTYLE, new IntPtr(ex));
            if (useLayered)
                SetLayeredWindowAttributes(s.Hwnd, 0, 0, LWA_ALPHA);
            SetSquareWindowCorners(s.Hwnd, true);

            SetWindowPos(s.Hwnd, HWND_BOTTOM, rect.x, rect.y, rect.width, rect.height,
                SWP_NOACTIVATE | SWP_FRAMECHANGED | SWP_SHOWWINDOW);

            if (GetForegroundWindow() == s.Hwnd && IsValidWindow(gameHwnd))
                SetForegroundWindow(gameHwnd);

            s.PrewarmCloaked = true;
            s.PrewarmDoneTime = Time.unscaledTime + (useLayered ? 2.4f : 1.2f);
            s.AppliedMode = StudioEmbedMode.DockedOverlay;
            s.Embedded = true;
        }

        private void EnsureCloakedGeometry(StudioSession s, RectInt rect)
        {
            if (!IsValidWindow(s.Hwnd)) return;
            bool useLayered = ShouldUseLayeredCloak(IsRunningUnderWine());
            if (useLayered)
            {
                long curEx = GetWindowLongPtrCompat(s.Hwnd, GWL_EXSTYLE).ToInt64();
                if ((curEx & (WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW)) != (WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW))
                {
                    long ex = StripFrameExStyle(s.OriginalExStyle.ToInt64(), StudioEmbedMode.DockedOverlay)
                              | WS_EX_LAYERED | WS_EX_TRANSPARENT;
                    SetWindowLongPtrCompat(s.Hwnd, GWL_EXSTYLE, new IntPtr(ex));
                    SetLayeredWindowAttributes(s.Hwnd, 0, 0, LWA_ALPHA);
                }
            }
            if (IsZoomed(s.Hwnd))
                ShowWindow(s.Hwnd, SW_RESTORE);

            GetWindowRect(s.Hwnd, out RECT actual);
            if (Math.Abs(actual.Left - rect.x) > 4 || Math.Abs(actual.Top - rect.y) > 4 ||
                Math.Abs((actual.Right - actual.Left) - rect.width) > 4 ||
                Math.Abs((actual.Bottom - actual.Top) - rect.height) > 4)
            {
                SetWindowPos(s.Hwnd, HWND_BOTTOM, rect.x, rect.y, rect.width, rect.height,
                    SWP_NOACTIVATE | SWP_FRAMECHANGED);
            }
        }

        private void FinishPrewarmCloakToHidden(StudioSession s)
        {
            if (!IsValidWindow(s.Hwnd)) return;
            ShowWindow(s.Hwnd, SW_HIDE);
            RemovePrewarmCloak(s);
            if (IsValidWindow(gameHwnd))
                SetWindowLongPtrCompat(s.Hwnd, GWLP_HWNDPARENT, gameHwnd);
            s.IsPrewarmed = true;
            s.IsPrewarming = false;
        }

        private void RemovePrewarmCloak(StudioSession s)
        {
            s.PrewarmCloaked = false;
            if (!IsValidWindow(s.Hwnd)) return;
            if (ShouldUseLayeredCloak(IsRunningUnderWine()))
                SetLayeredWindowAttributes(s.Hwnd, 0, 255, LWA_ALPHA);
            long ex = StripFrameExStyle(s.OriginalExStyle.ToInt64(), StudioEmbedMode.DockedOverlay);
            SetWindowLongPtrCompat(s.Hwnd, GWL_EXSTYLE, new IntPtr(ex));
            RedrawWindow(s.Hwnd, IntPtr.Zero, IntPtr.Zero, RDW_INVALIDATE | RDW_ERASE | RDW_ALLCHILDREN | RDW_UPDATENOW | RDW_FRAME);
        }

        // ------------------------------------------------------------------ Style & Geometry Math (Pure + Testable)

        public static long StripFrameStyle(long origStyle, StudioEmbedMode mode)
        {
            long stripped = origStyle & ~(WS_CAPTION | WS_THICKFRAME | WS_BORDER | WS_DLGFRAME |
                                          WS_MINIMIZEBOX | WS_MAXIMIZEBOX | WS_SYSMENU |
                                          WS_MAXIMIZE | WS_MINIMIZE);
            if (mode == StudioEmbedMode.NativeChild)
                return (stripped & ~WS_POPUP) | WS_CHILD | WS_CLIPSIBLINGS | WS_VISIBLE;
            return (stripped & ~WS_CHILD) | WS_POPUP | WS_VISIBLE;
        }

        public static long StripFrameExStyle(long origExStyle, StudioEmbedMode mode)
        {
            long stripped = origExStyle & ~(WS_EX_WINDOWEDGE | WS_EX_CLIENTEDGE | WS_EX_DLGMODALFRAME |
                                            WS_EX_STATICEDGE | WS_EX_APPWINDOW | WS_EX_LAYERED | WS_EX_TRANSPARENT);
            if (mode != StudioEmbedMode.PopOut)
                stripped |= WS_EX_TOOLWINDOW;
            return stripped;
        }

        public static RectInt ComputeDockedRect(
            int clientScreenX, int clientScreenY, int clientW, int clientH,
            int screenPixelH, float topBarHeightPx, float dpiScale, bool nativeChild)
        {
            int safeW = Math.Max(200, clientW);
            int safeH = Math.Max(200, clientH);
            float ratioY = screenPixelH > 0 ? (float)safeH / screenPixelH : 1f;
            float scale = Math.Abs(ratioY - 1f) > 0.05f ? ratioY : (dpiScale > 0.1f ? dpiScale : 1f);
            int topPx = Math.Max(28, Math.Min(Math.Max(28, safeH - 120), (int)Math.Round(topBarHeightPx * scale)));
            int targetH = Math.Max(120, safeH - topPx);

            if (nativeChild)
                return new RectInt(0, topPx, safeW, targetH);
            return new RectInt(clientScreenX, clientScreenY + topPx, safeW, targetH);
        }

        public static bool HasStyleOrRectDrifted(
            int actualX, int actualY, int actualW, int actualH,
            int desiredX, int desiredY, int desiredW, int desiredH,
            long curStyle, long curExStyle, bool ownerMatchesGame, bool isZoomed)
        {
            if (isZoomed) return true;
            if (!ownerMatchesGame) return true;
            if ((curStyle & (WS_CAPTION | WS_THICKFRAME | WS_MAXIMIZE | WS_BORDER | WS_DLGFRAME)) != 0) return true;
            if ((curExStyle & WS_EX_APPWINDOW) != 0) return true;
            if ((curExStyle & WS_EX_TOOLWINDOW) == 0) return true;
            if (Math.Abs(actualX - desiredX) > 2 || Math.Abs(actualY - desiredY) > 2 ||
                Math.Abs(actualW - desiredW) > 2 || Math.Abs(actualH - desiredH) > 2)
                return true;
            return false;
        }

        private bool TryComputeCurrentViewportRect(float topBarHeightPx, out RectInt desired)
        {
            desired = default;
            if (!IsValidWindow(gameHwnd) || !GetClientRect(gameHwnd, out RECT clientRect))
                return false;

            int clientW = clientRect.Right - clientRect.Left;
            int clientH = clientRect.Bottom - clientRect.Top;
            if (clientW < 200 || clientH < 200) return false;

            POINT topLeft = new POINT { X = 0, Y = 0 };
            ClientToScreen(gameHwnd, ref topLeft);

            float dpiScale = GetWindowDpiScale(gameHwnd);
            desired = ComputeDockedRect(topLeft.X, topLeft.Y, clientW, clientH, Screen.height, topBarHeightPx, dpiScale, nativeChild: false);
            return true;
        }

        private void ApplyBorderlessDockedStyles(StudioSession s)
        {
            if (!IsValidWindow(s.Hwnd)) return;
            long style = StripFrameStyle(s.OriginalStyle.ToInt64(), StudioEmbedMode.DockedOverlay);
            long ex = StripFrameExStyle(s.OriginalExStyle.ToInt64(), StudioEmbedMode.DockedOverlay);

            SetParent(s.Hwnd, IntPtr.Zero);
            SetWindowLongPtrCompat(s.Hwnd, GWL_STYLE, new IntPtr(style));
            SetWindowLongPtrCompat(s.Hwnd, GWL_EXSTYLE, new IntPtr(ex));
            if (IsValidWindow(gameHwnd))
                SetWindowLongPtrCompat(s.Hwnd, GWLP_HWNDPARENT, gameHwnd);
            SetSquareWindowCorners(s.Hwnd, true);
            s.AppliedMode = StudioEmbedMode.DockedOverlay;
            s.Embedded = true;
        }

        private void SnapWindowToGameViewport(StudioSession s, float topBarHeightPx, bool activateFocus)
        {
            if (!TryComputeCurrentViewportRect(topBarHeightPx, out RectInt desired)) return;
            SnapWindowToRect(s, desired, activateFocus);
        }

        private void SnapWindowToRect(StudioSession s, RectInt desired, bool activateFocus)
        {
            if (!IsValidWindow(s.Hwnd)) return;
            lastAppliedRect = desired;

            uint flags = SWP_FRAMECHANGED | SWP_SHOWWINDOW | (activateFocus ? 0u : SWP_NOACTIVATE);
            SetWindowPos(s.Hwnd, HWND_TOP, desired.x, desired.y, desired.width, desired.height, flags);
            if (activateFocus)
            {
                ShowWindow(s.Hwnd, SW_SHOW);
                SetForegroundWindow(s.Hwnd);
            }
        }

        private void SaveOriginalStyles(StudioSession s)
        {
            if (s.StyleSaved || !IsValidWindow(s.Hwnd)) return;
            s.OriginalStyle = GetWindowLongPtrCompat(s.Hwnd, GWL_STYLE);
            s.OriginalExStyle = GetWindowLongPtrCompat(s.Hwnd, GWL_EXSTYLE);
            s.StyleSaved = true;
        }

        private static void SetSquareWindowCorners(IntPtr hwnd, bool square)
        {
            try
            {
                int pref = square ? DWMWCP_DONOTROUND : DWMWCP_DEFAULT;
                DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref pref, sizeof(int));
            }
            catch { }
        }

        private void ApplyWindowMode(StudioSession s, StudioEmbedMode mode, float topBarHeightPx)
        {
            if (!IsWindowsPlatform || !IsValidWindow(s.Hwnd)) return;
            EnsureGameWindow();
            SaveOriginalStyles(s);

            if (IsZoomed(s.Hwnd) || IsIconic(s.Hwnd))
                ShowWindow(s.Hwnd, SW_RESTORE);

            if (mode == StudioEmbedMode.PopOut)
            {
                SetParent(s.Hwnd, IntPtr.Zero);
                SetWindowLongPtrCompat(s.Hwnd, GWLP_HWNDPARENT, IntPtr.Zero);
                SetWindowLongPtrCompat(s.Hwnd, GWL_STYLE, s.OriginalStyle);
                SetWindowLongPtrCompat(s.Hwnd, GWL_EXSTYLE, s.OriginalExStyle);
                SetSquareWindowCorners(s.Hwnd, false);
                SetWindowPos(s.Hwnd, IntPtr.Zero, 80, 60, 1280, 820,
                    SWP_FRAMECHANGED | SWP_SHOWWINDOW | SWP_NOZORDER);
                s.AppliedMode = StudioEmbedMode.PopOut;
                s.Embedded = false;
                return;
            }

            ApplyBorderlessDockedStyles(s);
            SnapWindowToGameViewport(s, topBarHeightPx, activateFocus: false);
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

        private static bool IsWindowCloaked(IntPtr hWnd)
        {
            try
            {
                int cloaked = 0;
                int hr = DwmGetWindowAttribute(hWnd, DWMWA_CLOAKED, out cloaked, sizeof(int));
                return hr == 0 && cloaked != 0;
            }
            catch { return false; }
        }

        private static string GetWindowTitleText(IntPtr hWnd)
        {
            try
            {
                int len = GetWindowTextLength(hWnd);
                if (len <= 0) return "";
                var sb = new StringBuilder(len + 1);
                GetWindowText(hWnd, sb, sb.Capacity);
                return sb.ToString();
            }
            catch { return ""; }
        }

        private static string GetWindowClassName(IntPtr hWnd)
        {
            try
            {
                var sb = new StringBuilder(128);
                int n = GetClassName(hWnd, sb, sb.Capacity);
                return n > 0 ? sb.ToString() : "";
            }
            catch { return ""; }
        }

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
            prewarmQueue.Clear();
            foreach (var s in sessions.Values)
            {
                try
                {
                    if (IsValidWindow(s.Hwnd))
                    {
                        if (StudioWorkspaceSync.CloseStudiosOnExit)
                            PostMessage(s.Hwnd, WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
                        else
                        {
                            if (s.PrewarmCloaked) RemovePrewarmCloak(s);
                            ApplyWindowMode(s, StudioEmbedMode.PopOut, lastTopBarPx);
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
        private const uint GW_OWNER = 4;

        private const long WS_CAPTION = 0x00C00000L;
        private const long WS_BORDER = 0x00800000L;
        private const long WS_DLGFRAME = 0x00400000L;
        private const long WS_THICKFRAME = 0x00040000L;
        private const long WS_MINIMIZEBOX = 0x00020000L;
        private const long WS_MAXIMIZEBOX = 0x00010000L;
        private const long WS_SYSMENU = 0x00080000L;
        private const long WS_MAXIMIZE = 0x01000000L;
        private const long WS_MINIMIZE = 0x20000000L;
        private const long WS_CLIPSIBLINGS = 0x04000000L;
        private const long WS_CHILD = 0x40000000L;
        private const long WS_POPUP = 0x80000000L;
        private const long WS_VISIBLE = 0x10000000L;

        private const long WS_EX_DLGMODALFRAME = 0x00000001L;
        private const long WS_EX_TRANSPARENT = 0x00000020L;
        private const long WS_EX_TOOLWINDOW = 0x00000080L;
        private const long WS_EX_WINDOWEDGE = 0x00000100L;
        private const long WS_EX_CLIENTEDGE = 0x00000200L;
        private const long WS_EX_STATICEDGE = 0x00020000L;
        private const long WS_EX_APPWINDOW = 0x00040000L;
        private const long WS_EX_LAYERED = 0x00080000L;

        private const uint LWA_ALPHA = 0x00000002;

        private const int DWMWA_CLOAKED = 14;
        private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
        private const int DWMWCP_DEFAULT = 0;
        private const int DWMWCP_DONOTROUND = 1;

        private const int SW_HIDE = 0;
        private const int SW_SHOWNOACTIVATE = 4;
        private const int SW_SHOW = 5;
        private const int SW_RESTORE = 9;

        private const uint SWP_NOZORDER = 0x0004;
        private const uint SWP_NOACTIVATE = 0x0010;
        private const uint SWP_FRAMECHANGED = 0x0020;
        private const uint SWP_SHOWWINDOW = 0x0040;

        private const uint WM_CLOSE = 0x0010;
        private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;

        private static readonly IntPtr HWND_TOP = IntPtr.Zero;
        private static readonly IntPtr HWND_BOTTOM = new IntPtr(1);

        private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT { public int Left, Top, Right, Bottom; }

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT { public int X, Y; }

        [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);
        [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr hWnd);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hWnd);
        [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hWnd);
        [DllImport("user32.dll")] private static extern bool IsZoomed(IntPtr hWnd);
        [DllImport("user32.dll")] private static extern IntPtr GetActiveWindow();
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr hWnd, uint uCmd);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowTextLength(IntPtr hWnd);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr hWnd, StringBuilder lpString, int nMaxCount);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);
        [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);
        [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr hWnd, out RECT lpRect);
        [DllImport("user32.dll")] private static extern bool ClientToScreen(IntPtr hWnd, ref POINT lpPoint);
        [DllImport("user32.dll")] private static extern IntPtr SetParent(IntPtr hWndChild, IntPtr hWndNewParent);
        [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
        [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hWnd);
        [DllImport("user32.dll")] private static extern bool SetLayeredWindowAttributes(IntPtr hwnd, uint crKey, byte bAlpha, uint dwFlags);
        [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);
        [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr hWnd);

        [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);
        [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attr, out int attrValue, int attrSize);

        [DllImport("user32.dll", EntryPoint = "GetWindowLong")] private static extern int GetWindowLong32(IntPtr hWnd, int nIndex);
        [DllImport("user32.dll", EntryPoint = "GetWindowLongPtr")] private static extern IntPtr GetWindowLongPtr64(IntPtr hWnd, int nIndex);
        [DllImport("user32.dll", EntryPoint = "SetWindowLong")] private static extern int SetWindowLong32(IntPtr hWnd, int nIndex, int dwNewLong);
        [DllImport("user32.dll", EntryPoint = "SetWindowLongPtr")] private static extern IntPtr SetWindowLongPtr64(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

        private const uint RDW_INVALIDATE = 0x0001;
        private const uint RDW_ERASE = 0x0004;
        private const uint RDW_ALLCHILDREN = 0x0080;
        private const uint RDW_UPDATENOW = 0x0100;
        private const uint RDW_FRAME = 0x0400;

        [DllImport("user32.dll")] private static extern bool EnumChildWindows(IntPtr hWndParent, EnumWindowsProc lpEnumFunc, IntPtr lParam);
        [DllImport("user32.dll")] private static extern bool RedrawWindow(IntPtr hWnd, IntPtr lprcUpdate, IntPtr hrgnUpdate, uint flags);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr OpenProcess(uint dwDesiredAccess, bool bInheritHandle, uint dwProcessId);
        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)] private static extern bool QueryFullProcessImageName(IntPtr hProcess, int dwFlags, StringBuilder lpExeName, ref int lpdwSize);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern bool CloseHandle(IntPtr hObject);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string lpModuleName);
        [DllImport("kernel32.dll", CharSet = CharSet.Ansi, ExactSpelling = true)] private static extern IntPtr GetProcAddress(IntPtr hModule, string procName);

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
