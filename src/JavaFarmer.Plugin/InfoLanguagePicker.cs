// Multi-Language Info / Docs Window Picker for JavaFarmer.Plugin
// Automatically docks a visible language selector bar directly above any open in-game Info Window
// (DocsWindow) so the player can view docs in Python, Java, C, C++, C#, Rust, Zig, JS, R, or SQL
// independently of the global default coding language (ActiveLanguage.Id), and reloads open Info
// Windows live on click. Also toggleable/pinnable manually with F9.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using JavaFarmer.Compiler;
using UnityEngine;

namespace JavaFarmer.Plugin
{
    public sealed class InfoLanguagePicker : MonoBehaviour
    {
        public static InfoLanguagePicker Instance { get; private set; }

        /// <summary>
        /// Null or "auto" means follow ActiveLanguage.Id; otherwise holds a specific language id
        /// ("python", "java", "c", "cpp", "csharp", "rust", "zig", "js", "r", "sql").
        /// </summary>
        public static string SelectedDocsLanguageId { get; private set; } = null;

        public static event Action<string> DocsLanguageChanged;

        /// <summary>Manual pin/toggle via F9 (even when no DocsWindow is open).</summary>
        public bool Visible;
        public KeyCode ToggleKey = KeyCode.F9;

        private sealed class TrackedDocs
        {
            public Component Component;
            public string LastDoc;
            public float LastTouched;
        }

        private static readonly object trackLock = new object();
        private static readonly List<TrackedDocs> trackedWindows = new List<TrackedDocs>();
        private static Type cachedDocsWindowType;
        private static MethodInfo cachedLoadDocMethod;
        private static MethodInfo cachedOnSettingChangedMethod;
        private static bool reloadInProgress;

        private Rect barRect = new Rect(220, 12, 860, 58);
        private bool userDragged;
        private float nextScanTime;
        private GUIStyle headerLabelStyle;
        private GUIStyle buttonStyle;

        public static string EffectiveLanguage(string fallbackActiveLanguageId)
        {
            if (string.IsNullOrEmpty(SelectedDocsLanguageId) ||
                SelectedDocsLanguageId.Equals("auto", StringComparison.OrdinalIgnoreCase))
            {
                return fallbackActiveLanguageId;
            }
            return SelectedDocsLanguageId;
        }

        public static void SetDocsLanguage(string languageId)
        {
            string normalized = string.IsNullOrWhiteSpace(languageId) ||
                languageId.Equals("auto", StringComparison.OrdinalIgnoreCase)
                ? null
                : languageId.Trim().ToLowerInvariant();

            if (string.Equals(SelectedDocsLanguageId, normalized, StringComparison.OrdinalIgnoreCase))
                return;

            SelectedDocsLanguageId = normalized;
            try
            {
                DocsLanguageChanged?.Invoke(SelectedDocsLanguageId ?? ActiveLanguage.Id);
            }
            catch (Exception ex)
            {
                Log.Warn("InfoLanguagePicker DocsLanguageChanged listener failed: " + ex.Message);
            }

            ReloadAllOpenDocsWindows();
        }

        /// <summary>Records an open DocsWindow and the page it is loading (called from DocsWindow.LoadDoc prefix).</summary>
        public static void TrackWindow(object docsWindow, string doc)
        {
            var comp = docsWindow as Component;
            if (comp == null) return;

            lock (trackLock)
            {
                PruneDeadLocked();
                var existing = trackedWindows.FirstOrDefault(t => ReferenceEquals(t.Component, comp));
                if (existing == null)
                {
                    existing = new TrackedDocs { Component = comp };
                    trackedWindows.Add(existing);
                }
                if (!string.IsNullOrEmpty(doc))
                    existing.LastDoc = doc;
                existing.LastTouched = SafeTime();
            }
        }

        /// <summary>Called after DocsWindow.LoadDoc finishes so the picker is ensured and docked.</summary>
        public static void OnDocsWindowLoaded(object docsWindow, string doc)
        {
            TrackWindow(docsWindow, doc);
            try { EnsureCreated(); } catch { }
        }

        public static void EnsureCreated()
        {
            if (Instance != null) return;
            var go = new GameObject("JavaFarmer_InfoLanguagePicker");
            DontDestroyOnLoad(go);
            Instance = go.AddComponent<InfoLanguagePicker>();
        }

