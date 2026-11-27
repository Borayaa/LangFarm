// Cloudflare D1-Inspired Floating SQLite Studio & Visualizer for The Farmer Was Replaced.
// Toggle with F7 or automatically opens when executing a .sql script window.
// Features: Left table schema sidebar, SQL Console with templates & /tables, Table Browser, and ERD Schema View.
using System;
using System.Collections.Generic;
using UnityEngine;

namespace JavaFarmer.Plugin.Sql
{
    public sealed class D1SqlStudioWindow : MonoBehaviour
    {
        public static D1SqlStudioWindow Instance { get; private set; }
        public bool Visible { get; set; }

        private Rect windowRect = new Rect(60, 70, 880, 560);
        private int activeTab; // 0 = Console, 1 = Tables, 2 = Schema & ERD
        private string selectedTable = "crops";
        private string sqlText =
            "SELECT c.name AS crop, p.resource_name, p.cost_amount, r.amount AS owned\n" +
            "FROM crops c\n" +
            "JOIN planting_costs p ON c.id = p.crop_id\n" +
            "JOIN player_resources r ON p.resource_name = r.resource_name\n" +
            "WHERE c.name = 'Carrot';";

        private Vector2 sidebarScroll;
        private Vector2 resultScroll;
        private Vector2 tableScroll;
        private Vector2 erdScroll;

        private GUIStyle headerStyle;
        private GUIStyle orangeBtnStyle;
        private Texture2D orangeTex;

        public static void EnsureCreated()
        {
            if (Instance != null) return;
            var go = new GameObject("JavaFarmer_D1SqlStudio");
            DontDestroyOnLoad(go);
            Instance = go.AddComponent<D1SqlStudioWindow>();
        }

        private void Awake()
        {
            Instance = this;
            FarmSqliteEngine.Instance.QueryExecuted += _ => Visible = true;
        }

        private void Update()
        {
            if (Input.GetKeyDown(KeyCode.F7))
                Visible = !Visible;
        }

        private void InitStyles()
        {
            if (headerStyle != null) return;
            headerStyle = new GUIStyle(GUI.skin.label) { fontStyle = FontStyle.Bold, fontSize = 13 };
            orangeTex = new Texture2D(1, 1);
            orangeTex.SetPixel(0, 0, new Color(0.965f, 0.510f, 0.122f, 1f)); // Cloudflare D1 Orange #F6821F
            orangeTex.Apply();
            orangeBtnStyle = new GUIStyle(GUI.skin.button)
            {
                fontStyle = FontStyle.Bold,
                normal = { background = orangeTex, textColor = Color.white },
                hover = { background = orangeTex, textColor = Color.white },
            };
        }

        private void OnGUI()
        {
            if (!Visible) return;
            InitStyles();
            windowRect = GUI.Window(718201, windowRect, DrawWindow, "Cloudflare D1 Studio — farm_game.sqlite (F7)");
        }

