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
        public const string Version = "0.1.0";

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
                "Automatically insert and backspace-delete matching (), {}, [], \"\" and '' pairs in code windows and the VS Code screen.");
            EditorSettings.Initialize(autoCloseConfig.Value, v => autoCloseConfig.Value = v);

            ExtensionRegistry.Init(Config);

            if (!enabledConfig.Value)
            {
                Logger.LogInfo("JavaFarmer is disabled in the config (General.Enabled = false). Nothing is patched.");
                return;
            }

            try
            {
                string dir = Path.GetDirectoryName(Info.Location) ?? ".";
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

                NativeStudioHost.EnsureCreated();
                InfoLanguagePicker.EnsureCreated();
                Logger.LogInfo("Native Studio HUD ready: ++ VS Code [F6], R RStudio [F8], SQL Beekeeper Studio [F7], Info Language button beside Back [F9].");
            }
            catch (Exception e)
            {
                Logger.LogError("JavaFarmer failed to start: " + e);
                try { harmony?.UnpatchSelf(); } catch { }
            }
        }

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

            // Safely reflect world size, speed, drones, and live tiles from MainSim.Inst if accessible
            try
            {
                int expandLvl = snap.UpgradeLevels.TryGetValue("expand", out var el) ? el : 0;
                snap.WorldSize = expandLvl <= 0 ? 1 : (expandLvl == 1 ? 3 : Math.Min(32, expandLvl + 2));
                int speedLvl = snap.UpgradeLevels.TryGetValue("speed", out var sl) ? sl : 0;
                snap.SpeedFactor = Math.Pow(1.5, Math.Max(0, speedLvl));

                var simObj = ReadMember(ms, "sim") ?? ms;
                var gridObj = ReadMember(simObj, "grid") ?? ReadMember(ms, "grid");
                if (gridObj != null)
                {
                    int w = ReadInt(gridObj, "width", ReadInt(gridObj, "sizeX", ReadInt(gridObj, "Size", 0)));
                    if (w > 0) snap.WorldSize = w;
                }

                // Try reading live drones list
                var dronesObj = ReadMember(simObj, "drones") ?? ReadMember(ms, "drones");
                if (dronesObj is IEnumerable droneEnum)
                {
                    int idx = 0;
                    foreach (var d in droneEnum)
                    {
                        if (d == null) continue;
                        var pos = ReadMember(d, "pos") ?? ReadMember(d, "position");
                        int dx = pos != null ? ReadInt(pos, "x", 0) : ReadInt(d, "x", 0);
                        int dy = pos != null ? ReadInt(pos, "y", 0) : ReadInt(d, "y", 0);
                        string hat = ReadString(d, "hat", ReadString(d, "currentHat", "Straw_Hat"));
                        string prog = ReadString(d, "programName", ReadString(d, "fileName", "main"));
                        snap.Drones.Add((
                            idx++,
                            dx,
                            dy,
                            string.IsNullOrEmpty(hat) ? "Straw_Hat" : hat,
                            string.IsNullOrEmpty(prog) ? "main" : prog,
                            true
                        ));
                    }
                }
            }
            catch { }

            return snap;
        }

        private static object ReadMember(object obj, string name)
        {
            if (obj == null) return null;
            var t = obj.GetType();
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.IgnoreCase;
            var f = t.GetField(name, flags);
            if (f != null) return f.GetValue(obj);
            var p = t.GetProperty(name, flags);
            if (p != null && p.GetIndexParameters().Length == 0) return p.GetValue(obj);
            return null;
        }

        private static int ReadInt(object obj, string name, int fallback)
        {
            var v = ReadMember(obj, name);
            if (v is int i) return i;
            if (v is float fl) return (int)fl;
            if (v is double d) return (int)d;
            return fallback;
        }

        private static string ReadString(object obj, string name, string fallback)
        {
            var v = ReadMember(obj, name);
            return v != null ? v.ToString() : fallback;
        }
    }
}
