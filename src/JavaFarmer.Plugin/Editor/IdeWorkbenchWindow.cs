// Floating Code Editor / IDE Workbench for JavaFarmer.Plugin (Unity IMGUI)
// Hotkey: F6 (live switchable between IntelliJ IDEA, VS Code, and LazyVim presets).
// Features: File Explorer (Project Tool Window / Explorer / Neo-tree), Structure Outline,
// Quick Open / Telescope / Search Everywhere, IntelliJ Live Templates, Auto-Closing Brackets,
// LazyVim modal editing + lualine statusbar + Ex command bar, and live sync with game CodeWindows.
using System;
using System.Collections.Generic;
using System.Linq;
using JavaFarmer.Plugin.RStudio;
using JavaFarmer.Plugin.Sql;
using UnityEngine;

namespace JavaFarmer.Plugin.Editor
{
    public sealed class IdeWorkbenchWindow : MonoBehaviour
    {
        public static IdeWorkbenchWindow Instance { get; private set; }

        public bool Visible;
        public KeyCode ToggleKey = KeyCode.F6;

        private Rect windowRect = new Rect(70, 52, 1080, 660);
        private bool showExplorer = true;
        private bool showStructure = true;
        private bool showQuickOpen;
        private bool showShortcuts;
        private string quickOpenQuery = "";
        private string newFileName = "script.java";

        private string activeFileName = "";
        private string editorText = "";
        private string prevEditorText = "";
        private int currentLineIndex;
        private string statusMessage = "Press F6 to toggle IDE Workbench. Switch presets anytime: IntelliJ / VS Code / LazyVim.";

        private Vector2 explorerScroll;
        private Vector2 editorScroll;
        private Vector2 structureScroll;
        private Vector2 quickOpenScroll;

        private readonly IdeEditorProfile.LazyVimSession vim = new IdeEditorProfile.LazyVimSession();
        private float lastShiftTapTime = -10f;

        public static void EnsureCreated()
        {
            if (Instance != null) return;
            var go = new GameObject("JavaFarmer_IdeWorkbenchWindow");
            DontDestroyOnLoad(go);
            Instance = go.AddComponent<IdeWorkbenchWindow>();
        }

        private void Update()
        {
            if (Input.GetKeyDown(ToggleKey))
            {
                Visible = !Visible;
                if (Visible) RefreshFromWorkspace();
            }
            if (!Visible) return;

            HandleGlobalHotkeys();
        }

        private void HandleGlobalHotkeys()
        {
            bool ctrl = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
            bool alt = Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt);
            bool shift = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
            var preset = IdeEditorProfile.ActivePreset;

            // Save across all profiles: Ctrl+S
            if (ctrl && Input.GetKeyDown(KeyCode.S))
            {
                SaveToGameWindow();
                return;
            }

            if (preset == IdePreset.IntelliJ)
            {
                if (alt && Input.GetKeyDown(KeyCode.Alpha1)) { showExplorer = !showExplorer; statusMessage = "Project Tool Window " + (showExplorer ? "shown" : "hidden") + " (Alt+1)"; }
                else if (ctrl && Input.GetKeyDown(KeyCode.F12)) { showStructure = !showStructure; statusMessage = "Structure View " + (showStructure ? "shown" : "hidden") + " (Ctrl+F12)"; }
                else if (ctrl && alt && Input.GetKeyDown(KeyCode.L)) ApplyFormat();
                else if (ctrl && Input.GetKeyDown(KeyCode.D)) ApplyDuplicateLine();
                else if (ctrl && Input.GetKeyDown(KeyCode.Slash)) ApplyCommentLine();
                else if (ctrl && shift && Input.GetKeyDown(KeyCode.F10)) RunActiveFile();
                else if (Input.GetKeyDown(KeyCode.LeftShift) || Input.GetKeyDown(KeyCode.RightShift))
                {
                    if (Time.realtimeSinceStartup - lastShiftTapTime < 0.35f)
                    {
                        showQuickOpen = !showQuickOpen;
                        quickOpenQuery = "";
                        lastShiftTapTime = -10f;
                    }
                    else lastShiftTapTime = Time.realtimeSinceStartup;
                }
            }
            else if (preset == IdePreset.VSCode)
            {
                if (ctrl && Input.GetKeyDown(KeyCode.B)) { showExplorer = !showExplorer; statusMessage = "Explorer " + (showExplorer ? "shown" : "hidden") + " (Ctrl+B)"; }
                else if (ctrl && !shift && Input.GetKeyDown(KeyCode.P)) { showQuickOpen = !showQuickOpen; quickOpenQuery = ""; }
                else if (ctrl && shift && Input.GetKeyDown(KeyCode.P)) { showShortcuts = !showShortcuts; }
                else if (ctrl && shift && Input.GetKeyDown(KeyCode.O)) { showStructure = !showStructure; }
                else if (alt && shift && Input.GetKeyDown(KeyCode.F)) ApplyFormat();
                else if (ctrl && Input.GetKeyDown(KeyCode.Slash)) ApplyCommentLine();
                else if (ctrl && shift && Input.GetKeyDown(KeyCode.K)) ApplyDeleteLine();
                else if (Input.GetKeyDown(KeyCode.F5)) RunActiveFile();
            }
            else if (preset == IdePreset.LazyVim)
            {
                if (Input.GetKeyDown(KeyCode.Escape))
                {
                    if (showQuickOpen) showQuickOpen = false;
                    else
                    {
                        vim.SetMode(LazyVimMode.Normal);
                        GUI.FocusControl(null);
                        statusMessage = "-- NORMAL --";
                    }
                }
                else if (ctrl && Input.GetKeyDown(KeyCode.E))
                {
                    showExplorer = !showExplorer;
                    statusMessage = "Neo-tree toggled (Ctrl+E / <Space>e)";
                }
            }
        }

