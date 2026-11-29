// Live Two-Way Studio Bridge for VS Code, RStudio Desktop, and Beekeeper Studio:
//  - Watches <saveDir>/.javafarmer/command.json (Run file on drone, Stop drone, Run SQL->R->Java Pipeline, Sync Farm)
//  - Watches <saveDir>/.javafarmer/polyglot_writeback.json & .csv (ingests RStudio/Beekeeper rows into polyglot_bus)
//  - Exports live compiler/parse errors to <saveDir>/.javafarmer/diagnostics.json & diagnostics.txt (VS Code problemMatcher)
//  - Exports live call stack & syncs breakpoints (<saveDir>/.javafarmer/debug_state.json & breakpoints.json)
//  - Runs combined SQL -> R -> Java polyglot pipelines directly from the studio top bar or VS Code task
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using JavaFarmer.Plugin.Sql;
using UnityEngine;

namespace JavaFarmer.Plugin.NativeUI
{
    public static class StudioBridgeService
    {
        private sealed class DiagEntry
        {
            public string FileName;
            public int Line;
            public int Column;
            public string Severity;
            public string Message;
            public string UpdatedUtc;
        }

        private static readonly object diagLock = new object();
        private static readonly Dictionary<string, DiagEntry> activeDiagnostics =
            new Dictionary<string, DiagEntry>(StringComparer.OrdinalIgnoreCase);

        private static float nextPollTime;
        private static float nextDebugSyncTime;
        private static DateTime lastWritebackJsonUtc = DateTime.MinValue;
        private static DateTime lastWritebackCsvUtc = DateTime.MinValue;
        private static DateTime lastBreakpointsUtc = DateTime.MinValue;

        private static readonly object eventsLock = new object();
        private static readonly List<string> bridgeEvents = new List<string>();
        private const int MaxBridgeEvents = 80;

        private static readonly FieldInfo fCodeWindowDirty = FindFieldSilent(typeof(CodeWindow), "dirty");
        private static readonly FieldInfo fCodeWindowErrorString = FindFieldSilent(typeof(CodeWindow), "errorString");
        private static readonly FieldInfo fCodeWindowParseException = FindFieldSilent(typeof(CodeWindow), "parseException");
        private static readonly FieldInfo fCodeWindowBreakpointPanel = FindFieldSilent(typeof(CodeWindow), "breakpointPanel");
        private static readonly FieldInfo fBreakPointPanelLines = FindFieldSilent(typeof(BreakPointPanel), "breakpointLines");
        private static readonly FieldInfo fMainSimActiveCode = FindFieldSilent(typeof(MainSim), "activeCodeWindow");

        internal static MethodInfo FindMethodSilent(Type type, string name, Type[] paramTypes = null)
        {
            if (type == null || string.IsNullOrEmpty(name)) return null;
            const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
            for (var cur = type; cur != null; cur = cur.BaseType)
            {
                try
                {
                    if (paramTypes != null)
                    {
                        var exact = cur.GetMethod(name, flags, null, paramTypes, null);
                        if (exact != null) return exact;
                    }
                    else
                    {
                        foreach (var m in cur.GetMethods(flags))
                        {
                            if (m.Name == name) return m;
                        }
                    }
                }
                catch { }
            }
            return null;
        }

        internal static FieldInfo FindFieldSilent(Type type, string name)
        {
            if (type == null || string.IsNullOrEmpty(name)) return null;
            const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
            for (var cur = type; cur != null; cur = cur.BaseType)
            {
                try
                {
                    var f = cur.GetField(name, flags);
                    if (f != null) return f;
                }
                catch { }
            }
            return null;
        }

        public static string LastStatusMessage { get; private set; } = "";

        public static string GetBridgeDir(string saveDir = null)
        {
            string root = string.IsNullOrWhiteSpace(saveDir) ? StudioWorkspaceSync.GetActiveSaveDirectory() : saveDir;
            string dir = Path.Combine(root, ".javafarmer");
            try { Directory.CreateDirectory(dir); } catch { }
            return dir;
        }

        private static readonly object pipelineLock = new object();
        private static bool pipelineRunning;
        private static bool hasPendingPipelineCompletion;
        private static int pendingPipelineSqlCount;
        private static int pendingPipelineRCount;
        private static string pendingPipelineSaveDir;
        private static string lastExportedDebugPayload = "";

        public static void ResetForSaveSwitch()
        {
            lastWritebackJsonUtc = DateTime.MinValue;
            lastWritebackCsvUtc = DateTime.MinValue;
            lastBreakpointsUtc = DateTime.MinValue;
            lastExportedDebugPayload = "";
            lock (diagLock) activeDiagnostics.Clear();
            lock (eventsLock) bridgeEvents.Clear();
        }

