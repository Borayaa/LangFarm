// Offline & Leaderboard Guard for JavaFarmer.Plugin
// Because the game is modded, blocks Steam leaderboards, Steam stats/achievement uploads,
// and outbound network requests (HTTP, UnityWebRequest, SteamHTTP, external OpenURL).
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading.Tasks;
using HarmonyLib;
using Steamworks;

namespace JavaFarmer.Plugin
{
    /// <summary>
    /// Enforces strict offline / no-leaderboard mode while JavaFarmer is active.
    /// Optional targets are resolved via reflection so missing Unity/HTTP modules never fail startup.
    /// </summary>
    public static class OfflineNetworkGuard
    {
        private static readonly HashSet<string> logged = new HashSet<string>();

        public static int BlockedPatchCount { get; private set; }
        public static bool Enabled { get; set; } = true;

        private static void LogOnce(string key, string message)
        {
            lock (logged)
            {
                if (!logged.Add(key)) return;
            }
            Log.Info(message);
        }

        /// <summary>
        /// True when a URL targets an outbound network endpoint (http/https/ws/wss/ftp).
        /// Local paths and file:// URLs remain allowed so players can open their local save folder.
        /// </summary>
        public static bool IsBlockedExternalUrl(string url)
        {
            if (string.IsNullOrWhiteSpace(url)) return false;
            string trimmed = url.Trim();
            return trimmed.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                || trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
                || trimmed.StartsWith("ws://", StringComparison.OrdinalIgnoreCase)
                || trimmed.StartsWith("wss://", StringComparison.OrdinalIgnoreCase)
                || trimmed.StartsWith("ftp://", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Applies Harmony prefixes blocking Steam leaderboards, Steam stats/achievements syncing,
        /// and outbound network calls (SteamHTTP, Application.OpenURL, UnityWebRequest, HttpClient).
        /// </summary>
        public static int Apply(Harmony harmony)
        {
            if (harmony == null || !Enabled) return 0;
            int count = 0;

            // 1. Steam leaderboards & stats/achievements (Steamworks)
            count += TryPatch(harmony, typeof(SteamUserStats), "FindLeaderboard", nameof(BlockSteamApiCallPrefix));
            count += TryPatch(harmony, typeof(SteamUserStats), "FindOrCreateLeaderboard", nameof(BlockSteamApiCallPrefix));
            count += TryPatch(harmony, typeof(SteamUserStats), "DownloadLeaderboardEntries", nameof(BlockSteamApiCallPrefix));
            count += TryPatch(harmony, typeof(SteamUserStats), "DownloadLeaderboardEntriesForUsers", nameof(BlockSteamApiCallPrefix));
            count += TryPatch(harmony, typeof(SteamUserStats), "StoreStats", nameof(BlockBoolFalsePrefix));
            count += TryPatch(harmony, typeof(SteamUserStats), "RequestCurrentStats", nameof(BlockBoolFalsePrefix));
            count += TryPatch(harmony, typeof(SteamUserStats), "SetAchievement", nameof(BlockBoolFalsePrefix));
            count += TryPatch(harmony, typeof(SteamUserStats), "SetStat", nameof(BlockBoolFalsePrefix));

            // 2. Game's SteamLeaderboard & Achievements helpers (if present in Core.dll)
            count += TryPatchByTypeName(harmony, "SteamLeaderboard", "UploadScore", nameof(BlockVoidPrefix));
            count += TryPatchByTypeName(harmony, "SteamLeaderboard", "SubmitScore", nameof(BlockVoidPrefix));
            count += TryPatchByTypeName(harmony, "Achievements", "UnlockAchievement", nameof(BlockVoidPrefix));
            count += TryPatchByTypeName(harmony, "Achievements", "CollectItem", nameof(BlockVoidPrefix));
            count += TryPatchByTypeName(harmony, "Achievements", "IncrementStat", nameof(BlockVoidPrefix));
            count += TryPatchByTypeName(harmony, "Achievements", "LoadStats", nameof(BlockVoidPrefix));

            // 3. SteamHTTP outbound requests
            count += TryPatch(harmony, typeof(SteamHTTP), "SendHTTPRequest", nameof(BlockBoolFalsePrefix));
            count += TryPatch(harmony, typeof(SteamHTTP), "SendHTTPRequestAndStreamResponse", nameof(BlockBoolFalsePrefix));

            // 4. UnityEngine.Application.OpenURL (blocks external web URLs while preserving local folder opens)
            var openUrl = typeof(UnityEngine.Application).GetMethod("OpenURL", BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(string) }, null);
            if (openUrl != null)
            {
                count += TryPatchMethod(harmony, openUrl, nameof(BlockExternalUrlPrefix));
            }

            // 5. UnityWebRequest.SendWebRequest (resolved dynamically so UnityWebRequestModule stays optional)
            count += TryPatchByTypeName(harmony, "UnityEngine.Networking.UnityWebRequest", "SendWebRequest", nameof(BlockNullResultPrefix));

            // 6. System.Net.Http.HttpClient.SendAsync (blocks managed outbound HTTP calls)
            count += TryPatchByTypeName(harmony, "System.Net.Http.HttpClient", "SendAsync", nameof(BlockHttpTaskPrefix));

            BlockedPatchCount = count;
            Log.Info("OfflineNetworkGuard active: " + count + " leaderboard & outbound network hooks blocked.");
            return count;
        }

        private static int TryPatch(Harmony harmony, Type type, string methodName, string prefixName)
        {
            if (type == null) return 0;
            int patched = 0;
            try
            {
                foreach (var m in type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance))
                {
                    if (m.Name != methodName || m.IsAbstract || m.ContainsGenericParameters) continue;
                    patched += TryPatchMethod(harmony, m, prefixName);
                }
            }
            catch { }
            return patched;
        }

