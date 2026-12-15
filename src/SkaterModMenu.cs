using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEngine;
using UnityEngine.UIElements;
using UITK = UnityEngine.UIElements;

namespace SkaterMod
{
    public sealed class SkaterModMenu : MonoBehaviour
    {
        private static SkaterModMenu _instance;

        private enum MenuTab { RedTeam, BlueTeam, ReskinPacks, Presets, FirstPerson }
        private MenuTab _activeTab = MenuTab.RedTeam;
        private string _expandedFeatureKey = null;

        // 3D Preview state
        private SkaterPreviewStage _previewStage;
        private UITK.Image _previewImage;
        private UITK.Label _previewCaptionLabel;
        private UITK.Button _previewRedBtn, _previewBlueBtn, _spinToggleBtn;
        private bool _previewShowingBlue = false;
        private bool _isDraggingPreview = false;
        private float _lastDragX = 0f;

        // Reskin Packs UI state
        private bool _reskinTargetBlue = false;
        private bool _reskinExtractLogo = true;
        private bool _reskinSyncGear = true;
        private string _selectedPackId = null;
        private int _selJerseyIdx = 0;
        private int _selPantsIdx = 0; // 0 = Auto/None, 1..N = entry index+1
        private int _selHelmetIdx = 0;
        private int _selMaskIdx = 0;
        private int _selPadIdx = 0;
        private string _reskinStatusText = "";
        private List<ReskinPackManifest> _cachedPacks = null;

        // Debounced saving for buttery-smooth slider dragging
        private bool _configDirty = false;
        private float _nextSaveAt = 0f;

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
        private static readonly Color32 PanelBg = new Color32(24, 26, 32, 255);
        private static readonly Color32 CardBg = new Color32(31, 34, 42, 255);
        private static readonly Color32 RowBg = new Color32(42, 45, 54, 255);
        private static readonly Color32 PickerBg = new Color32(33, 36, 44, 255);
        private static readonly Color32 ButtonBg = new Color32(55, 59, 70, 255);
        private static readonly Color32 AccentBlue = new Color32(42, 112, 218, 255);
        private static readonly Color32 AccentGreen = new Color32(44, 158, 88, 255);
        private static readonly Color32 ToggleOffFill = new Color32(24, 27, 34, 255);
        private static readonly Color32 ToggleOffBorder = new Color32(168, 178, 198, 255);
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

        private static void ResetButtonStyle(UITK.Button btn, int fontSize = 13, bool bold = true)
        {
            btn.style.paddingTop = 0;
            btn.style.paddingBottom = 0;
            btn.style.paddingLeft = 8;
            btn.style.paddingRight = 8;
            btn.style.marginTop = 0;
            btn.style.marginBottom = 0;
            btn.style.marginLeft = 0;
            btn.style.marginRight = 0;
            btn.style.fontSize = fontSize;
            btn.style.unityFont = GetUIFont();
            btn.style.unityFontStyleAndWeight = bold ? FontStyle.Bold : FontStyle.Normal;
            btn.style.unityTextAlign = TextAnchor.MiddleCenter;
            btn.style.overflow = Overflow.Hidden;
            btn.style.borderTopWidth = 0;
            btn.style.borderBottomWidth = 0;
            btn.style.borderLeftWidth = 0;
            btn.style.borderRightWidth = 0;
            btn.style.borderTopLeftRadius = 3;
            btn.style.borderTopRightRadius = 3;
            btn.style.borderBottomLeftRadius = 3;
            btn.style.borderBottomRightRadius = 3;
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
                if (_previewStage != null) Destroy(_previewStage.gameObject);
                _panel?.RemoveFromHierarchy();
                _backdrop?.RemoveFromHierarchy();
                _mainBtn?.RemoveFromHierarchy();
                _pauseBtn?.RemoveFromHierarchy();
            }
            catch { }
        }