        public static void AppendBridgeEvent(string tag, string message)
        {
            if (string.IsNullOrWhiteSpace(message)) return;
            string line = "[" + DateTime.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture) + "] [" + (tag ?? "farm") + "] " + CleanRichText(message);
            lock (eventsLock)
            {
                bridgeEvents.Add(line);
                if (bridgeEvents.Count > MaxBridgeEvents)
                    bridgeEvents.RemoveRange(0, bridgeEvents.Count - MaxBridgeEvents);
            }
        }

        public static List<string> GetRecentBridgeEvents()
        {
            lock (eventsLock) return new List<string>(bridgeEvents);
        }

        public static string GetLiveGameOutput()
        {
            try
            {
                string raw = global::Logger.GetOutputString() ?? "";
                return CleanRichText(raw);
            }
            catch
            {
                return "";
            }
        }

        public static void ClearTerminalOutput()
        {
            lock (eventsLock) bridgeEvents.Clear();
            try { global::Logger.Clear(); } catch { }
        }

        public static List<string> GetActiveDiagnosticMessages()
        {
            var result = new List<string>();
            lock (diagLock)
            {
                foreach (var d in activeDiagnostics.Values)
                    result.Add(d.FileName + ":" + d.Line + ":" + d.Column + " [" + d.Severity + "] " + d.Message);
            }
            return result;
        }

        public static string GetActiveCodeFileName()
        {
            try
            {
                var ms = MainSim.Inst;
                var cw = ms != null ? fMainSimActiveCode?.GetValue(ms) as CodeWindow : null;
                if (cw != null && !string.IsNullOrEmpty(cw.fileName))
                    return cw.fileName + FileLanguages.ExtensionOf(cw.fileName);
            }
            catch { }
            return "main" + FileLanguages.ExtensionOf("main");
        }

        /// <summary>Polled from NativeStudioHost.Update() on the Unity main thread.</summary>
        public static void Tick()
        {
            CompletePendingPipelineOnMainThread();

            if (Time.unscaledTime >= nextPollTime)
            {
                nextPollTime = Time.unscaledTime + 0.35f;
                PollCommandFile();
                PollPolyglotWriteback();
                PollBreakpointsFile();
            }

            if (Time.unscaledTime >= nextDebugSyncTime)
            {
                nextDebugSyncTime = Time.unscaledTime + 1.0f;
                if (NativeStudioHost.ActiveScreen != StudioScreenKind.None)
                    ExportDebugState();
            }
        }

        // ------------------------------------------------------------------ #7 Compiler Diagnostics -> VS Code

