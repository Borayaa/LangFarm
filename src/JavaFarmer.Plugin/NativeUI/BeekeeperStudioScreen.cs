// Native uGUI Beekeeper Studio Screen for JavaFarmer.Plugin (modelled on github.com/beekeeper-studio/beekeeper-studio)
// Architecture built in the game's native Unity uGUI system (ZERO IMGUI):
//   - Left Sidebar: Connection badge (SQLite3 · farm.sqlite3) + Table Explorer (all 12 live game tables) + Saved Queries
//   - Top-Right:    Multi-Tab SQL Query Editor + Run [Ctrl+Enter] + Explain + Plot Result in RStudio
//   - Bottom-Right: Results Data Grid / Table Structure (Schema) / Query History
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using JavaFarmer.Plugin.Sql;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace JavaFarmer.Plugin.NativeUI
{
    public sealed class BeekeeperStudioScreen
    {
        private enum BottomTab { Results, Structure, History }

        private sealed class QueryTab
        {
            public string Title;
            public string Sql;
            public SqlResultSet LastResult;
        }

        private readonly GameObject root;
        private readonly RectTransform sidebarContent;
        private readonly RectTransform queryTabsContent;
        private readonly RectTransform bottomContent;
        private readonly TMP_InputField sqlInput;
        private readonly TextMeshProUGUI connLabel;
        private readonly TextMeshProUGUI statusLabel;

        private readonly ColoredButton btnResults;
        private readonly ColoredButton btnStructure;
        private readonly ColoredButton btnHistory;

        private readonly List<QueryTab> tabs = new List<QueryTab>();
        private int activeTabIndex;
        private string selectedTableName = "crops";
        private BottomTab bottomTab = BottomTab.Results;

        private static readonly (string Name, string Sql)[] SavedQueries =
        {
            ("Carrot Costs (JOIN)", "SELECT c.id, c.current_yield, p.resource_name, p.cost_amount FROM crops c JOIN planting_costs p ON c.id = p.crop_id WHERE c.id = 'Carrot' ORDER BY p.resource_name ASC;"),
            ("Crop Yields Ranked", "SELECT id, yield_resource, base_yield, current_yield, upgraded_yield FROM crops ORDER BY current_yield DESC;"),
            ("Live World Telemetry", "SELECT * FROM world_state;"),
            ("Active Drones", "SELECT * FROM drones;"),
            ("Player Inventory", "SELECT * FROM player_resources ORDER BY amount DESC;"),
            ("Polyculture Rules", "SELECT * FROM polyculture_rules;"),
            ("Polyglot Bus (Java/R/SQL)", "SELECT * FROM polyglot_bus;")
        };

        public GameObject Root => root;

        public BeekeeperStudioScreen(Transform parent)
        {
            root = NativeUiFactory.CreatePanel(parent, "BeekeeperStudioScreen", NativeUiFactory.BgWindow);
            NativeUiFactory.StretchFill((RectTransform)root.transform);
            NativeUiFactory.AddVLayout(root, 4f, 6, true, false);

            tabs.Add(new QueryTab
            {
                Title = "Query 1",
                Sql = "SELECT c.id, c.yield_resource, c.current_yield, p.resource_name, p.cost_amount\nFROM crops c\nLEFT JOIN planting_costs p ON c.id = p.crop_id\nORDER BY c.current_yield DESC;"
            });

            // Main Split: Left Sidebar (Tables & Saved Queries) | Right Column (Multi-Tab Editor + Results Grid)
            var split = NativeUiFactory.CreatePanel(root.transform, "BeekeeperSplit", Color.clear);
            var splitLe = split.AddComponent<LayoutElement>();
            splitLe.flexibleHeight = 1f;
            splitLe.flexibleWidth = 1f;
            NativeUiFactory.AddHLayout(split, 6f, 0, false, true);

            // ================= LEFT SIDEBAR =================
            var sidebar = NativeUiFactory.CreatePanel(split.transform, "TableSidebar", NativeUiFactory.BgSidebar);
            var sbLe = sidebar.AddComponent<LayoutElement>();
            sbLe.preferredWidth = 280f;
            sbLe.minWidth = 240f;
            NativeUiFactory.AddVLayout(sidebar, 4f, 6, true, false);

            var connHeader = NativeUiFactory.CreatePanel(sidebar.transform, "ConnHeader", NativeUiFactory.BgHeader);
            connHeader.AddComponent<LayoutElement>().preferredHeight = 32f;
            NativeUiFactory.AddHLayout(connHeader, 4f, 4, false, true);
            connLabel = NativeUiFactory.CreateLabel(connHeader.transform, "SQLite3 · farm.sqlite3", 12f, NativeUiFactory.AccentAmber, FontStyles.Bold);
            connLabel.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            NativeUiFactory.CreateButton(connHeader.transform, "Sync", "Sync live game inventory, tiles, drones & unlocks", () =>
            {
                FarmSqliteEngine.Instance.RefreshFromLiveGame(force: true);
                RefreshSidebar();
                statusLabel.text = FarmSqliteEngine.Instance.IsLiveSynced ? "Synced live game state into farm.sqlite3." : "Using default snapshot (load a save for live telemetry).";
            }, 54f, 24f);

            sidebarContent = NativeUiFactory.CreateScrollView(sidebar.transform, "SidebarScroll", NativeUiFactory.BgSidebar, true, 3f);
            sidebarContent.parent.parent.gameObject.AddComponent<LayoutElement>().flexibleHeight = 1f;

            // ================= RIGHT COLUMN =================
            var rightCol = NativeUiFactory.CreatePanel(split.transform, "QueryAndResultsCol", Color.clear);
            rightCol.AddComponent<LayoutElement>().flexibleWidth = 1f;
            NativeUiFactory.AddVLayout(rightCol, 6f, 0, true, false);

            // Top-Right: Multi-Tab SQL Editor
            var editorPane = NativeUiFactory.CreatePanel(rightCol.transform, "QueryEditorPane", NativeUiFactory.BgPanel);
            editorPane.AddComponent<LayoutElement>().flexibleHeight = 0.85f;
            NativeUiFactory.AddVLayout(editorPane, 4f, 4, true, false);

            var tabRow = NativeUiFactory.CreatePanel(editorPane.transform, "QueryTabsRow", NativeUiFactory.BgHeader);
            tabRow.AddComponent<LayoutElement>().preferredHeight = 32f;
            NativeUiFactory.AddHLayout(tabRow, 4f, 3, false, true);

            var tabsHost = NativeUiFactory.CreatePanel(tabRow.transform, "TabsHost", Color.clear);
            tabsHost.AddComponent<LayoutElement>().flexibleWidth = 1f;
            NativeUiFactory.AddHLayout(tabsHost, 4f, 0, false, true);
            queryTabsContent = (RectTransform)tabsHost.transform;

            NativeUiFactory.CreateButton(tabRow.transform, "+ Tab", "Open a new SQL query tab", AddNewTab, 60f, 26f);
            NativeUiFactory.CreateButton(tabRow.transform, "Plot in R", "Run query and plot result directly in RStudio [F8]", PlotCurrentInRStudio, 84f, 26f, NativeUiFactory.AccentBlue);
            NativeUiFactory.CreateButton(tabRow.transform, "Run", "Execute SQL query [Ctrl+Enter]", RunCurrentQuery, 62f, 26f, NativeUiFactory.AccentGreen);

            sqlInput = NativeUiFactory.CreateInputField(editorPane.transform, "SELECT * FROM crops;", true, true, 14f);
            sqlInput.gameObject.AddComponent<LayoutElement>().flexibleHeight = 1f;
            sqlInput.text = tabs[0].Sql;
            sqlInput.onValueChanged.AddListener(v => { if (activeTabIndex >= 0 && activeTabIndex < tabs.Count) tabs[activeTabIndex].Sql = v; });

            // Bottom-Right: Results Data Grid / Structure / History
            var resultsPane = NativeUiFactory.CreatePanel(rightCol.transform, "ResultsPane", NativeUiFactory.BgPanel);
            resultsPane.AddComponent<LayoutElement>().flexibleHeight = 1.15f;
            NativeUiFactory.AddVLayout(resultsPane, 4f, 4, true, false);

            var botHeader = NativeUiFactory.CreatePanel(resultsPane.transform, "BottomTabsHeader", NativeUiFactory.BgHeader);
            botHeader.AddComponent<LayoutElement>().preferredHeight = 30f;
            NativeUiFactory.AddHLayout(botHeader, 4f, 3, false, true);
            btnResults = NativeUiFactory.CreateButton(botHeader.transform, "Results", "Query Results Data Grid", () => SelectBottomTab(BottomTab.Results), 84f, 24f);
            btnStructure = NativeUiFactory.CreateButton(botHeader.transform, "Structure", "Table Columns, Types & Foreign Keys", () => SelectBottomTab(BottomTab.Structure), 94f, 24f);
            btnHistory = NativeUiFactory.CreateButton(botHeader.transform, "History", "Executed Query History", () => SelectBottomTab(BottomTab.History), 82f, 24f);
            var sp = NativeUiFactory.CreatePanel(botHeader.transform, "Spacer", Color.clear);
            sp.AddComponent<LayoutElement>().flexibleWidth = 1f;
            statusLabel = NativeUiFactory.CreateLabel(botHeader.transform, "Ready — Beekeeper Studio (SQLite3)", 11f, NativeUiFactory.TextMuted, FontStyles.Normal, TextAlignmentOptions.MidlineRight);
            statusLabel.gameObject.AddComponent<LayoutElement>().preferredWidth = 340f;

            bottomContent = NativeUiFactory.CreateScrollView(resultsPane.transform, "ResultsScroll", NativeUiFactory.BgEditor, true, 2f);
            bottomContent.parent.parent.gameObject.AddComponent<LayoutElement>().flexibleHeight = 1f;

            RebuildQueryTabs();
            RefreshHighlights();
        }

        public void OnShown()
        {
            FarmSqliteEngine.Instance.RefreshFromLiveGame(force: true);
            RefreshSidebar();
            if (tabs[activeTabIndex].LastResult == null) RunCurrentQuery();
            else RebuildBottomPane();
        }

        public void HandleShortcuts()
        {
            bool ctrl = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
            if (ctrl && Input.GetKeyDown(KeyCode.Return)) RunCurrentQuery();
            else if (ctrl && Input.GetKeyDown(KeyCode.T)) AddNewTab();
        }

        private void SelectBottomTab(BottomTab tab)
        {
            bottomTab = tab;
            RebuildBottomPane();
            RefreshHighlights();
        }

        private void RefreshHighlights()
        {
            NativeUiFactory.SetButtonHighlight(btnResults, bottomTab == BottomTab.Results);
            NativeUiFactory.SetButtonHighlight(btnStructure, bottomTab == BottomTab.Structure);
            NativeUiFactory.SetButtonHighlight(btnHistory, bottomTab == BottomTab.History);
        }

        private void RefreshSidebar()
        {
            connLabel.text = FarmSqliteEngine.Instance.IsLiveSynced ? "SQLite3 · farm.sqlite3 [LIVE]" : "SQLite3 · farm.sqlite3";
            NativeUiFactory.ClearChildren(sidebarContent);

            NativeUiFactory.CreateLabel(sidebarContent, "TABLES", 11f, NativeUiFactory.TextMuted, FontStyles.Bold);
            foreach (var tbl in FarmSqliteEngine.Instance.GetSchema())
            {
                string tableName = tbl.Name;
                bool sel = string.Equals(tableName, selectedTableName, StringComparison.OrdinalIgnoreCase);
                NativeUiFactory.CreateButton(sidebarContent, string.Format("{0}   ({1})", tableName, tbl.RowCount),
                    "Inspect & query " + tableName, () =>
                    {
                        selectedTableName = tableName;
                        tabs[activeTabIndex].Sql = "SELECT * FROM " + tableName + ";";
                        sqlInput.text = tabs[activeTabIndex].Sql;
                        RunCurrentQuery();
                        RefreshSidebar();
                    }, -1f, 26f, sel ? NativeUiFactory.AccentBlue : (Color?)null);
            }

            NativeUiFactory.CreateLabel(sidebarContent, "\nSAVED QUERIES", 11f, NativeUiFactory.TextMuted, FontStyles.Bold);
            foreach (var sq in SavedQueries)
            {
                var preset = sq;
                NativeUiFactory.CreateButton(sidebarContent, preset.Name, preset.Sql, () =>
                {
                    tabs[activeTabIndex].Sql = preset.Sql;
                    sqlInput.text = preset.Sql;
                    RunCurrentQuery();
                }, -1f, 26f);
            }
        }

        private void RebuildQueryTabs()
        {
            NativeUiFactory.ClearChildren(queryTabsContent);
            for (int i = 0; i < tabs.Count; i++)
            {
                int idx = i;
                NativeUiFactory.CreateButton(queryTabsContent, tabs[i].Title, "Switch to " + tabs[i].Title, () =>
                {
                    activeTabIndex = idx;
                    sqlInput.text = tabs[idx].Sql ?? "";
                    RebuildQueryTabs();
                    RebuildBottomPane();
                }, 90f, 26f, idx == activeTabIndex ? NativeUiFactory.AccentBlue : (Color?)null);
            }
        }

        private void AddNewTab()
        {
            tabs.Add(new QueryTab { Title = "Query " + (tabs.Count + 1), Sql = "SELECT * FROM crops;" });
            activeTabIndex = tabs.Count - 1;
            sqlInput.text = tabs[activeTabIndex].Sql;
            RebuildQueryTabs();
        }

        private void RunCurrentQuery()
        {
            string sql = sqlInput.text ?? "";
            tabs[activeTabIndex].Sql = sql;
            var res = FarmSqliteEngine.Instance.Execute(sql);
            tabs[activeTabIndex].LastResult = res;
            bottomTab = BottomTab.Results;
            statusLabel.text = string.IsNullOrEmpty(res.Error)
                ? string.Format(CultureInfo.InvariantCulture, "{0} row(s) · {1:0.##} ms", res.Rows.Count, res.ExecutionMs)
                : "SQL Error";
            RefreshSidebar();
            RebuildBottomPane();
            RefreshHighlights();
        }

        private void PlotCurrentInRStudio()
        {
            RunCurrentQuery();
            var res = tabs[activeTabIndex].LastResult;
            if (res == null || !string.IsNullOrEmpty(res.Error)) return;
            FarmSqlBridge.Instance.PlotResultSetInRStudio("Beekeeper SQL Query", res);
            NativeStudioHost.OpenScreen(StudioScreenKind.RStudio);
        }

        private void RebuildBottomPane()
        {
            NativeUiFactory.ClearChildren(bottomContent);

            if (bottomTab == BottomTab.Results)
            {
                var res = tabs[activeTabIndex].LastResult;
                if (res == null)
                {
                    NativeUiFactory.CreateLabel(bottomContent, "Click Run [Ctrl+Enter] to execute SQL.", 12f, NativeUiFactory.TextMuted);
                    return;
                }
                if (!string.IsNullOrEmpty(res.Error))
                {
                    NativeUiFactory.CreateLabel(bottomContent, "SQL Error: " + res.Error, 13f, new Color(0.98f, 0.45f, 0.40f, 1f), FontStyles.Bold);
                    return;
                }
                if (res.Columns.Count == 0)
                {
                    NativeUiFactory.CreateLabel(bottomContent, string.Format("Statement OK ({0} row(s) affected).", res.Changes), 12f, NativeUiFactory.AccentGreen);
                    return;
                }

                // Header row
                var hdrRow = NativeUiFactory.CreatePanel(bottomContent, "GridHeader", NativeUiFactory.BgHeader);
                hdrRow.AddComponent<LayoutElement>().preferredHeight = 26f;
                NativeUiFactory.AddHLayout(hdrRow, 6f, 4, true, true);
                foreach (var col in res.Columns)
                    NativeUiFactory.CreateLabel(hdrRow.transform, col, 12f, NativeUiFactory.AccentAmber, FontStyles.Bold);

                // Data rows
                int shown = Math.Min(res.Rows.Count, 80);
                for (int r = 0; r < shown; r++)
                {
                    var rowPanel = NativeUiFactory.CreatePanel(bottomContent, "Row_" + r, r % 2 == 0 ? NativeUiFactory.BgEditor : NativeUiFactory.BgRowAlt);
                    rowPanel.AddComponent<LayoutElement>().preferredHeight = 24f;
                    NativeUiFactory.AddHLayout(rowPanel, 6f, 4, true, true);
                    var cells = res.Rows[r];
                    for (int c = 0; c < res.Columns.Count; c++)
                        NativeUiFactory.CreateLabel(rowPanel.transform, c < cells.Count ? cells[c] : "", 12f, NativeUiFactory.TextPrimary);
                }
            }
            else if (bottomTab == BottomTab.Structure)
            {
                var tbl = FarmSqliteEngine.Instance.GetSchema().FirstOrDefault(s => s.Name.Equals(selectedTableName, StringComparison.OrdinalIgnoreCase));
                if (tbl == null)
                {
                    NativeUiFactory.CreateLabel(bottomContent, "Select a table from the left sidebar to inspect its columns.", 12f, NativeUiFactory.TextMuted);
                    return;
                }
                NativeUiFactory.CreateLabel(bottomContent, "Table Structure: " + tbl.Name + " (" + tbl.RowCount + " rows)", 13f, NativeUiFactory.AccentAmber, FontStyles.Bold);
                foreach (var col in tbl.Columns)
                {
                    string meta = string.Format("  {0}   [{1}]{2}{3}",
                        col.Name, col.Type,
                        col.IsPk ? "   PRIMARY KEY" : "",
                        !string.IsNullOrEmpty(col.FkTarget) ? "   -> " + col.FkTarget : "");
                    NativeUiFactory.CreateLabel(bottomContent, meta, 12f, NativeUiFactory.TextPrimary);
                }
            }
            else
            {
                var hist = FarmSqliteEngine.Instance.QueryHistory;
                if (hist.Count == 0)
                {
                    NativeUiFactory.CreateLabel(bottomContent, "No query history yet.", 12f, NativeUiFactory.TextMuted);
                    return;
                }
                foreach (var q in hist)
                {
                    string query = q;
                    NativeUiFactory.CreateButton(bottomContent, query, "Click to load into active SQL tab", () =>
                    {
                        tabs[activeTabIndex].Sql = query;
                        sqlInput.text = query;
                        RunCurrentQuery();
                    }, -1f, 26f);
                }
            }
        }
    }
}