        private void Update()
        {
            if (_configDirty && Time.unscaledTime >= _nextSaveAt)
            {
                _configDirty = false;
                ModConfigManager.SaveConfig();
            }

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

        private void EnsurePreviewStage()
        {
            if (_previewStage != null) return;
            var stageObj = new GameObject("SkaterMod_PreviewStage");
            DontDestroyOnLoad(stageObj);
            _previewStage = stageObj.AddComponent<SkaterPreviewStage>();
            _previewStage.Initialize();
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
            bool wasCreated = (_previewStage == null); EnsurePreviewStage(); if (!wasCreated) _previewStage.RefreshClonedHead();

            if (_panel == null) { TryWireButtonsOnce(_lastRoot); if (_panel == null) return; }

            EnsurePreviewStage();
            if (_previewImage != null && _previewStage != null)
            {
                _previewStage.RefreshClonedHead();
                _previewImage.image = _previewStage.PreviewTexture;
                _previewStage.SetStageActive(true);
            }
        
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
            RefreshPreview();
        }

        public void ClosePanel()
        {
            if (_panel == null) return;

            _configDirty = false;
            ModConfigManager.SaveConfig();

            _previewStage?.SetStageActive(false);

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
            _panel.style.width = 1140;
            _panel.style.maxWidth = new UITK.Length(94, UITK.LengthUnit.Percent);
            _panel.style.height = new UITK.Length(82, UITK.LengthUnit.Percent);
            _panel.style.backgroundColor = new StyleColor(PanelBg);
            _panel.style.paddingLeft = 18; _panel.style.paddingRight = 18;
            _panel.style.paddingTop = 16; _panel.style.paddingBottom = 16;
            _panel.style.display = UITK.DisplayStyle.None;
            root.Add(_panel);

            var title = new UITK.Label("SKATER CUSTOMIZATION");
            MakeReadable(title, 26, Color.white);
            title.style.unityFontStyleAndWeight = FontStyle.Bold;
            title.style.marginBottom = 10;
            _panel.Add(title);

            // Tabs
            _tabBarVE = new UITK.VisualElement();
            _tabBarVE.style.flexDirection = FlexDirection.Row;
            _tabBarVE.style.marginBottom = 12;
            _panel.Add(_tabBarVE);

            // Two-column main studio body: [3D Preview | Tab Content]
            var mainBody = new UITK.VisualElement();
            mainBody.style.flexDirection = FlexDirection.Row;
            mainBody.style.flexGrow = 1;
            mainBody.style.minHeight = 0;
            _panel.Add(mainBody);

            mainBody.Add(BuildPreviewColumn());

            var scroll = new UITK.ScrollView
            {
                verticalScrollerVisibility = UITK.ScrollerVisibility.Auto,
                horizontalScrollerVisibility = UITK.ScrollerVisibility.Hidden
            };
            scroll.style.flexGrow = 1;
            scroll.style.marginLeft = 14;
            mainBody.Add(scroll);

            _contentVE = new UITK.VisualElement();
            _contentVE.style.paddingRight = 8;
            scroll.Add(_contentVE);

            // Footer Buttons
            var footer = new UITK.VisualElement();
            footer.style.flexDirection = FlexDirection.Row;
            footer.style.justifyContent = Justify.Center;
            footer.style.alignItems = Align.Center;
            footer.style.flexShrink = 0;
            footer.style.marginTop = 10;
            _panel.Add(footer);

            footer.Add(MakeFooterButton("RESET DEFAULTS", 230, ResetToDefault));
            footer.Add(MakeFooterButton("CLOSE", 180, ClosePanel));

            RenderActiveTab();
        }

        private UITK.VisualElement BuildPreviewColumn()
        {
            var col = new UITK.VisualElement();
            col.style.width = 330;
            col.style.flexShrink = 0;
            col.style.backgroundColor = new StyleColor(CardBg);
            col.style.paddingLeft = 10; col.style.paddingRight = 10;
            col.style.paddingTop = 10; col.style.paddingBottom = 10;

            // Preview team toggle header
            var teamRow = new UITK.VisualElement();
            teamRow.style.flexDirection = FlexDirection.Row;
            teamRow.style.marginBottom = 8;

            _previewRedBtn = MakeCompactButton("PREVIEW RED", () => { _previewShowingBlue = false; RefreshPreview(); });
            _previewRedBtn.style.flexGrow = 1;
            _previewRedBtn.style.marginRight = 4;
            _previewBlueBtn = MakeCompactButton("PREVIEW BLUE", () => { _previewShowingBlue = true; RefreshPreview(); });
            _previewBlueBtn.style.flexGrow = 1;
            teamRow.Add(_previewRedBtn);
            teamRow.Add(_previewBlueBtn);
            col.Add(teamRow);

            // Interactive 3D Viewport
            var viewportFrame = new UITK.VisualElement();
            viewportFrame.style.flexGrow = 1;
            viewportFrame.style.minHeight = 320;
            viewportFrame.style.backgroundColor = new Color(0.11f, 0.125f, 0.16f, 1f);
            viewportFrame.style.borderTopWidth = 1; viewportFrame.style.borderBottomWidth = 1;
            viewportFrame.style.borderLeftWidth = 1; viewportFrame.style.borderRightWidth = 1;
            viewportFrame.style.borderTopColor = new Color(1f, 1f, 1f, 0.14f);
            viewportFrame.style.borderBottomColor = new Color(1f, 1f, 1f, 0.14f);
            viewportFrame.style.borderLeftColor = new Color(1f, 1f, 1f, 0.14f);
            viewportFrame.style.borderRightColor = new Color(1f, 1f, 1f, 0.14f);
            col.Add(viewportFrame);

            _previewImage = new UITK.Image { scaleMode = ScaleMode.ScaleToFit };
            _previewImage.style.flexGrow = 1;
            _previewImage.pickingMode = PickingMode.Position;

            _previewImage.RegisterCallback<PointerDownEvent>(ev =>
            {
                if (ev.button != 0) return;
                _isDraggingPreview = true;
                _lastDragX = ev.position.x;
                _previewImage.CapturePointer(ev.pointerId);
                if (_previewStage != null && _previewStage.AutoSpin)
                {
                    _previewStage.AutoSpin = false;
                    UpdateSpinButtonVisual();
                }
                ev.StopPropagation();
            });
            _previewImage.RegisterCallback<PointerMoveEvent>(ev =>
            {
                if (!_isDraggingPreview || _previewStage == null) return;
                float dx = ev.position.x - _lastDragX;
                _lastDragX = ev.position.x;
                _previewStage.RotateBy(-dx * 0.65f);
                ev.StopPropagation();
            });
            _previewImage.RegisterCallback<PointerUpEvent>(ev =>
            {
                if (!_isDraggingPreview) return;
                _isDraggingPreview = false;
                if (_previewImage.HasPointerCapture(ev.pointerId))
                    _previewImage.ReleasePointer(ev.pointerId);
            });
            _previewImage.RegisterCallback<PointerCaptureOutEvent>(_ => _isDraggingPreview = false);
            _previewImage.RegisterCallback<WheelEvent>(ev =>
            {
                _previewStage?.AdjustZoom(-ev.delta.y * 0.045f);
                ev.StopPropagation();
            });
            viewportFrame.Add(_previewImage);

            // Drag hint + applied status caption
            _previewCaptionLabel = new UITK.Label("Drag to rotate • Scroll to zoom");
            MakeReadable(_previewCaptionLabel, 12, new Color(0.75f, 0.80f, 0.90f));
            _previewCaptionLabel.style.unityTextAlign = TextAnchor.MiddleCenter;
            _previewCaptionLabel.style.marginTop = 6;
            _previewCaptionLabel.style.marginBottom = 6;
            col.Add(_previewCaptionLabel);

            // Turntable controls
            var ctrlRow = new UITK.VisualElement();
            ctrlRow.style.flexDirection = FlexDirection.Row;

            var frontBtn = MakeCompactButton("FRONT", () =>
            {
                if (_previewStage != null) { _previewStage.AutoSpin = false; _previewStage.SetYaw(0f); UpdateSpinButtonVisual(); }
            });
            frontBtn.style.flexGrow = 1; frontBtn.style.marginRight = 4;

            var backBtn = MakeCompactButton("BACK", () =>
            {
                if (_previewStage != null) { _previewStage.AutoSpin = false; _previewStage.SetYaw(180f); UpdateSpinButtonVisual(); }
            });
            backBtn.style.flexGrow = 1; backBtn.style.marginRight = 4;

            _spinToggleBtn = MakeCompactButton("SPIN: ON", () =>
            {
                if (_previewStage != null)
                {
                    _previewStage.AutoSpin = !_previewStage.AutoSpin;
                    UpdateSpinButtonVisual();
                }
            });
            _spinToggleBtn.style.flexGrow = 1; _spinToggleBtn.style.marginRight = 4;

            var zoomInBtn = MakeCompactButton("+", () => _previewStage?.AdjustZoom(0.25f));
            zoomInBtn.style.width = 30; zoomInBtn.style.marginRight = 3;
            var zoomOutBtn = MakeCompactButton("-", () => _previewStage?.AdjustZoom(-0.25f));
            zoomOutBtn.style.width = 30;

            ctrlRow.Add(frontBtn);
            ctrlRow.Add(backBtn);
            ctrlRow.Add(_spinToggleBtn);
            ctrlRow.Add(zoomInBtn);
            ctrlRow.Add(zoomOutBtn);
            col.Add(ctrlRow);

            return col;
        }

        private void UpdateSpinButtonVisual()
        {
            if (_spinToggleBtn == null || _previewStage == null) return;
            _spinToggleBtn.text = _previewStage.AutoSpin ? "SPIN: ON" : "SPIN: OFF";
            _spinToggleBtn.style.backgroundColor = _previewStage.AutoSpin
                ? new StyleColor(AccentGreen)
                : new StyleColor(ButtonBg);
        }

        private void RefreshPreview()
        {
            if (_previewStage == null) return;

            TeamAppearanceConfig cfg = _previewShowingBlue
                ? SkaterModPlugin.Config.BlueTeam
                : SkaterModPlugin.Config.RedTeam;

            _previewStage.ApplyAppearance(cfg);

            if (_previewRedBtn != null && _previewBlueBtn != null)
            {
                _previewRedBtn.style.backgroundColor = !_previewShowingBlue ? new StyleColor(new Color32(190, 42, 42, 255)) : new StyleColor(ButtonBg);
                _previewBlueBtn.style.backgroundColor = _previewShowingBlue ? new StyleColor(AccentBlue) : new StyleColor(ButtonBg);
            }

            if (_previewCaptionLabel != null)
            {
                string extra = !string.IsNullOrEmpty(cfg.AppliedReskinName) ? $" • {cfg.AppliedReskinName}" : "";
                _previewCaptionLabel.text = $"Drag to rotate • Scroll to zoom{extra}";
            }

            UpdateSpinButtonVisual();
        }

        private UITK.Button MakeCompactButton(string label, Action onClick)
        {
            var btn = new UITK.Button(onClick) { text = label };
            ResetButtonStyle(btn, 12, true);
            btn.style.height = 30;
            btn.style.backgroundColor = new StyleColor(ButtonBg);
            btn.style.color = Color.white;
            return btn;
        }

        private UITK.Button MakeFooterButton(string label, float width, Action onClick)
        {
            var btn = new UITK.Button(onClick) { text = label };
            ResetButtonStyle(btn, 15, true);
            btn.style.height = 40;
            btn.style.width = width;
            btn.style.marginLeft = 8;
            btn.style.marginRight = 8;
            btn.style.backgroundColor = new StyleColor(ButtonBg);
            btn.style.color = Color.white;
            btn.RegisterCallback<PointerEnterEvent>(_ => { btn.style.backgroundColor = Color.white; btn.style.color = Color.black; });
            btn.RegisterCallback<PointerLeaveEvent>(_ => { btn.style.backgroundColor = new StyleColor(ButtonBg); btn.style.color = Color.white; });
            return btn;
        }

        private void BuildTabBar()
        {
            _tabBarVE.Clear();
            AddTabButton("RED TEAM", MenuTab.RedTeam);
            AddTabButton("BLUE TEAM", MenuTab.BlueTeam);
            AddTabButton("RESKIN PACKS", MenuTab.ReskinPacks);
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
                if (tab == MenuTab.RedTeam) _previewShowingBlue = false;
                else if (tab == MenuTab.BlueTeam) _previewShowingBlue = true;
                RenderActiveTab();
                RefreshPreview();
            }) { text = text };