        private void OnGUI()
        {
            if (!Visible) return;

            var preset = IdeEditorProfile.ActivePreset;
            if (preset == IdePreset.IntelliJ)
                GUI.backgroundColor = new Color(0.17f, 0.18f, 0.20f, 0.99f); // Darcula
            else if (preset == IdePreset.VSCode)
                GUI.backgroundColor = new Color(0.12f, 0.12f, 0.13f, 0.99f); // Dark+
            else
                GUI.backgroundColor = new Color(0.10f, 0.11f, 0.16f, 0.99f); // TokyoNight

            string title = string.Format("{0} Workbench  —  {1}  [F6]",
                IdeEditorProfile.Current.DisplayName,
                string.IsNullOrEmpty(activeFileName) ? "No File Open" : FileLanguages.DisplayName(activeFileName));

            windowRect = GUI.Window(73923, windowRect, DrawWindow, title);
        }

        private void DrawWindow(int id)
        {
            HandleLazyVimNormalEvents();

            GUILayout.BeginVertical();
            DrawTopBar();
            GUILayout.Space(4);

            if (showQuickOpen)
                DrawQuickOpenBar();
            if (showShortcuts)
                DrawShortcutOverlay();

            // Main 3-column IDE layout: Explorer | Editor | Structure Outline
            GUILayout.BeginHorizontal(GUILayout.ExpandHeight(true));
            if (showExplorer) DrawExplorerPane();
            DrawEditorPane();
            if (showStructure) DrawStructurePane();
            GUILayout.EndHorizontal();

            GUILayout.Space(4);
            DrawBottomStatusBar();
            GUILayout.EndVertical();

            GUI.DragWindow(new Rect(0, 0, windowRect.width, 24));
        }

