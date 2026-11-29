// Loopback-only (127.0.0.1) Live Farm Viewport & Interactive Terminal Bridge Server.
// Streams live 3D Camera.main JPEG frames (~18 FPS on demand, 0% overhead when closed),
// live farm telemetry/inventory/drone output, and synchronous Run/Stop/Step/SQL/Focus commands
// directly to the built-in "The Farmer Was Replaced" VS Code bottom panel.
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using JavaFarmer.Plugin.Sql;
using UnityEngine;

namespace JavaFarmer.Plugin.NativeUI
{
    public static class LiveFarmBridgeServer
    {
        public sealed class ParsedHttpRequest
        {
            public string Method;
            public string Path;
            public Dictionary<string, string> Query = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            public Dictionary<string, string> Headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            public string Body;
        }

        private sealed class PendingCommand
        {
            public string Action;
            public string File;
            public string Sql;
            public readonly ManualResetEventSlim Done = new ManualResetEventSlim(false);
            public bool Ok;
            public string Message;
            public string Output;
        }

        private const int MaxRequestBytes = 65536;
        private const int MaxConcurrentClients = 4;
        private const float FrameCaptureIntervalSec = 0.055f; // ~18 FPS while panel is visible
        private const float FrameActiveWindowSec = 2.0f;

        private static readonly object serverLock = new object();
        private static readonly object frameLock = new object();
        private static readonly ConcurrentQueue<PendingCommand> pendingCommands = new ConcurrentQueue<PendingCommand>();
        private static readonly SemaphoreSlim clientGate = new SemaphoreSlim(MaxConcurrentClients, MaxConcurrentClients);

        private static TcpListener listener;
        private static Thread acceptThread;
        private static volatile bool running;
        private static int boundPort;
        private static string sessionToken = "";

        private static byte[] latestFrameJpg;
        private static long lastFrameRequestTicksUtc;
        private static int requestedWidth = 640;
        private static int requestedHeight = 360;
        private static float nextFrameCaptureTime;

        private static RenderTexture captureRt;
        private static Texture2D captureTex;
        private static int captureRtW;
        private static int captureRtH;

        private static readonly object stateLock = new object();
        private static string cachedStateJson = "";
        private static long lastStateRequestTicksUtc;
        private static float nextStateSnapshotTime;

        private static bool encodeMethodResolved;
        private static MethodInfo mImageConversionEncodeToJpg;
        private static MethodInfo mTextureEncodeToJpg;

        public static int Port => boundPort;
        public static bool IsRunning => running && boundPort > 0;
        public static bool HasRecentFrameSubscriber =>
            (DateTime.UtcNow.Ticks - Interlocked.Read(ref lastFrameRequestTicksUtc)) < TimeSpan.FromSeconds(FrameActiveWindowSec).Ticks;
        public static bool HasRecentStateSubscriber =>
            (DateTime.UtcNow.Ticks - Interlocked.Read(ref lastStateRequestTicksUtc)) < TimeSpan.FromSeconds(4.0).Ticks;

        public static void EnsureStarted()
        {
            lock (serverLock)
            {
                if (running && listener != null && boundPort > 0) return;

                try
                {
                    sessionToken = GenerateSessionToken();
                    listener = new TcpListener(IPAddress.Loopback, 0);
                    listener.Start(8);
                    boundPort = ((IPEndPoint)listener.LocalEndpoint).Port;
                    running = true;

                    acceptThread = new Thread(AcceptLoop)
                    {
                        IsBackground = true,
                        Name = "JavaFarmer-LiveBridge"
                    };
                    acceptThread.Start();

                    WriteConnectionFile(StudioWorkspaceSync.GetActiveSaveDirectory());
                    Log.Info("[LiveBridge] Listening on 127.0.0.1:" + boundPort + " for VS Code Farm Terminal panel.");
                }
                catch (Exception ex)
                {
                    running = false;
                    boundPort = 0;
                    Log.Warn("[LiveBridge] Could not start loopback bridge: " + ex.Message);
                }
            }
        }

        public static void Stop()
        {
            lock (serverLock)
            {
                running = false;
                try { listener?.Stop(); } catch { }
                listener = null;
                boundPort = 0;
            }
            DisposeCaptureResources();
        }

