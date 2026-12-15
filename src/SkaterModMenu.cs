using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using UnityEngine.UIElements;
using UITK = UnityEngine.UIElements;

namespace SkaterMod
{
    public sealed class SkaterModMenu : MonoBehaviour
    {
        private static SkaterModMenu _instance;

        private enum MenuTab { RedTeam, BlueTeam, Presets, FirstPerson }
        private MenuTab _activeTab = MenuTab.RedTeam;
        private string _expandedFeatureKey = null;

        private UITK.VisualElement _panel;
        private UITK.VisualElement _backdrop;
        private UITK.Button _mainBtn, _pauseBtn;
        private UITK.VisualElement _lastRoot;
        private UITK.VisualElement _tabBarVE;
        private UITK.VisualElement _contentVE;

        private UIManager _uiManager;
        private UIMainMenu _mainMenu;
        private UIPauseMenu _pauseMenu;

        private float _nextUIProbeAt = 0f;
        private bool _mainBtnWired;
        private bool _pauseBtnWired;

        private bool _savedCursorState = false;
        private CursorLockMode _prevLockState = CursorLockMode.None;
        private bool _prevCursorVisible = false;

        // UI Palette
        private static readonly Color32 PanelBg = new Color32(26, 28, 34, 255);
        private static readonly Color32 RowBg = new Color32(42, 45, 54, 255);
        private static readonly Color32 PickerBg = new Color32(33, 36, 44, 255);
        private static readonly Color32 ButtonBg = new Color32(55, 59, 70, 255);
        private static readonly Color32 TabActiveBg = new Color32(235, 238, 245, 255);
        private static readonly Color32 SectionHeaderColor = new Color32(165, 175, 195, 255);
        private static Font _uiTextFont;

        private static readonly string[] QuickPalette =
        {
            "#C81E1E", "#8B0000", "#E85D04", "#F4B400",
            "#1E7A3E", "#008080", "#1554C8", "#0E2A5C",
            "#5B2C8E", "#FFFFFF", "#D6DCE6", "#7A8291",
            "#2B2E36", "#121318"
        };

