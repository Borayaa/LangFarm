// Native Studio Host & Top-Right HUD Buttons for JavaFarmer.Plugin
// 1. Reads the game's real top-right HUD buttons directly from MainSim.Inst.researchMenu
//    (plusButton, infoButton, openCloseButton) and clones plusButton using NativeUiFactory
//    to place three native ColoredButtons right alongside '+' (new file), 'i' (info), and Upgrade:
//      - '++'  : Real VS Code (+ all 13 official language extensions)
//      - 'R'   : Real RStudio Desktop (pre-connected to live farm.sqlite + tidyverse)
//      - 'SQL' : Real Beekeeper Studio (opened directly on live farm.sqlite)
// 2. Embeds the LITERAL real VS Code, RStudio, and Beekeeper Studio desktop windows inside the game
//    screen below our 42px native Unity top bar via Win32StudioEmbedder (DockedOverlay / NativeChild / PopOut),
//    with automatic live farm.sqlite + workspace syncing, SQL->R->Java pipeline runner, and HUD overlays.
using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace JavaFarmer.Plugin.NativeUI
{
    public enum StudioScreenKind
    {
        None = 0,
        VSCode = 1,
        RStudio = 2,
        Beekeeper = 3
    }

    public sealed class NativeStudioHost : MonoBehaviour
    {
        public static NativeStudioHost Instance { get; private set; }
        public static StudioScreenKind ActiveScreen { get; private set; } = StudioScreenKind.None;

        private static readonly FieldInfo fPlusButton = AccessTools.Field(typeof(ResearchMenu), "plusButton");
        private static readonly FieldInfo fInfoButton = AccessTools.Field(typeof(ResearchMenu), "infoButton");
        private static readonly FieldInfo fOpenCloseButton = AccessTools.Field(typeof(ResearchMenu), "openCloseButton");

        private const float TopBarLogicalHeight = 42f;

        private GameObject hudBtnVsCode;
        private GameObject hudBtnRStudio;
        private GameObject hudBtnBeekeeper;

        private GameObject plusButtonRef;
        private GameObject infoButtonRef;
        private GameObject openCloseButtonRef;
        private bool hidWorkspace;

        private Canvas hostCanvas;
        private GameObject overlayRoot;
        private RectTransform topBarRect;

        private ColoredButton navFarmBtn;
        private ColoredButton navVsCodeBtn;
        private ColoredButton navRStudioBtn;
        private ColoredButton navBeekeeperBtn;
        private ColoredButton modeBtn;
        private ColoredButton fallbackToggleBtn;
        private TextMeshProUGUI topStatusLabel;

        // Embedded external-app host status card (visible while launching or if app not installed yet)
        private GameObject externalStatusPanel;
        private TextMeshProUGUI extTitleText;
        private TextMeshProUGUI extBodyText;
        private ColoredButton extLaunchBtn;
        private ColoredButton extReattachBtn;
        private ColoredButton extSetupBtn;

        // Optional built-in native Unity fallback screens (toggled on demand if external app isn't installed yet)
        private bool useBuiltInFallback;
        private VsCodeScreen vsCodeFallback;
        private RStudioScreen rStudioFallback;
        private BeekeeperStudioScreen beekeeperFallback;

        private readonly Win32StudioEmbedder embedder = new Win32StudioEmbedder();
        private readonly FarmHudOverlay farmHudOverlay = new FarmHudOverlay();

        private float nextAttachAttempt;
        private float nextLiveSyncTime;
        private string lastTrackedSaveName;

        public static StudioEmbedMode CurrentEmbedMode =>
            Instance != null ? Instance.embedder.EmbedMode : StudioEmbedMode.DockedOverlay;

        public static void EnsureCreated()
        {
            if (Instance != null) return;
            var go = new GameObject("JavaFarmer_NativeStudioHost");
            DontDestroyOnLoad(go);
            Instance = go.AddComponent<NativeStudioHost>();
        }

        public static void ConfigureEmbedMode(StudioEmbedMode mode)
        {
            EnsureCreated();
            Instance.embedder.EmbedMode = mode;
            Instance.UpdateModeButtonLabel();
            try { StudioWorkspaceSync.SaveEmbedMode?.Invoke(mode); } catch { }
            try { StudioWorkspaceSync.SavePerSaveStudioState(StudioWorkspaceSync.GetActiveSaveDirectory(), ActiveScreen, mode); } catch { }
        }

        public static void LaunchStudioInstallerExternal()
        {
            EnsureCreated();
            Instance.LaunchSetupScript();
        }

        public static void OpenScreen(StudioScreenKind screen)
        {
            EnsureCreated();
            Instance.SwitchTo(screen);
        }

        public static void ToggleScreen(StudioScreenKind screen)
        {
            EnsureCreated();
            Instance.SwitchTo(ActiveScreen == screen ? StudioScreenKind.None : screen);
        }

        private void OnDestroy()
        {
            embedder.Dispose();
            farmHudOverlay.Dispose();
            rStudioFallback?.Dispose();
        }

        private void OnApplicationQuit()
        {
            embedder.Dispose();
        }

        private void Update()
        {
            // Periodically attach top-right native HUD buttons on scene load / reload
            if (hudBtnVsCode == null && Time.unscaledTime >= nextAttachAttempt)
            {
                nextAttachAttempt = Time.unscaledTime + 0.5f;
                TryInstallHudButtons();
            }

            // Detect active save slot switch (#10) and restore per-save studio preferences (#32)
            string currentSave = StudioWorkspaceSync.GetActiveSaveName();
            if (!string.Equals(currentSave, lastTrackedSaveName, StringComparison.Ordinal))
            {
                bool wasInitialized = !string.IsNullOrEmpty(lastTrackedSaveName);
                lastTrackedSaveName = currentSave;
                string saveDir = StudioWorkspaceSync.GetActiveSaveDirectory();
                if (wasInitialized)
                {
                    if (ActiveScreen != StudioScreenKind.None) SwitchTo(StudioScreenKind.None);
                    embedder.ResetForSaveSwitch();
                    StudioBridgeService.ResetForSaveSwitch();
                    farmHudOverlay.ResetForSaveSwitch();
                    Sql.FarmSqliteEngine.Instance.ResetTelemetryForSaveSwitch();
                    StudioWorkspaceSync.SyncAll(out _);
                }
                if (StudioWorkspaceSync.TryLoadPerSaveStudioState(saveDir, out var savedMode))
                {
                    embedder.EmbedMode = savedMode;
                    UpdateModeButtonLabel();
                }
            }

            // Mirror native plusButton visibility (hides automatically during ResearchMenu or Pause Menu)
            if (hudBtnVsCode != null && plusButtonRef != null)
            {
                bool showHud = plusButtonRef.activeSelf && ActiveScreen == StudioScreenKind.None;
                if (hudBtnVsCode.activeSelf != showHud) hudBtnVsCode.SetActive(showHud);
                if (hudBtnRStudio != null && hudBtnRStudio.activeSelf != showHud) hudBtnRStudio.SetActive(showHud);
                if (hudBtnBeekeeper != null && hudBtnBeekeeper.activeSelf != showHud) hudBtnBeekeeper.SetActive(showHud);
            }

            // Poll VS Code commands, RStudio/Beekeeper writeback, breakpoints, 3D tile highlights & plot HUD
            StudioBridgeService.Tick();
            farmHudOverlay.Tick(ActiveScreen != StudioScreenKind.None);

            // Keep real embedded desktop studio window locked below our 42px top bar & periodically sync farm.sqlite
            if (ActiveScreen != StudioScreenKind.None)
            {
                if (!useBuiltInFallback)
                {
                    float topPx = ComputeTopBarHeightPixels();
                    embedder.Tick(topPx);
                    RefreshExternalStatusCard(ActiveScreen);
                }
                else
                {
                    if (ActiveScreen == StudioScreenKind.VSCode) vsCodeFallback?.HandleShortcuts();
                    else if (ActiveScreen == StudioScreenKind.RStudio) rStudioFallback?.HandleShortcuts();
                    else if (ActiveScreen == StudioScreenKind.Beekeeper) beekeeperFallback?.HandleShortcuts();
                }

                // Auto-sync live game state -> farm.sqlite at configurable interval (0 = manual only)
                float interval = StudioWorkspaceSync.AutoSyncSeconds;
                if (interval > 0f && Time.unscaledTime >= nextLiveSyncTime)
                {
                    nextLiveSyncTime = Time.unscaledTime + interval;
                    StudioWorkspaceSync.SyncAll(out _);
                }
            }
        }

        private float ComputeTopBarHeightPixels()
        {
            if (topBarRect != null && hostCanvas != null)
            {
                float h = topBarRect.rect.height * hostCanvas.scaleFactor;
                if (h >= 24f && h <= 200f) return h;
            }
            float sf = hostCanvas != null && hostCanvas.scaleFactor > 0.1f ? hostCanvas.scaleFactor : 1f;
            return TopBarLogicalHeight * sf;
        }

        private void TryInstallHudButtons()
        {
            try
            {
                ResolveNativeHudButtons(out var plusGo, out var infoGo, out var openCloseGo);
                if (plusGo == null) return;

                var parent = plusGo.transform.parent;
                if (parent == null) return;

                plusButtonRef = plusGo;
                infoButtonRef = infoGo;
                openCloseButtonRef = openCloseGo;

                DestroyChildIfPresent(parent, "JavaFarmer_BtnVSCode");
                DestroyChildIfPresent(parent, "JavaFarmer_BtnRStudio");
                DestroyChildIfPresent(parent, "JavaFarmer_BtnBeekeeper");

                var plusRt = plusGo.transform as RectTransform;
                var infoRt = infoGo != null ? infoGo.transform as RectTransform : null;
                var openCloseRt = openCloseGo != null ? openCloseGo.transform as RectTransform : null;

                var layoutGroup = parent.GetComponent<HorizontalLayoutGroup>() as LayoutGroup
                    ?? parent.GetComponent<GridLayoutGroup>();

                if (layoutGroup != null)
                {
                    int insertIdx = plusGo.transform.GetSiblingIndex();
                    hudBtnBeekeeper = CreateHudButtonInLayout(plusGo, parent, "JavaFarmer_BtnBeekeeper", "SQL",
                        "Beekeeper Studio\nOpens real Beekeeper Studio embedded in-game on live farm.sqlite.",
                        insertIdx, () => OpenScreen(StudioScreenKind.Beekeeper));

                    hudBtnRStudio = CreateHudButtonInLayout(plusGo, parent, "JavaFarmer_BtnRStudio", "R",
                        "RStudio Desktop + tidyverse\nOpens real RStudio embedded in-game with .Rproj & live farm.sqlite bridge.",
                        insertIdx + 1, () => OpenScreen(StudioScreenKind.RStudio));

                    hudBtnVsCode = CreateHudButtonInLayout(plusGo, parent, "JavaFarmer_BtnVSCode", "++",
                        "VS Code\nOpens real Visual Studio Code embedded in-game with all 13 language extensions.",
                        insertIdx + 2, () => OpenScreen(StudioScreenKind.VSCode));
                }
                else if (plusRt != null)
                {
                    float step = 0f;
                    if (infoRt != null && infoRt.parent == parent)
                        step = Mathf.Abs(infoRt.anchoredPosition.x - plusRt.anchoredPosition.x);
                    if (step < 24f && openCloseRt != null && openCloseRt.parent == parent)
                        step = Mathf.Abs(openCloseRt.anchoredPosition.x - plusRt.anchoredPosition.x);
                    if (step < 24f)
                        step = Mathf.Max(plusRt.rect.width + 12f, plusRt.sizeDelta.x + 12f, 77f);

                    float dir = plusRt.anchorMin.x >= 0.5f ? -1f : 1f;
                    float edgeX = plusRt.anchoredPosition.x;
                    if (infoRt != null && infoRt.parent == parent)
                        edgeX = dir < 0f ? Mathf.Min(edgeX, infoRt.anchoredPosition.x) : Mathf.Max(edgeX, infoRt.anchoredPosition.x);
                    if (openCloseRt != null && openCloseRt.parent == parent)
                        edgeX = dir < 0f ? Mathf.Min(edgeX, openCloseRt.anchoredPosition.x) : Mathf.Max(edgeX, openCloseRt.anchoredPosition.x);

                    float y = plusRt.anchoredPosition.y;

                    hudBtnVsCode = CreateHudButtonAnchored(plusRt, parent, "JavaFarmer_BtnVSCode", "++",
                        "VS Code\nOpens real Visual Studio Code embedded in-game with all 13 language extensions.",
                        edgeX + dir * step * 1f, y, () => OpenScreen(StudioScreenKind.VSCode));

                    hudBtnRStudio = CreateHudButtonAnchored(plusRt, parent, "JavaFarmer_BtnRStudio", "R",
                        "RStudio Desktop + tidyverse\nOpens real RStudio embedded in-game with .Rproj & live farm.sqlite bridge.",
                        edgeX + dir * step * 2f, y, () => OpenScreen(StudioScreenKind.RStudio));

                    hudBtnBeekeeper = CreateHudButtonAnchored(plusRt, parent, "JavaFarmer_BtnBeekeeper", "SQL",
                        "Beekeeper Studio\nOpens real Beekeeper Studio embedded in-game on live farm.sqlite.",
                        edgeX + dir * step * 3f, y, () => OpenScreen(StudioScreenKind.Beekeeper));

                    var warnRt = (MainSim.Inst?.warningIcon != null ? MainSim.Inst.warningIcon.transform as RectTransform : null)
                        ?? (parent.Find("WarningIcon") as RectTransform);
                    if (warnRt != null && warnRt.parent == parent)
                    {
                        float clearX = edgeX + dir * step * 4.1f;
                        if ((dir < 0f && warnRt.anchoredPosition.x > edgeX + dir * step * 3.8f) ||
                            (dir > 0f && warnRt.anchoredPosition.x < edgeX + dir * step * 3.8f))
                        {
                            warnRt.anchoredPosition = new Vector2(clearX, warnRt.anchoredPosition.y);
                        }
                    }
                }

                Log.Info("Installed native top-right HUD buttons beside plusButton: ++, R, SQL.");
            }
            catch (Exception ex)
            {
                Log.Warn("NativeStudioHost HUD button setup deferred: " + ex.Message);
            }
        }

        private static void ResolveNativeHudButtons(out GameObject plusGo, out GameObject infoGo, out GameObject openCloseGo)
        {
            plusGo = null;
            infoGo = null;
            openCloseGo = null;

            var rm = MainSim.Inst?.researchMenu;
            if (rm != null)
            {
                plusGo = fPlusButton?.GetValue(rm) as GameObject;
                infoGo = fInfoButton?.GetValue(rm) as GameObject;
                var oc = fOpenCloseButton?.GetValue(rm) as ColoredButton;
                if (oc != null) openCloseGo = oc.gameObject;
            }

            if (plusGo == null)
            {
                var buttonsGroup = GameObject.Find("OverlayUI/ResearchCanvas/Buttons");
                if (buttonsGroup != null)
                {
                    var tf = buttonsGroup.transform;
                    plusGo = tf.Find("AddFileButton")?.gameObject;
                    infoGo = infoGo ?? tf.Find("InfoButton")?.gameObject;
                }
            }
        }

        private static GameObject CreateHudButtonAnchored(RectTransform template, Transform parent, string name, string label, string tooltip, float x, float y, Action onClick)
        {
            var cb = NativeUiFactory.CloneNativeButton(template.gameObject, parent, name, label, tooltip, onClick);
            if (cb == null) return null;
            var rt = cb.GetComponent<RectTransform>();
            rt.anchorMin = template.anchorMin;
            rt.anchorMax = template.anchorMax;
            rt.pivot = template.pivot;
            rt.sizeDelta = template.sizeDelta;
            rt.localScale = template.localScale;
            rt.anchoredPosition = new Vector2(x, y);
            return cb.gameObject;
        }

        private static GameObject CreateHudButtonInLayout(GameObject template, Transform parent, string name, string label, string tooltip, int siblingIndex, Action onClick)
        {
            var cb = NativeUiFactory.CloneNativeButton(template, parent, name, label, tooltip, onClick);
            if (cb == null) return null;
            var rt = cb.GetComponent<RectTransform>();
            var srcRt = template.GetComponent<RectTransform>();
            if (rt != null && srcRt != null)
            {
                rt.sizeDelta = srcRt.sizeDelta;
                rt.localScale = srcRt.localScale;
            }
            cb.transform.SetSiblingIndex(Mathf.Clamp(siblingIndex, 0, parent.childCount - 1));
            return cb.gameObject;
        }

        private static void DestroyChildIfPresent(Transform parent, string name)
        {
            var existing = parent.Find(name);
            if (existing != null) DestroyImmediate(existing.gameObject);
        }

        private void EnsureOverlayBuilt()
        {
            if (overlayRoot != null) return;

            hostCanvas = null;
            if (plusButtonRef != null)
                hostCanvas = NativeUiFactory.EnsureGraphicRaycaster(plusButtonRef.GetComponentInParent<Canvas>());
            if (hostCanvas == null)
                hostCanvas = NativeUiFactory.FindOverlayCanvas();
            if (hostCanvas == null) return;

            overlayRoot = NativeUiFactory.CreatePanel(hostCanvas.transform, "JavaFarmer_NativeStudioScreen", NativeUiFactory.BgWindow);
            NativeUiFactory.StretchFill((RectTransform)overlayRoot.transform);
            NativeUiFactory.AddVLayout(overlayRoot, 0f, 0, true, false);
            overlayRoot.transform.SetAsLastSibling();

            // 42px Shared Native Top Bar (always stays above the embedded real VS Code / RStudio / Beekeeper window)
            var topBar = NativeUiFactory.CreatePanel(overlayRoot.transform, "StudioTopBar", NativeUiFactory.BgHeader);
            topBarRect = (RectTransform)topBar.transform;
            topBar.AddComponent<LayoutElement>().preferredHeight = TopBarLogicalHeight;
            NativeUiFactory.AddHLayout(topBar, 6f, 6, false, true);

            navFarmBtn = NativeUiFactory.CreateButton(topBar.transform, "< Farm", "Return to Farm View", () => SwitchTo(StudioScreenKind.None), 86f, 30f);
            navVsCodeBtn = NativeUiFactory.CreateButton(topBar.transform, "++ VS Code", "Real Visual Studio Code", () => SwitchTo(StudioScreenKind.VSCode), 112f, 30f);
            navRStudioBtn = NativeUiFactory.CreateButton(topBar.transform, "R  RStudio", "Real RStudio Desktop + tidyverse", () => SwitchTo(StudioScreenKind.RStudio), 108f, 30f);
            navBeekeeperBtn = NativeUiFactory.CreateButton(topBar.transform, "SQL  Beekeeper", "Real Beekeeper Studio", () => SwitchTo(StudioScreenKind.Beekeeper), 132f, 30f);

            modeBtn = NativeUiFactory.CreateButton(topBar.transform, "Mode: Docked",
                "Cycle real window embed mode: Docked Overlay -> Native SetParent Child -> Pop-Out Window",
                CycleEmbedMode, 114f, 30f);

            NativeUiFactory.CreateButton(topBar.transform, "Sync Farm",
                "Export latest live farm tiles, inventory, drones & upgrades to farm.sqlite and CSV/JSON right now",
                () =>
                {
                    StudioWorkspaceSync.SyncAll(out string msg);
                    if (topStatusLabel != null) topStatusLabel.text = msg;
                }, 88f, 30f, NativeUiFactory.AccentGreen);

            NativeUiFactory.CreateButton(topBar.transform, "Pipeline",
                "Run combined SQL -> R (tidyverse) -> Java farm pipeline in order",
                () =>
                {
                    StudioBridgeService.RunPolyglotPipeline(out string msg);
                    if (topStatusLabel != null) topStatusLabel.text = msg;
                }, 82f, 30f, NativeUiFactory.AccentBlue);

            fallbackToggleBtn = NativeUiFactory.CreateButton(topBar.transform, "Real App",
                "Toggle between real embedded desktop app and built-in Unity fallback screen",
                ToggleBuiltInFallback, 92f, 30f);

            NativeUiFactory.CreateButton(topBar.transform, "Folder",
                "Open active save folder (contains code files, farm.sqlite, exports/, .vscode & .Rproj)",
                OpenSaveFolder, 68f, 30f);

            var spacer = NativeUiFactory.CreatePanel(topBar.transform, "TopSpacer", Color.clear);
            spacer.GetComponent<Image>().raycastTarget = false;
            spacer.AddComponent<LayoutElement>().flexibleWidth = 1f;

            topStatusLabel = NativeUiFactory.CreateLabel(topBar.transform, "Offline Mode · Leaderboards Disabled", 12f,
                NativeUiFactory.TextMuted, FontStyles.Normal, TextAlignmentOptions.MidlineRight);
            topStatusLabel.gameObject.AddComponent<LayoutElement>().preferredWidth = 260f;

            // Content container below the 42px top bar
            var contentHost = NativeUiFactory.CreatePanel(overlayRoot.transform, "StudioContentHost", NativeUiFactory.BgWindow);
            var hostLe = contentHost.AddComponent<LayoutElement>();
            hostLe.flexibleHeight = 1f;
            hostLe.flexibleWidth = 1f;

            BuildExternalStatusCard(contentHost.transform);

            // Built-in fallback screens (inactive by default; real VS Code / RStudio / Beekeeper are primary)
            vsCodeFallback = new VsCodeScreen(contentHost.transform);
            rStudioFallback = new RStudioScreen(contentHost.transform);
            beekeeperFallback = new BeekeeperStudioScreen(contentHost.transform);

            vsCodeFallback.Root.SetActive(false);
            rStudioFallback.Root.SetActive(false);
            beekeeperFallback.Root.SetActive(false);
            overlayRoot.SetActive(false);
            UpdateModeButtonLabel();
        }

        private void BuildExternalStatusCard(Transform parent)
        {
            externalStatusPanel = NativeUiFactory.CreatePanel(parent, "ExternalStudioStatusPanel", NativeUiFactory.BgEditor);
            NativeUiFactory.StretchFill((RectTransform)externalStatusPanel.transform);

            var card = NativeUiFactory.CreatePanel(externalStatusPanel.transform, "StatusCard", NativeUiFactory.BgPanel);
            var cardRt = (RectTransform)card.transform;
            cardRt.anchorMin = new Vector2(0.5f, 0.5f);
            cardRt.anchorMax = new Vector2(0.5f, 0.5f);
            cardRt.pivot = new Vector2(0.5f, 0.5f);
            cardRt.sizeDelta = new Vector2(760f, 360f);
            cardRt.anchoredPosition = Vector2.zero;
            NativeUiFactory.AddVLayout(card, 12f, 24, true, false);

            extTitleText = NativeUiFactory.CreateLabel(card.transform, "Visual Studio Code", 22f, NativeUiFactory.TextPrimary, FontStyles.Bold);
            extTitleText.gameObject.AddComponent<LayoutElement>().preferredHeight = 32f;

            extBodyText = NativeUiFactory.CreateLabel(card.transform, "", 14f, NativeUiFactory.TextMuted);
            var bodyLe = extBodyText.gameObject.AddComponent<LayoutElement>();
            bodyLe.flexibleHeight = 1f;
            bodyLe.minHeight = 180f;

            var btnRow = NativeUiFactory.CreatePanel(card.transform, "ActionButtons", Color.clear);
            btnRow.GetComponent<Image>().raycastTarget = false;
            btnRow.AddComponent<LayoutElement>().preferredHeight = 38f;
            NativeUiFactory.AddHLayout(btnRow, 10f, 0, false, true);

            extLaunchBtn = NativeUiFactory.CreateButton(btnRow.transform, "Launch / Focus App",
                "Scan for and launch the real desktop application embedded inside this screen",
                () =>
                {
                    if (ActiveScreen == StudioScreenKind.None) return;
                    embedder.Activate(ActiveScreen, out string msg);
                    if (topStatusLabel != null) topStatusLabel.text = msg;
                    RefreshExternalStatusCard(ActiveScreen);
                }, 170f, 34f, NativeUiFactory.AccentBlue);

            extReattachBtn = NativeUiFactory.CreateButton(btnRow.transform, "Re-Attach Window",
                "Capture and dock an already-open VS Code / RStudio / Beekeeper window into this game screen",
                () =>
                {
                    if (ActiveScreen == StudioScreenKind.None) return;
                    bool ok = embedder.TryReattach(ActiveScreen);
                    if (topStatusLabel != null)
                        topStatusLabel.text = ok ? "Window re-attached!" : "No open window found yet.";
                    RefreshExternalStatusCard(ActiveScreen);
                }, 160f, 34f);

            extSetupBtn = NativeUiFactory.CreateButton(btnRow.transform, "Run Studio Installer",
                "Launches setup-studios.ps1 in PowerShell to install portable VS Code (+ all 13 language extensions), RStudio & Beekeeper Studio",
                LaunchSetupScript, 185f, 34f, NativeUiFactory.AccentGreen);

            NativeUiFactory.CreateButton(btnRow.transform, "Built-in Fallback",
                "Temporarily switch to the built-in Unity UI screen while installing the desktop app",
                ToggleBuiltInFallback, 150f, 34f);
        }

        private void RefreshExternalStatusCard(StudioScreenKind kind)
        {
            if (externalStatusPanel == null || kind == StudioScreenKind.None) return;

            bool attached = embedder.IsWindowAttached(kind);
            if (attached && embedder.EmbedMode != StudioEmbedMode.PopOut)
            {
                // The real desktop app covers this panel cleanly; keep background dark & quiet
                if (extTitleText != null)
                    extTitleText.text = StudioWorkspaceSync.StudioDisplayName(kind) + " (Embedded Active)";
                if (extBodyText != null)
                    extBodyText.text = embedder.GetStatus(kind) + "\n\nSave folder: " + StudioWorkspaceSync.GetActiveSaveDirectory() +
                        "\nLive SQLite DB: " + StudioWorkspaceSync.GetSqlitePath();
                return;
            }

            string name = StudioWorkspaceSync.StudioDisplayName(kind);
            string exe = StudioWorkspaceSync.FindExecutable(kind);
            string saveDir = StudioWorkspaceSync.GetActiveSaveDirectory();
            string sqlitePath = StudioWorkspaceSync.GetSqlitePath();
            string setupScript = StudioWorkspaceSync.GetSetupScriptPath();

            if (extTitleText != null) extTitleText.text = name;

            if (attached && embedder.EmbedMode == StudioEmbedMode.PopOut)
            {
                extBodyText.text = name + " is currently running in Pop-Out Window mode.\n\n" +
                    "• Click 'Mode: Pop-Out' in the top bar to re-dock it inside this game screen.\n" +
                    "• Live save folder: " + saveDir + "\n" +
                    "• Live SQLite database: " + sqlitePath;
            }
            else if (!string.IsNullOrEmpty(exe))
            {
                extBodyText.text = (embedder.IsLaunching(kind)
                        ? "Launching real " + name + " and locking its window inside the game screen...\n\n"
                        : embedder.GetStatus(kind) + "\n\n") +
                    "Executable: " + exe + "\n" +
                    "Workspace: " + saveDir + "\n" +
                    "Live SQLite DB: " + sqlitePath + "\n\n" +
                    (kind == StudioScreenKind.VSCode
                        ? "VS Code extensions configured (13): Python, Pylance, Java Pack, RedHat Java, R, SQLite, SQLTools, C/C++, C#, Rust Analyzer, Zig, ESLint."
                        : kind == StudioScreenKind.RStudio
                            ? "RStudio project (.Rproj) + .Rprofile bridge ready — run farm_tables(), farm_crops(), farm_tiles() in the RStudio Console."
                            : "Beekeeper Studio opens farm.sqlite directly with all 12 live tables + farm_queries.sql.");
            }
            else
            {
                extBodyText.text = name + " was not found on this PC yet.\n\n" +
                    "How to install automatically (includes portable VS Code + ALL 13 official language extensions, RStudio Desktop, and Beekeeper Studio):\n" +
                    "  1. Click 'Run Studio Installer' below (runs " + setupScript + "), OR\n" +
                    "  2. Install " + name + " normally on Windows and click 'Launch / Focus App', OR\n" +
                    "  3. Set the custom path in BepInEx/config/javafarmer.plugin.cfg under [Studios].\n\n" +
                    "Live workspace & SQLite database are already synced at:\n  " + saveDir + "\n  " + sqlitePath;
            }
        }

        private void CycleEmbedMode()
        {
            StudioEmbedMode next = embedder.EmbedMode == StudioEmbedMode.DockedOverlay
                ? StudioEmbedMode.NativeChild
                : embedder.EmbedMode == StudioEmbedMode.NativeChild
                    ? StudioEmbedMode.PopOut
                    : StudioEmbedMode.DockedOverlay;
            ConfigureEmbedMode(next);
            RefreshExternalStatusCard(ActiveScreen);
        }

        private void UpdateModeButtonLabel()
        {
            if (modeBtn == null) return;
            string lbl = embedder.EmbedMode == StudioEmbedMode.DockedOverlay ? "Mode: Docked"
                : embedder.EmbedMode == StudioEmbedMode.NativeChild ? "Mode: Child"
                : "Mode: Pop-Out";
            try { modeBtn.Text = lbl; } catch { }
        }

        private void ToggleBuiltInFallback()
        {
            useBuiltInFallback = !useBuiltInFallback;
            try { fallbackToggleBtn.Text = useBuiltInFallback ? "Fallback UI" : "Real App"; } catch { }
            NativeUiFactory.SetButtonHighlight(fallbackToggleBtn, useBuiltInFallback, NativeUiFactory.AccentAmber);

            if (ActiveScreen != StudioScreenKind.None)
                ApplyScreenVisibility(ActiveScreen);
        }

        private static void OpenSaveFolder()
        {
            try
            {
                string dir = StudioWorkspaceSync.GetActiveSaveDirectory();
                Process.Start(new ProcessStartInfo { FileName = dir, UseShellExecute = true });
            }
            catch (Exception ex) { Log.Warn("OpenSaveFolder failed: " + ex.Message); }
        }

        private void LaunchSetupScript()
        {
            try
            {
                string script = StudioWorkspaceSync.GetSetupScriptPath();
                if (!File.Exists(script))
                {
                    if (topStatusLabel != null)
                        topStatusLabel.text = "setup-studios.ps1 not found at " + script;
                    return;
                }

                if (Win32StudioEmbedder.IsWindowsPlatform)
                {
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = "powershell.exe",
                        Arguments = "-NoExit -ExecutionPolicy Bypass -File \"" + script + "\"",
                        WorkingDirectory = Path.GetDirectoryName(script) ?? ".",
                        UseShellExecute = true
                    });
                    if (topStatusLabel != null) topStatusLabel.text = "Opened PowerShell Studio Installer!";
                }
                else
                {
                    Process.Start(new ProcessStartInfo { FileName = Path.GetDirectoryName(script) ?? ".", UseShellExecute = true });
                }
            }
            catch (Exception ex)
            {
                if (topStatusLabel != null) topStatusLabel.text = "Installer error: " + ex.Message;
            }
        }

        private void SwitchTo(StudioScreenKind screen)
        {
            if (screen != StudioScreenKind.None)
                EnsureOverlayBuilt();

            var prev = ActiveScreen;
            ActiveScreen = screen;
            if (overlayRoot == null) return;

            bool open = screen != StudioScreenKind.None;

            try { MainSim.Inst?.workspace?.tooltip?.CloseTooltip(); } catch { }

            if (open && prev == StudioScreenKind.None)
            {
                try
                {
                    if (MainSim.Inst?.researchMenu != null && MainSim.Inst.researchMenu.IsOpen)
                        MainSim.Inst.researchMenu.OpenCloseMenu();
                }
                catch { }

                if (MainSim.Inst?.workspace != null && MainSim.Inst.workspace.gameObject.activeSelf)
                {
                    MainSim.Inst.workspace.gameObject.SetActive(false);
                    hidWorkspace = true;
                }

                if (plusButtonRef != null) plusButtonRef.SetActive(false);
                if (infoButtonRef != null) infoButtonRef.SetActive(false);
                if (openCloseButtonRef != null) openCloseButtonRef.SetActive(false);
                if (hudBtnVsCode != null) hudBtnVsCode.SetActive(false);
                if (hudBtnRStudio != null) hudBtnRStudio.SetActive(false);
                if (hudBtnBeekeeper != null) hudBtnBeekeeper.SetActive(false);
            }
            else if (!open && prev != StudioScreenKind.None)
            {
                embedder.HideAll();

                bool pauseMenuOpen = MainSim.Inst?.menu != null && MainSim.Inst.menu.gameObject.activeInHierarchy;
                bool researchOpen = MainSim.Inst?.researchMenu != null && MainSim.Inst.researchMenu.IsOpen;

                if (hidWorkspace)
                {
                    hidWorkspace = false;
                    if (!pauseMenuOpen && !researchOpen && MainSim.Inst?.workspace != null)
                        MainSim.Inst.workspace.gameObject.SetActive(true);
                }

                if (!pauseMenuOpen)
                {
                    if (openCloseButtonRef != null) openCloseButtonRef.SetActive(true);
                    if (!researchOpen)
                    {
                        if (plusButtonRef != null) plusButtonRef.SetActive(true);
                        if (infoButtonRef != null) infoButtonRef.SetActive(true);
                        if (hudBtnVsCode != null) hudBtnVsCode.SetActive(true);
                        if (hudBtnRStudio != null) hudBtnRStudio.SetActive(true);
                        if (hudBtnBeekeeper != null) hudBtnBeekeeper.SetActive(true);
                    }
                }
            }

            overlayRoot.SetActive(open);
            if (open) overlayRoot.transform.SetAsLastSibling();

            NativeUiFactory.SetButtonHighlight(navVsCodeBtn, screen == StudioScreenKind.VSCode);
            NativeUiFactory.SetButtonHighlight(navRStudioBtn, screen == StudioScreenKind.RStudio);
            NativeUiFactory.SetButtonHighlight(navBeekeeperBtn, screen == StudioScreenKind.Beekeeper);

            if (open)
            {
                float interval = StudioWorkspaceSync.AutoSyncSeconds;
                nextLiveSyncTime = Time.unscaledTime + (interval > 0f ? interval : 5f);
                StudioWorkspaceSync.SavePerSaveStudioState(StudioWorkspaceSync.GetActiveSaveDirectory(), screen, embedder.EmbedMode);
                ApplyScreenVisibility(screen);
            }
        }

        private void ApplyScreenVisibility(StudioScreenKind screen)
        {
            if (useBuiltInFallback)
            {
                embedder.HideAll();
                if (externalStatusPanel != null) externalStatusPanel.SetActive(false);
                vsCodeFallback.Root.SetActive(screen == StudioScreenKind.VSCode);
                rStudioFallback.Root.SetActive(screen == StudioScreenKind.RStudio);
                beekeeperFallback.Root.SetActive(screen == StudioScreenKind.Beekeeper);

                if (screen == StudioScreenKind.VSCode) vsCodeFallback.OnShown();
                else if (screen == StudioScreenKind.RStudio) rStudioFallback.OnShown();
                else if (screen == StudioScreenKind.Beekeeper) beekeeperFallback.OnShown();
            }
            else
            {
                vsCodeFallback.Root.SetActive(false);
                rStudioFallback.Root.SetActive(false);
                beekeeperFallback.Root.SetActive(false);
                if (externalStatusPanel != null) externalStatusPanel.SetActive(true);

                embedder.Activate(screen, out string msg);
                if (topStatusLabel != null && !string.IsNullOrEmpty(msg))
                    topStatusLabel.text = msg;
                RefreshExternalStatusCard(screen);
            }
        }
    }
}
