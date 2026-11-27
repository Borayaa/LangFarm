// Native Studio Host & Top-Right HUD Buttons for JavaFarmer.Plugin
// 1. Clones the game's OWN native top-right HUD button (OverlayUI/ResearchCanvas/Buttons/AddFileButton)
//    to place three native buttons right alongside '+' (new file), 'i' (info), and Upgrade:
//      - '++'  : VS Code Screen [F6]
//      - 'R'   : RStudio Workbench Screen [F8]
//      - 'SQL' : Beekeeper Studio Screen [F7]
//    Each tooltip displays the name and keyboard shortcut.
// 2. Hosts the full-screen native uGUI studio screens directly inside the game's OverlayUI Canvas (ZERO IMGUI).
using System;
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

        private GameObject hudBtnVsCode;
        private GameObject hudBtnRStudio;
        private GameObject hudBtnBeekeeper;
        private GameObject addFileButtonRef;

        private GameObject overlayRoot;
        private ColoredButton navFarmBtn;
        private ColoredButton navVsCodeBtn;
        private ColoredButton navRStudioBtn;
        private ColoredButton navBeekeeperBtn;

        private VsCodeScreen vsCodeScreen;
        private RStudioScreen rStudioScreen;
        private BeekeeperStudioScreen beekeeperScreen;

        private float nextAttachAttempt;

        public static void EnsureCreated()
        {
            if (Instance != null) return;
            var go = new GameObject("JavaFarmer_NativeStudioHost");
            DontDestroyOnLoad(go);
            Instance = go.AddComponent<NativeStudioHost>();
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
            rStudioScreen?.Dispose();
        }

        private void Update()
        {
            // Periodically attach HUD buttons on scene load / reload
            if (hudBtnVsCode == null && Time.unscaledTime >= nextAttachAttempt)
            {
                nextAttachAttempt = Time.unscaledTime + 0.5f;
                TryInstallHudButtons();
            }

            // Mirror native AddFileButton visibility (hides automatically during Pause menu or Research tree)
            if (hudBtnVsCode != null && addFileButtonRef != null)
            {
                bool showHud = addFileButtonRef.activeSelf && ActiveScreen == StudioScreenKind.None;
                if (hudBtnVsCode.activeSelf != showHud) hudBtnVsCode.SetActive(showHud);
                if (hudBtnRStudio != null && hudBtnRStudio.activeSelf != showHud) hudBtnRStudio.SetActive(showHud);
                if (hudBtnBeekeeper != null && hudBtnBeekeeper.activeSelf != showHud) hudBtnBeekeeper.SetActive(showHud);
            }

            // Global shortcuts (always shown on the native HUD button tooltips too)
            if (Input.GetKeyDown(KeyCode.F6)) ToggleScreen(StudioScreenKind.VSCode);
            else if (Input.GetKeyDown(KeyCode.F7)) ToggleScreen(StudioScreenKind.Beekeeper);
            else if (Input.GetKeyDown(KeyCode.F8)) ToggleScreen(StudioScreenKind.RStudio);
            else if (ActiveScreen != StudioScreenKind.None && Input.GetKeyDown(KeyCode.Escape))
                SwitchTo(StudioScreenKind.None);

            // Delegate screen-local keyboard shortcuts
            if (ActiveScreen == StudioScreenKind.VSCode) vsCodeScreen?.HandleShortcuts();
            else if (ActiveScreen == StudioScreenKind.RStudio) rStudioScreen?.HandleShortcuts();
            else if (ActiveScreen == StudioScreenKind.Beekeeper) beekeeperScreen?.HandleShortcuts();
        }

        private void TryInstallHudButtons()
        {
            try
            {
                var buttonsGroup = GameObject.Find("OverlayUI/ResearchCanvas/Buttons");
                if (buttonsGroup == null) return;

                var tf = buttonsGroup.transform;
                var addBtn = tf.Find("AddFileButton") as RectTransform;
                var infoBtn = tf.Find("InfoButton") as RectTransform;
                if (addBtn == null) return;

                addFileButtonRef = addBtn.gameObject;

                // Clean any previous clones after reload
                DestroyChildIfPresent(tf, "JavaFarmer_BtnVSCode");
                DestroyChildIfPresent(tf, "JavaFarmer_BtnRStudio");
                DestroyChildIfPresent(tf, "JavaFarmer_BtnBeekeeper");

                float step = infoBtn != null ? Mathf.Abs(infoBtn.anchoredPosition.x - addBtn.anchoredPosition.x) : 77f;
                if (step < 40f) step = 77f;

                // Place ++, R, and SQL right beside AddFileButton (+) using the game's exact native button system
                hudBtnVsCode = CreateHudButton(addBtn, tf, "JavaFarmer_BtnVSCode", "++",
                    "VS Code Editor [F6]\nMove to the full-screen VS Code workspace (Explorer, Search, Extensions, Tabs & Problems).",
                    addBtn.anchoredPosition.x - step * 1f, addBtn.anchoredPosition.y,
                    () => OpenScreen(StudioScreenKind.VSCode));

                hudBtnRStudio = CreateHudButton(addBtn, tf, "JavaFarmer_BtnRStudio", "R",
                    "RStudio Workbench [F8]\nMove to the 4-pane RStudio screen (Source, Console, Environment/History, Plots & Data Viewer).",
                    addBtn.anchoredPosition.x - step * 2f, addBtn.anchoredPosition.y,
                    () => OpenScreen(StudioScreenKind.RStudio));

                hudBtnBeekeeper = CreateHudButton(addBtn, tf, "JavaFarmer_BtnBeekeeper", "SQL",
                    "Beekeeper Studio [F7]\nMove to the Beekeeper Studio SQLite screen (Tables, Multi-Tab SQL Editor & Results Grid).",
                    addBtn.anchoredPosition.x - step * 3f, addBtn.anchoredPosition.y,
                    () => OpenScreen(StudioScreenKind.Beekeeper));

                // Shift WarningIcon leftward if present so it never collides with our new native buttons
                var warn = tf.Find("WarningIcon") as RectTransform;
                if (warn != null && warn.anchoredPosition.x > addBtn.anchoredPosition.x - step * 3.8f)
                {
                    warn.anchoredPosition = new Vector2(addBtn.anchoredPosition.x - step * 4.1f, warn.anchoredPosition.y);
                }

                Log.Info("Installed native top-right HUD buttons beside AddFileButton: ++ [F6], R [F8], SQL [F7].");
            }
            catch (Exception ex)
            {
                Log.Warn("NativeStudioHost HUD button setup deferred: " + ex.Message);
            }
        }

        private static GameObject CreateHudButton(RectTransform template, Transform parent, string name, string label, string tooltip, float x, float y, Action onClick)
        {
            var cb = NativeUiFactory.CloneNativeButton(template.gameObject, parent, name, label, tooltip, onClick);
            var rt = cb.GetComponent<RectTransform>();
            rt.anchorMin = template.anchorMin;
            rt.anchorMax = template.anchorMax;
            rt.pivot = template.pivot;
            rt.sizeDelta = template.sizeDelta;
            rt.anchoredPosition = new Vector2(x, y);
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
            var canvas = NativeUiFactory.FindOverlayCanvas();
            if (canvas == null) return;

            overlayRoot = NativeUiFactory.CreatePanel(canvas.transform, "JavaFarmer_NativeStudioScreen", NativeUiFactory.BgWindow);
            NativeUiFactory.StretchFill((RectTransform)overlayRoot.transform);
            NativeUiFactory.AddVLayout(overlayRoot, 0f, 0, true, false);
            overlayRoot.transform.SetAsLastSibling();

            // Shared Native Top Navigation Bar (matches the game's top chrome)
            var topBar = NativeUiFactory.CreatePanel(overlayRoot.transform, "StudioTopBar", NativeUiFactory.BgHeader);
            topBar.AddComponent<LayoutElement>().preferredHeight = 42f;
            NativeUiFactory.AddHLayout(topBar, 6f, 6, false, true);

            navFarmBtn = NativeUiFactory.CreateButton(topBar.transform, "< Farm", "Return to Farm View [Esc]", () => SwitchTo(StudioScreenKind.None), 96f, 30f);
            navVsCodeBtn = NativeUiFactory.CreateButton(topBar.transform, "++ VS Code", "VS Code Editor [F6]", () => SwitchTo(StudioScreenKind.VSCode), 124f, 30f);
            navRStudioBtn = NativeUiFactory.CreateButton(topBar.transform, "R  RStudio", "RStudio Workbench [F8]", () => SwitchTo(StudioScreenKind.RStudio), 124f, 30f);
            navBeekeeperBtn = NativeUiFactory.CreateButton(topBar.transform, "SQL  Beekeeper", "Beekeeper Studio [F7]", () => SwitchTo(StudioScreenKind.Beekeeper), 146f, 30f);

            var spacer = NativeUiFactory.CreatePanel(topBar.transform, "TopSpacer", Color.clear);
            spacer.AddComponent<LayoutElement>().flexibleWidth = 1f;

            NativeUiFactory.CreateLabel(topBar.transform, "Offline Mode · Leaderboards Disabled", 12f, NativeUiFactory.TextMuted, FontStyles.Normal, TextAlignmentOptions.MidlineRight)
                .gameObject.AddComponent<LayoutElement>().preferredWidth = 260f;

            // Content container hosting the 3 screens
            var contentHost = NativeUiFactory.CreatePanel(overlayRoot.transform, "StudioContentHost", NativeUiFactory.BgWindow);
            var hostLe = contentHost.AddComponent<LayoutElement>();
            hostLe.flexibleHeight = 1f;
            hostLe.flexibleWidth = 1f;

            vsCodeScreen = new VsCodeScreen(contentHost.transform);
            rStudioScreen = new RStudioScreen(contentHost.transform);
            beekeeperScreen = new BeekeeperStudioScreen(contentHost.transform);

            vsCodeScreen.Root.SetActive(false);
            rStudioScreen.Root.SetActive(false);
            beekeeperScreen.Root.SetActive(false);
            overlayRoot.SetActive(false);
        }

        private void SwitchTo(StudioScreenKind screen)
        {
            if (screen != StudioScreenKind.None)
                EnsureOverlayBuilt();

            ActiveScreen = screen;
            if (overlayRoot == null) return;

            bool open = screen != StudioScreenKind.None;
            overlayRoot.SetActive(open);
            if (open) overlayRoot.transform.SetAsLastSibling();

            vsCodeScreen.Root.SetActive(screen == StudioScreenKind.VSCode);
            rStudioScreen.Root.SetActive(screen == StudioScreenKind.RStudio);
            beekeeperScreen.Root.SetActive(screen == StudioScreenKind.Beekeeper);

            NativeUiFactory.SetButtonHighlight(navVsCodeBtn, screen == StudioScreenKind.VSCode);
            NativeUiFactory.SetButtonHighlight(navRStudioBtn, screen == StudioScreenKind.RStudio);
            NativeUiFactory.SetButtonHighlight(navBeekeeperBtn, screen == StudioScreenKind.Beekeeper);

            if (screen == StudioScreenKind.VSCode) vsCodeScreen.OnShown();
            else if (screen == StudioScreenKind.RStudio) rStudioScreen.OnShown();
            else if (screen == StudioScreenKind.Beekeeper) beekeeperScreen.OnShown();
        }
    }
}