            ResetButtonStyle(btn, 14, true);
            btn.style.flexGrow = 1;
            btn.style.height = 36;
            btn.style.marginRight = 6;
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
                case MenuTab.ReskinPacks:
                    RenderReskinPacksTab();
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
            // Utility bar
            var utilRow = new UITK.VisualElement();
            utilRow.style.flexDirection = FlexDirection.Row;
            utilRow.style.justifyContent = Justify.SpaceBetween;
            utilRow.style.alignItems = Align.Center;
            utilRow.style.marginBottom = 8;

            var hint = new UITK.Label("Click any color swatch to edit RGB/Hex, or pick a chest crest PNG below.");
            MakeReadable(hint, 13, new Color(0.75f, 0.78f, 0.85f));
            utilRow.Add(hint);

            var copyGearBtn = MakeCompactButton("COPY GEAR TO OTHER TEAM", () =>
            {
                otherTeam.Pants = cfg.Pants;
                otherTeam.PantsAccent = cfg.PantsAccent;
                otherTeam.GlovesPrimary = cfg.GlovesPrimary;
                otherTeam.SkateBoot = cfg.SkateBoot;
                otherTeam.SkateHolder = cfg.SkateHolder;
                otherTeam.SkateBlade = cfg.SkateBlade;
                ApplyLive(saveImmediately: true);
            });
            copyGearBtn.style.paddingLeft = 10; copyGearBtn.style.paddingRight = 10;
            utilRow.Add(copyGearBtn);
            _contentVE.Add(utilRow);