        private void DrawWindow(int id)
        {
            GUILayout.BeginHorizontal();

            // Left Schema Sidebar
            GUILayout.BeginVertical(GUI.skin.box, GUILayout.Width(190), GUILayout.ExpandHeight(true));
            GUILayout.Label("farm_game.sqlite", headerStyle);
            sidebarScroll = GUILayout.BeginScrollView(sidebarScroll);
            foreach (var tbl in FarmSqliteEngine.Instance.GetSchema())
            {
                if (GUILayout.Button(tbl.Name + " (" + tbl.RowCount + ")", GUILayout.Height(26)))
                {
                    selectedTable = tbl.Name;
                    activeTab = 1;
                }
            }
            GUILayout.EndScrollView();
            GUILayout.EndVertical();

            // Right Main Studio Area
            GUILayout.BeginVertical(GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
            GUILayout.BeginHorizontal();
            activeTab = GUILayout.Toolbar(activeTab, new[] { "Console", "Tables", "Schema & ERD" }, GUILayout.Height(28));
            GUILayout.FlexibleSpace();
            string syncLabel = FarmSqliteEngine.Instance.IsLiveSynced ? "Sync Live [LIVE]" : "Sync Live";
            if (GUILayout.Button(syncLabel, GUILayout.Width(120), GUILayout.Height(28)))
                FarmSqliteEngine.Instance.RefreshFromLiveGame(force: true);
            if (GUILayout.Button("Close", GUILayout.Width(64), GUILayout.Height(28))) Visible = false;
            GUILayout.EndHorizontal();

            GUILayout.Space(6);
            if (activeTab == 0) DrawConsoleTab();
            else if (activeTab == 1) DrawTablesTab();
            else DrawErdTab();

            GUILayout.EndVertical();
            GUILayout.EndHorizontal();

            GUI.DragWindow(new Rect(0, 0, 10000, 26));
        }

        private void DrawConsoleTab()
        {
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Carrot Cost (2 Hay + 2 Wood)"))
            {
                sqlText = "SELECT c.name AS crop, p.resource_name, p.cost_amount, r.amount AS owned\nFROM crops c\nJOIN planting_costs p ON c.id = p.crop_id\nJOIN player_resources r ON p.resource_name = r.resource_name\nWHERE c.name = 'Carrot';";
                FarmSqliteEngine.Instance.Execute(sqlText);
            }
            if (GUILayout.Button("Crop Yields (Grass 1->10)"))
            {
                sqlText = "SELECT name, yield_resource, base_yield, current_yield FROM crops ORDER BY current_yield DESC;";
                FarmSqliteEngine.Instance.Execute(sqlText);
            }
            if (GUILayout.Button("Polyglot Bus"))
            {
                sqlText = "SELECT * FROM polyglot_bus;";
                FarmSqliteEngine.Instance.Execute(sqlText);
            }
            if (GUILayout.Button("/tables"))
            {
                sqlText = "/tables";
                FarmSqliteEngine.Instance.Execute(sqlText);
            }
            GUILayout.EndHorizontal();

            sqlText = GUILayout.TextArea(sqlText, GUILayout.Height(110));

            GUILayout.BeginHorizontal();
            var last = FarmSqliteEngine.Instance.LastResult;
            if (last != null && string.IsNullOrEmpty(last.Error) && last.Rows.Count > 0)
            {
                if (GUILayout.Button("Plot Result in RStudio [F8]", GUILayout.Width(185), GUILayout.Height(30)))
                {
                    RStudio.RStudioFloatingWindow.EnsureCreated();
                    FarmSqlBridge.Instance.PlotResultSetInRStudio("D1 SQL Query Plot", last);
                }
            }
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("Execute Query", orangeBtnStyle, GUILayout.Width(130), GUILayout.Height(30)))
                FarmSqliteEngine.Instance.Execute(sqlText);
            GUILayout.EndHorizontal();

            var res = FarmSqliteEngine.Instance.LastResult;
            resultScroll = GUILayout.BeginScrollView(resultScroll, GUI.skin.box);
            if (res == null)
            {
                GUILayout.Label("Run a query or press Execute Query to inspect live farm data.");
            }
            else if (!string.IsNullOrEmpty(res.Error))
            {
                GUILayout.Label("SQLite Error: " + res.Error);
            }
            else
            {
                GUILayout.Label(res.Rows.Count + " row(s) · " + res.ExecutionMs + " ms", headerStyle);
                DrawGrid(res.Columns, res.Rows);
            }
            GUILayout.EndScrollView();
        }

        private void DrawTablesTab()
        {
            var data = FarmSqliteEngine.Instance.ReadTable(selectedTable);
            GUILayout.Label("Table: " + selectedTable + " (" + data.Rows.Count + " rows)", headerStyle);
            tableScroll = GUILayout.BeginScrollView(tableScroll, GUI.skin.box);
            DrawGrid(data.Columns, data.Rows);
            GUILayout.EndScrollView();
        }

        private void DrawErdTab()
        {
            GUILayout.Label("SQLite Schema & Foreign-Key Relationships", headerStyle);
            erdScroll = GUILayout.BeginScrollView(erdScroll, GUI.skin.box);
            foreach (var tbl in FarmSqliteEngine.Instance.GetSchema())
            {
                GUILayout.BeginVertical(GUI.skin.box);
                GUILayout.Label(tbl.Name + " (" + tbl.RowCount + " rows)", headerStyle);
                foreach (var col in tbl.Columns)
                {
                    string tags = (col.IsPk ? " [PK]" : "") + (col.FkTarget != null ? " [FK -> " + col.FkTarget + "]" : "");
                    GUILayout.Label("  " + col.Name + " : " + col.Type + tags);
                }
                GUILayout.EndVertical();
            }
            GUILayout.EndScrollView();
        }

        private static void DrawGrid(List<string> cols, List<List<string>> rows)
        {
            if (cols == null || cols.Count == 0) return;
            GUILayout.BeginHorizontal();
            foreach (var c in cols) GUILayout.Label(c, GUILayout.Width(118));
            GUILayout.EndHorizontal();

            foreach (var r in rows)
            {
                GUILayout.BeginHorizontal();
                for (int i = 0; i < r.Count; i++) GUILayout.Label(r[i] ?? "NULL", GUILayout.Width(118));
                GUILayout.EndHorizontal();
            }
        }
    }
}