        private void DrawTopBar()
        {
            var profile = IdeEditorProfile.Current;
            GUILayout.BeginHorizontal();

            // Preset selector pills: IntelliJ | VS Code | LazyVim
            foreach (var p in IdeEditorProfile.Profiles)
            {
                bool active = p.Preset == IdeEditorProfile.ActivePreset;
                GUI.backgroundColor = active ? AccentColor(p.Preset) : new Color(0.20f, 0.22f, 0.26f);
                if (GUILayout.Button(p.DisplayName, GUILayout.Height(25), GUILayout.Width(96)))
                {
                    IdeEditorProfile.Set(p.Preset);
                    if (p.Preset == IdePreset.LazyVim) vim.SetMode(LazyVimMode.Normal);
                    statusMessage = "Switched code editor profile to " + p.DisplayName + ".";
                }
            }

            GUI.backgroundColor = new Color(0.22f, 0.24f, 0.29f);
            GUILayout.Space(6);

            if (GUILayout.Button(profile.ExplorerLabel + " [" + profile.ExplorerShortcut + "]", GUILayout.Height(25)))
                showExplorer = !showExplorer;
            if (GUILayout.Button(profile.QuickOpenLabel, GUILayout.Height(25)))
            {
                showQuickOpen = !showQuickOpen;
                quickOpenQuery = "";
            }
            if (GUILayout.Button("Structure", GUILayout.Height(25)))
                showStructure = !showStructure;

            // Auto-close pairs toggle
            GUI.backgroundColor = IdeEditorProfile.AutoClosePairs ? new Color(0.16f, 0.45f, 0.30f) : new Color(0.25f, 0.25f, 0.28f);
            if (GUILayout.Button(IdeEditorProfile.AutoClosePairs ? "Pairs: ON" : "Pairs: OFF", GUILayout.Height(25), GUILayout.Width(76)))
            {
                IdeEditorProfile.AutoClosePairs = !IdeEditorProfile.AutoClosePairs;
                statusMessage = "Auto-closing (), {}, [], \"\" is now " + (IdeEditorProfile.AutoClosePairs ? "ENABLED" : "DISABLED") + ".";
            }

            GUI.backgroundColor = new Color(0.22f, 0.24f, 0.29f);
            GUILayout.FlexibleSpace();

            if (GUILayout.Button("Save", GUILayout.Height(25), GUILayout.Width(54))) SaveToGameWindow();
            GUI.backgroundColor = new Color(0.16f, 0.52f, 0.28f);
            if (GUILayout.Button("Run", GUILayout.Height(25), GUILayout.Width(52))) RunActiveFile();
            GUI.backgroundColor = new Color(0.22f, 0.24f, 0.29f);
            if (GUILayout.Button("D1 SQL", GUILayout.Height(25), GUILayout.Width(60)))
            {
                D1SqlStudioWindow.EnsureCreated();
                D1SqlStudioWindow.Instance.Visible = true;
            }
            if (GUILayout.Button("RStudio", GUILayout.Height(25), GUILayout.Width(64)))
            {
                RStudioFloatingWindow.EnsureCreated();
                RStudioFloatingWindow.Instance.Visible = true;
            }
            if (GUILayout.Button("?", GUILayout.Height(25), GUILayout.Width(26))) showShortcuts = !showShortcuts;
            if (GUILayout.Button("X", GUILayout.Height(25), GUILayout.Width(26))) Visible = false;

            GUILayout.EndHorizontal();
        }

        private void DrawQuickOpenBar()
        {
            GUILayout.BeginVertical("box");
            GUILayout.BeginHorizontal();
            GUILayout.Label(IdeEditorProfile.Current.QuickOpenLabel + ":", GUILayout.Width(130));
            quickOpenQuery = GUILayout.TextField(quickOpenQuery);
            if (GUILayout.Button("Close", GUILayout.Width(60))) showQuickOpen = false;
            GUILayout.EndHorizontal();

            var files = GetWorkspaceFiles();
            string q = (quickOpenQuery ?? "").Trim().ToLowerInvariant();
            quickOpenScroll = GUILayout.BeginScrollView(quickOpenScroll, GUILayout.Height(92));
            foreach (var f in files)
            {
                string disp = FileLanguages.DisplayName(f);
                if (!string.IsNullOrEmpty(q) && disp.ToLowerInvariant().IndexOf(q, StringComparison.Ordinal) < 0) continue;
                if (GUILayout.Button("  " + disp + "   [" + FileLanguages.LanguageIdOf(f).ToUpperInvariant() + "]"))
                {
                    SelectFile(f);
                    showQuickOpen = false;
                }
            }
            GUILayout.EndScrollView();
            GUILayout.EndVertical();
        }

        private void DrawShortcutOverlay()
        {
            var p = IdeEditorProfile.Current;
            GUILayout.BeginVertical("box");
            GUILayout.Label(p.DisplayName + " Shortcuts — " + p.Summary);
            GUILayout.Label(string.Format("Explorer: {0}  |  Quick Open: {1}  |  Format: {2}  |  Comment: {3}  |  Structure: {4}  |  Run: {5}",
                p.ExplorerShortcut, p.QuickOpenShortcut, p.FormatShortcut, p.CommentShortcut, p.StructureShortcut, p.RunShortcut));
            GUILayout.Label("Global Mod Windows:  F6 IDE Workbench  |  F7 Cloudflare D1 SQL Studio  |  F8 RStudio Workbench  |  F9 Info Language Picker");
            GUILayout.EndVertical();
        }

