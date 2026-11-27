// Native Unity uGUI Factory for JavaFarmer.Plugin
// Clones the game's own ColoredButton, TMP_FontAsset, and uGUI Canvas hierarchy so every
// added button, screen, tab, scroll area, and input field matches The Farmer Was Replaced natively.
// Pure native Unity uGUI (zero legacy immediate-mode GUI).
using System;
using System.Linq;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace JavaFarmer.Plugin.NativeUI
{
    public static class NativeUiFactory
    {
        private static TMP_FontAsset cachedUiFont;
        private static TMP_FontAsset cachedCodeFont;
        private static ColoredButton cachedButtonTemplate;

        public static readonly Color BgWindow = new Color(0.11f, 0.13f, 0.16f, 0.99f);
        public static readonly Color BgHeader = new Color(0.14f, 0.16f, 0.20f, 1f);
        public static readonly Color BgSidebar = new Color(0.09f, 0.11f, 0.14f, 1f);
        public static readonly Color BgEditor = new Color(0.08f, 0.09f, 0.12f, 1f);
        public static readonly Color BgPanel = new Color(0.13f, 0.15f, 0.19f, 1f);
        public static readonly Color BgRowAlt = new Color(0.11f, 0.13f, 0.17f, 1f);
        public static readonly Color AccentBlue = new Color(0.18f, 0.45f, 0.78f, 1f);
        public static readonly Color AccentGreen = new Color(0.17f, 0.50f, 0.30f, 1f);
        public static readonly Color AccentAmber = new Color(0.68f, 0.44f, 0.14f, 1f);
        public static readonly Color TextPrimary = new Color(0.92f, 0.94f, 0.97f, 1f);
        public static readonly Color TextMuted = new Color(0.65f, 0.71f, 0.78f, 1f);

        public static void ClearSceneCaches()
        {
            cachedButtonTemplate = null;
        }

        public static Canvas FindOverlayCanvas()
        {
            try
            {
                var research = GameObject.Find("OverlayUI/ResearchCanvas");
                if (research != null)
                {
                    var c = research.GetComponent<Canvas>();
                    if (c != null) return c;
                }
                var overlay = GameObject.Find("OverlayUI");
                if (overlay != null)
                {
                    var c = overlay.GetComponentInChildren<Canvas>(true);
                    if (c != null) return c;
                }
                var all = Object.FindObjectsOfType<Canvas>();
                return all.OrderByDescending(c => c.sortingOrder).FirstOrDefault();
            }
            catch
            {
                return null;
            }
        }

        public static TMP_FontAsset GetUiFont()
        {
            if (cachedUiFont != null) return cachedUiFont;
            try
            {
                var cb = FindButtonTemplate();
                var t = cb != null ? cb.GetComponentInChildren<TextMeshProUGUI>(true) : null;
                if (t != null && t.font != null) { cachedUiFont = t.font; return cachedUiFont; }
                var anyTmp = Object.FindObjectOfType<TextMeshProUGUI>();
                if (anyTmp != null && anyTmp.font != null) cachedUiFont = anyTmp.font;
            }
            catch { }
            return cachedUiFont;
        }

        public static TMP_FontAsset GetCodeFont()
        {
            if (cachedCodeFont != null) return cachedCodeFont;
            try
            {
                var ws = MainSim.Inst?.workspace;
                if (ws != null && ws.codeWindows != null)
                {
                    foreach (var cw in ws.codeWindows.Values)
                    {
                        if (cw != null && cw.CodeInput != null && cw.CodeInput.textComponent != null && cw.CodeInput.textComponent.font != null)
                        {
                            cachedCodeFont = cw.CodeInput.textComponent.font;
                            return cachedCodeFont;
                        }
                    }
                }
            }
            catch { }
            return GetUiFont();
        }

        public static ColoredButton FindButtonTemplate()
        {
            if (cachedButtonTemplate != null) return cachedButtonTemplate;
            try
            {
                var menu = Object.FindObjectOfType<Menu>();
                if (menu != null)
                {
                    var opt = AccessTools.Field(typeof(Menu), "options")?.GetValue(menu) as OptionMenu;
                    if (opt != null)
                    {
                        var prefab = AccessTools.Field(typeof(OptionMenu), "coloredButtonPrefab")?.GetValue(opt) as ColoredButton;
                        if (prefab != null) { cachedButtonTemplate = prefab; return cachedButtonTemplate; }
                    }
                }
                foreach (var cb in Object.FindObjectsOfType<ColoredButton>())
                {
                    if (cb != null && cb.GetComponentInChildren<TextMeshProUGUI>(true) != null)
                    {
                        cachedButtonTemplate = cb;
                        return cachedButtonTemplate;
                    }
                }
            }
            catch { }
            return null;
        }

        public static void DisablePersistentListeners(UnityEventBase evt)
        {
            if (evt == null) return;
            for (int i = 0; i < evt.GetPersistentEventCount(); i++)
                evt.SetPersistentListenerState(i, UnityEventCallState.Off);
        }

        /// <summary>
        /// Creates a native game button by cloning the game's ColoredButton prefab (with fallback to native uGUI Button).
        /// Matches the game's hover, press, sound, font, and tooltip system identically.
        /// </summary>
        public static ColoredButton CreateButton(Transform parent, string label, string tooltip, Action onClick, float width = -1f, float height = 30f, Color? tint = null)
        {
            var template = FindButtonTemplate();
            GameObject go;
            ColoredButton cb;

            if (template != null)
            {
                go = Object.Instantiate(template.gameObject, parent);
                go.name = "Btn_" + SanitizeName(label);
                go.SetActive(true);
                cb = go.GetComponent<ColoredButton>();
                var btn = go.GetComponent<Button>();
                if (btn != null)
                {
                    DisablePersistentListeners(btn.onClick);
                    btn.onClick = new Button.ButtonClickedEvent();
                    if (onClick != null) btn.onClick.AddListener(() => onClick());
                }
                // Remove TMPTextLocalizer if present so custom labels don't get overwritten by missing loc keys
                var loc = go.GetComponentInChildren<TMPTextLocalizer>(true);
                if (loc != null) Object.DestroyImmediate(loc);

                cb.Text = label;
                cb.tooltipDescription = tooltip ?? "";
                var txt = go.GetComponentInChildren<TextMeshProUGUI>(true);
                if (txt != null)
                {
                    txt.text = label;
                    txt.fontSize = 14f;
                    txt.enableAutoSizing = true;
                    txt.fontSizeMin = 10f;
                    txt.fontSizeMax = 15f;
                    txt.overflowMode = TextOverflowModes.Ellipsis;
                }
                if (tint.HasValue)
                {
                    var img = go.GetComponent<Image>();
                    if (img != null) img.color = tint.Value;
                }
            }
            else
            {
                go = new GameObject("Btn_" + SanitizeName(label), typeof(RectTransform), typeof(Image), typeof(Button), typeof(ColoredButton));
                go.transform.SetParent(parent, false);
                var img = go.GetComponent<Image>();
                img.color = tint ?? new Color(0.22f, 0.25f, 0.30f, 1f);
                var btn = go.GetComponent<Button>();
                if (onClick != null) btn.onClick.AddListener(() => onClick());
                cb = go.GetComponent<ColoredButton>();
                cb.tooltipDescription = tooltip ?? "";

                var txtGo = new GameObject("Text", typeof(RectTransform), typeof(TextMeshProUGUI));
                txtGo.transform.SetParent(go.transform, false);
                StretchFill((RectTransform)txtGo.transform);
                var tmp = txtGo.GetComponent<TextMeshProUGUI>();
                if (GetUiFont() != null) tmp.font = GetUiFont();
                tmp.text = label;
                tmp.fontSize = 14f;
                tmp.color = TextPrimary;
                tmp.alignment = TextAlignmentOptions.Center;
            }

            var le = go.GetComponent<LayoutElement>() ?? go.AddComponent<LayoutElement>();
            if (height > 0f) { le.preferredHeight = height; le.minHeight = height; }
            if (width > 0f) { le.preferredWidth = width; le.minWidth = width; le.flexibleWidth = 0f; }
            else { le.flexibleWidth = 0f; }

            return cb;
        }

        /// <summary>Clones an existing in-game icon button (like AddFileButton, InfoButton, or DocsWindow BackButton) cleanly.</summary>
        public static ColoredButton CloneNativeButton(GameObject sourceButton, Transform parent, string objectName, string textLabel, string tooltip, Action onClick)
        {
            var clone = Object.Instantiate(sourceButton, parent);
            clone.name = objectName;
            clone.SetActive(true);

            var btn = clone.GetComponent<Button>();
            if (btn != null)
            {
                DisablePersistentListeners(btn.onClick);
                btn.onClick = new Button.ButtonClickedEvent();
                if (onClick != null) btn.onClick.AddListener(() => onClick());
            }

            // Hide child icon sprite images (keep root button background Image intact)
            foreach (Transform child in clone.transform)
            {
                var childImg = child.GetComponent<Image>();
                if (childImg != null && child.GetComponent<TextMeshProUGUI>() == null)
                    child.gameObject.SetActive(false);
            }

            var loc = clone.GetComponentInChildren<TMPTextLocalizer>(true);
            if (loc != null) Object.DestroyImmediate(loc);

            var tmp = clone.GetComponentInChildren<TextMeshProUGUI>(true);
            if (tmp == null)
            {
                var txtGo = new GameObject("Label", typeof(RectTransform), typeof(TextMeshProUGUI));
                txtGo.transform.SetParent(clone.transform, false);
                StretchFill((RectTransform)txtGo.transform, 4f, 4f, 4f, 4f);
                tmp = txtGo.GetComponent<TextMeshProUGUI>();
                var f = GetUiFont();
                if (f != null) tmp.font = f;
                tmp.color = TextPrimary;
                tmp.alignment = TextAlignmentOptions.Center;
                tmp.fontStyle = FontStyles.Bold;
            }
            tmp.gameObject.SetActive(true);
            tmp.enableAutoSizing = true;
            tmp.fontSizeMin = 10f;
            tmp.fontSizeMax = 20f;
            tmp.text = textLabel;

            var cb = clone.GetComponent<ColoredButton>();
            if (cb != null)
            {
                cb.tooltipDescription = tooltip ?? "";
                try { cb.Text = textLabel; } catch { }
            }
            return cb;
        }

        public static GameObject CreatePanel(Transform parent, string name, Color bgColor)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            var img = go.GetComponent<Image>();
            img.color = bgColor;
            return go;
        }

        public static TextMeshProUGUI CreateLabel(Transform parent, string text, float fontSize = 14f, Color? color = null, FontStyles style = FontStyles.Normal, TextAlignmentOptions align = TextAlignmentOptions.MidlineLeft)
        {
            var go = new GameObject("Label", typeof(RectTransform), typeof(TextMeshProUGUI));
            go.transform.SetParent(parent, false);
            var tmp = go.GetComponent<TextMeshProUGUI>();
            var f = GetUiFont();
            if (f != null) tmp.font = f;
            tmp.text = text ?? "";
            tmp.fontSize = fontSize;
            tmp.color = color ?? TextPrimary;
            tmp.fontStyle = style;
            tmp.alignment = align;
            tmp.enableWordWrapping = true;
            return tmp;
        }

        public static TMP_InputField CreateInputField(Transform parent, string placeholderText, bool multiline, bool monospace = true, float fontSize = 14f)
        {
            var root = new GameObject("InputField", typeof(RectTransform), typeof(Image), typeof(TMP_InputField));
            root.transform.SetParent(parent, false);
            var bg = root.GetComponent<Image>();
            bg.color = BgEditor;

            var viewport = new GameObject("TextArea", typeof(RectTransform), typeof(RectMask2D));
            viewport.transform.SetParent(root.transform, false);
            StretchFill((RectTransform)viewport.transform, 8f, 8f, 6f, 6f);

            var textGo = new GameObject("Text", typeof(RectTransform), typeof(TextMeshProUGUI));
            textGo.transform.SetParent(viewport.transform, false);
            StretchFill((RectTransform)textGo.transform);
            var textComp = textGo.GetComponent<TextMeshProUGUI>();
            var font = monospace ? GetCodeFont() : GetUiFont();
            if (font != null) textComp.font = font;
            textComp.fontSize = fontSize;
            textComp.color = TextPrimary;
            textComp.alignment = multiline ? TextAlignmentOptions.TopLeft : TextAlignmentOptions.MidlineLeft;
            textComp.enableWordWrapping = !multiline;

            var phGo = new GameObject("Placeholder", typeof(RectTransform), typeof(TextMeshProUGUI));
            phGo.transform.SetParent(viewport.transform, false);
            StretchFill((RectTransform)phGo.transform);
            var phComp = phGo.GetComponent<TextMeshProUGUI>();
            if (font != null) phComp.font = font;
            phComp.fontSize = fontSize;
            phComp.color = new Color(TextMuted.r, TextMuted.g, TextMuted.b, 0.55f);
            phComp.text = placeholderText ?? "";
            phComp.alignment = multiline ? TextAlignmentOptions.TopLeft : TextAlignmentOptions.MidlineLeft;

            var input = root.GetComponent<TMP_InputField>();
            input.textViewport = (RectTransform)viewport.transform;
            input.textComponent = textComp;
            input.placeholder = phComp;
            input.lineType = multiline ? TMP_InputField.LineType.MultiLineNewline : TMP_InputField.LineType.SingleLine;
            input.richText = false;
            input.caretColor = Color.white;
            input.selectionColor = new Color(0.20f, 0.48f, 0.85f, 0.45f);
            input.customCaretColor = true;
            return input;
        }

        public static RectTransform CreateScrollView(Transform parent, string name, Color bgColor, bool verticalLayout = true, float spacing = 4f)
        {
            var root = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(ScrollRect));
            root.transform.SetParent(parent, false);
            root.GetComponent<Image>().color = bgColor;

            var viewport = new GameObject("Viewport", typeof(RectTransform), typeof(Image), typeof(Mask));
            viewport.transform.SetParent(root.transform, false);
            StretchFill((RectTransform)viewport.transform, 4f, 4f, 4f, 4f);
            viewport.GetComponent<Image>().color = new Color(1f, 1f, 1f, 0.01f);
            viewport.GetComponent<Mask>().showMaskGraphic = false;

            var content = new GameObject("Content", typeof(RectTransform));
            content.transform.SetParent(viewport.transform, false);
            var contentRt = (RectTransform)content.transform;
            contentRt.anchorMin = new Vector2(0f, 1f);
            contentRt.anchorMax = new Vector2(1f, 1f);
            contentRt.pivot = new Vector2(0.5f, 1f);
            contentRt.anchoredPosition = Vector2.zero;
            contentRt.sizeDelta = new Vector2(0f, 0f);

            if (verticalLayout)
            {
                var vlg = content.AddComponent<VerticalLayoutGroup>();
                vlg.spacing = spacing;
                vlg.padding = new RectOffset(4, 4, 4, 4);
                vlg.childControlWidth = true;
                vlg.childControlHeight = true;
                vlg.childForceExpandWidth = true;
                vlg.childForceExpandHeight = false;
            }
            var csf = content.AddComponent<ContentSizeFitter>();
            csf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            csf.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;

            var sr = root.GetComponent<ScrollRect>();
            sr.viewport = (RectTransform)viewport.transform;
            sr.content = contentRt;
            sr.horizontal = false;
            sr.vertical = true;
            sr.scrollSensitivity = 28f;
            sr.movementType = ScrollRect.MovementType.Clamped;

            return contentRt;
        }

        public static HorizontalLayoutGroup AddHLayout(GameObject go, float spacing = 6f, int pad = 6, bool expandWidth = false, bool expandHeight = true)
        {
            var h = go.AddComponent<HorizontalLayoutGroup>();
            h.spacing = spacing;
            h.padding = new RectOffset(pad, pad, pad, pad);
            h.childControlWidth = true;
            h.childControlHeight = true;
            h.childForceExpandWidth = expandWidth;
            h.childForceExpandHeight = expandHeight;
            h.childAlignment = TextAnchor.MiddleLeft;
            return h;
        }

        public static VerticalLayoutGroup AddVLayout(GameObject go, float spacing = 6f, int pad = 6, bool expandWidth = true, bool expandHeight = false)
        {
            var v = go.AddComponent<VerticalLayoutGroup>();
            v.spacing = spacing;
            v.padding = new RectOffset(pad, pad, pad, pad);
            v.childControlWidth = true;
            v.childControlHeight = true;
            v.childForceExpandWidth = expandWidth;
            v.childForceExpandHeight = expandHeight;
            return v;
        }

        public static void StretchFill(RectTransform rt, float left = 0f, float right = 0f, float top = 0f, float bottom = 0f)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = new Vector2(left, bottom);
            rt.offsetMax = new Vector2(-right, -top);
        }

        public static void ClearChildren(Transform parent)
        {
            if (parent == null) return;
            for (int i = parent.childCount - 1; i >= 0; i--)
                Object.Destroy(parent.GetChild(i).gameObject);
        }

        public static void SetButtonHighlight(ColoredButton cb, bool active, Color? activeColor = null)
        {
            if (cb == null) return;
            var img = cb.GetComponent<Image>();
            if (img != null)
                img.color = active ? (activeColor ?? AccentBlue) : new Color(0.20f, 0.23f, 0.28f, 1f);
        }

        private static string SanitizeName(string s)
        {
            if (string.IsNullOrEmpty(s)) return "Button";
            return new string(s.Where(c => char.IsLetterOrDigit(c) || c == '_').ToArray());
        }
    }
}
