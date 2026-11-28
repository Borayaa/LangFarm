// Farm HUD Overlay for JavaFarmer.Plugin:
//  - #16: 3D Farm Tile Highlights rendered directly over the live farm grid using GridManager.CellToLocal(pos),
//         driven by <saveDir>/.javafarmer/tile_highlights.json or polyglot_bus channel 'tile_highlight'.
//  - #17: Collapsible native Unity uGUI RawImage Plot Viewer watching <saveDir>/plots/latest.png so charts
//         saved in RStudio (via farm_save_plot() or ggsave('plots/latest.png')) appear live over the farm.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;
using HarmonyLib;
using JavaFarmer.Plugin.Sql;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace JavaFarmer.Plugin.NativeUI
{
    public sealed class FarmHudOverlay
    {
        private static readonly FieldInfo fMainSimSim = AccessTools.Field(typeof(MainSim), "sim");

        private readonly List<GameObject> highlightMarkers = new List<GameObject>();
        private readonly List<Material> highlightMaterials = new List<Material>();
        private DateTime lastHighlightsMtime = DateTime.MinValue;
        private bool hadHighlightsFile;
        private string lastBusHighlightValue = "";

        private GameObject plotCard;
        private RawImage plotImage;
        private TextMeshProUGUI plotHeaderText;
        private Texture2D plotTexture;
        private DateTime lastPlotMtime = DateTime.MinValue;
        private bool plotHiddenByUser;

        private float nextCheckTime;

        public void ResetForSaveSwitch()
        {
            ClearHighlights();
            lastHighlightsMtime = DateTime.MinValue;
            hadHighlightsFile = false;
            lastBusHighlightValue = "";
            lastPlotMtime = DateTime.MinValue;
            if (plotCard != null) plotCard.SetActive(false);
        }

        public void Dispose()
        {
            ClearHighlights();
            if (plotTexture != null) { Object.Destroy(plotTexture); plotTexture = null; }
            if (plotCard != null) { Object.Destroy(plotCard); plotCard = null; }
        }

        public void Tick(bool studioOpen)
        {
            if (plotCard != null && studioOpen && plotCard.activeSelf)
                plotCard.SetActive(false);

            if (Time.unscaledTime < nextCheckTime) return;
            nextCheckTime = Time.unscaledTime + 0.75f;

            if (!studioOpen)
            {
                PollTileHighlights();
                PollLatestPlot();
            }
        }

        // ------------------------------------------------------------------ #16 3D Tile Highlights

        private void PollTileHighlights()
        {
            try
            {
                string dir = StudioBridgeService.GetBridgeDir();
                string jsonPath = Path.Combine(dir, "tile_highlights.json");

                bool fileExists = File.Exists(jsonPath);
                bool fileChanged = false;
                if (fileExists)
                {
                    DateTime mtime = File.GetLastWriteTimeUtc(jsonPath);
                    if (!hadHighlightsFile || mtime > lastHighlightsMtime)
                    {
                        lastHighlightsMtime = mtime;
                        hadHighlightsFile = true;
                        fileChanged = true;
                    }
                }
                else if (hadHighlightsFile)
                {
                    hadHighlightsFile = false;
                    lastHighlightsMtime = DateTime.MinValue;
                    fileChanged = true;
                }

                string busVal = FarmSqliteEngine.Instance.FetchPolyglot("tile_highlight", "tiles");
                bool busChanged = !string.Equals(busVal, lastBusHighlightValue, StringComparison.Ordinal);

                if (!fileChanged && !busChanged) return;
                lastBusHighlightValue = busVal;

                var specs = new List<(int X, int Y, Color Color)>();

                if (File.Exists(jsonPath))
                {
                    string raw = File.ReadAllText(jsonPath);
                    foreach (Match m in Regex.Matches(raw, @"\{([^{}]+)\}"))
                    {
                        string block = m.Groups[1].Value;
                        var xm = Regex.Match(block, @"""x""\s*:\s*(-?\d+)");
                        var ym = Regex.Match(block, @"""y""\s*:\s*(-?\d+)");
                        if (!xm.Success || !ym.Success) continue;
                        int x = int.Parse(xm.Groups[1].Value, CultureInfo.InvariantCulture);
                        int y = int.Parse(ym.Groups[1].Value, CultureInfo.InvariantCulture);
                        var cm = Regex.Match(block, @"""color""\s*:\s*""([^""]+)""");
                        Color col = ParseHighlightColor(cm.Success ? cm.Groups[1].Value : "#22c55e");
                        specs.Add((x, y, col));
                    }
                }

                // Also parse compact bus format: "2,3:#ffaa00;4,5:#22c55e"
                if (!string.IsNullOrWhiteSpace(busVal))
                {
                    foreach (var tok in busVal.Split(';'))
                    {
                        var pair = tok.Split(':');
                        var coords = pair[0].Split(',');
                        if (coords.Length < 2) continue;
                        if (int.TryParse(coords[0].Trim(), out int x) && int.TryParse(coords[1].Trim(), out int y))
                        {
                            Color col = ParseHighlightColor(pair.Length > 1 ? pair[1].Trim() : "#38bdf8");
                            specs.Add((x, y, col));
                        }
                    }
                }

                RenderHighlights(specs);
            }
            catch { }
        }

        private void RenderHighlights(List<(int X, int Y, Color Color)> specs)
        {
            ClearHighlights();
            if (specs == null || specs.Count == 0) return;

            var ms = MainSim.Inst;
            var sim = ms != null ? fMainSimSim?.GetValue(ms) as Simulation : null;
            var grid = sim?.farm?.grid;
            if (grid == null) return;

            Transform gridParent = null;
            try { gridParent = grid.transform; } catch { }

            var shader = Shader.Find("Sprites/Default") ?? Shader.Find("Unlit/Color") ?? Shader.Find("Standard");

            foreach (var sp in specs)
            {
                try
                {
                    Vector3 localPos = grid.CellToLocal(new Vector2Int(sp.X, sp.Y));
                    var quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
                    quad.name = "JavaFarmer_TileHighlight_" + sp.X + "_" + sp.Y;
                    var collider = quad.GetComponent<Collider>();
                    if (collider != null) Object.Destroy(collider);

                    if (gridParent != null) quad.transform.SetParent(gridParent, false);
                    quad.transform.localPosition = new Vector3(localPos.x, localPos.y + 0.08f, localPos.z);
                    quad.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
                    quad.transform.localScale = new Vector3(0.92f, 0.92f, 1f);

                    var renderer = quad.GetComponent<MeshRenderer>();
                    if (renderer != null && shader != null)
                    {
                        var mat = new Material(shader);
                        Color c = sp.Color;
                        c.a = 0.45f;
                        mat.color = c;
                        renderer.sharedMaterial = mat;
                        highlightMaterials.Add(mat);
                    }
                    highlightMarkers.Add(quad);
                }
                catch { }
            }
        }

        public void ClearHighlights()
        {
            for (int i = 0; i < highlightMarkers.Count; i++)
                if (highlightMarkers[i] != null) Object.Destroy(highlightMarkers[i]);
            highlightMarkers.Clear();

            for (int i = 0; i < highlightMaterials.Count; i++)
                if (highlightMaterials[i] != null) Object.Destroy(highlightMaterials[i]);
            highlightMaterials.Clear();
        }

        private static Color ParseHighlightColor(string hexOrName)
        {
            if (string.IsNullOrWhiteSpace(hexOrName)) return new Color(0.13f, 0.77f, 0.37f, 0.45f);
            string s = hexOrName.Trim();
            if (ColorUtility.TryParseHtmlString(s, out Color parsed)) return parsed;
            switch (s.ToLowerInvariant())
            {
                case "red": return new Color(0.94f, 0.27f, 0.27f, 0.45f);
                case "blue": return new Color(0.22f, 0.74f, 0.97f, 0.45f);
                case "gold": case "yellow": return new Color(0.98f, 0.75f, 0.14f, 0.45f);
                case "purple": return new Color(0.66f, 0.33f, 0.97f, 0.45f);
                default: return new Color(0.13f, 0.77f, 0.37f, 0.45f);
            }
        }

        // ------------------------------------------------------------------ #17 Native uGUI RStudio Plot Viewer HUD

        private void PollLatestPlot()
        {
            try
            {
                string saveDir = StudioWorkspaceSync.GetActiveSaveDirectory();
                string plotPath = Path.Combine(saveDir, "plots", "latest.png");
                if (!File.Exists(plotPath)) return;

                DateTime mtime = File.GetLastWriteTimeUtc(plotPath);
                if (mtime <= lastPlotMtime)
                {
                    if (plotCard != null && !plotHiddenByUser && !plotCard.activeSelf)
                        plotCard.SetActive(true);
                    return;
                }

                lastPlotMtime = mtime;
                plotHiddenByUser = false;
                LoadPlotImage(plotPath);
            }
            catch { }
        }

        public void RefreshPlotNow()
        {
            string plotPath = Path.Combine(StudioWorkspaceSync.GetActiveSaveDirectory(), "plots", "latest.png");
            if (File.Exists(plotPath))
            {
                plotHiddenByUser = false;
                LoadPlotImage(plotPath);
            }
        }

        private void LoadPlotImage(string pngPath)
        {
            try
            {
                byte[] bytes = File.ReadAllBytes(pngPath);
                if (bytes == null || bytes.Length < 16) return;

                EnsurePlotCardBuilt();
                if (plotCard == null || plotImage == null) return;

                if (plotTexture == null)
                    plotTexture = new Texture2D(2, 2, TextureFormat.RGBA32, false);

                if (!ImageConversion.LoadImage(plotTexture, bytes, false)) return;

                plotImage.texture = plotTexture;
                if (plotHeaderText != null)
                    plotHeaderText.text = "RStudio Plot · " + DateTime.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
                plotCard.SetActive(true);
            }
            catch { }
        }

        private void EnsurePlotCardBuilt()
        {
            if (plotCard != null) return;
            var canvas = NativeUiFactory.FindOverlayCanvas();
            if (canvas == null) return;

            plotCard = NativeUiFactory.CreatePanel(canvas.transform, "JavaFarmer_RStudioPlotHud", NativeUiFactory.BgPanel);
            var rt = (RectTransform)plotCard.transform;
            rt.anchorMin = new Vector2(1f, 0f);
            rt.anchorMax = new Vector2(1f, 0f);
            rt.pivot = new Vector2(1f, 0f);
            rt.sizeDelta = new Vector2(360f, 260f);
            rt.anchoredPosition = new Vector2(-16f, 16f);
            NativeUiFactory.AddVLayout(plotCard, 4f, 6, true, false);

            var header = NativeUiFactory.CreatePanel(plotCard.transform, "PlotHeader", NativeUiFactory.BgHeader);
            header.AddComponent<LayoutElement>().preferredHeight = 30f;
            NativeUiFactory.AddHLayout(header, 4f, 4, false, true);

            plotHeaderText = NativeUiFactory.CreateLabel(header.transform, "RStudio Plot", 12f, NativeUiFactory.TextPrimary, FontStyles.Bold);
            plotHeaderText.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

            NativeUiFactory.CreateButton(header.transform, "Reload", "Reload plots/latest.png from RStudio", RefreshPlotNow, 62f, 24f);
            NativeUiFactory.CreateButton(header.transform, "Hide", "Hide plot preview until next RStudio chart", () =>
            {
                plotHiddenByUser = true;
                if (plotCard != null) plotCard.SetActive(false);
            }, 48f, 24f);

            var imgGo = new GameObject("PlotRawImage", typeof(RectTransform), typeof(RawImage), typeof(LayoutElement));
            imgGo.transform.SetParent(plotCard.transform, false);
            plotImage = imgGo.GetComponent<RawImage>();
            plotImage.color = Color.white;
            var le = imgGo.GetComponent<LayoutElement>();
            le.flexibleHeight = 1f;
            le.flexibleWidth = 1f;

            plotCard.SetActive(false);
        }
    }
}