        public static void WriteConnectionFile(string saveDir)
        {
            if (string.IsNullOrWhiteSpace(saveDir) || boundPort <= 0 || string.IsNullOrEmpty(sessionToken))
                return;
            try
            {
                string dir = Path.Combine(saveDir, ".javafarmer");
                Directory.CreateDirectory(dir);
                string path = Path.Combine(dir, "live_bridge.json");
                string json = "{\n  \"host\": \"127.0.0.1\",\n  \"port\": " + boundPort.ToString(CultureInfo.InvariantCulture)
                    + ",\n  \"token\": \"" + sessionToken + "\"\n}\n";
                if (!File.Exists(path) || !string.Equals(File.ReadAllText(path), json, StringComparison.Ordinal))
                    File.WriteAllText(path, json, new UTF8Encoding(false));
            }
            catch { }
        }

        /// <summary>Executes queued HTTP /cmd actions safely on Unity's main thread.</summary>
        public static void ProcessPendingCommandsOnMainThread()
        {
            int budget = 8;
            bool ranAny = false;
            while (budget-- > 0 && pendingCommands.TryDequeue(out var cmd))
            {
                ranAny = true;
                try
                {
                    ExecuteCommandOnMainThread(cmd);
                }
                catch (Exception ex)
                {
                    cmd.Ok = false;
                    cmd.Message = "Command error: " + ex.Message;
                }
                finally
                {
                    cmd.Done.Set();
                }
            }

            if (ranAny)
                RefreshStateSnapshotOnMainThread(force: true);
        }

        /// <summary>
        /// Refreshes the cached /state JSON safely on Unity's main thread so ThreadPool HTTP workers
        /// never touch UnityEngine / MainSim / OptionHolder APIs off the main thread.
        /// </summary>
        public static void RefreshStateSnapshotOnMainThread(bool force = false)
        {
            if (!running) return;
            if (!force)
            {
                bool active = HasRecentStateSubscriber || HasRecentFrameSubscriber || NativeStudioHost.ActiveScreen != StudioScreenKind.None;
                if (!active && !string.IsNullOrEmpty(cachedStateJson)) return;
                if (Time.unscaledTime < nextStateSnapshotTime) return;
            }
            nextStateSnapshotTime = Time.unscaledTime + 0.25f;

            string json = BuildLiveStateJson();
            lock (stateLock)
            {
                cachedStateJson = json;
            }
        }

        private static byte[] EncodeTextureToJpgSafe(Texture2D tex, int quality)
        {
            if (tex == null) return null;
            if (!encodeMethodResolved)
            {
                encodeMethodResolved = true;
                try
                {
                    var imgConv = Type.GetType("UnityEngine.ImageConversion, UnityEngine.ImageConversionModule")
                        ?? Type.GetType("UnityEngine.ImageConversion, UnityEngine");
                    if (imgConv != null)
                        mImageConversionEncodeToJpg = imgConv.GetMethod("EncodeToJPG", BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(Texture2D), typeof(int) }, null);
                }
                catch { }
                try
                {
                    mTextureEncodeToJpg = typeof(Texture2D).GetMethod("EncodeToJPG", BindingFlags.Public | BindingFlags.Instance, null, new[] { typeof(int) }, null);
                }
                catch { }
            }

            if (mImageConversionEncodeToJpg != null)
                return mImageConversionEncodeToJpg.Invoke(null, new object[] { tex, quality }) as byte[];
            if (mTextureEncodeToJpg != null)
                return mTextureEncodeToJpg.Invoke(tex, new object[] { quality }) as byte[];
            return null;
        }

