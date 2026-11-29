using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using BepInEx;
using BepInEx.Configuration;
using HarmonyLib;
using JavaFarmer.Plugin.Editor;
using JavaFarmer.Plugin.Extensions;
using JavaFarmer.Plugin.NativeUI;
using JavaFarmer.Plugin.Sql;

namespace JavaFarmer.Plugin
{
    [BepInPlugin(Guid, Name, Version)]
    [BepInProcess("TheFarmerWasReplaced.exe")]
    public sealed class JavaFarmerPlugin : BaseUnityPlugin
    {
        public const string Guid = "javafarmer.plugin";
        public const string Name = "JavaFarmer";
        public const string Version = "0.2.2";
        public const string BuildStamp = "2026.11.28-vscode-farm-terminal";
        public static string FullVersionLabel => "v" + Version + " (" + BuildStamp + ")";
        public static string InstalledDllTimestamp { get; private set; } = "";

        private ConfigEntry<bool> enabledConfig;
        private ConfigEntry<bool> contentForAllLanguages;
        private Harmony harmony;

        private void Awake()
        {
            Log.InfoSink = s => Logger.LogInfo(s);
            Log.WarnSink = s => Logger.LogWarning(s);
            Log.ErrorSink = s => Logger.LogError(s);

            enabledConfig = Config.Bind("General", "Enabled", true,
                "Enable JavaFarmer (other programming languages, Mods menu). false = the game runs exactly as without the mod (nothing is patched).");
            contentForAllLanguages = Config.Bind("General", "ContentForAllLanguages", true,
                "Use the (English) docs and strings of the programming language for every game language. false = only when the game language is EN.");

            var languageConfig = Config.Bind(ActiveLanguage.Section, ActiveLanguage.Key, ActiveLanguage.DefaultId, ActiveLanguage.ConfigDescription());
            ActiveLanguage.Initialize(languageConfig.Value, id => languageConfig.Value = id);

            var autoCloseConfig = Config.Bind(EditorSettings.Section, EditorSettings.AutoCloseKey, true,
                "Automatically insert and backspace-delete matching (), {}, [], \"\" and '' pairs in code windows.");
            var autoFormatConfig = Config.Bind(EditorSettings.Section, EditorSettings.AutoFormatKey, false,
                "Automatically format .java, .R, and .sql files cleanly whenever the game saves.");
            EditorSettings.Initialize(
                autoCloseConfig.Value, v => autoCloseConfig.Value = v,
                autoFormatConfig.Value, v => autoFormatConfig.Value = v);

            ExtensionRegistry.Init(Config);

            if (!enabledConfig.Value)
            {
                Logger.LogInfo("JavaFarmer is disabled in the config (General.Enabled = false). Nothing is patched.");
                return;
            }

            try
            {
                string dir = Path.GetDirectoryName(Info.Location) ?? ".";
                try
                {
                    if (!string.IsNullOrEmpty(Info.Location) && File.Exists(Info.Location))
                        InstalledDllTimestamp = File.GetLastWriteTime(Info.Location).ToString("yyyy-MM-dd HH:mm");
                }
                catch { }
                GamePatches.Content = new ContentStore(Path.Combine(dir, "content"));
                GamePatches.ContentForAllLanguages = contentForAllLanguages.Value;
                if (!GamePatches.Content.Exists)
                    Logger.LogWarning("content folder not found at " + GamePatches.Content.Root + ": docs and tooltips stay in Python.");

                JavaParseBridge.FormatMessage = s => "<noparse>" + (s ?? "").Replace("</noparse>", "") + "</noparse>";
                JavaParseBridge.Localize = s => Localizer.Localize(s);

                harmony = new Harmony(Guid);
                int n = PatchRegistry.ApplyAll(harmony);
                if (n < 0)
                {
                    Logger.LogError("JavaFarmer could not patch the game (game update?). The game runs unmodified.");
                    return;
                }
                int blockedNet = OfflineNetworkGuard.Apply(harmony);
                Logger.LogInfo("JavaFarmer " + Version + ": " + n + " patches applied, " + blockedNet +
                    " offline/leaderboard guards active. Default language: " + ActiveLanguage.Current?.DisplayName +
                    ". All leaderboards & outbound network traffic are disabled.");

                try
                {
                    ExtensionBootstrap.CurrentLanguage = () => ActiveLanguage.Id;
                    ExtensionBootstrap.RegisterAll(harmony, Path.Combine(dir, "content"));
                }
                catch (Exception e) { Logger.LogError("registering the extensions failed: " + e); }
                Logger.LogInfo("extensions: " + ExtensionRegistry.All.Count + " registered");

                ActiveLanguage.Changed += (from, to) =>
                {
                    Logger.LogInfo("default language changed from " + from + " to " + to);
                    GamePatches.ReloadStrings();
                };
                GamePatches.ReloadStrings();

                // Bind live MainSim.Inst world, drones, inventory & unlocks snapshot into the SQLite engine
                FarmSqliteEngine.Instance.LiveSnapshotProvider = BuildLiveFarmSnapshot;

                // Configure real embedded VS Code (+ all language extensions), RStudio Desktop, and Beekeeper Studio
                StudioWorkspaceSync.PluginDir = dir;
                var vsCodePathCfg = Config.Bind("Studios", "VSCodePath", "",
                    "Optional override path to Code.exe (leave blank to auto-detect bundled portable or installed VS Code).");
                var rStudioPathCfg = Config.Bind("Studios", "RStudioPath", "",
                    "Optional override path to rstudio.exe (leave blank to auto-detect bundled portable or installed RStudio).");
                var beekeeperPathCfg = Config.Bind("Studios", "BeekeeperPath", "",
                    "Optional override path to Beekeeper Studio.exe (leave blank to auto-detect bundled portable or installed Beekeeper Studio).");
                var embedModeCfg = Config.Bind("Studios", "EmbedMode", StudioEmbedMode.DockedOverlay,
                    "How real VS Code, RStudio & Beekeeper Studio attach to the game screen: DockedOverlay (recommended), NativeChild (Win32 SetParent), or PopOut.");
                var closeOnExitCfg = Config.Bind("Studios", "CloseStudiosOnExit", true,
                    "Close embedded VS Code / RStudio / Beekeeper Studio windows automatically when exiting the game.");
                var autoSyncSecCfg = Config.Bind("Studios", "AutoSyncSeconds", 5.0f,
                    "How often farm.sqlite and CSV/JSON exports sync while a studio window is open (0 = manual only).");
                var ramBudgetCfg = Config.Bind("Studios", "RamPreloadBudgetMB", StudioMemoryPreloader.BudgetUnlimitedMB,
                    "RAM budget in MB for pre-loading VS Code, RStudio, R, extensions, and Beekeeper Studio into memory (-1 = Unlimited, 0 = Off, or explicit MB like 8192 / 16384).");

                StudioWorkspaceSync.ConfiguredVsCodePath = vsCodePathCfg.Value ?? "";
                StudioWorkspaceSync.ConfiguredRStudioPath = rStudioPathCfg.Value ?? "";
                StudioWorkspaceSync.ConfiguredBeekeeperPath = beekeeperPathCfg.Value ?? "";
                StudioWorkspaceSync.CloseStudiosOnExit = closeOnExitCfg.Value;
                StudioWorkspaceSync.AutoSyncSeconds = autoSyncSecCfg.Value;
                StudioWorkspaceSync.SaveEmbedMode = mode => embedModeCfg.Value = mode;
                StudioWorkspaceSync.SaveAutoSyncSeconds = sec => autoSyncSecCfg.Value = sec;
                StudioMemoryPreloader.ConfiguredBudgetMB = ramBudgetCfg.Value;
                StudioMemoryPreloader.SaveBudgetMB = mb => ramBudgetCfg.Value = mb;

                NativeStudioHost.EnsureCreated();
                NativeStudioHost.ConfigureEmbedMode(embedModeCfg.Value);
                InfoLanguagePicker.EnsureCreated();
                Logger.LogInfo("Native Studio HUD " + FullVersionLabel + " ready: VS Code, RStudio + tidyverse, Beekeeper Studio logo buttons + OS RAM pre-loader (" + StudioMemoryPreloader.FormatBudgetLabel(ramBudgetCfg.Value) + ").");
            }
            catch (Exception e)
            {
                Logger.LogError("JavaFarmer failed to start: " + e);
                try { harmony?.UnpatchSelf(); } catch { }
            }
        }