        private void DrawExplorerPane()
        {
            var profile = IdeEditorProfile.Current;
            GUILayout.BeginVertical("box", GUILayout.Width(220), GUILayout.ExpandHeight(true));

            GUILayout.BeginHorizontal();
            GUILayout.Label(profile.ExplorerLabel);
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("Sync", GUILayout.Width(48))) RefreshFromWorkspace();
            GUILayout.EndHorizontal();

            var files = GetWorkspaceFiles();
            explorerScroll = GUILayout.BeginScrollView(explorerScroll);
            if (files.Count == 0)
            {
                GUILayout.Label("(Load a save to list workspace files)");
            }
            else
            {
                foreach (var f in files)
                {
                    string disp = FileLanguages.DisplayName(f);
                    string langTag = FileLanguages.LanguageIdOf(f).ToUpperInvariant();
                    bool selected = string.Equals(f, activeFileName, StringComparison.Ordinal);
                    GUI.backgroundColor = selected ? AccentColor(IdeEditorProfile.ActivePreset) : new Color(0.18f, 0.20f, 0.24f);
                    if (GUILayout.Button("[" + langTag + "] " + disp, GUILayout.Height(24)))
                        SelectFile(f);
                }
                GUI.backgroundColor = new Color(0.20f, 0.22f, 0.26f);
            }
            GUILayout.EndScrollView();

            GUILayout.Space(4);
            GUILayout.Label("New File:");
            GUILayout.BeginHorizontal();
            newFileName = GUILayout.TextField(newFileName, GUILayout.Height(22));
            if (GUILayout.Button("+", GUILayout.Width(28), GUILayout.Height(22)))
                CreateNewWorkspaceFile(newFileName);
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            if (GUILayout.Button(".java", GUILayout.Height(20))) newFileName = "drone.java";
            if (GUILayout.Button(".R", GUILayout.Height(20))) newFileName = "analysis.R";
            if (GUILayout.Button(".sql", GUILayout.Height(20))) newFileName = "query.sql";
            GUILayout.EndHorizontal();