        public static void ReportDiagnostic(string fileName, int line, int column, string message, string severity = "error")
        {
            if (string.IsNullOrWhiteSpace(fileName)) return;
            lock (diagLock)
            {
                activeDiagnostics[fileName] = new DiagEntry
                {
                    FileName = fileName,
                    Line = Math.Max(1, line),
                    Column = Math.Max(1, column),
                    Severity = severity ?? "error",
                    Message = CleanRichText(message ?? ""),
                    UpdatedUtc = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture)
                };
            }
            AppendBridgeEvent(severity ?? "error", fileName + ":" + Math.Max(1, line) + " " + CleanRichText(message ?? ""));
            WriteDiagnosticsFiles();
        }

        public static void ClearDiagnostic(string fileName)
        {
            if (string.IsNullOrWhiteSpace(fileName)) return;
            bool removed;
            lock (diagLock)
            {
                removed = activeDiagnostics.Remove(fileName);
            }
            if (removed) WriteDiagnosticsFiles();
        }

        private static void WriteDiagnosticsFiles()
        {
            try
            {
                string dir = GetBridgeDir();
                List<DiagEntry> list;
                lock (diagLock) list = activeDiagnostics.Values.ToList();

                // 1. Structured JSON
                var json = new StringBuilder();
                json.Append("[\n");
                for (int i = 0; i < list.Count; i++)
                {
                    var d = list[i];
                    json.Append("  {\"file\": \"").Append(EscapeJson(d.FileName))
                        .Append("\", \"line\": ").Append(d.Line)
                        .Append(", \"column\": ").Append(d.Column)
                        .Append(", \"severity\": \"").Append(EscapeJson(d.Severity))
                        .Append("\", \"message\": \"").Append(EscapeJson(d.Message))
                        .Append("\"}").Append(i + 1 < list.Count ? ",\n" : "\n");
                }
                json.Append("]\n");
                File.WriteAllText(Path.Combine(dir, "diagnostics.json"), json.ToString(), new UTF8Encoding(false));

                // 2. Standard gcc/VS Code problemMatcher format: filename:line:col: error: message
                var txt = new StringBuilder();
                foreach (var d in list)
                    txt.Append(d.FileName).Append(':').Append(d.Line).Append(':').Append(d.Column)
                       .Append(": ").Append(d.Severity).Append(": ").AppendLine(d.Message);
                File.WriteAllText(Path.Combine(dir, "diagnostics.txt"), txt.ToString(), new UTF8Encoding(false));
            }
            catch { }
        }

        // ------------------------------------------------------------------ #3 VS Code Command Watcher (Run / Stop / Pipeline / Sync)

        private static void PollCommandFile()
        {
            try
            {
                string cmdPath = Path.Combine(GetBridgeDir(), "command.json");
                if (!File.Exists(cmdPath)) return;

                string raw = File.ReadAllText(cmdPath);
                try { File.Delete(cmdPath); } catch { }
                if (string.IsNullOrWhiteSpace(raw)) return;

                string action = ExtractJsonString(raw, "action").ToLowerInvariant();
                string file = ExtractJsonString(raw, "file");

                switch (action)
                {
                    case "run":
                        RunFileOnDrone(file, out string runMsg);
                        LastStatusMessage = runMsg;
                        break;
                    case "stop":
                        StopDroneExecution(out string stopMsg);
                        LastStatusMessage = stopMsg;
                        break;
                    case "step":
                        StepDroneExecution(file, out string stepMsg);
                        LastStatusMessage = stepMsg;
                        break;
                    case "focus_game":
                        NativeStudioHost.OpenScreen(StudioScreenKind.None);
                        LastStatusMessage = "Focused full game window.";
                        break;
                    case "pipeline":
                        RunPolyglotPipeline(out string pipeMsg);
                        LastStatusMessage = pipeMsg;
                        break;
                    case "sync":
                        StudioWorkspaceSync.SyncAll(out string syncMsg);
                        LastStatusMessage = syncMsg;
                        break;
                    case "clear_logs":
                        ClearTerminalOutput();
                        LastStatusMessage = "Cleared farm output.";
                        break;
                }
            }
            catch (Exception ex)
            {
                Log.Warn("StudioBridgeService PollCommandFile failed: " + ex.Message);
            }
        }

        private static CodeWindow ResolveAndReloadCodeWindow(Workspace ws, string fileNameOrPath, out string fullFileName)
        {
            fullFileName = "main";
            string saveDir = StudioWorkspaceSync.GetActiveSaveDirectory();

            // Reload any open code windows whose files exist on disk so imported helpers are always fresh
            foreach (var cw in ws.codeWindows.Values)
            {
                if (cw == null || string.IsNullOrEmpty(cw.fileName) || cw.CodeInput == null) continue;
                try
                {
                    string ext = FileLanguages.ExtensionOf(cw.fileName);
                    string diskPath = Path.Combine(saveDir, cw.fileName + ext);
                    if (IsPathWithinDirectory(diskPath, saveDir) && File.Exists(diskPath))
                    {
                        string diskText = File.ReadAllText(diskPath).Replace("\r\n", "\n").Replace("\r", "\n");
                        if (!string.Equals(cw.CodeInput.text, diskText, StringComparison.Ordinal))
                        {
                            cw.CodeInput.text = diskText;
                            try { fCodeWindowDirty?.SetValue(cw, true); } catch { }
                        }
                    }
                }
                catch { }
            }

            string module = string.IsNullOrWhiteSpace(fileNameOrPath)
                ? null
                : Path.GetFileNameWithoutExtension(fileNameOrPath.Trim());

            CodeWindow target = null;
            if (!string.IsNullOrEmpty(module))
            {
                foreach (var cw in ws.codeWindows.Values)
                {
                    if (cw != null && string.Equals(cw.fileName, module, StringComparison.OrdinalIgnoreCase))
                    {
                        target = cw;
                        break;
                    }
                }
            }
            if (target == null)
            {
                foreach (var cw in ws.codeWindows.Values)
                {
                    if (cw != null && string.Equals(cw.fileName, "main", StringComparison.OrdinalIgnoreCase))
                    {
                        target = cw;
                        break;
                    }
                }
            }
            if (target == null)
                target = ws.codeWindows.Values.FirstOrDefault(w => w != null);

            if (target != null)
                fullFileName = target.fileName + FileLanguages.ExtensionOf(target.fileName);

            return target;
        }

        public static bool RunFileOnDrone(string fileNameOrPath, out string status)
        {
            status = "";
            try
            {
                var ms = MainSim.Inst;
                var ws = ms?.workspace;
                if (ms == null || ws == null || ws.codeWindows == null)
                {
                    status = "No active farm workspace loaded. Load a save in The Farmer Was Replaced first.";
                    AppendBridgeEvent("warn", status);
                    return false;
                }

                CodeWindow target = ResolveAndReloadCodeWindow(ws, fileNameOrPath, out string fullFileName);
                if (target == null)
                {
                    status = "No code window found for '" + (fileNameOrPath ?? "main") + "'.";
                    AppendBridgeEvent("error", status);
                    return false;
                }

                // Always stop any prior execution first so clicking Run restarts cleanly with fresh edits
                if (ms.IsExecuting())
                    ms.StopMainExecution();
                ms.StepByStepMode = false;

                try { fCodeWindowDirty?.SetValue(target, true); } catch { }
                ClearDiagnostic(fullFileName);

                Node syntaxTree = target.Parse();
                if (syntaxTree == null)
                {
                    string err = "";
                    try
                    {
                        var pex = fCodeWindowParseException?.GetValue(target) as Exception;
                        err = pex != null ? pex.Message : (fCodeWindowErrorString?.GetValue(target) as string ?? "");
                    }
                    catch { }
                    err = CleanRichText(err);
                    status = string.IsNullOrWhiteSpace(err)
                        ? ("Compile/parse error in " + fullFileName + ".")
                        : ("Compile error in " + fullFileName + ": " + err);
                    AppendBridgeEvent("error", status);
                    Log.Warn("[StudioBridge] " + status);
                    return false;
                }

                ms.StartMainExecution(target, syntaxTree);
                FarmSqliteEngine.Instance.RecordDroneAction(0, "vscode_run", 0, 0, target.fileName);
                status = "Running " + fullFileName + " on farm drone.";
                AppendBridgeEvent("run", status);
                Log.Info("[StudioBridge] " + status);
                return true;
            }
            catch (Exception ex)
            {
                status = "Run failed: " + ex.Message;
                AppendBridgeEvent("error", status);
                Log.Warn("[StudioBridge] " + status);
                return false;
            }
        }

        public static bool StepDroneExecution(string fileNameOrPath, out string status)
        {
            status = "";
            try
            {
                var ms = MainSim.Inst;
                var ws = ms?.workspace;
                if (ms == null || ws == null || ws.codeWindows == null)
                {
                    status = "No active farm workspace loaded.";
                    return false;
                }

                if (ms.IsExecuting())
                {
                    ms.StepByStepMode = true;
                    ms.NextExecutionStep();
                    status = "Stepped farm drone execution.";
                    AppendBridgeEvent("step", status);
                    return true;
                }

                CodeWindow target = ResolveAndReloadCodeWindow(ws, fileNameOrPath, out string fullFileName);
                if (target == null)
                {
                    status = "No code window found to step.";
                    return false;
                }

                try { fCodeWindowDirty?.SetValue(target, true); } catch { }
                Node syntaxTree = target.Parse();
                if (syntaxTree == null)
                {
                    status = "Compile error in " + fullFileName + " — cannot step.";
                    AppendBridgeEvent("error", status);
                    return false;
                }

                ms.StartMainExecution(target, syntaxTree);
                ms.StepByStepMode = true;
                status = "Started step-by-step execution on " + fullFileName + ".";
                AppendBridgeEvent("step", status);
                return true;
            }
            catch (Exception ex)
            {
                status = "Step failed: " + ex.Message;
                AppendBridgeEvent("error", status);
                return false;
            }
        }

        public static bool StopDroneExecution(out string status)
        {
            status = "";
            try
            {
                var ms = MainSim.Inst;
                if (ms == null) { status = "No active farm."; return false; }

                ms.StepByStepMode = false;
                ms.StopMainExecution();

                FarmSqliteEngine.Instance.RecordDroneAction(0, "vscode_stop", 0, 0, "stopped");
                status = "Stopped farm drone execution.";
                AppendBridgeEvent("stop", status);
                Log.Info("[StudioBridge] " + status);
                return true;
            }
            catch (Exception ex)
            {
                status = "Stop failed: " + ex.Message;
                AppendBridgeEvent("error", status);
                return false;
            }
        }

        // ------------------------------------------------------------------ #11 Combined SQL -> R -> Java Pipeline Runner

        public static bool RunPolyglotPipeline(out string status)
        {
            lock (pipelineLock)
            {
                if (pipelineRunning)
                {
                    status = "Pipeline is already running in background...";
                    LastStatusMessage = status;
                    return true;
                }
                pipelineRunning = true;
            }

            try
            {
                string saveDir = StudioWorkspaceSync.GetActiveSaveDirectory();
                int sqlCount = 0;

                // Stage 1: Execute any .sql files in saveDir against FarmSqliteEngine and publish summary to polyglot_bus
                foreach (var sqlFile in Directory.GetFiles(saveDir, "*.sql").OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
                {
                    string name = Path.GetFileName(sqlFile);
                    if (name.Equals("farm_queries.sql", StringComparison.OrdinalIgnoreCase) ||
                        name.Equals("farm_schema.sql", StringComparison.OrdinalIgnoreCase) ||
                        name.Equals("JavaFarmerSchema.sql", StringComparison.OrdinalIgnoreCase))
                        continue;

                    string sqlText = File.ReadAllText(sqlFile);
                    var res = FarmSqliteEngine.Instance.Execute(sqlText);
                    if (string.IsNullOrEmpty(res.Error))
                    {
                        sqlCount++;
                        string firstVal = (res.Rows.Count > 0 && res.Rows[0].Count > 0) ? res.Rows[0][0] : "";
                        FarmSqliteEngine.Instance.PublishPolyglot("pipeline", Path.GetFileNameWithoutExtension(sqlFile) + "_rows",
                            res.Rows.Count.ToString(CultureInfo.InvariantCulture), "sql");
                        FarmSqliteEngine.Instance.PublishPolyglot("pipeline", Path.GetFileNameWithoutExtension(sqlFile) + "_top",
                            firstVal, "sql");
                    }
                    else
                    {
                        ReportDiagnostic(name, 1, 1, res.Error, "error");
                    }
                }

                // Stage 2: Sync farm.sqlite so R scripts immediately see Stage 1 output, then run .R scripts off the main thread
                StudioWorkspaceSync.SyncAll(out _);
                var rFiles = Directory.GetFiles(saveDir, "*.R")
                    .Concat(Directory.GetFiles(saveDir, "*.r"))
                    .Where(f => !Path.GetFileName(f).Equals("farm.R", StringComparison.OrdinalIgnoreCase) &&
                                !Path.GetFileName(f).Equals("farm_builtins.R", StringComparison.OrdinalIgnoreCase))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
                    .ToList();

                string rscriptExe = FindRscriptExecutable();
                string rLib = StudioWorkspaceSync.GetBundledRLibraryDir();
                string rHome = StudioWorkspaceSync.GetBundledRHomeDir();

                if (rFiles.Count == 0 || string.IsNullOrEmpty(rscriptExe))
                {
                    lock (pipelineLock) pipelineRunning = false;
                    FinalizePipelineStage3(saveDir, sqlCount, rFiles.Count, out status);
                    return true;
                }

                // Execute R scripts asynchronously on ThreadPool so Unity never freezes during WaitForExit!
                int capturedSqlCount = sqlCount;
                ThreadPool.QueueUserWorkItem(_ =>
                {
                    int executedR = 0;
                    foreach (var rf in rFiles)
                    {
                        executedR++;
                        try
                        {
                            var psi = new System.Diagnostics.ProcessStartInfo
                            {
                                FileName = rscriptExe,
                                Arguments = "\"" + rf + "\"",
                                WorkingDirectory = saveDir,
                                UseShellExecute = false,
                                CreateNoWindow = true
                            };
                            if (!string.IsNullOrEmpty(rLib)) psi.EnvironmentVariables["R_LIBS_USER"] = rLib;
                            if (!string.IsNullOrEmpty(rHome)) psi.EnvironmentVariables["R_HOME"] = rHome;
                            using (var proc = System.Diagnostics.Process.Start(psi))
                            {
                                if (proc != null && !proc.WaitForExit(6000))
                                {
                                    try { proc.Kill(); } catch { }
                                    Log.Warn("[StudioBridge] Timed out running R script: " + Path.GetFileName(rf));
                                }
                            }
                        }
                        catch { }
                    }

                    lock (pipelineLock)
                    {
                        pendingPipelineSaveDir = saveDir;
                        pendingPipelineSqlCount = capturedSqlCount;
                        pendingPipelineRCount = executedR;
                        hasPendingPipelineCompletion = true;
                        pipelineRunning = false;
                    }
                });

                status = "Running pipeline (" + sqlCount + " SQL -> " + rFiles.Count + " R scripts)...";
                LastStatusMessage = status;
                return true;
            }
            catch (Exception ex)
            {
                lock (pipelineLock) pipelineRunning = false;
                status = "Pipeline error: " + ex.Message;
                LastStatusMessage = status;
                return false;
            }
        }

        private static void CompletePendingPipelineOnMainThread()
        {
            string saveDir;
            int sqlCount;
            int rCount;
            lock (pipelineLock)
            {
                if (!hasPendingPipelineCompletion) return;
                hasPendingPipelineCompletion = false;
                saveDir = pendingPipelineSaveDir;
                sqlCount = pendingPipelineSqlCount;
                rCount = pendingPipelineRCount;
            }
            FinalizePipelineStage3(saveDir, sqlCount, rCount, out _);
        }

        private static void FinalizePipelineStage3(string saveDir, int sqlCount, int rCount, out string status)
        {
            // Ingest any writeback produced by Stage 2 R scripts immediately
            PollPolyglotWriteback();

            string javaTarget = null;
            try
            {
                var javaFiles = Directory.GetFiles(saveDir, "*.java")
                    .Where(f => !Path.GetFileName(f).Equals("JavaFarmerApi.java", StringComparison.OrdinalIgnoreCase) &&
                                !Path.GetFileName(f).Equals("FarmBuiltins.java", StringComparison.OrdinalIgnoreCase))
                    .OrderBy(f => Path.GetFileNameWithoutExtension(f).Equals("main", StringComparison.OrdinalIgnoreCase) ? 0 : 1)
                    .ThenBy(f => f, StringComparer.OrdinalIgnoreCase)
                    .ToList();

                if (javaFiles.Count > 0)
                {
                    javaTarget = Path.GetFileName(javaFiles[0]);
                    RunFileOnDrone(javaTarget, out _);
                }
            }
            catch { }

            StudioWorkspaceSync.SyncAllAsync();
            status = "Pipeline complete: " + sqlCount + " SQL -> " + rCount + " R -> " + (javaTarget ?? "no .java file");
            LastStatusMessage = status;
            Log.Info("[StudioBridge] " + status);
        }

        private static string FindRscriptExecutable()
        {
            string bundled = StudioWorkspaceSync.GetBundledRscriptPath();
            if (!string.IsNullOrEmpty(bundled) && File.Exists(bundled)) return bundled;
            string envPath = Environment.GetEnvironmentVariable("PATH") ?? "";
            foreach (var dir in envPath.Split(Path.PathSeparator))
            {
                if (string.IsNullOrWhiteSpace(dir)) continue;
                try
                {
                    string c1 = Path.Combine(dir.Trim(), "Rscript.exe");
                    if (File.Exists(c1)) return c1;
                    string c2 = Path.Combine(dir.Trim(), "Rscript");
                    if (File.Exists(c2)) return c2;
                }
                catch { }
            }
            return null;
        }

        // ------------------------------------------------------------------ #4 Two-Way Writeback (RStudio / Beekeeper -> polyglot_bus)

        private static void PollPolyglotWriteback()
        {
            try
            {
                string dir = GetBridgeDir();

                // 1. JSON writeback: [{"channel":"r","key":"best_crop","value":"Carrot","source":"rstudio"}, ...]
                string jsonPath = Path.Combine(dir, "polyglot_writeback.json");
                if (File.Exists(jsonPath))
                {
                    DateTime mtime = File.GetLastWriteTimeUtc(jsonPath);
                    if (mtime > lastWritebackJsonUtc)
                    {
                        lastWritebackJsonUtc = mtime;
                        string raw = File.ReadAllText(jsonPath);
                        foreach (string block in ExtractTopLevelJsonObjects(raw))
                        {
                            string ch = ExtractJsonString(block, "channel");
                            string key = ExtractJsonString(block, "key");
                            string val = ExtractJsonString(block, "value");
                            string src = ExtractJsonString(block, "source");
                            if (!string.IsNullOrEmpty(key))
                                FarmSqliteEngine.Instance.PublishPolyglot(
                                    string.IsNullOrEmpty(ch) ? "studio" : ch,
                                    key, val,
                                    string.IsNullOrEmpty(src) ? "rstudio" : src);
                        }
                    }
                }

                // 2. CSV writeback: channel,key,value,source (RFC-4180 quoted CSV support)
                string csvPath = Path.Combine(dir, "polyglot_writeback.csv");
                if (File.Exists(csvPath))
                {
                    DateTime mtime = File.GetLastWriteTimeUtc(csvPath);
                    if (mtime > lastWritebackCsvUtc)
                    {
                        lastWritebackCsvUtc = mtime;
                        var lines = File.ReadAllLines(csvPath);
                        for (int i = 1; i < lines.Length; i++)
                        {
                            if (string.IsNullOrWhiteSpace(lines[i])) continue;
                            var parts = ParseCsvLine(lines[i]);
                            if (parts.Count < 3) continue;
                            string ch = parts[0].Trim();
                            string key = parts[1].Trim();
                            string val = parts[2].Trim();
                            string src = parts.Count >= 4 && !string.IsNullOrWhiteSpace(parts[3]) ? parts[3].Trim() : "beekeeper";
                            if (!string.IsNullOrEmpty(key))
                                FarmSqliteEngine.Instance.PublishPolyglot(ch, key, val, src);
                        }
                    }
                }
            }
            catch { }
        }

        // ------------------------------------------------------------------ #23 Breakpoint & Call Stack Sync

        private static void PollBreakpointsFile()
        {
            try
            {
                string bpPath = Path.Combine(GetBridgeDir(), "breakpoints.json");
                if (!File.Exists(bpPath)) return;
                DateTime mtime = File.GetLastWriteTimeUtc(bpPath);
                if (mtime <= lastBreakpointsUtc) return;
                lastBreakpointsUtc = mtime;

                var ws = MainSim.Inst?.workspace;
                if (ws == null || ws.codeWindows == null || fCodeWindowBreakpointPanel == null || fBreakPointPanelLines == null) return;

                string raw = File.ReadAllText(bpPath);
                // Format: {"main.java": [4, 9], "farm.R": [3]}
                foreach (Match m in Regex.Matches(raw, @"""([^""]+)""\s*:\s*\[([^\]]*)\]"))
                {
                    string mod = Path.GetFileNameWithoutExtension(m.Groups[1].Value);
                    var lines = new List<int>();
                    foreach (Match num in Regex.Matches(m.Groups[2].Value, @"\d+"))
                        if (int.TryParse(num.Value, out int ln) && ln > 0 && !lines.Contains(ln - 1)) lines.Add(ln - 1);
                    lines.Sort();

                    foreach (var cw in ws.codeWindows.Values)
                    {
                        if (cw != null && string.Equals(cw.fileName, mod, StringComparison.OrdinalIgnoreCase))
                        {
                            var panel = fCodeWindowBreakpointPanel.GetValue(cw);
                            if (panel != null && fBreakPointPanelLines.GetValue(panel) is List<int> list)
                            {
                                list.Clear();
                                list.AddRange(lines);
                            }
                        }
                    }
                }
            }
            catch { }
        }

        private static void ExportDebugState()
        {
            try
            {
                var ms = MainSim.Inst;
                if (ms == null) return;

                string callStack = "";
                try
                {
                    var frames = ms.GetCallStack();
                    if (frames != null && frames.Count > 0)
                    {
                        var names = new List<string>(frames.Count);
                        foreach (var f in frames)
                        {
                            string fn = f.func != null ? f.func.ToString() : "frame";
                            names.Add(fn);
                        }
                        callStack = string.Join(" -> ", names);
                    }
                }
                catch { }

                var body = new StringBuilder();
                body.Append("  \"call_stack\": \"").Append(EscapeJson(CleanRichText(callStack))).AppendLine("\",");
                body.AppendLine("  \"breakpoints\": {");

                var ws = ms.workspace;
                if (ws != null && ws.codeWindows != null && fCodeWindowBreakpointPanel != null && fBreakPointPanelLines != null)
                {
                    var entries = new List<string>();
                    foreach (var cw in ws.codeWindows.Values)
                    {
                        if (cw == null || string.IsNullOrEmpty(cw.fileName)) continue;
                        var panel = fCodeWindowBreakpointPanel.GetValue(cw);
                        if (panel != null && fBreakPointPanelLines.GetValue(panel) is List<int> list && list.Count > 0)
                        {
                            string fname = cw.fileName + FileLanguages.ExtensionOf(cw.fileName);
                            entries.Add("    \"" + EscapeJson(fname) + "\": [" + string.Join(", ", list.Select(x => x + 1).OrderBy(x => x)) + "]");
                        }
                    }
                    body.AppendLine(string.Join(",\n", entries));
                }

                body.AppendLine("  }");

                string payloadKey = body.ToString();
                if (string.Equals(payloadKey, lastExportedDebugPayload, StringComparison.Ordinal))
                    return;
                lastExportedDebugPayload = payloadKey;

                var sb = new StringBuilder();
                sb.AppendLine("{");
                sb.Append("  \"updated_utc\": \"").Append(DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture)).AppendLine("\",");
                sb.Append(payloadKey);
                sb.AppendLine("}");
                File.WriteAllText(Path.Combine(GetBridgeDir(), "debug_state.json"), sb.ToString(), new UTF8Encoding(false));
            }
            catch { }
        }

        // ------------------------------------------------------------------ Helpers

        public static bool IsPathWithinDirectory(string candidatePath, string rootDir)
        {
            if (string.IsNullOrWhiteSpace(candidatePath) || string.IsNullOrWhiteSpace(rootDir)) return false;
            try
            {
                string fullRoot = Path.GetFullPath(rootDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                    + Path.DirectorySeparatorChar;
                string fullCandidate = Path.GetFullPath(candidatePath);
                return fullCandidate.StartsWith(fullRoot, StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
        }

        public static List<string> ParseCsvLine(string line)
        {
            var fields = new List<string>();
            if (line == null) return fields;
            var cur = new StringBuilder();
            bool inQuotes = false;
            for (int i = 0; i < line.Length; i++)
            {
                char c = line[i];
                if (inQuotes)
                {
                    if (c == '"')
                    {
                        if (i + 1 < line.Length && line[i + 1] == '"')
                        {
                            cur.Append('"');
                            i++;
                        }
                        else
                        {
                            inQuotes = false;
                        }
                    }
                    else
                    {
                        cur.Append(c);
                    }
                }
                else
                {
                    if (c == '"')
                    {
                        inQuotes = true;
                    }
                    else if (c == ',')
                    {
                        fields.Add(cur.ToString());
                        cur.Clear();
                    }
                    else
                    {
                        cur.Append(c);
                    }
                }
            }
            fields.Add(cur.ToString());
            return fields;
        }

        public static List<string> ExtractTopLevelJsonObjects(string raw)
        {
            var objects = new List<string>();
            if (string.IsNullOrEmpty(raw)) return objects;
            bool inStr = false;
            int depth = 0;
            int start = -1;
            for (int i = 0; i < raw.Length; i++)
            {
                char c = raw[i];
                if (inStr)
                {
                    if (c == '\\') { i++; continue; }
                    if (c == '"') inStr = false;
                    continue;
                }
                if (c == '"') { inStr = true; continue; }
                if (c == '{')
                {
                    if (depth == 0) start = i;
                    depth++;
                }
                else if (c == '}')
                {
                    if (depth > 0)
                    {
                        depth--;
                        if (depth == 0 && start >= 0)
                        {
                            objects.Add(raw.Substring(start + 1, i - start - 1));
                            start = -1;
                        }
                    }
                }
            }
            return objects;
        }

        public static string ExtractJsonString(string json, string key)
        {
            var m = Regex.Match(json ?? "", "\"" + Regex.Escape(key) + "\"\\s*:\\s*\"((?:[^\"\\\\]|\\\\.)*)\"");
            if (m.Success) return UnescapeJsonString(m.Groups[1].Value);
            var numMatch = Regex.Match(json ?? "", "\"" + Regex.Escape(key) + "\"\\s*:\\s*([-0-9.]+)");
            return numMatch.Success ? numMatch.Groups[1].Value : "";
        }

        public static string UnescapeJsonString(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            var sb = new StringBuilder(s.Length);
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c == '\\' && i + 1 < s.Length)
                {
                    char next = s[++i];
                    switch (next)
                    {
                        case '"': sb.Append('"'); break;
                        case '\\': sb.Append('\\'); break;
                        case '/': sb.Append('/'); break;
                        case 'b': sb.Append('\b'); break;
                        case 'f': sb.Append('\f'); break;
                        case 'n': sb.Append('\n'); break;
                        case 'r': sb.Append('\r'); break;
                        case 't': sb.Append('\t'); break;
                        case 'u':
                            if (i + 4 < s.Length && int.TryParse(s.Substring(i + 1, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int code))
                            {
                                sb.Append((char)code);
                                i += 4;
                            }
                            else sb.Append("\\u");
                            break;
                        default: sb.Append(next); break;
                    }
                }
                else
                {
                    sb.Append(c);
                }
            }
            return sb.ToString();
        }

        private static string CleanRichText(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return Regex.Replace(s, "<[^>]+>", "").Trim();
        }

        private static string EscapeJson(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return s.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\r", "\\r").Replace("\n", "\\n").Replace("\t", "\\t");
        }
    }
}