        private static Camera FindBestFarmCamera()
        {
            Camera cam = Camera.main;
            if (cam != null && cam.enabled) return cam;

            try
            {
                var all = Camera.allCameras;
                if (all != null)
                {
                    Camera fallback = null;
                    for (int i = 0; i < all.Length; i++)
                    {
                        var c = all[i];
                        if (c == null || !c.enabled || c.targetTexture != null) continue;
                        if (c.name != null && c.name.IndexOf("ui", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            if (fallback == null) fallback = c;
                            continue;
                        }
                        return c;
                    }
                    if (fallback != null) return fallback;
                }
            }
            catch { }
            return cam;
        }

        /// <summary>
        /// Captures a live JPEG frame from Unity Camera.main in LateUpdate ONLY when the VS Code
        /// Farm Terminal panel actively polled /frame.jpg within the last 2 seconds (0% idle cost).
        /// </summary>
        public static void CaptureFrameIfRequestedOnMainThread()
        {
            if (!running || !HasRecentFrameSubscriber) return;
            if (Time.unscaledTime < nextFrameCaptureTime) return;
            nextFrameCaptureTime = Time.unscaledTime + FrameCaptureIntervalSec;

            Camera cam = FindBestFarmCamera();
            if (cam == null) return;

            var dims = ClampFrameDimensions(requestedWidth, requestedHeight);
            int w = dims.Width;
            int h = dims.Height;

            try
            {
                if (captureRt == null || captureRtW != w || captureRtH != h)
                {
                    DisposeCaptureResources();
                    captureRt = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32);
                    captureRt.Create();
                    captureTex = new Texture2D(w, h, TextureFormat.RGB24, false);
                    captureRtW = w;
                    captureRtH = h;
                }

                RenderTexture prevCamTarget = cam.targetTexture;
                RenderTexture prevActive = RenderTexture.active;
                try
                {
                    cam.targetTexture = captureRt;
                    cam.Render();
                    RenderTexture.active = captureRt;
                    captureTex.ReadPixels(new Rect(0, 0, w, h), 0, 0, false);
                    captureTex.Apply(false, false);
                    byte[] jpg = EncodeTextureToJpgSafe(captureTex, 72);
                    if (jpg != null && jpg.Length > 0)
                    {
                        lock (frameLock)
                        {
                            latestFrameJpg = jpg;
                        }
                    }
                }
                finally
                {
                    cam.targetTexture = prevCamTarget;
                    RenderTexture.active = prevActive;
                }
            }
            catch { }
        }

        private static void DisposeCaptureResources()
        {
            try
            {
                if (captureRt != null)
                {
                    captureRt.Release();
                    UnityEngine.Object.Destroy(captureRt);
                    captureRt = null;
                }
            }
            catch { }
            try
            {
                if (captureTex != null)
                {
                    UnityEngine.Object.Destroy(captureTex);
                    captureTex = null;
                }
            }
            catch { }
            captureRtW = 0;
            captureRtH = 0;
        }

        private static void ExecuteCommandOnMainThread(PendingCommand cmd)
        {
            string action = (cmd.Action ?? "").Trim().ToLowerInvariant();
            switch (action)
            {
                case "run":
                    cmd.Ok = StudioBridgeService.RunFileOnDrone(cmd.File, out cmd.Message);
                    cmd.Output = StudioBridgeService.GetLiveGameOutput();
                    break;
                case "stop":
                    cmd.Ok = StudioBridgeService.StopDroneExecution(out cmd.Message);
                    cmd.Output = StudioBridgeService.GetLiveGameOutput();
                    break;
                case "step":
                    cmd.Ok = StudioBridgeService.StepDroneExecution(cmd.File, out cmd.Message);
                    cmd.Output = StudioBridgeService.GetLiveGameOutput();
                    break;
                case "focus_game":
                    NativeStudioHost.OpenScreen(StudioScreenKind.None);
                    cmd.Ok = true;
                    cmd.Message = "Focused full The Farmer Was Replaced window.";
                    break;
                case "sync":
                    cmd.Ok = StudioWorkspaceSync.SyncAll(out cmd.Message);
                    break;
                case "pipeline":
                    cmd.Ok = StudioBridgeService.RunPolyglotPipeline(out cmd.Message);
                    break;
                case "clear_logs":
                    StudioBridgeService.ClearTerminalOutput();
                    cmd.Ok = true;
                    cmd.Message = "Cleared farm terminal output.";
                    break;
                case "sql":
                    if (string.IsNullOrWhiteSpace(cmd.Sql))
                    {
                        cmd.Ok = false;
                        cmd.Message = "SQL query is empty.";
                    }
                    else
                    {
                        try { FarmSqliteEngine.Instance.RefreshFromLiveGame(force: true); } catch { }
                        var res = FarmSqliteEngine.Instance.Execute(cmd.Sql);
                        if (!string.IsNullOrEmpty(res.Error))
                        {
                            cmd.Ok = false;
                            cmd.Message = res.Error;
                        }
                        else
                        {
                            cmd.Ok = true;
                            cmd.Message = res.Rows.Count + " row(s)";
                            cmd.Output = FormatSqlTable(res);
                            StudioBridgeService.AppendBridgeEvent("sql", cmd.Sql.Trim() + " -> " + cmd.Message);
                        }
                    }
                    break;
                default:
                    cmd.Ok = false;
                    cmd.Message = "Unknown action: " + action;
                    break;
            }
        }

