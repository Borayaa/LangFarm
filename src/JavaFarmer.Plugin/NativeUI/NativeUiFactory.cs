// Native Unity uGUI Factory for JavaFarmer.Plugin
// Clones the game's own ColoredButton, TMP_FontAsset, TooltipAccessor, and uGUI Canvas hierarchy so every
// added button, screen, tab, scroll area, and input field matches The Farmer Was Replaced natively.
// Pure native Unity uGUI (zero legacy immediate-mode GUI).
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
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

        // Verified serialized private fields on Utils.dll ColoredButton (from game.md)
        private static readonly FieldInfo fButtonPanel = AccessTools.Field(typeof(ColoredButton), "buttonPanel");
        private static readonly FieldInfo fButton = AccessTools.Field(typeof(ColoredButton), "button");
        private static readonly FieldInfo fNameText = AccessTools.Field(typeof(ColoredButton), "nameText");
        private static readonly FieldInfo fTooltipPos = AccessTools.Field(typeof(ColoredButton), "tooltipPos");
        private static readonly FieldInfo fTooltipAnchor = AccessTools.Field(typeof(ColoredButton), "tooltipAnchor");
        private static readonly FieldInfo fNormalColor = AccessTools.Field(typeof(ColoredButton), "normalColor");
        private static readonly FieldInfo fDisabledColor = AccessTools.Field(typeof(ColoredButton), "disabledColor");
        private static readonly FieldInfo fRunningColor = AccessTools.Field(typeof(ColoredButton), "runningColor");
        private static readonly FieldInfo fResearchPlusButton = AccessTools.Field(typeof(ResearchMenu), "plusButton");

        public static readonly Color BgWindow = new Color(0.11f, 0.13f, 0.16f, 0.99f);
        public static readonly Color BgHeader = new Color(0.14f, 0.16f, 0.20f, 1f);
        public static readonly Color BgSidebar = new Color(0.09f, 0.11f, 0.14f, 1f);
        public static readonly Color BgEditor = new Color(0.08f, 0.09f, 0.12f, 1f);
        public static readonly Color BgPanel = new Color(0.13f, 0.15f, 0.19f, 1f);
        public static readonly Color BgRowAlt = new Color(0.11f, 0.13f, 0.17f, 1f);
        public static readonly Color DefaultButtonColor = new Color(0.20f, 0.23f, 0.28f, 1f);
        public static readonly Color DisabledButtonColor = new Color(0.14f, 0.16f, 0.19f, 0.75f);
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
                // 1. Exact interactive HUD Canvas from MainSim.Inst.researchMenu (verified in game.md)
                var rm = MainSim.Inst?.researchMenu;
                if (rm != null)
                {
                    var plusGo = fResearchPlusButton?.GetValue(rm) as GameObject;
                    if (plusGo != null)
                    {
                        var c = plusGo.GetComponentInParent<Canvas>();
                        if (c != null) return EnsureGraphicRaycaster(c);
                    }
                    var rmCanvas = rm.GetComponentInParent<Canvas>();
                    if (rmCanvas != null) return EnsureGraphicRaycaster(rmCanvas);
                }

                // 2. Named fallback
                var research = GameObject.Find("OverlayUI/ResearchCanvas");
                if (research != null)
                {
                    var c = research.GetComponent<Canvas>();
                    if (c != null) return EnsureGraphicRaycaster(c);
                }
                var overlay = GameObject.Find("OverlayUI");
                if (overlay != null)
                {
                    var c = overlay.GetComponentInChildren<Canvas>(true);
                    if (c != null) return EnsureGraphicRaycaster(c);
                }

                // 3. Highest-sorting active canvas
                var all = Object.FindObjectsOfType<Canvas>();
                var best = all.Where(c => c != null && c.isActiveAndEnabled).OrderByDescending(c => c.sortingOrder).FirstOrDefault()
                    ?? all.OrderByDescending(c => c.sortingOrder).FirstOrDefault();
                return EnsureGraphicRaycaster(best);
            }
            catch
            {
                return null;
            }
        }

        public static Canvas EnsureGraphicRaycaster(Canvas canvas)
        {
            if (canvas == null) return null;
            if (canvas.GetComponent<GraphicRaycaster>() == null)
                canvas.gameObject.AddComponent<GraphicRaycaster>();
            return canvas;
        }

        public static TMP_FontAsset GetUiFont()
        {
            if (cachedUiFont != null) return cachedUiFont;
            try
            {
                var cb = FindButtonTemplate();
                var t = cb != null ? (GetNameText(cb) ?? cb.GetComponentInChildren<TextMeshProUGUI>(true)) : null;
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
                var menu = MainSim.Inst?.menu ?? Object.FindObjectOfType<Menu>();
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
                    if (cb != null && GetButtonPanel(cb) != null && GetInnerButton(cb) != null &&
                        (GetNameText(cb) != null || cb.GetComponentInChildren<TextMeshProUGUI>(true) != null))
                    {
                        cachedButtonTemplate = cb;
                        return cachedButtonTemplate;
                    }
                }
            }
            catch { }
            return null;
        }

        public static Image GetButtonPanel(ColoredButton cb) => cb != null ? fButtonPanel?.GetValue(cb) as Image : null;
        public static Button GetInnerButton(ColoredButton cb) => cb != null ? fButton?.GetValue(cb) as Button : null;
        public static TextMeshProUGUI GetNameText(ColoredButton cb) => cb != null ? fNameText?.GetValue(cb) as TextMeshProUGUI : null;

        public static void DisablePersistentListeners(UnityEventBase evt)
        {
            if (evt == null) return;
            for (int i = 0; i < evt.GetPersistentEventCount(); i++)
                evt.SetPersistentListenerState(i, UnityEventCallState.Off);
        }

        private static void WireButtonClick(GameObject root, ColoredButton cb, Action onClick)
        {
            if (root == null) return;
            var allButtons = root.GetComponentsInChildren<Button>(true);
            foreach (var b in allButtons)
            {
                if (b == null) continue;
                DisablePersistentListeners(b.onClick);
                b.onClick.RemoveAllListeners();
            }

            var primary = GetInnerButton(cb)
                ?? root.GetComponent<Button>()
                ?? (allButtons.Length > 0 ? allButtons[0] : null);

            if (primary == null)
            {
                var panel = GetButtonPanel(cb);
                primary = (panel != null ? panel.gameObject : root).AddComponent<Button>();
            }

            if (cb != null)
                fButton?.SetValue(cb, primary);

            primary.interactable = true;
            if (onClick != null)
                primary.onClick.AddListener(() => onClick());
        }

        private static void EnsureTooltipWired(GameObject root, ColoredButton cb, Image panel, string tooltip)
        {
            if (cb == null) return;
            cb.tooltipDescription = tooltip ?? "";

            var existingPos = fTooltipPos?.GetValue(cb) as Transform;
            if (existingPos == null)
                fTooltipPos?.SetValue(cb, cb.transform);

            if (panel != null)
                panel.raycastTarget = true;

            bool foundAccessor = false;
            foreach (var acc in root.GetComponentsInChildren<TooltipAccessor>(true))
            {
                if (acc == null) continue;
                acc.tooltipHandler = cb.gameObject;
                foundAccessor = true;
            }

            var raycastHost = panel != null
                ? panel.gameObject
                : (GetInnerButton(cb)?.gameObject ?? cb.gameObject);

            if (raycastHost != null)
            {
                var hostAcc = raycastHost.GetComponent<TooltipAccessor>();
                if (hostAcc == null && !foundAccessor)
                    hostAcc = raycastHost.AddComponent<TooltipAccessor>();
                if (hostAcc != null)
                    hostAcc.tooltipHandler = cb.gameObject;
            }
        }

        private static void DestroyLocalizers(GameObject root)
        {
            if (root == null) return;
            foreach (var loc in root.GetComponentsInChildren<TMPTextLocalizer>(true))
            {
                if (loc != null) Object.DestroyImmediate(loc);
            }
        }

        /// <summary>
        /// Creates a native game button by cloning the game's ColoredButton prefab (with full ColoredButton fallback).
        /// Uses ColoredButton's serialized buttonPanel, button, nameText, normalColor, and TooltipAccessor so hover,
        /// click, press sound, font, and tooltips behave identically to vanilla game buttons.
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

                cb = go.GetComponent<ColoredButton>() ?? go.GetComponentInChildren<ColoredButton>(true);
                DestroyLocalizers(go);

                var panel = GetButtonPanel(cb) ?? go.GetComponent<Image>() ?? go.GetComponentInChildren<Image>(true);
                if (cb != null && panel != null)
                    fButtonPanel?.SetValue(cb, panel);

                WireButtonClick(go, cb, onClick);

                var txt = GetNameText(cb) ?? go.GetComponentInChildren<TextMeshProUGUI>(true);
                if (txt == null)
                {
                    var txtHost = panel != null ? panel.transform : go.transform;
                    var txtGo = new GameObject("Text", typeof(RectTransform), typeof(TextMeshProUGUI));
                    txtGo.transform.SetParent(txtHost, false);
                    StretchFill((RectTransform)txtGo.transform, 4f, 4f, 2f, 2f);
                    txt = txtGo.GetComponent<TextMeshProUGUI>();
                    var f = GetUiFont();
                    if (f != null) txt.font = f;
                    txt.color = TextPrimary;
                    txt.alignment = TextAlignmentOptions.Center;
                }
                txt.gameObject.SetActive(true);
                txt.raycastTarget = false;
                txt.text = label ?? "";
                txt.fontSize = 14f;
                txt.enableAutoSizing = true;
                txt.fontSizeMin = 10f;
                txt.fontSizeMax = 15f;
                txt.enableWordWrapping = false;
                txt.overflowMode = TextOverflowModes.Ellipsis;

                if (cb != null)
                {
                    fNameText?.SetValue(cb, txt);
                    EnsureTooltipWired(go, cb, panel, tooltip);
                    cb.NormalColor = tint ?? DefaultButtonColor;
                    cb.hovered = false;
                    cb.pressed = false;
                    cb.State = ColoredButton.ButtonState.normal;
                    cb.UpdateColor();
                }
            }
            else
            {
                go = new GameObject("Btn_" + SanitizeName(label), typeof(RectTransform), typeof(Image), typeof(Button), typeof(ColoredButton), typeof(TooltipAccessor));
                go.transform.SetParent(parent, false);
                var img = go.GetComponent<Image>();
                img.color = tint ?? DefaultButtonColor;
                img.raycastTarget = true;

                var btn = go.GetComponent<Button>();
                btn.targetGraphic = img;
                btn.interactable = true;
                if (onClick != null) btn.onClick.AddListener(() => onClick());

                var txtGo = new GameObject("Text", typeof(RectTransform), typeof(TextMeshProUGUI));
                txtGo.transform.SetParent(go.transform, false);
                StretchFill((RectTransform)txtGo.transform, 4f, 4f, 2f, 2f);
                var tmp = txtGo.GetComponent<TextMeshProUGUI>();
                if (GetUiFont() != null) tmp.font = GetUiFont();
                tmp.text = label ?? "";
                tmp.fontSize = 14f;
                tmp.enableAutoSizing = true;
                tmp.fontSizeMin = 10f;
                tmp.fontSizeMax = 15f;
                tmp.color = TextPrimary;
                tmp.alignment = TextAlignmentOptions.Center;
                tmp.raycastTarget = false;

                cb = go.GetComponent<ColoredButton>();
                fButtonPanel?.SetValue(cb, img);
                fButton?.SetValue(cb, btn);
                fNameText?.SetValue(cb, tmp);
                fTooltipPos?.SetValue(cb, go.transform);
                fTooltipAnchor?.SetValue(cb, TooltipInfo.Anchor.Auto);
                fNormalColor?.SetValue(cb, tint ?? DefaultButtonColor);
                fDisabledColor?.SetValue(cb, DisabledButtonColor);
                fRunningColor?.SetValue(cb, AccentGreen);
                EnsureTooltipWired(go, cb, img, tooltip);
                cb.hovered = false;
                cb.pressed = false;
                cb.State = ColoredButton.ButtonState.normal;
                cb.UpdateColor();
            }

            var le = go.GetComponent<LayoutElement>() ?? go.AddComponent<LayoutElement>();
            if (height > 0f) { le.preferredHeight = height; le.minHeight = height; }
            if (width > 0f) { le.preferredWidth = width; le.minWidth = width; le.flexibleWidth = 0f; }
            else { le.flexibleWidth = 0f; }

            return cb;
        }

        /// <summary>
        /// Clones an existing in-game icon ColoredButton (such as ResearchMenu.plusButton, infoButton, or DocsWindow's
        /// Back/Table-of-Contents button) while preserving ColoredButton.buttonPanel, Button, and TooltipAccessor intact
        /// and hiding only the decorative inner icon glyph so our crisp text label renders inside the native button frame.
        /// </summary>
        public static ColoredButton CloneNativeButton(GameObject sourceButton, Transform parent, string objectName, string textLabel, string tooltip, Action onClick)
        {
            if (sourceButton == null || parent == null) return null;

            var clone = Object.Instantiate(sourceButton, parent);
            clone.name = objectName;
            clone.SetActive(true);

            var cb = clone.GetComponent<ColoredButton>() ?? clone.GetComponentInChildren<ColoredButton>(true);
            var panel = GetButtonPanel(cb);
            var btn = GetInnerButton(cb) ?? clone.GetComponent<Button>() ?? clone.GetComponentInChildren<Button>(true);

            if (panel == null && btn != null)
                panel = btn.targetGraphic as Image ?? btn.GetComponent<Image>();
            if (panel == null)
                panel = clone.GetComponent<Image>();

            // Protect every node along the paths to ColoredButton, buttonPanel, Button, targetGraphic, and tooltipPos
            var protectedNodes = new HashSet<Transform>();
            void ProtectChain(Transform t)
            {
                while (t != null)
                {
                    protectedNodes.Add(t);
                    if (t == clone.transform) break;
                    t = t.parent;
                }
            }

            ProtectChain(clone.transform);
            if (cb != null)
            {
                ProtectChain(cb.transform);
                ProtectChain(fTooltipPos?.GetValue(cb) as Transform);
            }
            if (panel != null) ProtectChain(panel.transform);
            if (btn != null)
            {
                ProtectChain(btn.transform);
                if (btn.targetGraphic != null) ProtectChain(btn.targetGraphic.transform);
            }

            // Ensure all protected structural nodes stay active so the native button box & raycast remain intact
            foreach (var node in protectedNodes)
            {
                if (node != null && !node.gameObject.activeSelf)
                    node.gameObject.SetActive(true);
            }

            // Hide ONLY decorative icon sprites (never buttonPanel, Button, targetGraphic, or their ancestors)
            foreach (var img in clone.GetComponentsInChildren<Image>(true))
            {
                if (img == null) continue;
                if (img == panel) continue;
                if (btn != null && img == btn.targetGraphic) continue;
                if (img.GetComponent<Button>() != null || img.GetComponent<ColoredButton>() != null) continue;
                if (protectedNodes.Contains(img.transform)) continue;
                img.gameObject.SetActive(false);
            }
            foreach (var raw in clone.GetComponentsInChildren<RawImage>(true))
            {
                if (raw == null || protectedNodes.Contains(raw.transform)) continue;
                raw.gameObject.SetActive(false);
            }

            DestroyLocalizers(clone);

            if (panel != null)
            {
                panel.enabled = true;
                panel.raycastTarget = true;
            }

            if (cb == null)
            {
                cb = clone.AddComponent<ColoredButton>();
                fButtonPanel?.SetValue(cb, panel);
                fNormalColor?.SetValue(cb, panel != null ? panel.color : DefaultButtonColor);
                fDisabledColor?.SetValue(cb, DisabledButtonColor);
                fRunningColor?.SetValue(cb, AccentGreen);
                fTooltipPos?.SetValue(cb, clone.transform);
                fTooltipAnchor?.SetValue(cb, TooltipInfo.Anchor.Auto);
            }
            else if (panel != null && GetButtonPanel(cb) == null)
            {
                fButtonPanel?.SetValue(cb, panel);
            }

            // Wire click onto ColoredButton's actual serialized Button (disabling all prefab persistent listeners)
            WireButtonClick(clone, cb, onClick);

            // Place or reuse TextMeshProUGUI inside buttonPanel with raycastTarget = false so TooltipAccessor receives hover
            var tmp = GetNameText(cb) ?? clone.GetComponentInChildren<TextMeshProUGUI>(true);
            if (tmp == null)
            {
                var labelParent = panel != null ? panel.transform : cb.transform;
                var txtGo = new GameObject("Label", typeof(RectTransform), typeof(TextMeshProUGUI));
                txtGo.transform.SetParent(labelParent, false);
                StretchFill((RectTransform)txtGo.transform, 4f, 4f, 3f, 3f);
                tmp = txtGo.GetComponent<TextMeshProUGUI>();
            }

            var uiFont = GetUiFont();
            if (tmp.font == null && uiFont != null) tmp.font = uiFont;
            tmp.gameObject.SetActive(true);
            tmp.raycastTarget = false;
            tmp.color = TextPrimary;
            tmp.alignment = TextAlignmentOptions.Center;
            tmp.fontStyle = FontStyles.Bold;
            tmp.enableAutoSizing = true;
            tmp.fontSizeMin = 10f;
            tmp.fontSizeMax = 20f;
            tmp.enableWordWrapping = false;
            tmp.overflowMode = TextOverflowModes.Ellipsis;
            tmp.text = textLabel ?? "";

            fNameText?.SetValue(cb, tmp);
            EnsureTooltipWired(clone, cb, panel, tooltip);

            cb.hovered = false;
            cb.pressed = false;
            cb.State = ColoredButton.ButtonState.normal;
            cb.UpdateColor();
            return cb;
        }

        /// <summary>
        /// Replaces the text label inside a cloned native game button with a crisp centered logo Sprite,
        /// preserving hover/click/tooltip behavior identically to vanilla HUD buttons.
        /// </summary>
        public static void ApplyButtonLogo(ColoredButton cb, Sprite logo, float padding = 7f)
        {
            if (cb == null || logo == null) return;

            var tmp = GetNameText(cb) ?? cb.GetComponentInChildren<TextMeshProUGUI>(true);
            if (tmp != null)
            {
                tmp.text = "";
                tmp.gameObject.SetActive(false);
            }

            var panel = GetButtonPanel(cb);
            var host = panel != null ? panel.transform : cb.transform;

            var existing = host.Find("JavaFarmer_LogoIcon");
            GameObject iconGo = existing != null
                ? existing.gameObject
                : new GameObject("JavaFarmer_LogoIcon", typeof(RectTransform), typeof(Image));
            if (existing == null)
                iconGo.transform.SetParent(host, false);

            StretchFill((RectTransform)iconGo.transform, padding, padding, padding, padding);
            var img = iconGo.GetComponent<Image>();
            img.sprite = logo;
            img.preserveAspect = true;
            img.color = Color.white;
            img.raycastTarget = false;
            iconGo.SetActive(true);
        }

        /// <summary>
        /// Builds a crisp, fixed-height native uGUI top-bar button with an optional 18x18 logo icon.
        /// Never inherits OptionMenu prefab layout stretching so the 36px top bar stays razor-sharp.
        /// </summary>
        public static ColoredButton CreateTopBarButton(Transform parent, string label, Sprite icon, string tooltip, Action onClick, float width, float height = 26f, Color? tint = null)
        {
            var go = new GameObject("TopBtn_" + SanitizeName(label), typeof(RectTransform), typeof(Image), typeof(Button), typeof(ColoredButton), typeof(TooltipAccessor));
            go.transform.SetParent(parent, false);

            var img = go.GetComponent<Image>();
            img.color = tint ?? DefaultButtonColor;
            img.raycastTarget = true;

            var btn = go.GetComponent<Button>();
            btn.targetGraphic = img;
            btn.interactable = true;
            if (onClick != null) btn.onClick.AddListener(() => onClick());

            var hlg = go.AddComponent<HorizontalLayoutGroup>();
            hlg.spacing = 6f;
            hlg.padding = new RectOffset(8, 8, 2, 2);
            hlg.childControlWidth = false;
            hlg.childControlHeight = false;
            hlg.childForceExpandWidth = false;
            hlg.childForceExpandHeight = false;
            hlg.childAlignment = TextAnchor.MiddleCenter;

            if (icon != null)
            {
                var iconGo = new GameObject("Icon", typeof(RectTransform), typeof(Image));
                iconGo.transform.SetParent(go.transform, false);
                var iconRt = (RectTransform)iconGo.transform;
                iconRt.sizeDelta = new Vector2(18f, 18f);
                var iconImg = iconGo.GetComponent<Image>();
                iconImg.sprite = icon;
                iconImg.preserveAspect = true;
                iconImg.color = Color.white;
                iconImg.raycastTarget = false;
            }

            var txtGo = new GameObject("Text", typeof(RectTransform), typeof(TextMeshProUGUI));
            txtGo.transform.SetParent(go.transform, false);
            var txtRt = (RectTransform)txtGo.transform;
            float textWidth = icon != null ? Mathf.Max(28f, width - 38f) : Mathf.Max(28f, width - 16f);
            txtRt.sizeDelta = new Vector2(textWidth, height - 4f);
            var tmp = txtGo.GetComponent<TextMeshProUGUI>();
            if (GetUiFont() != null) tmp.font = GetUiFont();
            tmp.text = label ?? "";
            tmp.fontSize = 12.5f;
            tmp.fontStyle = FontStyles.Bold;
            tmp.color = TextPrimary;
            tmp.alignment = icon != null ? TextAlignmentOptions.MidlineLeft : TextAlignmentOptions.Center;
            tmp.enableWordWrapping = false;
            tmp.overflowMode = TextOverflowModes.Ellipsis;
            tmp.raycastTarget = false;

            var cb = go.GetComponent<ColoredButton>();
            fButtonPanel?.SetValue(cb, img);
            fButton?.SetValue(cb, btn);
            fNameText?.SetValue(cb, tmp);
            fTooltipPos?.SetValue(cb, go.transform);
            fTooltipAnchor?.SetValue(cb, TooltipInfo.Anchor.Auto);
            fNormalColor?.SetValue(cb, tint ?? DefaultButtonColor);
            fDisabledColor?.SetValue(cb, DisabledButtonColor);
            fRunningColor?.SetValue(cb, AccentGreen);
            EnsureTooltipWired(go, cb, img, tooltip);
            cb.hovered = false;
            cb.pressed = false;
            cb.State = ColoredButton.ButtonState.normal;
            cb.UpdateColor();

            var le = go.AddComponent<LayoutElement>();
            le.minWidth = width;
            le.preferredWidth = width;
            le.flexibleWidth = 0f;
            le.minHeight = height;
            le.preferredHeight = height;
            le.flexibleHeight = 0f;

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
            tmp.raycastTarget = false;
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
            cb.NormalColor = active ? (activeColor ?? AccentBlue) : DefaultButtonColor;
        }

        private static string SanitizeName(string s)
        {
            if (string.IsNullOrEmpty(s)) return "Button";
            return new string(s.Where(c => char.IsLetterOrDigit(c) || c == '_').ToArray());
        }
    }
}