        private static readonly FieldInfo _fiMainSettings =
            typeof(UIMainMenu).GetField("settingsButton", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo _fiPauseSettings =
            typeof(UIPauseMenu).GetField("settingsButton", BindingFlags.Instance | BindingFlags.NonPublic);

        private static Font GetUIFont()
        {
            if (_uiTextFont != null) return _uiTextFont;
            try { _uiTextFont = Resources.GetBuiltinResource<Font>("Arial.ttf"); } catch { }
            return _uiTextFont;
        }

        private static void MakeReadable(UITK.Label l, int fontSize = 15, Color? color = null)
        {
            l.style.color = color ?? Color.white;
            l.style.fontSize = fontSize;
            l.style.unityFont = GetUIFont();
        }

        void Awake()
        {
            if (_instance != null && _instance != this)
            {
                Destroy(gameObject);
                return;
            }
            _instance = this;
            DontDestroyOnLoad(gameObject);
        }

        private void OnDestroy()
        {
            try
            {
                _panel?.RemoveFromHierarchy();
                _backdrop?.RemoveFromHierarchy();
                _mainBtn?.RemoveFromHierarchy();
                _pauseBtn?.RemoveFromHierarchy();
            }
            catch { }
        }

        private void Update()
        {
            if (_panel != null && _panel.style.display == UITK.DisplayStyle.Flex)
            {
                var kb = UnityEngine.InputSystem.Keyboard.current;
                if (kb != null && kb.escapeKey.wasPressedThisFrame) ClosePanel();
            }

            if (Time.unscaledTime < _nextUIProbeAt) return;
            _nextUIProbeAt = Time.unscaledTime + 0.75f;

            try
            {
                if (_uiManager == null)
                    _uiManager = FindAnyObjectByType<UIManager>(FindObjectsInactive.Include);

                var root = _uiManager != null ? _uiManager.RootVisualElement : null;
                if (root == null) return;

                if (_lastRoot != root)
                {
                    _lastRoot = root;
                    _mainBtnWired = false;
                    _pauseBtnWired = false;
                    _mainBtn?.RemoveFromHierarchy();
                    _pauseBtn?.RemoveFromHierarchy();
                    _mainBtn = null;
                    _pauseBtn = null;
                    _backdrop?.RemoveFromHierarchy();
                    _panel?.RemoveFromHierarchy();
                    _backdrop = null;
                    _panel = null;
                }

                if (!_mainBtnWired || !_pauseBtnWired) TryWireButtonsOnce(root);
                if (_panel == null) BuildPanel(root);
            }
            catch (Exception e) { Debug.LogException(e); }
        }

        private static void CopyClasses(UITK.VisualElement from, UITK.VisualElement to)
        {
            if (from == null || to == null) return;
            foreach (var cls in from.GetClasses()) to.AddToClassList(cls);
        }

        private static UITK.Button MakeSiblingButton(UITK.Button reference, string text, Action onClick)
        {
            var b = new UITK.Button(onClick) { text = text };
            CopyClasses(reference, b);
            b.name = text.Replace(" ", "_") + "_SkaterMod";
            b.pickingMode = UITK.PickingMode.Position;
            b.style.backgroundColor = new UITK.StyleColor(ButtonBg);
            b.style.unityTextAlign = TextAnchor.MiddleLeft;
            b.style.width = reference.style.width;
            b.style.height = reference.style.height;
            b.style.marginTop = 8f;
            b.style.paddingLeft = 15f;
            return b;
        }

        private void TryWireButtonsOnce(UITK.VisualElement root)
        {
            if (root == null) return;

            if (!_mainBtnWired)
            {
                if (_mainMenu == null) _mainMenu = FindAnyObjectByType<UIMainMenu>(FindObjectsInactive.Include);
                if (_mainMenu != null && _fiMainSettings != null)
                {
                    var refBtn = _fiMainSettings.GetValue(_mainMenu) as UITK.Button;
                    if (refBtn?.parent != null)
                    {
                        if (refBtn.parent.Query<UITK.Button>("PLAYER_MODEL_SkaterMod").First() == null)
                        {
                            _mainBtn = MakeSiblingButton(refBtn, "PLAYER MODEL", OpenPanel);
                            refBtn.parent.Insert(Math.Min(4, refBtn.parent.childCount), _mainBtn);
                        }
                        _mainBtnWired = true;
                    }
                }
            }

            if (!_pauseBtnWired)
            {
                if (_pauseMenu == null) _pauseMenu = FindAnyObjectByType<UIPauseMenu>(FindObjectsInactive.Include);
                if (_pauseMenu != null && _fiPauseSettings != null)
                {
                    var refBtn = _fiPauseSettings.GetValue(_pauseMenu) as UITK.Button;
                    if (refBtn?.parent != null)
                    {
                        if (refBtn.parent.Query<UITK.Button>("PLAYER_MODEL_SkaterMod").First() == null)
                        {
                            _pauseBtn = MakeSiblingButton(refBtn, "PLAYER MODEL", OpenPanel);
                            refBtn.parent.Insert(Math.Min(1, refBtn.parent.childCount), _pauseBtn);
                        }
                        _pauseBtnWired = true;
                    }
                }
            }
        }

        public void OpenPanel()
        {
            if (_panel == null) { TryWireButtonsOnce(_lastRoot); if (_panel == null) return; }

            if (!_savedCursorState)
            {
                _prevLockState = UnityEngine.Cursor.lockState;
                _prevCursorVisible = UnityEngine.Cursor.visible;
                _savedCursorState = true;
            }

            UnityEngine.Cursor.lockState = CursorLockMode.None;
            UnityEngine.Cursor.visible = true;

            _backdrop.style.display = UITK.DisplayStyle.Flex;
            _backdrop.BringToFront();
            _panel.style.display = UITK.DisplayStyle.Flex;
            _panel.BringToFront();

            RenderActiveTab();
        }

        public void ClosePanel()
        {
            if (_panel == null) return;
            ModConfigManager.SaveConfig();

            _backdrop.style.display = UITK.DisplayStyle.None;
            _panel.style.display = UITK.DisplayStyle.None;

            if (_savedCursorState)
            {
                UnityEngine.Cursor.lockState = _prevLockState;
                UnityEngine.Cursor.visible = _prevCursorVisible;
                _savedCursorState = false;
            }
        }

        private void BuildPanel(UITK.VisualElement root)
        {
            _backdrop = new UITK.VisualElement { name = "SkaterMod_Backdrop" };
            _backdrop.style.position = UITK.Position.Absolute;
            _backdrop.style.left = 0; _backdrop.style.top = 0; _backdrop.style.right = 0; _backdrop.style.bottom = 0;
            _backdrop.style.backgroundColor = new Color(0f, 0f, 0f, 0.72f);
            _backdrop.style.display = UITK.DisplayStyle.None;
            _backdrop.pickingMode = UITK.PickingMode.Position;
            _backdrop.RegisterCallback<UITK.PointerUpEvent>(_ => ClosePanel());
            root.Add(_backdrop);

            _panel = new UITK.VisualElement { name = "SkaterMod_Panel" };
            _panel.style.position = UITK.Position.Absolute;
            _panel.style.left = new UITK.Length(50, UITK.LengthUnit.Percent);
            _panel.style.top = new UITK.Length(50, UITK.LengthUnit.Percent);
            _panel.style.translate = new UITK.Translate(
                new UITK.Length(-50, UITK.LengthUnit.Percent),
                new UITK.Length(-50, UITK.LengthUnit.Percent), 0f);
            _panel.style.width = 920;
            _panel.style.height = new UITK.Length(78, UITK.LengthUnit.Percent);
            _panel.style.backgroundColor = new StyleColor(PanelBg);
            _panel.style.paddingLeft = 18; _panel.style.paddingRight = 18;
            _panel.style.paddingTop = 16; _panel.style.paddingBottom = 16;
            _panel.style.display = UITK.DisplayStyle.None;
            root.Add(_panel);

            var title = new UITK.Label("SKATER CUSTOMIZATION");
            MakeReadable(title, 28, Color.white);
            title.style.unityFontStyleAndWeight = FontStyle.Bold;
            title.style.marginBottom = 12;
            _panel.Add(title);

            // Tabs
            _tabBarVE = new UITK.VisualElement();
            _tabBarVE.style.flexDirection = FlexDirection.Row;
            _tabBarVE.style.marginBottom = 12;
            _panel.Add(_tabBarVE);

            // Scrollable Body
            var scroll = new UITK.ScrollView
            {
                verticalScrollerVisibility = UITK.ScrollerVisibility.Auto,
                horizontalScrollerVisibility = UITK.ScrollerVisibility.Hidden
            };
            scroll.style.flexGrow = 1;
            _panel.Add(scroll);

            _contentVE = new UITK.VisualElement();
            _contentVE.style.paddingRight = 6;
            scroll.Add(_contentVE);

            // Footer Buttons
            var footer = new UITK.VisualElement();
            footer.style.flexDirection = FlexDirection.Row;
            footer.style.justifyContent = Justify.Center;
            footer.style.marginTop = 12;
            _panel.Add(footer);

            footer.Add(MakeFooterButton("RESET DEFAULTS", 230, ResetToDefault));
            footer.Add(MakeFooterButton("CLOSE", 180, ClosePanel));

            RenderActiveTab();
        }

        private UITK.Button MakeFooterButton(string label, float width, Action onClick)
        {
            var btn = new UITK.Button(onClick) { text = label };
            btn.style.height = 46;
            btn.style.width = width;
            btn.style.marginLeft = 6;
            btn.style.marginRight = 6;
            btn.style.backgroundColor = new StyleColor(ButtonBg);
            btn.style.color = Color.white;
            btn.style.fontSize = 18;
            btn.style.unityFont = GetUIFont();
            btn.style.unityTextAlign = TextAnchor.MiddleCenter;
            btn.RegisterCallback<PointerEnterEvent>(_ => { btn.style.backgroundColor = Color.white; btn.style.color = Color.black; });
            btn.RegisterCallback<PointerLeaveEvent>(_ => { btn.style.backgroundColor = new StyleColor(ButtonBg); btn.style.color = Color.white; });
            return btn;
        }

        private void BuildTabBar()
        {
            _tabBarVE.Clear();
            AddTabButton("RED TEAM", MenuTab.RedTeam);
            AddTabButton("BLUE TEAM", MenuTab.BlueTeam);
            AddTabButton("PRESETS", MenuTab.Presets);
            AddTabButton("FIRST PERSON", MenuTab.FirstPerson);
        }

        private void AddTabButton(string text, MenuTab tab)
        {
            bool active = (_activeTab == tab);
            var btn = new UITK.Button(() =>
            {
                _activeTab = tab;
                _expandedFeatureKey = null;
                RenderActiveTab();
            }) { text = text };

            btn.style.flexGrow = 1;
            btn.style.height = 40;
            btn.style.marginRight = 6;
            btn.style.fontSize = 15;
            btn.style.unityFont = GetUIFont();
            btn.style.unityFontStyleAndWeight = FontStyle.Bold;
            btn.style.backgroundColor = active ? new StyleColor(TabActiveBg) : new StyleColor(ButtonBg);
            btn.style.color = active ? Color.black : Color.white;
            _tabBarVE.Add(btn);
        }

        private void RenderActiveTab()
        {
            BuildTabBar();
            _contentVE.Clear();

            switch (_activeTab)
            {
                case MenuTab.RedTeam:
                    RenderTeamEditor("RED", SkaterModPlugin.Config.RedTeam, SkaterModPlugin.Config.BlueTeam);
                    break;
                case MenuTab.BlueTeam:
                    RenderTeamEditor("BLUE", SkaterModPlugin.Config.BlueTeam, SkaterModPlugin.Config.RedTeam);
                    break;
                case MenuTab.Presets:
                    RenderPresetsTab();
                    break;
                case MenuTab.FirstPerson:
                    RenderFirstPersonTab();
                    break;
            }
        }

        private void RenderTeamEditor(string teamTag, TeamAppearanceConfig cfg, TeamAppearanceConfig otherTeam)
        {
            // Utility bar: copy gear colors
            var utilRow = new UITK.VisualElement();
            utilRow.style.flexDirection = FlexDirection.Row;
            utilRow.style.justifyContent = Justify.SpaceBetween;
            utilRow.style.alignItems = Align.Center;
            utilRow.style.marginBottom = 10;

            var hint = new UITK.Label("Click any color swatch below to edit RGB, Hex, or choose a quick palette color.");
            MakeReadable(hint, 13, new Color(0.75f, 0.78f, 0.85f));
            utilRow.Add(hint);

            var copyGearBtn = new UITK.Button(() =>
            {
                otherTeam.Pants = cfg.Pants;
                otherTeam.PantsAccent = cfg.PantsAccent;
                otherTeam.GlovesPrimary = cfg.GlovesPrimary;
                otherTeam.SkateBoot = cfg.SkateBoot;
                otherTeam.SkateHolder = cfg.SkateHolder;
                otherTeam.SkateBlade = cfg.SkateBlade;
                ApplyAndSave();
            }) { text = "COPY GEAR TO OTHER TEAM" };

            copyGearBtn.style.height = 32;
            copyGearBtn.style.paddingLeft = 12;
            copyGearBtn.style.paddingRight = 12;
            copyGearBtn.style.backgroundColor = new StyleColor(ButtonBg);
            copyGearBtn.style.color = Color.white;
            copyGearBtn.style.fontSize = 12;
            copyGearBtn.style.unityFont = GetUIFont();
            utilRow.Add(copyGearBtn);
            _contentVE.Add(utilRow);

            AddSectionHeader("JERSEY");
            AddColorFeatureRow(teamTag + "_J1", "JERSEY PRIMARY", () => cfg.JerseyPrimary, v => cfg.JerseyPrimary = v);
            AddColorFeatureRow(teamTag + "_J2", "JERSEY SECONDARY (YOKE & STRIPES)", () => cfg.JerseySecondary, v => cfg.JerseySecondary = v);
            AddColorFeatureRow(teamTag + "_J3", "JERSEY TRIM & COLLAR", () => cfg.JerseyTrim, v => cfg.JerseyTrim = v);

            AddSectionHeader("PANTS & SOCKS");
            AddColorFeatureRow(teamTag + "_P1", "HOCKEY PANTS", () => cfg.Pants, v => cfg.Pants = v);
            AddColorFeatureRow(teamTag + "_P2", "PANTS SIDE STRIPE & BELT", () => cfg.PantsAccent, v => cfg.PantsAccent = v);
            AddColorFeatureRow(teamTag + "_S1", "SOCKS PRIMARY", () => cfg.SocksPrimary, v => cfg.SocksPrimary = v);
            AddColorFeatureRow(teamTag + "_S2", "SOCK STRIPES", () => cfg.SocksStripe, v => cfg.SocksStripe = v);

            AddSectionHeader("GLOVES & SKATES");
            AddColorFeatureRow(teamTag + "_G1", "GLOVES PRIMARY", () => cfg.GlovesPrimary, v => cfg.GlovesPrimary = v);
            AddColorFeatureRow(teamTag + "_G2", "GLOVES CUFF & ACCENT", () => cfg.GlovesAccent, v => cfg.GlovesAccent = v);
            AddColorFeatureRow(teamTag + "_K1", "SKATE BOOT", () => cfg.SkateBoot, v => cfg.SkateBoot = v);
            AddColorFeatureRow(teamTag + "_K2", "BLADE HOLDER & LACES", () => cfg.SkateHolder, v => cfg.SkateHolder = v);
            AddColorFeatureRow(teamTag + "_K3", "STEEL BLADE", () => cfg.SkateBlade, v => cfg.SkateBlade = v);
        }

        private void AddSectionHeader(string text)
        {
            var lab = new UITK.Label(text);
            MakeReadable(lab, 13, SectionHeaderColor);
            lab.style.unityFontStyleAndWeight = FontStyle.Bold;
            lab.style.marginTop = 10;
            lab.style.marginBottom = 6;
            _contentVE.Add(lab);
        }

        private void AddColorFeatureRow(string key, string label, Func<string> getter, Action<string> setter)
        {
            Color currentCol = TeamAppearanceConfig.ParseHex(getter(), Color.white);
            bool isExpanded = (_expandedFeatureKey == key);

            var wrapper = new UITK.VisualElement();
            wrapper.style.marginBottom = 6;

            var row = new UITK.VisualElement();
            row.style.flexDirection = FlexDirection.Row;
            row.style.alignItems = Align.Center;
            row.style.height = 46;
            row.style.backgroundColor = new StyleColor(RowBg);
            row.style.paddingLeft = 14;
            row.style.paddingRight = 14;

            var title = new UITK.Label(label);
            MakeReadable(title, 15, Color.white);
            title.style.flexGrow = 1;
            row.Add(title);

            var hexLabel = new UITK.Label(getter().ToUpperInvariant());
            MakeReadable(hexLabel, 13, new Color(0.8f, 0.82f, 0.88f));
            hexLabel.style.marginRight = 12;
            row.Add(hexLabel);

            var swatchBtn = new UITK.Button(() =>
            {
                _expandedFeatureKey = isExpanded ? null : key;
                RenderActiveTab();
            }) { text = isExpanded ? "HIDE" : "EDIT" };

            swatchBtn.style.width = 110;
            swatchBtn.style.height = 30;
            swatchBtn.style.backgroundColor = new StyleColor(currentCol);
            float lum = currentCol.r * 0.299f + currentCol.g * 0.587f + currentCol.b * 0.114f;
            swatchBtn.style.color = lum > 0.55f ? Color.black : Color.white;
            swatchBtn.style.unityFont = GetUIFont();
            swatchBtn.style.unityFontStyleAndWeight = FontStyle.Bold;
            swatchBtn.style.borderTopWidth = 2; swatchBtn.style.borderBottomWidth = 2;
            swatchBtn.style.borderLeftWidth = 2; swatchBtn.style.borderRightWidth = 2;
            swatchBtn.style.borderTopColor = Color.white; swatchBtn.style.borderBottomColor = Color.white;
            swatchBtn.style.borderLeftColor = Color.white; swatchBtn.style.borderRightColor = Color.white;
            row.Add(swatchBtn);

            wrapper.Add(row);

            if (isExpanded)
            {
                wrapper.Add(BuildInlineColorPicker(currentCol, swatchBtn, hexLabel, newHex =>
                {
                    setter(newHex);
                    ApplyAndSave();
                }));
            }

            _contentVE.Add(wrapper);
        }

        private UITK.VisualElement BuildInlineColorPicker(
            Color startColor,
            UITK.Button swatchPreview,
            UITK.Label hexReadout,
            Action<string> onHexChanged)
        {
            var box = new UITK.VisualElement();
            box.style.backgroundColor = new StyleColor(PickerBg);
            box.style.paddingLeft = 14; box.style.paddingRight = 14;
            box.style.paddingTop = 10; box.style.paddingBottom = 12;

            Color32 c32 = startColor;
            int r = c32.r, g = c32.g, b = c32.b;
            bool suppressEvents = false;

            UITK.SliderInt rSlider = null, gSlider = null, bSlider = null;
            UITK.TextField hexField = null;

            void CommitColor(int nr, int ng, int nb, bool updateSliders, bool updateHexField)
            {
                r = Mathf.Clamp(nr, 0, 255);
                g = Mathf.Clamp(ng, 0, 255);
                b = Mathf.Clamp(nb, 0, 255);

                Color col = new Color32((byte)r, (byte)g, (byte)b, 255);
                string hex = "#" + ColorUtility.ToHtmlStringRGB(col);

                swatchPreview.style.backgroundColor = new StyleColor(col);
                float lum = col.r * 0.299f + col.g * 0.587f + col.b * 0.114f;
                swatchPreview.style.color = lum > 0.55f ? Color.black : Color.white;
                hexReadout.text = hex;

                suppressEvents = true;
                if (updateSliders)
                {
                    rSlider?.SetValueWithoutNotify(r);
                    gSlider?.SetValueWithoutNotify(g);
                    bSlider?.SetValueWithoutNotify(b);
                }
                if (updateHexField) hexField?.SetValueWithoutNotify(hex);
                suppressEvents = false;

                onHexChanged(hex);
            }

            // Quick palette chips
            var paletteRow = new UITK.VisualElement();
            paletteRow.style.flexDirection = FlexDirection.Row;
            paletteRow.style.flexWrap = Wrap.Wrap;
            paletteRow.style.marginBottom = 10;

            foreach (string palHex in QuickPalette)
            {
                Color pCol = TeamAppearanceConfig.ParseHex(palHex, Color.white);
                var chip = new UITK.Button(() =>
                {
                    Color32 pc = pCol;
                    CommitColor(pc.r, pc.g, pc.b, true, true);
                });
                chip.style.width = 34;
                chip.style.height = 26;
                chip.style.marginRight = 5;
                chip.style.marginBottom = 5;
                chip.style.backgroundColor = new StyleColor(pCol);
                paletteRow.Add(chip);
            }
            box.Add(paletteRow);

            // R / G / B sliders
            rSlider = MakeChannelSlider("RED", r, val => { if (!suppressEvents) CommitColor(val, g, b, false, true); });
            gSlider = MakeChannelSlider("GREEN", g, val => { if (!suppressEvents) CommitColor(r, val, b, false, true); });
            bSlider = MakeChannelSlider("BLUE", b, val => { if (!suppressEvents) CommitColor(r, g, val, false, true); });
            box.Add(rSlider);
            box.Add(gSlider);
            box.Add(bSlider);

            // Direct Hex Input
            var hexRow = new UITK.VisualElement();
            hexRow.style.flexDirection = FlexDirection.Row;
            hexRow.style.alignItems = Align.Center;
            hexRow.style.marginTop = 6;

            var hexLab = new UITK.Label("HEX CODE:");
            MakeReadable(hexLab, 13, Color.white);
            hexLab.style.width = 90;
            hexRow.Add(hexLab);

            hexField = new UITK.TextField { value = "#" + ColorUtility.ToHtmlStringRGB(startColor), maxLength = 7 };
            hexField.style.width = 140;
            hexField.RegisterValueChangedCallback(ev =>
            {
                if (suppressEvents) return;
                string txt = ev.newValue?.Trim() ?? "";
                if (!txt.StartsWith("#")) txt = "#" + txt;
                if (txt.Length == 7 && ColorUtility.TryParseHtmlString(txt, out Color parsed))
                {
                    Color32 pc = parsed;
                    CommitColor(pc.r, pc.g, pc.b, true, false);
                }
            });
            hexRow.Add(hexField);
            box.Add(hexRow);

            return box;
        }

        private UITK.SliderInt MakeChannelSlider(string label, int initial, Action<int> onChanged)
        {
            var slider = new UITK.SliderInt(label, 0, 255) { value = initial, showInputField = true };
            slider.style.marginBottom = 4;
            slider.labelElement.style.color = Color.white;
            slider.labelElement.style.minWidth = 70;
            slider.labelElement.style.unityFont = GetUIFont();
            slider.RegisterValueChangedCallback(ev => onChanged(ev.newValue));
            return slider;
        }

        private void RenderPresetsTab()
        {
            AddSectionHeader("ONE-CLICK TEAM PRESETS");

            AddPresetRow("CLASSIC PUCK RED & BLUE",
                TeamAppearanceConfig.CreateDefaultRed(),
                TeamAppearanceConfig.CreateDefaultBlue());

            AddPresetRow("ORIGINAL SIX (DETROIT RED vs TORONTO ROYAL)",
                new TeamAppearanceConfig
                {
                    JerseyPrimary = "#CE1126", JerseySecondary = "#FFFFFF", JerseyTrim = "#CE1126",
                    Pants = "#CE1126", PantsAccent = "#FFFFFF",
                    SocksPrimary = "#CE1126", SocksStripe = "#FFFFFF",
                    GlovesPrimary = "#CE1126", GlovesAccent = "#FFFFFF",
                    SkateBoot = "#141518", SkateHolder = "#FFFFFF", SkateBlade = "#DCE2EB"
                },
                new TeamAppearanceConfig
                {
                    JerseyPrimary = "#00205B", JerseySecondary = "#FFFFFF", JerseyTrim = "#00205B",
                    Pants = "#00205B", PantsAccent = "#FFFFFF",
                    SocksPrimary = "#00205B", SocksStripe = "#FFFFFF",
                    GlovesPrimary = "#00205B", GlovesAccent = "#FFFFFF",
                    SkateBoot = "#141518", SkateHolder = "#FFFFFF", SkateBlade = "#DCE2EB"
                });

            AddPresetRow("BLACK & GOLD vs NORDIC TEAL",
                new TeamAppearanceConfig
                {
                    JerseyPrimary = "#141519", JerseySecondary = "#FFB81C", JerseyTrim = "#FFFFFF",
                    Pants = "#141519", PantsAccent = "#FFB81C",
                    SocksPrimary = "#141519", SocksStripe = "#FFB81C",
                    GlovesPrimary = "#141519", GlovesAccent = "#FFB81C",
                    SkateBoot = "#141519", SkateHolder = "#FFFFFF", SkateBlade = "#DCE2EB"
                },
                new TeamAppearanceConfig
                {
                    JerseyPrimary = "#006D75", JerseySecondary = "#EA7200", JerseyTrim = "#12151C",
                    Pants = "#12151C", PantsAccent = "#006D75",
                    SocksPrimary = "#006D75", SocksStripe = "#FFFFFF",
                    GlovesPrimary = "#12151C", GlovesAccent = "#006D75",
                    SkateBoot = "#141519", SkateHolder = "#FFFFFF", SkateBlade = "#DCE2EB"
                });

            AddPresetRow("STEALTH CRIMSON vs ICE WHITE",
                new TeamAppearanceConfig
                {
                    JerseyPrimary = "#1C1D22", JerseySecondary = "#B8142C", JerseyTrim = "#40434E",
                    Pants = "#121318", PantsAccent = "#B8142C",
                    SocksPrimary = "#1C1D22", SocksStripe = "#B8142C",
                    GlovesPrimary = "#121318", GlovesAccent = "#B8142C",
                    SkateBoot = "#101114", SkateHolder = "#1C1D22", SkateBlade = "#B8C4D4"
                },
                new TeamAppearanceConfig
                {
                    JerseyPrimary = "#F2F5FA", JerseySecondary = "#1E6FD9", JerseyTrim = "#0F2952",
                    Pants = "#0F2952", PantsAccent = "#F2F5FA",
                    SocksPrimary = "#F2F5FA", SocksStripe = "#1E6FD9",
                    GlovesPrimary = "#0F2952", GlovesAccent = "#F2F5FA",
                    SkateBoot = "#181A1F", SkateHolder = "#F2F5FA", SkateBlade = "#E0E6F0"
                });
        }

        private void AddPresetRow(string name, TeamAppearanceConfig redPreset, TeamAppearanceConfig bluePreset)
        {
            var row = new UITK.VisualElement();
            row.style.flexDirection = FlexDirection.Row;
            row.style.alignItems = Align.Center;
            row.style.height = 54;
            row.style.marginBottom = 8;
            row.style.backgroundColor = new StyleColor(RowBg);
            row.style.paddingLeft = 14;
            row.style.paddingRight = 14;

            var lab = new UITK.Label(name);
            MakeReadable(lab, 15, Color.white);
            lab.style.flexGrow = 1;
            row.Add(lab);

            // Preview chips
            AddMiniChip(row, redPreset.JerseyPrimary);
            AddMiniChip(row, redPreset.JerseySecondary);
            AddMiniChip(row, bluePreset.JerseyPrimary);
            AddMiniChip(row, bluePreset.JerseySecondary);

            var applyBtn = new UITK.Button(() =>
            {
                SkaterModPlugin.Config.RedTeam = redPreset.Clone();
                SkaterModPlugin.Config.BlueTeam = bluePreset.Clone();
                ApplyAndSave();
            }) { text = "APPLY" };

            applyBtn.style.width = 96;
            applyBtn.style.height = 34;
            applyBtn.style.marginLeft = 10;
            applyBtn.style.backgroundColor = new StyleColor(ButtonBg);
            applyBtn.style.color = Color.white;
            applyBtn.style.unityFont = GetUIFont();
            applyBtn.style.unityFontStyleAndWeight = FontStyle.Bold;
            row.Add(applyBtn);

            _contentVE.Add(row);
        }

        private static void AddMiniChip(UITK.VisualElement parent, string hex)
        {
            var chip = new UITK.VisualElement();
            chip.style.width = 20;
            chip.style.height = 20;
            chip.style.marginLeft = 4;
            chip.style.backgroundColor = new StyleColor(TeamAppearanceConfig.ParseHex(hex, Color.white));
            parent.Add(chip);
        }

        private void RenderFirstPersonTab()
        {
            AddSectionHeader("FIRST-PERSON BODY VISIBILITY (APPLIES IMMEDIATELY)");

            _contentVE.Add(MakeToggleRow("SHOW ARMS", SkaterModPlugin.Config.ShowFirstPersonArms, on =>
            {
                SkaterModPlugin.Config.ShowFirstPersonArms = on;
                ModConfigManager.SaveConfig();
                SkaterModPlugin.RefreshLocalPlayerVisibility();
            }));

            _contentVE.Add(MakeToggleRow("SHOW GLOVES", SkaterModPlugin.Config.ShowFirstPersonGloves, on =>
            {
                SkaterModPlugin.Config.ShowFirstPersonGloves = on;
                ModConfigManager.SaveConfig();
                SkaterModPlugin.RefreshLocalPlayerVisibility();
            }));

            _contentVE.Add(MakeToggleRow("SHOW TORSO & NECK", SkaterModPlugin.Config.ShowFirstPersonTorso, on =>
            {
                SkaterModPlugin.Config.ShowFirstPersonTorso = on;
                ModConfigManager.SaveConfig();
                SkaterModPlugin.RefreshLocalPlayerVisibility();
            }));

            _contentVE.Add(MakeToggleRow("SHOW LEGS & SKATES", SkaterModPlugin.Config.ShowFirstPersonLegs, on =>
            {
                SkaterModPlugin.Config.ShowFirstPersonLegs = on;
                ModConfigManager.SaveConfig();
                SkaterModPlugin.RefreshLocalPlayerVisibility();
            }));
        }

        private UITK.VisualElement MakeToggleRow(string label, bool start, Action<bool> onChange)
        {
            var row = new UITK.VisualElement
            {
                style =
                {
                    flexDirection = FlexDirection.Row,
                    alignItems = Align.Center,
                    height = 48,
                    marginBottom = 8,
                    backgroundColor = new StyleColor(RowBg),
                    paddingLeft = 14,
                    paddingRight = 14
                }
            };

            var lab = new UITK.Label(label);
            MakeReadable(lab, 15, Color.white);
            lab.style.flexGrow = 1;
            row.Add(lab);

            var toggle = new UITK.Toggle { value = start };
            toggle.RegisterValueChangedCallback(ev => onChange?.Invoke(ev.newValue));
            row.Add(toggle);
            return row;
        }

        private void ApplyAndSave()
        {
            ModConfigManager.SaveConfig();
            SkaterModPlugin.RefreshAllSkaterAppearances();
        }

        private void ResetToDefault()
        {
            var def = new ModConfig();
            SkaterModPlugin.Config.RedTeam = def.RedTeam;
            SkaterModPlugin.Config.BlueTeam = def.BlueTeam;
            SkaterModPlugin.Config.ShowFirstPersonArms = def.ShowFirstPersonArms;
            SkaterModPlugin.Config.ShowFirstPersonGloves = def.ShowFirstPersonGloves;
            SkaterModPlugin.Config.ShowFirstPersonTorso = def.ShowFirstPersonTorso;
            SkaterModPlugin.Config.ShowFirstPersonLegs = def.ShowFirstPersonLegs;
            ModConfigManager.SaveConfig();
            SkaterModPlugin.RefreshAllSkaterAppearances();
            SkaterModPlugin.RefreshLocalPlayerVisibility();
            RenderActiveTab();
        }
    }
}