        /// <summary>Reloads every currently open DocsWindow immediately in the newly chosen docs language.</summary>
        public static void ReloadAllOpenDocsWindows()
        {
            if (reloadInProgress) return;
            reloadInProgress = true;
            try
            {
                DiscoverOpenDocsWindows();
                List<TrackedDocs> snapshot;
                lock (trackLock)
                {
                    PruneDeadLocked();
                    snapshot = trackedWindows.ToList();
                }

                var loadDoc = ResolveLoadDocMethod();
                var onSettingChanged = ResolveOnSettingChangedMethod();

                foreach (var entry in snapshot)
                {
                    if (entry.Component == null || !IsWindowActive(entry.Component)) continue;
                    try
                    {
                        if (!string.IsNullOrEmpty(entry.LastDoc) && loadDoc != null)
                        {
                            InvokeLoadDoc(loadDoc, entry.Component, entry.LastDoc);
                        }
                        else if (onSettingChanged != null)
                        {
                            onSettingChanged.Invoke(entry.Component, new object[] { "language" });
                        }
                        else if (loadDoc != null)
                        {
                            InvokeLoadDoc(loadDoc, entry.Component, "docs/home.md");
                        }
                    }
                    catch (Exception ex)
                    {
                        Log.Warn("InfoLanguagePicker reload window failed: " + ex.Message);
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Warn("InfoLanguagePicker ReloadAllOpenDocsWindows failed: " + ex.Message);
            }
            finally
            {
                reloadInProgress = false;
            }
        }

        private static void InvokeLoadDoc(MethodInfo loadDoc, Component target, string doc)
        {
            var ps = loadDoc.GetParameters();
            var args = new object[ps.Length];
            args[0] = doc;
            for (int i = 1; i < ps.Length; i++)
            {
                // Avoid pushing duplicate entries onto the Info Window's back-button history when switching language.
                if (ps[i].ParameterType == typeof(bool))
                    args[i] = false;
                else if (ps[i].HasDefaultValue)
                    args[i] = ps[i].DefaultValue;
                else
                    args[i] = ps[i].ParameterType.IsValueType ? Activator.CreateInstance(ps[i].ParameterType) : null;
            }
            loadDoc.Invoke(target, args);
        }

        private void Update()
        {
            if (Input.GetKeyDown(ToggleKey))
            {
                Visible = !Visible;
                if (Visible) userDragged = false;
            }

            if (Time.unscaledTime >= nextScanTime)
            {
                nextScanTime = Time.unscaledTime + 0.5f;
                DiscoverOpenDocsWindows();
            }
        }

        private void OnGUI()
        {
            Component activeDocs = GetPrimaryActiveDocsWindow();
            bool shouldShow = Visible || activeDocs != null;
            if (!shouldShow)
            {
                userDragged = false;
                return;
            }

            EnsureStyles();

            var langs = GetSupportedLanguages();
            float desiredWidth = Mathf.Clamp(185f + langs.Count * 62f, 560f, Mathf.Max(560f, Screen.width - 16f));
            float desiredHeight = 56f;
            barRect.width = desiredWidth;
            barRect.height = desiredHeight;

            if (!userDragged)
                PositionBarForDocsWindow(activeDocs);

            barRect.x = Mathf.Clamp(barRect.x, 8f, Mathf.Max(8f, Screen.width - barRect.width - 8f));
            barRect.y = Mathf.Clamp(barRect.y, 8f, Mathf.Max(8f, Screen.height - barRect.height - 8f));

            string effectiveId = EffectiveLanguage(ActiveLanguage.Id);
            string effectiveName = Languages.Get(effectiveId)?.DisplayName ?? effectiveId;
            string modeTag = string.IsNullOrEmpty(SelectedDocsLanguageId)
                ? "Auto: " + effectiveName
                : effectiveName + " (Independent of " + (ActiveLanguage.Current?.DisplayName ?? ActiveLanguage.Id) + ")";

            Color prevBg = GUI.backgroundColor;
            GUI.backgroundColor = new Color(0.08f, 0.11f, 0.16f, 0.97f);
            Rect before = barRect;
            barRect = GUI.Window(73922, barRect, id => DrawPicker(id, langs), "Info Window Language — " + modeTag + "   [F9]");
            if (Mathf.Abs(barRect.x - before.x) > 1f || Mathf.Abs(barRect.y - before.y) > 1f)
                userDragged = true;
            GUI.backgroundColor = prevBg;
        }

        private void DrawPicker(int id, IReadOnlyList<(string Id, string ShortLabel)> langs)
        {
            GUILayout.BeginHorizontal();

            bool isAuto = string.IsNullOrEmpty(SelectedDocsLanguageId);
            DrawLangButton("Auto", isAuto, () => SetDocsLanguage(null), 54f);

            foreach (var lang in langs)
            {
                bool active = !isAuto && string.Equals(SelectedDocsLanguageId, lang.Id, StringComparison.OrdinalIgnoreCase);
                DrawLangButton(lang.ShortLabel, active, () => SetDocsLanguage(lang.Id), 0f);
            }

            if (Visible)
            {
                GUI.backgroundColor = new Color(0.24f, 0.27f, 0.34f, 1f);
                if (GUILayout.Button("Hide", buttonStyle, GUILayout.Width(44f), GUILayout.Height(26f)))
                    Visible = false;
            }

            GUILayout.EndHorizontal();
            GUI.DragWindow(new Rect(0, 0, barRect.width, 20f));
        }

        private void DrawLangButton(string label, bool active, Action onClick, float fixedWidth)
        {
            GUI.backgroundColor = active
                ? new Color(0.95f, 0.50f, 0.13f, 1f)
                : new Color(0.20f, 0.25f, 0.33f, 1f);

            bool clicked = fixedWidth > 0f
                ? GUILayout.Button(label, buttonStyle, GUILayout.Width(fixedWidth), GUILayout.Height(26f))
                : GUILayout.Button(label, buttonStyle, GUILayout.MinWidth(46f), GUILayout.Height(26f));

            if (clicked)
                onClick();
        }

        private void PositionBarForDocsWindow(Component activeDocs)
        {
            float defaultX = (Screen.width - barRect.width) * 0.5f;
            float defaultY = 12f;

            if (activeDocs != null)
            {
                try
                {
                    var rt = activeDocs.GetComponent<RectTransform>();
                    if (rt != null)
                    {
                        var corners = new Vector3[4];
                        rt.GetWorldCorners(corners);
                        Vector3 tl = corners[1];
                        Vector3 tr = corners[2];

                        // If corners are in world space rather than ScreenSpaceOverlay pixels, project via Camera.main.
                        if (Mathf.Abs(tr.x - tl.x) < 60f && Camera.main != null)
                        {
                            tl = Camera.main.WorldToScreenPoint(tl);
                            tr = Camera.main.WorldToScreenPoint(tr);
                        }

                        float span = Mathf.Abs(tr.x - tl.x);
                        if (span >= 60f)
                        {
                            float centerX = (tl.x + tr.x) * 0.5f;
                            float topY = Screen.height - Mathf.Max(tl.y, tr.y);
                            defaultX = centerX - barRect.width * 0.5f;
                            // Dock right above the Info Window if room exists; otherwise pin right at the top of the screen.
                            defaultY = topY >= barRect.height + 10f ? topY - barRect.height - 4f : 10f;
                        }
                    }
                }
                catch
                {
                    // Fall back to top-center positioning.
                }
            }

            barRect.x = defaultX;
            barRect.y = defaultY;
        }

        private void EnsureStyles()
        {
            if (buttonStyle == null)
            {
                buttonStyle = new GUIStyle(GUI.skin.button)
                {
                    fontSize = 12,
                    fontStyle = FontStyle.Bold,
                    alignment = TextAnchor.MiddleCenter,
                    padding = new RectOffset(6, 6, 3, 3)
                };
            }
            if (headerLabelStyle == null)
            {
                headerLabelStyle = new GUIStyle(GUI.skin.label)
                {
                    fontSize = 11,
                    fontStyle = FontStyle.Bold
                };
            }
        }

        private static Component GetPrimaryActiveDocsWindow()
        {
            lock (trackLock)
            {
                PruneDeadLocked();
                TrackedDocs best = null;
                foreach (var entry in trackedWindows)
                {
                    if (!IsWindowActive(entry.Component)) continue;
                    if (best == null || entry.LastTouched >= best.LastTouched)
                        best = entry;
                }
                return best?.Component;
            }
        }

        private static bool IsWindowActive(Component c)
        {
            if (c == null) return false;
            try
            {
                return c.gameObject != null && c.gameObject.activeInHierarchy;
            }
            catch
            {
                return false;
            }
        }

        private static void PruneDeadLocked()
        {
            for (int i = trackedWindows.Count - 1; i >= 0; i--)
            {
                if (trackedWindows[i].Component == null)
                    trackedWindows.RemoveAt(i);
            }
        }

        private static void DiscoverOpenDocsWindows()
        {
            try
            {
                var docsType = ResolveDocsWindowType();
                if (docsType == null) return;
                var found = UnityEngine.Object.FindObjectsOfType(docsType);
                if (found == null) return;
                lock (trackLock)
                {
                    PruneDeadLocked();
                    foreach (var obj in found)
                    {
                        var comp = obj as Component;
                        if (comp == null || !IsWindowActive(comp)) continue;
                        if (!trackedWindows.Any(t => ReferenceEquals(t.Component, comp)))
                        {
                            trackedWindows.Add(new TrackedDocs
                            {
                                Component = comp,
                                LastDoc = null,
                                LastTouched = SafeTime()
                            });
                        }
                    }
                }
            }
            catch
            {
                // Ignore in headless unit-test environments without Unity scene runtime.
            }
        }

        private static float SafeTime()
        {
            try { return Time.unscaledTime; }
            catch { return 0f; }
        }

        public static Type ResolveDocsWindowType()
        {
            if (cachedDocsWindowType != null) return cachedDocsWindowType;
            try
            {
                cachedDocsWindowType = typeof(CodeWindow).Assembly.GetType("DocsWindow");
                if (cachedDocsWindowType == null)
                {
                    foreach (var t in typeof(CodeWindow).Assembly.GetTypes())
                    {
                        if (t.Name == "DocsWindow") { cachedDocsWindowType = t; break; }
                    }
                }
            }
            catch { }
            return cachedDocsWindowType;
        }

        public static MethodInfo ResolveLoadDocMethod()
        {
            if (cachedLoadDocMethod != null) return cachedLoadDocMethod;
            var t = ResolveDocsWindowType();
            if (t == null) return null;
            foreach (var m in t.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
            {
                if (m.Name != "LoadDoc") continue;
                var ps = m.GetParameters();
                if (ps.Length >= 1 && ps[0].ParameterType == typeof(string))
                {
                    cachedLoadDocMethod = m;
                    return cachedLoadDocMethod;
                }
            }
            return null;
        }

        private static MethodInfo ResolveOnSettingChangedMethod()
        {
            if (cachedOnSettingChangedMethod != null) return cachedOnSettingChangedMethod;
            var t = ResolveDocsWindowType();
            if (t == null) return null;
            foreach (var m in t.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
            {
                if (m.Name != "OnSettingChanged") continue;
                var ps = m.GetParameters();
                if (ps.Length == 1 && ps[0].ParameterType == typeof(string))
                {
                    cachedOnSettingChangedMethod = m;
                    return cachedOnSettingChangedMethod;
                }
            }
            return null;
        }

        private static string ShortDisplayLabel(ILanguage lang)
        {
            if (lang == null) return "";
            switch (lang.Id)
            {
                case "sql": return "SQL";
                case "js": return "JS";
                case "csharp": return "C#";
                case "cpp": return "C++";
                default: return lang.DisplayName;
            }
        }

        private static IReadOnlyList<(string Id, string ShortLabel)> GetSupportedLanguages()
        {
            var result = new List<(string, string)>();
            try
            {
                foreach (var lang in Languages.All)
                    result.Add((lang.Id, ShortDisplayLabel(lang)));
            }
            catch
            {
                // Fallback list if Languages.All isn't initialized yet
            }

            if (!result.Any(x => x.Item1 == "python")) result.Add(("python", "Python"));
            if (!result.Any(x => x.Item1 == "java")) result.Add(("java", "Java"));
            if (!result.Any(x => x.Item1 == "r")) result.Add(("r", "R"));
            if (!result.Any(x => x.Item1 == "sql")) result.Add(("sql", "SQL"));

            return result;
        }
    }
}
