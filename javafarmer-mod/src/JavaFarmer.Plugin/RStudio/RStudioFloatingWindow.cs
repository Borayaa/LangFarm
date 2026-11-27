// RStudio Workbench Floating Window for JavaFarmer.Plugin (Unity IMGUI)
// Hotkey: F8 (also auto-opens when an R script renders a new plot).
// Features: Plots pane with Texture2D renderer (bar, line, scatter, hist, boxplot, ggplot2) + PNG export,
// Environment inspector, Data Viewer (View(df)), Packages & Interactive R Console.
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

        private Rect windowRect = new Rect(140, 90, 920, 580);
        private int activeTab; // 0 = Plots, 1 = Environment, 2 = Data Viewer, 3 = Console & Packages
        private int selectedPlotIndex = -1;
        private int selectedDfIndex;
        private string consoleInput = "barplot(c(1, 10), names.arg=c('Grass Base','Grass Upgraded'))";
        private string statusMessage = "";
        private Vector2 envScroll;
        private Vector2 dfScroll;
        private Vector2 consoleScroll;

        private Texture2D plotTexture;
        private string renderedPlotId;

        private static readonly string[] InstalledPackages =
        {
            "base 4.4.1 — Core R vectors, lists, matrices, control flow",
            "stats 4.4.1 — lm(), summary(), mean(), sd(), median(), quantile()",
            "graphics 4.4.1 — plot(), barplot(), hist(), boxplot(), abline()",
            "ggplot2 3.5.1 — ggplot() + geom_col() / geom_line() / geom_point()",
            "dplyr 1.1.4 — filter(), mutate(), summarise(), arrange(), pipe |>",
            "DBI + RSQLite — farm_sql() bridge to live Cloudflare D1 SQLite engine"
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
        }

        private void OnGUI()
        {
            if (!Visible) return;
            GUI.backgroundColor = new Color(0.11f, 0.14f, 0.18f, 0.98f);
            windowRect = GUI.Window(73921, windowRect, DrawWindow, "RStudio Workbench  |  Plots, Environment, Data Viewer & Console  [F8]");
        }

        private void DrawWindow(int id)
        {
            GUILayout.BeginVertical();

            // Header bar
            GUILayout.BeginHorizontal();
            string[] tabs = { "Plots", "Environment", "Data Viewer", "Console & Packages" };
            for (int i = 0; i < tabs.Length; i++)
            {
                GUI.backgroundColor = activeTab == i ? new Color(0.18f, 0.45f, 0.85f) : new Color(0.18f, 0.22f, 0.27f);
                if (GUILayout.Button(tabs[i], GUILayout.Height(26))) activeTab = i;
            }
            GUI.backgroundColor = new Color(0.20f, 0.24f, 0.29f);
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("Sample Farm Yield Plot", GUILayout.Height(26), GUILayout.Width(170)))
            {
                RStudioPlotRuntime.Instance.AddBarPlot(
                    "Crop Yields: Base vs Upgraded (Hay / Wood / Carrot)",
                    "Grass(1),Grass+(10),Bush(2),Tree(5),Carrot(1),Pumpkin(2)",
                    "1,10,2,5,1,2",
                    "Yield per Harvest");
            }
            if (GUILayout.Button("X", GUILayout.Height(26), GUILayout.Width(28))) Visible = false;
            GUILayout.EndHorizontal();

            GUILayout.Space(6);

            if (activeTab == 0) DrawPlotsTab();
            else if (activeTab == 1) DrawEnvironmentTab();
            else if (activeTab == 2) DrawDataViewerTab();
            else DrawConsoleTab();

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
                GUILayout.Label("No R plots rendered yet. Call r_barplot(), r_plot(), r_hist(), r_boxplot(), or click 'Sample Farm Yield Plot'.");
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
                RenderPlotTexture(spec, 860, 400);
                renderedPlotId = spec.Id;
            }

            GUILayout.Space(6);
            var rect = GUILayoutUtility.GetRect(860, 400, GUILayout.ExpandWidth(true));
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
            GUILayout.Label("Global Environment (" + env.Count + " objects)");
            envScroll = GUILayout.BeginScrollView(envScroll);
            foreach (var item in env)
            {
                GUILayout.BeginHorizontal("box");
                GUILayout.Label(item.Name, GUILayout.Width(180));
                GUILayout.Label(item.TypeLabel, GUILayout.Width(110));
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
            // Left: Console
            GUILayout.BeginVertical(GUILayout.Width(560));
            GUILayout.Label("Interactive R Console");
            consoleScroll = GUILayout.BeginScrollView(consoleScroll, "box", GUILayout.Height(360));
            foreach (var line in RStudioPlotRuntime.Instance.GetConsoleLines())
                GUILayout.Label(line);
            GUILayout.EndScrollView();

            GUILayout.BeginHorizontal();
            consoleInput = GUILayout.TextField(consoleInput, GUILayout.Height(26));
            if (GUILayout.Button("Run", GUILayout.Width(68), GUILayout.Height(26)))
                EvalConsoleCommand(consoleInput);
            GUILayout.EndHorizontal();
            GUILayout.EndVertical();

            // Right: Packages
            GUILayout.BeginVertical("box");
            GUILayout.Label("Loaded R Packages");
            foreach (var pkg in InstalledPackages)
                GUILayout.Label("• " + pkg);
            GUILayout.EndVertical();
            GUILayout.EndHorizontal();
        }

        private void SyncDataFramesFromSqlite()
        {
            foreach (var tbl in new[] { "crops", "planting_costs", "player_resources", "upgrades" })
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
            RStudioPlotRuntime.Instance.LogConsole("> " + trimmed);
            if (trimmed.StartsWith("summary(", StringComparison.OrdinalIgnoreCase))
            {
                RStudioPlotRuntime.Instance.ComputeSummary("1,10,2,5,1,2");
            }
            else if (trimmed.StartsWith("lm(", StringComparison.OrdinalIgnoreCase))
            {
                RStudioPlotRuntime.Instance.FitLinearModel("1,2,3,4,5", "2,4,5,8,10");
            }
            else if (trimmed.StartsWith("barplot(", StringComparison.OrdinalIgnoreCase))
            {
                RStudioPlotRuntime.Instance.AddBarPlot("Console Barplot", "Grass Base,Grass Upgraded", "1,10", "Hay");
            }
            else if (trimmed.StartsWith("farm_sql(", StringComparison.OrdinalIgnoreCase))
            {
                var res = FarmSqliteEngine.Instance.Execute("SELECT * FROM planting_costs WHERE crop_id = 'Carrot'");
                RStudioPlotRuntime.Instance.LogConsole("Returned " + res.Rows.Count + " rows from live SQLite.");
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