            // CHEST LOGO SECTION
            RenderChestLogoSection(cfg);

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

        private void RenderChestLogoSection(TeamAppearanceConfig cfg)
        {
            AddSectionHeader("CHEST LOGO (PNG)");

            var box = new UITK.VisualElement();
            box.style.backgroundColor = new StyleColor(CardBg);
            box.style.paddingLeft = 12; box.style.paddingRight = 12;
            box.style.paddingTop = 10; box.style.paddingBottom = 10;
            box.style.marginBottom = 8;

            // Enable toggle row
            box.Add(MakeToggleRow("ENABLE CHEST LOGO", cfg.ChestLogoEnabled, on =>
            {
                cfg.ChestLogoEnabled = on;
                ApplyLive(saveImmediately: true);
            }));

            // Current logo + Refresh + Clear
            var statusRow = new UITK.VisualElement();
            statusRow.style.flexDirection = FlexDirection.Row;
            statusRow.style.alignItems = Align.Center;
            statusRow.style.marginBottom = 8;

            string currentLogoDisplay = string.IsNullOrEmpty(cfg.ChestLogoPath)
                ? "None selected"
                : Path.GetFileName(cfg.ChestLogoPath);

            var activeLab = new UITK.Label($"ACTIVE LOGO: {currentLogoDisplay}");
            MakeReadable(activeLab, 13, Color.white);
            activeLab.style.flexGrow = 1;
            statusRow.Add(activeLab);

            var clearBtn = MakeCompactButton("CLEAR LOGO", () =>
            {
                cfg.ChestLogoPath = "";
                ApplyLive(saveImmediately: true);
                RenderActiveTab();
            });
            clearBtn.style.paddingLeft = 10; clearBtn.style.paddingRight = 10; clearBtn.style.marginRight = 6;
            statusRow.Add(clearBtn);

            var refreshBtn = MakeCompactButton("REFRESH FOLDER", () => RenderActiveTab());
            refreshBtn.style.paddingLeft = 10; refreshBtn.style.paddingRight = 10;
            statusRow.Add(refreshBtn);
            box.Add(statusRow);

            // Folder instruction path
            var folderLab = new UITK.Label($"Drop PNGs into: {ModConfigManager.LogosDirectory}");
            MakeReadable(folderLab, 11, new Color(0.68f, 0.74f, 0.85f));
            folderLab.style.marginBottom = 8;
            box.Add(folderLab);

            // Available logo buttons grid
            var logos = ReskinPackManager.ScanLogoFiles();
            var grid = new UITK.VisualElement();
            grid.style.flexDirection = FlexDirection.Row;
            grid.style.flexWrap = Wrap.Wrap;
            grid.style.marginBottom = 8;

            if (logos.Count == 0)
            {
                var emptyLab = new UITK.Label("No PNG files found in Logos folder yet. Add a PNG or import a Reskin Pack.");
                MakeReadable(emptyLab, 12, new Color(0.72f, 0.74f, 0.78f));
                grid.Add(emptyLab);
            }
            else
            {
                foreach (var logo in logos)
                {
                    bool selected = string.Equals(cfg.ChestLogoPath, logo.ConfigPath, StringComparison.OrdinalIgnoreCase);
                    var btn = MakeCompactButton(logo.DisplayName, () =>
                    {
                        cfg.ChestLogoPath = logo.ConfigPath;
                        cfg.ChestLogoEnabled = true;
                        ApplyLive(saveImmediately: true);
                        RenderActiveTab();
                    });
                    btn.style.paddingLeft = 10; btn.style.paddingRight = 10;
                    btn.style.marginRight = 6; btn.style.marginBottom = 6;
                    btn.style.backgroundColor = selected ? new StyleColor(AccentGreen) : new StyleColor(ButtonBg);
                    grid.Add(btn);
                }
            }
            box.Add(grid);

           // Fine-tuning sliders for logo scale and vertical placement on the front chest
            box.Add(MakeFloatSlider("LOGO SCALE", 0.40f, 1.75f, cfg.ChestLogoScale, v =>
            {
                cfg.ChestLogoScale = v;
                ApplyLive(saveImmediately: false);
            }));
            box.Add(MakeFloatSlider("VERTICAL POS", -0.10f, 0.10f, cfg.ChestLogoOffsetY, v =>
            {
                cfg.ChestLogoOffsetY = v;
                ApplyLive(saveImmediately: false);
            }));

            _contentVE.Add(box);
        }

