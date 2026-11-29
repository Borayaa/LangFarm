// Workspace & Executable Sync for Real External VS Code, RStudio, and Beekeeper Studio
// 1. Syncs the active game save folder (<persistentDataPath>/Saves/<activeSave>) with:
//    - Real binary SQLite 3 database (farm.sqlite) containing all 19 live farm tables
//    - .vscode/extensions.json + .vscode/settings.json covering ALL 10 mod languages
//    - <saveName>.Rproj + .Rprofile pre-connected to farm.sqlite for real RStudio
//    - farm_queries.sql starter queries for real Beekeeper Studio
// 2. Auto-discovers portable studio bundles (<pluginDir>/studios/) and installed Windows executables.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using JavaFarmer.Plugin.Sql;
using UnityEngine;

namespace JavaFarmer.Plugin.NativeUI
{
    public static class StudioWorkspaceSync
    {
        public static string PluginDir { get; set; } = ".";
        public static string ConfiguredVsCodePath { get; set; } = "";
        public static string ConfiguredRStudioPath { get; set; } = "";
        public static string ConfiguredBeekeeperPath { get; set; } = "";
        public static bool CloseStudiosOnExit { get; set; } = true;
        public static float AutoSyncSeconds { get; set; } = 5.0f;
        public static Action<StudioEmbedMode> SaveEmbedMode;
        public static Action<float> SaveAutoSyncSeconds;

        /// <summary>Official VS Code extensions for every programming language supported by JavaFarmer.</summary>
        public static readonly string[] AllVsCodeExtensions =
        {
            "ms-python.python",
            "ms-python.vscode-pylance",
            "vscjava.vscode-java-pack",
            "redhat.java",
            "REditorSupport.r",
            "REditorSupport.r-syntax",
            "alexcvzz.vscode-sqlite",
            "mtxr.sqltools",
            "mtxr.sqltools-driver-sqlite",
            "ms-vscode.cpptools",
            "ms-dotnettools.csharp",
            "rust-lang.rust-analyzer",
            "ziglang.vscode-zig",
            "dbaeumer.vscode-eslint"
        };

        public static string GetActiveSaveName()
        {
            try
            {
                string s = OptionHolder.GetString("activeSave", "Save0");
                return string.IsNullOrWhiteSpace(s) ? "Save0" : s;
            }
            catch
            {
                return "Save0";
            }
        }

        public static string GetActiveSaveDirectory()
        {
            string saveName = GetActiveSaveName();
            string path = Path.Combine(Application.persistentDataPath, "Saves", saveName);
            try
            {
                if (!Directory.Exists(path))
                    Directory.CreateDirectory(path);
            }
            catch { }
            return path;
        }

        public static string GetSqlitePath() => Path.Combine(GetActiveSaveDirectory(), "farm.sqlite");
        public static string GetRProjPath() => Path.Combine(GetActiveSaveDirectory(), GetActiveSaveName() + ".Rproj");
        public static string GetSetupScriptPath() => Path.Combine(PluginDir ?? ".", "setup-studios.ps1");

        public static string GetVsCodeUserDataDir()
        {
            string dir = Path.Combine(PluginDir ?? ".", "studios", "vscode-data");
            try { Directory.CreateDirectory(dir); } catch { }
            return dir;
        }

        public static string GetRStudioDataDir()
        {
            string dir = Path.Combine(PluginDir ?? ".", "studios", "rstudio-data");
            try { Directory.CreateDirectory(dir); } catch { }
            return dir;
        }

        public static string GetBeekeeperDataDir()
        {
            string dir = Path.Combine(PluginDir ?? ".", "studios", "beekeeper-data");
            try { Directory.CreateDirectory(dir); } catch { }
            return dir;
        }

        public static bool IsBundledInExe(StudioScreenKind kind)
        {
            string exe = FindExecutable(kind);
            if (string.IsNullOrEmpty(exe)) return false;
            string studiosRoot = Path.Combine(PluginDir ?? ".", "studios");
            try
            {
                string fullExe = Path.GetFullPath(exe);
                string fullStudios = Path.GetFullPath(studiosRoot);
                return fullExe.StartsWith(fullStudios, StringComparison.OrdinalIgnoreCase);
            }
            catch { return false; }
        }

        public static string GetVsCodeExtensionsDir()
        {
            // Prefer bundled pre-installed extensions directory if setup-studios.ps1 populated it
            string bundled = Path.Combine(PluginDir ?? ".", "studios", "vscode-extensions");
            try
            {
                if (Directory.Exists(bundled) && Directory.GetDirectories(bundled).Length > 0)
                    return bundled;
            }
            catch { }

            // Otherwise use the player's standard ~/.vscode/extensions so any installed extensions are immediately active
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (!string.IsNullOrEmpty(home))
            {
                string userExt = Path.Combine(home, ".vscode", "extensions");
                if (Directory.Exists(userExt))
                    return userExt;
            }

            try { Directory.CreateDirectory(bundled); } catch { }
            return bundled;
        }

        public static string GetBundledRHomeDir()
        {
            string rRoot = Path.Combine(PluginDir ?? ".", "studios", "r");
            try
            {
                if (Directory.Exists(rRoot))
                {
                    if (HasRExecutable(rRoot))
                        return rRoot;
                    foreach (var sub in Directory.GetDirectories(rRoot))
                    {
                        if (HasRExecutable(sub))
                            return sub;
                    }
                }
            }
            catch { }

            // Fallback: discover system-installed R under C:\Program Files\R\R-x.y.z
            try
            {
                string progFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles) ?? "";
                string sysRRoot = Path.Combine(progFiles, "R");
                if (!string.IsNullOrEmpty(progFiles) && Directory.Exists(sysRRoot))
                {
                    var dirs = Directory.GetDirectories(sysRRoot);
                    Array.Sort(dirs, StringComparer.OrdinalIgnoreCase);
                    for (int i = dirs.Length - 1; i >= 0; i--)
                    {
                        if (HasRExecutable(dirs[i]))
                            return dirs[i];
                    }
                }
            }
            catch { }

