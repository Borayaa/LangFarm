// RStudio Workbench Floating Window for JavaFarmer.Plugin (Unity IMGUI)
// Hotkey: F8 (also auto-opens when an R script renders a new plot).
// Modelled after Posit RStudio Workbench (github.com/rstudio/rstudio):
//   - Panes & Shortcuts: Ctrl+1 Source Scratchpad, Ctrl+2 Console, Ctrl+4 History, Ctrl+5 Plots, Ctrl+8 Environment
//   - Operators: Alt+- inserts ' <- ', Ctrl+Shift+M inserts ' |> ', Ctrl+Enter runs line/script, Ctrl+L clears console
//   - Alt+Shift+K toggles RStudio Keyboard Shortcut Quick Reference
//   - Live bridge to Cloudflare D1 SQLite (farm_sql, sql_plot, dbListTables) & Java Polyglot Bus (java_publish/java_fetch)
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using JavaFarmer.Plugin.Sql;
using UnityEngine;

namespace JavaFarmer.Plugin.RStudio
{
    public sealed class RStudioFloatingWindow : MonoBehaviour
    {
        public static RStudioFloatingWindow Instance { get; private set; }

        public bool Visible;
        public KeyCode ToggleKey = KeyCode.F8;

        private Rect windowRect = new Rect(120, 76, 980, 620);
        // 0 = Plots (Ctrl+5), 1 = Environment (Ctrl+8), 2 = Data Viewer, 3 = Console & Source (Ctrl+1/2), 4 = History (Ctrl+4)
        private int activeTab;
        private int selectedPlotIndex = -1;
        private int selectedDfIndex;
        private bool showShortcutHelp;

        private string sourceScript =
            "library(DBI)\n" +
            "con <- dbConnect(SQLite(), \":memory:\")\n" +
            "sql_plot(\"Live Crop Yields\", \"SELECT id, current_yield FROM crops ORDER BY current_yield DESC\")\n";
        private string consoleInput = "sql_plot(\"Crop Yields\", \"SELECT id, current_yield FROM crops ORDER BY current_yield DESC\")";
        private string statusMessage = "RStudio shortcuts: Ctrl+Enter Run | Alt+- ' <- ' | Ctrl+Shift+M ' |> ' | Ctrl+1/2/4/5/8 Panes | Alt+Shift+K Help";

        private readonly List<string> commandHistory = new List<string>();
        private int historyCursor = -1;

        private Vector2 envScroll;
        private Vector2 dfScroll;
        private Vector2 consoleScroll;
        private Vector2 sourceScroll;
        private Vector2 historyScroll;

        private Texture2D plotTexture;
        private string renderedPlotId;

        private static readonly string[] InstalledPackages =
        {
            "base 4.4.1 — Core R vectors, lists, data.frame(), control flow",
            "stats 4.4.1 — lm(), summary(), mean(), sd(), median(), quantile()",
            "graphics 4.4.1 — plot(), barplot(), hist(), boxplot(), abline()",
            "ggplot2 3.5.1 — ggplot() + geom_col() / geom_line() / geom_point()",
            "dplyr 1.1.4 — filter(), mutate(), summarise(), arrange(), pipe |>",
            "DBI + RSQLite — dbConnect(), dbGetQuery(), farm_sql(), sql_plot()",
            "JavaBridge — java_publish(), java_fetch(), java_fetch_num()"
        };

        public static void EnsureCreated()
        {
            if (Instance != null) return;
            var go = new GameObject("JavaFarmer_RStudioWindow");
            DontDestroyOnLoad(go);
            Instance = go.AddComponent<RStudioFloatingWindow>();
        }

        private void Awake()
        {
            RStudioPlotRuntime.Instance.PlotAdded += OnPlotAdded;
        }

        private void OnDestroy()
        {
            RStudioPlotRuntime.Instance.PlotAdded -= OnPlotAdded;
            if (plotTexture != null) Destroy(plotTexture);
        }

        private void OnPlotAdded(RPlotSpec spec)
        {
            var plots = RStudioPlotRuntime.Instance.GetPlots();
            selectedPlotIndex = plots.Count - 1;
            renderedPlotId = null;
            Visible = true;
            activeTab = 0;
        }

        private void Update()
        {
            if (Input.GetKeyDown(ToggleKey))
                Visible = !Visible;
            if (!Visible) return;

            bool ctrl = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
            bool alt = Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt);
            bool shift = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);

