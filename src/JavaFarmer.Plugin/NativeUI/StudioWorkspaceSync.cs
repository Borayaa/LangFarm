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

        public static string GetBundledPythonDir()
        {
            string pyDir = Path.Combine(PluginDir ?? ".", "studios", "python");
            try
            {
                if (File.Exists(Path.Combine(pyDir, "python.exe")))
                    return pyDir;
            }
            catch { }
            return null;
        }

        public static string GetBundledPythonExePath()
        {
            string pyDir = GetBundledPythonDir();
            return string.IsNullOrEmpty(pyDir) ? null : Path.Combine(pyDir, "python.exe");
        }

        public static string GetBundledUvDir()
        {
            string uvDir = Path.Combine(PluginDir ?? ".", "studios", "uv");
            try
            {
                if (File.Exists(Path.Combine(uvDir, "uv.exe")))
                    return uvDir;
            }
            catch { }
            return null;
        }

        public static string GetBundledUvExePath()
        {
            string uvDir = GetBundledUvDir();
            return string.IsNullOrEmpty(uvDir) ? null : Path.Combine(uvDir, "uv.exe");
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
                LiveFarmBridgeServer.WriteConnectionFile(saveDir);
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
        /// workspace trust modals, extension auto-updates, fixes ConPTY under Wine/Proton, wires the
        /// bundled Python/uv & R runtimes, and silences JDT.LS false positives on implicit game builtins.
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
                string pyExe = GetBundledPythonExePath();
                string merged = MergeVsCodeUserSettingsJson(existing, rExe, enableRLsp, pyExe);
                if (!string.Equals(existing, merged, StringComparison.Ordinal))
                    File.WriteAllText(settingsPath, merged, new UTF8Encoding(false));
            }
            catch { }
        }

        public static string MergeVsCodeUserSettingsJson(string existingJson)
        {
            return MergeVsCodeUserSettingsJson(existingJson, rExePath: null, enableRLsp: false, pythonExePath: null);
        }

        public static string MergeVsCodeUserSettingsJson(string existingJson, string rExePath, bool enableRLsp)
        {
            return MergeVsCodeUserSettingsJson(existingJson, rExePath, enableRLsp, pythonExePath: null);
        }

        public static string MergeVsCodeUserSettingsJson(string existingJson, string rExePath, bool enableRLsp, string pythonExePath)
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
                ("terminal.integrated.windowsUseConptyDll", "true", true),
                ("terminal.integrated.defaultProfile.windows", "\"Command Prompt\"", true),
                ("python.terminal.activateEnvironment", "false", false),
                ("python-envs.defaultEnvManager", "\"ms-python.python:system\"", false),
                ("python-envs.defaultPackageManager", "\"ms-python.python:pip\"", false),
                ("java.errors.incompleteClasspath.severity", "\"ignore\"", true),
                ("java.diagnostic.filter", "[\"**/*.java\"]", true),
                ("java.debug.settings.enableRunDebugCodeLens", "false", true),
                ("java.debug.settings.console", "\"internalConsole\"", true),
                ("debug.openDebug", "\"neverOpen\"", true),
                ("debug.internalConsoleOptions", "\"neverOpen\"", true),
                ("csharp.suppressDotnetInstallWarning", "true", true),
                ("csharp.suppressDotnetRestoreNotification", "true", true),
                ("dotnetAcquisitionExtension.enableTelemetry", "false", true),
                ("dotnetAcquisitionExtension.suppressNotifications", "true", true),
                ("r.lsp.enabled", enableRLsp ? "true" : "false", true),
                ("r.lsp.diagnostics", enableRLsp ? "true" : "false", true),
            };

            if (!string.IsNullOrWhiteSpace(pythonExePath))
            {
                string escapedPy = "\"" + pythonExePath.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
                required.Add(("python.defaultInterpreterPath", escapedPy, true));
            }

            if (!string.IsNullOrWhiteSpace(rExePath))
            {
                string escaped = "\"" + rExePath.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
                required.Add(("r.rpath.windows", escaped, true));
                required.Add(("r.rterm.windows", escaped, true));
            }

            return MergeFlatJsonSettings(existingJson, required);
        }

        /// <summary>
        /// Merges required workspace-level Java & Python LSP settings into .vscode/settings.json
        /// without overwriting user preferences, and strips any legacy Application-scope keys.
        /// </summary>
        public static string MergeVsCodeWorkspaceSettingsJson(string existingJson)
        {
            string cleaned = StripApplicationScopeSettingsFromWorkspaceJson(existingJson ?? "");
            var required = new List<(string Key, string ValueLiteral, bool ForceUpdate)>
            {
                ("files.autoSave", "\"afterDelay\"", false),
                ("files.autoSaveDelay", "400", false),
                ("files.eol", "\"\\n\"", true),
                ("editor.autoClosingBrackets", "\"always\"", false),
                ("editor.autoClosingQuotes", "\"always\"", false),
                ("editor.autoClosingDelete", "\"always\"", false),
                ("editor.formatOnPaste", "true", false),
                ("java.project.sourcePaths", "[\"\", \".javafarmer/stubs\"]", true),
                ("java.completion.favoriteStaticMembers", "[\"JavaFarmerApi.*\", \"FarmBuiltins.*\", \"JavaFarmerApi.Entities.*\", \"JavaFarmerApi.Items.*\", \"JavaFarmerApi.Grounds.*\"]", true),
                ("java.errors.incompleteClasspath.severity", "\"ignore\"", true),
                ("java.diagnostic.filter", "[\"**/*.java\"]", true),
                ("java.debug.settings.enableRunDebugCodeLens", "false", true),
                ("python.analysis.extraPaths", "[\".\", \".javafarmer/stubs\"]", true),
                ("python.analysis.stubPath", "\".javafarmer/stubs\"", true),
                ("python.analysis.diagnosticSeverityOverrides", "{ \"reportUndefinedVariable\": \"none\" }", true),
            };
            return MergeFlatJsonSettings(cleaned, required);
        }

        private static string MergeFlatJsonSettings(string existingJson, List<(string Key, string ValueLiteral, bool ForceUpdate)> required)
        {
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
                string keyPattern = "\"" + System.Text.RegularExpressions.Regex.Escape(item.Key) + "\"\\s*:\\s*(?:\"[^\"]*\"|\\[[^\\]]*\\]|\\{[^\\}]*\\}|true|false|-?\\d+(?:\\.\\d+)?)";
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

        /// <summary>
        /// Materializes the built-in zero-dependency JavaFarmer VS Code extension directly into extensionsDir:
        ///  - Autocomplete, hover docs, signature help, and live diagnostics for all farm languages
        ///  - CodeLens + Editor Title Run/Step/Stop buttons + F5 "javafarmer" debugger
        ///  - Native VS Code Bottom Panel "The Farmer Was Replaced" (resizable/expandable like Terminal)
        ///    streaming the live 3D farm viewport + interactive drone output & SQL terminal
        /// </summary>
        public static void EnsureJavaFarmerVsCodeExtension(string extensionsDir)
        {
            if (string.IsNullOrWhiteSpace(extensionsDir)) return;
            try
            {
                const string version = "0.2.2";
                const string folderName = "javafarmer.javafarmer-lsp-" + version;
                string extFolder = Path.Combine(extensionsDir, folderName);
                Directory.CreateDirectory(extFolder);

                // Clean up older built-in extension version folders so VS Code loads v0.2.2 cleanly
                try
                {
                    foreach (var oldDir in Directory.GetDirectories(extensionsDir, "javafarmer.javafarmer-lsp-*"))
                    {
                        if (!string.Equals(Path.GetFileName(oldDir), folderName, StringComparison.OrdinalIgnoreCase))
                        {
                            try { Directory.Delete(oldDir, true); } catch { }
                        }
                    }
                }
                catch { }

                string pkgPath = Path.Combine(extFolder, "package.json");
                string jsPath = Path.Combine(extFolder, "extension.js");
                string iconPath = Path.Combine(extFolder, "farm-icon.svg");

                string pkgJson = BuildJavaFarmerExtensionPackageJson();
                if (!File.Exists(pkgPath) || !string.Equals(File.ReadAllText(pkgPath), pkgJson, StringComparison.Ordinal))
                    File.WriteAllText(pkgPath, pkgJson, new UTF8Encoding(false));

                string extJs = BuildJavaFarmerExtensionJs();
                if (!File.Exists(jsPath) || !string.Equals(File.ReadAllText(jsPath), extJs, StringComparison.Ordinal))
                    File.WriteAllText(jsPath, extJs, new UTF8Encoding(false));

                const string farmIconSvg =
                    "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"16\" height=\"16\" viewBox=\"0 0 16 16\" fill=\"none\">" +
                    "<rect x=\"2\" y=\"9\" width=\"12\" height=\"5\" rx=\"1\" stroke=\"currentColor\" stroke-width=\"1.4\"/>" +
                    "<path d=\"M8 9V4M8 5.5C6.5 3.5 4.2 3.5 4 5.5C5.6 6 7 6 8 5.5ZM8 4.8C9.5 2.8 11.8 2.8 12 4.8C10.4 5.3 9 5.3 8 4.8Z\" stroke=\"currentColor\" stroke-width=\"1.3\" stroke-linecap=\"round\" stroke-linejoin=\"round\"/>" +
                    "</svg>\n";
                if (!File.Exists(iconPath) || !string.Equals(File.ReadAllText(iconPath), farmIconSvg, StringComparison.Ordinal))
                    File.WriteAllText(iconPath, farmIconSvg, new UTF8Encoding(false));

                // Register or upgrade entry in extensions.json if a manifest exists
                string manifestPath = Path.Combine(extensionsDir, "extensions.json");
                if (File.Exists(manifestPath))
                {
                    string raw = File.ReadAllText(manifestPath);
                    string uriPath = "/" + Path.GetFullPath(extFolder).Replace('\\', '/').TrimStart('/');
                    string escapedUriPath = uriPath.Replace("\\", "\\\\").Replace("\"", "\\\"");
                    if (raw.IndexOf("javafarmer.javafarmer-lsp", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        string upgraded = System.Text.RegularExpressions.Regex.Replace(
                            raw,
                            @"javafarmer\.javafarmer-lsp-[0-9]+\.[0-9]+\.[0-9]+",
                            folderName);
                        upgraded = System.Text.RegularExpressions.Regex.Replace(
                            upgraded,
                            @"(""id""\s*:\s*""javafarmer\.javafarmer-lsp""[^\{\}]*""version""\s*:\s*"")[^""]+("")",
                            "${1}" + version + "${2}");
                        if (!string.Equals(raw, upgraded, StringComparison.Ordinal))
                            File.WriteAllText(manifestPath, upgraded, new UTF8Encoding(false));
                    }
                    else
                    {
                        int closeIdx = raw.LastIndexOf(']');
                        if (closeIdx > 0)
                        {
                            string entry =
                                "  {\n" +
                                "    \"identifier\": { \"id\": \"javafarmer.javafarmer-lsp\" },\n" +
                                "    \"version\": \"" + version + "\",\n" +
                                "    \"location\": { \"$mid\": 1, \"path\": \"" + escapedUriPath + "\", \"scheme\": \"file\" },\n" +
                                "    \"relativeLocation\": \"" + folderName + "\"\n" +
                                "  }\n";
                            string prefix = raw.Substring(0, closeIdx).TrimEnd();
                            string sep = prefix.EndsWith("[") ? "\n" : ",\n";
                            File.WriteAllText(manifestPath, prefix + sep + entry + "]\n", new UTF8Encoding(false));
                        }
                    }
                }
            }
            catch { }
        }

        public static string BuildJavaFarmerExtensionPackageJson()
        {
            return
@"{
  ""name"": ""javafarmer-lsp"",
  ""displayName"": ""The Farmer Was Replaced (JavaFarmer)"",
  ""description"": ""Provides live Farm Terminal panel, Run/Step/Stop execution in The Farmer Was Replaced, Farm API IntelliSense, and live compiler diagnostics."",
  ""version"": ""0.2.2"",
  ""publisher"": ""javafarmer"",
  ""engines"": { ""vscode"": ""^1.80.0"" },
  ""categories"": [""Programming Languages"", ""Debuggers"", ""Linters""],
  ""activationEvents"": [
    ""onStartupFinished"",
    ""onView:javafarmer.farmTerminalView"",
    ""onCommand:javafarmer.runInFarm"",
    ""onCommand:javafarmer.stopFarm"",
    ""onCommand:javafarmer.stepFarm"",
    ""onCommand:javafarmer.openFarmPanel"",
    ""onDebugInitialConfigurations"",
    ""onDebugResolve:javafarmer"",
    ""onDebugResolve:java""
  ],
  ""main"": ""./extension.js"",
  ""contributes"": {
    ""viewsContainers"": {
      ""panel"": [
        {
          ""id"": ""javafarmer-panel"",
          ""title"": ""The Farmer Was Replaced"",
          ""icon"": ""./farm-icon.svg""
        }
      ]
    },
    ""views"": {
      ""javafarmer-panel"": [
        {
          ""type"": ""webview"",
          ""id"": ""javafarmer.farmTerminalView"",
          ""name"": ""The Farmer Was Replaced""
        }
      ]
    },
    ""commands"": [
      {
        ""command"": ""javafarmer.runInFarm"",
        ""title"": ""Run in The Farmer Was Replaced"",
        ""category"": ""JavaFarmer"",
        ""icon"": ""$(play)""
      },
      {
        ""command"": ""javafarmer.stepFarm"",
        ""title"": ""Step in The Farmer Was Replaced"",
        ""category"": ""JavaFarmer"",
        ""icon"": ""$(debug-step-over)""
      },
      {
        ""command"": ""javafarmer.stopFarm"",
        ""title"": ""Stop Farm Drone"",
        ""category"": ""JavaFarmer"",
        ""icon"": ""$(debug-stop)""
      },
      {
        ""command"": ""javafarmer.openFarmPanel"",
        ""title"": ""Open Live Farm Terminal"",
        ""category"": ""JavaFarmer"",
        ""icon"": ""$(terminal)""
      }
    ],
    ""menus"": {
      ""editor/title"": [
        {
          ""command"": ""javafarmer.runInFarm"",
          ""when"": ""editorLangId =~ /^(java|python|r|c|cpp|csharp|rust|zig|javascript|sql)$/"",
          ""group"": ""navigation@1""
        },
        {
          ""command"": ""javafarmer.stepFarm"",
          ""when"": ""editorLangId =~ /^(java|python|r|c|cpp|csharp|rust|zig|javascript)$/"",
          ""group"": ""navigation@2""
        },
        {
          ""command"": ""javafarmer.stopFarm"",
          ""when"": ""editorLangId =~ /^(java|python|r|c|cpp|csharp|rust|zig|javascript)$/"",
          ""group"": ""navigation@3""
        },
        {
          ""command"": ""javafarmer.openFarmPanel"",
          ""group"": ""navigation@4""
        }
      ],
      ""editor/title/run"": [
        {
          ""command"": ""javafarmer.runInFarm"",
          ""when"": ""editorLangId =~ /^(java|python|r|c|cpp|csharp|rust|zig|javascript|sql)$/"",
          ""group"": ""1_run@0""
        },
        {
          ""command"": ""javafarmer.stepFarm"",
          ""when"": ""editorLangId =~ /^(java|python|r|c|cpp|csharp|rust|zig|javascript)$/"",
          ""group"": ""1_run@1""
        },
        {
          ""command"": ""javafarmer.stopFarm"",
          ""when"": ""editorLangId =~ /^(java|python|r|c|cpp|csharp|rust|zig|javascript)$/"",
          ""group"": ""1_run@2""
        }
      ]
    },
    ""keybindings"": [
      {
        ""command"": ""javafarmer.runInFarm"",
        ""key"": ""ctrl+alt+r"",
        ""when"": ""editorTextFocus""
      },
      {
        ""command"": ""javafarmer.stopFarm"",
        ""key"": ""ctrl+alt+s""
      }
    ],
    ""debuggers"": [
      {
        ""type"": ""javafarmer"",
        ""label"": ""The Farmer Was Replaced"",
        ""languages"": [""java"", ""python"", ""r"", ""c"", ""cpp"", ""csharp"", ""rust"", ""zig"", ""javascript""],
        ""configurationAttributes"": {
          ""launch"": {
            ""properties"": {
              ""program"": {
                ""type"": ""string"",
                ""description"": ""Farm script file to run on the drone"",
                ""default"": ""${file}""
              }
            }
          }
        },
        ""initialConfigurations"": [
          {
            ""type"": ""javafarmer"",
            ""request"": ""launch"",
            ""name"": ""Run in The Farmer Was Replaced"",
            ""program"": ""${file}""
          }
        ]
      }
    ]
  }
}
";
        }

        public static string BuildJavaFarmerExtensionJs()
        {
            return
@"const vscode = require('vscode');
const fs = require('fs');
const path = require('path');
const http = require('http');
const crypto = require('crypto');

const BUILTINS = [
  { name: 'harvest', sig: 'harvest() -> boolean', doc: 'Harvests the entity under the drone if ready. Returns true if harvested.' },
  { name: 'canHarvest', alias: 'can_harvest', sig: 'canHarvest() -> boolean', doc: 'Returns true if the crop under the drone is fully grown and ready to harvest.' },
  { name: 'plant', sig: 'plant(entity) -> boolean', doc: 'Plants the given entity (e.g. Entities.Carrot, Entities.Pumpkin, Entities.Bush, Entities.Tree, Entities.Sunflower).' },
  { name: 'move', sig: 'move(direction) -> boolean', doc: 'Moves the drone one tile in the given direction (North, East, South, West).' },
  { name: 'till', sig: 'till() -> void', doc: 'Tills the ground under the drone between Grounds.Grassland and Grounds.Soil.' },
  { name: 'useItem', alias: 'use_item', sig: 'useItem(item, n?) -> boolean', doc: 'Uses an item from inventory (e.g. Items.Water, Items.Fertilizer, Items.Weird_Substance).' },
  { name: 'getGroundType', alias: 'get_ground_type', sig: 'getGroundType() -> Ground', doc: 'Returns the ground type under the drone (Grounds.Grassland or Grounds.Soil).' },
  { name: 'getEntityType', alias: 'get_entity_type', sig: 'getEntityType() -> Entity | null', doc: 'Returns the entity currently on the tile under the drone, or null if empty.' },
  { name: 'getPosX', alias: 'get_pos_x', sig: 'getPosX() -> int', doc: 'Returns the current X coordinate of the drone (0 to getWorldSize() - 1).' },
  { name: 'getPosY', alias: 'get_pos_y', sig: 'getPosY() -> int', doc: 'Returns the current Y coordinate of the drone (0 to getWorldSize() - 1).' },
  { name: 'getWorldSize', alias: 'get_world_size', sig: 'getWorldSize() -> int', doc: 'Returns the current width/height of the square farm grid.' },
  { name: 'getWater', alias: 'get_water', sig: 'getWater() -> double', doc: 'Returns the water level (0.0 to 1.0) of the tile under the drone.' },
  { name: 'numItems', alias: 'num_items', sig: 'numItems(item) -> int', doc: 'Returns how many of the specified Item are currently in your inventory.' },
  { name: 'measure', sig: 'measure(direction?) -> any', doc: 'Measures sunflower petals, cactus height, treasure position, or dinosaur apple position.' },
  { name: 'getCompanion', alias: 'get_companion', sig: 'getCompanion() -> [Entity, [x, y]]', doc: 'Returns the polyculture companion preference (entity and target coordinates) of the plant under the drone.' },
  { name: 'swap', sig: 'swap(direction) -> boolean', doc: 'Swaps the entity under the drone with the adjacent tile in the given direction (used for cactus sorting).' },
  { name: 'clear', sig: 'clear() -> void', doc: 'Resets the farm grid and returns the drone to (0, 0).' },
  { name: 'doAFlip', alias: 'do_a_flip', sig: 'doAFlip() -> void', doc: 'Makes the drone perform a flip animation.' },
  { name: 'petThePiggy', alias: 'pet_the_piggy', sig: 'petThePiggy() -> void', doc: 'Pets the piggy!' },
  { name: 'changeHat', alias: 'change_hat', sig: 'changeHat(hat) -> void', doc: 'Changes the drone hat (e.g. Hats.Straw_Hat, Hats.Dinosaur_Hat).' },
  { name: 'spawnDrone', alias: 'spawn_drone', sig: 'spawnDrone(fn) -> Drone | null', doc: 'Spawns an additional drone running the given function.' },
  { name: 'waitFor', alias: 'wait_for', sig: 'waitFor(drone) -> any', doc: 'Waits for a spawned drone to finish and returns its result.' },
  { name: 'hasFinished', alias: 'has_finished', sig: 'hasFinished(drone) -> boolean', doc: 'Returns true if a spawned drone has finished running.' },
  { name: 'numDrones', alias: 'num_drones', sig: 'numDrones() -> int', doc: 'Returns the current number of active drones.' },
  { name: 'maxDrones', alias: 'max_drones', sig: 'maxDrones() -> int', doc: 'Returns the maximum number of drones allowed.' },
  { name: 'quickPrint', alias: 'quick_print', sig: 'quickPrint(value) -> void', doc: 'Prints immediately to the output log without waiting a simulation tick.' },
  { name: 'print', sig: 'print(value) -> void', doc: 'Prints a message above the drone and to the output log.' },
  { name: 'North', kind: 'const', sig: 'Direction North', doc: 'Cardinal direction North (+Y).' },
  { name: 'East', kind: 'const', sig: 'Direction East', doc: 'Cardinal direction East (+X).' },
  { name: 'South', kind: 'const', sig: 'Direction South', doc: 'Cardinal direction South (-Y).' },
  { name: 'West', kind: 'const', sig: 'Direction West', doc: 'Cardinal direction West (-X).' },
  { name: 'Entities', kind: 'enum', sig: 'enum Entities', doc: 'Farm entities: Grass, Bush, Tree, Carrot, Pumpkin, Sunflower, Cactus, Hedge, Treasure, Apple, Dead_Pumpkin.' },
  { name: 'Items', kind: 'enum', sig: 'enum Items', doc: 'Inventory items: Hay, Wood, Carrot, Pumpkin, Power, Cactus, Gold, Bone, Water, Fertilizer, Weird_Substance.' },
  { name: 'Grounds', kind: 'enum', sig: 'enum Grounds', doc: 'Tile ground types: Grassland, Soil.' },
  { name: 'Hats', kind: 'enum', sig: 'enum Hats', doc: 'Drone hats: Straw_Hat, Brown_Hat, Gray_Hat, Green_Hat, Purple_Hat, Traffic_Cone, Dinosaur_Hat, etc.' },
  { name: 'Unlocks', kind: 'enum', sig: 'enum Unlocks', doc: 'Tech tree unlocks: Speed, Expand, Plant, Carrots, Watering, Trees, Sunflowers, Pumpkins, Polyculture, Mazes, Megafarm, Dinosaurs, Cactus.' },
  { name: 'FarmDB', kind: 'enum', sig: 'class FarmDB', doc: 'Live SQLite farm database bridge: FarmDB.query(sql), FarmDB.scalar(sql), FarmDB.scalarNumber(sql), FarmDB.execute(sql).' },
  { name: 'Polyglot', kind: 'enum', sig: 'class Polyglot', doc: 'Cross-language message bus: Polyglot.publish(channel, key, value), Polyglot.fetch(channel, key), Polyglot.fetchNumber(channel, key).' }
];

const MEMBERS = {
  Entities: ['Grass', 'Bush', 'Tree', 'Carrot', 'Pumpkin', 'Sunflower', 'Cactus', 'Hedge', 'Treasure', 'Apple', 'Dead_Pumpkin'],
  Items: ['Hay', 'Wood', 'Carrot', 'Pumpkin', 'Power', 'Cactus', 'Gold', 'Bone', 'Water', 'Fertilizer', 'Weird_Substance'],
  Grounds: ['Grassland', 'Soil'],
  Hats: ['Straw_Hat', 'Brown_Hat', 'Gray_Hat', 'Green_Hat', 'Purple_Hat', 'Traffic_Cone', 'Dinosaur_Hat', 'Wizard_Hat', 'Sunflower_Hat', 'Carrot_Hat', 'Pumpkin_Hat', 'Cactus_Hat', 'Tree_Hat', 'Gold_Hat'],
  Unlocks: ['Speed', 'Expand', 'Plant', 'Carrots', 'Watering', 'Trees', 'Sunflowers', 'Pumpkins', 'Polyculture', 'Mazes', 'Megafarm', 'Dinosaurs', 'Cactus', 'Fertilizer', 'Leaderboard'],
  FarmDB: ['query', 'scalar', 'scalarNumber', 'execute'],
  Polyglot: ['publish', 'fetch', 'fetchNumber']
};

const LOOKUP = new Map();
for (const b of BUILTINS) {
  LOOKUP.set(b.name, b);
  if (b.alias) LOOKUP.set(b.alias, b);
}

const LANGUAGES = ['java', 'python', 'r', 'c', 'cpp', 'csharp', 'rust', 'zig', 'javascript'];

function getWorkspaceRoot() {
  const folders = vscode.workspace.workspaceFolders || [];
  return folders.length > 0 ? folders[0].uri.fsPath : '';
}

function readBridgeInfo() {
  const root = getWorkspaceRoot();
  if (!root) return null;
  const p = path.join(root, '.javafarmer', 'live_bridge.json');
  try {
    if (!fs.existsSync(p)) return null;
    const info = JSON.parse(fs.readFileSync(p, 'utf8'));
    if (info && info.port > 0 && info.token) return info;
  } catch (_) {}
  return null;
}

function httpRequest(info, method, urlPath, bodyObj, timeoutMs) {
  return new Promise((resolve, reject) => {
    const bodyStr = bodyObj ? JSON.stringify(bodyObj) : null;
    const headers = { 'X-JavaFarmer-Token': info.token };
    if (bodyStr !== null) {
      headers['Content-Type'] = 'application/json';
      headers['Content-Length'] = Buffer.byteLength(bodyStr, 'utf8');
    }
    const req = http.request({
      hostname: '127.0.0.1',
      port: info.port,
      path: urlPath,
      method,
      headers,
      timeout: timeoutMs || 2500
    }, (res) => {
      const chunks = [];
      res.on('data', (c) => chunks.push(c));
      res.on('end', () => resolve({ status: res.statusCode || 0, body: Buffer.concat(chunks) }));
    });
    req.on('error', reject);
    req.on('timeout', () => { req.destroy(new Error('timeout')); });
    if (bodyStr !== null) req.write(bodyStr);
    req.end();
  });
}

function writeFallbackCommandFile(action, file) {
  const root = getWorkspaceRoot();
  if (!root) return false;
  try {
    const dir = path.join(root, '.javafarmer');
    fs.mkdirSync(dir, { recursive: true });
    const payload = file ? { action, file } : { action };
    fs.writeFileSync(path.join(dir, 'command.json'), JSON.stringify(payload), 'utf8');
    return true;
  } catch (_) {
    return false;
  }
}

async function sendBridgeCommand(action, extra) {
  const info = readBridgeInfo();
  const payload = Object.assign({ action }, extra || {});
  if (info) {
    try {
      const resp = await httpRequest(info, 'POST', '/cmd', payload, 3000);
      if (resp.status >= 200 && resp.status < 300) {
        return JSON.parse(resp.body.toString('utf8'));
      }
    } catch (_) {}
  }
  const wrote = writeFallbackCommandFile(action, payload.file);
  return {
    ok: wrote,
    message: wrote ? `Sent '${action}' via file bridge (waiting for game).` : 'Could not connect to The Farmer Was Replaced.'
  };
}

function syncModDiagnostics(collection) {
  collection.clear();
  const folders = vscode.workspace.workspaceFolders || [];
  for (const folder of folders) {
    const diagPath = path.join(folder.uri.fsPath, '.javafarmer', 'diagnostics.json');
    if (!fs.existsSync(diagPath)) continue;
    try {
      const items = JSON.parse(fs.readFileSync(diagPath, 'utf8'));
      if (!Array.isArray(items)) continue;
      const byFile = new Map();
      for (const item of items) {
        if (!item || !item.file) continue;
        const fullPath = path.isAbsolute(item.file) ? item.file : path.join(folder.uri.fsPath, item.file);
        const line = Math.max(0, (item.line || 1) - 1);
        const col = Math.max(0, (item.column || 1) - 1);
        const range = new vscode.Range(line, col, line, col + 12);
        const sev = String(item.severity || 'error').toLowerCase() === 'warning'
          ? vscode.DiagnosticSeverity.Warning
          : vscode.DiagnosticSeverity.Error;
        const diag = new vscode.Diagnostic(range, String(item.message || 'Compiler error'), sev);
        diag.source = 'JavaFarmer';
        if (!byFile.has(fullPath)) byFile.set(fullPath, []);
        byFile.get(fullPath).push(diag);
      }
      for (const [filePath, list] of byFile.entries()) {
        collection.set(vscode.Uri.file(filePath), list);
      }
    } catch (_) {}
  }
}

class FarmTerminalViewProvider {
  constructor() {
    this._view = null;
    this._webviewReady = false;
    this._pendingMessages = [];
    this._frameTimer = null;
    this._stateTimer = null;
    this._frameBusy = false;
    this._stateBusy = false;
    this._reqW = 640;
    this._reqH = 360;
    this._lastState = null;
  }

  resolveWebviewView(webviewView) {
    this._view = webviewView;
    this._webviewReady = false;
    webviewView.webview.options = { enableScripts: true };
    webviewView.webview.html = this._buildHtml(webviewView.webview);

    webviewView.webview.onDidReceiveMessage(async (msg) => {
      if (!msg || typeof msg !== 'object') return;
      if (msg.type === 'ready') {
        this._webviewReady = true;
        this._flushPending();
        this._pollStateOnce();
        this._pollFrameOnce();
        return;
      }
      if (msg.type === 'toggleMaximize') {
        try { await vscode.commands.executeCommand('workbench.action.toggleMaximizedPanel'); } catch (_) {}
        return;
      }
      if (msg.type === 'viewportSize') {
        const w = Math.max(320, Math.min(960, Math.round(Number(msg.width) || 640)));
        const h = Math.max(180, Math.min(540, Math.round(Number(msg.height) || 360)));
        this._reqW = w;
        this._reqH = h;
        return;
      }
      if (msg.type === 'action') {
        await this._handleAction(msg.action, msg.file, msg.sql);
        return;
      }
      if (msg.type === 'terminalInput') {
        await this._handleTerminalLine(String(msg.line || ''));
      }
    });

    webviewView.onDidChangeVisibility(() => {
      if (webviewView.visible) this._startPolling();
      else this._stopPolling();
    });

    webviewView.onDidDispose(() => {
      this._stopPolling();
      this._webviewReady = false;
      this._view = null;
    });

    if (webviewView.visible) this._startPolling();
  }

  _postOrQueue(payload) {
    if (this._view && this._webviewReady) {
      this._view.webview.postMessage(payload);
    } else {
      this._pendingMessages.push(payload);
      if (this._pendingMessages.length > 40) this._pendingMessages.shift();
    }
  }

  _flushPending() {
    if (!this._view || !this._webviewReady) return;
    while (this._pendingMessages.length > 0) {
      this._view.webview.postMessage(this._pendingMessages.shift());
    }
  }

  postTerminalLine(kind, text) {
    this._postOrQueue({ type: 'log', kind: kind || 'info', text: String(text || '') });
  }

  async _handleAction(action, fileArg, sqlArg) {
    let targetFile = fileArg;
    if (!targetFile && (action === 'run' || action === 'step')) {
      const ed = vscode.window.activeTextEditor;
      if (ed && ed.document && ed.document.uri.scheme === 'file') {
        if (ed.document.isDirty) {
          try { await ed.document.save(); } catch (_) {}
        }
        targetFile = path.basename(ed.document.fileName);
      }
    }
    const res = await sendBridgeCommand(action, { file: targetFile || '', sql: sqlArg || '' });
    this.postTerminalLine(res.ok ? 'ok' : 'err', res.message || action);
    if (res.output && action === 'sql') {
      this.postTerminalLine('out', res.output);
    }
    this._pollStateOnce();
  }

  async _handleTerminalLine(rawLine) {
    const line = rawLine.trim();
    if (!line) return;
    this.postTerminalLine('cmd', 'farm> ' + line);
    const spaceIdx = line.indexOf(' ');
    const cmd = (spaceIdx >= 0 ? line.slice(0, spaceIdx) : line).toLowerCase();
    const arg = spaceIdx >= 0 ? line.slice(spaceIdx + 1).trim() : '';

    if (cmd === 'help' || cmd === '?') {
      this.postTerminalLine('info', 'Commands: run [file], stop, step, status, sql <query>, sync, pipeline, focus, clear');
      return;
    }
    if (cmd === 'clear' || cmd === 'cls') {
      if (this._view) this._view.webview.postMessage({ type: 'clearTerminal' });
      await sendBridgeCommand('clear_logs');
      return;
    }
    if (cmd === 'run') {
      await this._handleAction('run', arg);
      return;
    }
    if (cmd === 'stop') {
      await this._handleAction('stop');
      return;
    }
    if (cmd === 'step') {
      await this._handleAction('step', arg);
      return;
    }
    if (cmd === 'sync') {
      await this._handleAction('sync');
      return;
    }
    if (cmd === 'pipeline') {
      await this._handleAction('pipeline');
      return;
    }
    if (cmd === 'focus' || cmd === 'game') {
      await this._handleAction('focus_game');
      return;
    }
    if (cmd === 'sql') {
      if (!arg) { this.postTerminalLine('err', 'Usage: sql SELECT * FROM player_resources;'); return; }
      await this._handleAction('sql', '', arg);
      return;
    }
    if (cmd === 'status') {
      await this._pollStateOnce();
      const s = this._lastState;
      if (!s) { this.postTerminalLine('err', 'Not connected to The Farmer Was Replaced.'); return; }
      const inv = Object.entries(s.resources || {}).filter(([, v]) => v > 0).map(([k, v]) => `${k}=${v}`).join(', ');
      this.postTerminalLine('info', `Save=${s.saveName} | Grid=${s.worldSize}x${s.worldSize} | Running=${s.running} | Drone=(${s.drone?.x ?? 0},${s.drone?.y ?? 0}) | ${inv || 'empty inventory'}`);
      return;
    }
    // Convenience: allow typing SELECT / WITH / PRAGMA directly as SQL
    if (/^(select|with|pragma|show|create|insert|update|delete)\b/i.test(line)) {
      await this._handleAction('sql', '', line);
      return;
    }
    this.postTerminalLine('err', `Unknown command '${cmd}'. Type 'help' for available commands.`);
  }

  _startPolling() {
    if (!this._frameTimer) {
      this._frameTimer = setInterval(() => this._pollFrameOnce(), 65);
    }
    if (!this._stateTimer) {
      this._stateTimer = setInterval(() => this._pollStateOnce(), 450);
    }
    this._pollStateOnce();
    this._pollFrameOnce();
  }

  _stopPolling() {
    if (this._frameTimer) { clearInterval(this._frameTimer); this._frameTimer = null; }
    if (this._stateTimer) { clearInterval(this._stateTimer); this._stateTimer = null; }
  }

  async _pollFrameOnce() {
    if (this._frameBusy || !this._view || !this._view.visible) return;
    const info = readBridgeInfo();
    if (!info) return;
    this._frameBusy = true;
    try {
      const resp = await httpRequest(info, 'GET', `/frame.jpg?w=${this._reqW}&h=${this._reqH}`, null, 900);
      if (resp.status === 200 && resp.body.length > 0 && this._view && this._view.visible) {
        const dataUrl = 'data:image/jpeg;base64,' + resp.body.toString('base64');
        this._view.webview.postMessage({ type: 'frame', dataUrl });
      }
    } catch (_) {
    } finally {
      this._frameBusy = false;
    }
  }

  async _pollStateOnce() {
    if (this._stateBusy || !this._view || !this._view.visible) return;
    const info = readBridgeInfo();
    if (!info) {
      this._view.webview.postMessage({ type: 'disconnected' });
      return;
    }
    this._stateBusy = true;
    try {
      const resp = await httpRequest(info, 'GET', '/state', null, 1200);
      if (resp.status === 200 && resp.body.length > 0) {
        const state = JSON.parse(resp.body.toString('utf8'));
        this._lastState = state;
        if (this._view && this._view.visible) {
          this._view.webview.postMessage({ type: 'state', state });
        }
      }
    } catch (_) {
      if (this._view && this._view.visible) {
        this._view.webview.postMessage({ type: 'disconnected' });
      }
    } finally {
      this._stateBusy = false;
    }
  }

  _buildHtml() {
    const nonce = crypto.randomBytes(16).toString('hex');
    return `<!DOCTYPE html>
<html lang=""en"">
<head>
<meta charset=""UTF-8"" />
<meta http-equiv=""Content-Security-Policy"" content=""default-src 'none'; img-src data:; style-src 'unsafe-inline'; script-src 'nonce-${nonce}';"" />
<style>
  * { box-sizing: border-box; }
  html, body { margin: 0; padding: 0; width: 100%; height: 100%; overflow: hidden; background: var(--vscode-panel-background, #181a1f); color: var(--vscode-foreground, #d4d4d4); font-family: var(--vscode-font-family, system-ui, sans-serif); font-size: 12px; }
  .shell { display: flex; flex-direction: column; width: 100%; height: 100%; }
  .toolbar { display: flex; align-items: center; gap: 6px; padding: 4px 8px; border-bottom: 1px solid var(--vscode-panel-border, #2b2f38); background: var(--vscode-editorGroupHeader-tabsBackground, #1e2128); flex-shrink: 0; flex-wrap: nowrap; overflow-x: auto; }
  .btn { border: 1px solid var(--vscode-button-border, transparent); background: var(--vscode-button-secondaryBackground, #2c313c); color: var(--vscode-button-secondaryForeground, #e5e7eb); border-radius: 3px; padding: 3px 8px; cursor: pointer; font-size: 11px; white-space: nowrap; }
  .btn:hover { background: var(--vscode-button-secondaryHoverBackground, #3a404f); }
  .btn.primary { background: var(--vscode-button-background, #2f855a); color: var(--vscode-button-foreground, #ffffff); }
  .btn.primary:hover { background: var(--vscode-button-hoverBackground, #38a169); }
  .btn.danger { background: #7f1d1d; color: #fecaca; }
  .btn.danger:hover { background: #991b1b; }
  .status-dot { width: 8px; height: 8px; border-radius: 50%; background: #6b7280; flex-shrink: 0; }
  .status-dot.running { background: #22c55e; box-shadow: 0 0 6px #22c55e; }
  .status-dot.step { background: #f59e0b; }
  .meta { font-size: 11px; color: var(--vscode-descriptionForeground, #9ca3af); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
  .hud { margin-left: auto; display: flex; gap: 8px; font-family: var(--vscode-editor-font-family, monospace); font-size: 11px; color: var(--vscode-descriptionForeground, #a3b1c6); white-space: nowrap; }
  .split { flex: 1; display: flex; flex-direction: row; min-height: 0; min-width: 0; }
  .split.stacked { flex-direction: column; }
  .viewport-pane { flex: 1.15; min-width: 180px; min-height: 110px; position: relative; background: #0f1318; display: flex; align-items: center; justify-content: center; overflow: hidden; }
  .viewport-pane img { width: 100%; height: 100%; object-fit: contain; display: block; image-rendering: auto; }
  .placeholder { position: absolute; color: #94a3b8; font-size: 12px; text-align: center; padding: 12px; pointer-events: none; }
  .divider { width: 5px; cursor: col-resize; background: var(--vscode-panel-border, #2b2f38); flex-shrink: 0; }
  .split.stacked .divider { width: 100%; height: 5px; cursor: row-resize; }
  .divider:hover { background: var(--vscode-focusBorder, #3b82f6); }
  .term-pane { flex: 0.85; min-width: 180px; min-height: 90px; display: flex; flex-direction: column; background: var(--vscode-terminal-background, #111317); font-family: var(--vscode-editor-font-family, Consolas, monospace); font-size: 12px; }
  .term-log { flex: 1; overflow-y: auto; padding: 6px 8px; white-space: pre-wrap; word-break: break-word; line-height: 1.4; }
  .line-cmd { color: #60a5fa; }
  .line-ok { color: #4ade80; }
  .line-err { color: #f87171; }
  .line-out { color: #e2e8f0; }
  .line-info { color: #94a3b8; }
  .term-input-row { display: flex; align-items: center; border-top: 1px solid var(--vscode-panel-border, #252932); padding: 4px 8px; gap: 6px; background: #0c0e12; }
  .prompt { color: #4ade80; font-weight: 600; user-select: none; }
  .term-input { flex: 1; background: transparent; border: none; outline: none; color: var(--vscode-terminal-foreground, #f1f5f9); font-family: inherit; font-size: 12px; }
</style>
</head>
<body>
<div class=""shell"">
  <div class=""toolbar"">
    <span id=""dot"" class=""status-dot""></span>
    <button id=""btnRun"" class=""btn primary"" title=""Save & Run active file on farm drone"">&#9654; Run</button>
    <button id=""btnStep"" class=""btn"" title=""Step execution"">&#9655; Step</button>
    <button id=""btnStop"" class=""btn danger"" title=""Stop drone"">&#9632; Stop</button>
    <button id=""btnFocus"" class=""btn"" title=""Return to full The Farmer Was Replaced window"">Full Game</button>
    <button id=""btnExpand"" class=""btn"" title=""Expand or restore panel height (like VS Code Terminal)"">&#8597; Expand</button>
    <button id=""btnLayout"" class=""btn"" title=""Toggle side-by-side / stacked layout"">Layout</button>
    <button id=""btnClear"" class=""btn"" title=""Clear terminal output"">Clear</button>
    <span id=""statusText"" class=""meta"">Connecting to farm...</span>
    <div id=""hudStats"" class=""hud""></div>
  </div>
  <div id=""split"" class=""split"">
    <div id=""viewportPane"" class=""viewport-pane"">
      <img id=""farmImg"" alt=""Live 3D Farm"" />
      <div id=""placeholder"" class=""placeholder"">Live 3D view of The Farmer Was Replaced will appear here.<br/>Click &#9654; Run or press F5 on any script.</div>
    </div>
    <div id=""divider"" class=""divider"" title=""Drag to resize Farm View and Terminal""></div>
    <div id=""termPane"" class=""term-pane"">
      <div id=""termLog"" class=""term-log""></div>
      <div class=""term-input-row"">
        <span class=""prompt"">farm&gt;</span>
        <input id=""termInput"" class=""term-input"" type=""text"" placeholder=""run, stop, step, status, sql SELECT * FROM crops, clear, help"" />
      </div>
    </div>
  </div>
</div>
<script nonce=""${nonce}"">
(function() {
  const vscode = acquireVsCodeApi();
  const dot = document.getElementById('dot');
  const statusText = document.getElementById('statusText');
  const hudStats = document.getElementById('hudStats');
  const farmImg = document.getElementById('farmImg');
  const placeholder = document.getElementById('placeholder');
  const viewportPane = document.getElementById('viewportPane');
  const termPane = document.getElementById('termPane');
  const termLog = document.getElementById('termLog');
  const termInput = document.getElementById('termInput');
  const split = document.getElementById('split');
  const divider = document.getElementById('divider');

  let lastGameOutput = '';
  let lastEventKey = '';
  const history = [];
  let histIdx = -1;

  function appendLine(kind, text) {
    if (!text) return;
    const div = document.createElement('div');
    div.className = 'line-' + (kind || 'info');
    div.textContent = text;
    termLog.appendChild(div);
    while (termLog.childNodes.length > 350) termLog.removeChild(termLog.firstChild);
    termLog.scrollTop = termLog.scrollHeight;
  }

  appendLine('info', 'The Farmer Was Replaced — Live Farm Terminal ready. Type ""help"" or click Run.');

  document.getElementById('btnRun').addEventListener('click', () => vscode.postMessage({ type: 'action', action: 'run' }));
  document.getElementById('btnStep').addEventListener('click', () => vscode.postMessage({ type: 'action', action: 'step' }));
  document.getElementById('btnStop').addEventListener('click', () => vscode.postMessage({ type: 'action', action: 'stop' }));
  document.getElementById('btnFocus').addEventListener('click', () => vscode.postMessage({ type: 'action', action: 'focus_game' }));
  document.getElementById('btnExpand').addEventListener('click', () => vscode.postMessage({ type: 'toggleMaximize' }));
  document.getElementById('btnClear').addEventListener('click', () => {
    termLog.textContent = '';
    lastGameOutput = '';
    vscode.postMessage({ type: 'action', action: 'clear_logs' });
  });
  document.getElementById('btnLayout').addEventListener('click', () => {
    split.classList.toggle('stacked');
    viewportPane.style.flex = '1.15';
    termPane.style.flex = '0.85';
  });

  // Draggable split divider so user can resize Farm View vs Terminal freely
  let dragging = false;
  divider.addEventListener('mousedown', (e) => { dragging = true; e.preventDefault(); });
  window.addEventListener('mouseup', () => { dragging = false; });
  window.addEventListener('mousemove', (e) => {
    if (!dragging) return;
    const rect = split.getBoundingClientRect();
    if (split.classList.contains('stacked')) {
      const ratio = Math.max(0.2, Math.min(0.85, (e.clientY - rect.top) / Math.max(1, rect.height)));
      viewportPane.style.flex = String(ratio);
      termPane.style.flex = String(1 - ratio);
    } else {
      const ratio = Math.max(0.2, Math.min(0.85, (e.clientX - rect.left) / Math.max(1, rect.width)));
      viewportPane.style.flex = String(ratio);
      termPane.style.flex = String(1 - ratio);
    }
  });

  // Report viewport pixel dimensions on panel resize/maximize so stream stays crisp
  if (typeof ResizeObserver !== 'undefined') {
    let resizeTimer = null;
    new ResizeObserver(() => {
      clearTimeout(resizeTimer);
      resizeTimer = setTimeout(() => {
        const r = viewportPane.getBoundingClientRect();
        if (r.width > 80 && r.height > 60) {
          vscode.postMessage({ type: 'viewportSize', width: Math.round(r.width), height: Math.round(r.height) });
        }
      }, 150);
    }).observe(viewportPane);
  }

  termInput.addEventListener('keydown', (e) => {
    if (e.key === 'Enter') {
      const val = termInput.value;
      termInput.value = '';
      if (val.trim()) {
        history.push(val);
        histIdx = history.length;
        vscode.postMessage({ type: 'terminalInput', line: val });
      }
    } else if (e.key === 'ArrowUp' && history.length > 0) {
      e.preventDefault();
      histIdx = Math.max(0, histIdx - 1);
      termInput.value = history[histIdx] || '';
    } else if (e.key === 'ArrowDown' && history.length > 0) {
      e.preventDefault();
      histIdx = Math.min(history.length, histIdx + 1);
      termInput.value = histIdx < history.length ? history[histIdx] : '';
    }
  });

  window.addEventListener('message', (ev) => {
    const msg = ev.data;
    if (!msg) return;
    if (msg.type === 'frame' && msg.dataUrl) {
      farmImg.src = msg.dataUrl;
      placeholder.style.display = 'none';
      return;
    }
    if (msg.type === 'log') {
      appendLine(msg.kind, msg.text);
      return;
    }
    if (msg.type === 'clearTerminal') {
      termLog.textContent = '';
      lastGameOutput = '';
      return;
    }
    if (msg.type === 'disconnected') {
      dot.className = 'status-dot';
      statusText.textContent = 'Waiting for The Farmer Was Replaced...';
      return;
    }
    if (msg.type === 'state' && msg.state) {
      const s = msg.state;
      dot.className = 'status-dot' + (s.running ? (s.stepMode ? ' step' : ' running') : '');
      statusText.textContent = (s.running ? (s.stepMode ? 'Step: ' : 'Running: ') : 'Idle: ') + (s.activeFile || 'main');
      const res = s.resources || {};
      const parts = [
        '(' + ((s.drone && s.drone.x) || 0) + ',' + ((s.drone && s.drone.y) || 0) + ')',
        (s.worldSize || 1) + 'x' + (s.worldSize || 1)
      ];
      for (const k of ['hay', 'wood', 'carrot', 'pumpkin', 'gold', 'power']) {
        if (typeof res[k] === 'number' && res[k] > 0) parts.push(k + ':' + res[k]);
      }
      hudStats.textContent = parts.join('  ');

      if (typeof s.output === 'string' && s.output !== lastGameOutput) {
        if (s.output.startsWith(lastGameOutput) && lastGameOutput.length > 0) {
          const delta = s.output.slice(lastGameOutput.length).trim();
          if (delta) appendLine('out', delta);
        } else if (s.output.trim()) {
          appendLine('out', s.output.trim());
        }
        lastGameOutput = s.output;
      }

      if (Array.isArray(s.events) && s.events.length > 0) {
        const newest = s.events[s.events.length - 1];
        if (newest && newest !== lastEventKey) {
          lastEventKey = newest;
          appendLine(newest.includes('[error]') ? 'err' : 'info', newest);
        }
      }
    }
  });

  vscode.postMessage({ type: 'ready' });
})();
</script>
</body>
</html>`;
  }
}

class FarmDebugAdapter {
  constructor(onRun) {
    this._onRun = onRun;
    this._onDidSendMessage = new vscode.EventEmitter();
    this.onDidSendMessage = this._onDidSendMessage.event;
  }
  handleMessage(msg) {
    if (!msg || msg.type !== 'request') return;
    if (msg.command === 'initialize') {
      this._onDidSendMessage.fire({ seq: 0, type: 'response', request_seq: msg.seq, success: true, command: msg.command, body: {} });
      this._onDidSendMessage.fire({ seq: 0, type: 'event', event: 'initialized' });
    } else if (msg.command === 'launch') {
      const prog = msg.arguments && msg.arguments.program ? msg.arguments.program : '';
      Promise.resolve(this._onRun(prog)).finally(() => {
        this._onDidSendMessage.fire({ seq: 0, type: 'response', request_seq: msg.seq, success: true, command: msg.command });
        this._onDidSendMessage.fire({ seq: 0, type: 'event', event: 'terminated' });
      });
    } else {
      this._onDidSendMessage.fire({ seq: 0, type: 'response', request_seq: msg.seq, success: true, command: msg.command });
    }
  }
  dispose() {
    this._onDidSendMessage.dispose();
  }
}

function activate(context) {
  const selector = LANGUAGES.map((language) => ({ scheme: 'file', language }));
  const panelProvider = new FarmTerminalViewProvider();

  const viewReg = vscode.window.registerWebviewViewProvider('javafarmer.farmTerminalView', panelProvider, {
    webviewOptions: { retainContextWhenHidden: true }
  });

  async function runInFarm(fileArg) {
    let targetFile = '';
    if (typeof fileArg === 'string' && fileArg.trim()) {
      targetFile = path.basename(fileArg.trim());
    } else {
      const editor = vscode.window.activeTextEditor;
      if (editor && editor.document && editor.document.uri.scheme === 'file') {
        if (editor.document.isDirty) {
          try { await editor.document.save(); } catch (_) {}
        }
        targetFile = path.basename(editor.document.fileName);
      }
    }
    try {
      await vscode.commands.executeCommand('javafarmer.farmTerminalView.focus');
    } catch (_) {}
    const res = await sendBridgeCommand('run', { file: targetFile });
    panelProvider.postTerminalLine(res.ok ? 'ok' : 'err', res.message || ('Running ' + (targetFile || 'main')));
    if (!res.ok) {
      vscode.window.showWarningMessage('The Farmer Was Replaced: ' + (res.message || 'Could not start script'));
    }
  }

  async function stepFarm() {
    const editor = vscode.window.activeTextEditor;
    let targetFile = '';
    if (editor && editor.document && editor.document.uri.scheme === 'file') {
      if (editor.document.isDirty) { try { await editor.document.save(); } catch (_) {} }
      targetFile = path.basename(editor.document.fileName);
    }
    try { await vscode.commands.executeCommand('javafarmer.farmTerminalView.focus'); } catch (_) {}
    const res = await sendBridgeCommand('step', { file: targetFile });
    panelProvider.postTerminalLine(res.ok ? 'ok' : 'err', res.message || 'Stepped farm');
  }

  async function stopFarm() {
    const res = await sendBridgeCommand('stop');
    panelProvider.postTerminalLine(res.ok ? 'ok' : 'err', res.message || 'Stopped farm');
  }

  const cmdRun = vscode.commands.registerCommand('javafarmer.runInFarm', () => runInFarm());
  const cmdStep = vscode.commands.registerCommand('javafarmer.stepFarm', () => stepFarm());
  const cmdStop = vscode.commands.registerCommand('javafarmer.stopFarm', () => stopFarm());
  const cmdOpen = vscode.commands.registerCommand('javafarmer.openFarmPanel', async () => {
    try { await vscode.commands.executeCommand('javafarmer.farmTerminalView.focus'); } catch (_) {}
  });

  const debugConfigProvider = vscode.debug.registerDebugConfigurationProvider('javafarmer', {
    provideDebugConfigurations() {
      return [{
        type: 'javafarmer',
        request: 'launch',
        name: 'Run in The Farmer Was Replaced',
        program: '${file}'
      }];
    },
    resolveDebugConfiguration(_folder, config) {
      if (!config || !config.type) {
        return {
          type: 'javafarmer',
          request: 'launch',
          name: 'Run in The Farmer Was Replaced',
          program: '${file}'
        };
      }
      return config;
    }
  });

  const debugAdapterFactory = vscode.debug.registerDebugAdapterDescriptorFactory('javafarmer', {
    createDebugAdapterDescriptor() {
      return new vscode.DebugAdapterInlineImplementation(new FarmDebugAdapter(runInFarm));
    }
  });

  // Fallback safeguard: if any legacy "type": "java" run/debug is triggered, redirect it to The Farmer Was Replaced
  // instead of letting OpenJDK fail with ClassNotFoundException in Debug Console.
  const javaDebugRedirect = vscode.debug.registerDebugConfigurationProvider('java', {
    resolveDebugConfiguration(_folder, config) {
      const target = config && (config.program || config.mainClass) ? String(config.program || config.mainClass) : '';
      runInFarm(target.includes('${') ? '' : target);
      return undefined;
    }
  });

  const codeLensProvider = vscode.languages.registerCodeLensProvider(selector, {
    provideCodeLenses(document) {
      let targetLine = 0;
      for (let i = 0; i < Math.min(document.lineCount, 120); i++) {
        const text = document.lineAt(i).text;
        if (/\b(void\s+main\s*\(|def\s+main\s*\(|fn\s+main\s*\(|int\s+main\s*\(|function\s+main\s*\()/.test(text)) {
          targetLine = i;
          break;
        }
      }
      const range = new vscode.Range(targetLine, 0, targetLine, 0);
      return [
        new vscode.CodeLens(range, { title: '$(play) Run in The Farmer Was Replaced', command: 'javafarmer.runInFarm' }),
        new vscode.CodeLens(range, { title: '$(debug-step-over) Step', command: 'javafarmer.stepFarm' }),
        new vscode.CodeLens(range, { title: '$(debug-stop) Stop', command: 'javafarmer.stopFarm' })
      ];
    }
  });

  const completionProvider = vscode.languages.registerCompletionItemProvider(
    selector,
    {
      provideCompletionItems(document, position) {
        const linePrefix = document.lineAt(position).text.slice(0, position.character);
        const dotMatch = /([A-Za-z_][A-Za-z0-9_]*)\.\w*$/.exec(linePrefix);
        if (dotMatch && MEMBERS[dotMatch[1]]) {
          return MEMBERS[dotMatch[1]].map((m) => {
            const isFn = dotMatch[1] === 'FarmDB' || dotMatch[1] === 'Polyglot';
            const item = new vscode.CompletionItem(m, isFn ? vscode.CompletionItemKind.Method : vscode.CompletionItemKind.EnumMember);
            item.detail = `${dotMatch[1]}.${m}`;
            return item;
          });
        }
        const items = [];
        const isSnake = document.languageId === 'python' || document.languageId === 'r' || document.languageId === 'c' || document.languageId === 'cpp' || document.languageId === 'rust';
        for (const b of BUILTINS) {
          const label = (isSnake && b.alias) ? b.alias : b.name;
          const kind = b.kind === 'const'
            ? vscode.CompletionItemKind.Constant
            : (b.kind === 'enum' ? vscode.CompletionItemKind.Enum : vscode.CompletionItemKind.Function);
          const item = new vscode.CompletionItem(label, kind);
          item.detail = b.sig;
          item.documentation = new vscode.MarkdownString(b.doc);
          items.push(item);
        }
        return items;
      }
    },
    '.'
  );

  const hoverProvider = vscode.languages.registerHoverProvider(selector, {
    provideHover(document, position) {
      const range = document.getWordRangeAtPosition(position, /[A-Za-z_][A-Za-z0-9_]*/);
      if (!range) return null;
      const word = document.getText(range);
      const entry = LOOKUP.get(word);
      if (!entry) return null;
      const md = new vscode.MarkdownString();
      md.appendCodeblock(entry.sig, document.languageId);
      md.appendMarkdown(entry.doc + '\n\n*(JavaFarmer Farm API)*');
      return new vscode.Hover(md, range);
    }
  });

  const sigProvider = vscode.languages.registerSignatureHelpProvider(
    selector,
    {
      provideSignatureHelp(document, position) {
        const prefix = document.lineAt(position).text.slice(0, position.character);
        const m = /([A-Za-z_][A-Za-z0-9_]*)\([^()]*$/.exec(prefix);
        if (!m) return null;
        const entry = LOOKUP.get(m[1]);
        if (!entry || entry.kind) return null;
        const help = new vscode.SignatureHelp();
        help.signatures = [new vscode.SignatureInformation(entry.sig, entry.doc)];
        help.activeSignature = 0;
        help.activeParameter = 0;
        return help;
      }
    },
    '(',
    ','
  );

  const diagCollection = vscode.languages.createDiagnosticCollection('javafarmer');
  const watcher = vscode.workspace.createFileSystemWatcher('**/.javafarmer/diagnostics.json');
  watcher.onDidChange(() => syncModDiagnostics(diagCollection));
  watcher.onDidCreate(() => syncModDiagnostics(diagCollection));
  watcher.onDidDelete(() => syncModDiagnostics(diagCollection));
  syncModDiagnostics(diagCollection);

  context.subscriptions.push(
    viewReg, cmdRun, cmdStep, cmdStop, cmdOpen,
    debugConfigProvider, debugAdapterFactory, javaDebugRedirect, codeLensProvider,
    completionProvider, hoverProvider, sigProvider, diagCollection, watcher
  );
}

function deactivate() {}

module.exports = { activate, deactivate };
";
        }

        public static void EnsureVsCodeWorkspaceFiles(string saveDir)
        {
            EnsureVsCodeUserSettings(GetVsCodeUserDataDir());
            EnsureJavaFarmerVsCodeExtension(GetVsCodeExtensionsDir());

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

            // .vscode/settings.json (strictly Workspace-scope settings + Java/Python LSP config)
            string settingsFile = Path.Combine(vscodeDir, "settings.json");
            if (!File.Exists(settingsFile))
            {
                const string baseSettingsJson =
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
                File.WriteAllText(settingsFile, MergeVsCodeWorkspaceSettingsJson(baseSettingsJson), new UTF8Encoding(false));
            }
            else
            {
                try
                {
                    string existing = File.ReadAllText(settingsFile);
                    string upgraded = MergeVsCodeWorkspaceSettingsJson(existing);
                    if (!string.Equals(existing, upgraded, StringComparison.Ordinal))
                        File.WriteAllText(settingsFile, upgraded, new UTF8Encoding(false));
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

            // .vscode/launch.json: wires F5 / Run & Debug directly to "type": "javafarmer" so VS Code
            // never tries to launch a broken JVM debuggee in terminal (and auto-replaces auto-generated "type": "java" configs).
            EnsureVsCodeLaunchJson(vscodeDir);
        }

        public static string BuildVsCodeLaunchJson()
        {
            return
@"{
  ""version"": ""0.2.0"",
  ""configurations"": [
    {
      ""type"": ""javafarmer"",
      ""request"": ""launch"",
      ""name"": ""Run in The Farmer Was Replaced"",
      ""program"": ""${file}""
    }
  ]
}
";
        }

        public static void EnsureVsCodeLaunchJson(string vscodeDir)
        {
            if (string.IsNullOrWhiteSpace(vscodeDir)) return;
            try
            {
                Directory.CreateDirectory(vscodeDir);
                string launchPath = Path.Combine(vscodeDir, "launch.json");
                bool needsWrite = !File.Exists(launchPath);
                if (!needsWrite)
                {
                    string existing = File.ReadAllText(launchPath);
                    // Replace if missing javafarmer config (e.g. auto-generated broken vscjava.vscode-java-debug launch.json)
                    if (existing.IndexOf("\"javafarmer\"", StringComparison.OrdinalIgnoreCase) < 0)
                        needsWrite = true;
                }
                if (needsWrite)
                    File.WriteAllText(launchPath, BuildVsCodeLaunchJson(), new UTF8Encoding(false));
            }
            catch { }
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
        public static void EnsureLanguageIntelliSenseStubs(string saveDir)
        {
            string stubsDir = Path.Combine(saveDir, ".javafarmer", "stubs");
            Directory.CreateDirectory(stubsDir);

            string javaStubPath = Path.Combine(stubsDir, "FarmBuiltins.java");
            const string javaStubContent =
@"// JavaFarmer VS Code IntelliSense Stubs for Java (never executed by the game)
public final class FarmBuiltins {
    public static final String North = ""North"", East = ""East"", South = ""South"", West = ""West"";
    public enum Entities { Grass, Bush, Tree, Carrot, Pumpkin, Sunflower, Cactus, Hedge, Treasure, Apple, Dead_Pumpkin }
    public enum Items { Hay, Wood, Carrot, Pumpkin, Power, Cactus, Gold, Bone, Water, Fertilizer, Weird_Substance }
    public enum Grounds { Grassland, Soil }
    public enum Hats { Straw_Hat, Brown_Hat, Gray_Hat, Green_Hat, Purple_Hat, Traffic_Cone, Dinosaur_Hat, Wizard_Hat, Sunflower_Hat, Carrot_Hat, Pumpkin_Hat, Cactus_Hat, Tree_Hat, Gold_Hat }
    public enum Unlocks { Speed, Expand, Plant, Carrots, Watering, Trees, Sunflowers, Pumpkins, Polyculture, Mazes, Megafarm, Dinosaurs, Cactus, Fertilizer, Leaderboard }
    public static boolean canHarvest() { return false; }
    public static boolean harvest() { return false; }
    public static boolean plant(Object entity) { return false; }
    public static boolean move(String direction) { return false; }
    public static void till() {}
    public static boolean useItem(Object item) { return false; }
    public static boolean useItem(Object item, int n) { return false; }
    public static int getPosX() { return 0; }
    public static int getPosY() { return 0; }
    public static int getWorldSize() { return 6; }
    public static double getWater() { return 0.0; }
    public static int numItems(Object item) { return 0; }
    public static Object getEntityType() { return null; }
    public static Object getGroundType() { return null; }
    public static Object measure() { return null; }
    public static Object measure(String direction) { return null; }
    public static Object getCompanion() { return null; }
    public static boolean swap(String direction) { return false; }
    public static void clear() {}
    public static void doAFlip() {}
    public static void petThePiggy() {}
    public static void changeHat(Object hat) {}
    public static Object spawnDrone(Runnable fn) { return null; }
    public static Object waitFor(Object drone) { return null; }
    public static boolean hasFinished(Object drone) { return true; }
    public static int numDrones() { return 1; }
    public static int maxDrones() { return 1; }
    public static void print(Object value) {}
    public static void quickPrint(Object value) {}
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
";
            if (!File.Exists(javaStubPath) || File.ReadAllText(javaStubPath).IndexOf("enum Entities", StringComparison.Ordinal) < 0)
                File.WriteAllText(javaStubPath, javaStubContent, new UTF8Encoding(false));

            WriteIfMissing(Path.Combine(stubsDir, "farm_builtins.pyi"),
@"# JavaFarmer IntelliSense Stubs for Python / Pylance
from typing import Any
North: str
East: str
South: str
West: str
class Entities:
    Grass: Any; Bush: Any; Tree: Any; Carrot: Any; Pumpkin: Any; Sunflower: Any; Cactus: Any; Hedge: Any; Treasure: Any; Apple: Any
class Items:
    Hay: Any; Wood: Any; Carrot: Any; Pumpkin: Any; Power: Any; Cactus: Any; Gold: Any; Bone: Any; Water: Any; Fertilizer: Any; Weird_Substance: Any
class Grounds:
    Grassland: Any; Soil: Any
def can_harvest() -> bool: ...
def harvest() -> bool: ...
def plant(entity: Any) -> bool: ...
def move(direction: Any) -> bool: ...
def till() -> None: ...
def use_item(item: Any, n: int = 1) -> bool: ...
def get_pos_x() -> int: ...
def get_pos_y() -> int: ...
def get_world_size() -> int: ...
def get_water() -> float: ...
def num_items(item: Any) -> int: ...
def get_entity_type() -> Any: ...
def get_ground_type() -> Any: ...
def measure(direction: Any = None) -> Any: ...
def get_companion() -> Any: ...
def swap(direction: Any) -> bool: ...
def clear() -> None: ...
def do_a_flip() -> None: ...
def pet_the_piggy() -> None: ...
def change_hat(hat: Any) -> None: ...
def quick_print(*args: Any) -> None: ...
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

            // Optional language stubs are generated ONLY when the save actually contains user files in that language.
            // Critically, creating FarmBuiltins.cs unconditionally in a Java/Python save triggers ms-dotnettools.csharp
            // to attempt downloading .NET 10 online and spam ".NET SDK cannot be located" errors!
            EnsureConditionalStub(saveDir, stubsDir, "farm.d.ts", new[] { "*.js", "*.ts" },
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

            EnsureConditionalStub(saveDir, stubsDir, "farm.h", new[] { "*.c" },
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

            EnsureConditionalStub(saveDir, stubsDir, "farm.hpp", new[] { "*.cpp", "*.cc", "*.cxx" },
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

            EnsureConditionalStub(saveDir, stubsDir, "FarmBuiltins.cs", new[] { "*.cs" },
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

            EnsureConditionalStub(saveDir, stubsDir, "farm.rs", new[] { "*.rs" },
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

            EnsureConditionalStub(saveDir, stubsDir, "farm.zig", new[] { "*.zig" },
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

        public static void EnsureConditionalStub(string saveDir, string stubsDir, string stubFileName, string[] patterns, string content)
        {
            string stubPath = Path.Combine(stubsDir, stubFileName);
            bool hasUserFiles = false;
            try
            {
                foreach (var pat in patterns)
                {
                    if (Directory.GetFiles(saveDir, pat, SearchOption.TopDirectoryOnly).Length > 0)
                    {
                        hasUserFiles = true;
                        break;
                    }
                }
            }
            catch { }

            if (hasUserFiles)
            {
                WriteIfMissing(stubPath, content);
            }
            else if (File.Exists(stubPath))
            {
                try { File.Delete(stubPath); } catch { }
            }
        }

        private static void WriteIfMissing(string path, string content)
        {
            if (!File.Exists(path))
                File.WriteAllText(path, content, new UTF8Encoding(false));
        }

        public static string MergeRStudioPrefsJson(string existingJson)
        {
            var required = new List<(string Key, string ValueLiteral, bool ForceUpdate)>
            {
                ("check_for_updates", "false", true),
                ("restore_last_project", "false", false),
                ("save_workspace", "\"never\"", false),
                ("load_workspace", "false", false),
            };
            return MergeFlatJsonSettings(existingJson, required);
        }

        private static void WriteRStudioPrefsFile(string dir)
        {
            if (string.IsNullOrWhiteSpace(dir)) return;
            try
            {
                Directory.CreateDirectory(dir);
                string prefsPath = Path.Combine(dir, "rstudio-prefs.json");
                string existing = File.Exists(prefsPath) ? File.ReadAllText(prefsPath) : "";
                string merged = MergeRStudioPrefsJson(existing);
                if (!string.Equals(existing, merged, StringComparison.Ordinal))
                    File.WriteAllText(prefsPath, merged, new UTF8Encoding(false));
            }
            catch { }
        }

        public static void EnsureRStudioDesktopIni()
        {
            string rBinDir = GetBundledRBinDir();
            var ini = new StringBuilder();
            ini.AppendLine("[General]");
            if (!string.IsNullOrWhiteSpace(rBinDir))
                ini.Append("RBinDir=").AppendLine(rBinDir.Replace('\\', '/'));
            ini.AppendLine("check_for_updates=false");
            string content = ini.ToString();

            string portableDir = GetRStudioDataDir();
            try
            {
                Directory.CreateDirectory(portableDir);
                string portableIni = Path.Combine(portableDir, "desktop.ini");
                if (!File.Exists(portableIni) || !string.Equals(File.ReadAllText(portableIni), content, StringComparison.Ordinal))
                    File.WriteAllText(portableIni, content, new UTF8Encoding(false));
            }
            catch { }
            WriteRStudioPrefsFile(portableDir);

            try
            {
                string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
                if (!string.IsNullOrWhiteSpace(appData))
                {
                    string rsAppDataDir = Path.Combine(appData, "RStudio");
                    Directory.CreateDirectory(rsAppDataDir);
                    string appIni = Path.Combine(rsAppDataDir, "desktop.ini");
                    if (!File.Exists(appIni) || !string.Equals(File.ReadAllText(appIni), content, StringComparison.Ordinal))
                        File.WriteAllText(appIni, content, new UTF8Encoding(false));
                    WriteRStudioPrefsFile(rsAppDataDir);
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