        private static string FormatSqlTable(SqlQueryResult res)
        {
            if (res == null || res.Columns == null || res.Columns.Count == 0)
                return res?.Message ?? "(ok)";

            var sb = new StringBuilder();
            sb.AppendLine(string.Join(" | ", res.Columns));
            sb.AppendLine(new string('-', Math.Min(72, Math.Max(12, res.Columns.Count * 12))));
            int maxRows = Math.Min(res.Rows.Count, 40);
            for (int r = 0; r < maxRows; r++)
                sb.AppendLine(string.Join(" | ", res.Rows[r]));
            if (res.Rows.Count > maxRows)
                sb.AppendLine("... (" + (res.Rows.Count - maxRows) + " more rows)");
            return sb.ToString().TrimEnd();
        }

        // ------------------------------------------------------------------ TCP Accept & HTTP/1.1 Handling

        private static void AcceptLoop()
        {
            while (running)
            {
                TcpClient client = null;
                try
                {
                    client = listener?.AcceptTcpClient();
                }
                catch
                {
                    if (!running) break;
                    Thread.Sleep(50);
                    continue;
                }

                if (client == null) continue;
                if (!clientGate.Wait(0))
                {
                    try { client.Close(); } catch { }
                    continue;
                }

                ThreadPool.QueueUserWorkItem(_ =>
                {
                    try
                    {
                        HandleClient(client);
                    }
                    catch { }
                    finally
                    {
                        try { client.Close(); } catch { }
                        clientGate.Release();
                    }
                });
            }
        }

        private static void HandleClient(TcpClient client)
        {
            client.ReceiveTimeout = 3000;
            client.SendTimeout = 3000;

            using (var stream = client.GetStream())
            {
                string rawReq = ReadHttpRequestString(stream);
                if (string.IsNullOrEmpty(rawReq)) return;

                var req = ParseHttpRequest(rawReq);
                if (req == null)
                {
                    WriteBytes(stream, BuildHttpResponse(400, "Bad Request", "application/json", Encoding.UTF8.GetBytes("{\"error\":\"bad_request\"}")));
                    return;
                }

                // Enforce cryptographic per-session token on every route
                string providedToken = "";
                if (req.Headers.TryGetValue("X-JavaFarmer-Token", out var hdrTok) && !string.IsNullOrEmpty(hdrTok))
                    providedToken = hdrTok.Trim();
                else if (req.Query.TryGetValue("token", out var qryTok) && !string.IsNullOrEmpty(qryTok))
                    providedToken = qryTok.Trim();

                if (!ConstantTimeEquals(providedToken, sessionToken))
                {
                    WriteBytes(stream, BuildHttpResponse(401, "Unauthorized", "application/json", Encoding.UTF8.GetBytes("{\"error\":\"unauthorized\"}")));
                    return;
                }

                if (req.Method == "GET" && req.Path == "/frame.jpg")
                {
                    if (req.Query.TryGetValue("w", out var ws) && int.TryParse(ws, out int w) &&
                        req.Query.TryGetValue("h", out var hs) && int.TryParse(hs, out int h))
                    {
                        var clamped = ClampFrameDimensions(w, h);
                        requestedWidth = clamped.Width;
                        requestedHeight = clamped.Height;
                    }
                    Interlocked.Exchange(ref lastFrameRequestTicksUtc, DateTime.UtcNow.Ticks);

                    byte[] jpg;
                    lock (frameLock) jpg = latestFrameJpg;
                    if (jpg == null || jpg.Length == 0)
                    {
                        WriteBytes(stream, BuildHttpResponse(204, "No Content", "image/jpeg", Array.Empty<byte>()));
                        return;
                    }
                    WriteBytes(stream, BuildHttpResponse(200, "OK", "image/jpeg", jpg));
                    return;
                }

                if (req.Method == "GET" && req.Path == "/state")
                {
                    Interlocked.Exchange(ref lastStateRequestTicksUtc, DateTime.UtcNow.Ticks);
                    string json;
                    lock (stateLock) json = cachedStateJson;
                    if (string.IsNullOrEmpty(json))
                        json = FormatStateJson(false, false, "main", "Save0", 1, 0, 0, 1, null, "", null, null);
                    WriteBytes(stream, BuildHttpResponse(200, "OK", "application/json; charset=utf-8", Encoding.UTF8.GetBytes(json)));
                    return;
                }

                if (req.Method == "POST" && req.Path == "/cmd")
                {
                    var cmd = new PendingCommand
                    {
                        Action = StudioBridgeService.ExtractJsonString(req.Body ?? "", "action"),
                        File = StudioBridgeService.ExtractJsonString(req.Body ?? "", "file"),
                        Sql = StudioBridgeService.ExtractJsonString(req.Body ?? "", "sql")
                    };
                    pendingCommands.Enqueue(cmd);
                    bool signaled = cmd.Done.Wait(2500);
                    string respJson = signaled
                        ? FormatCommandResponseJson(cmd.Ok, cmd.Message, cmd.Output)
                        : FormatCommandResponseJson(false, "Timed out waiting for Unity main thread.", "");
                    WriteBytes(stream, BuildHttpResponse(signaled ? 200 : 504, signaled ? "OK" : "Gateway Timeout",
                        "application/json; charset=utf-8", Encoding.UTF8.GetBytes(respJson)));
                    return;
                }

                WriteBytes(stream, BuildHttpResponse(404, "Not Found", "application/json", Encoding.UTF8.GetBytes("{\"error\":\"not_found\"}")));
            }
        }