        private void RenderReskinPacksTab()
        {
            if (_cachedPacks == null)
            {
                _cachedPacks = ReskinPackManager.ScanAllPacks();
            }

            AddSectionHeader("TOASTER'S RESKIN LOADER — WORKSHOP PACK TRANSLATOR");

            var info = new UITK.Label(
                "Translates community Steam Workshop reskin packs (jersey_torso, jersey_groin, helmet, goalie_mask, legpad) " +
                "directly onto your custom SkaterMod materials and auto-extracts the chest crest.");
            MakeReadable(info, 13, new Color(0.78f, 0.82f, 0.90f));
            info.style.whiteSpace = WhiteSpace.Normal;
            info.style.marginBottom = 10;
            _contentVE.Add(info);

            // Top bar: target team selector + rescan button
            var topRow = new UITK.VisualElement();
            topRow.style.flexDirection = FlexDirection.Row;
            topRow.style.alignItems = Align.Center;
            topRow.style.marginBottom = 10;

            var targetLab = new UITK.Label("APPLY TO:");
            MakeReadable(targetLab, 13, Color.white);
            targetLab.style.unityFontStyleAndWeight = FontStyle.Bold;
            targetLab.style.marginRight = 8;
            topRow.Add(targetLab);

            var redBtn = MakeCompactButton("RED TEAM", () =>
            {
                _reskinTargetBlue = false;
                _previewShowingBlue = false;
                RenderActiveTab();
                RefreshPreview();
            });
            redBtn.style.width = 110; redBtn.style.marginRight = 6;
            redBtn.style.backgroundColor = !_reskinTargetBlue ? new StyleColor(new Color32(190, 42, 42, 255)) : new StyleColor(ButtonBg);
            topRow.Add(redBtn);

            var blueBtn = MakeCompactButton("BLUE TEAM", () =>
            {
                _reskinTargetBlue = true;
                _previewShowingBlue = true;
                RenderActiveTab();
                RefreshPreview();
            });
            blueBtn.style.width = 110; blueBtn.style.marginRight = 12;
            blueBtn.style.backgroundColor = _reskinTargetBlue ? new StyleColor(AccentBlue) : new StyleColor(ButtonBg);
            topRow.Add(blueBtn);

            var spacer = new UITK.VisualElement { style = { flexGrow = 1 } };
            topRow.Add(spacer);

            var rescanBtn = MakeCompactButton("RESCAN WORKSHOP", () =>
            {
                _cachedPacks = ReskinPackManager.ScanAllPacks();
                _reskinStatusText = $"Found {_cachedPacks.Count} reskin pack(s).";
                RenderActiveTab();
            });
            rescanBtn.style.paddingLeft = 12; rescanBtn.style.paddingRight = 12;
            topRow.Add(rescanBtn);
            _contentVE.Add(topRow);

            // Global translator options
            _contentVE.Add(MakeToggleRow("AUTO-EXTRACT CHEST LOGO FROM JERSEY", _reskinExtractLogo, on => _reskinExtractLogo = on));
            _contentVE.Add(MakeToggleRow("SYNC SOCKS & GLOVES TO JERSEY / PANTS", _reskinSyncGear, on => _reskinSyncGear = on));

            if (!string.IsNullOrEmpty(_reskinStatusText))
            {
                var statusBanner = new UITK.Label(_reskinStatusText);
                MakeReadable(statusBanner, 13, new Color(0.55f, 0.95f, 0.68f));
                statusBanner.style.marginTop = 4;
                statusBanner.style.marginBottom = 8;
                _contentVE.Add(statusBanner);
            }

            if (_cachedPacks.Count == 0)
            {
                string workshopDir = ReskinPackManager.GetWorkshopContentPath() ?? "(Steam workshop folder 2994020 not found)";
                var emptyBox = new UITK.VisualElement();
                emptyBox.style.backgroundColor = new StyleColor(CardBg);
                emptyBox.style.paddingLeft = 14; emptyBox.style.paddingRight = 14;
                emptyBox.style.paddingTop = 14; emptyBox.style.paddingBottom = 14;
                var msg = new UITK.Label(
                    $"No Toaster Reskin Packs detected.\n\n" +
                    $"Workshop path checked:\n{workshopDir}\n\n" +
                    $"Subscribe to any Toaster's Reskin Loader pack on Steam Workshop, or place unpacked reskin packs into:\n" +
                    $"{ModConfigManager.LocalReskinPacksDirectory}");
                MakeReadable(msg, 13, new Color(0.80f, 0.82f, 0.88f));
                msg.style.whiteSpace = WhiteSpace.Normal;
                emptyBox.Add(msg);
                _contentVE.Add(emptyBox);
                return;
            }

            AddSectionHeader($"INSTALLED PACKS ({_cachedPacks.Count})");

            foreach (var pack in _cachedPacks)
            {
                var jerseys = pack.GetByType("jersey_torso");
                var pants = pack.GetByType("jersey_groin");
                var helmets = pack.GetByType("helmet");
                var masks = pack.GetByType("goalie_mask");
                var pads = pack.GetByType("legpad");

                bool isSelected = string.Equals(_selectedPackId, pack.UniqueId, StringComparison.OrdinalIgnoreCase);

                var wrapper = new UITK.VisualElement();
                wrapper.style.marginBottom = 8;

                // Pack header row
                var row = new UITK.VisualElement();
                row.style.flexDirection = FlexDirection.Row;
                row.style.alignItems = Align.Center;
                row.style.height = 50;
                row.style.backgroundColor = isSelected ? new StyleColor(new Color32(52, 62, 82, 255)) : new StyleColor(RowBg);
                row.style.paddingLeft = 14; row.style.paddingRight = 14;

                var nameCol = new UITK.VisualElement { style = { flexGrow = 1 } };
                var pTitle = new UITK.Label(pack.Name);
                MakeReadable(pTitle, 15, Color.white);
                pTitle.style.unityFontStyleAndWeight = FontStyle.Bold;
                nameCol.Add(pTitle);

                var counts = new UITK.Label(
                    $"Jerseys: {jerseys.Count}  •  Pants: {pants.Count}  •  Helmets: {helmets.Count}  •  Masks: {masks.Count}  •  Pads: {pads.Count}");
                MakeReadable(counts, 11, new Color(0.72f, 0.77f, 0.86f));
                nameCol.Add(counts);
                row.Add(nameCol);

                var selectBtn = MakeCompactButton(isSelected ? "HIDE" : "SELECT", () =>
                {
                    if (isSelected)
                    {
                        _selectedPackId = null;
                    }
                    else
                    {
                        _selectedPackId = pack.UniqueId;
                        _selJerseyIdx = 0;
                        // Auto-match first jersey's companion pants
                        var autoPants = jerseys.Count > 0 ? ReskinPackManager.FindBestCompanionEntry(pants, jerseys[0].Name) : null;
                        _selPantsIdx = autoPants != null ? (pants.IndexOf(autoPants) + 1) : 0;
                        _selHelmetIdx = 0;
                        _selMaskIdx = 0;
                        _selPadIdx = 0;
                    }
                    RenderActiveTab();
                });
                selectBtn.style.width = 96;
                row.Add(selectBtn);
                wrapper.Add(row);

                if (isSelected)
                {
                    wrapper.Add(BuildPackAssetPicker(pack, jerseys, pants, helmets, masks, pads));
                }

                _contentVE.Add(wrapper);
            }
        }

