// Native uGUI RStudio Workbench Screen for JavaFarmer.Plugin (modelled on github.com/rstudio/rstudio)
// Authentic 4-pane RStudio Workbench layout built in the game's native Unity uGUI system (ZERO IMGUI):
//   - Top-Left:    R Source Editor (Ctrl+Enter Run, Alt+- ' <- ', Ctrl+Shift+M ' |> ')
//   - Bottom-Left: Interactive R Console (Up/Down History, Ctrl+L Clear)
//   - Top-Right:   Environment / History / Connections
//   - Bottom-Right: Plots (Texture2D RawImage + PNG export) / Data Viewer / Packages / Files
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using JavaFarmer.Plugin.RStudio;
using JavaFarmer.Plugin.Sql;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace JavaFarmer.Plugin.NativeUI
{
    public sealed class RStudioScreen
    {
        private enum TopRightTab { Environment, History, Connections }
        private enum BottomRightTab { Plots, DataViewer, Packages }

        private readonly GameObject root;
        private readonly TMP_InputField sourceInput;
        private readonly TMP_InputField consoleInput;
        private readonly RectTransform consoleOutputContent;
        private readonly RectTransform topRightContent;
        private readonly RectTransform bottomRightListContent;
        private readonly GameObject plotPaneGo;
        private readonly GameObject listPaneGo;
        private readonly RawImage plotImage;
        private readonly TextMeshProUGUI plotTitleLabel;
        private readonly TextMeshProUGUI plotStatsLabel;
        private readonly TextMeshProUGUI statusLabel;

        private readonly ColoredButton btnTrEnv;
        private readonly ColoredButton btnTrHist;
        private readonly ColoredButton btnTrConn;
        private readonly ColoredButton btnBrPlots;
        private readonly ColoredButton btnBrData;
        private readonly ColoredButton btnBrPkgs;

        private TopRightTab topRightTab = TopRightTab.Environment;
        private BottomRightTab bottomRightTab = BottomRightTab.Plots;
        private int selectedPlotIndex = -1;
        private int selectedDfIndex;
        private Texture2D plotTexture;
        private string renderedPlotId;
        private readonly List<string> commandHistory = new List<string>();
        private int historyCursor = -1;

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

        public GameObject Root => root;

        public RStudioScreen(Transform parent)
        {
            root = NativeUiFactory.CreatePanel(parent, "RStudioScreen", NativeUiFactory.BgWindow);
            NativeUiFactory.StretchFill((RectTransform)root.transform);
            NativeUiFactory.AddVLayout(root, 4f, 6, true, false);

            // 4-Pane Split: Left Column (Source + Console) | Right Column (Env/History + Plots/Data/Packages)
            var split = NativeUiFactory.CreatePanel(root.transform, "FourPaneSplit", Color.clear);
            var splitLe = split.AddComponent<LayoutElement>();
            splitLe.flexibleHeight = 1f;
            splitLe.flexibleWidth = 1f;
            NativeUiFactory.AddHLayout(split, 6f, 0, true, true);

            // ================= LEFT COLUMN (Source + Console) =================
            var leftCol = NativeUiFactory.CreatePanel(split.transform, "LeftColumn", Color.clear);
            leftCol.AddComponent<LayoutElement>().flexibleWidth = 1f;
            NativeUiFactory.AddVLayout(leftCol, 6f, 0, true, false);

            // Top-Left: Source Pane
            var sourcePane = NativeUiFactory.CreatePanel(leftCol.transform, "SourcePane", NativeUiFactory.BgPanel);
            sourcePane.AddComponent<LayoutElement>().flexibleHeight = 1f;
            NativeUiFactory.AddVLayout(sourcePane, 4f, 4, true, false);

            var srcBar = NativeUiFactory.CreatePanel(sourcePane.transform, "SourceHeader", NativeUiFactory.BgHeader);
            srcBar.AddComponent<LayoutElement>().preferredHeight = 30f;
            NativeUiFactory.AddHLayout(srcBar, 4f, 4, false, true);
            NativeUiFactory.CreateLabel(srcBar.transform, "Source (R Script)", 13f, NativeUiFactory.TextPrimary, FontStyles.Bold)
                .gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            NativeUiFactory.CreateButton(srcBar.transform, "<-", "Insert assignment operator [Alt+-]", () => sourceInput.text += " <- ", 38f, 24f);
            NativeUiFactory.CreateButton(srcBar.transform, "|>", "Insert pipe operator [Ctrl+Shift+M]", () => sourceInput.text += " |> ", 38f, 24f);
            NativeUiFactory.CreateButton(srcBar.transform, "Run", "Run Source Script [Ctrl+Enter]", RunSourceScript, 56f, 24f, NativeUiFactory.AccentGreen);

            sourceInput = NativeUiFactory.CreateInputField(sourcePane.transform, "# Write R code here...", true, true, 14f);
            sourceInput.gameObject.AddComponent<LayoutElement>().flexibleHeight = 1f;
            sourceInput.text =
                "library(DBI)\n" +
                "con <- dbConnect(SQLite(), \":memory:\")\n" +
                "sql_plot(\"Live Crop Yields\", \"SELECT id, current_yield FROM crops ORDER BY current_yield DESC\")\n";

            // Bottom-Left: Console Pane
            var consolePane = NativeUiFactory.CreatePanel(leftCol.transform, "ConsolePane", NativeUiFactory.BgPanel);
            consolePane.AddComponent<LayoutElement>().flexibleHeight = 1f;
            NativeUiFactory.AddVLayout(consolePane, 4f, 4, true, false);

            var conBar = NativeUiFactory.CreatePanel(consolePane.transform, "ConsoleHeader", NativeUiFactory.BgHeader);
            conBar.AddComponent<LayoutElement>().preferredHeight = 28f;
            NativeUiFactory.AddHLayout(conBar, 4f, 4, false, true);
            NativeUiFactory.CreateLabel(conBar.transform, "Console (R 4.4.1)", 13f, NativeUiFactory.TextPrimary, FontStyles.Bold)
                .gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            NativeUiFactory.CreateButton(conBar.transform, "Clear", "Clear Console [Ctrl+L]", () =>
            {
                RStudioPlotRuntime.Instance.LogConsole("--- Console Cleared ---");
                RebuildConsoleLog();
            }, 58f, 22f);

            consoleOutputContent = NativeUiFactory.CreateScrollView(consolePane.transform, "ConsoleOutput", NativeUiFactory.BgEditor, true, 2f);
            consoleOutputContent.parent.parent.gameObject.AddComponent<LayoutElement>().flexibleHeight = 1f;

            var conInputRow = NativeUiFactory.CreatePanel(consolePane.transform, "ConsoleInputRow", NativeUiFactory.BgHeader);
            conInputRow.AddComponent<LayoutElement>().preferredHeight = 32f;
            NativeUiFactory.AddHLayout(conInputRow, 4f, 3, false, true);
            NativeUiFactory.CreateLabel(conInputRow.transform, ">", 14f, NativeUiFactory.AccentBlue, FontStyles.Bold)
                .gameObject.AddComponent<LayoutElement>().preferredWidth = 16f;
            consoleInput = NativeUiFactory.CreateInputField(conInputRow.transform, "summary(crops$current_yield) or sql_plot(...)", false, true, 13f);
            consoleInput.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            consoleInput.onSubmit.AddListener(v => { EvalConsoleCommand(v); consoleInput.text = ""; });
            NativeUiFactory.CreateButton(conInputRow.transform, "Run", "Execute R command", () => { EvalConsoleCommand(consoleInput.text); consoleInput.text = ""; }, 54f, 26f, NativeUiFactory.AccentBlue);

            // ================= RIGHT COLUMN (Env/History + Plots/Data/Packages) =================
            var rightCol = NativeUiFactory.CreatePanel(split.transform, "RightColumn", Color.clear);
            rightCol.AddComponent<LayoutElement>().flexibleWidth = 1.15f;
            NativeUiFactory.AddVLayout(rightCol, 6f, 0, true, false);

            // Top-Right: Environment / History / Connections
            var trPane = NativeUiFactory.CreatePanel(rightCol.transform, "TopRightPane", NativeUiFactory.BgPanel);
            trPane.AddComponent<LayoutElement>().flexibleHeight = 0.85f;
            NativeUiFactory.AddVLayout(trPane, 4f, 4, true, false);

            var trTabs = NativeUiFactory.CreatePanel(trPane.transform, "TrTabs", NativeUiFactory.BgHeader);
            trTabs.AddComponent<LayoutElement>().preferredHeight = 30f;
            NativeUiFactory.AddHLayout(trTabs, 4f, 3, false, true);
            btnTrEnv = NativeUiFactory.CreateButton(trTabs.transform, "Environment", "Global Environment [Ctrl+8]", () => SelectTopRight(TopRightTab.Environment), 108f, 24f);
            btnTrHist = NativeUiFactory.CreateButton(trTabs.transform, "History", "Command History [Ctrl+4]", () => SelectTopRight(TopRightTab.History), 82f, 24f);
            btnTrConn = NativeUiFactory.CreateButton(trTabs.transform, "Connections", "SQLite Connections (farm.sqlite3)", () => SelectTopRight(TopRightTab.Connections), 106f, 24f);
            var trSpacer = NativeUiFactory.CreatePanel(trTabs.transform, "Spacer", Color.clear);
            trSpacer.AddComponent<LayoutElement>().flexibleWidth = 1f;
            NativeUiFactory.CreateButton(trTabs.transform, "Sync SQL", "Sync live SQLite farm tables into RStudio data.frames", SyncDataFramesFromSqlite, 84f, 24f);

            topRightContent = NativeUiFactory.CreateScrollView(trPane.transform, "TopRightScroll", NativeUiFactory.BgEditor, true, 3f);
            topRightContent.parent.parent.gameObject.AddComponent<LayoutElement>().flexibleHeight = 1f;

            // Bottom-Right: Plots / Data Viewer / Packages
            var brPane = NativeUiFactory.CreatePanel(rightCol.transform, "BottomRightPane", NativeUiFactory.BgPanel);
            brPane.AddComponent<LayoutElement>().flexibleHeight = 1.15f;
            NativeUiFactory.AddVLayout(brPane, 4f, 4, true, false);

            var brTabs = NativeUiFactory.CreatePanel(brPane.transform, "BrTabs", NativeUiFactory.BgHeader);
            brTabs.AddComponent<LayoutElement>().preferredHeight = 30f;
            NativeUiFactory.AddHLayout(brTabs, 4f, 3, false, true);
            btnBrPlots = NativeUiFactory.CreateButton(brTabs.transform, "Plots", "Plots Pane [Ctrl+5]", () => SelectBottomRight(BottomRightTab.Plots), 74f, 24f);
            btnBrData = NativeUiFactory.CreateButton(brTabs.transform, "Data Viewer", "View(df) Data Frames", () => SelectBottomRight(BottomRightTab.DataViewer), 106f, 24f);
            btnBrPkgs = NativeUiFactory.CreateButton(brTabs.transform, "Packages", "Loaded R Packages", () => SelectBottomRight(BottomRightTab.Packages), 88f, 24f);
            var brSpacer = NativeUiFactory.CreatePanel(brTabs.transform, "Spacer", Color.clear);
            brSpacer.AddComponent<LayoutElement>().flexibleWidth = 1f;
            NativeUiFactory.CreateButton(brTabs.transform, "Plot SQL", "Render live SQLite crop yields barplot", () =>
            {
                FarmSqlBridge.Instance.QueryAndPlotInRStudio("Live Crop Yields (SQL -> RStudio)", "SELECT id, current_yield FROM crops ORDER BY current_yield DESC");
                RefreshPlotsPane();
            }, 82f, 24f, NativeUiFactory.AccentBlue);

            // Plot sub-view
            plotPaneGo = NativeUiFactory.CreatePanel(brPane.transform, "PlotPane", NativeUiFactory.BgEditor);
            plotPaneGo.AddComponent<LayoutElement>().flexibleHeight = 1f;
            NativeUiFactory.AddVLayout(plotPaneGo, 4f, 4, true, false);

            var plotNav = NativeUiFactory.CreatePanel(plotPaneGo.transform, "PlotNav", NativeUiFactory.BgHeader);
            plotNav.AddComponent<LayoutElement>().preferredHeight = 28f;
            NativeUiFactory.AddHLayout(plotNav, 4f, 3, false, true);
            NativeUiFactory.CreateButton(plotNav.transform, "<", "Previous Plot", () => { if (selectedPlotIndex > 0) { selectedPlotIndex--; renderedPlotId = null; RefreshPlotsPane(); } }, 32f, 22f);
            NativeUiFactory.CreateButton(plotNav.transform, ">", "Next Plot", () => { var p = RStudioPlotRuntime.Instance.GetPlots(); if (selectedPlotIndex < p.Count - 1) { selectedPlotIndex++; renderedPlotId = null; RefreshPlotsPane(); } }, 32f, 22f);
            plotTitleLabel = NativeUiFactory.CreateLabel(plotNav.transform, "No plots yet — click Plot SQL or call barplot()", 12f, NativeUiFactory.TextPrimary, FontStyles.Bold);
            plotTitleLabel.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            NativeUiFactory.CreateButton(plotNav.transform, "Export PNG", "Save current plot as PNG", ExportCurrentPlot, 90f, 22f);
            NativeUiFactory.CreateButton(plotNav.transform, "Clear", "Clear all plots", () => { RStudioPlotRuntime.Instance.ClearPlots(); renderedPlotId = null; RefreshPlotsPane(); }, 54f, 22f);

            var imgGo = new GameObject("PlotRawImage", typeof(RectTransform), typeof(RawImage), typeof(LayoutElement));
            imgGo.transform.SetParent(plotPaneGo.transform, false);
            var imgLe = imgGo.GetComponent<LayoutElement>();
            imgLe.flexibleHeight = 1f;
            imgLe.flexibleWidth = 1f;
            plotImage = imgGo.GetComponent<RawImage>();
            plotImage.color = Color.white;

            plotStatsLabel = NativeUiFactory.CreateLabel(plotPaneGo.transform, "", 11f, NativeUiFactory.TextMuted);
            plotStatsLabel.gameObject.AddComponent<LayoutElement>().preferredHeight = 20f;

            // List sub-view (Data Viewer / Packages)
            listPaneGo = NativeUiFactory.CreatePanel(brPane.transform, "ListPane", NativeUiFactory.BgEditor);
            listPaneGo.AddComponent<LayoutElement>().flexibleHeight = 1f;
            NativeUiFactory.AddVLayout(listPaneGo, 4f, 4, true, false);
            bottomRightListContent = NativeUiFactory.CreateScrollView(listPaneGo.transform, "BrListScroll", NativeUiFactory.BgEditor, true, 3f);
            bottomRightListContent.parent.parent.gameObject.AddComponent<LayoutElement>().flexibleHeight = 1f;
            listPaneGo.SetActive(false);

            // Bottom status strip
            var statusRow = NativeUiFactory.CreatePanel(root.transform, "RStudioStatus", NativeUiFactory.BgHeader);
            statusRow.AddComponent<LayoutElement>().preferredHeight = 24f;
            NativeUiFactory.AddHLayout(statusRow, 8f, 4, false, true);
            statusLabel = NativeUiFactory.CreateLabel(statusRow.transform, "RStudio Workbench  |  Ctrl+Enter Run  |  Alt+- ' <- '  |  Ctrl+Shift+M ' |> '  |  Ctrl+4/5/8 Panes", 11f, NativeUiFactory.TextMuted);

            RStudioPlotRuntime.Instance.PlotAdded += OnPlotAdded;
            RefreshHighlights();
        }

        public void Dispose()
        {
            RStudioPlotRuntime.Instance.PlotAdded -= OnPlotAdded;
            if (plotTexture != null) Object.Destroy(plotTexture);
        }

        private void OnPlotAdded(RPlotSpec spec)
        {
            var plots = RStudioPlotRuntime.Instance.GetPlots();
            selectedPlotIndex = plots.Count - 1;
            renderedPlotId = null;
            bottomRightTab = BottomRightTab.Plots;
            RefreshAll();
        }

        public void OnShown()
        {
            RefreshAll();
        }

        public void HandleShortcuts()
        {
            bool ctrl = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
            bool alt = Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt);
            bool shift = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);

            if (ctrl && Input.GetKeyDown(KeyCode.Return)) RunSourceScript();
            else if (alt && Input.GetKeyDown(KeyCode.Minus)) sourceInput.text += " <- ";
            else if (ctrl && shift && Input.GetKeyDown(KeyCode.M)) sourceInput.text += " |> ";
            else if (ctrl && Input.GetKeyDown(KeyCode.Alpha4)) SelectTopRight(TopRightTab.History);
            else if (ctrl && Input.GetKeyDown(KeyCode.Alpha5)) SelectBottomRight(BottomRightTab.Plots);
            else if (ctrl && Input.GetKeyDown(KeyCode.Alpha8)) SelectTopRight(TopRightTab.Environment);
            else if (ctrl && Input.GetKeyDown(KeyCode.L)) { RStudioPlotRuntime.Instance.LogConsole("--- Console Cleared ---"); RebuildConsoleLog(); }
            else if (consoleInput.isFocused && Input.GetKeyDown(KeyCode.UpArrow) && commandHistory.Count > 0)
            {
                historyCursor = historyCursor <= 0 ? commandHistory.Count - 1 : historyCursor - 1;
                consoleInput.text = commandHistory[historyCursor];
            }
            else if (consoleInput.isFocused && Input.GetKeyDown(KeyCode.DownArrow) && commandHistory.Count > 0)
            {
                historyCursor = (historyCursor + 1) % commandHistory.Count;
                consoleInput.text = commandHistory[historyCursor];
            }
        }

        private void SelectTopRight(TopRightTab tab) { topRightTab = tab; RebuildTopRight(); RefreshHighlights(); }
        private void SelectBottomRight(BottomRightTab tab) { bottomRightTab = tab; RefreshBottomRight(); RefreshHighlights(); }

        private void RefreshHighlights()
        {
            NativeUiFactory.SetButtonHighlight(btnTrEnv, topRightTab == TopRightTab.Environment);
            NativeUiFactory.SetButtonHighlight(btnTrHist, topRightTab == TopRightTab.History);
            NativeUiFactory.SetButtonHighlight(btnTrConn, topRightTab == TopRightTab.Connections);
            NativeUiFactory.SetButtonHighlight(btnBrPlots, bottomRightTab == BottomRightTab.Plots);
            NativeUiFactory.SetButtonHighlight(btnBrData, bottomRightTab == BottomRightTab.DataViewer);
            NativeUiFactory.SetButtonHighlight(btnBrPkgs, bottomRightTab == BottomRightTab.Packages);
        }

        private void RefreshAll()
        {
            RebuildConsoleLog();
            RebuildTopRight();
            RefreshBottomRight();
            RefreshHighlights();
        }

        private void RebuildConsoleLog()
        {
            NativeUiFactory.ClearChildren(consoleOutputContent);
            foreach (var line in RStudioPlotRuntime.Instance.GetConsoleLines())
                NativeUiFactory.CreateLabel(consoleOutputContent, line, 12f, NativeUiFactory.TextPrimary);
        }

        private void RebuildTopRight()
        {
            NativeUiFactory.ClearChildren(topRightContent);
            if (topRightTab == TopRightTab.Environment)
            {
                var env = RStudioPlotRuntime.Instance.GetEnvironment();
                if (env.Count == 0)
                {
                    NativeUiFactory.CreateLabel(topRightContent, "Global Environment is empty. Assign objects with 'x <- ...' or Polyglot.publish().", 12f, NativeUiFactory.TextMuted);
                    return;
                }
                foreach (var item in env)
                    NativeUiFactory.CreateLabel(topRightContent, string.Format("{0}  [{1}]  =  {2}", item.Name, item.TypeLabel, item.Preview), 12f, NativeUiFactory.TextPrimary);
            }
            else if (topRightTab == TopRightTab.History)
            {
                if (commandHistory.Count == 0)
                {
                    NativeUiFactory.CreateLabel(topRightContent, "No commands executed yet.", 12f, NativeUiFactory.TextMuted);
                    return;
                }
                for (int i = commandHistory.Count - 1; i >= 0; i--)
                {
                    string cmd = commandHistory[i];
                    NativeUiFactory.CreateButton(topRightContent, cmd, "Click to re-run in R Console", () => EvalConsoleCommand(cmd), -1f, 24f);
                }
            }
            else
            {
                var schema = FarmSqliteEngine.Instance.GetSchema();
                NativeUiFactory.CreateLabel(topRightContent, "Connected: SQLite3 (farm.sqlite3) — " + schema.Count + " live tables", 12f, NativeUiFactory.AccentGreen, FontStyles.Bold);
                foreach (var t in schema)
                {
                    string tbl = t.Name;
                    NativeUiFactory.CreateButton(topRightContent, string.Format("{0}  ({1} rows)", tbl, t.RowCount),
                        "Load " + tbl + " into RStudio Data Viewer", () =>
                        {
                            FarmSqlBridge.Instance.QueryIntoRDataFrame(tbl + "_df", "SELECT * FROM " + tbl);
                            SelectBottomRight(BottomRightTab.DataViewer);
                        }, -1f, 24f);
                }
            }
        }

        private void RefreshBottomRight()
        {
            bool showPlot = bottomRightTab == BottomRightTab.Plots;
            plotPaneGo.SetActive(showPlot);
            listPaneGo.SetActive(!showPlot);
            if (showPlot) { RefreshPlotsPane(); return; }

            NativeUiFactory.ClearChildren(bottomRightListContent);
            if (bottomRightTab == BottomRightTab.DataViewer)
            {
                var dfs = RStudioPlotRuntime.Instance.GetDataFrames();
                if (dfs.Count == 0)
                {
                    NativeUiFactory.CreateLabel(bottomRightListContent, "No data.frames loaded. Click 'Sync SQL' above.", 12f, NativeUiFactory.TextMuted);
                    return;
                }
                var selectorRow = NativeUiFactory.CreatePanel(bottomRightListContent, "DfSelector", Color.clear);
                selectorRow.AddComponent<LayoutElement>().preferredHeight = 26f;
                NativeUiFactory.AddHLayout(selectorRow, 4f, 0, false, true);
                for (int i = 0; i < dfs.Count; i++)
                {
                    int idx = i;
                    NativeUiFactory.CreateButton(selectorRow.transform, dfs[i].Name, "View " + dfs[i].Name, () => { selectedDfIndex = idx; RefreshBottomRight(); }, 105f, 24f,
                        selectedDfIndex == idx ? NativeUiFactory.AccentBlue : (Color?)null);
                }

                if (selectedDfIndex >= dfs.Count) selectedDfIndex = 0;
                var df = dfs[selectedDfIndex];
                NativeUiFactory.CreateLabel(bottomRightListContent, string.Join("  |  ", df.Columns), 12f, NativeUiFactory.AccentBlue, FontStyles.Bold);
                foreach (var row in df.Rows.Take(50))
                    NativeUiFactory.CreateLabel(bottomRightListContent, string.Join("  |  ", row), 11f, NativeUiFactory.TextPrimary);
            }
            else
            {
                foreach (var pkg in InstalledPackages)
                    NativeUiFactory.CreateLabel(bottomRightListContent, "• " + pkg, 12f, NativeUiFactory.TextPrimary);
            }
        }

        private void RefreshPlotsPane()
        {
            var plots = RStudioPlotRuntime.Instance.GetPlots();
            if (plots.Count == 0)
            {
                plotTitleLabel.text = "No plots yet — click 'Plot SQL' or call barplot() / sql_plot()";
                plotStatsLabel.text = "";
                plotImage.texture = null;
                return;
            }
            if (selectedPlotIndex < 0 || selectedPlotIndex >= plots.Count)
                selectedPlotIndex = plots.Count - 1;
            var spec = plots[selectedPlotIndex];
            plotTitleLabel.text = string.Format("Plot {0}/{1} — {2} ({3})", selectedPlotIndex + 1, plots.Count, spec.Title, spec.Kind);

            if (renderedPlotId != spec.Id || plotTexture == null)
            {
                RenderPlotTexture(spec, 820, 360);
                renderedPlotId = spec.Id;
            }
            plotImage.texture = plotTexture;

            if (spec.Values.Count > 0)
            {
                plotStatsLabel.text = string.Format(CultureInfo.InvariantCulture,
                    "X: {0}  |  Y: {1}  |  n={2}  min={3:0.##}  mean={4:0.##}  max={5:0.##}",
                    spec.XLabel, spec.YLabel, spec.Values.Count, spec.Values.Min(), spec.Values.Average(), spec.Values.Max());
            }
        }

        private void RunSourceScript()
        {
            int ran = 0;
            foreach (var raw in (sourceInput.text ?? "").Replace("\r\n", "\n").Split('\n'))
            {
                string line = raw.Trim();
                if (string.IsNullOrEmpty(line) || line.StartsWith("#")) continue;
                EvalConsoleCommand(line);
                ran++;
            }
            statusLabel.text = "Executed " + ran + " R source statement(s).";
        }

        private void SyncDataFramesFromSqlite()
        {
            FarmSqliteEngine.Instance.RefreshFromLiveGame(force: true);
            foreach (var tbl in new[] { "crops", "planting_costs", "player_resources", "drones", "world_state", "upgrades", "polyglot_bus" })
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
            statusLabel.text = "Synced live SQLite tables into RStudio data.frames.";
            RefreshAll();
        }

        private void EvalConsoleCommand(string cmd)
        {
            string trimmed = (cmd ?? "").Trim();
            if (string.IsNullOrEmpty(trimmed)) return;
            commandHistory.Add(trimmed);
            historyCursor = commandHistory.Count;
            RStudioPlotRuntime.Instance.LogConsole("> " + trimmed);

            if (trimmed.StartsWith("library(", StringComparison.OrdinalIgnoreCase))
                RStudioPlotRuntime.Instance.LogConsole("Attached package: " + trimmed);
            else if (trimmed.StartsWith("dbListTables", StringComparison.OrdinalIgnoreCase))
                RStudioPlotRuntime.Instance.LogConsole("[1] " + FarmSqlBridge.Instance.ListTablesCsv());
            else if (trimmed.StartsWith("summary(", StringComparison.OrdinalIgnoreCase))
            {
                var res = FarmSqliteEngine.Instance.Execute("SELECT current_yield FROM crops");
                string csv = res.Rows.Count > 0 ? string.Join(",", res.Rows.Select(r => r[0])) : "1,10,2,5,1,2";
                RStudioPlotRuntime.Instance.ComputeSummary(csv);
            }
            else if (trimmed.StartsWith("lm(", StringComparison.OrdinalIgnoreCase))
                RStudioPlotRuntime.Instance.FitLinearModel("1,2,3,4,5", "2,4,5,8,10");
            else if (trimmed.StartsWith("sql_plot(", StringComparison.OrdinalIgnoreCase))
            {
                int q1 = trimmed.IndexOf('"');
                int q2 = q1 >= 0 ? trimmed.IndexOf('"', q1 + 1) : -1;
                int q3 = q2 >= 0 ? trimmed.IndexOf('"', q2 + 1) : -1;
                int q4 = q3 >= 0 ? trimmed.IndexOf('"', q3 + 1) : -1;
                string title = (q1 >= 0 && q2 > q1) ? trimmed.Substring(q1 + 1, q2 - q1 - 1) : "SQL Plot";
                string sql = (q3 >= 0 && q4 > q3) ? trimmed.Substring(q3 + 1, q4 - q3 - 1) : "SELECT id, current_yield FROM crops ORDER BY current_yield DESC";
                int count = FarmSqlBridge.Instance.QueryAndPlotInRStudio(title, sql);
                RStudioPlotRuntime.Instance.LogConsole("Rendered SQL->RStudio plot #" + count + ": " + title);
            }
            else if (trimmed.StartsWith("barplot(", StringComparison.OrdinalIgnoreCase) || trimmed.StartsWith("ggplot(", StringComparison.OrdinalIgnoreCase))
                FarmSqlBridge.Instance.QueryAndPlotInRStudio("Live Crop Yields", "SELECT id, current_yield FROM crops ORDER BY current_yield DESC");
            else if (trimmed.StartsWith("farm_sql(", StringComparison.OrdinalIgnoreCase) || trimmed.StartsWith("dbGetQuery(", StringComparison.OrdinalIgnoreCase))
            {
                int q1 = trimmed.IndexOf('"');
                int q2 = trimmed.LastIndexOf('"');
                string sql = (q1 >= 0 && q2 > q1) ? trimmed.Substring(q1 + 1, q2 - q1 - 1) : "SELECT * FROM planting_costs WHERE crop_id = 'Carrot'";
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
                RStudioPlotRuntime.Instance.LogConsole("Evaluated expression in RStudio Console.");

            RefreshAll();
        }

        private void ExportCurrentPlot()
        {
            var plots = RStudioPlotRuntime.Instance.GetPlots();
            if (plotTexture == null || selectedPlotIndex < 0 || selectedPlotIndex >= plots.Count) return;
            try
            {
                string dir = Path.Combine(Application.persistentDataPath, "RPlots");
                Directory.CreateDirectory(dir);
                string file = Path.Combine(dir, "plot_" + plots[selectedPlotIndex].Id + ".png");
                File.WriteAllBytes(file, plotTexture.EncodeToPNG());
                statusLabel.text = "Exported PNG: " + file;
            }
            catch (Exception ex) { statusLabel.text = "Export failed: " + ex.Message; }
        }

        private void RenderPlotTexture(RPlotSpec spec, int width, int height)
        {
            if (plotTexture != null) Object.Destroy(plotTexture);
            plotTexture = new Texture2D(width, height, TextureFormat.RGBA32, false);

            var bg = new Color32(18, 22, 30, 255);
            var grid = new Color32(42, 54, 70, 255);
            var axis = new Color32(148, 163, 184, 255);
            var accent = new Color32(56, 189, 248, 255);
            var accentAlt = new Color32(249, 115, 22, 255);

            var pixels = new Color32[width * height];
            for (int i = 0; i < pixels.Length; i++) pixels[i] = bg;

            int padL = 52, padR = 22, padB = 36, padT = 22;
            int plotW = width - padL - padR;
            int plotH = height - padB - padT;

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