        private static string ReadHttpRequestString(NetworkStream stream)
        {
            var buf = new byte[4096];
            using (var ms = new MemoryStream())
            {
                int headerEnd = -1;
                int contentLength = 0;

                while (ms.Length < MaxRequestBytes)
                {
                    int n = stream.Read(buf, 0, Math.Min(buf.Length, MaxRequestBytes - (int)ms.Length));
                    if (n <= 0) break;
                    ms.Write(buf, 0, n);

                    byte[] cur = ms.ToArray();
                    if (headerEnd < 0)
                    {
                        headerEnd = FindHeaderTerminator(cur);
                        if (headerEnd >= 0)
                        {
                            string headerBlock = Encoding.UTF8.GetString(cur, 0, headerEnd);
                            contentLength = ParseContentLength(headerBlock);
                            if (contentLength < 0 || headerEnd + 4 + contentLength > MaxRequestBytes)
                                return null;
                        }
                    }

                    if (headerEnd >= 0 && cur.Length >= headerEnd + 4 + contentLength)
                        break;
                }

                return Encoding.UTF8.GetString(ms.ToArray());
            }
        }

        private static int FindHeaderTerminator(byte[] data)
        {
            for (int i = 0; i + 3 < data.Length; i++)
            {
                if (data[i] == '\r' && data[i + 1] == '\n' && data[i + 2] == '\r' && data[i + 3] == '\n')
                    return i;
            }
            return -1;
        }

        private static int ParseContentLength(string headers)
        {
            foreach (var line in headers.Split('\n'))
            {
                int idx = line.IndexOf(':');
                if (idx <= 0) continue;
                if (line.Substring(0, idx).Trim().Equals("Content-Length", StringComparison.OrdinalIgnoreCase))
                {
                    if (int.TryParse(line.Substring(idx + 1).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int len))
                        return len;
                }
            }
            return 0;
        }

        private static void WriteBytes(NetworkStream stream, byte[] bytes)
        {
            stream.Write(bytes, 0, bytes.Length);
            stream.Flush();
        }

        // ------------------------------------------------------------------ Live State Snapshot

        private static string BuildLiveStateJson()
        {
            bool isRunning = false;
            bool stepMode = false;
            string activeFile = "main";
            string saveName = StudioWorkspaceSync.GetActiveSaveName();
            int worldSize = 1;
            int droneX = 0;
            int droneY = 0;
            int droneCount = 1;
            var resources = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);

