using System;
using System.Collections.Generic;
using System.IO;
using Duckov.Utilities;
using ItemStatsSystem;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace DuckovItemAdder
{
    internal sealed class ItemAdderWindow : IDisposable
    {
        private const int PageSize = 24;
        private const int Columns = 4;
        private const float PanelWidth = 1280f;
        private const float PanelHeight = 820f;
        private const float CellWidth = 280f;
        private const float CellHeight = 84f;
        private const float CellGapX = 16f;
        private const float CellGapY = 12f;
        private const float GridLeft = 56f;
        private const float GridTop = 172f;
        private const float CategoryLeft = 24f;
        private const float CategoryTop = 56f;
        private const float CategoryButtonSize = 52f;
        private const float CategoryGap = 10f;
        private const float CategoryIconSize = 40f;

        private static readonly Color PanelColor = new Color(0.055f, 0.075f, 0.065f, 0.96f);
        private static readonly Color TitleColor = new Color(0.94f, 0.93f, 0.84f, 1f);
        private static readonly Color BodyTextColor = new Color(0.9f, 0.93f, 0.9f, 1f);
        private static readonly Color MutedTextColor = new Color(0.66f, 0.72f, 0.66f, 1f);
        private static readonly Color PlaceholderColor = new Color(0.66f, 0.72f, 0.66f, 0.7f);
        private static readonly Color StatusColor = new Color(0.72f, 0.78f, 0.72f, 1f);
        private static readonly Color SuccessColor = new Color(0.66f, 0.94f, 0.66f, 1f);
        private static readonly Color ErrorColor = new Color(1f, 0.62f, 0.52f, 1f);
        private static readonly Color InputBackground = new Color(0.11f, 0.14f, 0.12f, 1f);
        private static readonly Color SelectedCategoryColor = new Color(0.95f, 0.78f, 0.33f, 1f);

        private readonly TMP_FontAsset _font;
        private readonly Sprite _fallbackIcon;
        private readonly ItemCategory[] _categories;
        private readonly CategoryButtonView[] _categoryButtons;
        private readonly List<ItemEntry> _items = new List<ItemEntry>();
        private readonly List<ItemEntry> _filtered = new List<ItemEntry>();
        private readonly Dictionary<int, ItemEntry> _entriesById = new Dictionary<int, ItemEntry>();
        private readonly Dictionary<int, PrefabIconPatch> _prefabIconPatches = new Dictionary<int, PrefabIconPatch>();
        private readonly List<InputAction> _suspendedGameActions = new List<InputAction>();
        private readonly ItemButtonView[] _itemButtons = new ItemButtonView[PageSize];
        private readonly List<Texture2D> _ownedTextures = new List<Texture2D>();
        private readonly List<Sprite> _ownedSprites = new List<Sprite>();

        private GameObject _canvasRoot;
        private GameObject _panel;
        private GameObject _ownedEventSystem;
        private TMP_InputField _searchInput;
        private TMP_InputField _quantityInput;
        private TextMeshProUGUI _statusText;
        private TextMeshProUGUI _pageText;
        private TextMeshProUGUI _countText;
        private Button _prevButton;
        private Button _nextButton;

        private string _search = string.Empty;
        private int _selectedCategory;
        private int _page;
        private bool _isOpen;
        private bool _inputBlocked;
        private bool _gameInputSuspended;
        private bool _disposed;

        public bool IsOpen
        {
            get { return _isOpen; }
        }

        public ItemAdderWindow()
        {
            _categories = ItemCategories.Definitions;
            _categoryButtons = new CategoryButtonView[_categories.Length];
            _font = ResolveFont();
            _fallbackIcon = ResolveFallbackIcon();
            BuildUi();
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        public void Toggle()
        {
            if (_isOpen)
            {
                Hide();
            }
            else
            {
                Show();
            }
        }

        public void Show()
        {
            if (_disposed || _isOpen)
            {
                return;
            }

            EnsureEventSystem();
            _panel.SetActive(true);
            _isOpen = true;
            BlockGameplayInput();
            SuspendGameKeyboardInput();
            Debug.Log("[DuckovItemAdder] Panel opened.");
            RefreshCatalog();
        }

        public void Hide()
        {
            if (!_isOpen)
            {
                return;
            }

            ClearInputFocus();
            ReleaseGameplayInput();
            ResumeGameKeyboardInput();
            _isOpen = false;
            Debug.Log("[DuckovItemAdder] Panel closed.");

            if (_panel != null)
            {
                _panel.SetActive(false);
            }
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            SceneManager.sceneLoaded -= OnSceneLoaded;

            ClearInputFocus();
            ReleaseGameplayInput();
            ResumeGameKeyboardInput();
            RestorePrefabIcons();
            _isOpen = false;

            if (_canvasRoot != null)
            {
                UnityEngine.Object.Destroy(_canvasRoot);
            }

            if (_ownedEventSystem != null)
            {
                UnityEngine.Object.Destroy(_ownedEventSystem);
            }

            for (int i = 0; i < _ownedSprites.Count; i++)
            {
                if (_ownedSprites[i] != null)
                {
                    UnityEngine.Object.Destroy(_ownedSprites[i]);
                }
            }

            for (int i = 0; i < _ownedTextures.Count; i++)
            {
                if (_ownedTextures[i] != null)
                {
                    UnityEngine.Object.Destroy(_ownedTextures[i]);
                }
            }

            _ownedSprites.Clear();
            _ownedTextures.Clear();
        }

        private static TMP_FontAsset ResolveFont()
        {
            try
            {
                var style = GameplayDataSettings.UIStyle;
                if (style != null && style.TemplateTextUGUI != null && style.TemplateTextUGUI.font != null)
                {
                    return style.TemplateTextUGUI.font;
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[DuckovItemAdder] Could not read the game font: " + ex.Message);
            }

            try
            {
                return TMP_Settings.defaultFontAsset;
            }
            catch
            {
                return null;
            }
        }

        private static Sprite ResolveFallbackIcon()
        {
            try
            {
                return GameplayDataSettings.UIStyle.FallbackItemIcon;
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[DuckovItemAdder] Could not read the fallback item icon: " + ex.Message);
                return null;
            }
        }

        private void BuildUi()
        {
            var canvasGo = new GameObject("DuckovItemAdderCanvas");
            UnityEngine.Object.DontDestroyOnLoad(canvasGo);
            _canvasRoot = canvasGo;

            Canvas canvas = canvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 50000;

            CanvasScaler scaler = canvasGo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;

            canvasGo.AddComponent<GraphicRaycaster>();

            var panelGo = new GameObject("Panel", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            panelGo.transform.SetParent(canvasGo.transform, false);
            _panel = panelGo;

            RectTransform panelRect = panelGo.GetComponent<RectTransform>();
            panelRect.anchorMin = new Vector2(0.5f, 0.5f);
            panelRect.anchorMax = new Vector2(0.5f, 0.5f);
            panelRect.pivot = new Vector2(0.5f, 0.5f);
            panelRect.anchoredPosition = Vector2.zero;
            panelRect.sizeDelta = new Vector2(PanelWidth, PanelHeight);

            Image panelImage = panelGo.GetComponent<Image>();
            panelImage.color = PanelColor;
            panelImage.raycastTarget = true;

            panelGo.SetActive(false);

            CreateText("Title", panelGo.transform, 24f, 8f, 170f, 44f, "添加物品", 28f, TitleColor, TextAlignmentOptions.MidlineLeft);
            CreateText("Hint", panelGo.transform, 174f, 18f, 300f, 24f, "F3 收起 / 呼出", 15f, MutedTextColor, TextAlignmentOptions.MidlineLeft);

            Button closeButton = CreateButton("CloseButton", panelGo.transform, 1216f, 6f, 48f, 48f, "×", 28f, TitleColor);
            closeButton.onClick.AddListener(Hide);

            BuildCategoryBar(panelGo.transform);

            _searchInput = CreateInputField(
                "SearchInput",
                "搜索名称 / 内部名 / ID",
                string.Empty,
                24f,
                116f,
                600f,
                44f,
                60,
                TMP_InputField.ContentType.Standard);
            _searchInput.onValueChanged.AddListener(OnSearchValueChanged);

            CreateText("QuantityLabel", panelGo.transform, 640f, 126f, 44f, 24f, "数量", 15f, MutedTextColor, TextAlignmentOptions.MidlineLeft);

            _quantityInput = CreateInputField(
                "QuantityInput",
                "1",
                "1",
                688f,
                116f,
                68f,
                44f,
                3,
                TMP_InputField.ContentType.IntegerNumber);
            _quantityInput.onEndEdit.AddListener(OnQuantityEndEdit);

            _countText = CreateText("CountText", panelGo.transform, 776f, 126f, 200f, 28f, string.Empty, 15f, MutedTextColor, TextAlignmentOptions.MidlineLeft);

            _prevButton = CreateButton("PrevPageButton", panelGo.transform, 996f, 116f, 78f, 44f, "上一页", 13f, BodyTextColor);
            _prevButton.onClick.AddListener(PreviousPage);

            _pageText = CreateText("PageText", panelGo.transform, 1080f, 126f, 90f, 28f, "1 / 1", 15f, MutedTextColor, TextAlignmentOptions.Center);

            _nextButton = CreateButton("NextPageButton", panelGo.transform, 1176f, 116f, 78f, 44f, "下一页", 13f, BodyTextColor);
            _nextButton.onClick.AddListener(NextPage);

            for (int slot = 0; slot < PageSize; slot++)
            {
                _itemButtons[slot] = CreateItemButton(slot);
            }

            _statusText = CreateText("StatusText", panelGo.transform, 24f, 746f, 1232f, 40f, "就绪", 16f, StatusColor, TextAlignmentOptions.MidlineLeft);

            RenderPage();
            UpdateCategorySelection();
        }

        private void BuildCategoryBar(Transform parent)
        {
            for (int index = 0; index < _categories.Length; index++)
            {
                ItemCategory category = _categories[index];
                float x = CategoryLeft + index * (CategoryButtonSize + CategoryGap);

                Button button = CreateButton(
                    "CategoryButton_" + category.Key,
                    parent,
                    x,
                    CategoryTop,
                    CategoryButtonSize,
                    CategoryButtonSize,
                    null,
                    0f,
                    BodyTextColor);
                GameObject root = button.gameObject;

                var iconGo = new GameObject("Icon", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
                iconGo.transform.SetParent(root.transform, false);
                RectTransform iconRect = iconGo.GetComponent<RectTransform>();
                iconRect.anchorMin = new Vector2(0.5f, 0.5f);
                iconRect.anchorMax = new Vector2(0.5f, 0.5f);
                iconRect.pivot = new Vector2(0.5f, 0.5f);
                iconRect.anchoredPosition = new Vector2(0f, 1f);
                iconRect.sizeDelta = new Vector2(CategoryIconSize, CategoryIconSize);

                Image icon = iconGo.GetComponent<Image>();
                icon.sprite = LoadCategoryIcon(category.Key);
                icon.preserveAspect = true;
                icon.raycastTarget = false;
                icon.enabled = icon.sprite != null;

                var markerGo = new GameObject("SelectedMarker", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
                markerGo.transform.SetParent(root.transform, false);
                RectTransform markerRect = markerGo.GetComponent<RectTransform>();
                markerRect.anchorMin = new Vector2(0.5f, 0f);
                markerRect.anchorMax = new Vector2(0.5f, 0f);
                markerRect.pivot = new Vector2(0.5f, 0f);
                markerRect.anchoredPosition = new Vector2(0f, 3f);
                markerRect.sizeDelta = new Vector2(32f, 3f);

                Image markerImage = markerGo.GetComponent<Image>();
                markerImage.color = SelectedCategoryColor;
                markerImage.raycastTarget = false;

                int capturedIndex = index;
                button.onClick.AddListener(() => OnCategoryClicked(capturedIndex));

                _categoryButtons[index] = new CategoryButtonView
                {
                    Root = root,
                    Button = button,
                    Icon = icon,
                    SelectedMarker = markerGo
                };
            }
        }

        private Sprite LoadCategoryIcon(string key)
        {
            string resourceName = "DuckovItemAdder.FilterIcons." + key + ".png";
            try
            {
                using (Stream stream = typeof(ItemAdderWindow).Assembly.GetManifestResourceStream(resourceName))
                {
                    if (stream == null)
                    {
                        Debug.LogWarning("[DuckovItemAdder] Missing embedded filter icon: " + resourceName);
                        return null;
                    }

                    byte[] bytes = new byte[stream.Length];
                    int offset = 0;
                    while (offset < bytes.Length)
                    {
                        int read = stream.Read(bytes, offset, bytes.Length - offset);
                        if (read <= 0)
                        {
                            break;
                        }

                        offset += read;
                    }

                    var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                    texture.name = "DuckovItemAdder_Filter_" + key;
                    texture.wrapMode = TextureWrapMode.Clamp;
                    texture.filterMode = FilterMode.Bilinear;

                    if (!ImageConversion.LoadImage(texture, bytes, false))
                    {
                        UnityEngine.Object.Destroy(texture);
                        Debug.LogWarning("[DuckovItemAdder] Could not decode filter icon: " + resourceName);
                        return null;
                    }

                    Sprite sprite = Sprite.Create(
                        texture,
                        new Rect(0f, 0f, texture.width, texture.height),
                        new Vector2(0.5f, 0.5f),
                        100f);
                    sprite.name = "DuckovItemAdder_Filter_" + key;
                    _ownedTextures.Add(texture);
                    _ownedSprites.Add(sprite);
                    return sprite;
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[DuckovItemAdder] Failed to load filter icon " + key + ": " + ex.Message);
                return null;
            }
        }

        private void OnCategoryClicked(int index)
        {
            if (index < 0 || index >= _categories.Length || _selectedCategory == index)
            {
                return;
            }

            _selectedCategory = index;
            UpdateCategorySelection();
            ApplyFilter(_search);
        }

        private void UpdateCategorySelection()
        {
            for (int i = 0; i < _categoryButtons.Length; i++)
            {
                CategoryButtonView view = _categoryButtons[i];
                if (view != null && view.SelectedMarker != null)
                {
                    view.SelectedMarker.SetActive(i == _selectedCategory);
                }
            }
        }

        private void EnsureEventSystem()
        {
            if (EventSystem.current != null)
            {
                return;
            }

            if (_ownedEventSystem != null)
            {
                return;
            }

            _ownedEventSystem = new GameObject(
                "DuckovItemAdderEventSystem",
                typeof(EventSystem),
                typeof(InputSystemUIInputModule));
            UnityEngine.Object.DontDestroyOnLoad(_ownedEventSystem);
        }

        private TextMeshProUGUI CreateText(
            string name,
            Transform parent,
            float x,
            float y,
            float width,
            float height,
            string text,
            float fontSize,
            Color color,
            TextAlignmentOptions alignment)
        {
            TextMeshProUGUI textComponent = NewTextObject(name, parent);
            SetTopLeft(textComponent.rectTransform, x, y, width, height);
            ConfigureText(textComponent, text, fontSize, color, alignment);
            return textComponent;
        }

        private TextMeshProUGUI CreateFillText(
            string name,
            Transform parent,
            string text,
            float fontSize,
            Color color,
            TextAlignmentOptions alignment,
            float left = 0f,
            float right = 0f,
            float top = 0f,
            float bottom = 0f)
        {
            TextMeshProUGUI textComponent = NewTextObject(name, parent);
            Stretch(textComponent.rectTransform, left, right, top, bottom);
            ConfigureText(textComponent, text, fontSize, color, alignment);
            return textComponent;
        }

        private TextMeshProUGUI NewTextObject(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            return go.AddComponent<TextMeshProUGUI>();
        }

        private void ConfigureText(
            TextMeshProUGUI textComponent,
            string text,
            float fontSize,
            Color color,
            TextAlignmentOptions alignment)
        {
            if (_font != null)
            {
                textComponent.font = _font;
            }

            textComponent.fontSize = fontSize;
            textComponent.color = color;
            textComponent.alignment = alignment;
            textComponent.raycastTarget = false;
            textComponent.richText = false;
            textComponent.enableWordWrapping = false;
            textComponent.overflowMode = TextOverflowModes.Overflow;
            textComponent.text = text ?? string.Empty;
        }

        private Button CreateButton(
            string name,
            Transform parent,
            float x,
            float y,
            float width,
            float height,
            string label,
            float labelSize,
            Color labelColor)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            go.transform.SetParent(parent, false);
            SetTopLeft(go.GetComponent<RectTransform>(), x, y, width, height);

            Image background = go.GetComponent<Image>();
            background.color = Color.white;
            background.raycastTarget = true;

            Button button = go.AddComponent<Button>();
            button.targetGraphic = background;

            ColorBlock colors = button.colors;
            colors.normalColor = new Color(0.12f, 0.16f, 0.14f, 1f);
            colors.highlightedColor = new Color(0.22f, 0.30f, 0.24f, 1f);
            colors.pressedColor = new Color(0.09f, 0.13f, 0.10f, 1f);
            colors.selectedColor = colors.normalColor;
            colors.disabledColor = new Color(0.10f, 0.10f, 0.10f, 0.55f);
            colors.colorMultiplier = 1f;
            colors.fadeDuration = 0.05f;
            button.colors = colors;

            if (!string.IsNullOrEmpty(label))
            {
                TextMeshProUGUI labelText = CreateFillText("Label", go.transform, label, labelSize, labelColor, TextAlignmentOptions.Center, 4f, 4f, 1f, 1f);
                labelText.enableWordWrapping = false;
            }

            return button;
        }

        private TMP_InputField CreateInputField(
            string name,
            string placeholderText,
            string initialText,
            float x,
            float y,
            float width,
            float height,
            int characterLimit,
            TMP_InputField.ContentType contentType)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            go.transform.SetParent(_panel.transform, false);
            SetTopLeft(go.GetComponent<RectTransform>(), x, y, width, height);

            Image background = go.GetComponent<Image>();
            background.color = InputBackground;
            background.raycastTarget = true;

            TMP_InputField inputField = go.AddComponent<TMP_InputField>();
            inputField.targetGraphic = background;
            inputField.transition = Selectable.Transition.None;
            inputField.lineType = TMP_InputField.LineType.SingleLine;
            inputField.contentType = contentType;
            inputField.characterLimit = characterLimit;
            inputField.richText = false;
            inputField.caretColor = BodyTextColor;
            inputField.selectionColor = new Color(0.28f, 0.48f, 0.34f, 0.75f);

            var areaGo = new GameObject("Text Area", typeof(RectTransform), typeof(RectMask2D));
            areaGo.transform.SetParent(go.transform, false);
            RectTransform areaRect = areaGo.GetComponent<RectTransform>();
            areaRect.anchorMin = Vector2.zero;
            areaRect.anchorMax = Vector2.one;
            areaRect.offsetMin = new Vector2(10f, 4f);
            areaRect.offsetMax = new Vector2(-10f, -4f);

            TextMeshProUGUI textComponent = CreateFillText(
                "Text",
                areaGo.transform,
                string.Empty,
                18f,
                BodyTextColor,
                TextAlignmentOptions.MidlineLeft);
            textComponent.enableWordWrapping = false;

            TextMeshProUGUI placeholder = CreateFillText(
                "Placeholder",
                areaGo.transform,
                placeholderText,
                17f,
                PlaceholderColor,
                TextAlignmentOptions.MidlineLeft);
            placeholder.enableWordWrapping = false;

            inputField.textViewport = areaRect;
            inputField.textComponent = textComponent;
            inputField.placeholder = placeholder;
            inputField.text = initialText ?? string.Empty;

            return inputField;
        }

        private ItemButtonView CreateItemButton(int slot)
        {
            int column = slot % Columns;
            int row = slot / Columns;
            float x = GridLeft + column * (CellWidth + CellGapX);
            float y = GridTop + row * (CellHeight + CellGapY);

            Button button = CreateButton("ItemButton" + slot, _panel.transform, x, y, CellWidth, CellHeight, null, 0f, BodyTextColor);
            GameObject root = button.gameObject;

            var iconGo = new GameObject("Icon", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            iconGo.transform.SetParent(root.transform, false);
            RectTransform iconRect = iconGo.GetComponent<RectTransform>();
            iconRect.anchorMin = new Vector2(0f, 0.5f);
            iconRect.anchorMax = new Vector2(0f, 0.5f);
            iconRect.pivot = new Vector2(0f, 0.5f);
            iconRect.anchoredPosition = new Vector2(12f, 0f);
            iconRect.sizeDelta = new Vector2(56f, 56f);

            Image iconImage = iconGo.GetComponent<Image>();
            iconImage.preserveAspect = true;
            iconImage.raycastTarget = false;

            TextMeshProUGUI nameText = CreateText(
                "Name",
                root.transform,
                78f,
                6f,
                194f,
                46f,
                string.Empty,
                17f,
                BodyTextColor,
                TextAlignmentOptions.TopLeft);
            nameText.enableWordWrapping = true;
            nameText.overflowMode = TextOverflowModes.Ellipsis;
            nameText.maxVisibleLines = 2;

            TextMeshProUGUI idText = CreateText(
                "Id",
                root.transform,
                78f,
                52f,
                194f,
                22f,
                string.Empty,
                12f,
                MutedTextColor,
                TextAlignmentOptions.MidlineLeft);

            var view = new ItemButtonView
            {
                Root = root,
                Button = button,
                Icon = iconImage,
                Name = nameText,
                Id = idText
            };

            int capturedSlot = slot;
            button.onClick.AddListener(() => OnItemClicked(capturedSlot));
            root.SetActive(false);
            return view;
        }

        private void RefreshCatalog()
        {
            try
            {
                List<ItemEntry> loaded = ItemAdderService.LoadCatalog();
                _items.Clear();
                _items.AddRange(loaded);

                _entriesById.Clear();
                for (int i = 0; i < _items.Count; i++)
                {
                    _entriesById[_items[i].Id] = _items[i];
                }

                ApplyPlayerItemIconFixes();

                ApplyFilter(_search);
                SetStatus("已加载 " + _items.Count + " 件物品。", StatusColor);
                if (_items.Count > 0)
                {
                    Debug.Log("[DuckovItemAdder] Loaded " + _items.Count + " item entries.");
                }
            }
            catch (Exception ex)
            {
                _items.Clear();
                _filtered.Clear();
                _entriesById.Clear();
                _page = 0;
                RenderPage();
                SetStatus("读取物品目录失败：" + ex.Message, ErrorColor);
                Debug.LogException(ex);
            }
        }

        private void ApplyPlayerItemIconFixes()
        {
            if (_entriesById.Count == 0)
            {
                return;
            }

            try
            {
                List<Item> items = ItemUtilities.FindAllBelongsToPlayer(item => item != null);
                if (items == null)
                {
                    return;
                }

                int patched = 0;
                int prefabsPatched = 0;
                for (int i = 0; i < items.Count; i++)
                {
                    Item item = items[i];
                    if (item == null)
                    {
                        continue;
                    }

                    if (!_entriesById.TryGetValue(item.TypeID, out ItemEntry entry) || entry.Icon == null)
                    {
                        continue;
                    }

                    if (ItemAdderService.IsPlaceholderIcon(item.Icon))
                    {
                        item.Icon = entry.Icon;
                        patched++;
                    }

                    if (PatchItemPrefabIcon(item.TypeID, entry.Icon))
                    {
                        prefabsPatched++;
                    }
                }

                if (patched > 0 || prefabsPatched > 0)
                {
                    Debug.Log(
                        "[DuckovItemAdder] Patched " + patched +
                        " existing inventory item icons and " +
                        prefabsPatched + " item prefabs.");
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[DuckovItemAdder] Could not inspect player items for icon fixes: " + ex.Message);
            }
        }

        private void ApplyFilter(string search)
        {
            _search = search ?? string.Empty;
            _filtered.Clear();

            string needle = _search.Trim();
            ItemCategory category = _categories[_selectedCategory];
            for (int i = 0; i < _items.Count; i++)
            {
                ItemEntry entry = _items[i];
                if (!category.Matches(entry))
                {
                    continue;
                }

                if (needle.Length == 0 || MatchesSearch(entry, needle))
                {
                    _filtered.Add(entry);
                }
            }

            _page = 0;
            RenderPage();
        }

        private static bool MatchesSearch(ItemEntry entry, string needle)
        {
            if (entry.DisplayName != null &&
                entry.DisplayName.IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return true;
            }

            if (entry.InternalName != null &&
                entry.InternalName.IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return true;
            }

            return entry.Id.ToString().IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private void RenderPage()
        {
            int pageCount = Math.Max(1, (_filtered.Count + PageSize - 1) / PageSize);
            if (_page < 0)
            {
                _page = 0;
            }
            else if (_page >= pageCount)
            {
                _page = pageCount - 1;
            }

            int start = _page * PageSize;
            for (int slot = 0; slot < PageSize; slot++)
            {
                ItemButtonView view = _itemButtons[slot];
                if (view == null)
                {
                    continue;
                }

                int index = start + slot;
                bool visible = index < _filtered.Count;
                view.Root.SetActive(visible);
                if (!visible)
                {
                    continue;
                }

                ItemEntry entry = _filtered[index];
                view.Name.text = entry.DisplayName;
                view.Id.text = "ID " + entry.Id;

                Sprite sprite = ResolveItemIcon(entry);
                view.Icon.enabled = sprite != null;
                if (sprite != null)
                {
                    view.Icon.sprite = sprite;
                }
            }

            _pageText.text = (_page + 1) + " / " + pageCount;
            _prevButton.interactable = _page > 0;
            _nextButton.interactable = _page + 1 < pageCount;

            string trimmedSearch = _search.Trim();
            _countText.text = trimmedSearch.Length == 0
                ? "共 " + _items.Count + " 项"
                : "筛选 " + _filtered.Count + " / " + _items.Count + " 项";
        }

        private Sprite ResolveItemIcon(ItemEntry entry)
        {
            if (entry.Icon != null)
            {
                return entry.Icon;
            }

            // Some stock items point at the game's empty "cross" placeholder.
            // Borrow the matching warehouse filter image so every item stays visually identifiable.
            for (int categoryIndex = 1; categoryIndex < _categories.Length; categoryIndex++)
            {
                if (!_categories[categoryIndex].Matches(entry))
                {
                    continue;
                }

                CategoryButtonView view = _categoryButtons[categoryIndex];
                if (view != null && view.Icon != null && view.Icon.sprite != null)
                {
                    return view.Icon.sprite;
                }
            }

            return _fallbackIcon;
        }

        private void OnSearchValueChanged(string value)
        {
            ApplyFilter(value);
        }

        private void OnQuantityEndEdit(string value)
        {
            int quantity = ParseQuantity(value);
            if (_quantityInput != null)
            {
                _quantityInput.text = quantity.ToString();
            }
        }

        private int ReadQuantity()
        {
            if (_quantityInput == null)
            {
                return ItemAdderService.MinQuantity;
            }

            return ParseQuantity(_quantityInput.text);
        }

        private static int ParseQuantity(string value)
        {
            int quantity;
            if (!int.TryParse(value, out quantity))
            {
                quantity = ItemAdderService.MinQuantity;
            }

            return Math.Max(ItemAdderService.MinQuantity, Math.Min(ItemAdderService.MaxQuantity, quantity));
        }

        private void OnItemClicked(int slot)
        {
            int index = _page * PageSize + slot;
            if (index < 0 || index >= _filtered.Count)
            {
                return;
            }

            ItemEntry entry = _filtered[index];
            int quantity = ReadQuantity();
            if (_quantityInput != null)
            {
                _quantityInput.text = quantity.ToString();
            }

            try
            {
                if (PatchItemPrefabIcon(entry.Id, entry.Icon))
                {
                    Debug.Log("[DuckovItemAdder] Patched item prefab icon for id " + entry.Id + ".");
                }

                ItemAdderResult result = ItemAdderService.AddItem(entry.Id, quantity, entry.Icon);
                SetStatus(result.Message, result.Success ? SuccessColor : ErrorColor);
            }
            catch (Exception ex)
            {
                SetStatus("添加物品失败：" + ex.Message, ErrorColor);
                Debug.LogException(ex);
            }

            if (EventSystem.current != null)
            {
                EventSystem.current.SetSelectedGameObject(null);
            }
        }

        private void PreviousPage()
        {
            if (_page <= 0)
            {
                return;
            }

            _page--;
            RenderPage();
        }

        private void NextPage()
        {
            int pageCount = Math.Max(1, (_filtered.Count + PageSize - 1) / PageSize);
            if (_page + 1 >= pageCount)
            {
                return;
            }

            _page++;
            RenderPage();
        }

        private void SetStatus(string message, Color color)
        {
            if (_statusText == null)
            {
                return;
            }

            _statusText.text = message ?? string.Empty;
            _statusText.color = color;
        }

        private void ClearInputFocus()
        {
            try
            {
                if (_searchInput != null)
                {
                    _searchInput.DeactivateInputField();
                }

                if (_quantityInput != null)
                {
                    _quantityInput.DeactivateInputField();
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[DuckovItemAdder] Could not clear input focus: " + ex.Message);
            }

            try
            {
                if (EventSystem.current != null)
                {
                    EventSystem.current.SetSelectedGameObject(null);
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[DuckovItemAdder] Could not clear UI selection: " + ex.Message);
            }
        }

        private void BlockGameplayInput()
        {
            if (_inputBlocked || _panel == null)
            {
                return;
            }

            try
            {
                InputManager.DisableInput(_panel);
                _inputBlocked = true;
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[DuckovItemAdder] Could not block player input: " + ex.Message);
            }
        }

        private void ReleaseGameplayInput()
        {
            if (!_inputBlocked)
            {
                return;
            }

            try
            {
                InputManager.ActiveInput(_panel);
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[DuckovItemAdder] Could not restore player input: " + ex.Message);
            }

            _inputBlocked = false;
        }

        private void SuspendGameKeyboardInput()
        {
            if (_gameInputSuspended)
            {
                return;
            }

            try
            {
                PlayerInput mainInput = GameManager.MainPlayerInput;
                if (mainInput == null || mainInput.actions == null)
                {
                    Debug.LogWarning("[DuckovItemAdder] MainPlayerInput is not available; game shortcuts were not suspended.");
                    return;
                }

                int suspended = 0;
                foreach (InputActionMap actionMap in mainInput.actions.actionMaps)
                {
                    if (actionMap == null)
                    {
                        continue;
                    }

                    foreach (InputAction action in actionMap.actions)
                    {
                        if (action == null || IsPointerAction(action.name) || !action.enabled)
                        {
                            continue;
                        }

                        _suspendedGameActions.Add(action);
                        action.Disable();
                        suspended++;
                    }
                }

                _gameInputSuspended = true;
                Debug.Log("[DuckovItemAdder] Suspended " + suspended + " game input actions while the panel is open.");
            }
            catch (Exception ex)
            {
                _gameInputSuspended = true;
                Debug.LogWarning("[DuckovItemAdder] Could not suspend game input actions: " + ex.Message);
            }
        }

        private void ResumeGameKeyboardInput()
        {
            if (!_gameInputSuspended && _suspendedGameActions.Count == 0)
            {
                return;
            }

            int resumed = 0;
            for (int i = 0; i < _suspendedGameActions.Count; i++)
            {
                InputAction action = _suspendedGameActions[i];
                if (action == null)
                {
                    continue;
                }

                try
                {
                    action.Enable();
                    resumed++;
                }
                catch (Exception ex)
                {
                    Debug.LogWarning("[DuckovItemAdder] Could not restore game input action: " + ex.Message);
                }
            }

            _suspendedGameActions.Clear();
            _gameInputSuspended = false;
            if (resumed > 0)
            {
                Debug.Log("[DuckovItemAdder] Restored " + resumed + " game input actions.");
            }
        }

        private static bool IsPointerAction(string actionName)
        {
            switch (actionName)
            {
                case "Point":
                case "Click":
                case "MiddleClick":
                case "RightClick":
                case "ScrollWheel":
                case "MouseDelta":
                case "TrackedDevicePosition":
                case "TrackedDeviceOrientation":
                    return true;
                default:
                    return false;
            }
        }

        private bool PatchItemPrefabIcon(int typeId, Sprite icon)
        {
            if (typeId <= 0 || icon == null || _prefabIconPatches.ContainsKey(typeId))
            {
                return false;
            }

            Item prefab = null;
            try
            {
                prefab = ItemAssetsCollection.GetPrefab(typeId);
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[DuckovItemAdder] Could not read prefab for item id " + typeId + ": " + ex.Message);
            }

            if (prefab == null || !ItemAdderService.IsPlaceholderIcon(prefab.Icon))
            {
                return false;
            }

            _prefabIconPatches[typeId] = new PrefabIconPatch
            {
                Prefab = prefab,
                OriginalIcon = prefab.Icon
            };
            prefab.Icon = icon;
            return true;
        }

        private void RestorePrefabIcons()
        {
            foreach (PrefabIconPatch patch in _prefabIconPatches.Values)
            {
                if (patch.Prefab != null)
                {
                    patch.Prefab.Icon = patch.OriginalIcon;
                }
            }

            _prefabIconPatches.Clear();
        }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            Hide();
        }

        private static void SetTopLeft(RectTransform rectTransform, float x, float y, float width, float height)
        {
            rectTransform.anchorMin = new Vector2(0f, 1f);
            rectTransform.anchorMax = new Vector2(0f, 1f);
            rectTransform.pivot = new Vector2(0f, 1f);
            rectTransform.anchoredPosition = new Vector2(x, -y);
            rectTransform.sizeDelta = new Vector2(width, height);
        }

        private static void Stretch(RectTransform rectTransform, float left, float right, float top, float bottom)
        {
            rectTransform.anchorMin = Vector2.zero;
            rectTransform.anchorMax = Vector2.one;
            rectTransform.offsetMin = new Vector2(left, bottom);
            rectTransform.offsetMax = new Vector2(-right, -top);
        }

        private sealed class ItemButtonView
        {
            public GameObject Root;
            public Button Button;
            public Image Icon;
            public TextMeshProUGUI Name;
            public TextMeshProUGUI Id;
        }

        private sealed class CategoryButtonView
        {
            public GameObject Root;
            public Button Button;
            public Image Icon;
            public GameObject SelectedMarker;
        }

        private sealed class PrefabIconPatch
        {
            public Item Prefab;
            public Sprite OriginalIcon;
        }
    }
}
