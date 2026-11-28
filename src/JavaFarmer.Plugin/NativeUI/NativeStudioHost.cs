// Native Studio Host & Top-Right HUD Buttons for JavaFarmer.Plugin
// Zero fallbacks: embeds the REAL Visual Studio Code (+13 official language extensions),
// REAL RStudio Desktop (+ portable R + tidyverse), and REAL Beekeeper Studio directly inside
// The Farmer Was Replaced below a sleek 44px native uGUI top bar, with a live native progress bar.
using System;
using System.Diagnostics;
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

        private const float TopBarLogicalHeight = 44f;

        private static readonly Color VsCodeAccent = new Color(0.16f, 0.47f, 0.88f, 1f);
        private static readonly Color RStudioAccent = new Color(0.11f, 0.58f, 0.78f, 1f);
        private static readonly Color BeekeeperAccent = new Color(0.82f, 0.53f, 0.14f, 1f);
        private static readonly Color CardBorderColor = new Color(0.22f, 0.27f, 0.34f, 1f);
        private static readonly Color CardBgColor = new Color(0.10f, 0.12f, 0.16f, 1f);
        private static readonly Color TrackBgColor = new Color(0.16f, 0.19f, 0.25f, 1f);
        private static readonly Color PillBgColor = new Color(0.15f, 0.20f, 0.27f, 1f);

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

        private ColoredButton navVsCodeBtn;
        private ColoredButton navRStudioBtn;
        private ColoredButton navBeekeeperBtn;
        private ColoredButton modeBtn;
        private TextMeshProUGUI topStatusLabel;

        // Sleek centered studio host card with real native uGUI progress bar
        private GameObject hostCardPanel;
        private Image cardAccentStripe;
        private Image badgeBg;
        private TextMeshProUGUI badgeText;
        private TextMeshProUGUI cardTitleText;
        private TextMeshProUGUI cardSubtitleText;
        private Image statusPillBg;
        private TextMeshProUGUI statusPillText;

        private GameObject progressSection;
        private TextMeshProUGUI progressStepText;
        private TextMeshProUGUI progressPctText;
        private RectTransform progressFillRect;
        private Image progressFillImg;

        private TextMeshProUGUI metaLineText;
        private ColoredButton primaryActionBtn;
        private ColoredButton secondaryActionBtn;
        private ColoredButton installActionBtn;

        private readonly Win32StudioEmbedder embedder = new Win32StudioEmbedder();
        private readonly StudioInstallerRunner installer = new StudioInstallerRunner();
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
            installer.Dispose();
            embedder.Dispose();
            farmHudOverlay.Dispose();
        }

        private void OnApplicationQuit()
        {
            installer.Dispose();
            embedder.Dispose();
        }

        private void Update()
        {
            if (hudBtnVsCode == null && Time.unscaledTime >= nextAttachAttempt)
            {
                nextAttachAttempt = Time.unscaledTime + 0.5f;
                TryInstallHudButtons();
            }

            // Detect save-slot switch and restore per-save embed mode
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

            // Mirror native plusButton visibility
            if (hudBtnVsCode != null && plusButtonRef != null)
            {
                bool showHud = plusButtonRef.activeSelf && ActiveScreen == StudioScreenKind.None;
                if (hudBtnVsCode.activeSelf != showHud) hudBtnVsCode.SetActive(showHud);
                if (hudBtnRStudio != null && hudBtnRStudio.activeSelf != showHud) hudBtnRStudio.SetActive(showHud);
                if (hudBtnBeekeeper != null && hudBtnBeekeeper.activeSelf != showHud) hudBtnBeekeeper.SetActive(showHud);
            }

            // Check if background installer finished -> auto-launch active studio immediately
            if (installer.ConsumeCompletion(out bool ok, out string err))
            {
                if (topStatusLabel != null)
                    topStatusLabel.text = ok ? "Studios ready — launching..." : ("Setup error: " + err);
                if (ok && ActiveScreen != StudioScreenKind.None)
                {
                    embedder.Activate(ActiveScreen, out string launchMsg);
                    if (topStatusLabel != null && !string.IsNullOrEmpty(launchMsg))
                        topStatusLabel.text = launchMsg;
                }
            }

            // Poll VS Code commands, RStudio/Beekeeper writeback, breakpoints, 3D tile highlights & plot HUD
            StudioBridgeService.Tick();
            farmHudOverlay.Tick(ActiveScreen != StudioScreenKind.None);

            if (ActiveScreen != StudioScreenKind.None)
            {
                float topPx = ComputeTopBarHeightPixels();
                embedder.Tick(topPx);
                RefreshHostCard(ActiveScreen);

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
                        "Beekeeper Studio\nOpens bundled Beekeeper Studio docked inside the game on live farm.sqlite.",
                        insertIdx, () => OpenScreen(StudioScreenKind.Beekeeper));

                    hudBtnRStudio = CreateHudButtonInLayout(plusGo, parent, "JavaFarmer_BtnRStudio", "R",
                        "RStudio Desktop + tidyverse\nOpens bundled RStudio Desktop docked inside the game with live farm.sqlite.",
                        insertIdx + 1, () => OpenScreen(StudioScreenKind.RStudio));

                    hudBtnVsCode = CreateHudButtonInLayout(plusGo, parent, "JavaFarmer_BtnVSCode", "++",
                        "Visual Studio Code\nOpens bundled VS Code docked inside the game with all 13 language extensions.",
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
                        "Visual Studio Code\nOpens bundled VS Code docked inside the game with all 13 language extensions.",
                        edgeX + dir * step * 1f, y, () => OpenScreen(StudioScreenKind.VSCode));

                    hudBtnRStudio = CreateHudButtonAnchored(plusRt, parent, "JavaFarmer_BtnRStudio", "R",
                        "RStudio Desktop + tidyverse\nOpens bundled RStudio Desktop docked inside the game with live farm.sqlite.",
                        edgeX + dir * step * 2f, y, () => OpenScreen(StudioScreenKind.RStudio));

                    hudBtnBeekeeper = CreateHudButtonAnchored(plusRt, parent, "JavaFarmer_BtnBeekeeper", "SQL",
                        "Beekeeper Studio\nOpens bundled Beekeeper Studio docked inside the game on live farm.sqlite.",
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

            overlayRoot = NativeUiFactory.CreatePanel(hostCanvas.transform, "JavaFarmer_NativeStudioScreen", NativeUiFactory.BgEditor);
            NativeUiFactory.StretchFill((RectTransform)overlayRoot.transform);
            NativeUiFactory.AddVLayout(overlayRoot, 0f, 0, true, false);
            overlayRoot.transform.SetAsLastSibling();

            // Clean, spacious 44px Native Top Bar
            var topBar = NativeUiFactory.CreatePanel(overlayRoot.transform, "StudioTopBar", NativeUiFactory.BgHeader);
            topBarRect = (RectTransform)topBar.transform;
            topBar.AddComponent<LayoutElement>().preferredHeight = TopBarLogicalHeight;
            var topLayout = NativeUiFactory.AddHLayout(topBar, 6f, 6, false, true);
            topLayout.padding = new RectOffset(10, 12, 6, 6);

            NativeUiFactory.CreateButton(topBar.transform, "< Farm", "Return to Farm View", () => SwitchTo(StudioScreenKind.None), 78f, 32f);
            AddTopBarDivider(topBar.transform);

            navVsCodeBtn = NativeUiFactory.CreateButton(topBar.transform, "VS Code", "Visual Studio Code (+13 official language extensions)", () => SwitchTo(StudioScreenKind.VSCode), 92f, 32f);
            navRStudioBtn = NativeUiFactory.CreateButton(topBar.transform, "RStudio", "RStudio Desktop (+ portable R & tidyverse)", () => SwitchTo(StudioScreenKind.RStudio), 92f, 32f);
            navBeekeeperBtn = NativeUiFactory.CreateButton(topBar.transform, "Beekeeper", "Beekeeper Studio (live 19-table farm.sqlite)", () => SwitchTo(StudioScreenKind.Beekeeper), 104f, 32f);

            AddTopBarDivider(topBar.transform);

            NativeUiFactory.CreateButton(topBar.transform, "Sync",
                "Export latest live farm tiles, inventory, drones & upgrades to farm.sqlite and CSV/JSON",
                () =>
                {
                    StudioWorkspaceSync.SyncAll(out string msg);
                    if (topStatusLabel != null) topStatusLabel.text = msg;
                }, 66f, 32f, NativeUiFactory.AccentGreen);

            NativeUiFactory.CreateButton(topBar.transform, "Pipeline",
                "Run SQL -> R (tidyverse) -> Java farm pipeline in order",
                () =>
                {
                    StudioBridgeService.RunPolyglotPipeline(out string msg);
                    if (topStatusLabel != null) topStatusLabel.text = msg;
                }, 80f, 32f, VsCodeAccent);

            modeBtn = NativeUiFactory.CreateButton(topBar.transform, "Docked",
                "Cycle embed mode: Docked Overlay -> Native Child -> Pop-Out Window",
                CycleEmbedMode, 84f, 32f);

            NativeUiFactory.CreateButton(topBar.transform, "Folder",
                "Open active save folder (code files, farm.sqlite, exports/)",
                OpenSaveFolder, 68f, 32f);

            var spacer = NativeUiFactory.CreatePanel(topBar.transform, "TopSpacer", Color.clear);
            spacer.GetComponent<Image>().raycastTarget = false;
            spacer.AddComponent<LayoutElement>().flexibleWidth = 1f;

            topStatusLabel = NativeUiFactory.CreateLabel(topBar.transform, "Live SQLite · 19 Tables", 12f,
                NativeUiFactory.TextMuted, FontStyles.Normal, TextAlignmentOptions.MidlineRight);
            topStatusLabel.enableWordWrapping = false;
            topStatusLabel.overflowMode = TextOverflowModes.Ellipsis;
            topStatusLabel.gameObject.AddComponent<LayoutElement>().preferredWidth = 220f;

            // Subtle 1px separator line below the top bar
            var sepLine = NativeUiFactory.CreatePanel(overlayRoot.transform, "TopBarBorder", CardBorderColor);
            sepLine.GetComponent<Image>().raycastTarget = false;
            sepLine.AddComponent<LayoutElement>().preferredHeight = 1f;

            // Content container below the top bar
            var contentHost = NativeUiFactory.CreatePanel(overlayRoot.transform, "StudioContentHost", NativeUiFactory.BgEditor);
            var hostLe = contentHost.AddComponent<LayoutElement>();
            hostLe.flexibleHeight = 1f;
            hostLe.flexibleWidth = 1f;

            BuildHostCard(contentHost.transform);

            overlayRoot.SetActive(false);
            UpdateModeButtonLabel();
        }

        private static void AddTopBarDivider(Transform parent)
        {
            var div = NativeUiFactory.CreatePanel(parent, "Divider", CardBorderColor);
            div.GetComponent<Image>().raycastTarget = false;
            var le = div.AddComponent<LayoutElement>();
            le.preferredWidth = 1f;
            le.minWidth = 1f;
            le.preferredHeight = 20f;
        }

        private void BuildHostCard(Transform parent)
        {
            hostCardPanel = NativeUiFactory.CreatePanel(parent, "StudioHostBackdrop", NativeUiFactory.BgEditor);
            NativeUiFactory.StretchFill((RectTransform)hostCardPanel.transform);

            // Outer 1px border frame
            var borderFrame = NativeUiFactory.CreatePanel(hostCardPanel.transform, "StudioCardFrame", CardBorderColor);
            var frameRt = (RectTransform)borderFrame.transform;
            frameRt.anchorMin = new Vector2(0.5f, 0.5f);
            frameRt.anchorMax = new Vector2(0.5f, 0.5f);
            frameRt.pivot = new Vector2(0.5f, 0.5f);
            frameRt.sizeDelta = new Vector2(640f, 290f);
            frameRt.anchoredPosition = Vector2.zero;

            // Inner dark slate card
            var card = NativeUiFactory.CreatePanel(borderFrame.transform, "StudioCard", CardBgColor);
            NativeUiFactory.StretchFill((RectTransform)card.transform, 1f, 1f, 1f, 1f);
            NativeUiFactory.AddVLayout(card, 0f, 0, true, false);

            // 4px Colored Top Accent Stripe
            var stripe = NativeUiFactory.CreatePanel(card.transform, "AccentStripe", VsCodeAccent);
            stripe.GetComponent<Image>().raycastTarget = false;
            stripe.AddComponent<LayoutElement>().preferredHeight = 4f;
            cardAccentStripe = stripe.GetComponent<Image>();

            // Card Body Container
            var body = NativeUiFactory.CreatePanel(card.transform, "CardBody", Color.clear);
            body.GetComponent<Image>().raycastTarget = false;
            body.AddComponent<LayoutElement>().flexibleHeight = 1f;
            var bodyVlg = NativeUiFactory.AddVLayout(body, 16f, 24, true, false);
            bodyVlg.padding = new RectOffset(28, 28, 22, 22);

            // Row 1: Studio Monogram Badge + Title/Subtitle + Status Pill
            var headerRow = NativeUiFactory.CreatePanel(body.transform, "HeaderRow", Color.clear);
            headerRow.GetComponent<Image>().raycastTarget = false;
            headerRow.AddComponent<LayoutElement>().preferredHeight = 50f;
            NativeUiFactory.AddHLayout(headerRow, 14f, 0, false, true);

            var badgeGo = NativeUiFactory.CreatePanel(headerRow.transform, "StudioBadge", VsCodeAccent);
            badgeGo.GetComponent<Image>().raycastTarget = false;
            badgeBg = badgeGo.GetComponent<Image>();
            var badgeLe = badgeGo.AddComponent<LayoutElement>();
            badgeLe.preferredWidth = 48f;
            badgeLe.preferredHeight = 48f;
            badgeText = NativeUiFactory.CreateLabel(badgeGo.transform, "++", 18f, Color.white, FontStyles.Bold, TextAlignmentOptions.Center);
            NativeUiFactory.StretchFill((RectTransform)badgeText.transform);

            var titleCol = NativeUiFactory.CreatePanel(headerRow.transform, "TitleCol", Color.clear);
            titleCol.GetComponent<Image>().raycastTarget = false;
            titleCol.AddComponent<LayoutElement>().flexibleWidth = 1f;
            NativeUiFactory.AddVLayout(titleCol, 2f, 0, true, false);

            cardTitleText = NativeUiFactory.CreateLabel(titleCol.transform, "Visual Studio Code", 20f, NativeUiFactory.TextPrimary, FontStyles.Bold);
            cardTitleText.gameObject.AddComponent<LayoutElement>().preferredHeight = 26f;

            cardSubtitleText = NativeUiFactory.CreateLabel(titleCol.transform, "13 Official Language Extensions · IntelliSense & Tasks", 13f, NativeUiFactory.TextMuted);
            cardSubtitleText.gameObject.AddComponent<LayoutElement>().preferredHeight = 20f;

            var pillGo = NativeUiFactory.CreatePanel(headerRow.transform, "StatusPill", PillBgColor);
            pillGo.GetComponent<Image>().raycastTarget = false;
            statusPillBg = pillGo.GetComponent<Image>();
            var pillLe = pillGo.AddComponent<LayoutElement>();
            pillLe.preferredWidth = 112f;
            pillLe.preferredHeight = 28f;
            statusPillText = NativeUiFactory.CreateLabel(pillGo.transform, "Bundled", 12f, NativeUiFactory.TextPrimary, FontStyles.Bold, TextAlignmentOptions.Center);
            NativeUiFactory.StretchFill((RectTransform)statusPillText.transform, 6f, 6f, 2f, 2f);

            // Row 2: Live Progress Bar Section (Step Label + % + Smooth Fill Bar)
            progressSection = NativeUiFactory.CreatePanel(body.transform, "ProgressSection", Color.clear);
            progressSection.GetComponent<Image>().raycastTarget = false;
            progressSection.AddComponent<LayoutElement>().preferredHeight = 48f;
            NativeUiFactory.AddVLayout(progressSection, 8f, 0, true, false);

            var progLabelRow = NativeUiFactory.CreatePanel(progressSection.transform, "ProgressLabelRow", Color.clear);
            progLabelRow.GetComponent<Image>().raycastTarget = false;
            progLabelRow.AddComponent<LayoutElement>().preferredHeight = 20f;
            NativeUiFactory.AddHLayout(progLabelRow, 8f, 0, false, true);

            progressStepText = NativeUiFactory.CreateLabel(progLabelRow.transform, "Launching...", 13f, NativeUiFactory.TextPrimary);
            progressStepText.enableWordWrapping = false;
            progressStepText.overflowMode = TextOverflowModes.Ellipsis;
            progressStepText.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

            progressPctText = NativeUiFactory.CreateLabel(progLabelRow.transform, "0%", 13f, NativeUiFactory.TextPrimary, FontStyles.Bold, TextAlignmentOptions.MidlineRight);
            progressPctText.gameObject.AddComponent<LayoutElement>().preferredWidth = 48f;

            var trackGo = NativeUiFactory.CreatePanel(progressSection.transform, "ProgressTrack", TrackBgColor);
            trackGo.GetComponent<Image>().raycastTarget = false;
            trackGo.AddComponent<LayoutElement>().preferredHeight = 12f;

            var fillGo = NativeUiFactory.CreatePanel(trackGo.transform, "ProgressFill", VsCodeAccent);
            fillGo.GetComponent<Image>().raycastTarget = false;
            progressFillImg = fillGo.GetComponent<Image>();
            progressFillRect = (RectTransform)fillGo.transform;
            progressFillRect.anchorMin = Vector2.zero;
            progressFillRect.anchorMax = new Vector2(0.05f, 1f);
            progressFillRect.offsetMin = Vector2.zero;
            progressFillRect.offsetMax = Vector2.zero;

            // Row 3: Compact Metadata Bar
            metaLineText = NativeUiFactory.CreateLabel(body.transform, "", 12.5f, NativeUiFactory.TextMuted);
            metaLineText.gameObject.AddComponent<LayoutElement>().preferredHeight = 36f;

            // Row 4: Clean Footer Action Buttons
            var btnRow = NativeUiFactory.CreatePanel(body.transform, "ActionButtons", Color.clear);
            btnRow.GetComponent<Image>().raycastTarget = false;
            btnRow.AddComponent<LayoutElement>().preferredHeight = 36f;
            NativeUiFactory.AddHLayout(btnRow, 10f, 0, false, true);

            primaryActionBtn = NativeUiFactory.CreateButton(btnRow.transform, "Launch / Focus",
                "Launch or focus the real desktop application docked inside this game screen",
                () =>
                {
                    if (ActiveScreen == StudioScreenKind.None) return;
                    embedder.Activate(ActiveScreen, out string msg);
                    if (topStatusLabel != null) topStatusLabel.text = msg;
                    RefreshHostCard(ActiveScreen);
                }, 150f, 34f, VsCodeAccent);

            secondaryActionBtn = NativeUiFactory.CreateButton(btnRow.transform, "Re-Attach Window",
                "Capture and dock an already-open VS Code, RStudio, or Beekeeper window",
                () =>
                {
                    if (ActiveScreen == StudioScreenKind.None) return;
                    bool ok = embedder.TryReattach(ActiveScreen);
                    if (topStatusLabel != null)
                        topStatusLabel.text = ok ? "Window re-attached!" : "No open window found yet.";
                    RefreshHostCard(ActiveScreen);
                }, 150f, 34f);

            installActionBtn = NativeUiFactory.CreateButton(btnRow.transform, "Download Studios",
                "Downloads portable VS Code (+13 ext), RStudio + tidyverse & Beekeeper with live progress",
                StartInGameInstaller, 165f, 34f, NativeUiFactory.AccentGreen);
        }

        private static Color GetStudioAccent(StudioScreenKind kind)
        {
            if (kind == StudioScreenKind.RStudio) return RStudioAccent;
            if (kind == StudioScreenKind.Beekeeper) return BeekeeperAccent;
            return VsCodeAccent;
        }

        private void RefreshHostCard(StudioScreenKind kind)
        {
            if (hostCardPanel == null || kind == StudioScreenKind.None) return;

            Color accent = GetStudioAccent(kind);
            if (cardAccentStripe != null) cardAccentStripe.color = accent;
            if (badgeBg != null) badgeBg.color = accent;
            if (progressFillImg != null) progressFillImg.color = accent;

            if (badgeText != null)
                badgeText.text = kind == StudioScreenKind.VSCode ? "++" : kind == StudioScreenKind.RStudio ? "R" : "SQL";
            if (cardTitleText != null)
                cardTitleText.text = StudioWorkspaceSync.StudioDisplayName(kind);
            if (cardSubtitleText != null)
            {
                cardSubtitleText.text = kind == StudioScreenKind.VSCode
                    ? "13 Official Language Extensions · IntelliSense & Run Tasks"
                    : kind == StudioScreenKind.RStudio
                        ? "Bundled Portable R + tidyverse · Live farm.sqlite Bridge"
                        : "Live 19-Table SQLite 3 Database · Views & Exports";
            }

            string saveName = StudioWorkspaceSync.GetActiveSaveName();
            string exe = StudioWorkspaceSync.FindExecutable(kind);
            bool bundled = StudioWorkspaceSync.IsBundledInExe(kind);
            bool attached = embedder.IsWindowAttached(kind);
            bool launching = embedder.IsLaunching(kind);
            bool installing = installer.IsRunning;

            if (metaLineText != null)
            {
                metaLineText.text = "Save Slot: " + saveName + "   ·   Live DB: farm.sqlite (19 tables + CSV/JSON)\n" +
                    (bundled ? "Source: Bundled inside JavaFarmer.exe (100% offline)"
                        : !string.IsNullOrEmpty(exe) ? "Source: " + exe
                        : "This dev build does not contain the portable studios folder yet — use JavaFarmer.exe or click Download Studios.");
            }

            float pct01 = 0f;
            string stepText = "";
            string pillText = "Ready";
            Color pillColor = PillBgColor;

            if (installing)
            {
                pct01 = installer.Progress01;
                stepText = installer.StatusStep;
                pillText = "Installing";
                pillColor = NativeUiFactory.AccentGreen;
            }
            else if (attached)
            {
                pct01 = 1f;
                stepText = embedder.EmbedMode == StudioEmbedMode.PopOut
                    ? StudioWorkspaceSync.StudioDisplayName(kind) + " is open in Pop-Out mode — click Pop-Out in the top bar to re-dock."
                    : StudioWorkspaceSync.StudioDisplayName(kind) + " is docked seamlessly below the top bar.";
                pillText = embedder.EmbedMode == StudioEmbedMode.PopOut ? "Pop-Out" : "Active";
                pillColor = NativeUiFactory.AccentGreen;
            }
            else if (launching)
            {
                embedder.GetLaunchProgress(kind, out pct01, out stepText);
                pillText = "Launching";
                pillColor = accent;
            }
            else if (!string.IsNullOrEmpty(exe))
            {
                pct01 = 1f;
                stepText = bundled ? "Bundled studio ready — click Launch / Focus." : "Studio ready — click Launch / Focus.";
                pillText = bundled ? "Bundled" : "Installed";
                pillColor = accent;
            }
            else
            {
                pct01 = 0f;
                stepText = "Studio binaries not found — click Download Studios (progress appears here).";
                pillText = "Missing";
                pillColor = BeekeeperAccent;
            }

            if (statusPillText != null) statusPillText.text = pillText;
            if (statusPillBg != null) statusPillBg.color = pillColor;
            if (progressStepText != null) progressStepText.text = stepText;
            if (progressPctText != null) progressPctText.text = Mathf.RoundToInt(pct01 * 100f) + "%";
            if (progressFillRect != null)
                progressFillRect.anchorMax = new Vector2(Mathf.Clamp01(pct01), 1f);

            // Hide Download Studios button completely when studio is already bundled inside the .exe!
            if (installActionBtn != null)
                installActionBtn.gameObject.SetActive(string.IsNullOrEmpty(exe) && !installing);
            if (primaryActionBtn != null)
                primaryActionBtn.gameObject.SetActive(!string.IsNullOrEmpty(exe) && !installing);
            if (secondaryActionBtn != null)
                secondaryActionBtn.gameObject.SetActive(!string.IsNullOrEmpty(exe) && !installing);
        }

        private void CycleEmbedMode()
        {
            StudioEmbedMode next = embedder.EmbedMode == StudioEmbedMode.DockedOverlay
                ? StudioEmbedMode.NativeChild
                : embedder.EmbedMode == StudioEmbedMode.NativeChild
                    ? StudioEmbedMode.PopOut
                    : StudioEmbedMode.DockedOverlay;
            ConfigureEmbedMode(next);
            RefreshHostCard(ActiveScreen);
        }

        private void UpdateModeButtonLabel()
        {
            if (modeBtn == null) return;
            string lbl = embedder.EmbedMode == StudioEmbedMode.DockedOverlay ? "Docked"
                : embedder.EmbedMode == StudioEmbedMode.NativeChild ? "Child"
                : "Pop-Out";
            try { modeBtn.Text = lbl; } catch { }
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

        private void StartInGameInstaller()
        {
            string script = StudioWorkspaceSync.GetSetupScriptPath();
            installer.Start(script, out string msg);
            if (topStatusLabel != null) topStatusLabel.text = msg;
            RefreshHostCard(ActiveScreen);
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

            NativeUiFactory.SetButtonHighlight(navVsCodeBtn, screen == StudioScreenKind.VSCode, VsCodeAccent);
            NativeUiFactory.SetButtonHighlight(navRStudioBtn, screen == StudioScreenKind.RStudio, RStudioAccent);
            NativeUiFactory.SetButtonHighlight(navBeekeeperBtn, screen == StudioScreenKind.Beekeeper, BeekeeperAccent);

            if (open)
            {
                float interval = StudioWorkspaceSync.AutoSyncSeconds;
                nextLiveSyncTime = Time.unscaledTime + (interval > 0f ? interval : 5f);
                StudioWorkspaceSync.SavePerSaveStudioState(StudioWorkspaceSync.GetActiveSaveDirectory(), screen, embedder.EmbedMode);

                embedder.Activate(screen, out string msg);
                if (topStatusLabel != null && !string.IsNullOrEmpty(msg))
                    topStatusLabel.text = msg;
                RefreshHostCard(screen);
            }
        }
    }
}