        private UITK.VisualElement BuildPackAssetPicker(
            ReskinPackManifest pack,
            List<ReskinEntry> jerseys,
            List<ReskinEntry> pants,
            List<ReskinEntry> helmets,
            List<ReskinEntry> masks,
            List<ReskinEntry> pads)
        {
            var box = new UITK.VisualElement();
            box.style.backgroundColor = new StyleColor(PickerBg);
            box.style.paddingLeft = 14; box.style.paddingRight = 14;
            box.style.paddingTop = 10; box.style.paddingBottom = 12;

            if (jerseys.Count > 0)
            {
                _selJerseyIdx = Mathf.Clamp(_selJerseyIdx, 0, jerseys.Count - 1);
                box.Add(MakeCyclePickerRow("JERSEY (jersey_torso)", jerseys[_selJerseyIdx].Name, () =>
                {
                    _selJerseyIdx = (_selJerseyIdx - 1 + jerseys.Count) % jerseys.Count;
                    var bestPants = ReskinPackManager.FindBestCompanionEntry(pants, jerseys[_selJerseyIdx].Name);
                    if (bestPants != null) _selPantsIdx = pants.IndexOf(bestPants) + 1;
                    RenderActiveTab();
                }, () =>
                {
                    _selJerseyIdx = (_selJerseyIdx + 1) % jerseys.Count;
                    var bestPants = ReskinPackManager.FindBestCompanionEntry(pants, jerseys[_selJerseyIdx].Name);
                    if (bestPants != null) _selPantsIdx = pants.IndexOf(bestPants) + 1;
                    RenderActiveTab();
                }));
            }

            if (pants.Count > 0)
            {
                _selPantsIdx = Mathf.Clamp(_selPantsIdx, 0, pants.Count);
                string curPants = _selPantsIdx == 0 ? "(Keep Current Pants)" : pants[_selPantsIdx - 1].Name;
                box.Add(MakeCyclePickerRow("PANTS (jersey_groin)", curPants,
                    () => { _selPantsIdx = (_selPantsIdx - 1 + (pants.Count + 1)) % (pants.Count + 1); RenderActiveTab(); },
                    () => { _selPantsIdx = (_selPantsIdx + 1) % (pants.Count + 1); RenderActiveTab(); }));
            }

            if (helmets.Count > 0)
            {
                _selHelmetIdx = Mathf.Clamp(_selHelmetIdx, 0, helmets.Count);
                string curHelmet = _selHelmetIdx == 0 ? "(Use Vanilla / TRL)" : helmets[_selHelmetIdx - 1].Name;
                box.Add(MakeCyclePickerRow("HELMET OVERRIDE", curHelmet,
                    () => { _selHelmetIdx = (_selHelmetIdx - 1 + (helmets.Count + 1)) % (helmets.Count + 1); RenderActiveTab(); },
                    () => { _selHelmetIdx = (_selHelmetIdx + 1) % (helmets.Count + 1); RenderActiveTab(); }));
            }

            if (masks.Count > 0)
            {
                _selMaskIdx = Mathf.Clamp(_selMaskIdx, 0, masks.Count);
                string curMask = _selMaskIdx == 0 ? "(Use Vanilla / TRL)" : masks[_selMaskIdx - 1].Name;
                box.Add(MakeCyclePickerRow("GOALIE MASK OVERRIDE", curMask,
                    () => { _selMaskIdx = (_selMaskIdx - 1 + (masks.Count + 1)) % (masks.Count + 1); RenderActiveTab(); },
                    () => { _selMaskIdx = (_selMaskIdx + 1) % (masks.Count + 1); RenderActiveTab(); }));
            }

            if (pads.Count > 0)
            {
                _selPadIdx = Mathf.Clamp(_selPadIdx, 0, pads.Count);
                string curPad = _selPadIdx == 0 ? "(Use Vanilla / TRL)" : pads[_selPadIdx - 1].Name;
                box.Add(MakeCyclePickerRow("LEG PADS OVERRIDE", curPad,
                    () => { _selPadIdx = (_selPadIdx - 1 + (pads.Count + 1)) % (pads.Count + 1); RenderActiveTab(); },
                    () => { _selPadIdx = (_selPadIdx + 1) % (pads.Count + 1); RenderActiveTab(); }));
            }

            var applyBtn = new UITK.Button(() =>
            {
                TeamAppearanceConfig target = _reskinTargetBlue
                    ? SkaterModPlugin.Config.BlueTeam
                    : SkaterModPlugin.Config.RedTeam;

                ReskinEntry chosenJersey = jerseys.Count > 0 ? jerseys[_selJerseyIdx] : null;
                ReskinEntry chosenPants = (_selPantsIdx > 0 && _selPantsIdx <= pants.Count) ? pants[_selPantsIdx - 1] : null;
                ReskinEntry chosenHelmet = (_selHelmetIdx > 0 && _selHelmetIdx <= helmets.Count) ? helmets[_selHelmetIdx - 1] : null;
                ReskinEntry chosenMask = (_selMaskIdx > 0 && _selMaskIdx <= masks.Count) ? masks[_selMaskIdx - 1] : null;
                ReskinEntry chosenPad = (_selPadIdx > 0 && _selPadIdx <= pads.Count) ? pads[_selPadIdx - 1] : null;

                ReskinTextureTranslator.TranslateAndApply(
                    pack, chosenJersey, chosenPants, chosenHelmet, chosenMask, chosenPad,
                    target, _reskinExtractLogo, _reskinSyncGear, out _reskinStatusText);

                _previewShowingBlue = _reskinTargetBlue;
                ApplyLive(saveImmediately: true);
                RenderActiveTab();
            })
            {
                text = _reskinTargetBlue ? "TRANSLATE & APPLY TO BLUE TEAM" : "TRANSLATE & APPLY TO RED TEAM"
            };

            ResetButtonStyle(applyBtn, 14, true);
            applyBtn.style.height = 38;
            applyBtn.style.marginTop = 8;
            applyBtn.style.backgroundColor = new StyleColor(AccentGreen);
            applyBtn.style.color = Color.white;
            box.Add(applyBtn);

            return box;
        }

