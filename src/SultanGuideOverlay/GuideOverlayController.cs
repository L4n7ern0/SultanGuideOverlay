using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace SultanGuideOverlay
{
    internal enum GuideTab
    {
        Character = 0,
        Rite = 1,
        Event = 2,
        Ending = 3,
        MetaQuest = 4
    }

    public class GuideOverlayController : MonoBehaviour
    {
        public GuideOverlayController(IntPtr ptr) : base(ptr) { }

        internal static GuideOverlayController Instance { get; private set; }
        private static float _blockGameCloseUntil;

        private Canvas _canvas;
        private RectTransform _canvasRt;
        private GameObject _cornerButtonGo;
        private RectTransform _cornerButtonRt;
        private GameObject _windowGo;
        private RectTransform _windowRt;
        private RectTransform _headerRt;

        private TMP_Text _statusLabel;
        private TMP_Text _listCountLabel;
        private TMP_Text _sourceFilterLabel;
        private TMP_Text _autoFollowLabel;
        private TMP_Text _cornerButtonLabel;
        private TMP_Text _zoomLabel;
        private TMP_InputField _searchInput;
        private Button _backButton;

        private RectTransform _leftContentRt;
        private RectTransform _rightContentRt;
        private ScrollRect _leftScroll;
        private ScrollRect _rightScroll;

        // Center Mindmap Viewport & Stage
        private RectTransform _mapViewportRt;
        private RectTransform _mapStageRt;
        private MindmapCanvasRenderer _mapRenderer;
        private float _mapZoom = 1.0f;
        private Vector2 _mapPan = Vector2.zero;
        private bool _isPanningMap;
        private Vector2 _panStartMouse;
        private Vector2 _panStartPos;

        private readonly Dictionary<GuideTab, Image> _tabBgMap = new();
        private readonly Dictionary<GuideTab, TMP_Text> _tabLabelMap = new();

        private bool _uiBuilt;
        private bool _isVisible;
        private int _seenGeneration = -1;
        private float _fontRetryTimer;
        private TMP_FontAsset _appliedFont;

        private GuideTab _currentTab = GuideTab.Character;
        private SourceFilterMode _sourceFilter = SourceFilterMode.All;
        private string _searchQuery = string.Empty;

        private string _selectedNodeUid = string.Empty;
        private string _selectedCharName = string.Empty;
        private int _selectedQuestId = -1;
        private readonly Stack<string> _navHistory = new();

        // Title-bar drag state (Mouse.current based, IL2CPP-safe)
        private bool _isDraggingWindow;
        private Vector2 _dragStartMouse;
        private Vector2 _dragStartWindowPos;

        private void Awake()
        {
            Instance = this;
            _isVisible = Plugin.StartVisible != null && Plugin.StartVisible.Value;
            GameContextBridge.OnFocusRequested += HandleGameFocusRequested;
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
            GameContextBridge.OnFocusRequested -= HandleGameFocusRequested;
        }

        internal static void ArmGameCloseGuard(float durationSec = 0.25f)
        {
            float target = Time.unscaledTime + durationSec;
            if (target > _blockGameCloseUntil) _blockGameCloseUntil = target;
        }

        internal static bool ShouldBlockGamePanelClose()
        {
            if (Time.unscaledTime < _blockGameCloseUntil) return true;
            var inst = Instance;
            if (inst == null || !inst._uiBuilt) return false;
            if (inst._isVisible) return true;

            var mouse = Mouse.current;
            if (mouse != null && inst._cornerButtonRt != null && inst._cornerButtonGo != null && inst._cornerButtonGo.activeInHierarchy)
            {
                Vector2 pos = mouse.position.ReadValue();
                if (RectTransformUtility.RectangleContainsScreenPoint(inst._cornerButtonRt, pos, null))
                {
                    return true;
                }
            }
            return false;
        }

        private void Update()
        {
            if (!_uiBuilt)
            {
                TryBuildUi();
            }

            if (_uiBuilt && _appliedFont == null)
            {
                _fontRetryTimer += Time.unscaledDeltaTime;
                if (_fontRetryTimer >= 1.0f)
                {
                    _fontRetryTimer = 0f;
                    TryRefreshFonts();
                }
            }

            if (_uiBuilt && _seenGeneration != MindmapHtmlLoader.LoadGeneration)
            {
                _seenGeneration = MindmapHtmlLoader.LoadGeneration;
                RefreshStatusHeader();
                AutoSelectDefaultIfEmpty();
                RebuildLeftList();
                RebuildCenterAndInspector();
            }

            HandleHotkeys();
            HandlePointerInteractions();
        }

        private void AutoSelectDefaultIfEmpty()
        {
            var db = MindmapHtmlLoader.Database;
            if (db == null) return;
            if (!string.IsNullOrEmpty(_selectedNodeUid) || !string.IsNullOrEmpty(_selectedCharName) || _selectedQuestId >= 0) return;

            if (db.Characters.Count > 0)
            {
                _selectedCharName = db.Characters[0].Name;
            }
            else if (db.Rites.Count > 0)
            {
                _selectedNodeUid = db.Rites[0].Uid;
            }
        }

        private void HandleHotkeys()
        {
            var keyboard = Keyboard.current;
            if (keyboard == null) return;

            if (WasPressed(keyboard, Plugin.ToggleKey.Value))
            {
                ArmGameCloseGuard(0.25f);
                ToggleWindow();
            }
            else if (WasPressed(keyboard, Plugin.ReloadKey.Value))
            {
                TriggerReload();
            }
            else if (_isVisible && WasPressed(keyboard, Key.Escape) && (_searchInput == null || !_searchInput.isFocused))
            {
                ArmGameCloseGuard(0.25f);
                SetWindowVisible(false);
            }
        }

        private static bool WasPressed(Keyboard keyboard, Key key)
        {
            if (key == Key.None) return false;
            var ctrl = keyboard[key];
            return ctrl != null && ctrl.wasPressedThisFrame;
        }

        private void HandlePointerInteractions()
        {
            if (!_uiBuilt || !_isVisible) return;
            var mouse = Mouse.current;
            if (mouse == null) return;

            Vector2 mousePos = mouse.position.ReadValue();
            float scale = _canvas != null && _canvas.scaleFactor > 0.01f ? _canvas.scaleFactor : 1f;

            // 1. Window title-bar drag
            if (_windowRt != null && _headerRt != null)
            {
                if (mouse.leftButton.wasPressedThisFrame && RectTransformUtility.RectangleContainsScreenPoint(_headerRt, mousePos, null))
                {
                    _isDraggingWindow = true;
                    _dragStartMouse = mousePos;
                    _dragStartWindowPos = _windowRt.anchoredPosition;
                }
                else if (_isDraggingWindow && mouse.leftButton.isPressed)
                {
                    Vector2 delta = (mousePos - _dragStartMouse) / scale;
                    _windowRt.anchoredPosition = ClampWindowPosition(_dragStartWindowPos + delta);
                }
                else if (_isDraggingWindow && !mouse.leftButton.isPressed)
                {
                    _isDraggingWindow = false;
                }
            }

            // 2. Center Mindmap Canvas Pan (Right-drag OR Left-drag inside viewport) & Wheel Zoom
            if (_mapViewportRt != null && _mapStageRt != null && !_isDraggingWindow)
            {
                bool insideMap = RectTransformUtility.RectangleContainsScreenPoint(_mapViewportRt, mousePos, null);

                // Wheel zoom
                if (insideMap)
                {
                    float scrollY = mouse.scroll.ReadValue().y;
                    if (Mathf.Abs(scrollY) > 0.01f)
                    {
                        float step = scrollY > 0f ? 0.10f : -0.10f;
                        SetMapZoom(_mapZoom + step);
                    }
                }

                // Pan with right button or middle button (or left button drag > 4px)
                bool panPressed = mouse.rightButton.wasPressedThisFrame || mouse.middleButton.wasPressedThisFrame || mouse.leftButton.wasPressedThisFrame;
                bool panHeld = mouse.rightButton.isPressed || mouse.middleButton.isPressed || mouse.leftButton.isPressed;

                if (insideMap && panPressed)
                {
                    _isPanningMap = true;
                    _panStartMouse = mousePos;
                    _panStartPos = _mapPan;
                }
                else if (_isPanningMap && panHeld)
                {
                    Vector2 delta = (mousePos - _panStartMouse) / scale;
                    if (delta.sqrMagnitude > 16f || mouse.rightButton.isPressed || mouse.middleButton.isPressed)
                    {
                        _mapPan = _panStartPos + delta;
                        ApplyMapTransform();
                    }
                }
                else if (_isPanningMap && !panHeld)
                {
                    _isPanningMap = false;
                }
            }
        }

        private void SetMapZoom(float z)
        {
            _mapZoom = Mathf.Clamp(z, 0.45f, 1.60f);
            ApplyMapTransform();
        }

        private void ResetMapView()
        {
            _mapZoom = 0.82f;
            _mapPan = Vector2.zero;
            ApplyMapTransform();
        }

        private void ApplyMapTransform()
        {
            if (_mapStageRt != null)
            {
                _mapStageRt.anchoredPosition = _mapPan;
                _mapStageRt.localScale = new Vector3(_mapZoom, _mapZoom, 1f);
            }
            if (_zoomLabel != null)
            {
                _zoomLabel.text = $"{Mathf.RoundToInt(_mapZoom * 100f)}%";
            }
        }

        private Vector2 ClampWindowPosition(Vector2 pos)
        {
            if (_canvasRt == null || _windowRt == null) return pos;
            float halfCanvasW = _canvasRt.rect.width * 0.5f;
            float halfCanvasH = _canvasRt.rect.height * 0.5f;
            float halfWinW = _windowRt.rect.width * 0.5f;
            float halfWinH = _windowRt.rect.height * 0.5f;

            float maxX = Mathf.Max(0f, halfCanvasW - halfWinW + 160f);
            float maxY = Mathf.Max(0f, halfCanvasH - halfWinH + 80f);

            pos.x = Mathf.Clamp(pos.x, -maxX, maxX);
            pos.y = Mathf.Clamp(pos.y, -maxY, maxY);
            return pos;
        }

        private void HandleGameFocusRequested(GameFocusTarget target)
        {
            if (!_uiBuilt) return;

            if (!string.IsNullOrEmpty(target.NodeUid))
            {
                if (target.NodeUid.StartsWith("rite:", StringComparison.Ordinal)) _currentTab = GuideTab.Rite;
                else if (target.NodeUid.StartsWith("event:", StringComparison.Ordinal)) _currentTab = GuideTab.Event;
                else if (target.NodeUid.StartsWith("over:", StringComparison.Ordinal)) _currentTab = GuideTab.Ending;
                UpdateTabVisuals();
                NavigateToNode(target.NodeUid, pushHistory: true);
            }
            else if (!string.IsNullOrEmpty(target.CharacterName))
            {
                _currentTab = GuideTab.Character;
                UpdateTabVisuals();
                NavigateToCharacter(target.CharacterName);
            }
            else
            {
                return;
            }

            UpdateCornerButtonTarget(target.DisplayName);
            RefreshStatusHeader();

            if (Plugin.AutoOpenOnGameAction != null && Plugin.AutoOpenOnGameAction.Value && !_isVisible)
            {
                SetWindowVisible(true);
            }
        }

        private void UpdateCornerButtonTarget(string displayName)
        {
            if (_cornerButtonLabel == null || _cornerButtonRt == null) return;
            if (string.IsNullOrWhiteSpace(displayName))
            {
                _cornerButtonLabel.text = OverlayTheme.SanitizeText($"攻略 {Plugin.ToggleKey.Value}");
                _cornerButtonRt.sizeDelta = new Vector2(74f, 24f);
                return;
            }

            string shortName = displayName.Length > 5 ? displayName.Substring(0, 4) + "…" : displayName;
            _cornerButtonLabel.text = OverlayTheme.SanitizeText($"攻略·{shortName}");
            float targetW = Mathf.Clamp(56f + shortName.Length * 13f, 88f, 138f);
            _cornerButtonRt.sizeDelta = new Vector2(targetW, 24f);
        }

        private void ToggleAutoFollow()
        {
            if (Plugin.AutoFollowEnabled == null) return;
            Plugin.AutoFollowEnabled.Value = !Plugin.AutoFollowEnabled.Value;
            UpdateAutoFollowVisual();
        }

        private void UpdateAutoFollowVisual()
        {
            if (_autoFollowLabel == null) return;
            bool on = Plugin.AutoFollowEnabled == null || Plugin.AutoFollowEnabled.Value;
            _autoFollowLabel.text = on ? "联动: 开" : "联动: 关";
            _autoFollowLabel.color = on ? OverlayTheme.TextGold : OverlayTheme.TextMuted;
        }

        private void TryBuildUi()
        {
            try
            {
                _appliedFont = OverlayTheme.ResolveGameFont();

                var rootGo = new GameObject("SultanGuideOverlayCanvas");
                UnityEngine.Object.DontDestroyOnLoad(rootGo);

                _canvas = rootGo.AddComponent<Canvas>();
                _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
                _canvas.sortingOrder = 30000;

                var scaler = rootGo.AddComponent<CanvasScaler>();
                scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
                scaler.referenceResolution = new Vector2(1920f, 1080f);
                scaler.matchWidthOrHeight = 0.5f;

                rootGo.AddComponent<GraphicRaycaster>();
                _canvasRt = rootGo.GetComponent<RectTransform>();

                BuildCornerToggleButton(rootGo.transform);
                BuildMainWindow(rootGo.transform);

                _uiBuilt = true;
                SetWindowVisible(_isVisible);
                RefreshStatusHeader();
                AutoSelectDefaultIfEmpty();
                RebuildLeftList();
                RebuildCenterAndInspector();
            }
            catch (Exception ex)
            {
                Plugin.LoggerInstance?.LogError($"Failed to build overlay UI: {ex}");
            }
        }

        private void TryRefreshFonts()
        {
            var font = OverlayTheme.ResolveGameFont();
            if (font == null || font == _appliedFont || _canvas == null) return;
            _appliedFont = font;

            var texts = _canvas.GetComponentsInChildren<TMP_Text>(true);
            if (texts != null)
            {
                for (int i = 0; i < texts.Length; i++)
                {
                    if (texts[i] != null) texts[i].font = _appliedFont;
                }
            }
        }

        private void BuildCornerToggleButton(Transform parent)
        {
            if (Plugin.ShowCornerButton != null && !Plugin.ShowCornerButton.Value) return;

            _cornerButtonGo = CreateGildedButton(
                parent,
                "CornerToggleBtn",
                $"攻略 {Plugin.ToggleKey.Value}",
                11.5f,
                OverlayTheme.TextGold,
                () =>
                {
                    ArmGameCloseGuard(0.25f);
                    ToggleWindow();
                });
            _cornerButtonLabel = _cornerButtonGo.GetComponentInChildren<TMP_Text>();

            _cornerButtonRt = _cornerButtonGo.GetComponent<RectTransform>();
            _cornerButtonRt.anchorMin = new Vector2(1f, 1f);
            _cornerButtonRt.anchorMax = new Vector2(1f, 1f);
            _cornerButtonRt.pivot = new Vector2(1f, 1f);
            _cornerButtonRt.anchoredPosition = new Vector2(-10f, -10f);
            _cornerButtonRt.sizeDelta = new Vector2(74f, 24f);
        }

        private void BuildMainWindow(Transform parent)
        {
            _windowGo = new GameObject("GuideOverlayWindow");
            _windowGo.transform.SetParent(parent, false);
            _windowRt = _windowGo.AddComponent<RectTransform>();
            _windowRt.anchorMin = new Vector2(0.5f, 0.5f);
            _windowRt.anchorMax = new Vector2(0.5f, 0.5f);
            _windowRt.pivot = new Vector2(0.5f, 0.5f);
            _windowRt.anchoredPosition = Vector2.zero;

            float w = Mathf.Clamp(Plugin.WindowWidth.Value, 960f, 1820f);
            float h = Mathf.Clamp(Plugin.WindowHeight.Value, 540f, 1000f);
            _windowRt.sizeDelta = new Vector2(w, h);

            // Authentic Sultan's Game ornate chamfered antique-gold double-rim plaque
            var bgImg = _windowGo.AddComponent<Image>();
            bgImg.sprite = OverlayTheme.GetOrCreateOrnatePlaqueSprite();
            bgImg.type = Image.Type.Sliced;
            float alpha = Mathf.Clamp(Plugin.BackgroundAlpha.Value, 0.90f, 1.0f);
            bgImg.color = new Color(1f, 1f, 1f, alpha);

            var windowLayout = _windowGo.AddComponent<VerticalLayoutGroup>();
            windowLayout.padding = new RectOffset(18, 18, 14, 14);
            windowLayout.spacing = 8f;
            windowLayout.childControlWidth = true;
            windowLayout.childControlHeight = true;
            windowLayout.childForceExpandWidth = true;
            windowLayout.childForceExpandHeight = false;

            BuildHeaderBar(_windowGo.transform);
            OverlayTheme.AddDivider(_windowGo.transform, "HeaderDivider");
            BuildThreeColumnWorkspace(_windowGo.transform);
        }

        private void BuildHeaderBar(Transform parent)
        {
            var headerGo = new GameObject("HeaderBar");
            headerGo.transform.SetParent(parent, false);
            _headerRt = headerGo.AddComponent<RectTransform>();
            AddLayoutElement(headerGo, preferredHeight: 40f, minHeight: 40f, flexibleHeight: 0f);

            var hlg = headerGo.AddComponent<HorizontalLayoutGroup>();
            hlg.padding = new RectOffset(4, 2, 2, 2);
            hlg.spacing = 8f;
            hlg.childAlignment = TextAnchor.MiddleLeft;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;
            hlg.childForceExpandWidth = false;
            hlg.childForceExpandHeight = true;

            var titleTmp = CreateLabel(headerGo.transform, "Title", "◆ 苏丹的攻略导图", 19f, OverlayTheme.TextGold, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            AddLayoutElement(titleTmp.gameObject, preferredWidth: 185f, flexibleWidth: 0f);

            _statusLabel = CreateLabel(headerGo.transform, "Status", "正在加载导图...", 13.5f, OverlayTheme.TextMuted, TextAlignmentOptions.MidlineLeft);
            AddLayoutElement(_statusLabel.gameObject, flexibleWidth: 1f);

            var followGo = CreateGildedButton(headerGo.transform, "AutoFollowBtn", "联动: 开", 13.5f, OverlayTheme.TextGold, ToggleAutoFollow);
            AddLayoutElement(followGo, preferredWidth: 82f, flexibleWidth: 0f);
            _autoFollowLabel = followGo.GetComponentInChildren<TMP_Text>();
            UpdateAutoFollowVisual();

            var filterGo = CreateGildedButton(headerGo.transform, "SourceFilterBtn", "来源: 全部", 13.5f, OverlayTheme.TextGold, CycleSourceFilter);
            AddLayoutElement(filterGo, preferredWidth: 102f, flexibleWidth: 0f);
            _sourceFilterLabel = filterGo.GetComponentInChildren<TMP_Text>();

            var backGo = CreateGildedButton(headerGo.transform, "BackBtn", "← 返回", 13.5f, OverlayTheme.TextParchment, NavigateBack);
            AddLayoutElement(backGo, preferredWidth: 70f, flexibleWidth: 0f);
            _backButton = backGo.GetComponent<Button>();
            _backButton.interactable = false;

            var reloadGo = CreateGildedButton(headerGo.transform, "ReloadBtn", "重载", 13.5f, OverlayTheme.TextParchment, TriggerReload);
            AddLayoutElement(reloadGo, preferredWidth: 58f, flexibleWidth: 0f);

            var openHtmlGo = CreateGildedButton(headerGo.transform, "OpenHtmlBtn", "完整导图", 13.5f, OverlayTheme.TextGold, OpenMindmapInBrowser);
            AddLayoutElement(openHtmlGo, preferredWidth: 86f, flexibleWidth: 0f);

            var closeGo = CreateGildedButton(headerGo.transform, "CloseBtn", "×", 17f, OverlayTheme.AccentOverText, () => SetWindowVisible(false));
            AddLayoutElement(closeGo, preferredWidth: 34f, flexibleWidth: 0f);
        }

        private void BuildThreeColumnWorkspace(Transform parent)
        {
            var bodyGo = new GameObject("Workspace");
            bodyGo.transform.SetParent(parent, false);
            AddLayoutElement(bodyGo, flexibleHeight: 1f, minHeight: 260f);

            var hlg = bodyGo.AddComponent<HorizontalLayoutGroup>();
            hlg.spacing = 10f;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;
            hlg.childForceExpandWidth = false;
            hlg.childForceExpandHeight = true;

            BuildLeftSidebar(bodyGo.transform);
            BuildCenterMindmapPane(bodyGo.transform);
            BuildRightInspector(bodyGo.transform);
        }

        private void BuildLeftSidebar(Transform parent)
        {
            var leftPanel = new GameObject("LeftSidebar");
            leftPanel.transform.SetParent(parent, false);
            AddLayoutElement(leftPanel, preferredWidth: 278f, minWidth: 240f, flexibleWidth: 0f);

            var leftImg = leftPanel.AddComponent<Image>();
            leftImg.sprite = OverlayTheme.GetOrCreateHairlineFrameSprite();
            leftImg.type = Image.Type.Sliced;
            leftImg.color = Color.white;

            var vlg = leftPanel.AddComponent<VerticalLayoutGroup>();
            vlg.padding = new RectOffset(8, 8, 8, 8);
            vlg.spacing = 6f;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;

            // Search row
            var searchRow = new GameObject("SearchRow");
            searchRow.transform.SetParent(leftPanel.transform, false);
            AddLayoutElement(searchRow, preferredHeight: 34f, minHeight: 34f, flexibleHeight: 0f);
            var shlg = searchRow.AddComponent<HorizontalLayoutGroup>();
            shlg.spacing = 4f;
            shlg.childControlWidth = true;
            shlg.childControlHeight = true;
            shlg.childForceExpandWidth = false;
            shlg.childForceExpandHeight = true;

            _searchInput = CreateSearchInput(searchRow.transform);
            AddLayoutElement(_searchInput.gameObject, flexibleWidth: 1f);

            var clearBtn = CreateGildedButton(searchRow.transform, "ClearBtn", "×", 14f, OverlayTheme.TextMuted, () =>
            {
                if (_searchInput != null) _searchInput.text = string.Empty;
                _searchQuery = string.Empty;
                RebuildLeftList();
            });
            AddLayoutElement(clearBtn, preferredWidth: 30f, flexibleWidth: 0f);

            // Compact 5-tab bar
            var tabRow = new GameObject("TabRow");
            tabRow.transform.SetParent(leftPanel.transform, false);
            AddLayoutElement(tabRow, preferredHeight: 32f, minHeight: 32f, flexibleHeight: 0f);
            var thlg = tabRow.AddComponent<HorizontalLayoutGroup>();
            thlg.spacing = 3f;
            thlg.childControlWidth = true;
            thlg.childControlHeight = true;
            thlg.childForceExpandWidth = true;
            thlg.childForceExpandHeight = true;

            AddTabButton(tabRow.transform, GuideTab.Character, "角色");
            AddTabButton(tabRow.transform, GuideTab.Rite, "仪式");
            AddTabButton(tabRow.transform, GuideTab.Event, "事件");
            AddTabButton(tabRow.transform, GuideTab.Ending, "结局");
            AddTabButton(tabRow.transform, GuideTab.MetaQuest, "命运");
            UpdateTabVisuals();

            _listCountLabel = CreateLabel(leftPanel.transform, "ListCount", "共 0 项", 12f, OverlayTheme.TextMuted, TextAlignmentOptions.MidlineLeft);
            AddLayoutElement(_listCountLabel.gameObject, preferredHeight: 18f, minHeight: 18f, flexibleHeight: 0f);

            OverlayTheme.AddDivider(leftPanel.transform);

            (_leftScroll, _leftContentRt) = CreateScrollArea(leftPanel.transform, "LeftScroll");
            AddLayoutElement(_leftScroll.gameObject, flexibleHeight: 1f);
        }

        private void BuildCenterMindmapPane(Transform parent)
        {
            var centerPanel = new GameObject("CenterMindmapPane");
            centerPanel.transform.SetParent(parent, false);
            AddLayoutElement(centerPanel, flexibleWidth: 1f, minWidth: 420f);

            var frameImg = centerPanel.AddComponent<Image>();
            frameImg.sprite = OverlayTheme.GetOrCreateHairlineFrameSprite();
            frameImg.type = Image.Type.Sliced;
            frameImg.color = Color.white;

            // Inner clipped viewport for Pan & Zoom mindmap canvas
            var vpGo = new GameObject("MindmapViewport");
            vpGo.transform.SetParent(centerPanel.transform, false);
            _mapViewportRt = vpGo.AddComponent<RectTransform>();
            _mapViewportRt.anchorMin = Vector2.zero;
            _mapViewportRt.anchorMax = Vector2.one;
            _mapViewportRt.offsetMin = new Vector2(2f, 2f);
            _mapViewportRt.offsetMax = new Vector2(-2f, -2f);

            var vpImg = vpGo.AddComponent<Image>();
            vpImg.color = OverlayTheme.CanvasBg;
            vpGo.AddComponent<RectMask2D>();

            var stageGo = new GameObject("MindmapStage");
            stageGo.transform.SetParent(vpGo.transform, false);
            _mapStageRt = stageGo.AddComponent<RectTransform>();
            _mapStageRt.anchorMin = new Vector2(0.5f, 0.5f);
            _mapStageRt.anchorMax = new Vector2(0.5f, 0.5f);
            _mapStageRt.pivot = new Vector2(0.5f, 0.5f);
            _mapStageRt.anchoredPosition = Vector2.zero;
            _mapStageRt.sizeDelta = Vector2.zero;

            _mapRenderer = new MindmapCanvasRenderer(
                _mapStageRt,
                () => _appliedFont,
                uid => NavigateToNode(uid, pushHistory: true),
                NavigateToCharacter);

            // Subtle floating controls at bottom-right of canvas (Zoom - / % / + / 居中)
            var ctrlBar = new GameObject("CanvasControls");
            ctrlBar.transform.SetParent(vpGo.transform, false);
            var ctrlRt = ctrlBar.AddComponent<RectTransform>();
            ctrlRt.anchorMin = new Vector2(1f, 0f);
            ctrlRt.anchorMax = new Vector2(1f, 0f);
            ctrlRt.pivot = new Vector2(1f, 0f);
            ctrlRt.anchoredPosition = new Vector2(-10f, 10f);
            ctrlRt.sizeDelta = new Vector2(204f, 30f);

            var chlg = ctrlBar.AddComponent<HorizontalLayoutGroup>();
            chlg.spacing = 4f;
            chlg.childControlWidth = true;
            chlg.childControlHeight = true;
            chlg.childForceExpandWidth = false;
            chlg.childForceExpandHeight = true;

            var zOut = CreateGildedButton(ctrlBar.transform, "ZoomOut", "−", 15f, OverlayTheme.TextParchment, () => SetMapZoom(_mapZoom - 0.12f));
            AddLayoutElement(zOut, preferredWidth: 30f, flexibleWidth: 0f);

            var zLblGo = CreateGildedButton(ctrlBar.transform, "ZoomPct", "82%", 12.5f, OverlayTheme.TextGold, ResetMapView);
            AddLayoutElement(zLblGo, preferredWidth: 52f, flexibleWidth: 0f);
            _zoomLabel = zLblGo.GetComponentInChildren<TMP_Text>();

            var zIn = CreateGildedButton(ctrlBar.transform, "ZoomIn", "+", 15f, OverlayTheme.TextParchment, () => SetMapZoom(_mapZoom + 0.12f));
            AddLayoutElement(zIn, preferredWidth: 30f, flexibleWidth: 0f);

            var resetBtn = CreateGildedButton(ctrlBar.transform, "ResetView", "居中", 12.5f, OverlayTheme.TextGold, ResetMapView);
            AddLayoutElement(resetBtn, preferredWidth: 52f, flexibleWidth: 0f);

            // Subtle pill-backed hint at bottom-left of canvas so graph lines never clash with text
            var hintPill = new GameObject("CanvasHintPill");
            hintPill.transform.SetParent(vpGo.transform, false);
            var hpRt = hintPill.AddComponent<RectTransform>();
            hpRt.anchorMin = new Vector2(0f, 0f);
            hpRt.anchorMax = new Vector2(0f, 0f);
            hpRt.pivot = new Vector2(0f, 0f);
            hpRt.anchoredPosition = new Vector2(10f, 10f);
            hpRt.sizeDelta = new Vector2(268f, 26f);
            var hpImg = hintPill.AddComponent<Image>();
            hpImg.color = new Color(0.08f, 0.06f, 0.045f, 0.88f);
            hpImg.raycastTarget = false;

            var hintTmp = CreateLabel(hintPill.transform, "CanvasHint", "拖拽画布平移 · 滚轮缩放 · 点击节点跳转", 12f, OverlayTheme.TextMuted, TextAlignmentOptions.Center);
            StretchFill(hintTmp.rectTransform);
            hintTmp.raycastTarget = false;

            ResetMapView();
        }

        private void BuildRightInspector(Transform parent)
        {
            var rightPanel = new GameObject("RightInspector");
            rightPanel.transform.SetParent(parent, false);
            AddLayoutElement(rightPanel, preferredWidth: 356f, minWidth: 300f, flexibleWidth: 0f);

            var rightImg = rightPanel.AddComponent<Image>();
            rightImg.sprite = OverlayTheme.GetOrCreateHairlineFrameSprite();
            rightImg.type = Image.Type.Sliced;
            rightImg.color = Color.white;

            var vlg = rightPanel.AddComponent<VerticalLayoutGroup>();
            vlg.padding = new RectOffset(10, 10, 8, 8);
            vlg.spacing = 6f;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;

            (_rightScroll, _rightContentRt) = CreateScrollArea(rightPanel.transform, "RightScroll");
            AddLayoutElement(_rightScroll.gameObject, flexibleHeight: 1f);
        }

        private void AddTabButton(Transform parent, GuideTab tab, string label)
        {
            var go = new GameObject($"Tab_{tab}");
            go.transform.SetParent(parent, false);

            var img = go.AddComponent<Image>();
            img.color = OverlayTheme.TabIdleBg;

            var btn = go.AddComponent<Button>();
            btn.targetGraphic = img;
            btn.onClick.AddListener((UnityAction)(() => SelectTab(tab)));

            var tmp = CreateLabel(go.transform, "Label", label, 13f, OverlayTheme.TextParchment, TextAlignmentOptions.Center);
            StretchFill(tmp.rectTransform);

            _tabBgMap[tab] = img;
            _tabLabelMap[tab] = tmp;
        }

        private void ToggleWindow() => SetWindowVisible(!_isVisible);

        private void SetWindowVisible(bool visible)
        {
            _isVisible = visible;
            if (_windowGo != null) _windowGo.SetActive(visible);
            if (!visible)
            {
                _isDraggingWindow = false;
                _isPanningMap = false;
            }
        }

        private void TriggerReload()
        {
            MindmapHtmlLoader.BeginLoadAsync();
            RefreshStatusHeader();
        }

        private void OpenMindmapInBrowser()
        {
            string path = MindmapHtmlLoader.ResolvedPath;
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                path = MindmapHtmlLoader.ResolveMindmapHtmlPath();
            }
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return;

            try
            {
                if (OperatingSystem.IsWindows())
                {
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = path,
                        UseShellExecute = true
                    });
                }
            }
            catch (Exception ex)
            {
                Plugin.LoggerInstance?.LogWarning($"Failed to open mindmap in browser: {ex.Message}");
            }
        }

        private void SelectTab(GuideTab tab)
        {
            if (_currentTab == tab) return;
            _currentTab = tab;
            UpdateTabVisuals();
            RebuildLeftList();
        }

        private void CycleSourceFilter()
        {
            _sourceFilter = _sourceFilter switch
            {
                SourceFilterMode.All => SourceFilterMode.VanillaOnly,
                SourceFilterMode.VanillaOnly => SourceFilterMode.ModRelated,
                _ => SourceFilterMode.All
            };

            if (_sourceFilterLabel != null)
            {
                _sourceFilterLabel.text = _sourceFilter switch
                {
                    SourceFilterMode.VanillaOnly => "来源: 原版",
                    SourceFilterMode.ModRelated => "来源: Mod",
                    _ => "来源: 全部"
                };
            }
            RebuildLeftList();
            RebuildCenterAndInspector();
        }

        private void UpdateTabVisuals()
        {
            foreach (var kv in _tabBgMap)
            {
                bool active = kv.Key == _currentTab;
                if (kv.Value != null) kv.Value.color = active ? OverlayTheme.TabActiveBg : OverlayTheme.TabIdleBg;
                if (_tabLabelMap.TryGetValue(kv.Key, out var lbl) && lbl != null)
                {
                    lbl.color = active ? OverlayTheme.TextGold : OverlayTheme.TextMuted;
                    lbl.fontStyle = active ? FontStyles.Bold : FontStyles.Normal;
                }
            }
        }

        private void RefreshStatusHeader()
        {
            if (_statusLabel == null) return;
            if (MindmapHtmlLoader.IsLoading)
            {
                _statusLabel.text = "正在解析 sultan_mindmap.html ...";
                return;
            }
            if (!string.IsNullOrEmpty(MindmapHtmlLoader.ErrorMessage))
            {
                _statusLabel.text = $"加载失败: {MindmapHtmlLoader.ErrorMessage}";
                return;
            }

            var db = MindmapHtmlLoader.Database;
            if (db == null)
            {
                _statusLabel.text = "尚未加载数据";
                return;
            }

            _statusLabel.text = $"节点 {db.Nodes.Count} · 边 {db.Edges.Count} · 前置 {db.Prereqs.Count} · 角色 {db.Characters.Count} ({db.LoadMs}ms)";
        }

        private void NavigateToNode(string uid, bool pushHistory)
        {
            if (string.IsNullOrEmpty(uid)) return;
            if (pushHistory && !string.IsNullOrEmpty(_selectedNodeUid) && _selectedNodeUid != uid)
            {
                _navHistory.Push(_selectedNodeUid);
            }

            _selectedNodeUid = uid;
            _selectedCharName = string.Empty;
            _selectedQuestId = -1;
            UpdateBackButton();
            ResetMapView();
            RebuildLeftList();
            RebuildCenterAndInspector();
        }

        private void NavigateToCharacter(string charName)
        {
            if (string.IsNullOrEmpty(charName)) return;
            if (!string.IsNullOrEmpty(_selectedNodeUid))
            {
                _navHistory.Push(_selectedNodeUid);
            }
            _selectedCharName = charName;
            _selectedNodeUid = string.Empty;
            _selectedQuestId = -1;
            UpdateBackButton();
            ResetMapView();
            RebuildLeftList();
            RebuildCenterAndInspector();
        }

        private void NavigateToQuest(int questId)
        {
            _selectedQuestId = questId;
            _selectedNodeUid = string.Empty;
            _selectedCharName = string.Empty;
            UpdateBackButton();
            ResetMapView();
            RebuildLeftList();
            RebuildCenterAndInspector();
        }

        private void NavigateBack()
        {
            if (_navHistory.Count == 0) return;
            string prevUid = _navHistory.Pop();
            NavigateToNode(prevUid, pushHistory: false);
        }

        private void UpdateBackButton()
        {
            if (_backButton != null) _backButton.interactable = _navHistory.Count > 0;
        }

        private void RebuildLeftList()
        {
            if (_leftContentRt == null) return;
            ClearChildren(_leftContentRt);

            var db = MindmapHtmlLoader.Database;
            if (db == null)
            {
                _listCountLabel.text = MindmapHtmlLoader.IsLoading ? "数据加载中..." : "无数据";
                return;
            }

            int limit = Mathf.Clamp(Plugin.MaxListItems.Value, 20, 300);
            int totalMatched = 0;
            int shown = 0;

            if (_currentTab == GuideTab.Character)
            {
                for (int i = 0; i < db.Characters.Count; i++)
                {
                    var ch = db.Characters[i];
                    if (!string.IsNullOrWhiteSpace(_searchQuery))
                    {
                        string q = _searchQuery.Trim();
                        if (ch.Name.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0 &&
                            ch.Title.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0)
                            continue;
                    }

                    totalMatched++;
                    if (shown < limit)
                    {
                        shown++;
                        string captured = ch.Name;
                        bool selected = string.Equals(_selectedCharName, ch.Name, StringComparison.Ordinal);
                        string sub = string.IsNullOrEmpty(ch.Title)
                            ? $"仪{ch.RiteCount} · 事{ch.EventCount} · 结{ch.OverCount}"
                            : $"{ch.Title} · 仪{ch.RiteCount}/事{ch.EventCount}/结{ch.OverCount}";
                        AddSidebarRow(ch.Name, sub, selected, () => NavigateToCharacter(captured));
                    }
                }
            }
            else if (_currentTab == GuideTab.MetaQuest)
            {
                for (int i = 0; i < db.MetaQuests.Count; i++)
                {
                    var mq = db.MetaQuests[i];
                    if (_sourceFilter == SourceFilterMode.VanillaOnly && mq.Src != "vanilla") continue;
                    if (_sourceFilter == SourceFilterMode.ModRelated && mq.Src == "vanilla") continue;
                    if (!string.IsNullOrWhiteSpace(_searchQuery))
                    {
                        string q = _searchQuery.Trim();
                        if (mq.Name.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0 &&
                            mq.Text.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0 &&
                            mq.Id.ToString().IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0)
                            continue;
                    }

                    totalMatched++;
                    if (shown < limit)
                    {
                        shown++;
                        int capturedId = mq.Id;
                        bool selected = _selectedQuestId == mq.Id;
                        string tag = string.IsNullOrEmpty(mq.Mod) ? "原版" : mq.Mod;
                        AddSidebarRow($"{mq.Name} (+{mq.UpgradePoint})", $"#{mq.Id} · {tag}", selected, () => NavigateToQuest(capturedId));
                    }
                }
            }
            else
            {
                List<MindmapNode> sourceList = _currentTab switch
                {
                    GuideTab.Rite => db.Rites,
                    GuideTab.Event => db.Events,
                    GuideTab.Ending => db.Endings,
                    _ => db.Rites
                };

                for (int i = 0; i < sourceList.Count; i++)
                {
                    var node = sourceList[i];
                    if (!MindmapDatabase.MatchesSource(node, _sourceFilter)) continue;
                    if (!MindmapDatabase.MatchesQuery(node, _searchQuery)) continue;

                    totalMatched++;
                    if (shown < limit)
                    {
                        shown++;
                        string capturedUid = node.Uid;
                        bool selected = string.Equals(_selectedNodeUid, node.Uid, StringComparison.Ordinal);
                        string sub = $"{node.PrimaryCharacter} · {node.SourceLabel}";
                        AddSidebarRow(node.Name, sub, selected, () => NavigateToNode(capturedUid, pushHistory: true));
                    }
                }
            }

            _listCountLabel.text = totalMatched > shown
                ? $"匹配 {totalMatched} 项（显示前 {shown} 项）"
                : $"共 {totalMatched} 项";
        }

        private void RebuildCenterAndInspector()
        {
            if (_rightContentRt == null) return;
            ClearChildren(_rightContentRt);

            var db = MindmapHtmlLoader.Database;
            if (db == null)
            {
                _mapRenderer?.RenderEmpty("正在加载苏丹攻略导图", MindmapHtmlLoader.IsLoading ? "后台解析 sultan_mindmap.html 中..." : MindmapHtmlLoader.ErrorMessage);
                AddInspectorParagraph(MindmapHtmlLoader.IsLoading ? "正在加载思维导图..." : $"加载失败：{MindmapHtmlLoader.ErrorMessage}");
                return;
            }

            if (!string.IsNullOrEmpty(_selectedNodeUid) && db.TryGetNode(_selectedNodeUid, out var node))
            {
                _mapRenderer?.RenderNodeGraph(db, node, _sourceFilter);
                RenderNodeInspector(db, node);
            }
            else if (!string.IsNullOrEmpty(_selectedCharName) && db.CharMap.TryGetValue(_selectedCharName, out var ch))
            {
                _mapRenderer?.RenderCharacterGraph(db, ch, _sourceFilter);
                RenderCharacterInspector(db, ch);
            }
            else if (_selectedQuestId >= 0)
            {
                var quest = db.MetaQuests.Find(q => q.Id == _selectedQuestId);
                if (quest != null)
                {
                    _mapRenderer?.RenderEmpty($"[命运商店] {quest.Name}", $"奖励 +{quest.UpgradePoint} 命运点 · ID #{quest.Id}\n{quest.Text}");
                    RenderQuestInspector(quest);
                }
            }
            else
            {
                _mapRenderer?.RenderEmpty("苏丹的游戏 · 悬浮思维导图", "从左侧选择任意角色、仪式、事件或结局，在此查看可视化的前后置分支导图。");
                AddInspectorHeading("使用说明");
                AddInspectorParagraph($"按 {Plugin.ToggleKey.Value} 开关窗口，拖拽标题栏移动，在中央画布拖拽平移、滚轮缩放。");
            }

            if (_rightScroll != null) _rightScroll.verticalNormalizedPosition = 1f;
        }

        private void RenderCharacterInspector(MindmapDatabase db, MindmapCharacter ch)
        {
            string title = string.IsNullOrEmpty(ch.Title) ? ch.Name : $"{ch.Name} · {ch.Title}";
            AddInspectorHeading(title);
            AddInspectorParagraph($"仪式 {ch.RiteCount}  ·  事件 {ch.EventCount}  ·  结局 {ch.OverCount}\n中央画布已展示代表性节点；点击下方任意项可进入该节点的完整上下游导图。");
            OverlayTheme.AddDivider(_rightContentRt);

            AddInspectorSection("关联节点快速跳转");
            int shown = 0;
            for (int i = 0; i < ch.NodeUids.Count && shown < 60; i++)
            {
                if (!db.TryGetNode(ch.NodeUids[i], out var n)) continue;
                if (!MindmapDatabase.MatchesSource(n, _sourceFilter)) continue;
                shown++;
                string capturedUid = n.Uid;
                AddInspectorLinkRow($"[{n.TypeLabel}] {n.Name}", OverlayTheme.GetNodeTextColor(n.Type), () => NavigateToNode(capturedUid, pushHistory: true));
            }
        }

        private void RenderQuestInspector(MindmapMetaQuest q)
        {
            AddInspectorHeading($"[命运商店] {q.Name}");
            string srcLabel = string.IsNullOrEmpty(q.Mod) ? "原版" : $"Mod: {q.Mod}";
            AddInspectorParagraph($"ID: {q.Id} · 奖励 +{q.UpgradePoint} 命运点 · 前置: {(q.PreId > 0 ? q.PreId.ToString() : "无")} · {srcLabel}");
            OverlayTheme.AddDivider(_rightContentRt);

            if (!string.IsNullOrEmpty(q.Text))
            {
                AddInspectorSection("描述");
                AddInspectorParagraph(q.Text);
            }
            if (q.Targets.Count > 0)
            {
                AddInspectorSection("达成目标");
                AddInspectorParagraph("• " + string.Join("\n• ", q.Targets));
            }
        }

        private void RenderNodeInspector(MindmapDatabase db, MindmapNode node)
        {
            AddInspectorHeading($"[{node.TypeLabel}] {node.Name}");

            var metaSb = new StringBuilder();
            metaSb.Append($"{node.Uid}");
            if (!string.IsNullOrEmpty(node.Group)) metaSb.Append($" · {node.Group}");
            metaSb.Append($" · {node.SourceLabel}");
            if (node.Characters.Count > 0) metaSb.Append($"\n涉及角色：{string.Join("、", node.Characters)}");
            AddInspectorParagraph(metaSb.ToString(), OverlayTheme.TextMuted);

            if (node.Characters.Count > 0)
            {
                for (int i = 0; i < Math.Min(node.Characters.Count, 4); i++)
                {
                    string cName = node.Characters[i];
                    if (db.CharMap.ContainsKey(cName))
                    {
                        string captured = cName;
                        AddInspectorLinkRow($"◆ 查看角色线：{cName}", OverlayTheme.TextGold, () => NavigateToCharacter(captured));
                    }
                }
            }

            OverlayTheme.AddDivider(_rightContentRt);

            if (!string.IsNullOrEmpty(node.Text))
            {
                AddInspectorSection("剧情文本");
                AddInspectorParagraph(node.Text);
            }

            if (!string.IsNullOrEmpty(node.Condition))
            {
                AddInspectorSection("触发条件");
                AddInspectorParagraph(node.Condition);
            }

            if (node.Requirements.Count > 0)
            {
                AddInspectorSection("需求条件");
                AddInspectorParagraph("• " + string.Join("\n• ", node.Requirements));
            }

            if (node.Tips.Count > 0)
            {
                AddInspectorSection("攻略提示 / 未来视");
                AddInspectorParagraph(string.Join("\n", node.Tips));
            }

            if (node.Effects.Count > 0)
            {
                AddInspectorSection("主要效果");
                AddInspectorParagraph("• " + string.Join("\n• ", node.Effects));
            }

            if (node.Options.Count > 0)
            {
                AddInspectorSection("事件选项");
                var sb = new StringBuilder();
                for (int i = 0; i < node.Options.Count; i++)
                {
                    var og = node.Options[i];
                    if (!string.IsNullOrEmpty(og.Prompt)) sb.AppendLine(og.Prompt);
                    for (int j = 0; j < og.Items.Count; j++)
                    {
                        var it = og.Items[j];
                        sb.Append($"  [{j + 1}] {it.Text}");
                        if (it.Effects.Count > 0) sb.Append($" → {string.Join("；", it.Effects)}");
                        sb.AppendLine();
                    }
                }
                AddInspectorParagraph(sb.ToString().TrimEnd());
            }
        }

        #region UGUI Helpers (Sultan's Game Gilded Style)

        private void AddSidebarRow(string title, string subtitle, bool selected, Action onClick)
        {
            var rowGo = new GameObject("SidebarRow");
            rowGo.transform.SetParent(_leftContentRt, false);

            var img = rowGo.AddComponent<Image>();
            img.color = selected ? OverlayTheme.RowSelectedBg : OverlayTheme.RowIdleBg;

            var btn = rowGo.AddComponent<Button>();
            btn.targetGraphic = img;
            var colors = btn.colors;
            colors.normalColor = selected ? OverlayTheme.RowSelectedBg : OverlayTheme.RowIdleBg;
            colors.highlightedColor = selected ? OverlayTheme.RowSelectedBg : OverlayTheme.RowHoverBg;
            colors.pressedColor = OverlayTheme.RowSelectedBg;
            btn.colors = colors;
            btn.onClick.AddListener((UnityAction)(() => onClick?.Invoke()));

            var hlg = rowGo.AddComponent<HorizontalLayoutGroup>();
            hlg.padding = new RectOffset(8, 8, 6, 6);
            hlg.spacing = 6f;
            hlg.childAlignment = TextAnchor.MiddleLeft;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;
            hlg.childForceExpandWidth = false;
            hlg.childForceExpandHeight = false;

            if (selected)
            {
                var diaGo = new GameObject("Diamond");
                diaGo.transform.SetParent(rowGo.transform, false);
                var diaImg = diaGo.AddComponent<Image>();
                diaImg.sprite = OverlayTheme.GetOrCreateDiamondSprite();
                diaImg.color = Color.white;
                AddLayoutElement(diaGo, preferredWidth: 12f, minWidth: 12f, preferredHeight: 12f, minHeight: 12f);
            }

            var textCol = new GameObject("TextCol");
            textCol.transform.SetParent(rowGo.transform, false);
            AddLayoutElement(textCol, flexibleWidth: 1f);
            var vlg = textCol.AddComponent<VerticalLayoutGroup>();
            vlg.spacing = 1f;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;

            var t1 = CreateLabel(textCol.transform, "Title", title, 14f, selected ? OverlayTheme.TextGold : OverlayTheme.TextParchment, TextAlignmentOptions.MidlineLeft, selected ? FontStyles.Bold : FontStyles.Normal);
            t1.enableWordWrapping = true;

            var t2 = CreateLabel(textCol.transform, "Sub", subtitle, 11.5f, OverlayTheme.TextMuted, TextAlignmentOptions.MidlineLeft);
            t2.enableWordWrapping = true;
        }

        private void AddInspectorLinkRow(string label, Color textColor, Action onClick)
        {
            var go = new GameObject("InspectorLink");
            go.transform.SetParent(_rightContentRt, false);

            var img = go.AddComponent<Image>();
            img.sprite = OverlayTheme.GetOrCreateHairlineFrameSprite();
            img.type = Image.Type.Sliced;
            img.color = Color.white;

            var btn = go.AddComponent<Button>();
            btn.targetGraphic = img;
            btn.onClick.AddListener((UnityAction)(() => onClick?.Invoke()));

            var hlg = go.AddComponent<HorizontalLayoutGroup>();
            hlg.padding = new RectOffset(8, 8, 5, 5);
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;
            hlg.childForceExpandWidth = true;
            hlg.childForceExpandHeight = true;

            var tmp = CreateLabel(go.transform, "Label", label, 13f, textColor, TextAlignmentOptions.MidlineLeft);
            tmp.enableWordWrapping = true;
        }

        private void AddInspectorHeading(string text)
        {
            var tmp = CreateLabel(_rightContentRt, "Heading", text, 18f, OverlayTheme.TextGold, TextAlignmentOptions.TopLeft, FontStyles.Bold);
            tmp.enableWordWrapping = true;
        }

        private void AddInspectorSection(string text)
        {
            var tmp = CreateLabel(_rightContentRt, "Section", $"◆ {text}", 14.5f, OverlayTheme.TextGold, TextAlignmentOptions.TopLeft, FontStyles.Bold);
            tmp.enableWordWrapping = true;
        }

        private void AddInspectorParagraph(string text, Color? colorOverride = null)
        {
            var tmp = CreateLabel(_rightContentRt, "Body", text, 13.5f, colorOverride ?? OverlayTheme.TextParchment, TextAlignmentOptions.TopLeft);
            tmp.enableWordWrapping = true;
        }

        private GameObject CreateGildedButton(Transform parent, string name, string label, float fontSize, Color textColor, Action onClick)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);

            var img = go.AddComponent<Image>();
            img.sprite = OverlayTheme.GetOrCreateHairlineFrameSprite();
            img.type = Image.Type.Sliced;
            img.color = Color.white;

            var btn = go.AddComponent<Button>();
            btn.targetGraphic = img;
            var colors = btn.colors;
            colors.normalColor = Color.white;
            colors.highlightedColor = new Color(1.18f, 1.12f, 1.00f, 1f);
            colors.pressedColor = new Color(0.88f, 0.80f, 0.65f, 1f);
            colors.disabledColor = new Color(0.6f, 0.6f, 0.6f, 0.55f);
            btn.colors = colors;
            btn.onClick.AddListener((UnityAction)(() => onClick?.Invoke()));

            var tmp = CreateLabel(go.transform, "Label", label, fontSize, textColor, TextAlignmentOptions.Center);
            StretchFill(tmp.rectTransform);
            return go;
        }

        private TMP_InputField CreateSearchInput(Transform parent)
        {
            var go = new GameObject("SearchInput");
            go.transform.SetParent(parent, false);

            var bg = go.AddComponent<Image>();
            bg.sprite = OverlayTheme.GetOrCreateHairlineFrameSprite();
            bg.type = Image.Type.Sliced;
            bg.color = Color.white;

            var input = go.AddComponent<TMP_InputField>();

            var textArea = new GameObject("TextArea");
            textArea.transform.SetParent(go.transform, false);
            var taRt = textArea.AddComponent<RectTransform>();
            taRt.anchorMin = Vector2.zero;
            taRt.anchorMax = Vector2.one;
            taRt.offsetMin = new Vector2(8f, 3f);
            taRt.offsetMax = new Vector2(-8f, -3f);
            textArea.AddComponent<RectMask2D>();

            var placeholder = CreateLabel(textArea.transform, "Placeholder", "搜索角色、仪式、事件、ID...", 13f, OverlayTheme.TextMuted, TextAlignmentOptions.MidlineLeft);
            StretchFill(placeholder.rectTransform);

            var textComp = CreateLabel(textArea.transform, "Text", "", 13.5f, OverlayTheme.TextParchment, TextAlignmentOptions.MidlineLeft);
            StretchFill(textComp.rectTransform);

            input.textViewport = taRt;
            input.textComponent = textComp;
            input.placeholder = placeholder;
            input.caretColor = OverlayTheme.TextGold;
            input.selectionColor = new Color(0.76f, 0.63f, 0.39f, 0.35f);
            input.onValueChanged.AddListener((UnityAction<string>)(val =>
            {
                _searchQuery = val ?? string.Empty;
                RebuildLeftList();
            }));

            return input;
        }

        private (ScrollRect scroll, RectTransform content) CreateScrollArea(Transform parent, string name)
        {
            var scrollGo = new GameObject(name);
            scrollGo.transform.SetParent(parent, false);
            var scroll = scrollGo.AddComponent<ScrollRect>();
            scroll.horizontal = false;
            scroll.vertical = true;
            scroll.scrollSensitivity = 42f;
            scroll.movementType = ScrollRect.MovementType.Clamped;

            var viewportGo = new GameObject("Viewport");
            viewportGo.transform.SetParent(scrollGo.transform, false);
            var vpRt = viewportGo.AddComponent<RectTransform>();
            StretchFill(vpRt);
            var vpImg = viewportGo.AddComponent<Image>();
            vpImg.color = new Color(0f, 0f, 0f, 0f);
            viewportGo.AddComponent<RectMask2D>();

            var contentGo = new GameObject("Content");
            contentGo.transform.SetParent(viewportGo.transform, false);
            var contentRt = contentGo.AddComponent<RectTransform>();
            contentRt.anchorMin = new Vector2(0f, 1f);
            contentRt.anchorMax = new Vector2(1f, 1f);
            contentRt.pivot = new Vector2(0.5f, 1f);
            contentRt.anchoredPosition = Vector2.zero;
            contentRt.sizeDelta = Vector2.zero;

            var vlg = contentGo.AddComponent<VerticalLayoutGroup>();
            vlg.spacing = 4f;
            vlg.padding = new RectOffset(2, 4, 2, 12);
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;

            var csf = contentGo.AddComponent<ContentSizeFitter>();
            csf.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
            csf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            scroll.viewport = vpRt;
            scroll.content = contentRt;
            return (scroll, contentRt);
        }

        private TextMeshProUGUI CreateLabel(Transform parent, string name, string text, float fontSize, Color color, TextAlignmentOptions align, FontStyles style = FontStyles.Normal)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var tmp = go.AddComponent<TextMeshProUGUI>();
            if (_appliedFont != null) tmp.font = _appliedFont;
            tmp.text = OverlayTheme.SanitizeText(text);
            tmp.fontSize = fontSize;
            tmp.color = color;
            tmp.alignment = align;
            tmp.fontStyle = style;
            tmp.richText = false;
            return tmp;
        }

        private static void StretchFill(RectTransform rt)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
        }

        private static void AddLayoutElement(GameObject go, float preferredWidth = -1f, float minWidth = -1f, float flexibleWidth = -1f, float preferredHeight = -1f, float minHeight = -1f, float flexibleHeight = -1f)
        {
            var le = go.AddComponent<LayoutElement>();
            if (preferredWidth >= 0f) le.preferredWidth = preferredWidth;
            if (minWidth >= 0f) le.minWidth = minWidth;
            if (flexibleWidth >= 0f) le.flexibleWidth = flexibleWidth;
            if (preferredHeight >= 0f) le.preferredHeight = preferredHeight;
            if (minHeight >= 0f) le.minHeight = minHeight;
            if (flexibleHeight >= 0f) le.flexibleHeight = flexibleHeight;
        }

        private static void ClearChildren(Transform parent)
        {
            for (int i = parent.childCount - 1; i >= 0; i--)
            {
                UnityEngine.Object.Destroy(parent.GetChild(i).gameObject);
            }
        }

        #endregion
    }
}