        public static Type FindTypeSilent(string typeName)
        {
            if (string.IsNullOrWhiteSpace(typeName)) return null;
            try
            {
                var direct = Type.GetType(typeName, throwOnError: false);
                if (direct != null) return direct;
            }
            catch { }

            bool simpleName = typeName.IndexOf('.') < 0;
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                try
                {
                    var exact = asm.GetType(typeName, throwOnError: false);
                    if (exact != null) return exact;
                    if (simpleName)
                    {
                        foreach (var t in asm.GetTypes())
                        {
                            if (t != null && string.Equals(t.Name, typeName, StringComparison.Ordinal))
                                return t;
                        }
                    }
                }
                catch { }
            }
            return null;
        }

        private static int TryPatchByTypeName(Harmony harmony, string typeName, string methodName, string prefixName)
        {
            Type t = FindTypeSilent(typeName);
            return t == null ? 0 : TryPatch(harmony, t, methodName, prefixName);
        }

        private static int TryPatchMethod(Harmony harmony, MethodBase target, string prefixName)
        {
            try
            {
                var prefix = typeof(OfflineNetworkGuard).GetMethod(prefixName, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                if (target == null || prefix == null) return 0;
                harmony.Patch(target, prefix: new HarmonyMethod(prefix));
                return 1;
            }
            catch
            {
                return 0;
            }
        }

        // ------------------------------------------------------------------ Harmony prefixes

        public static bool BlockSteamApiCallPrefix(MethodBase __originalMethod, ref SteamAPICall_t __result)
        {
            if (!Enabled) return true;
            string name = __originalMethod != null ? __originalMethod.DeclaringType?.Name + "." + __originalMethod.Name : "SteamAPI";
            LogOnce("steam_" + name, "OfflineNetworkGuard blocked " + name + " (modded offline mode).");
            __result = SteamAPICall_t.Invalid;
            return false;
        }

        public static bool BlockBoolFalsePrefix(MethodBase __originalMethod, ref bool __result)
        {
            if (!Enabled) return true;
            string name = __originalMethod != null ? __originalMethod.DeclaringType?.Name + "." + __originalMethod.Name : "NetworkCall";
            LogOnce("bool_" + name, "OfflineNetworkGuard blocked " + name + " (modded offline mode).");
            __result = false;
            return false;
        }

        public static bool BlockVoidPrefix(MethodBase __originalMethod)
        {
            if (!Enabled) return true;
            string name = __originalMethod != null ? __originalMethod.DeclaringType?.Name + "." + __originalMethod.Name : "Call";
            LogOnce("void_" + name, "OfflineNetworkGuard blocked " + name + " (modded offline mode).");
            return false;
        }

        public static bool BlockExternalUrlPrefix(string url)
        {
            if (!Enabled || !IsBlockedExternalUrl(url)) return true;
            LogOnce("url_" + url, "OfflineNetworkGuard blocked external URL: " + url);
            return false;
        }

        public static bool BlockNullResultPrefix(object __instance, MethodBase __originalMethod, ref object __result)
        {
            if (!Enabled) return true;
            string name = __originalMethod != null ? __originalMethod.DeclaringType?.Name + "." + __originalMethod.Name : "WebRequest";
            LogOnce("null_" + name, "OfflineNetworkGuard blocked outbound request: " + name);
            try
            {
                var abort = __instance?.GetType().GetMethod("Abort", BindingFlags.Public | BindingFlags.Instance, null, Type.EmptyTypes, null);
                abort?.Invoke(__instance, null);
            }
            catch { }

            __result = null;
            var mi = __originalMethod as MethodInfo;
            if (mi != null && mi.ReturnType != null && mi.ReturnType != typeof(void) && !mi.ReturnType.IsAbstract && !mi.ReturnType.IsInterface)
            {
                try { __result = Activator.CreateInstance(mi.ReturnType, nonPublic: true); } catch { }
            }
            return false;
        }

        public static bool BlockHttpTaskPrefix(MethodBase __originalMethod, ref object __result)
        {
            if (!Enabled) return true;
            string name = __originalMethod != null ? __originalMethod.DeclaringType?.Name + "." + __originalMethod.Name : "HttpClient.SendAsync";
            LogOnce("http_" + name, "OfflineNetworkGuard blocked outbound HTTP call: " + name);
            var mi = __originalMethod as MethodInfo;
            if (mi != null && mi.ReturnType != null && mi.ReturnType.IsGenericType && mi.ReturnType.GetGenericTypeDefinition() == typeof(Task<>))
            {
                var argType = mi.ReturnType.GetGenericArguments()[0];
                var fromEx = typeof(Task).GetMethod(nameof(Task.FromException), new[] { typeof(Exception) })?.MakeGenericMethod(argType);
                if (fromEx != null)
                {
                    __result = fromEx.Invoke(null, new object[] { new InvalidOperationException("Outbound network disabled by JavaFarmer OfflineNetworkGuard.") });
                    return false;
                }
            }
            __result = Task.FromException(new InvalidOperationException("Outbound network disabled by JavaFarmer OfflineNetworkGuard."));
            return false;
        }
    }
}