        private UITK.VisualElement MakeCyclePickerRow(string label, string value, Action onPrev, Action onNext)
        {
            var row = new UITK.VisualElement();
            row.style.flexDirection = FlexDirection.Row;
            row.style.alignItems = Align.Center;
            row.style.marginBottom = 6;

            var lab = new UITK.Label(label);
            MakeReadable(lab, 12, SectionHeaderColor);
            lab.style.width = 185;
            row.Add(lab);

            var prevBtn = MakeCompactButton("<", onPrev);
            prevBtn.style.width = 30;
            row.Add(prevBtn);

            var valLab = new UITK.Label(value);
            MakeReadable(valLab, 13, Color.white);
            valLab.style.flexGrow = 1;
            valLab.style.unityTextAlign = TextAnchor.MiddleCenter;
            valLab.style.paddingLeft = 8; valLab.style.paddingRight = 8;
            row.Add(valLab);

            var nextBtn = MakeCompactButton(">", onNext);
            nextBtn.style.width = 30;
            row.Add(nextBtn);

            return row;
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
            row.style.height = 44;
            row.style.backgroundColor = new StyleColor(RowBg);
            row.style.paddingLeft = 14;
            row.style.paddingRight = 14;

            var title = new UITK.Label(label);
            MakeReadable(title, 14, Color.white);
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

            ResetButtonStyle(swatchBtn, 12, true);
            swatchBtn.style.width = 96;
            swatchBtn.style.height = 28;
            swatchBtn.style.backgroundColor = new StyleColor(currentCol);
            float lum = currentCol.r * 0.299f + currentCol.g * 0.587f + currentCol.b * 0.114f;
            swatchBtn.style.color = lum > 0.55f ? Color.black : Color.white;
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
                    ApplyLive(saveImmediately: false);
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
                chip.style.width = 32;
                chip.style.height = 24;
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
            var slider = new UITK.SliderInt(label, 0, 255) { value = initial, showInputField = false };
            slider.style.marginBottom = 6;
            slider.labelElement.style.color = Color.white;
            slider.labelElement.style.fontSize = 13;
            slider.labelElement.style.minWidth = 68;
            slider.labelElement.style.unityFont = GetUIFont();
            StyleSliderTrackAndDragger(slider);
            slider.RegisterValueChangedCallback(ev => onChanged(ev.newValue));
            return slider;
        }

        private static void StyleSliderTrackAndDragger(UITK.VisualElement slider)
        {
            slider.style.flexGrow = 1;
            slider.style.height = 22;
            slider.style.marginTop = 0;
            slider.style.marginBottom = 0;

            var tracker = slider.Q("unity-tracker");
            if (tracker != null)
            {
                tracker.style.backgroundColor = new StyleColor(new Color32(95, 102, 120, 255));
                tracker.style.height = 6;
                tracker.style.marginTop = -3;
                tracker.style.borderTopLeftRadius = 3;
                tracker.style.borderTopRightRadius = 3;
                tracker.style.borderBottomLeftRadius = 3;
                tracker.style.borderBottomRightRadius = 3;
            }

            var dragger = slider.Q("unity-dragger");
            if (dragger != null)
            {
                dragger.style.backgroundColor = Color.white;
                dragger.style.width = 14;
                dragger.style.height = 18;
                dragger.style.marginTop = -9;
                dragger.style.borderTopLeftRadius = 3;
                dragger.style.borderTopRightRadius = 3;
                dragger.style.borderBottomLeftRadius = 3;
                dragger.style.borderBottomRightRadius = 3;
            }
        }