        private static readonly FieldInfo fMainSimSim = AccessTools.Field(typeof(MainSim), "sim");
        private static readonly FieldInfo fMainSimLock = AccessTools.Field(typeof(MainSim), "lockSimulation");
        private static readonly FieldInfo fMainSimActiveCode = AccessTools.Field(typeof(MainSim), "activeCodeWindow");
        private static readonly FieldInfo fSunflowerNumber = AccessTools.Field(typeof(Sunflower), "number");
        private static readonly FieldInfo fGrowableCompanionType = AccessTools.Field(typeof(Growable), "companionType");
        private static readonly FieldInfo fGrowableCompanionPos = AccessTools.Field(typeof(Growable), "companionPos");

        private static FarmSnapshot BuildLiveFarmSnapshot()
        {
            var ms = MainSim.Inst;
            if (ms == null) return null;

            var snap = new FarmSnapshot();
            try { snap.SaveName = OptionHolder.GetString("activeSave", "Save0"); } catch { snap.SaveName = "Save0"; }

            string[] trackedItems =
            {
                "hay", "wood", "carrot", "pumpkin", "cactus", "power", "gold",
                "water", "fertilizer", "weird_substance", "bone", "mastery_token"
            };
            foreach (var item in trackedItems)
            {
                try
                {
                    int id = StringIds.GetItemId(item);
                    if (id >= 0) snap.Resources[item] = ms.GetNumItem(id);
                }
                catch { }
            }

            string[] trackedUnlocks =
            {
                "grass", "trees", "carrots", "pumpkins", "cactus", "sunflowers", "expand", "speed", "watering",
                "fertilizer", "mazes", "dinosaurs", "polyculture", "megafarm", "hats",
                "java_oop_classes", "java_oop_encapsulation", "java_oop_interfaces", "java_oop_inheritance",
                "java_oop_streams", "java_jdbc_sql", "polyglot_java_r_sql", "r_studio_dataframes", "r_studio_plots",
                "r_studio_ggplot2", "r_studio_stats_lm", "r_studio_dbi_sql",
                "sql_sqlite_core", "sql_joins_costs", "sql_aggregations", "sql_views_cte", "sql_window_d1_studio"
            };
            foreach (var u in trackedUnlocks)
            {
                try
                {
                    snap.UpgradeLevels[u] = ms.NumUnlocked(u);
                }
                catch { }
            }

            // Read exact live Simulation -> Farm -> GridManager & Drones from MainSim.Inst (verified in game.md)
            try
            {
                int expandLvl = snap.UpgradeLevels.TryGetValue("expand", out var el) ? el : 0;
                snap.WorldSize = expandLvl <= 0 ? 1 : (expandLvl == 1 ? 3 : Math.Min(32, expandLvl + 2));
                int speedLvl = snap.UpgradeLevels.TryGetValue("speed", out var sl) ? sl : 0;
                snap.SpeedFactor = Math.Pow(1.5, Math.Max(0, speedLvl));

                var sim = fMainSimSim?.GetValue(ms) as Simulation;
                if (sim != null)
                {
                    var lockObj = fMainSimLock?.GetValue(ms) ?? sim;
                    var activeCw = fMainSimActiveCode?.GetValue(ms) as CodeWindow;
                    string activeFile = activeCw != null && !string.IsNullOrEmpty(activeCw.fileName) ? activeCw.fileName : "main";

                    lock (lockObj)
                    {
                        snap.SpeedFactor = sim.SpeedFactor > 0.0 ? sim.SpeedFactor : snap.SpeedFactor;
                        bool isRunning = sim.Execution != null;

                        var farm = sim.farm;
                        if (farm != null)
                        {
                            if (farm.grid != null)
                            {
                                var grid = farm.grid;
                                var ws = grid.WorldSize;
                                snap.WorldSize = Math.Max(1, Math.Max(ws.x, ws.y));

                                int maxX = Math.Max(1, ws.x);
                                int maxY = Math.Max(1, ws.y);
                                var water = grid.waterVolume;
                                int waterW = water != null ? water.GetLength(0) : 0;
                                int waterH = water != null ? water.GetLength(1) : 0;

                                var rawSunflowers = new List<(int X, int Y, int Petals)>();
                                var pumpkinMap = new Dictionary<(int X, int Y), bool>();
                                int dinoSegIdx = 0;

                                for (int x = 0; x < maxX; x++)
                                {
                                    for (int y = 0; y < maxY; y++)
                                    {
                                        var pos = new UnityEngine.Vector2Int(x, y);
                                        string groundName = "Grassland";
                                        if (grid.grounds != null && grid.grounds.TryGetValue(pos, out var gObj) && gObj?.objectSO != null)
                                            groundName = ToTitleName(gObj.objectSO.objectName);

                                        string cropName = "None";
                                        int growthPct = 0;
                                        bool isReady = false;
                                        int petals = 0;
                                        string companionCrop = "";
                                        int companionX = -1;
                                        int companionY = -1;

                                        if (grid.entities != null && grid.entities.TryGetValue(pos, out var ent) && ent != null)
                                        {
                                            if (ent.objectSO != null)
                                                cropName = ToTitleName(ent.objectSO.objectName);
                                            isReady = ent.Harvestable;
                                            if (ent is Growable growable)
                                            {
                                                double gp = growable.GrownPercent;
                                                if (double.IsNaN(gp) || double.IsInfinity(gp)) gp = isReady ? 1.0 : 0.0;
                                                growthPct = (int)Math.Round(Math.Max(0.0, Math.Min(1.0, gp)) * 100.0);

                                                if (fGrowableCompanionType != null)
                                                {
                                                    var compSo = fGrowableCompanionType.GetValue(growable) as FarmObjectSO;
                                                    if (compSo != null && !string.IsNullOrEmpty(compSo.objectName))
                                                        companionCrop = ToTitleName(compSo.objectName);
                                                }
                                                if (fGrowableCompanionPos != null && !string.IsNullOrEmpty(companionCrop))
                                                {
                                                    var cpVal = fGrowableCompanionPos.GetValue(growable);
                                                    if (cpVal is UnityEngine.Vector2Int cp)
                                                    {
                                                        companionX = cp.x;
                                                        companionY = cp.y;
                                                    }
                                                }
                                            }
                                            else
                                            {
                                                growthPct = isReady ? 100 : 0;
                                            }

                                            if (ent is Sunflower sf && fSunflowerNumber != null)
                                            {
                                                var pv = fSunflowerNumber.GetValue(sf);
                                                if (pv is int pInt) petals = pInt;
                                                rawSunflowers.Add((x, y, petals));
                                            }
                                            else if (cropName.Equals("Pumpkin", StringComparison.OrdinalIgnoreCase))
                                            {
                                                pumpkinMap[(x, y)] = isReady;
                                            }
                                            else if (cropName.Equals("Hedge", StringComparison.OrdinalIgnoreCase) ||
                                                     cropName.Equals("Treasure", StringComparison.OrdinalIgnoreCase))
                                            {
                                                snap.MazeCells.Add((x, y, cropName.Equals("Treasure", StringComparison.OrdinalIgnoreCase), cropName));
                                            }
                                            else if (cropName.IndexOf("Dinosaur", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                                     cropName.Equals("Apple", StringComparison.OrdinalIgnoreCase))
                                            {
                                                snap.DinoSegments.Add((cropName, x, y, dinoSegIdx++));
                                            }
                                        }

                                        double waterLevel = (x < waterW && y < waterH) ? Math.Round(water[x, y], 3) : 0.0;
                                        snap.Tiles.Add((x, y, groundName, cropName, growthPct, waterLevel, isReady, petals, companionCrop, companionX, companionY));
                                    }
                                }

                                // Compute sunflower rankings & 5x bonus flag (>= 10 sunflowers on farm)
                                if (rawSunflowers.Count > 0)
                                {
                                    int maxPetals = 0;
                                    foreach (var sf in rawSunflowers) if (sf.Petals > maxPetals) maxPetals = sf.Petals;
                                    bool bonusPool = rawSunflowers.Count >= 10;
                                    foreach (var sf in rawSunflowers)
                                    {
                                        bool isMax = sf.Petals == maxPetals && maxPetals > 0;
                                        snap.Sunflowers.Add((sf.X, sf.Y, sf.Petals, maxPetals, isMax, bonusPool && isMax));
                                    }
                                }

                                // Compute contiguous pumpkin patches via 4-neighbor BFS
                                if (pumpkinMap.Count > 0)
                                {
                                    var visited = new HashSet<(int X, int Y)>();
                                    int patchId = 1;
                                    var dirs = new[] { (1, 0), (-1, 0), (0, 1), (0, -1) };
                                    foreach (var start in pumpkinMap.Keys)
                                    {
                                        if (!visited.Add(start)) continue;
                                        var q = new Queue<(int X, int Y)>();
                                        q.Enqueue(start);
                                        int minX = start.X, maxPX = start.X, minY = start.Y, maxPY = start.Y;
                                        int readyCount = 0, totalCount = 0;
                                        while (q.Count > 0)
                                        {
                                            var cur = q.Dequeue();
                                            totalCount++;
                                            if (pumpkinMap[cur]) readyCount++;
                                            if (cur.X < minX) minX = cur.X;
                                            if (cur.X > maxPX) maxPX = cur.X;
                                            if (cur.Y < minY) minY = cur.Y;
                                            if (cur.Y > maxPY) maxPY = cur.Y;
                                            foreach (var d in dirs)
                                            {
                                                var nxt = (cur.X + d.Item1, cur.Y + d.Item2);
                                                if (pumpkinMap.ContainsKey(nxt) && visited.Add(nxt))
                                                    q.Enqueue(nxt);
                                            }
                                        }
                                        int w = maxPX - minX + 1;
                                        int h = maxPY - minY + 1;
                                        bool giantReady = w == h && w >= 2 && totalCount == w * h && readyCount == totalCount;
                                        snap.PumpkinPatches.Add((patchId++, minX, minY, maxPX, maxPY, w, h, readyCount, totalCount, giantReady));
                                    }
                                }
                            }

                            if (farm.drones != null)
                            {
                                foreach (var d in farm.drones)
                                {
                                    if (d == null) continue;
                                    string hatName = d.hat?.hatSO != null ? ToTitleName(d.hat.hatSO.hatName) : "Straw_Hat";
                                    snap.Drones.Add((
                                        d.DroneId,
                                        d.pos.x,
                                        d.pos.y,
                                        string.IsNullOrEmpty(hatName) ? "Straw_Hat" : hatName,
                                        activeFile,
                                        isRunning
                                    ));
                                }
                            }
                        }
                    }
                }
            }
            catch { }

            return snap;
        }

        private static string ToTitleName(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "";
            var parts = raw.Split(new[] { '_', ' ' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < parts.Length; i++)
            {
                string p = parts[i];
                parts[i] = char.ToUpperInvariant(p[0]) + (p.Length > 1 ? p.Substring(1).ToLowerInvariant() : "");
            }
            return string.Join("_", parts);
        }
    }
}
