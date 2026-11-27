// Independent Info / Docs Window Language Selector for JavaFarmer.Plugin
// Allows the player to switch which programming language's documentation is rendered inside the
// in-game Info Window (Python, Java, C, C++, C#, Rust, Zig, JS, R, SQL) WITHOUT changing the
// global default coding language (ActiveLanguage.Id).
//
// Wiring in Patches.cs (GamePatches.LoadDocPostfix):
//   string lang = InfoLanguagePicker.EffectiveLanguage(ActiveLanguage.Id);
//   __result = ResolveDoc(Content, doc, __result, lang);
using System;
using System.Collections.Generic;
using System.Linq;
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

        public bool Visible;
        public KeyCode ToggleKey = KeyCode.F9;

        private Rect barRect = new Rect(320, 14, 720, 62);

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
            string normalized = string.IsNullOrWhiteSpace(languageId) || languageId == "auto"
                ? null
                : languageId.Trim().ToLowerInvariant();
            if (string.Equals(SelectedDocsLanguageId, normalized, StringComparison.OrdinalIgnoreCase))
                return;

            SelectedDocsLanguageId = normalized;
            DocsLanguageChanged?.Invoke(SelectedDocsLanguageId ?? ActiveLanguage.Id);

            // Trigger in-game strings / open Info windows to refresh immediately.
            try
            {
                GamePatches.ReloadStrings();
            }
            catch (Exception ex)
            {
                Log.Warn("InfoLanguagePicker refresh failed: " + ex.Message);
            }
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
            if (Input.GetKeyDown(ToggleKey))
                Visible = !Visible;
        }

        private void OnGUI()
        {
            if (!Visible) return;
            GUI.backgroundColor = new Color(0.10f, 0.12f, 0.16f, 0.96f);
            barRect = GUI.Window(73922, barRect, DrawPicker, "Info Window Docs Language  [F9]");
        }

        private void DrawPicker(int id)
        {
            GUILayout.BeginHorizontal();

            bool isAuto = string.IsNullOrEmpty(SelectedDocsLanguageId);
            GUI.backgroundColor = isAuto ? new Color(0.95f, 0.50f, 0.13f) : new Color(0.20f, 0.24f, 0.30f);
            if (GUILayout.Button("Auto (" + ActiveLanguage.Id + ")", GUILayout.Height(26)))
                SetDocsLanguage(null);

            foreach (var lang in GetSupportedLanguages())
            {
                bool active = !isAuto && string.Equals(SelectedDocsLanguageId, lang.Id, StringComparison.OrdinalIgnoreCase);
                GUI.backgroundColor = active ? new Color(0.95f, 0.50f, 0.13f) : new Color(0.20f, 0.24f, 0.30f);
                if (GUILayout.Button(lang.ShortLabel, GUILayout.Height(26)))
                    SetDocsLanguage(lang.Id);
            }

            GUI.backgroundColor = new Color(0.22f, 0.26f, 0.32f);
            if (GUILayout.Button("X", GUILayout.Width(26), GUILayout.Height(26)))
                Visible = false;

            GUILayout.EndHorizontal();
            GUI.DragWindow(new Rect(0, 0, barRect.width, 20));
        }

        private static IReadOnlyList<(string Id, string ShortLabel)> GetSupportedLanguages()
        {
            var result = new List<(string, string)>();
            try
            {
                foreach (var lang in Languages.All)
                    result.Add((lang.Id, lang.DisplayName));
            }
            catch
            {
                // Fallback list if Languages.All isn't initialized yet
            }

            if (!result.Any(x => x.Item1 == "sql"))
                result.Add(("sql", "SQL"));
            if (!result.Any(x => x.Item1 == "r"))
                result.Add(("r", "R"));
            if (!result.Any(x => x.Item1 == "java"))
                result.Add(("java", "Java"));
            if (!result.Any(x => x.Item1 == "python"))
                result.Add(("python", "Python"));

            return result;
        }
    }
}