        private UITK.VisualElement MakeFloatSlider(string label, float min, float max, float initial, Action<float> onChanged)
        {
            float clamped = Mathf.Clamp(initial, min, max);
            var row = new UITK.VisualElement();
            row.style.flexDirection = FlexDirection.Row;
            row.style.alignItems = Align.Center;
            row.style.height = 28;
            row.style.marginBottom = 4;

            var lab = new UITK.Label(label);
            MakeReadable(lab, 13, Color.white);
            lab.style.unityFontStyleAndWeight = FontStyle.Bold;
            lab.style.width = 115;
            row.Add(lab);

            var valLab = new UITK.Label(clamped.ToString("0.00"));
            MakeReadable(valLab, 13, new Color(0.85f, 0.88f, 0.94f));
            valLab.style.width = 48;
            valLab.style.unityTextAlign = TextAnchor.MiddleRight;
            valLab.style.marginLeft = 8;

            var slider = new UITK.Slider(min, max) { value = clamped };
            StyleSliderTrackAndDragger(slider);
            slider.RegisterValueChangedCallback(ev =>
            {
                valLab.text = ev.newValue.ToString("0.00");
                onChanged(ev.newValue);
            });

            row.Add(slider);
            row.Add(valLab);
            return row;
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
            row.style.height = 52;
            row.style.marginBottom = 8;
            row.style.backgroundColor = new StyleColor(RowBg);
            row.style.paddingLeft = 14;
            row.style.paddingRight = 14;

            var lab = new UITK.Label(name);
            MakeReadable(lab, 14, Color.white);
            lab.style.flexGrow = 1;
            row.Add(lab);

            AddMiniChip(row, redPreset.JerseyPrimary);
            AddMiniChip(row, redPreset.JerseySecondary);
            AddMiniChip(row, bluePreset.JerseyPrimary);
            AddMiniChip(row, bluePreset.JerseySecondary);

            var applyBtn = MakeCompactButton("APPLY", () =>
            {
                SkaterModPlugin.Config.RedTeam = redPreset.Clone();
                SkaterModPlugin.Config.BlueTeam = bluePreset.Clone();
                ApplyLive(saveImmediately: true);
            });
            applyBtn.style.width = 90;
            applyBtn.style.height = 32;
            applyBtn.style.marginLeft = 10;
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

            _contentVE.Add(MakeToggleRow("SHOW TORSO, NECK & CHEST LOGO", SkaterModPlugin.Config.ShowFirstPersonTorso, on =>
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

        /// <summary>
        /// High-contrast custom checkbox + ON/OFF toggle control that remains clearly visible
        /// in both checked and unchecked states regardless of game USS themes.
        /// </summary>
        private UITK.VisualElement MakeToggleRow(string label, bool start, Action<bool> onChange)
        {
            bool state = start;

            var row = new UITK.VisualElement
            {
                style =
                {
                    flexDirection = FlexDirection.Row,
                    alignItems = Align.Center,
                    height = 46,
                    marginBottom = 8,
                    backgroundColor = new StyleColor(RowBg),
                    paddingLeft = 14,
                    paddingRight = 14
                }
            };

            var lab = new UITK.Label(label);
            MakeReadable(lab, 14, Color.white);
            lab.style.flexGrow = 1;
            row.Add(lab);

            var toggleBtn = new UITK.Button();
            ResetButtonStyle(toggleBtn, 13, true);
            toggleBtn.style.flexDirection = FlexDirection.Row;
            toggleBtn.style.alignItems = Align.Center;
            toggleBtn.style.justifyContent = Justify.Center;
            toggleBtn.style.width = 96;
            toggleBtn.style.height = 30;
            toggleBtn.style.paddingLeft = 8;
            toggleBtn.style.paddingRight = 8;
            toggleBtn.style.borderTopWidth = 2;
            toggleBtn.style.borderBottomWidth = 2;
            toggleBtn.style.borderLeftWidth = 2;
            toggleBtn.style.borderRightWidth = 2;
            toggleBtn.style.borderTopLeftRadius = 4;
            toggleBtn.style.borderTopRightRadius = 4;
            toggleBtn.style.borderBottomLeftRadius = 4;
            toggleBtn.style.borderBottomRightRadius = 4;

            var checkBox = new UITK.Label();
            MakeReadable(checkBox, 14, Color.white);
            checkBox.style.width = 18;
            checkBox.style.height = 18;
            checkBox.style.marginRight = 8;
            checkBox.style.unityTextAlign = TextAnchor.MiddleCenter;
            checkBox.style.unityFontStyleAndWeight = FontStyle.Bold;
            checkBox.style.borderTopWidth = 2;
            checkBox.style.borderBottomWidth = 2;
            checkBox.style.borderLeftWidth = 2;
            checkBox.style.borderRightWidth = 2;
            checkBox.style.borderTopLeftRadius = 3;
            checkBox.style.borderTopRightRadius = 3;
            checkBox.style.borderBottomLeftRadius = 3;
            checkBox.style.borderBottomRightRadius = 3;

            var stateLab = new UITK.Label();
            MakeReadable(stateLab, 13, Color.white);
            stateLab.style.unityFontStyleAndWeight = FontStyle.Bold;

            toggleBtn.Add(checkBox);
            toggleBtn.Add(stateLab);

            void UpdateVisual()
            {
                if (state)
                {
                    toggleBtn.style.backgroundColor = new StyleColor(AccentGreen);
                    toggleBtn.style.borderTopColor = Color.white;
                    toggleBtn.style.borderBottomColor = Color.white;
                    toggleBtn.style.borderLeftColor = Color.white;
                    toggleBtn.style.borderRightColor = Color.white;

                    checkBox.text = "✓";
                    checkBox.style.color = Color.white;
                    checkBox.style.backgroundColor = new StyleColor(new Color32(24, 112, 58, 255));
                    checkBox.style.borderTopColor = Color.white;
                    checkBox.style.borderBottomColor = Color.white;
                    checkBox.style.borderLeftColor = Color.white;
                    checkBox.style.borderRightColor = Color.white;

                    stateLab.text = "ON";
                    stateLab.style.color = Color.white;
                }
                else
                {
                    toggleBtn.style.backgroundColor = new StyleColor(ToggleOffFill);
                    toggleBtn.style.borderTopColor = new StyleColor(ToggleOffBorder);
                    toggleBtn.style.borderBottomColor = new StyleColor(ToggleOffBorder);
                    toggleBtn.style.borderLeftColor = new StyleColor(ToggleOffBorder);
                    toggleBtn.style.borderRightColor = new StyleColor(ToggleOffBorder);

                    checkBox.text = "";
                    checkBox.style.backgroundColor = new StyleColor(new Color32(16, 18, 24, 255));
                    checkBox.style.borderTopColor = new StyleColor(ToggleOffBorder);
                    checkBox.style.borderBottomColor = new StyleColor(ToggleOffBorder);
                    checkBox.style.borderLeftColor = new StyleColor(ToggleOffBorder);
                    checkBox.style.borderRightColor = new StyleColor(ToggleOffBorder);

                    stateLab.text = "OFF";
                    stateLab.style.color = new StyleColor(new Color32(205, 212, 226, 255));
                }
            }

            UpdateVisual();
            toggleBtn.clicked += () =>
            {
                state = !state;
                UpdateVisual();
                onChange?.Invoke(state);
            };

            row.Add(toggleBtn);
            return row;
        }

        private void ApplyLive(bool saveImmediately)
        {
            if (saveImmediately)
            {
                _configDirty = false;
                ModConfigManager.SaveConfig();
            }
            else
            {
                _configDirty = true;
                _nextSaveAt = Time.unscaledTime + 0.35f;
            }

            SkaterModPlugin.RefreshAllSkaterAppearances();
            RefreshPreview();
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
            _reskinStatusText = "";
            ModConfigManager.SaveConfig();
            SkaterModPlugin.RefreshAllSkaterAppearances();
            SkaterModPlugin.RefreshLocalPlayerVisibility();
            RenderActiveTab();
            RefreshPreview();
        }
    }
}