            GUILayout.EndVertical();
        }

        private void DrawEditorPane()
        {
            string langId = string.IsNullOrEmpty(activeFileName) ? ActiveLanguage.Id : FileLanguages.LanguageIdOf(activeFileName);
            GUILayout.BeginVertical("box", GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));

            // Action & Template strip tailored to active language + IDE preset
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Format", GUILayout.Height(22))) ApplyFormat();
            if (GUILayout.Button("Comment", GUILayout.Height(22))) ApplyCommentLine();
            if (GUILayout.Button("Dup Line", GUILayout.Height(22))) ApplyDuplicateLine();

            if (langId == "r")
            {
                if (GUILayout.Button("<-", GUILayout.Height(22), GUILayout.Width(34))) InsertAtEnd(" <- ");
                if (GUILayout.Button("|>", GUILayout.Height(22), GUILayout.Width(34))) InsertAtEnd(" |> ");
                if (GUILayout.Button("R+SQL Plot", GUILayout.Height(22))) InsertTemplate("rplot");
            }
            else if (langId == "sql")
            {
                if (GUILayout.Button("JOIN Template", GUILayout.Height(22))) InsertTemplate("sqlq");
            }
            else
            {
                if (GUILayout.Button("psvm", GUILayout.Height(22))) InsertTemplate("psvm");
                if (GUILayout.Button("fori", GUILayout.Height(22))) InsertTemplate("fori");
                if (GUILayout.Button("class", GUILayout.Height(22))) InsertTemplate("class");
                if (GUILayout.Button("FarmDB", GUILayout.Height(22))) InsertTemplate("farmdb");
                if (GUILayout.Button("RBridge", GUILayout.Height(22))) InsertTemplate("rbridge");
            }

            if (IdeEditorProfile.ActivePreset == IdePreset.LazyVim)
            {
                GUILayout.FlexibleSpace();
                if (GUILayout.Button(vim.Mode == LazyVimMode.Insert ? "NORMAL (Esc)" : "INSERT (i)", GUILayout.Height(22)))
                {
                    vim.SetMode(vim.Mode == LazyVimMode.Insert ? LazyVimMode.Normal : LazyVimMode.Insert);
                    statusMessage = "-- " + vim.Mode.ToString().ToUpperInvariant() + " --";
                }
            }
            GUILayout.EndHorizontal();

            GUILayout.Space(4);

            // Code editor area with line-number gutter
            editorScroll = GUILayout.BeginScrollView(editorScroll, GUILayout.ExpandHeight(true));
            GUILayout.BeginHorizontal();

            int lineCount = Math.Max(1, (editorText ?? "").Replace("\r\n", "\n").Split('\n').Length);
            var gutterLines = new string[lineCount];
            for (int i = 0; i < lineCount; i++)
                gutterLines[i] = (i == currentLineIndex ? ">" : " ") + (i + 1).ToString().PadLeft(3);
            GUILayout.Label(string.Join("\n", gutterLines), GUILayout.Width(42));

            GUI.SetNextControlName("IdeCodeArea");
            bool readOnlyNormal = IdeEditorProfile.ActivePreset == IdePreset.LazyVim && vim.Mode != LazyVimMode.Insert;
            string edited = GUILayout.TextArea(editorText ?? "", GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
            if (!readOnlyNormal && edited != editorText)
            {
                ApplyEditorTextChange(editorText ?? "", edited);
            }

            GUILayout.EndHorizontal();
            GUILayout.EndScrollView();

            // LazyVim Ex command line (:w, :run, :fmt, :r, :sql, :set ...)
            if (IdeEditorProfile.ActivePreset == IdePreset.LazyVim && vim.Mode == LazyVimMode.Command)
            {
                GUILayout.BeginHorizontal("box");
                GUILayout.Label(":", GUILayout.Width(14));
                vim.CommandBuffer = GUILayout.TextField(vim.CommandBuffer ?? "");
                if (GUILayout.Button("Exec", GUILayout.Width(54)) ||
                    (Event.current.type == EventType.KeyDown && Event.current.keyCode == KeyCode.Return))
                {
                    var res = vim.ExecuteExCommand(vim.CommandBuffer, editorText, langId);
                    ApplyLazyVimResult(res);
                }
                GUILayout.EndHorizontal();
            }

            GUILayout.EndVertical();
        }

        private void DrawStructurePane()
        {
            string langId = string.IsNullOrEmpty(activeFileName) ? ActiveLanguage.Id : FileLanguages.LanguageIdOf(activeFileName);
            var outline = IdeEditorProfile.ExtractStructureOutline(editorText, langId);

            GUILayout.BeginVertical("box", GUILayout.Width(210), GUILayout.ExpandHeight(true));
            GUILayout.Label("Structure (" + outline.Count + ")");
            structureScroll = GUILayout.BeginScrollView(structureScroll);
            if (outline.Count == 0)
            {
                GUILayout.Label("No classes, methods, or functions detected yet.");
            }
            else
            {
                foreach (var item in outline)
                {
                    if (GUILayout.Button(string.Format("[{0}] {1}  :{2}", item.Kind, item.Name, item.LineNumber), GUILayout.Height(23)))
                    {
                        currentLineIndex = Math.Max(0, item.LineNumber - 1);
                        statusMessage = "Jumped to " + item.Name + " (line " + item.LineNumber + ")";
                    }
                }
            }
            GUILayout.EndScrollView();
            GUILayout.EndVertical();
        }

        private void DrawBottomStatusBar()
        {
            string langId = string.IsNullOrEmpty(activeFileName) ? ActiveLanguage.Id : FileLanguages.LanguageIdOf(activeFileName);
            GUILayout.BeginHorizontal("box");

            if (IdeEditorProfile.ActivePreset == IdePreset.LazyVim)
            {
                // Lualine-style mode pill
                GUI.backgroundColor = vim.Mode == LazyVimMode.Insert ? new Color(0.18f, 0.58f, 0.34f)
                    : vim.Mode == LazyVimMode.Command ? new Color(0.75f, 0.45f, 0.14f)
                    : new Color(0.28f, 0.46f, 0.85f);
                GUILayout.Button(" " + vim.Mode.ToString().ToUpperInvariant() + " ", GUILayout.Width(82), GUILayout.Height(20));
                GUI.backgroundColor = new Color(0.18f, 0.20f, 0.26f);
            }
            else
            {
                GUILayout.Label("[" + IdeEditorProfile.Current.ShortBadge + "]", GUILayout.Width(42));
            }

            GUILayout.Label(statusMessage);
            GUILayout.FlexibleSpace();
            GUILayout.Label(string.Format("{0}  |  Ln {1}  |  UTF-8", langId.ToUpperInvariant(), currentLineIndex + 1));
            GUILayout.EndHorizontal();
        }

        // ------------------------------------------------------------------ Auto-close pairs & LazyVim modal handling

        private void ApplyEditorTextChange(string before, string after)
        {
            if (IdeEditorProfile.AutoClosePairs && after.Length == before.Length + 1)
            {
                // Locate the single inserted character position
                int diff = 0;
                while (diff < before.Length && before[diff] == after[diff]) diff++;
                int caret = diff + 1;
                string inserted = after.Substring(diff, 1);
                if (EditorSupport.AutoClosePair(after, caret, inserted, out string paired, out _))
                {
                    editorText = paired;
                    prevEditorText = paired;
                    return;
                }
            }
            editorText = after;
            prevEditorText = after;
        }

        private void HandleLazyVimNormalEvents()
        {
            if (IdeEditorProfile.ActivePreset != IdePreset.LazyVim) return;
            if (vim.Mode != LazyVimMode.Normal && vim.Mode != LazyVimMode.Visual) return;
            var e = Event.current;
            if (e == null || e.type != EventType.KeyDown) return;
            if (e.control || e.alt) return;

            string key = null;
            if (e.keyCode == KeyCode.Escape) key = "Escape";
            else if (e.keyCode == KeyCode.Space) key = "<Space>";
            else if (e.character != '\0' && !char.IsControl(e.character)) key = e.character.ToString();

            if (key == null) return;
            string langId = string.IsNullOrEmpty(activeFileName) ? ActiveLanguage.Id : FileLanguages.LanguageIdOf(activeFileName);
            var res = vim.HandleNormalKey(key, editorText, currentLineIndex, langId);
            if (res.Handled)
            {
                ApplyLazyVimResult(res);
                e.Use();
            }
        }

        private void ApplyLazyVimResult(IdeEditorProfile.LazyVimCommandResult res)
        {
            if (res == null) return;
            if (res.NewCode != null) editorText = res.NewCode;
            if (res.NewLineIndex >= 0) currentLineIndex = res.NewLineIndex;
            if (!string.IsNullOrEmpty(res.StatusMessage)) statusMessage = res.StatusMessage;

            switch (res.Action)
            {
                case "toggle_explorer": showExplorer = !showExplorer; break;
                case "toggle_structure": showStructure = !showStructure; break;
                case "quick_open": showQuickOpen = !showQuickOpen; quickOpenQuery = ""; break;
                case "save": SaveToGameWindow(); break;
                case "quit": Visible = false; break;
                case "save_and_quit": SaveToGameWindow(); Visible = false; break;
                case "run": RunActiveFile(); break;
                case "open_rstudio":
                    RStudioFloatingWindow.EnsureCreated();
                    RStudioFloatingWindow.Instance.Visible = true;
                    break;
                case "open_sql":
                    D1SqlStudioWindow.EnsureCreated();
                    D1SqlStudioWindow.Instance.Visible = true;
                    break;
                case "set_preset":
                    IdeEditorProfile.SetById(res.Argument);
                    break;
            }
        }

        // ------------------------------------------------------------------ Workspace bridge

        private List<string> GetWorkspaceFiles()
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

        private void RefreshFromWorkspace()
        {
            var files = GetWorkspaceFiles();
            if (files.Count == 0) return;
            if (string.IsNullOrEmpty(activeFileName) || !files.Contains(activeFileName))
                SelectFile(files[0]);
            else
                SelectFile(activeFileName);
        }

        private void SelectFile(string fileName)
        {
            try
            {
                var ws = MainSim.Inst?.workspace;
                if (ws == null || ws.codeWindows == null || !ws.codeWindows.TryGetValue(fileName, out var cw) || cw == null) return;
                activeFileName = fileName;
                editorText = cw.CodeInput != null ? (cw.CodeInput.text ?? "") : "";
                prevEditorText = editorText;
                currentLineIndex = 0;
                statusMessage = "Opened " + FileLanguages.DisplayName(fileName);
            }
            catch (Exception ex)
            {
                statusMessage = "Could not open file: " + ex.Message;
            }
        }

        private void SaveToGameWindow()
        {
            try
            {
                var ws = MainSim.Inst?.workspace;
                if (ws == null || ws.codeWindows == null || string.IsNullOrEmpty(activeFileName)) return;
                if (!ws.codeWindows.TryGetValue(activeFileName, out var cw) || cw == null || cw.CodeInput == null) return;
                cw.CodeInput.text = editorText ?? "";
                cw.Parse();
                if (MainSim.Inst != null) MainSim.Inst.dirty = true;
                statusMessage = "Saved & parsed " + FileLanguages.DisplayName(activeFileName);
            }
            catch (Exception ex)
            {
                statusMessage = "Save error: " + ex.Message;
            }
        }

        private void RunActiveFile()
        {
            SaveToGameWindow();
            try
            {
                var ws = MainSim.Inst?.workspace;
                if (ws == null || ws.codeWindows == null || string.IsNullOrEmpty(activeFileName)) return;
                if (!ws.codeWindows.TryGetValue(activeFileName, out var cw) || cw == null) return;
                var execMethod = HarmonyLib.AccessTools.Method(typeof(CodeWindow), "StartExecution");
                if (execMethod != null)
                {
                    execMethod.Invoke(cw, null);
                    statusMessage = "Running " + FileLanguages.DisplayName(activeFileName);
                }
                else
                {
                    statusMessage = "Saved " + FileLanguages.DisplayName(activeFileName) + " — press Execute in the code window to run.";
                }
            }
            catch (Exception ex)
            {
                statusMessage = "Run error: " + ex.Message;
            }
        }

        private void CreateNewWorkspaceFile(string typedName)
        {
            try
            {
                if (!FileLanguages.TrySplitName(typedName, out string baseName, out string ext, out string why))
                {
                    statusMessage = why ?? "Invalid filename.";
                    return;
                }
                var ws = MainSim.Inst?.workspace;
                if (ws == null) { statusMessage = "Load a save first to create files."; return; }
                ext = ext ?? FileLanguages.ExtensionOfLanguage(ActiveLanguage.Id);
                FileLanguages.Set(baseName, ext);
                var openMethod = HarmonyLib.AccessTools.Method(typeof(Workspace), nameof(Workspace.OpenCodeWindow));
                if (openMethod == null) { statusMessage = "Workspace.OpenCodeWindow not available."; return; }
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
                SelectFile(baseName);
                statusMessage = "Created " + FileLanguages.DisplayName(baseName);
            }
            catch (Exception ex)
            {
                statusMessage = "Create file failed: " + ex.Message;
            }
        }

        private void ApplyFormat()
        {
            string langId = string.IsNullOrEmpty(activeFileName) ? ActiveLanguage.Id : FileLanguages.LanguageIdOf(activeFileName);
            editorText = IdeEditorProfile.FormatCode(editorText, langId);
            statusMessage = "Formatted code (" + IdeEditorProfile.Current.FormatShortcut + ")";
        }

        private void ApplyCommentLine()
        {
            string langId = string.IsNullOrEmpty(activeFileName) ? ActiveLanguage.Id : FileLanguages.LanguageIdOf(activeFileName);
            editorText = IdeEditorProfile.ToggleCommentLine(editorText, currentLineIndex, langId);
            statusMessage = "Toggled comment on line " + (currentLineIndex + 1);
        }

        private void ApplyDuplicateLine()
        {
            editorText = IdeEditorProfile.DuplicateLine(editorText, currentLineIndex);
            currentLineIndex++;
            statusMessage = "Duplicated line " + currentLineIndex;
        }

        private void ApplyDeleteLine()
        {
            editorText = IdeEditorProfile.DeleteLine(editorText, currentLineIndex, out _);
            statusMessage = "Deleted line " + (currentLineIndex + 1);
        }

        private void InsertTemplate(string key)
        {
            if (!IdeEditorProfile.LiveTemplates.TryGetValue(key, out string snippet)) return;
            editorText = string.IsNullOrEmpty(editorText) ? snippet : editorText.TrimEnd() + "\n\n" + snippet;
            statusMessage = "Inserted Live Template '" + key + "'";
        }

        private void InsertAtEnd(string s)
        {
            editorText = (editorText ?? "") + s;
        }

        private static Color AccentColor(IdePreset preset)
        {
            switch (preset)
            {
                case IdePreset.VSCode: return new Color(0.08f, 0.44f, 0.78f);
                case IdePreset.LazyVim: return new Color(0.46f, 0.34f, 0.86f);
                default: return new Color(0.84f, 0.40f, 0.14f); // IntelliJ orange-accent
            }
        }
    }
}