            // RStudio Workbench Pane Focus Shortcuts (rstudio/rstudio)
            if (ctrl && !shift && Input.GetKeyDown(KeyCode.Alpha1)) { activeTab = 3; statusMessage = "Focused Source & Console (Ctrl+1)"; }
            else if (ctrl && !shift && Input.GetKeyDown(KeyCode.Alpha2)) { activeTab = 3; statusMessage = "Focused R Console (Ctrl+2)"; }
            else if (ctrl && !shift && Input.GetKeyDown(KeyCode.Alpha4)) { activeTab = 4; statusMessage = "Focused History Pane (Ctrl+4)"; }
            else if (ctrl && !shift && Input.GetKeyDown(KeyCode.Alpha5)) { activeTab = 0; statusMessage = "Focused Plots Pane (Ctrl+5)"; }
            else if (ctrl && !shift && Input.GetKeyDown(KeyCode.Alpha8)) { activeTab = 1; statusMessage = "Focused Environment Pane (Ctrl+8)"; }
            else if (ctrl && Input.GetKeyDown(KeyCode.L))
            {
                RStudioPlotRuntime.Instance.LogConsole("--- Console Cleared (Ctrl+L) ---");
                statusMessage = "Console marker cleared (Ctrl+L)";
            }
            else if (alt && shift && Input.GetKeyDown(KeyCode.K))
            {
                showShortcutHelp = !showShortcutHelp;
            }
            else if (alt && Input.GetKeyDown(KeyCode.Minus))
            {
                if (activeTab == 3) consoleInput += " <- ";
                statusMessage = "Inserted assignment operator ' <- ' (Alt+-)";
            }
            else if (ctrl && shift && Input.GetKeyDown(KeyCode.M))
            {
                if (activeTab == 3) consoleInput += " |> ";
                statusMessage = "Inserted native pipe operator ' |> ' (Ctrl+Shift+M)";
            }
            else if (ctrl && Input.GetKeyDown(KeyCode.Return))
            {
                if (activeTab == 3) RunSourceScript();
            }
            else if (activeTab == 3 && Input.GetKeyDown(KeyCode.UpArrow) && commandHistory.Count > 0)
            {
                historyCursor = historyCursor <= 0 ? commandHistory.Count - 1 : historyCursor - 1;
                consoleInput = commandHistory[historyCursor];
            }
            else if (activeTab == 3 && Input.GetKeyDown(KeyCode.DownArrow) && commandHistory.Count > 0)
            {
                historyCursor = (historyCursor + 1) % commandHistory.Count;
                consoleInput = commandHistory[historyCursor];
            }
        }

        private void OnGUI()
        {
            if (!Visible) return;
            GUI.backgroundColor = new Color(0.11f, 0.14f, 0.18f, 0.98f);
            windowRect = GUI.Window(73921, windowRect, DrawWindow, "RStudio Workbench  |  Source, Console, Plots, Environment & History  [F8]");
        }

        private void DrawWindow(int id)
        {
            GUILayout.BeginVertical();

            // Header bar
            GUILayout.BeginHorizontal();
            string[] tabs = { "Plots [Ctrl+5]", "Environment [Ctrl+8]", "Data Viewer", "Source & Console [Ctrl+1/2]", "History [Ctrl+4]" };
            for (int i = 0; i < tabs.Length; i++)
            {
                GUI.backgroundColor = activeTab == i ? new Color(0.18f, 0.45f, 0.85f) : new Color(0.18f, 0.22f, 0.27f);
                if (GUILayout.Button(tabs[i], GUILayout.Height(26))) activeTab = i;
            }
            GUI.backgroundColor = new Color(0.20f, 0.24f, 0.29f);
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("Plot Live SQL", GUILayout.Height(26), GUILayout.Width(108)))
            {
                FarmSqlBridge.Instance.QueryAndPlotInRStudio(
                    "Live Crop Yields (SQL -> RStudio)",
                    "SELECT id, current_yield FROM crops ORDER BY current_yield DESC");
                statusMessage = "Plotted live SQLite crops table in RStudio.";
            }
            if (GUILayout.Button("?", GUILayout.Height(26), GUILayout.Width(28))) showShortcutHelp = !showShortcutHelp;
            if (GUILayout.Button("X", GUILayout.Height(26), GUILayout.Width(28))) Visible = false;
            GUILayout.EndHorizontal();

            if (showShortcutHelp)
            {
                GUILayout.BeginVertical("box");
                GUILayout.Label("RStudio Workbench Keyboard Shortcuts (Alt+Shift+K):");
                GUILayout.Label("  Alt + - : Insert ' <- '   |   Ctrl + Shift + M : Insert ' |> '   |   Ctrl + Enter : Run Script");
                GUILayout.Label("  Ctrl + 1/2 : Source/Console   |   Ctrl + 4 : History   |   Ctrl + 5 : Plots   |   Ctrl + 8 : Environment   |   Ctrl + L : Clear Console");
                GUILayout.EndVertical();
            }

            GUILayout.Space(6);

            if (activeTab == 0) DrawPlotsTab();
            else if (activeTab == 1) DrawEnvironmentTab();
            else if (activeTab == 2) DrawDataViewerTab();
            else if (activeTab == 3) DrawConsoleTab();
            else DrawHistoryTab();

            if (!string.IsNullOrEmpty(statusMessage))
            {
                GUILayout.Space(4);
                GUILayout.Label(statusMessage);
            }

            GUILayout.EndVertical();
            GUI.DragWindow(new Rect(0, 0, windowRect.width, 24));
        }

        private void DrawPlotsTab()
        {
            var plots = RStudioPlotRuntime.Instance.GetPlots();
            if (plots.Count == 0)
            {
                GUILayout.FlexibleSpace();
                GUILayout.Label("No R plots rendered yet. Call barplot(), r_barplot(), sql_plot(), or click 'Plot Live SQL'.");
                GUILayout.FlexibleSpace();
                return;
            }

            if (selectedPlotIndex < 0 || selectedPlotIndex >= plots.Count)
                selectedPlotIndex = plots.Count - 1;
            var spec = plots[selectedPlotIndex];

            GUILayout.BeginHorizontal();
            if (GUILayout.Button("< Prev", GUILayout.Width(68)) && selectedPlotIndex > 0)
            {
                selectedPlotIndex--;
                renderedPlotId = null;
            }
            GUILayout.Label(string.Format("Plot {0} / {1}  —  {2} ({3})", selectedPlotIndex + 1, plots.Count, spec.Title, spec.Kind));
            if (GUILayout.Button("Next >", GUILayout.Width(68)) && selectedPlotIndex < plots.Count - 1)
            {
                selectedPlotIndex++;
                renderedPlotId = null;
            }
            if (GUILayout.Button("Export PNG", GUILayout.Width(96)))
                ExportPlotPng(spec);
            if (GUILayout.Button("Clear", GUILayout.Width(64)))
            {
                RStudioPlotRuntime.Instance.ClearPlots();
                renderedPlotId = null;
                return;
            }
            GUILayout.EndHorizontal();

            if (renderedPlotId != spec.Id || plotTexture == null)
            {
                RenderPlotTexture(spec, 900, 410);
                renderedPlotId = spec.Id;
            }

            GUILayout.Space(6);
            var rect = GUILayoutUtility.GetRect(900, 410, GUILayout.ExpandWidth(true));
            if (plotTexture != null)
                GUI.DrawTexture(rect, plotTexture, ScaleMode.ScaleToFit);

            GUILayout.BeginHorizontal();
            GUILayout.Label("X: " + spec.XLabel + "   |   Y: " + spec.YLabel);
            GUILayout.FlexibleSpace();
            if (spec.Values.Count > 0)
            {
                double mean = spec.Values.Average();
                GUILayout.Label(string.Format(CultureInfo.InvariantCulture, "n={0}  min={1:0.##}  mean={2:0.##}  max={3:0.##}",
                    spec.Values.Count, spec.Values.Min(), mean, spec.Values.Max()));
            }
            GUILayout.EndHorizontal();
        }

        private void DrawEnvironmentTab()
        {
            var env = RStudioPlotRuntime.Instance.GetEnvironment();
            GUILayout.BeginHorizontal();
            GUILayout.Label("Global Environment (" + env.Count + " objects — includes Polyglot Bus values from Java & SQL)");
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("Sync SQLite Tables", GUILayout.Width(140))) SyncDataFramesFromSqlite();
            GUILayout.EndHorizontal();

            envScroll = GUILayout.BeginScrollView(envScroll);
            foreach (var item in env)
            {
                GUILayout.BeginHorizontal("box");
                GUILayout.Label(item.Name, GUILayout.Width(200));
                GUILayout.Label(item.TypeLabel, GUILayout.Width(120));
                GUILayout.Label(item.Preview);
                GUILayout.EndHorizontal();
            }
            GUILayout.EndScrollView();
        }

        private void DrawDataViewerTab()
        {
            var dfs = RStudioPlotRuntime.Instance.GetDataFrames();
            if (dfs.Count == 0)
            {
                GUILayout.Label("No data.frames loaded.");
                if (GUILayout.Button("Sync from SQLite", GUILayout.Width(150))) SyncDataFramesFromSqlite();
                return;
            }

            GUILayout.BeginHorizontal();
            for (int i = 0; i < dfs.Count; i++)
            {
                GUI.backgroundColor = selectedDfIndex == i ? new Color(0.18f, 0.45f, 0.85f) : new Color(0.18f, 0.22f, 0.27f);
                if (GUILayout.Button(dfs[i].Name, GUILayout.Height(24))) selectedDfIndex = i;
            }
            GUI.backgroundColor = new Color(0.20f, 0.24f, 0.29f);
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("Sync from SQLite", GUILayout.Width(130)))
                SyncDataFramesFromSqlite();
            GUILayout.EndHorizontal();

            if (selectedDfIndex >= dfs.Count) selectedDfIndex = 0;
            var df = dfs[selectedDfIndex];

            GUILayout.Space(4);
            dfScroll = GUILayout.BeginScrollView(dfScroll);
            GUILayout.BeginHorizontal("box");
            foreach (var col in df.Columns)
                GUILayout.Label(col, GUILayout.Width(135));
            GUILayout.EndHorizontal();

            foreach (var row in df.Rows)
            {
                GUILayout.BeginHorizontal();
                for (int c = 0; c < df.Columns.Count; c++)
                    GUILayout.Label(c < row.Count ? row[c] : "", GUILayout.Width(135));
                GUILayout.EndHorizontal();
            }
            GUILayout.EndScrollView();
        }

        private void DrawConsoleTab()
        {
            GUILayout.BeginHorizontal();

            // Left column: Source Scratchpad (top) + Interactive R Console (bottom) — authentic RStudio 2-row left pane
            GUILayout.BeginVertical(GUILayout.Width(610));
            GUILayout.BeginHorizontal();
            GUILayout.Label("R Source Scratchpad");
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("<- [Alt+-]", GUILayout.Width(76), GUILayout.Height(21))) sourceScript += " <- ";
            if (GUILayout.Button("|> [C+S+M]", GUILayout.Width(80), GUILayout.Height(21))) sourceScript += " |> ";
            GUI.backgroundColor = new Color(0.16f, 0.52f, 0.28f);
            if (GUILayout.Button("Run Script [Ctrl+Enter]", GUILayout.Width(150), GUILayout.Height(21))) RunSourceScript();
            GUI.backgroundColor = new Color(0.18f, 0.22f, 0.27f);
            GUILayout.EndHorizontal();

            sourceScroll = GUILayout.BeginScrollView(sourceScroll, "box", GUILayout.Height(150));
            sourceScript = GUILayout.TextArea(sourceScript ?? "", GUILayout.ExpandHeight(true));
            GUILayout.EndScrollView();

            GUILayout.Space(4);
            GUILayout.Label("Interactive R Console (Up/Down for History)");
            consoleScroll = GUILayout.BeginScrollView(consoleScroll, "box", GUILayout.Height(225));
            foreach (var line in RStudioPlotRuntime.Instance.GetConsoleLines())
                GUILayout.Label(line);
            GUILayout.EndScrollView();

            GUILayout.BeginHorizontal();
            consoleInput = GUILayout.TextField(consoleInput, GUILayout.Height(26));
            if (GUILayout.Button("Run", GUILayout.Width(68), GUILayout.Height(26)))
                EvalConsoleCommand(consoleInput);
            GUILayout.EndHorizontal();
            GUILayout.EndVertical();

            // Right column: Loaded Packages & Quick Snippets
            GUILayout.BeginVertical("box");
            GUILayout.Label("Loaded R Packages");
            foreach (var pkg in InstalledPackages)
                GUILayout.Label("• " + pkg);
            GUILayout.Space(8);
            GUILayout.Label("Quick R + SQL + Java Actions:");
            if (GUILayout.Button("dbListTables(con)")) EvalConsoleCommand("dbListTables(con)");
            if (GUILayout.Button("summary(crops$current_yield)")) EvalConsoleCommand("summary(crops$current_yield)");
            if (GUILayout.Button("lm(yield ~ water)")) EvalConsoleCommand("lm(yield ~ water)");
            if (GUILayout.Button("sql_plot(crops)")) EvalConsoleCommand("sql_plot(\"Live Crop Yields\", \"SELECT id, current_yield FROM crops ORDER BY current_yield DESC\")");
            GUILayout.EndVertical();

            GUILayout.EndHorizontal();
        }

        private void DrawHistoryTab()
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label("Command History (" + commandHistory.Count + " entries)");
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("Clear History", GUILayout.Width(110))) commandHistory.Clear();
            GUILayout.EndHorizontal();

            historyScroll = GUILayout.BeginScrollView(historyScroll, "box");
            for (int i = commandHistory.Count - 1; i >= 0; i--)
            {
                string cmd = commandHistory[i];
                GUILayout.BeginHorizontal();
                GUILayout.Label(cmd);
                if (GUILayout.Button("To Console", GUILayout.Width(86))) { consoleInput = cmd; activeTab = 3; }
                if (GUILayout.Button("Run", GUILayout.Width(50))) { EvalConsoleCommand(cmd); activeTab = 3; }
                GUILayout.EndHorizontal();
            }
            GUILayout.EndScrollView();
        }

        private void RunSourceScript()
        {
            var lines = (sourceScript ?? "").Replace("\r\n", "\n").Split('\n');
            int ran = 0;
            foreach (var raw in lines)
            {
                string line = raw.Trim();
                if (string.IsNullOrEmpty(line) || line.StartsWith("#")) continue;
                EvalConsoleCommand(line);
                ran++;
            }
            statusMessage = "Executed " + ran + " R source statement(s).";
        }

        private void SyncDataFramesFromSqlite()
        {
            FarmSqliteEngine.Instance.RefreshFromLiveGame(force: true);
            foreach (var tbl in new[] { "crops", "planting_costs", "player_resources", "upgrades", "polyglot_bus" })
            {
                var data = FarmSqliteEngine.Instance.ReadTable(tbl);
                if (data.Columns.Count == 0) continue;
                RStudioPlotRuntime.Instance.SetDataFrame(new RDataFrame
                {
                    Name = tbl + "_df",
                    Columns = new List<string>(data.Columns),
                    Rows = data.Rows.Select(r => new List<string>(r)).ToList()
                });
            }
            statusMessage = "Synced live SQLite farm tables into RStudio data.frames.";
        }

        private void EvalConsoleCommand(string cmd)
        {
            string trimmed = (cmd ?? "").Trim();
            if (string.IsNullOrEmpty(trimmed)) return;
            commandHistory.Add(trimmed);
            historyCursor = commandHistory.Count;
            RStudioPlotRuntime.Instance.LogConsole("> " + trimmed);

            if (trimmed.StartsWith("library(", StringComparison.OrdinalIgnoreCase))
            {
                RStudioPlotRuntime.Instance.LogConsole("Attached package: " + trimmed);
            }
            else if (trimmed.StartsWith("dbListTables", StringComparison.OrdinalIgnoreCase))
            {
                RStudioPlotRuntime.Instance.LogConsole("[1] " + FarmSqlBridge.Instance.ListTablesCsv());
            }
            else if (trimmed.StartsWith("summary(", StringComparison.OrdinalIgnoreCase))
            {
                var res = FarmSqliteEngine.Instance.Execute("SELECT current_yield FROM crops");
                string csv = res.Rows.Count > 0 ? string.Join(",", res.Rows.Select(r => r[0])) : "1,10,2,5,1,2";
                RStudioPlotRuntime.Instance.ComputeSummary(csv);
            }
            else if (trimmed.StartsWith("lm(", StringComparison.OrdinalIgnoreCase))
            {
                RStudioPlotRuntime.Instance.FitLinearModel("1,2,3,4,5", "2,4,5,8,10");
            }
            else if (trimmed.StartsWith("sql_plot(", StringComparison.OrdinalIgnoreCase))
            {
                int firstQ = trimmed.IndexOf('"');
                int secondQ = firstQ >= 0 ? trimmed.IndexOf('"', firstQ + 1) : -1;
                int thirdQ = secondQ >= 0 ? trimmed.IndexOf('"', secondQ + 1) : -1;
                int fourthQ = thirdQ >= 0 ? trimmed.IndexOf('"', thirdQ + 1) : -1;
                string title = (firstQ >= 0 && secondQ > firstQ) ? trimmed.Substring(firstQ + 1, secondQ - firstQ - 1) : "SQL Plot";
                string sql = (thirdQ >= 0 && fourthQ > thirdQ) ? trimmed.Substring(thirdQ + 1, fourthQ - thirdQ - 1) : "SELECT id, current_yield FROM crops ORDER BY current_yield DESC";
                int count = FarmSqlBridge.Instance.QueryAndPlotInRStudio(title, sql);
                RStudioPlotRuntime.Instance.LogConsole("Rendered SQL->RStudio plot #" + count + ": " + title);
            }
            else if (trimmed.StartsWith("barplot(", StringComparison.OrdinalIgnoreCase) || trimmed.StartsWith("ggplot(", StringComparison.OrdinalIgnoreCase))
            {
                FarmSqlBridge.Instance.QueryAndPlotInRStudio("Live Crop Yields", "SELECT id, current_yield FROM crops ORDER BY current_yield DESC");
            }
            else if (trimmed.StartsWith("farm_sql(", StringComparison.OrdinalIgnoreCase) || trimmed.StartsWith("dbGetQuery(", StringComparison.OrdinalIgnoreCase))
            {
                int firstQ = trimmed.IndexOf('"');
                int lastQ = trimmed.LastIndexOf('"');
                string sql = (firstQ >= 0 && lastQ > firstQ) ? trimmed.Substring(firstQ + 1, lastQ - firstQ - 1) : "SELECT * FROM planting_costs WHERE crop_id = 'Carrot'";
                int n = FarmSqlBridge.Instance.QueryIntoRDataFrame("console_sql_df", sql);
                RStudioPlotRuntime.Instance.LogConsole("Loaded " + n + " rows into console_sql_df.");
            }
            else if (trimmed.Contains("<-"))
            {
                int idx = trimmed.IndexOf("<-", StringComparison.Ordinal);
                string lhs = trimmed.Substring(0, idx).Trim();
                string rhs = trimmed.Substring(idx + 2).Trim();
                RStudioPlotRuntime.Instance.SetBinding(lhs, "R object", rhs);
                RStudioPlotRuntime.Instance.LogConsole("Bound '" + lhs + "' in Global Environment.");
            }
            else
            {
                RStudioPlotRuntime.Instance.LogConsole("Evaluated expression in RStudio Console.");
            }
        }

        private void ExportPlotPng(RPlotSpec spec)
        {
            if (plotTexture == null) return;
            try
            {
                string dir = Path.Combine(Application.persistentDataPath, "RPlots");
                Directory.CreateDirectory(dir);
                string file = Path.Combine(dir, "plot_" + spec.Id + ".png");
                File.WriteAllBytes(file, plotTexture.EncodeToPNG());
                statusMessage = "Exported PNG to " + file;
            }
            catch (Exception ex)
            {
                statusMessage = "PNG export failed: " + ex.Message;
            }
        }

        private void RenderPlotTexture(RPlotSpec spec, int width, int height)
        {
            if (plotTexture != null) Destroy(plotTexture);
            plotTexture = new Texture2D(width, height, TextureFormat.RGBA32, false);

            var bg = new Color32(20, 26, 35, 255);
            var grid = new Color32(42, 54, 70, 255);
            var axis = new Color32(148, 163, 184, 255);
            var accent = new Color32(56, 189, 248, 255);
            var accentAlt = new Color32(249, 115, 22, 255);

            var pixels = new Color32[width * height];
            for (int i = 0; i < pixels.Length; i++) pixels[i] = bg;

            int padL = 56, padR = 24, padB = 42, padT = 24;
            int plotW = width - padL - padR;
            int plotH = height - padB - padT;

            // Gridlines
            for (int g = 0; g <= 4; g++)
            {
                int gy = padB + (plotH * g) / 4;
                DrawLine(pixels, width, height, padL, gy, width - padR, gy, g == 0 ? axis : grid);
            }
            DrawLine(pixels, width, height, padL, padB, padL, height - padT, axis);

            if (spec.Values.Count > 0)
            {
                double maxVal = Math.Max(1.0, spec.Values.Max());
                double minVal = Math.Min(0.0, spec.Values.Min());
                double range = Math.Max(1e-6, maxVal - minVal);

                if (spec.Kind == RPlotKind.Bar || spec.Kind == RPlotKind.Histogram || spec.Kind == RPlotKind.Ggplot)
                {
                    int n = spec.Values.Count;
                    int slot = Math.Max(8, plotW / Math.Max(1, n));
                    int barW = Math.Max(4, (int)(slot * 0.65f));
                    for (int i = 0; i < n; i++)
                    {
                        int bx = padL + i * slot + (slot - barW) / 2;
                        int bh = (int)(((spec.Values[i] - minVal) / range) * plotH);
                        FillRect(pixels, width, height, bx, padB + 1, barW, Math.Max(2, bh), i % 2 == 0 ? accent : accentAlt);
                    }
                }
                else if (spec.Kind == RPlotKind.BoxPlot)
                {
                    var sorted = spec.Values.OrderBy(v => v).ToList();
                    double q1 = RStudioPlotRuntime.Quantile(sorted, 0.25);
                    double med = RStudioPlotRuntime.Quantile(sorted, 0.50);
                    double q3 = RStudioPlotRuntime.Quantile(sorted, 0.75);
                    int cx = padL + plotW / 2;
                    int yMin = padB + (int)(((sorted[0] - minVal) / range) * plotH);
                    int yQ1 = padB + (int)(((q1 - minVal) / range) * plotH);
                    int yMed = padB + (int)(((med - minVal) / range) * plotH);
                    int yQ3 = padB + (int)(((q3 - minVal) / range) * plotH);
                    int yMax = padB + (int)(((sorted[sorted.Count - 1] - minVal) / range) * plotH);

                    DrawLine(pixels, width, height, cx, yMin, cx, yMax, axis);
                    FillRect(pixels, width, height, cx - 50, yQ1, 100, Math.Max(4, yQ3 - yQ1), accent);
                    DrawLine(pixels, width, height, cx - 50, yMed, cx + 50, yMed, accentAlt);
                }
                else
                {
                    int n = spec.Values.Count;
                    int prevX = -1, prevY = -1;
                    for (int i = 0; i < n; i++)
                    {
                        double xNorm = n > 1 ? (double)i / (n - 1) : 0.5;
                        int px = padL + (int)(xNorm * plotW);
                        int py = padB + (int)(((spec.Values[i] - minVal) / range) * plotH);
                        FillRect(pixels, width, height, px - 4, py - 4, 8, 8, accentAlt);
                        if (spec.Kind == RPlotKind.Line && prevX >= 0)
                            DrawLine(pixels, width, height, prevX, prevY, px, py, accent);
                        prevX = px;
                        prevY = py;
                    }
                }
            }

            plotTexture.SetPixels32(pixels);
            plotTexture.Apply();
        }

        private static void FillRect(Color32[] pixels, int w, int h, int x, int y, int rw, int rh, Color32 c)
        {
            for (int dy = 0; dy < rh; dy++)
            {
                int py = y + dy;
                if (py < 0 || py >= h) continue;
                for (int dx = 0; dx < rw; dx++)
                {
                    int px = x + dx;
                    if (px < 0 || px >= w) continue;
                    pixels[py * w + px] = c;
                }
            }
        }

        private static void DrawLine(Color32[] pixels, int w, int h, int x0, int y0, int x1, int y1, Color32 c)
        {
            int dx = Math.Abs(x1 - x0), sx = x0 < x1 ? 1 : -1;
            int dy = -Math.Abs(y1 - y0), sy = y0 < y1 ? 1 : -1;
            int err = dx + dy;
            while (true)
            {
                if (x0 >= 0 && x0 < w && y0 >= 0 && y0 < h)
                    pixels[y0 * w + x0] = c;
                if (x0 == x1 && y0 == y1) break;
                int e2 = 2 * err;
                if (e2 >= dy) { err += dy; x0 += sx; }
                if (e2 <= dx) { err += dx; y0 += sy; }
            }
        }
    }
}