            try
            {
                var ms = MainSim.Inst;
                if (ms != null)
                {
                    isRunning = ms.IsExecuting();
                    stepMode = ms.StepByStepMode;
                    activeFile = StudioBridgeService.GetActiveCodeFileName();
                }

                var snap = FarmSqliteEngine.Instance.LiveSnapshotProvider?.Invoke();
                if (snap != null)
                {
                    if (!string.IsNullOrEmpty(snap.SaveName)) saveName = snap.SaveName;
                    worldSize = Math.Max(1, snap.WorldSize);
                    if (snap.Drones != null && snap.Drones.Count > 0)
                    {
                        droneCount = snap.Drones.Count;
                        droneX = snap.Drones[0].X;
                        droneY = snap.Drones[0].Y;
                    }
                    if (snap.Resources != null)
                    {
                        foreach (var kv in snap.Resources)
                            resources[kv.Key] = kv.Value;
                    }
                }
            }
            catch { }

            string liveOutput = StudioBridgeService.GetLiveGameOutput();
            var events = StudioBridgeService.GetRecentBridgeEvents();
            var diags = StudioBridgeService.GetActiveDiagnosticMessages();

            return FormatStateJson(isRunning, stepMode, activeFile, saveName, worldSize, droneX, droneY, droneCount,
                resources, liveOutput, events, diags);
        }

        // ------------------------------------------------------------------ Pure Testable Helpers

        public static (int Width, int Height) ClampFrameDimensions(int requestedW, int requestedH)
        {
            int w = requestedW <= 0 ? 640 : Math.Max(320, Math.Min(960, requestedW));
            int h = requestedH <= 0 ? 360 : Math.Max(180, Math.Min(540, requestedH));
            // Keep dimensions even for clean JPEG macroblocks
            w &= ~1;
            h &= ~1;
            return (w, h);
        }

        public static string GenerateSessionToken()
        {
            byte[] bytes = new byte[32];
            using (var rng = RandomNumberGenerator.Create())
                rng.GetBytes(bytes);
            var sb = new StringBuilder(64);
            for (int i = 0; i < bytes.Length; i++)
                sb.Append(bytes[i].ToString("x2", CultureInfo.InvariantCulture));
            return sb.ToString();
        }

        public static bool ConstantTimeEquals(string a, string b)
        {
            if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b)) return false;
            byte[] ba = Encoding.UTF8.GetBytes(a);
            byte[] bb = Encoding.UTF8.GetBytes(b);
            if (ba.Length != bb.Length) return false;
            int diff = 0;
            for (int i = 0; i < ba.Length; i++)
                diff |= ba[i] ^ bb[i];
            return diff == 0;
        }

        public static ParsedHttpRequest ParseHttpRequest(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return null;
            int split = raw.IndexOf("\r\n\r\n", StringComparison.Ordinal);
            string head = split >= 0 ? raw.Substring(0, split) : raw;
            string body = split >= 0 ? raw.Substring(split + 4) : "";

            var lines = head.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None);
            if (lines.Length == 0) return null;

            var parts = lines[0].Split(' ');
            if (parts.Length < 2) return null;

            var req = new ParsedHttpRequest
            {
                Method = parts[0].Trim().ToUpperInvariant(),
                Body = body
            };

            string target = parts[1].Trim();
            int qIdx = target.IndexOf('?');
            if (qIdx >= 0)
            {
                req.Path = target.Substring(0, qIdx);
                string qs = target.Substring(qIdx + 1);
                foreach (var pair in qs.Split('&'))
                {
                    if (string.IsNullOrEmpty(pair)) continue;
                    int eq = pair.IndexOf('=');
                    string k = Uri.UnescapeDataString(eq >= 0 ? pair.Substring(0, eq) : pair);
                    string v = eq >= 0 ? Uri.UnescapeDataString(pair.Substring(eq + 1)) : "";
                    req.Query[k] = v;
                }
            }
            else
            {
                req.Path = target;
            }

            for (int i = 1; i < lines.Length; i++)
            {
                int colon = lines[i].IndexOf(':');
                if (colon <= 0) continue;
                string key = lines[i].Substring(0, colon).Trim();
                string val = lines[i].Substring(colon + 1).Trim();
                req.Headers[key] = val;
            }

            return req;
        }

        public static byte[] BuildHttpResponse(int statusCode, string reasonPhrase, string contentType, byte[] body)
        {
            byte[] payload = body ?? Array.Empty<byte>();
            string headers =
                "HTTP/1.1 " + statusCode.ToString(CultureInfo.InvariantCulture) + " " + reasonPhrase + "\r\n" +
                "Content-Type: " + contentType + "\r\n" +
                "Content-Length: " + payload.Length.ToString(CultureInfo.InvariantCulture) + "\r\n" +
                "Cache-Control: no-store\r\n" +
                "X-Content-Type-Options: nosniff\r\n" +
                "Connection: close\r\n\r\n";
            byte[] headBytes = Encoding.ASCII.GetBytes(headers);
            byte[] result = new byte[headBytes.Length + payload.Length];
            Buffer.BlockCopy(headBytes, 0, result, 0, headBytes.Length);
            if (payload.Length > 0)
                Buffer.BlockCopy(payload, 0, result, headBytes.Length, payload.Length);
            return result;
        }

        public static string FormatCommandResponseJson(bool ok, string message, string output)
        {
            return "{\"ok\":" + (ok ? "true" : "false")
                + ",\"message\":\"" + EscapeJson(message ?? "")
                + "\",\"output\":\"" + EscapeJson(output ?? "") + "\"}";
        }

        public static string FormatStateJson(
            bool isRunning,
            bool stepMode,
            string activeFile,
            string saveName,
            int worldSize,
            int droneX,
            int droneY,
            int droneCount,
            IReadOnlyDictionary<string, double> resources,
            string liveOutput,
            IReadOnlyList<string> events,
            IReadOnlyList<string> diagnostics)
        {
            var sb = new StringBuilder(1024);
            sb.Append('{');
            sb.Append("\"running\":").Append(isRunning ? "true" : "false").Append(',');
            sb.Append("\"stepMode\":").Append(stepMode ? "true" : "false").Append(',');
            sb.Append("\"activeFile\":\"").Append(EscapeJson(activeFile ?? "main")).Append("\",");
            sb.Append("\"saveName\":\"").Append(EscapeJson(saveName ?? "Save0")).Append("\",");
            sb.Append("\"worldSize\":").Append(worldSize.ToString(CultureInfo.InvariantCulture)).Append(',');
            sb.Append("\"drone\":{\"x\":").Append(droneX.ToString(CultureInfo.InvariantCulture))
              .Append(",\"y\":").Append(droneY.ToString(CultureInfo.InvariantCulture))
              .Append(",\"count\":").Append(droneCount.ToString(CultureInfo.InvariantCulture)).Append("},");

            sb.Append("\"resources\":{");
            if (resources != null)
            {
                bool first = true;
                foreach (var kv in resources)
                {
                    if (!first) sb.Append(',');
                    first = false;
                    sb.Append('"').Append(EscapeJson(kv.Key)).Append("\":")
                      .Append(Math.Floor(kv.Value).ToString(CultureInfo.InvariantCulture));
                }
            }
            sb.Append("},");

            sb.Append("\"output\":\"").Append(EscapeJson(liveOutput ?? "")).Append("\",");

            sb.Append("\"events\":[");
            if (events != null)
            {
                for (int i = 0; i < events.Count; i++)
                {
                    if (i > 0) sb.Append(',');
                    sb.Append('"').Append(EscapeJson(events[i] ?? "")).Append('"');
                }
            }
            sb.Append("],");

            sb.Append("\"diagnostics\":[");
            if (diagnostics != null)
            {
                for (int i = 0; i < diagnostics.Count; i++)
                {
                    if (i > 0) sb.Append(',');
                    sb.Append('"').Append(EscapeJson(diagnostics[i] ?? "")).Append('"');
                }
            }
            sb.Append("]}");
            return sb.ToString();
        }

        private static string EscapeJson(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            var sb = new StringBuilder(s.Length + 8);
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                switch (c)
                {
                    case '\\': sb.Append("\\\\"); break;
                    case '"': sb.Append("\\\""); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        else sb.Append(c);
                        break;
                }
            }
            return sb.ToString();
        }
    }
}
