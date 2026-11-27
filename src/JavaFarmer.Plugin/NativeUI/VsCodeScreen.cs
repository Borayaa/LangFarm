// Native uGUI VS Code Screen for JavaFarmer.Plugin (modelled on github.com/microsoft/vscode)
// Architecture: Activity Bar | Primary Side Bar (Explorer / Search / Extensions) |
// Editor Region (Tabs + Command Palette / Quick Open + Code Editor with Auto-Close & Auto-Delete Pairs) |
// Bottom Panel (Problems / Output) | Status Bar.
// Uses 100% native game uGUI (ColoredButton, TMP_InputField, ScrollRect, TextMeshProUGUI) — ZERO IMGUI.
using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using JavaFarmer.Compiler;
using JavaFarmer.Plugin.Editor;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace JavaFarmer.Plugin.NativeUI
{
    public sealed class VsCodeScreen
    {
        private enum SideView { Explorer, Search, Extensions }
        private enum BottomTab { Problems, Output }

        private readonly GameObject root;
        private readonly GameObject sideBarGo;
        private readonly GameObject bottomPanelGo;
        private readonly GameObject quickOpenGo;

        private readonly RectTransform sideBarContent;
        private readonly RectTransform tabBarContent;
        private readonly RectTransform bottomContent;
        private readonly RectTransform quickOpenList;

        private readonly TMP_InputField codeInput;
        private readonly TMP_InputField quickOpenInput;
        private readonly TextMeshProUGUI sideTitleLabel;
        private readonly TextMeshProUGUI statusLeftLabel;
        private readonly TextMeshProUGUI statusRightLabel;

        private readonly ColoredButton btnActExplorer;
        private readonly ColoredButton btnActSearch;
        private readonly ColoredButton btnActExtensions;
        private readonly ColoredButton btnTabProblems;
        private readonly ColoredButton btnTabOutput;

        private SideView currentSideView = SideView.Explorer;
        private BottomTab currentBottomTab = BottomTab.Problems;
        private bool sideBarVisible = true;
        private bool bottomPanelVisible = true;
        private bool quickOpenVisible;

        private string activeFileName = "";
        private string prevEditorText = "";
        private bool suppressTextEvents;
        private string searchQuery = "";
        private string newFileDraft = "drone.java";

        private readonly List<string> openTabs = new List<string>();
        private readonly List<string> outputLines = new List<string>();
        private readonly List<string> currentProblems = new List<string>();

        public GameObject Root => root;

        public VsCodeScreen(Transform parent)
        {
            root = NativeUiFactory.CreatePanel(parent, "VsCodeScreen", NativeUiFactory.BgWindow);
            NativeUiFactory.StretchFill((RectTransform)root.transform);
            NativeUiFactory.AddVLayout(root, 0f, 0, true, false);

            // Middle Workbench Row: Activity Bar | Primary Side Bar | Editor + Panel Column
            var body = NativeUiFactory.CreatePanel(root.transform, "WorkbenchBody", NativeUiFactory.BgWindow);
            var bodyLe = body.AddComponent<LayoutElement>();
            bodyLe.flexibleHeight = 1f;
            bodyLe.flexibleWidth = 1f;
            NativeUiFactory.AddHLayout(body, 2f, 0, false, true);

            // 1. Activity Bar (far left)
            var actBar = NativeUiFactory.CreatePanel(body.transform, "ActivityBar", new Color(0.08f, 0.09f, 0.12f, 1f));
            var actLe = actBar.AddComponent<LayoutElement>();
            actLe.preferredWidth = 58f;
            actLe.minWidth = 58f;
            NativeUiFactory.AddVLayout(actBar, 6f, 6, true, false);

            btnActExplorer = NativeUiFactory.CreateButton(actBar.transform, "Files", "Explorer [Ctrl+B]", () => SelectSideView(SideView.Explorer), -1f, 38f);
            btnActSearch = NativeUiFactory.CreateButton(actBar.transform, "Find", "Search across workspace", () => SelectSideView(SideView.Search), -1f, 38f);
            btnActExtensions = NativeUiFactory.CreateButton(actBar.transform, "Ext", "Installed Language Extensions (Java, R, SQL, Python)", () => SelectSideView(SideView.Extensions), -1f, 38f);
            NativeUiFactory.CreateButton(actBar.transform, "Cmd", "Command Palette / Quick Open [Ctrl+P / Ctrl+Shift+P]", ToggleQuickOpen, -1f, 38f);
            NativeUiFactory.CreateButton(actBar.transform, "Panel", "Toggle Problems & Output Panel [Ctrl+J]", ToggleBottomPanel, -1f, 38f);

            // 2. Primary Side Bar
            sideBarGo = NativeUiFactory.CreatePanel(body.transform, "PrimarySideBar", NativeUiFactory.BgSidebar);
            var sideLe = sideBarGo.AddComponent<LayoutElement>();
            sideLe.preferredWidth = 260f;
            sideLe.minWidth = 220f;
            NativeUiFactory.AddVLayout(sideBarGo, 4f, 6, true, false);

            var sideHeader = NativeUiFactory.CreatePanel(sideBarGo.transform, "SideHeader", NativeUiFactory.BgHeader);
            var shLe = sideHeader.AddComponent<LayoutElement>();
            shLe.preferredHeight = 30f;
            NativeUiFactory.AddHLayout(sideHeader, 4f, 4, false, true);
            sideTitleLabel = NativeUiFactory.CreateLabel(sideHeader.transform, "EXPLORER", 13f, NativeUiFactory.TextMuted, FontStyles.Bold);
            sideTitleLabel.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            NativeUiFactory.CreateButton(sideHeader.transform, "Sync", "Refresh files from save", RefreshWorkspace, 54f, 24f);

            sideBarContent = NativeUiFactory.CreateScrollView(sideBarGo.transform, "SideScroll", NativeUiFactory.BgSidebar, true, 4f);
            var sideScrollLe = sideBarContent.parent.parent.gameObject.AddComponent<LayoutElement>();
            sideScrollLe.flexibleHeight = 1f;

            // 3. Central Editor + Bottom Panel Column
            var mainCol = NativeUiFactory.CreatePanel(body.transform, "EditorAndPanelColumn", NativeUiFactory.BgWindow);
            var mainLe = mainCol.AddComponent<LayoutElement>();
            mainLe.flexibleWidth = 1f;
            mainLe.flexibleHeight = 1f;
            NativeUiFactory.AddVLayout(mainCol, 2f, 0, true, false);

            // 3a. Editor Tabs + Action Toolbar
            var tabStrip = NativeUiFactory.CreatePanel(mainCol.transform, "EditorTabsBar", NativeUiFactory.BgHeader);
            var tabStripLe = tabStrip.AddComponent<LayoutElement>();
            tabStripLe.preferredHeight = 36f;
            NativeUiFactory.AddHLayout(tabStrip, 4f, 4, false, true);

            var tabsHost = NativeUiFactory.CreatePanel(tabStrip.transform, "TabsHost", new Color(0f, 0f, 0f, 0f));
            tabsHost.AddComponent<LayoutElement>().flexibleWidth = 1f;
            NativeUiFactory.AddHLayout(tabsHost, 4f, 0, false, true);
            tabBarContent = (RectTransform)tabsHost.transform;

            NativeUiFactory.CreateButton(tabStrip.transform, "Format", "Format Document [Alt+Shift+F]", ApplyFormat, 68f, 28f);
            NativeUiFactory.CreateButton(tabStrip.transform, "Comment", "Toggle Line Comment [Ctrl+/]", ApplyComment, 78f, 28f);
            NativeUiFactory.CreateButton(tabStrip.transform, "Save", "Save & Parse into Game Window [Ctrl+S]", SaveActiveFile, 58f, 28f);
            NativeUiFactory.CreateButton(tabStrip.transform, "Run", "Save & Execute File [F5]", RunActiveFile, 56f, 28f, NativeUiFactory.AccentGreen);

            // 3b. Quick Open / Command Palette Overlay Row (hidden by default)
            quickOpenGo = NativeUiFactory.CreatePanel(mainCol.transform, "QuickOpenBar", NativeUiFactory.BgPanel);
            var qoLe = quickOpenGo.AddComponent<LayoutElement>();
            qoLe.preferredHeight = 150f;
            NativeUiFactory.AddVLayout(quickOpenGo, 4f, 6, true, false);

            var qoTop = NativeUiFactory.CreatePanel(quickOpenGo.transform, "QuickOpenInputRow", NativeUiFactory.BgHeader);
            qoTop.AddComponent<LayoutElement>().preferredHeight = 30f;
            NativeUiFactory.AddHLayout(qoTop, 6f, 4, false, true);
            quickOpenInput = NativeUiFactory.CreateInputField(qoTop.transform, "Type a filename or >command (e.g. >format, >rstudio, >beekeeper)...", false, false, 13f);
            quickOpenInput.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            quickOpenInput.onValueChanged.AddListener(_ => RebuildQuickOpenList());
            NativeUiFactory.CreateButton(qoTop.transform, "Close", "Close Quick Open [Esc]", () => SetQuickOpen(false), 62f, 26f);

            quickOpenList = NativeUiFactory.CreateScrollView(quickOpenGo.transform, "QuickOpenResults", NativeUiFactory.BgEditor, true, 3f);
            quickOpenList.parent.parent.gameObject.AddComponent<LayoutElement>().flexibleHeight = 1f;
            quickOpenGo.SetActive(false);

            // 3c. Native Code Editor (TMP_InputField with Auto-Close & Auto-Delete Bracket Pairs)
            codeInput = NativeUiFactory.CreateInputField(mainCol.transform, "// Select a file in Explorer or create a new .java / .R / .sql / .py file...", true, true, 15f);
            var codeLe = codeInput.gameObject.AddComponent<LayoutElement>();
            codeLe.flexibleHeight = 1f;
            codeLe.flexibleWidth = 1f;
            codeInput.onValueChanged.AddListener(OnCodeTextChanged);

            // 3d. Bottom Panel (Problems & Output)
            bottomPanelGo = NativeUiFactory.CreatePanel(mainCol.transform, "BottomPanel", NativeUiFactory.BgSidebar);
            var botLe = bottomPanelGo.AddComponent<LayoutElement>();
            botLe.preferredHeight = 155f;
            NativeUiFactory.AddVLayout(bottomPanelGo, 2f, 4, true, false);

            var botTabs = NativeUiFactory.CreatePanel(bottomPanelGo.transform, "BottomTabs", NativeUiFactory.BgHeader);
            botTabs.AddComponent<LayoutElement>().preferredHeight = 28f;
            NativeUiFactory.AddHLayout(botTabs, 4f, 3, false, true);
            btnTabProblems = NativeUiFactory.CreateButton(botTabs.transform, "Problems", "Live compiler diagnostics for the active file", () => SelectBottomTab(BottomTab.Problems), 100f, 24f);
            btnTabOutput = NativeUiFactory.CreateButton(botTabs.transform, "Output", "Workspace save & execution log", () => SelectBottomTab(BottomTab.Output), 90f, 24f);
            var spacer = NativeUiFactory.CreatePanel(botTabs.transform, "Spacer", Color.clear);
            spacer.AddComponent<LayoutElement>().flexibleWidth = 1f;
            NativeUiFactory.CreateButton(botTabs.transform, "Check", "Compile & check diagnostics now", RunDiagnostics, 66f, 24f);
            NativeUiFactory.CreateButton(botTabs.transform, "Hide", "Toggle Panel [Ctrl+J]", ToggleBottomPanel, 56f, 24f);

            bottomContent = NativeUiFactory.CreateScrollView(bottomPanelGo.transform, "BottomScroll", NativeUiFactory.BgEditor, true, 3f);
            bottomContent.parent.parent.gameObject.AddComponent<LayoutElement>().flexibleHeight = 1f;

            // 4. VS Code Status Bar (bottom)
            var statusBar = NativeUiFactory.CreatePanel(root.transform, "StatusBar", NativeUiFactory.AccentBlue);
            statusBar.AddComponent<LayoutElement>().preferredHeight = 26f;
            NativeUiFactory.AddHLayout(statusBar, 10f, 4, false, true);

            statusLeftLabel = NativeUiFactory.CreateLabel(statusBar.transform, "VS Code  |  Ready", 12f, Color.white, FontStyles.Bold);
            statusLeftLabel.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            statusRightLabel = NativeUiFactory.CreateLabel(statusBar.transform, "JAVA  |  UTF-8  |  Pairs: ON", 12f, Color.white, FontStyles.Normal, TextAlignmentOptions.MidlineRight);
            statusRightLabel.gameObject.AddComponent<LayoutElement>().preferredWidth = 280f;

            LogOutput("VS Code Workbench initialized (Explorer, Search, Extensions, Command Palette, Auto-Pairs).");
            RefreshActivityHighlights();
        }

        public void OnShown()
        {
            RefreshWorkspace();
            UpdateStatusBar();
        }

        public void HandleShortcuts()
        {
            bool ctrl = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
            bool alt = Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt);
            bool shift = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);

            if (ctrl && Input.GetKeyDown(KeyCode.B)) ToggleSideBar();
            else if (ctrl && Input.GetKeyDown(KeyCode.J)) ToggleBottomPanel();
            else if (ctrl && !shift && Input.GetKeyDown(KeyCode.P)) { SetQuickOpen(!quickOpenVisible); if (quickOpenVisible) quickOpenInput.text = ""; }
            else if (ctrl && shift && Input.GetKeyDown(KeyCode.P)) { SetQuickOpen(true); quickOpenInput.text = ">"; }
            else if (ctrl && Input.GetKeyDown(KeyCode.S)) SaveActiveFile();
            else if (alt && shift && Input.GetKeyDown(KeyCode.F)) ApplyFormat();
            else if (ctrl && Input.GetKeyDown(KeyCode.Slash)) ApplyComment();
            else if (Input.GetKeyDown(KeyCode.F5)) RunActiveFile();
        }

        private void OnCodeTextChanged(string current)
        {
            if (suppressTextEvents) return;
            string before = prevEditorText ?? "";
            string after = current ?? "";

            if (EditorSettings.AutoClosePairs && codeInput != null)
            {
                // 1. Auto-close on single-char insertion: (, {, [, ", '
                if (after.Length == before.Length + 1)
                {
                    int diff = 0;
                    while (diff < before.Length && before[diff] == after[diff]) diff++;
                    string inserted = after.Substring(diff, 1);
                    if (EditorSupport.AutoClosePair(after, diff + 1, inserted, out string paired, out int newCaret))
                    {
                        suppressTextEvents = true;
                        try
                        {
                            codeInput.text = paired;
                            codeInput.stringPosition = newCaret;
                            prevEditorText = paired;
                        }
                        finally { suppressTextEvents = false; }
                        UpdateStatusBar();
                        return;
                    }
                }
                // 2. Auto-delete matching closing bracket/quote on single-char Backspace deletion!
                else if (after.Length == before.Length - 1)
                {
                    if (EditorSupport.AutoDeletePair(before, after, codeInput.stringPosition, out string cleaned, out int newCaret))
                    {
                        suppressTextEvents = true;
                        try
                        {
                            codeInput.text = cleaned;
                            codeInput.stringPosition = newCaret;
                            prevEditorText = cleaned;
                        }
                        finally { suppressTextEvents = false; }
                        UpdateStatusBar();
                        return;
                    }
                }
            }

            prevEditorText = after;
            UpdateStatusBar();
        }

        private void SelectSideView(SideView view)
        {
            if (sideBarVisible && currentSideView == view)
            {
                sideBarVisible = false;
                sideBarGo.SetActive(false);
            }
            else
            {
                currentSideView = view;
                sideBarVisible = true;
                sideBarGo.SetActive(true);
                RebuildSideBar();
            }
            RefreshActivityHighlights();
        }

        private void ToggleSideBar()
        {
            sideBarVisible = !sideBarVisible;
            sideBarGo.SetActive(sideBarVisible);
            RefreshActivityHighlights();
        }

        private void ToggleBottomPanel()
        {
            bottomPanelVisible = !bottomPanelVisible;
            bottomPanelGo.SetActive(bottomPanelVisible);
        }

        private void ToggleQuickOpen() => SetQuickOpen(!quickOpenVisible);

        private void SetQuickOpen(bool open)
        {
            quickOpenVisible = open;
            quickOpenGo.SetActive(open);
            if (open)
            {
                RebuildQuickOpenList();
                quickOpenInput.ActivateInputField();
            }
        }

        private void SelectBottomTab(BottomTab tab)
        {
            currentBottomTab = tab;
            bottomPanelVisible = true;
            bottomPanelGo.SetActive(true);
            RebuildBottomPanel();
            RefreshActivityHighlights();
        }

        private void RefreshActivityHighlights()
        {
            NativeUiFactory.SetButtonHighlight(btnActExplorer, sideBarVisible && currentSideView == SideView.Explorer);
            NativeUiFactory.SetButtonHighlight(btnActSearch, sideBarVisible && currentSideView == SideView.Search);
            NativeUiFactory.SetButtonHighlight(btnActExtensions, sideBarVisible && currentSideView == SideView.Extensions);
            NativeUiFactory.SetButtonHighlight(btnTabProblems, currentBottomTab == BottomTab.Problems);
            NativeUiFactory.SetButtonHighlight(btnTabOutput, currentBottomTab == BottomTab.Output);
        }

        public void RefreshWorkspace()
        {
            var files = GetWorkspaceFiles();
            if (files.Count > 0 && (string.IsNullOrEmpty(activeFileName) || !files.Contains(activeFileName)))
                OpenFile(files[0]);
            else if (!string.IsNullOrEmpty(activeFileName))
                OpenFile(activeFileName);

            RebuildSideBar();
            RebuildTabs();
            RebuildBottomPanel();
        }

        private void RebuildSideBar()
        {
            NativeUiFactory.ClearChildren(sideBarContent);

            if (currentSideView == SideView.Explorer)
            {
                sideTitleLabel.text = "EXPLORER";
                var files = GetWorkspaceFiles();
                if (files.Count == 0)
                {
                    NativeUiFactory.CreateLabel(sideBarContent, "Load a save to browse workspace files.", 12f, NativeUiFactory.TextMuted);
                }
                else
                {
                    foreach (var f in files)
                    {
                        string file = f;
                        string disp = FileLanguages.DisplayName(file);
                        string lang = FileLanguages.LanguageIdOf(file).ToUpperInvariant();
                        bool active = string.Equals(file, activeFileName, StringComparison.Ordinal);
                        var btn = NativeUiFactory.CreateButton(sideBarContent, "[" + lang + "] " + disp, "Open " + disp, () => OpenFile(file), -1f, 28f,
                            active ? NativeUiFactory.AccentBlue : (Color?)null);
                        btn.gameObject.GetComponent<LayoutElement>().flexibleWidth = 1f;
                    }
                }

                NativeUiFactory.CreateLabel(sideBarContent, "\nNEW FILE", 11f, NativeUiFactory.TextMuted, FontStyles.Bold);
                var newRow = NativeUiFactory.CreatePanel(sideBarContent, "NewFileRow", Color.clear);
                newRow.AddComponent<LayoutElement>().preferredHeight = 30f;
                NativeUiFactory.AddHLayout(newRow, 4f, 0, false, true);
                var nfInput = NativeUiFactory.CreateInputField(newRow.transform, "script.java", false, false, 12f);
                nfInput.text = newFileDraft;
                nfInput.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
                nfInput.onValueChanged.AddListener(v => newFileDraft = v);
                NativeUiFactory.CreateButton(newRow.transform, "+", "Create new file in save", () => CreateNewFile(newFileDraft), 32f, 28f, NativeUiFactory.AccentGreen);

                var quickRow = NativeUiFactory.CreatePanel(sideBarContent, "QuickExtRow", Color.clear);
                quickRow.AddComponent<LayoutElement>().preferredHeight = 26f;
                NativeUiFactory.AddHLayout(quickRow, 4f, 0, true, true);
                NativeUiFactory.CreateButton(quickRow.transform, ".java", "New Java file", () => { newFileDraft = "drone.java"; RebuildSideBar(); }, -1f, 24f);
                NativeUiFactory.CreateButton(quickRow.transform, ".R", "New R script", () => { newFileDraft = "stats.R"; RebuildSideBar(); }, -1f, 24f);
                NativeUiFactory.CreateButton(quickRow.transform, ".sql", "New SQL query", () => { newFileDraft = "query.sql"; RebuildSideBar(); }, -1f, 24f);
            }
            else if (currentSideView == SideView.Search)
            {
                sideTitleLabel.text = "SEARCH";
                var sInput = NativeUiFactory.CreateInputField(sideBarContent, "Search text across all files...", false, false, 13f);
                sInput.text = searchQuery;
                sInput.gameObject.AddComponent<LayoutElement>().preferredHeight = 30f;
                sInput.onValueChanged.AddListener(v => { searchQuery = v; RebuildSideBar(); });

                var matches = EditorSettings.SearchWorkspace(GetWorkspaceContents(), searchQuery);
                if (string.IsNullOrWhiteSpace(searchQuery))
                    NativeUiFactory.CreateLabel(sideBarContent, "Enter a symbol, table, or function name to search.", 12f, NativeUiFactory.TextMuted);
                else if (matches.Count == 0)
                    NativeUiFactory.CreateLabel(sideBarContent, "No matches for '" + searchQuery + "'.", 12f, NativeUiFactory.TextMuted);
                else
                {
                    foreach (var m in matches)
                    {
                        var match = m;
                        string lbl = FileLanguages.DisplayName(match.FileName) + ":" + match.LineNumber + "  " + match.LinePreview;
                        NativeUiFactory.CreateButton(sideBarContent, lbl, "Open " + FileLanguages.DisplayName(match.FileName), () => OpenFile(match.FileName), -1f, 26f);
                    }
                }
            }
            else
            {
                sideTitleLabel.text = "EXTENSIONS";
                foreach (var ext in EditorSettings.BundledExtensions)
                {
                    var card = NativeUiFactory.CreatePanel(sideBarContent, "Ext_" + ext.Id, NativeUiFactory.BgPanel);
                    NativeUiFactory.AddVLayout(card, 2f, 6, true, false);
                    NativeUiFactory.CreateLabel(card.transform, ext.Name + "  v" + ext.Version, 12f, NativeUiFactory.TextPrimary, FontStyles.Bold);
                    NativeUiFactory.CreateLabel(card.transform, ext.Publisher + " · Installed", 11f, NativeUiFactory.AccentGreen);
                    NativeUiFactory.CreateLabel(card.transform, ext.Description, 11f, NativeUiFactory.TextMuted);
                }
            }
        }

        private void RebuildTabs()
        {
            NativeUiFactory.ClearChildren(tabBarContent);
            foreach (var f in openTabs.ToList())
            {
                string file = f;
                bool active = string.Equals(file, activeFileName, StringComparison.Ordinal);
                NativeUiFactory.CreateButton(tabBarContent, FileLanguages.DisplayName(file), "Switch to " + FileLanguages.DisplayName(file),
                    () => OpenFile(file), 115f, 28f, active ? NativeUiFactory.AccentBlue : (Color?)null);
            }
        }

        private void RebuildQuickOpenList()
        {
            NativeUiFactory.ClearChildren(quickOpenList);
            string q = (quickOpenInput.text ?? "").Trim();
            if (q.StartsWith(">"))
            {
                string cmd = q.Substring(1).Trim().ToLowerInvariant();
                var commands = new (string Label, Action Run)[]
                {
                    ("View: Toggle Primary Side Bar (Ctrl+B)", ToggleSideBar),
                    ("View: Toggle Bottom Panel (Ctrl+J)", ToggleBottomPanel),
                    ("Format Document (Alt+Shift+F)", ApplyFormat),
                    ("File: Save Active File (Ctrl+S)", SaveActiveFile),
                    ("Run: Execute Active File (F5)", RunActiveFile),
                    ("Studio: Switch to RStudio Workbench (F8)", () => NativeStudioHost.OpenScreen(StudioScreenKind.RStudio)),
                    ("Studio: Switch to Beekeeper Studio SQL (F7)", () => NativeStudioHost.OpenScreen(StudioScreenKind.Beekeeper)),
                    ("Editor: Toggle Auto-Close & Auto-Delete Pairs", () => { EditorSettings.AutoClosePairs = !EditorSettings.AutoClosePairs; UpdateStatusBar(); })
                };
                foreach (var c in commands)
                {
                    if (!string.IsNullOrEmpty(cmd) && c.Label.ToLowerInvariant().IndexOf(cmd, StringComparison.Ordinal) < 0) continue;
                    var action = c.Run;
                    NativeUiFactory.CreateButton(quickOpenList, "> " + c.Label, c.Label, () => { SetQuickOpen(false); action(); }, -1f, 26f);
                }
                return;
            }

            foreach (var f in GetWorkspaceFiles())
            {
                string file = f;
                string disp = FileLanguages.DisplayName(file);
                if (!string.IsNullOrEmpty(q) && disp.ToLowerInvariant().IndexOf(q.ToLowerInvariant(), StringComparison.Ordinal) < 0) continue;
                NativeUiFactory.CreateButton(quickOpenList, disp + "   [" + FileLanguages.LanguageIdOf(file).ToUpperInvariant() + "]",
                    "Open " + disp, () => { SetQuickOpen(false); OpenFile(file); }, -1f, 26f);
            }
        }

        private void RebuildBottomPanel()
        {
            NativeUiFactory.ClearChildren(bottomContent);
            if (currentBottomTab == BottomTab.Problems)
            {
                if (currentProblems.Count == 0)
                    NativeUiFactory.CreateLabel(bottomContent, "No problems have been detected in the active file.", 12f, NativeUiFactory.TextMuted);
                else
                    foreach (var p in currentProblems)
                        NativeUiFactory.CreateLabel(bottomContent, "• " + p, 12f, new Color(0.96f, 0.55f, 0.45f, 1f));
            }
            else
            {
                foreach (var line in outputLines)
                    NativeUiFactory.CreateLabel(bottomContent, line, 12f, NativeUiFactory.TextPrimary);
            }
        }

        private void OpenFile(string fileName)
        {
            try
            {
                var ws = MainSim.Inst?.workspace;
                if (ws == null || ws.codeWindows == null || !ws.codeWindows.TryGetValue(fileName, out var cw) || cw == null) return;
                activeFileName = fileName;
                if (!openTabs.Contains(fileName)) openTabs.Add(fileName);
                string text = cw.CodeInput != null ? (cw.CodeInput.text ?? "") : "";
                suppressTextEvents = true;
                try
                {
                    codeInput.text = text;
                    prevEditorText = text;
                }
                finally { suppressTextEvents = false; }
                RunDiagnostics();
                RebuildTabs();
                RebuildSideBar();
                UpdateStatusBar();
            }
            catch (Exception ex)
            {
                LogOutput("OpenFile failed: " + ex.Message);
            }
        }

        private void SaveActiveFile()
        {
            try
            {
                var ws = MainSim.Inst?.workspace;
                if (ws == null || ws.codeWindows == null || string.IsNullOrEmpty(activeFileName)) return;
                if (!ws.codeWindows.TryGetValue(activeFileName, out var cw) || cw == null || cw.CodeInput == null) return;
                cw.CodeInput.text = codeInput.text ?? "";
                cw.Parse();
                if (MainSim.Inst != null) MainSim.Inst.dirty = true;
                LogOutput("Saved & parsed " + FileLanguages.DisplayName(activeFileName));
                RunDiagnostics();
                UpdateStatusBar();
            }
            catch (Exception ex)
            {
                LogOutput("Save error: " + ex.Message);
            }
        }

        private void RunActiveFile()
        {
            SaveActiveFile();
            try
            {
                var ws = MainSim.Inst?.workspace;
                if (ws == null || ws.codeWindows == null || string.IsNullOrEmpty(activeFileName)) return;
                if (!ws.codeWindows.TryGetValue(activeFileName, out var cw) || cw == null) return;
                var execMethod = AccessTools.Method(typeof(CodeWindow), "StartExecution");
                if (execMethod != null)
                {
                    execMethod.Invoke(cw, null);
                    LogOutput("Started execution: " + FileLanguages.DisplayName(activeFileName));
                }
            }
            catch (Exception ex)
            {
                LogOutput("Execution error: " + ex.Message);
            }
        }

        private void CreateNewFile(string typedName)
        {
            try
            {
                if (!FileLanguages.TrySplitName(typedName, out string baseName, out string ext, out string why))
                {
                    LogOutput(why ?? "Invalid filename.");
                    return;
                }
                var ws = MainSim.Inst?.workspace;
                if (ws == null) { LogOutput("Load a save first to create files."); return; }
                ext = ext ?? FileLanguages.ExtensionOfLanguage(ActiveLanguage.Id);
                FileLanguages.Set(baseName, ext);
                var openMethod = AccessTools.Method(typeof(Workspace), nameof(Workspace.OpenCodeWindow));
                if (openMethod == null) return;
                var ps = openMethod.GetParameters();
                var args = new object[ps.Length];
                for (int i = 0; i < ps.Length; i++)
                {
                    if (i == 0 && ps[i].ParameterType == typeof(string)) args[i] = baseName;
                    else if (i == 1 && ps[i].ParameterType == typeof(string)) args[i] = "";
                    else if (ps[i].HasDefaultValue) args[i] = ps[i].DefaultValue;
                    else args[i] = ps[i].ParameterType.IsValueType ? Activator.CreateInstance(ps[i].ParameterType) : null;
                }
                openMethod.Invoke(ws, args);
                LogOutput("Created " + FileLanguages.DisplayName(baseName));
                OpenFile(baseName);
            }
            catch (Exception ex)
            {
                LogOutput("Create file failed: " + ex.Message);
            }
        }

        private void ApplyFormat()
        {
            string langId = string.IsNullOrEmpty(activeFileName) ? ActiveLanguage.Id : FileLanguages.LanguageIdOf(activeFileName);
            string formatted = EditorSettings.FormatCode(codeInput.text ?? "", langId);
            suppressTextEvents = true;
            try { codeInput.text = formatted; prevEditorText = formatted; }
            finally { suppressTextEvents = false; }
            LogOutput("Formatted " + FileLanguages.DisplayName(activeFileName));
            UpdateStatusBar();
        }

        private void ApplyComment()
        {
            string langId = string.IsNullOrEmpty(activeFileName) ? ActiveLanguage.Id : FileLanguages.LanguageIdOf(activeFileName);
            int caret = Mathf.Clamp(codeInput.stringPosition, 0, (codeInput.text ?? "").Length);
            int lineIdx = (codeInput.text ?? "").Substring(0, caret).Count(c => c == '\n');
            string toggled = EditorSettings.ToggleCommentLine(codeInput.text ?? "", lineIdx, langId);
            suppressTextEvents = true;
            try { codeInput.text = toggled; prevEditorText = toggled; }
            finally { suppressTextEvents = false; }
        }

        private void RunDiagnostics()
        {
            currentProblems.Clear();
            try
            {
                if (string.IsNullOrEmpty(activeFileName)) return;
                string langId = FileLanguages.LanguageIdOf(activeFileName);
                var lang = Languages.Get(langId);
                if (lang != null && !lang.IsNative)
                {
                    var res = lang.Compile(codeInput.text ?? "", new CompileOptions { FileName = activeFileName });
                    if (!res.Success && res.Errors != null)
                        foreach (var e in res.Errors)
                            currentProblems.Add(FileLanguages.DisplayName(activeFileName) + ": " + e.Message);
                }
            }
            catch (Exception ex)
            {
                currentProblems.Add(ex.Message);
            }
            RebuildBottomPanel();
        }

        private void UpdateStatusBar()
        {
            string langId = string.IsNullOrEmpty(activeFileName) ? ActiveLanguage.Id : FileLanguages.LanguageIdOf(activeFileName);
            int lines = Math.Max(1, (codeInput.text ?? "").Replace("\r\n", "\n").Split('\n').Length);
            statusLeftLabel.text = string.Format("VS Code  |  {0}  |  Problems: {1}",
                string.IsNullOrEmpty(activeFileName) ? "No File" : FileLanguages.DisplayName(activeFileName),
                currentProblems.Count);
            statusRightLabel.text = string.Format("{0}  |  {1} lines  |  Pairs: {2}",
                langId.ToUpperInvariant(), lines, EditorSettings.AutoClosePairs ? "ON" : "OFF");
        }

        private void LogOutput(string msg)
        {
            outputLines.Add("[" + DateTime.Now.ToString("HH:mm:ss") + "] " + msg);
            if (outputLines.Count > 80) outputLines.RemoveAt(0);
            if (currentBottomTab == BottomTab.Output) RebuildBottomPanel();
        }

        private static List<string> GetWorkspaceFiles()
        {
            var result = new List<string>();
            try
            {
                var ws = MainSim.Inst?.workspace;
                if (ws != null && ws.codeWindows != null)
                {
                    result.AddRange(ws.codeWindows.Keys);
                    result.Sort(StringComparer.OrdinalIgnoreCase);
                }
            }
            catch { }
            return result;
        }

        private static Dictionary<string, string> GetWorkspaceContents()
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                var ws = MainSim.Inst?.workspace;
                if (ws != null && ws.codeWindows != null)
                    foreach (var kv in ws.codeWindows)
                        if (kv.Value != null && kv.Value.CodeInput != null)
                            map[kv.Key] = kv.Value.CodeInput.text ?? "";
            }
            catch { }
            return map;
        }
    }
}