            return null;
        }

        private static bool HasRExecutable(string rHome)
        {
            return File.Exists(Path.Combine(rHome, "bin", "x64", "Rterm.exe")) ||
                   File.Exists(Path.Combine(rHome, "bin", "x64", "R.exe")) ||
                   File.Exists(Path.Combine(rHome, "bin", "Rterm.exe")) ||
                   File.Exists(Path.Combine(rHome, "bin", "R.exe"));
        }

        public static string GetBundledRBinDir()
        {
            string rHome = GetBundledRHomeDir();
            if (string.IsNullOrEmpty(rHome)) return null;
            string x64 = Path.Combine(rHome, "bin", "x64");
            if (File.Exists(Path.Combine(x64, "Rterm.exe")) || File.Exists(Path.Combine(x64, "R.exe")))
                return x64;
            string flat = Path.Combine(rHome, "bin");
            if (File.Exists(Path.Combine(flat, "Rterm.exe")) || File.Exists(Path.Combine(flat, "R.exe")))
                return flat;
            return null;
        }

        public static string GetBundledRExePath()
        {
            string binDir = GetBundledRBinDir();
            if (string.IsNullOrEmpty(binDir)) return null;
            string rExe = Path.Combine(binDir, "R.exe");
            if (File.Exists(rExe)) return rExe;
            string rTerm = Path.Combine(binDir, "Rterm.exe");
            return File.Exists(rTerm) ? rTerm : null;
        }

        public static string GetBundledRTermPath()
        {
            string binDir = GetBundledRBinDir();
            if (string.IsNullOrEmpty(binDir)) return null;
            string rTerm = Path.Combine(binDir, "Rterm.exe");
            if (File.Exists(rTerm)) return rTerm;
            string rExe = Path.Combine(binDir, "R.exe");
            return File.Exists(rExe) ? rExe : null;
        }

        public static string GetBundledRscriptPath()
        {
            string rHome = GetBundledRHomeDir();
            if (string.IsNullOrEmpty(rHome)) return null;
            string x64 = Path.Combine(rHome, "bin", "x64", "Rscript.exe");
            if (File.Exists(x64)) return x64;
            string flat = Path.Combine(rHome, "bin", "Rscript.exe");
            return File.Exists(flat) ? flat : null;
        }

        public static string GetBundledRLibraryDir()
        {
            string lib = Path.Combine(PluginDir ?? ".", "studios", "r-library");
            try
            {
                if (Directory.Exists(lib) && Directory.GetDirectories(lib).Length > 0)
                    return lib;
            }
            catch { }
            return null;
        }

        public static bool HasBundledRLanguageServer()
        {
            string lib = GetBundledRLibraryDir();
            if (string.IsNullOrEmpty(lib)) return false;
            return Directory.Exists(Path.Combine(lib, "languageserver"));
        }

        private static int asyncSyncInFlight;

        /// <summary>
        /// Refreshes the live game snapshot on the calling thread, then writes farm.sqlite,
        /// CSV/JSON exports, and workspace configs on a background ThreadPool thread so Unity
        /// never stutters during periodic 5-second syncs.
        /// </summary>
        public static void SyncAllAsync(Action<bool, string> onComplete = null)
        {
            if (Interlocked.CompareExchange(ref asyncSyncInFlight, 1, 0) != 0)
                return;

            string saveDir = GetActiveSaveDirectory();
            string saveName = GetActiveSaveName();
            string sqlitePath = Path.Combine(saveDir, "farm.sqlite");

            // Refresh live Unity MainSim state safely on the main thread before handing off disk I/O
            try { FarmSqliteEngine.Instance.RefreshFromLiveGame(force: true); } catch { }

            ThreadPool.QueueUserWorkItem(_ =>
            {
                bool ok = false;
                string msg = "";
                try
                {
                    ok = SyncAllCore(saveDir, saveName, sqlitePath, allowRetrySleep: true, out msg);
                }
                catch (Exception ex)
                {
                    msg = "Sync failed: " + ex.Message;
                }
                finally
                {
                    Interlocked.Exchange(ref asyncSyncInFlight, 0);
                }
                try { onComplete?.Invoke(ok, msg); } catch { }
            });
        }

        /// <summary>
        /// Exports live farm SQLite binary database (19 tables + custom SQL views) + CSV/JSON exports +
        /// VS Code config/tasks/stubs + RStudio tidyverse project + Beekeeper SQL scripts into the active save folder.
        /// </summary>
        public static bool SyncAll(out string statusMessage)
        {
            string saveDir = GetActiveSaveDirectory();
            string saveName = GetActiveSaveName();
            string sqlitePath = Path.Combine(saveDir, "farm.sqlite");
            return SyncAllCore(saveDir, saveName, sqlitePath, allowRetrySleep: false, out statusMessage);
        }

        private static bool SyncAllCore(string saveDir, string saveName, string sqlitePath, bool allowRetrySleep, out string statusMessage)
        {
            try
            {
                LoadCustomSqlViews(saveDir);
                bool ok = SqliteBinaryExporter.Export(FarmSqliteEngine.Instance, sqlitePath, out string sqlErr, allowRetrySleep);
                SaveCustomSqlViews(saveDir);
                SqliteBinaryExporter.ExportCsvAndJson(FarmSqliteEngine.Instance, Path.Combine(saveDir, "exports"));

                EnsureVsCodeWorkspaceFiles(saveDir);
                EnsureLanguageIntelliSenseStubs(saveDir);
                EnsureRStudioWorkspaceFiles(saveDir, saveName);
                EnsureBeekeeperWorkspaceFiles(saveDir);

                statusMessage = ok
                    ? "Synced live farm.sqlite (19 tables), CSV/JSON exports & studio workspace"
                    : "Workspace synced (farm.sqlite warning: " + sqlErr + ")";
                return ok;
            }
            catch (Exception ex)
            {
                statusMessage = "Sync failed: " + ex.Message;
                return false;
            }
        }

