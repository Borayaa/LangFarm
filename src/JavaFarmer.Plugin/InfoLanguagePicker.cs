// Multi-Language Info / Docs Window Picker for JavaFarmer.Plugin
// Uses the game's OWN native Back button system inside DocsWindow: clones the DocsWindow Back
// ColoredButton right beside the Back button (zero floating IMGUI windows) so players can switch
// documentation language independently of ActiveLanguage.Id via the native button.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using JavaFarmer.Compiler;
using JavaFarmer.Plugin.NativeUI;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace JavaFarmer.Plugin
{
    public sealed class InfoLanguagePicker : MonoBehaviour
    {
        public static InfoLanguagePicker Instance { get; private set; }

        public const string NativeButtonName = "JavaFarmer_DocsLangButton";

        /// <summary>
        /// Null or "auto" means follow ActiveLanguage.Id; otherwise holds a specific language id
        /// ("python", "java", "c", "cpp", "csharp", "rust", "zig", "js", "r", "sql").
        /// </summary>
        public static string SelectedDocsLanguageId { get; private set; } = null;

        public static event Action<string> DocsLanguageChanged;

        private sealed class TrackedDocs
        {
            public Component Component;
            public string LastDoc;
            public float LastTouched;
            public ColoredButton LangButton;
        }

        private static readonly object trackLock = new object();
        private static readonly List<TrackedDocs> trackedWindows = new List<TrackedDocs>();
        private static Type cachedDocsWindowType;
        private static MethodInfo cachedLoadDocMethod;
        private static MethodInfo cachedOnSettingChangedMethod;
        private static bool reloadInProgress;

        private float nextScanTime;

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

            UpdateAllButtonLabels();
            ReloadAllOpenDocsWindows();
        }

        /// <summary>Cycles through Auto -> Python -> Java -> ... -> R -> SQL -> Auto (Shift resets to Auto).</summary>
        public static void CycleDocsLanguage(bool resetToAuto = false)
        {
            if (resetToAuto)
            {
                SetDocsLanguage(null);
                return;
            }
            var langs = GetSupportedLanguages();
            if (langs.Count == 0) { SetDocsLanguage(null); return; }

            if (string.IsNullOrEmpty(SelectedDocsLanguageId))
            {
                SetDocsLanguage(langs[0].Id);
                return;
            }

            int idx = -1;
            for (int i = 0; i < langs.Count; i++)
            {
                if (string.Equals(langs[i].Id, SelectedDocsLanguageId, StringComparison.OrdinalIgnoreCase))
                {
                    idx = i;
                    break;
                }
            }
            if (idx < 0 || idx + 1 >= langs.Count)
                SetDocsLanguage(null); // wrap back to Auto
            else
                SetDocsLanguage(langs[idx + 1].Id);
        }

        public static string CurrentButtonLabel()
        {
            if (string.IsNullOrEmpty(SelectedDocsLanguageId))
            {
                var active = ActiveLanguage.Resolve(ActiveLanguage.Id);
                return "Auto (" + ShortDisplayLabel(active) + ")";
            }
            var chosen = Languages.Get(SelectedDocsLanguageId);
            return chosen != null ? ShortDisplayLabel(chosen) : SelectedDocsLanguageId.ToUpperInvariant();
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

        /// <summary>Called after DocsWindow.LoadDoc finishes: attaches a native button beside the Back button.</summary>
        public static void OnDocsWindowLoaded(object docsWindow, string doc)
        {
            TrackWindow(docsWindow, doc);
            try
            {
                EnsureCreated();
                AttachNativeButtonBesideBack(docsWindow as Component);
            }
            catch { }
        }

        public static void EnsureCreated()
        {
            if (Instance != null) return;
            var go = new GameObject("JavaFarmer_InfoLanguagePicker");
            DontDestroyOnLoad(go);
            Instance = go.AddComponent<InfoLanguagePicker>();
        }

        private void Update()
        {
            if (Time.unscaledTime >= nextScanTime)
            {
                nextScanTime = Time.unscaledTime + 0.5f;
                DiscoverOpenDocsWindows();
            }
        }

        // ------------------------------------------------------------------ Native button injection beside DocsWindow Back button

        private static void AttachNativeButtonBesideBack(Component docsComp)
        {
            if (docsComp == null || docsComp.gameObject == null) return;

            TrackedDocs tracked;
            lock (trackLock)
            {
                tracked = trackedWindows.FirstOrDefault(t => ReferenceEquals(t.Component, docsComp));
            }

            var existingTf = FindChildRecursive(docsComp.transform, NativeButtonName);
            if (existingTf != null)
            {
                var existingBtn = existingTf.GetComponent<ColoredButton>();
                if (tracked != null) tracked.LangButton = existingBtn;
                UpdateButtonVisual(existingBtn);
                return;
            }

            GameObject backBtnGo = FindBackButtonInDocsWindow(docsComp.transform);
            if (backBtnGo == null) return;

            var parent = backBtnGo.transform.parent;
            if (parent == null) return;

            var cloned = NativeUiFactory.CloneNativeButton(
                backBtnGo,
                parent,
                NativeButtonName,
                CurrentButtonLabel(),
                "Info Window Language (click to cycle; Shift+click for Auto)",
                () =>
                {
                    bool shift = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
                    CycleDocsLanguage(resetToAuto: shift);
                });

            if (cloned == null) return;

            // Place right beside the Back / Table-of-Contents button using the parent's layout system (or pivot-safe offset)
            cloned.transform.SetSiblingIndex(backBtnGo.transform.GetSiblingIndex() + 1);

            var hlg = parent.GetComponent<HorizontalLayoutGroup>();
            var rt = cloned.GetComponent<RectTransform>();
            var backRt = backBtnGo.GetComponent<RectTransform>();

            if (rt != null && backRt != null)
            {
                float backW = backRt.rect.width > 0f ? backRt.rect.width : Mathf.Abs(backRt.sizeDelta.x);
                float backH = backRt.rect.height > 0f ? backRt.rect.height : Mathf.Abs(backRt.sizeDelta.y);
                float targetW = Mathf.Max(backW, 96f);
                if (hlg == null)
                {
                    rt.anchorMin = backRt.anchorMin;
                    rt.anchorMax = backRt.anchorMax;
                    rt.pivot = backRt.pivot;
                    rt.localScale = backRt.localScale;
                    rt.sizeDelta = new Vector2(targetW, backH > 0f ? backH : 32f);

                    // Top-left header (Back/ToC sits on the left): expand rightward (+1); right-aligned header: leftward (-1)
                    float dir = backRt.anchorMin.x <= 0.5f ? 1f : -1f;
                    const float gap = 6f;
                    float newX = dir > 0f
                        ? backRt.anchoredPosition.x + (1f - backRt.pivot.x) * backW + gap + rt.pivot.x * targetW
                        : backRt.anchoredPosition.x - backRt.pivot.x * backW - gap - (1f - rt.pivot.x) * targetW;
                    rt.anchoredPosition = new Vector2(newX, backRt.anchoredPosition.y);
                }
                else
                {
                    var le = cloned.GetComponent<LayoutElement>() ?? cloned.gameObject.AddComponent<LayoutElement>();
                    le.minWidth = 88f;
                    le.preferredWidth = targetW;
                }
            }

            // Mirror DocsWindow's Window.disableOnMinimize list so minimizing hides the language button cleanly too
            try
            {
                var win = docsComp.GetComponent<Window>() ?? docsComp.GetComponentInParent<Window>();
                if (win != null && win.disableOnMinimize != null &&
                    win.disableOnMinimize.Contains(backBtnGo) &&
                    !win.disableOnMinimize.Contains(cloned.gameObject))
                {
                    win.disableOnMinimize.Add(cloned.gameObject);
                }
            }
            catch { }

            if (tracked != null) tracked.LangButton = cloned;
            UpdateButtonVisual(cloned);
        }

        private static GameObject FindBackButtonInDocsWindow(Transform root)
        {
            if (root == null) return null;
            var coloredButtons = root.GetComponentsInChildren<ColoredButton>(true);

            // 1. Exact DocsWindow Table-of-Contents / Back button by tooltip key (verified in game.md: button_tooltip_table_of_contents)
            foreach (var cb in coloredButtons)
            {
                if (cb == null || cb.name == NativeButtonName) continue;
                string tip = cb.tooltipDescription ?? "";
                if (tip.IndexOf("table_of_contents", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    tip.IndexOf("back", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    tip.IndexOf("home", StringComparison.OrdinalIgnoreCase) >= 0)
                    return cb.gameObject;
            }

            // 2. Exact DocsWindow GotoHome / Back persistent listener on ColoredButton's inner Button
            foreach (var cb in coloredButtons)
            {
                if (cb == null || cb.name == NativeButtonName) continue;
                var innerBtn = NativeUiFactory.GetInnerButton(cb) ?? cb.GetComponentInChildren<Button>(true);
                if (innerBtn == null) continue;
                int count = innerBtn.onClick.GetPersistentEventCount();
                for (int i = 0; i < count; i++)
                {
                    string m = innerBtn.onClick.GetPersistentMethodName(i) ?? "";
                    if (m.Equals("GotoHome", StringComparison.OrdinalIgnoreCase) ||
                        m.IndexOf("Back", StringComparison.OrdinalIgnoreCase) >= 0)
                        return cb.gameObject;
                }
            }

            // 3. Explicit Back / Home / TOC button by GameObject name
            foreach (var cb in coloredButtons)
            {
                if (cb == null || cb.name == NativeButtonName) continue;
                if (cb.name.IndexOf("Back", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    cb.name.IndexOf("Home", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    cb.name.IndexOf("TOC", StringComparison.OrdinalIgnoreCase) >= 0)
                    return cb.gameObject;
            }

            // 4. Fallback: leftmost non-Close, non-Minimize ColoredButton in the DocsWindow header
            ColoredButton best = null;
            float bestX = float.MaxValue;
            foreach (var cb in coloredButtons)
            {
                if (cb == null || cb.name == NativeButtonName) continue;
                string tip = cb.tooltipDescription ?? "";
                if (cb.name.IndexOf("Close", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    cb.name.IndexOf("Min", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    tip.IndexOf("close", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    tip.IndexOf("minimize", StringComparison.OrdinalIgnoreCase) >= 0)
                    continue;
                var rt = cb.GetComponent<RectTransform>();
                if (rt != null && rt.position.x < bestX)
                {
                    bestX = rt.position.x;
                    best = cb;
                }
            }
            return best != null ? best.gameObject : null;
        }

        private static Transform FindChildRecursive(Transform root, string name)
        {
            if (root == null) return null;
            foreach (Transform c in root)
            {
                if (c.name == name) return c;
                var found = FindChildRecursive(c, name);
                if (found != null) return found;
            }
            return null;
        }

        private static void UpdateAllButtonLabels()
        {
            List<TrackedDocs> snapshot;
            lock (trackLock)
            {
                PruneDeadLocked();
                snapshot = trackedWindows.ToList();
            }
            foreach (var t in snapshot)
                UpdateButtonVisual(t.LangButton);
        }

        private static void UpdateButtonVisual(ColoredButton cb)
        {
            if (cb == null) return;
            try
            {
                string label = CurrentButtonLabel();
                cb.Text = label;
                var tmp = cb.GetComponentInChildren<TextMeshProUGUI>(true);
                if (tmp != null) tmp.text = label;
                cb.tooltipDescription = "Info Window Language: " + label + "\nClick to cycle language (Shift+click for Auto)";
            }
            catch { }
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
                            InvokeLoadDoc(loadDoc, entry.Component, entry.LastDoc);
                        else if (onSettingChanged != null)
                            onSettingChanged.Invoke(entry.Component, new object[] { "language" });
                        else if (loadDoc != null)
                            InvokeLoadDoc(loadDoc, entry.Component, "docs/home.md");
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
                if (ps[i].ParameterType == typeof(bool)) args[i] = false;
                else if (ps[i].HasDefaultValue) args[i] = ps[i].DefaultValue;
                else args[i] = ps[i].ParameterType.IsValueType ? Activator.CreateInstance(ps[i].ParameterType) : null;
            }
            loadDoc.Invoke(target, args);
        }

        private static bool IsWindowActive(Component c)
        {
            if (c == null) return false;
            try { return c.gameObject != null && c.gameObject.activeInHierarchy; }
            catch { return false; }
        }

        private static void PruneDeadLocked()
        {
            for (int i = trackedWindows.Count - 1; i >= 0; i--)
                if (trackedWindows[i].Component == null)
                    trackedWindows.RemoveAt(i);
        }

        private static void DiscoverOpenDocsWindows()
        {
            try
            {
                var docsType = ResolveDocsWindowType();
                if (docsType == null) return;
                var found = Object.FindObjectsOfType(docsType);
                if (found == null) return;
                foreach (var obj in found)
                {
                    var comp = obj as Component;
                    if (comp == null || !IsWindowActive(comp)) continue;
                    lock (trackLock)
                    {
                        PruneDeadLocked();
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
                    AttachNativeButtonBesideBack(comp);
                }
            }
            catch { }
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
                        if (t.Name == "DocsWindow") { cachedDocsWindowType = t; break; }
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
            catch { }

            if (!result.Any(x => x.Item1 == "python")) result.Add(("python", "Python"));
            if (!result.Any(x => x.Item1 == "java")) result.Add(("java", "Java"));
            if (!result.Any(x => x.Item1 == "r")) result.Add(("r", "R"));
            if (!result.Any(x => x.Item1 == "sql")) result.Add(("sql", "SQL"));
            return result;
        }
    }
}
