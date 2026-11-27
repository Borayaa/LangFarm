using System;
using System.Collections.Generic;
using System.IO;
using BepInEx;
using BepInEx.Configuration;
using HarmonyLib;
using JavaFarmer.Plugin.Editor;
using JavaFarmer.Plugin.Extensions;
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

            var editorPresetConfig = Config.Bind(IdeEditorProfile.Section, IdeEditorProfile.PresetKey, IdeEditorProfile.DefaultPresetId,
                "Code editor profile for the F6 IDE Workbench: intellij, vscode, or lazyvim.");
            var autoCloseConfig = Config.Bind(IdeEditorProfile.Section, IdeEditorProfile.AutoCloseKey, true,
                "Automatically insert closing ), }, ], \" and ' in code windows and the IDE Workbench.");
            IdeEditorProfile.Initialize(
                editorPresetConfig.Value, v => editorPresetConfig.Value = v,
                autoCloseConfig.Value, v => autoCloseConfig.Value = v);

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
                    ", Editor: " + IdeEditorProfile.Current.DisplayName + ". All leaderboards & outbound network traffic are disabled.");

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

                // Bind live MainSim.Inst inventory & unlocks snapshot into the SQLite engine
                FarmSqliteEngine.Instance.LiveSnapshotProvider = BuildLiveFarmSnapshot;

                IdeWorkbenchWindow.EnsureCreated();
                D1SqlStudioWindow.EnsureCreated();
                RStudio.RStudioFloatingWindow.EnsureCreated();
                InfoLanguagePicker.EnsureCreated();
                Logger.LogInfo("Floating tools ready: IDE Workbench [F6] (" + IdeEditorProfile.Current.DisplayName +
                    "), Cloudflare D1 SQL Studio [F7], RStudio Workbench [F8], Info Language Picker [F9].");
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
            string[] trackedItems = { "hay", "wood", "carrot", "pumpkin", "cactus", "power", "gold", "water", "fertilizer", "weird_substance", "mastery_token" };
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
                "java_oop_classes", "java_oop_encapsulation", "java_oop_interfaces", "java_oop_inheritance",
                "java_jdbc_sql", "polyglot_java_r_sql", "r_studio_dataframes", "r_studio_plots",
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
            return snap;
        }
    }
}