        public static void LoadCustomSqlViews(string saveDir)
        {
            try
            {
                string path = Path.Combine(saveDir, ".javafarmer", "custom_sql.json");
                if (!File.Exists(path)) return;
                string raw = File.ReadAllText(path);
                foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(
                    raw, @"""name""\s*:\s*""((?:[^""\\]|\\.)*)""\s*,\s*""sql""\s*:\s*""((?:[^""\\]|\\.)*)"""))
                {
                    string name = m.Groups[1].Value.Replace("\\\"", "\"").Replace("\\\\", "\\");
                    string sql = m.Groups[2].Value.Replace("\\n", "\n").Replace("\\\"", "\"").Replace("\\\\", "\\");
                    FarmSqliteEngine.Instance.RegisterCustomView(name, sql);
                }
            }
            catch { }
        }

        public static void SaveCustomSqlViews(string saveDir)
        {
            try
            {
                var views = FarmSqliteEngine.Instance.GetCustomViews();
                if (views == null || views.Count == 0) return;
                string dir = Path.Combine(saveDir, ".javafarmer");
                Directory.CreateDirectory(dir);
                var sb = new StringBuilder();
                sb.AppendLine("[");
                int i = 0;
                foreach (var kv in views)
                {
                    string escName = kv.Key.Replace("\\", "\\\\").Replace("\"", "\\\"");
                    string escSql = kv.Value.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\r", "").Replace("\n", "\\n");
                    sb.Append("  {\"name\": \"").Append(escName).Append("\", \"sql\": \"").Append(escSql).Append("\"}");
                    sb.AppendLine(++i < views.Count ? "," : "");
                }
                sb.AppendLine("]");
                File.WriteAllText(Path.Combine(dir, "custom_sql.json"), sb.ToString(), new UTF8Encoding(false));
            }
            catch { }
        }

        public static void SavePerSaveStudioState(string saveDir, StudioScreenKind lastScreen, StudioEmbedMode mode)
        {
            try
            {
                string path = Path.Combine(saveDir, ".javafarmer-studio.json");
                string json = "{\n  \"lastScreen\": \"" + lastScreen + "\",\n  \"embedMode\": \"" + mode + "\"\n}\n";
                File.WriteAllText(path, json, new UTF8Encoding(false));
            }
            catch { }
        }

        public static bool TryLoadPerSaveStudioState(string saveDir, out StudioEmbedMode mode)
        {
            mode = StudioEmbedMode.DockedOverlay;
            try
            {
                string path = Path.Combine(saveDir, ".javafarmer-studio.json");
                if (!File.Exists(path)) return false;
                string raw = File.ReadAllText(path);
                if (raw.IndexOf("\"NativeChild\"", StringComparison.OrdinalIgnoreCase) >= 0) mode = StudioEmbedMode.NativeChild;
                else if (raw.IndexOf("\"PopOut\"", StringComparison.OrdinalIgnoreCase) >= 0) mode = StudioEmbedMode.PopOut;
                else mode = StudioEmbedMode.DockedOverlay;
                return true;
            }
            catch { return false; }
        }

        /// <summary>
        /// Ensures portable VS Code's User/settings.json disables session restoration, welcome tabs,
        /// workspace trust modals, extension auto-updates, and configures the bundled R runtime so
        /// the R extension never fails with an empty R path or missing languageserver.
        /// </summary>
        public static void EnsureVsCodeUserSettings(string userDataDir)
        {
            if (string.IsNullOrWhiteSpace(userDataDir)) return;
            try
            {
                string userDir = Path.Combine(userDataDir, "User");
                Directory.CreateDirectory(userDir);
                string settingsPath = Path.Combine(userDir, "settings.json");
                string existing = File.Exists(settingsPath) ? File.ReadAllText(settingsPath) : "";
                string rExe = GetBundledRExePath();
                bool enableRLsp = !string.IsNullOrEmpty(rExe) && HasBundledRLanguageServer();
                string merged = MergeVsCodeUserSettingsJson(existing, rExe, enableRLsp);
                if (!string.Equals(existing, merged, StringComparison.Ordinal))
                    File.WriteAllText(settingsPath, merged, new UTF8Encoding(false));
            }
            catch { }
        }

        public static string MergeVsCodeUserSettingsJson(string existingJson)
        {
            return MergeVsCodeUserSettingsJson(existingJson, rExePath: null, enableRLsp: false);
        }

        public static string MergeVsCodeUserSettingsJson(string existingJson, string rExePath, bool enableRLsp)
        {
            var required = new List<(string Key, string ValueLiteral, bool ForceUpdate)>
            {
                ("window.restoreWindows", "\"none\"", false),
                ("window.newWindowDimensions", "\"default\"", false),
                ("workbench.startupEditor", "\"none\"", false),
                ("window.confirmBeforeClose", "\"never\"", false),
                ("window.titleBarStyle", "\"custom\"", false),
                ("security.workspace.trust.enabled", "false", false),
                ("telemetry.telemetryLevel", "\"off\"", false),
                ("update.mode", "\"none\"", false),
                ("extensions.autoCheckUpdates", "false", false),
                ("extensions.autoUpdate", "false", false),
                ("r.lsp.enabled", enableRLsp ? "true" : "false", true),
                ("r.lsp.diagnostics", enableRLsp ? "true" : "false", true),
            };

            if (!string.IsNullOrWhiteSpace(rExePath))
            {
                string escaped = "\"" + rExePath.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
                required.Add(("r.rpath.windows", escaped, true));
                required.Add(("r.rterm.windows", escaped, true));
            }

            string trimmed = (existingJson ?? "").Trim();
            if (string.IsNullOrEmpty(trimmed) || trimmed == "{}" || !trimmed.StartsWith("{") || !trimmed.EndsWith("}"))
            {
                var sb = new StringBuilder();
                sb.AppendLine("{");
                for (int i = 0; i < required.Count; i++)
                {
                    sb.Append("  \"").Append(required[i].Key).Append("\": ").Append(required[i].ValueLiteral);
                    sb.AppendLine(i + 1 < required.Count ? "," : "");
                }
                sb.AppendLine("}");
                return sb.ToString();
            }

            string body = trimmed.Substring(1, trimmed.Length - 2).TrimEnd();
            bool changed = false;
            var toAppend = new List<string>();
            foreach (var item in required)
            {
                string keyPattern = "\"" + System.Text.RegularExpressions.Regex.Escape(item.Key) + "\"\\s*:\\s*(?:\"[^\"]*\"|true|false|-?\\d+(?:\\.\\d+)?)";
                var m = System.Text.RegularExpressions.Regex.Match(body, keyPattern, System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                if (!m.Success)
                {
                    toAppend.Add("  \"" + item.Key + "\": " + item.ValueLiteral);
                    changed = true;
                }
                else if (item.ForceUpdate)
                {
                    string replacement = "\"" + item.Key + "\": " + item.ValueLiteral;
                    if (!string.Equals(m.Value, replacement, StringComparison.Ordinal))
                    {
                        body = body.Substring(0, m.Index) + replacement + body.Substring(m.Index + m.Length);
                        changed = true;
                    }
                }
            }

            if (!changed) return existingJson;

            var merged = new StringBuilder();
            merged.AppendLine("{");
            if (!string.IsNullOrWhiteSpace(body))
            {
                merged.Append(body);
                if (toAppend.Count > 0 && !body.TrimEnd().EndsWith(",")) merged.Append(',');
                merged.AppendLine();
            }
            for (int i = 0; i < toAppend.Count; i++)
            {
                merged.Append(toAppend[i]);
                merged.AppendLine(i + 1 < toAppend.Count ? "," : "");
            }
            merged.AppendLine("}");
            return merged.ToString();
        }

        /// <summary>
        /// Strips Application-scope VS Code settings from workspace .vscode/settings.json so VS Code
        /// never displays "Unable to write extensions.autoUpdate to Workspace Settings".
        /// </summary>
        public static string StripApplicationScopeSettingsFromWorkspaceJson(string json)
        {
            if (string.IsNullOrWhiteSpace(json)) return json;
            string[] appScopeKeys =
            {
                "telemetry.telemetryLevel",
                "update.mode",
                "extensions.autoCheckUpdates",
                "extensions.autoUpdate",
                "window.titleBarStyle"
            };
            string result = json;
            foreach (var key in appScopeKeys)
            {
                string pattern = @"(?m)^[ \t]*""" + System.Text.RegularExpressions.Regex.Escape(key) + @"""\s*:\s*(?:""[^""]*""|true|false),?[ \t]*\r?\n?";
                result = System.Text.RegularExpressions.Regex.Replace(result, pattern, "");
            }
            return result;
        }

        private static void EnsureVsCodeWorkspaceFiles(string saveDir)
        {
            EnsureVsCodeUserSettings(GetVsCodeUserDataDir());

            string vscodeDir = Path.Combine(saveDir, ".vscode");
            Directory.CreateDirectory(vscodeDir);

            // .vscode/extensions.json with ALL 14 official language extensions
            string extFile = Path.Combine(vscodeDir, "extensions.json");
            var sb = new StringBuilder();
            sb.AppendLine("{");
            sb.AppendLine("  \"recommendations\": [");
            for (int i = 0; i < AllVsCodeExtensions.Length; i++)
            {
                sb.Append("    \"").Append(AllVsCodeExtensions[i]).Append('"');
                sb.AppendLine(i + 1 < AllVsCodeExtensions.Length ? "," : "");
            }
            sb.AppendLine("  ]");
            sb.AppendLine("}");
            File.WriteAllText(extFile, sb.ToString(), new UTF8Encoding(false));

            // .vscode/settings.json (strictly Workspace-scope settings only — Application-scope keys live in User/settings.json)
            string settingsFile = Path.Combine(vscodeDir, "settings.json");
            if (!File.Exists(settingsFile))
            {
                const string settingsJson =
@"{
  ""files.autoSave"": ""afterDelay"",
  ""files.autoSaveDelay"": 400,
  ""editor.autoClosingBrackets"": ""always"",
  ""editor.autoClosingQuotes"": ""always"",
  ""editor.autoClosingDelete"": ""always"",
  ""editor.formatOnPaste"": true,
  ""files.exclude"": {
    ""**/*.tmp"": true,
    ""**/*.Rproj.user"": true
  },
  ""files.associations"": {
    ""*.java"": ""java"",
    ""*.r"": ""r"",
    ""*.R"": ""r"",
    ""*.sql"": ""sql"",
    ""*.py"": ""python"",
    ""*.c"": ""c"",
    ""*.cpp"": ""cpp"",
    ""*.cs"": ""csharp"",
    ""*.rs"": ""rust"",
    ""*.zig"": ""zig"",
    ""*.js"": ""javascript""
  }
}
";
                File.WriteAllText(settingsFile, settingsJson, new UTF8Encoding(false));
            }
            else
            {
                try
                {
                    string existing = File.ReadAllText(settingsFile);
                    string cleaned = StripApplicationScopeSettingsFromWorkspaceJson(existing);
                    if (!string.Equals(existing, cleaned, StringComparison.Ordinal))
                        File.WriteAllText(settingsFile, cleaned, new UTF8Encoding(false));
                }
                catch { }
            }

            // .vscode/tasks.json: uses cmd.exe /c so tasks work natively on BOTH Windows AND SteamOS/Proton/Wine
            // (Windows PowerShell is often unavailable under Proton/Wine). Auto-upgrades legacy powershell tasks.
            string tasksFile = Path.Combine(vscodeDir, "tasks.json");
            bool needsTasksWrite = !File.Exists(tasksFile);
            if (!needsTasksWrite)
            {
                try
                {
                    string existingTasks = File.ReadAllText(tasksFile);
                    if (existingTasks.IndexOf("\"JavaFarmer: Run Active File on Drone\"", StringComparison.Ordinal) >= 0 &&
                        existingTasks.IndexOf("\"command\": \"powershell\"", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        needsTasksWrite = true;
                    }
                }
                catch { }
            }
            if (needsTasksWrite)
            {
                File.WriteAllText(tasksFile, BuildVsCodeTasksJson(), new UTF8Encoding(false));
            }
        }

        public static string BuildVsCodeTasksJson()
        {
            return
@"{
  ""version"": ""2.0.0"",
  ""tasks"": [
    {
      ""label"": ""JavaFarmer: Run Active File on Drone"",
      ""type"": ""process"",
      ""command"": ""cmd.exe"",
      ""args"": [""/c"", ""if not exist .javafarmer mkdir .javafarmer && echo {\""action\"":\""run\"",\""file\"":\""${fileBasename}\""} > .javafarmer\\command.json""],
      ""group"": { ""kind"": ""build"", ""isDefault"": true },
      ""presentation"": { ""reveal"": ""silent"" },
      ""problemMatcher"": []
    },
    {
      ""label"": ""JavaFarmer: Stop Farm Drone"",
      ""type"": ""process"",
      ""command"": ""cmd.exe"",
      ""args"": [""/c"", ""if not exist .javafarmer mkdir .javafarmer && echo {\""action\"":\""stop\""} > .javafarmer\\command.json""],
      ""presentation"": { ""reveal"": ""silent"" },
      ""problemMatcher"": []
    },
    {
      ""label"": ""JavaFarmer: Run SQL -> R -> Java Pipeline"",
      ""type"": ""process"",
      ""command"": ""cmd.exe"",
      ""args"": [""/c"", ""if not exist .javafarmer mkdir .javafarmer && echo {\""action\"":\""pipeline\""} > .javafarmer\\command.json""],
      ""presentation"": { ""reveal"": ""silent"" },
      ""problemMatcher"": []
    },
    {
      ""label"": ""JavaFarmer: Sync Live Farm Database"",
      ""type"": ""process"",
      ""command"": ""cmd.exe"",
      ""args"": [""/c"", ""if not exist .javafarmer mkdir .javafarmer && echo {\""action\"":\""sync\""} > .javafarmer\\command.json""],
      ""presentation"": { ""reveal"": ""silent"" },
      ""problemMatcher"": []
    },
    {
      ""label"": ""JavaFarmer: Check Mod Compiler Diagnostics"",
      ""type"": ""process"",
      ""command"": ""cmd.exe"",
      ""args"": [""/c"", ""if exist .javafarmer\\diagnostics.txt type .javafarmer\\diagnostics.txt""],
      ""presentation"": { ""reveal"": ""silent"" },
      ""problemMatcher"": {
        ""owner"": ""javafarmer"",
        ""fileLocation"": [""relative"", ""${workspaceFolder}""],
        ""pattern"": {
          ""regexp"": ""^([^:]+):(\\d+):(\\d+):\\s+(error|warning):\\s+(.*)$"",
          ""file"": 1,
          ""line"": 2,
          ""column"": 3,
          ""severity"": 4,
          ""message"": 5
        }
      }
    }
  ]
}
";
        }

        /// <summary>Generates VS Code IntelliSense stub files for all 10 mod languages inside .javafarmer/stubs/.</summary>
        private static void EnsureLanguageIntelliSenseStubs(string saveDir)
        {
            string stubsDir = Path.Combine(saveDir, ".javafarmer", "stubs");
            Directory.CreateDirectory(stubsDir);

            WriteIfMissing(Path.Combine(stubsDir, "FarmBuiltins.java"),
@"// JavaFarmer VS Code IntelliSense Stubs for Java (never executed by the game)
public final class FarmBuiltins {
    public static final String North = ""North"", East = ""East"", South = ""South"", West = ""West"";
    public static boolean canHarvest() { return false; }
    public static boolean harvest() { return false; }
    public static boolean plant(Object entity) { return false; }
    public static boolean move(String direction) { return false; }
    public static void till() {}
    public static void useItem(Object item) {}
    public static int getPosX() { return 0; }
    public static int getPosY() { return 0; }
    public static int getWorldSize() { return 6; }
    public static double getWater() { return 0.0; }
    public static int numItems(Object item) { return 0; }
    public static Object getEntityType() { return null; }
    public static Object getGroundType() { return null; }
    public static Object measure() { return null; }
    public static Object getCompanion() { return null; }
    public static void clear() {}
    public static void doAFlip() {}
    public static final class FarmDB {
        public static int query(String sql) { return 0; }
        public static String scalar(String sql) { return """"; }
        public static double scalarNumber(String sql) { return 0.0; }
        public static void execute(String sql) {}
    }
    public static final class Polyglot {
        public static void publish(String channel, String key, String value) {}
        public static String fetch(String channel, String key) { return """"; }
        public static double fetchNumber(String channel, String key) { return 0.0; }
    }
}
");

            WriteIfMissing(Path.Combine(stubsDir, "farm_builtins.R"),
@"# JavaFarmer IntelliSense Stubs for R + tidyverse
North <- 'North'; East <- 'East'; South <- 'South'; West <- 'West'
can_harvest <- function() FALSE
harvest <- function() FALSE
plant <- function(entity) FALSE
move <- function(direction) FALSE
till <- function() invisible(NULL)
use_item <- function(item) invisible(NULL)
get_pos_x <- function() 0L
get_pos_y <- function() 0L
get_world_size <- function() 6L
get_water <- function() 0.0
num_items <- function(item) 0L
get_entity_type <- function() NULL
get_ground_type <- function() NULL
get_companion <- function() NULL
measure <- function(direction = NULL) NULL
clear <- function() invisible(NULL)
");

            WriteIfMissing(Path.Combine(stubsDir, "farm_schema.sql"),
@"-- JavaFarmer Live SQLite Schema Reference (19 tables in farm.sqlite)
-- crops, planting_costs, player_resources, farm_tiles (with companion_crop/x/y),
-- upgrades, world_state, drones, grounds, polyculture_rules, hats,
-- sunflowers, pumpkin_patches, maze_grid, dino_state, drone_traffic,
-- resource_history, drone_actions, polyglot_bus, harvest_log
");

            WriteIfMissing(Path.Combine(stubsDir, "farm.d.ts"),
@"// JavaFarmer IntelliSense Declarations for JavaScript / TypeScript
declare const North: string, East: string, South: string, West: string;
declare const Entities: Record<string, string>;
declare const Items: Record<string, string>;
declare const Grounds: Record<string, string>;
declare function canHarvest(): boolean;
declare function harvest(): boolean;
declare function plant(entity: string): boolean;
declare function move(direction: string): boolean;
declare function till(): void;
declare function useItem(item: string): void;
declare function getPosX(): number;
declare function getPosY(): number;
declare function getWorldSize(): number;
declare function getWater(): number;
declare function numItems(item: string): number;
declare function getCompanion(): [string, [number, number]] | null;
");

            WriteIfMissing(Path.Combine(stubsDir, "farm.h"),
@"/* JavaFarmer IntelliSense Header for C */
#ifndef JAVAFARMER_FARM_H
#define JAVAFARMER_FARM_H
#include <stdbool.h>
bool can_harvest(void);
bool harvest(void);
bool plant(int entity);
bool move(int direction);
void till(void);
void use_item(int item);
int get_pos_x(void);
int get_pos_y(void);
int get_world_size(void);
double get_water(void);
int num_items(int item);
#endif
");

            WriteIfMissing(Path.Combine(stubsDir, "farm.hpp"),
@"// JavaFarmer IntelliSense Header for C++
#pragma once
bool can_harvest();
bool harvest();
bool plant(int entity);
bool move(int direction);
void till();
void use_item(int item);
int get_pos_x();
int get_pos_y();
int get_world_size();
double get_water();
int num_items(int item);
");

            WriteIfMissing(Path.Combine(stubsDir, "FarmBuiltins.cs"),
@"// JavaFarmer IntelliSense Stubs for C#
public static class FarmBuiltins {
    public static bool CanHarvest() => false;
    public static bool Harvest() => false;
    public static bool Plant(object entity) => false;
    public static bool Move(object dir) => false;
    public static void Till() {}
    public static void UseItem(object item) {}
    public static int GetPosX() => 0;
    public static int GetPosY() => 0;
    public static int GetWorldSize() => 6;
    public static double GetWater() => 0.0;
    public static int NumItems(object item) => 0;
}
");

            WriteIfMissing(Path.Combine(stubsDir, "farm.rs"),
@"// JavaFarmer IntelliSense Stubs for Rust
pub fn can_harvest() -> bool { false }
pub fn harvest() -> bool { false }
pub fn plant(_entity: &str) -> bool { false }
pub fn move_dir(_direction: &str) -> bool { false }
pub fn till() {}
pub fn use_item(_item: &str) {}
pub fn get_pos_x() -> i32 { 0 }
pub fn get_pos_y() -> i32 { 0 }
pub fn get_world_size() -> i32 { 6 }
pub fn get_water() -> f64 { 0.0 }
pub fn num_items(_item: &str) -> i32 { 0 }
");

            WriteIfMissing(Path.Combine(stubsDir, "farm.zig"),
@"// JavaFarmer IntelliSense Stubs for Zig
pub fn canHarvest() bool { return false; }
pub fn harvest() bool { return false; }
pub fn plant(_: anytype) bool { return false; }
pub fn move(_: anytype) bool { return false; }
pub fn till() void {}
pub fn useItem(_: anytype) void {}
pub fn getPosX() i32 { return 0; }
pub fn getPosY() i32 { return 0; }
pub fn getWorldSize() i32 { return 6; }
pub fn getWater() f64 { return 0.0; }
pub fn numItems(_: anytype) i32 { return 0; }
");
        }

        private static void WriteIfMissing(string path, string content)
        {
            if (!File.Exists(path))
                File.WriteAllText(path, content, new UTF8Encoding(false));
        }

        public static void EnsureRStudioDesktopIni()
        {
            string rBinDir = GetBundledRBinDir();
            if (string.IsNullOrWhiteSpace(rBinDir)) return;

            string forwardBinDir = rBinDir.Replace('\\', '/');
            string content = "[General]\nRBinDir=" + forwardBinDir + "\n";

            try
            {
                string portableIni = Path.Combine(GetRStudioDataDir(), "desktop.ini");
                File.WriteAllText(portableIni, content, new UTF8Encoding(false));
            }
            catch { }

            try
            {
                string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
                if (!string.IsNullOrWhiteSpace(appData))
                {
                    string rsAppDataDir = Path.Combine(appData, "RStudio");
                    Directory.CreateDirectory(rsAppDataDir);
                    File.WriteAllText(Path.Combine(rsAppDataDir, "desktop.ini"), content, new UTF8Encoding(false));
                }
            }
            catch { }
        }

        private static void EnsureRStudioWorkspaceFiles(string saveDir, string saveName)
        {
            EnsureRStudioDesktopIni();

            string rprojPath = Path.Combine(saveDir, saveName + ".Rproj");
            if (!File.Exists(rprojPath))
            {
                const string rproj =
@"Version: 1.0

RestoreWorkspace: No
SaveWorkspace: No
AlwaysSaveHistory: Default

EnableCodeIndexing: Yes
UseSpacesForTab: Yes
NumSpacesForTab: 2
Encoding: UTF-8

AutoAppendNewline: Yes
StripTrailingWhitespace: Yes
";
                File.WriteAllText(rprojPath, rproj, new UTF8Encoding(false));
            }

            string rprofilePath = Path.Combine(saveDir, ".Rprofile");
            if (!File.Exists(rprofilePath))
            {
                const string rprofile =
@"# JavaFarmer Live Farm + Tidyverse Bridge for RStudio Desktop
# Automatically loads tidyverse (dplyr, ggplot2, tidyr, readr, tibble, stringr, purrr, forcats)
# and connects directly to live farm.sqlite exported by The Farmer Was Replaced.

if (requireNamespace('tidyverse', quietly = TRUE)) {
  suppressPackageStartupMessages(library(tidyverse))
}

farm_connect <- function(path = 'farm.sqlite') {
  if (!requireNamespace('DBI', quietly = TRUE) || !requireNamespace('RSQLite', quietly = TRUE)) {
    stop('Install DBI and RSQLite in RStudio: install.packages(c(""tidyverse"", ""DBI"", ""RSQLite""))')
  }
  DBI::dbConnect(RSQLite::SQLite(), path)
}

farm_query <- function(sql, path = 'farm.sqlite') {
  con <- farm_connect(path)
  on.exit(DBI::dbDisconnect(con), add = TRUE)
  res <- DBI::dbGetQuery(con, sql)
  if (requireNamespace('tibble', quietly = TRUE)) tibble::as_tibble(res) else res
}

farm_tables       <- function() farm_query(""SELECT name, type FROM sqlite_master WHERE type IN ('table','view') ORDER BY name"")
farm_tiles        <- function() farm_query('SELECT * FROM farm_tiles')
farm_crops        <- function() farm_query('SELECT * FROM crops')
farm_resources    <- function() farm_query('SELECT * FROM player_resources')
farm_drones       <- function() farm_query('SELECT * FROM drones')
farm_upgrades     <- function() farm_query('SELECT * FROM upgrades')
farm_sunflowers   <- function() farm_query('SELECT * FROM sunflowers ORDER BY petals DESC')
farm_pumpkins     <- function() farm_query('SELECT * FROM pumpkin_patches')
farm_traffic      <- function() farm_query('SELECT * FROM drone_traffic ORDER BY visit_count DESC')
farm_history      <- function() farm_query('SELECT * FROM resource_history')
farm_maze         <- function() farm_query('SELECT * FROM maze_grid')
farm_dino         <- function() farm_query('SELECT * FROM dino_state')
farm_harvest_log  <- function() farm_query('SELECT * FROM harvest_log')

# Send values back to the running game's polyglot_bus table for Java/Python drones to read
farm_send <- function(key, value, channel = 'rstudio') {
  dir.create('.javafarmer', showWarnings = FALSE, recursive = TRUE)
  esc <- function(x) gsub('""', '\\""', gsub('\\\\', '\\\\\\\\', as.character(x)))
  json <- sprintf('[{\""channel\"":\""%s\"",\""key\"":\""%s\"",\""value\"":\""%s\"",\""source\"":\""rstudio\""}]',
                  esc(channel), esc(key), esc(value))
  writeLines(json, '.javafarmer/polyglot_writeback.json')
  invisible(TRUE)
}

# Highlight tiles (data.frame/tibble with x, y columns) directly on the 3D farm grid
farm_highlight <- function(df, color = '#22c55e') {
  dir.create('.javafarmer', showWarnings = FALSE, recursive = TRUE)
  if (nrow(df) == 0) {
    writeLines('[]', '.javafarmer/tile_highlights.json')
    return(invisible(FALSE))
  }
  entries <- sprintf('{\""x\"":%d,\""y\"":%d,\""color\"":\""%s\""}', as.integer(df$x), as.integer(df$y), color)
  writeLines(paste0('[', paste(entries, collapse = ','), ']'), '.javafarmer/tile_highlights.json')
  invisible(TRUE)
}

# Save a ggplot2 chart so it appears immediately in the game's live Farm Plot HUD
farm_save_plot <- function(plot = ggplot2::last_plot(), width = 7, height = 5, dpi = 120) {
  dir.create('plots', showWarnings = FALSE, recursive = TRUE)
  ggplot2::ggsave('plots/latest.png', plot = plot, width = width, height = height, dpi = dpi)
  invisible('plots/latest.png')
}

message('[JavaFarmer] RStudio + tidyverse ready! Try: farm_tiles() |> filter(water_level < 0.5) |> farm_highlight()')
";
                File.WriteAllText(rprofilePath, rprofile, new UTF8Encoding(false));
            }
        }

        private static void EnsureBeekeeperWorkspaceFiles(string saveDir)
        {
            string sqlPath = Path.Combine(saveDir, "farm_queries.sql");
            if (!File.Exists(sqlPath))
            {
                const string starterSql =
@"-- JavaFarmer Live Farm SQLite Queries (open farm.sqlite in Beekeeper Studio)
-- 1. All 19 live farm tables & custom views
SELECT name, type FROM sqlite_master WHERE type IN ('table', 'view') ORDER BY name;

-- 2. Rank tiles per crop using a CTE + ROW_NUMBER() window function
WITH ranked_tiles AS (
  SELECT x, y, crop_id, growth_pct, water_level, companion_crop,
         ROW_NUMBER() OVER (PARTITION BY crop_id ORDER BY growth_pct DESC) AS rn
  FROM farm_tiles
)
SELECT * FROM ranked_tiles WHERE rn <= 5;

-- 3. Sunflowers with 5x petal bonus & Giant Pumpkin patch readiness
SELECT * FROM sunflowers ORDER BY petals DESC;
SELECT * FROM pumpkin_patches ORDER BY total_tiles DESC;

-- 4. Drone traffic hotspots & resource time-series history
SELECT * FROM drone_traffic ORDER BY visit_count DESC LIMIT 10;
SELECT * FROM resource_history ORDER BY id DESC LIMIT 20;
";
                File.WriteAllText(sqlPath, starterSql, new UTF8Encoding(false));
            }
        }

        /// <summary>Finds the real executable for VS Code, RStudio, or Beekeeper Studio.</summary>
        public static string FindExecutable(StudioScreenKind kind)
        {
            string configured = kind == StudioScreenKind.VSCode ? ConfiguredVsCodePath
                : kind == StudioScreenKind.RStudio ? ConfiguredRStudioPath
                : kind == StudioScreenKind.Beekeeper ? ConfiguredBeekeeperPath
                : "";

            if (!string.IsNullOrWhiteSpace(configured) && File.Exists(configured))
                return configured;

            string pluginStudios = Path.Combine(PluginDir ?? ".", "studios");
            string localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData) ?? "";
            string progFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles) ?? "";
            string progFiles86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86) ?? "";
            string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) ?? "";

            var candidates = new List<string>();

            if (kind == StudioScreenKind.VSCode)
            {
                candidates.Add(Path.Combine(pluginStudios, "vscode", "Code.exe"));
                candidates.Add(Path.Combine(pluginStudios, "vscode", "bin", "code.cmd"));
                candidates.Add(Path.Combine(localApp, "Programs", "Microsoft VS Code", "Code.exe"));
                candidates.Add(Path.Combine(progFiles, "Microsoft VS Code", "Code.exe"));
                candidates.Add(Path.Combine(progFiles86, "Microsoft VS Code", "Code.exe"));
                candidates.Add(Path.Combine(userProfile, "scoop", "apps", "vscode", "current", "Code.exe"));
                candidates.Add(Path.Combine(localApp, "Programs", "Microsoft VS Code Insiders", "Code - Insiders.exe"));
                candidates.Add("/usr/bin/code");
                candidates.Add("/usr/share/code/code");
            }
            else if (kind == StudioScreenKind.RStudio)
            {
                candidates.Add(Path.Combine(pluginStudios, "rstudio", "rstudio.exe"));
                candidates.Add(Path.Combine(pluginStudios, "rstudio", "bin", "rstudio.exe"));
                candidates.Add(Path.Combine(progFiles, "RStudio", "rstudio.exe"));
                candidates.Add(Path.Combine(progFiles, "RStudio", "bin", "rstudio.exe"));
                candidates.Add(Path.Combine(localApp, "Programs", "RStudio", "rstudio.exe"));
                candidates.Add(Path.Combine(localApp, "RStudio", "rstudio.exe"));
                candidates.Add(Path.Combine(userProfile, "scoop", "apps", "rstudio", "current", "rstudio.exe"));
                candidates.Add("/usr/bin/rstudio");
                candidates.Add("/usr/lib/rstudio/rstudio");
            }
            else if (kind == StudioScreenKind.Beekeeper)
            {
                candidates.Add(Path.Combine(pluginStudios, "beekeeper", "Beekeeper Studio.exe"));
                candidates.Add(Path.Combine(pluginStudios, "beekeeper", "beekeeper-studio.exe"));
                // Also detect portable versioned Beekeeper_Studio_x.y.z_portable.exe inside studios/beekeeper/
                string bkDir = Path.Combine(pluginStudios, "beekeeper");
                if (Directory.Exists(bkDir))
                {
                    try
                    {
                        foreach (var exe in Directory.GetFiles(bkDir, "*.exe"))
                            candidates.Add(exe);
                    }
                    catch { }
                }
                candidates.Add(Path.Combine(localApp, "Programs", "beekeeper-studio", "Beekeeper Studio.exe"));
                candidates.Add(Path.Combine(localApp, "beekeeper-studio", "Beekeeper Studio.exe"));
                candidates.Add(Path.Combine(progFiles, "Beekeeper Studio", "Beekeeper Studio.exe"));
                candidates.Add(Path.Combine(userProfile, "scoop", "apps", "beekeeper-studio", "current", "Beekeeper Studio.exe"));
                candidates.Add("/usr/bin/beekeeper-studio");
            }

            foreach (var c in candidates)
            {
                if (!string.IsNullOrWhiteSpace(c) && File.Exists(c))
                    return c;
            }

            // Fallback: scan PATH
            string[] pathNames = kind == StudioScreenKind.VSCode ? new[] { "Code.exe", "code" }
                : kind == StudioScreenKind.RStudio ? new[] { "rstudio.exe", "rstudio" }
                : new[] { "Beekeeper Studio.exe", "beekeeper-studio.exe", "beekeeper-studio" };

            string envPath = Environment.GetEnvironmentVariable("PATH") ?? "";
            foreach (var dir in envPath.Split(Path.PathSeparator))
            {
                if (string.IsNullOrWhiteSpace(dir)) continue;
                foreach (var name in pathNames)
                {
                    try
                    {
                        string full = Path.Combine(dir.Trim(), name);
                        if (File.Exists(full)) return full;
                    }
                    catch { }
                }
            }

            return null;
        }

        public static string StudioDisplayName(StudioScreenKind kind)
        {
            switch (kind)
            {
                case StudioScreenKind.VSCode: return "Visual Studio Code";
                case StudioScreenKind.RStudio: return "RStudio Desktop";
                case StudioScreenKind.Beekeeper: return "Beekeeper Studio";
                default: return "Farm";
            }
        }
    }
}
