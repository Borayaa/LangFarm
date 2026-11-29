// Native Studio Host & Top-Right HUD Logo Buttons for JavaFarmer.Plugin
// Renders VS Code, RStudio, and Beekeeper Studio logos natively beside plusButton, pre-warms all
// three real desktop applications silently in memory on startup, and replaces the game screen
// INSTANTLY (0ms) with the selected studio below a razor-thin 36px native top strip — zero ugly
// launcher card or intermediate menu.
using System;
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

        private const float TopBarLogicalHeight = 36f;

        private static readonly Color TopBarBgColor = new Color(0.09f, 0.11f, 0.15f, 1f);
        private static readonly Color BackdropBgColor = new Color(0.07f, 0.08f, 0.11f, 1f);
        private static readonly Color BorderLineColor = new Color(0.18f, 0.22f, 0.29f, 1f);
        private static readonly Color VsCodeAccent = new Color(0.13f, 0.46f, 0.84f, 1f);
        private static readonly Color RStudioAccent = new Color(0.22f, 0.52f, 0.78f, 1f);
        private static readonly Color BeekeeperAccent = new Color(0.76f, 0.49f, 0.12f, 1f);
        private static readonly Color SubtleBtnColor = new Color(0.16f, 0.19f, 0.24f, 1f);

        private GameObject hudBtnVsCode;
        private GameObject hudBtnRStudio;
        private GameObject hudBtnBeekeeper;

        private GameObject plusButtonRef;
        private GameObject infoButtonRef;
        private GameObject openCloseButtonRef;
        private bool hidWorkspace;

        // Dedicated top-most Canvas (sortingOrder = 5000) so game HUD icons never draw over the 36px strip
        private Canvas overlayCanvas;
        private GameObject overlayRoot;
        private RectTransform topBarRect;

        private ColoredButton navVsCodeBtn;
        private ColoredButton navRStudioBtn;
        private ColoredButton navBeekeeperBtn;
        private ColoredButton installInlineBtn;
        private TextMeshProUGUI topStatusLabel;

        private readonly Win32StudioEmbedder embedder = new Win32StudioEmbedder();
        private readonly StudioInstallerRunner installer = new StudioInstallerRunner();
        private readonly FarmHudOverlay farmHudOverlay = new FarmHudOverlay();

        private float nextAttachAttempt;
        private float nextLiveSyncTime;
        private float lastSyncTime = -999f;
        private string lastTrackedSaveName;
        private bool initialPrewarmTriggered;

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
            try { StudioWorkspaceSync.SaveEmbedMode?.Invoke(mode); } catch { }
            try { StudioWorkspaceSync.SavePerSaveStudioState(StudioWorkspaceSync.GetActiveSaveDirectory(), ActiveScreen, mode); } catch { }
        }

        public static void LaunchStudioInstallerExternal()
        {
            EnsureCreated();
            if (ActiveScreen == StudioScreenKind.None)
                Instance.SwitchTo(StudioScreenKind.VSCode);
            Instance.StartInGameInstaller();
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
            LiveFarmBridgeServer.Stop();
            StudioMemoryPreloader.StopAndRelease();
            installer.Dispose();
            embedder.Dispose();
            farmHudOverlay.Dispose();
            StudioLogos.DisposeCache();
            if (overlayCanvas != null) Destroy(overlayCanvas.gameObject);
        }

        private void OnApplicationQuit()
        {
            LiveFarmBridgeServer.Stop();
            StudioMemoryPreloader.StopAndRelease();
            installer.Dispose();
            embedder.Dispose();
        }

        private void Update()
        {
            if (!LiveFarmBridgeServer.IsRunning)
                LiveFarmBridgeServer.EnsureStarted();

            if (ActiveScreen != StudioScreenKind.None || LiveFarmBridgeServer.HasRecentFrameSubscriber)
                Application.runInBackground = true;

            if (hudBtnVsCode == null && Time.unscaledTime >= nextAttachAttempt)
            {
                nextAttachAttempt = Time.unscaledTime + 0.5f;
                TryInstallHudButtons();
            }

            // Detect save-slot switch and sync workspace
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
                    SyncWorkspaceNow();
                    initialPrewarmTriggered = false;
                }
                LiveFarmBridgeServer.WriteConnectionFile(saveDir);
                if (StudioWorkspaceSync.TryLoadPerSaveStudioState(saveDir, out var savedMode))
                    embedder.EmbedMode = savedMode;
            }

            // Kick off OS-level RAM pre-loading of core studio binaries on frame 1 so cold disk I/O finishes
            // before VS Code, RStudio, and Beekeeper Studio launch silently in memory.
            if (!StudioMemoryPreloader.IsRunning && StudioMemoryPreloader.LastReport == null)
                StudioMemoryPreloader.StartAsync(StudioWorkspaceSync.PluginDir, StudioWorkspaceSync.GetActiveSaveDirectory());

            // Silently pre-warm VS Code, RStudio, and Beekeeper Studio once RAM preloading completes (or after 2.5s)
            // so disk I/O and 3 Electron cold boots do not stampede simultaneously on startup.
            bool preloadSettled = !StudioMemoryPreloader.IsRunning || Time.unscaledTime >= 2.5f;
            if (!initialPrewarmTriggered && Time.unscaledTime >= 0.9f && preloadSettled)
            {
                initialPrewarmTriggered = true;
                SyncWorkspaceAsync();
                embedder.SchedulePrewarmAll();
            }

            // Mirror native plusButton visibility
            if (hudBtnVsCode != null && plusButtonRef != null)
            {
                bool showHud = plusButtonRef.activeSelf && ActiveScreen == StudioScreenKind.None;
                if (hudBtnVsCode.activeSelf != showHud) hudBtnVsCode.SetActive(showHud);
                if (hudBtnRStudio != null && hudBtnRStudio.activeSelf != showHud) hudBtnRStudio.SetActive(showHud);
                if (hudBtnBeekeeper != null && hudBtnBeekeeper.activeSelf != showHud) hudBtnBeekeeper.SetActive(showHud);
            }

            // Check if background installer finished -> immediately launch & prewarm studios
            if (installer.ConsumeCompletion(out bool ok, out string err))
            {
                if (topStatusLabel != null)
                    topStatusLabel.text = ok ? "" : ("Setup error: " + err);
                if (ok)
                {
                    if (ActiveScreen != StudioScreenKind.None)
                        embedder.Activate(ActiveScreen, out _);
                    initialPrewarmTriggered = false;
                }
            }

            // Poll VS Code commands, live HTTP bridge commands, writeback, breakpoints, 3D tile highlights & plot HUD
            LiveFarmBridgeServer.ProcessPendingCommandsOnMainThread();
            LiveFarmBridgeServer.RefreshStateSnapshotOnMainThread();
            StudioBridgeService.Tick();
            farmHudOverlay.Tick(ActiveScreen != StudioScreenKind.None);

            // Always tick embedder EVERY frame so background pre-warming completes cleanly and active windows never drift
            float topPx = ComputeTopBarHeightPixels();
            embedder.Tick(topPx);

            if (ActiveScreen != StudioScreenKind.None)
            {
                RefreshTopBarStatus(ActiveScreen);

                float interval = StudioWorkspaceSync.AutoSyncSeconds;
                if (interval > 0f && Time.unscaledTime >= nextLiveSyncTime)
                {
                    nextLiveSyncTime = Time.unscaledTime + interval;
                    SyncWorkspaceAsync();
                }
            }
        }

        private void LateUpdate()
        {
            LiveFarmBridgeServer.CaptureFrameIfRequestedOnMainThread();
        }

        private void SyncWorkspaceNow()
        {
            StudioWorkspaceSync.SyncAll(out _);
            lastSyncTime = Time.unscaledTime;
        }

        private void SyncWorkspaceAsync()
        {
            StudioWorkspaceSync.SyncAllAsync();
            lastSyncTime = Time.unscaledTime;
        }

        private float ComputeTopBarHeightPixels()
        {
            if (topBarRect != null && overlayCanvas != null)
            {
                float h = topBarRect.rect.height * overlayCanvas.scaleFactor;
                if (h >= 24f && h <= 120f) return h;
            }
            float sf = overlayCanvas != null && overlayCanvas.scaleFactor > 0.1f ? overlayCanvas.scaleFactor : 1f;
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

                var vsLogo = StudioLogos.GetSprite(StudioScreenKind.VSCode);
                var rsLogo = StudioLogos.GetSprite(StudioScreenKind.RStudio);
                var bkLogo = StudioLogos.GetSprite(StudioScreenKind.Beekeeper);

                var layoutGroup = parent.GetComponent<HorizontalLayoutGroup>() as LayoutGroup
                    ?? parent.GetComponent<GridLayoutGroup>();

                if (layoutGroup != null)
                {
                    int insertIdx = plusGo.transform.GetSiblingIndex();
                    hudBtnBeekeeper = CreateHudLogoButtonInLayout(plusGo, parent, "JavaFarmer_BtnBeekeeper", bkLogo,
                        "Beekeeper Studio\nOpens Beekeeper Studio directly in-game on live farm.sqlite.",
                        insertIdx, () => OpenScreen(StudioScreenKind.Beekeeper));

                    hudBtnRStudio = CreateHudLogoButtonInLayout(plusGo, parent, "JavaFarmer_BtnRStudio", rsLogo,
                        "RStudio Desktop + tidyverse\nOpens RStudio Desktop directly in-game with live farm.sqlite.",
                        insertIdx + 1, () => OpenScreen(StudioScreenKind.RStudio));

                    hudBtnVsCode = CreateHudLogoButtonInLayout(plusGo, parent, "JavaFarmer_BtnVSCode", vsLogo,
                        "Visual Studio Code\nOpens VS Code directly in-game with all 13 language extensions.",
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

                    hudBtnVsCode = CreateHudLogoButtonAnchored(plusRt, parent, "JavaFarmer_BtnVSCode", vsLogo,
                        "Visual Studio Code\nOpens VS Code directly in-game with all 13 language extensions.",
                        edgeX + dir * step * 1f, y, () => OpenScreen(StudioScreenKind.VSCode));

                    hudBtnRStudio = CreateHudLogoButtonAnchored(plusRt, parent, "JavaFarmer_BtnRStudio", rsLogo,
                        "RStudio Desktop + tidyverse\nOpens RStudio Desktop directly in-game with live farm.sqlite.",
                        edgeX + dir * step * 2f, y, () => OpenScreen(StudioScreenKind.RStudio));

                    hudBtnBeekeeper = CreateHudLogoButtonAnchored(plusRt, parent, "JavaFarmer_BtnBeekeeper", bkLogo,
                        "Beekeeper Studio\nOpens Beekeeper Studio directly in-game on live farm.sqlite.",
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

                Log.Info("Installed native top-right HUD logo buttons: VS Code, RStudio, Beekeeper Studio.");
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

        private static GameObject CreateHudLogoButtonAnchored(RectTransform template, Transform parent, string name, Sprite logo, string tooltip, float x, float y, Action onClick)
        {
            var cb = NativeUiFactory.CloneNativeButton(template.gameObject, parent, name, "", tooltip, onClick);
            if (cb == null) return null;
            NativeUiFactory.ApplyButtonLogo(cb, logo, 7f);
            var rt = cb.GetComponent<RectTransform>();
            rt.anchorMin = template.anchorMin;
            rt.anchorMax = template.anchorMax;
            rt.pivot = template.pivot;
            rt.sizeDelta = template.sizeDelta;
            rt.localScale = template.localScale;
            rt.anchoredPosition = new Vector2(x, y);
            return cb.gameObject;
        }

        private static GameObject CreateHudLogoButtonInLayout(GameObject template, Transform parent, string name, Sprite logo, string tooltip, int siblingIndex, Action onClick)
        {
            var cb = NativeUiFactory.CloneNativeButton(template, parent, name, "", tooltip, onClick);
            if (cb == null) return null;
            NativeUiFactory.ApplyButtonLogo(cb, logo, 7f);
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

            // Dedicated top-most Canvas (sortingOrder = 5000) so no game HUD icon ever bleeds through
            var canvasGo = new GameObject("JavaFarmer_StudioOverlayCanvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            DontDestroyOnLoad(canvasGo);
            overlayCanvas = canvasGo.GetComponent<Canvas>();
            overlayCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
            overlayCanvas.overrideSorting = true;
            overlayCanvas.sortingOrder = 5000;

            var scaler = canvasGo.GetComponent<CanvasScaler>();
            var refCanvas = plusButtonRef != null ? plusButtonRef.GetComponentInParent<Canvas>() : NativeUiFactory.FindOverlayCanvas();
            var refScaler = refCanvas != null ? refCanvas.GetComponent<CanvasScaler>() : null;
            if (refScaler != null)
            {
                scaler.uiScaleMode = refScaler.uiScaleMode;
                scaler.referenceResolution = refScaler.referenceResolution;
                scaler.screenMatchMode = refScaler.screenMatchMode;
                scaler.matchWidthOrHeight = refScaler.matchWidthOrHeight;
                scaler.scaleFactor = refScaler.scaleFactor;
            }
            else
            {
                scaler.uiScaleMode = CanvasScaler.ScaleMode.ConstantPixelSize;
                scaler.scaleFactor = 1f;
            }

            // Fullscreen root container (uses explicit RectTransform anchors — ZERO VerticalLayoutGroup stretching!)
            overlayRoot = NativeUiFactory.CreatePanel(overlayCanvas.transform, "JavaFarmer_StudioRoot", BackdropBgColor);
            NativeUiFactory.StretchFill((RectTransform)overlayRoot.transform);

            // Razor-thin, strictly fixed 36px top strip anchored to the top edge
            var topBar = NativeUiFactory.CreatePanel(overlayRoot.transform, "StudioTopBar", TopBarBgColor);
            topBarRect = (RectTransform)topBar.transform;
            topBarRect.anchorMin = new Vector2(0f, 1f);
            topBarRect.anchorMax = new Vector2(1f, 1f);
            topBarRect.pivot = new Vector2(0.5f, 1f);
            topBarRect.anchoredPosition = Vector2.zero;
            topBarRect.sizeDelta = new Vector2(0f, TopBarLogicalHeight);

            var topHlg = topBar.AddComponent<HorizontalLayoutGroup>();
            topHlg.spacing = 6f;
            topHlg.padding = new RectOffset(8, 10, 5, 5);
            topHlg.childControlWidth = true;
            topHlg.childControlHeight = true;
            topHlg.childForceExpandWidth = false;
            topHlg.childForceExpandHeight = false;
            topHlg.childAlignment = TextAnchor.MiddleLeft;

            NativeUiFactory.CreateTopBarButton(topBar.transform, "< Farm", null,
                "Return to Farm View", () => SwitchTo(StudioScreenKind.None), 74f, 26f, SubtleBtnColor);

            AddTopBarDivider(topBar.transform);

            navVsCodeBtn = NativeUiFactory.CreateTopBarButton(topBar.transform, "VS Code",
                StudioLogos.GetSprite(StudioScreenKind.VSCode),
                "Visual Studio Code (+14 language extensions)", () => SwitchTo(StudioScreenKind.VSCode), 104f, 26f, SubtleBtnColor);

            navRStudioBtn = NativeUiFactory.CreateTopBarButton(topBar.transform, "RStudio",
                StudioLogos.GetSprite(StudioScreenKind.RStudio),
                "RStudio Desktop (+ portable R & tidyverse)", () => SwitchTo(StudioScreenKind.RStudio), 102f, 26f, SubtleBtnColor);

            navBeekeeperBtn = NativeUiFactory.CreateTopBarButton(topBar.transform, "Beekeeper",
                StudioLogos.GetSprite(StudioScreenKind.Beekeeper),
                "Beekeeper Studio (live 19-table farm.sqlite)", () => SwitchTo(StudioScreenKind.Beekeeper), 122f, 26f, SubtleBtnColor);

            AddTopBarDivider(topBar.transform);

            NativeUiFactory.CreateTopBarButton(topBar.transform, "Sync", null,
                "Export latest live farm tiles, inventory, drones & upgrades to farm.sqlite",
                () =>
                {
                    SyncWorkspaceNow();
                    if (topStatusLabel != null) topStatusLabel.text = "Synced farm.sqlite";
                }, 58f, 26f, SubtleBtnColor);

            NativeUiFactory.CreateTopBarButton(topBar.transform, "Pipeline", null,
                "Run SQL -> R (tidyverse) -> Java farm pipeline",
                () =>
                {
                    StudioBridgeService.RunPolyglotPipeline(out string msg);
                    if (topStatusLabel != null) topStatusLabel.text = msg;
                }, 80f, 26f, SubtleBtnColor);

            installInlineBtn = NativeUiFactory.CreateTopBarButton(topBar.transform, "Install Studios", null,
                "Download portable VS Code, RStudio + tidyverse & Beekeeper Studio",
                StartInGameInstaller, 118f, 26f, NativeUiFactory.AccentGreen);
            installInlineBtn.gameObject.SetActive(false);

            var spacer = NativeUiFactory.CreatePanel(topBar.transform, "TopSpacer", Color.clear);
            spacer.GetComponent<Image>().raycastTarget = false;
            var spacerLe = spacer.AddComponent<LayoutElement>();
            spacerLe.flexibleWidth = 1f;
            spacerLe.preferredHeight = 26f;

            topStatusLabel = NativeUiFactory.CreateLabel(topBar.transform, "", 11.5f,
                NativeUiFactory.TextMuted, FontStyles.Normal, TextAlignmentOptions.MidlineRight);
            topStatusLabel.enableWordWrapping = false;
            topStatusLabel.overflowMode = TextOverflowModes.Ellipsis;
            var statusLe = topStatusLabel.gameObject.AddComponent<LayoutElement>();
            statusLe.preferredWidth = 240f;
            statusLe.preferredHeight = 26f;
            statusLe.flexibleHeight = 0f;

            // Crisp 1px separator right below the 36px top strip
            var sepLine = NativeUiFactory.CreatePanel(overlayRoot.transform, "TopBarBorder", BorderLineColor);
            sepLine.GetComponent<Image>().raycastTarget = false;
            var sepRt = (RectTransform)sepLine.transform;
            sepRt.anchorMin = new Vector2(0f, 1f);
            sepRt.anchorMax = new Vector2(1f, 1f);
            sepRt.pivot = new Vector2(0.5f, 1f);
            sepRt.anchoredPosition = new Vector2(0f, -TopBarLogicalHeight);
            sepRt.sizeDelta = new Vector2(0f, 1f);

            overlayRoot.SetActive(false);
        }

        private static void AddTopBarDivider(Transform parent)
        {
            var div = NativeUiFactory.CreatePanel(parent, "Divider", BorderLineColor);
            div.GetComponent<Image>().raycastTarget = false;
            var le = div.AddComponent<LayoutElement>();
            le.preferredWidth = 1f;
            le.minWidth = 1f;
            le.flexibleWidth = 0f;
            le.preferredHeight = 18f;
            le.minHeight = 18f;
            le.flexibleHeight = 0f;
        }

        private void RefreshTopBarStatus(StudioScreenKind kind)
        {
            if (kind == StudioScreenKind.None) return;

            bool installing = installer.IsRunning;
            bool attached = embedder.IsWindowAttached(kind);
            string exe = StudioWorkspaceSync.FindExecutable(kind);

            if (installInlineBtn != null)
                installInlineBtn.gameObject.SetActive(string.IsNullOrEmpty(exe) && !installing);

            if (topStatusLabel == null) return;

            if (installing)
                topStatusLabel.text = installer.StatusStep + " (" + Mathf.RoundToInt(installer.Progress01 * 100f) + "%)";
            else if (attached)
                topStatusLabel.text = "JavaFarmer v" + JavaFarmerPlugin.Version;
            else if (!string.IsNullOrEmpty(exe))
            {
                string embStatus = embedder.GetStatus(kind);
                topStatusLabel.text = !string.IsNullOrEmpty(embStatus)
                    ? embStatus
                    : ("Opening " + StudioWorkspaceSync.StudioDisplayName(kind) + "...");
            }
            else
                topStatusLabel.text = StudioWorkspaceSync.StudioDisplayName(kind) + " missing — click Install Studios";
        }

        private void StartInGameInstaller()
        {
            string script = StudioWorkspaceSync.GetSetupScriptPath();
            installer.Start(script, out string msg);
            if (topStatusLabel != null) topStatusLabel.text = msg;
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

                // Never deactivate the game's own native HUD buttons (plusButton/infoButton/openCloseButton):
                // our dedicated overlayCanvas (sortingOrder = 5000) renders above everything, and leaving
                // native buttons untouched guarantees they can NEVER disappear when returning to the Farm.
                if (hudBtnVsCode != null) hudBtnVsCode.SetActive(false);
                if (hudBtnRStudio != null) hudBtnRStudio.SetActive(false);
                if (hudBtnBeekeeper != null) hudBtnBeekeeper.SetActive(false);
            }
            else if (!open && prev != StudioScreenKind.None)
            {
                embedder.HideAll();

                bool researchOpen = MainSim.Inst?.researchMenu != null && MainSim.Inst.researchMenu.IsOpen;

                if (hidWorkspace)
                {
                    hidWorkspace = false;
                    if (!researchOpen && MainSim.Inst?.workspace != null)
                        MainSim.Inst.workspace.gameObject.SetActive(true);
                }

                bool showStudioHud = !researchOpen && (plusButtonRef == null || plusButtonRef.activeSelf);
                if (hudBtnVsCode != null) hudBtnVsCode.SetActive(showStudioHud);
                if (hudBtnRStudio != null) hudBtnRStudio.SetActive(showStudioHud);
                if (hudBtnBeekeeper != null) hudBtnBeekeeper.SetActive(showStudioHud);
            }

            overlayRoot.SetActive(open);

            NativeUiFactory.SetButtonHighlight(navVsCodeBtn, screen == StudioScreenKind.VSCode, VsCodeAccent);
            NativeUiFactory.SetButtonHighlight(navRStudioBtn, screen == StudioScreenKind.RStudio, RStudioAccent);
            NativeUiFactory.SetButtonHighlight(navBeekeeperBtn, screen == StudioScreenKind.Beekeeper, BeekeeperAccent);

            if (open)
            {
                // Instant 0ms studio reveal FIRST (never stall the click waiting on SQLite export!)
                embedder.Activate(screen, out string msg);
                if (topStatusLabel != null) topStatusLabel.text = msg ?? "";
                RefreshTopBarStatus(screen);

                float interval = StudioWorkspaceSync.AutoSyncSeconds;
                nextLiveSyncTime = Time.unscaledTime + (interval > 0f ? interval : 5f);
                if (Time.unscaledTime - lastSyncTime > 3f)
                    SyncWorkspaceAsync();
                StudioWorkspaceSync.SavePerSaveStudioState(StudioWorkspaceSync.GetActiveSaveDirectory(), screen, embedder.EmbedMode);
            }
        }
    }
}
