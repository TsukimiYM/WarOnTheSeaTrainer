// Copyright (C) 2026 TsukimiYM | GPL-3.0-only with Host Application Linking Exception (see LICENSE and LICENSE-EXCEPTION.md)
using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace WotsTrainer109A
{
    // Button.onClick follows pointer-up. Only a fresh left release can open the menu.
    internal sealed class NationPointer : MonoBehaviour, IPointerDownHandler, IPointerUpHandler, IPointerExitHandler
    {
        private bool pressed;
        private int released = -1;

        public void OnPointerDown(PointerEventData e)
        {
            pressed = e.button == PointerEventData.InputButton.Left;
            released = -1;
        }

        public void OnPointerUp(PointerEventData e)
        {
            if (pressed && e.button == PointerEventData.InputButton.Left && e.eligibleForClick)
                released = Time.frameCount;
            pressed = false;
        }

        public void OnPointerExit(PointerEventData e) { Cancel(); }
        private void OnDisable() { Cancel(); }
        private void Cancel() { pressed = false; released = -1; }

        internal bool Consume()
        {
            bool click = released == Time.frameCount;
            Cancel();
            return click;
        }
    }

    internal sealed class UnitReferenceEnhancer : MonoBehaviour
    {
        private const float RowHeight = 28f;
        private static readonly Color Navy = new Color32(13, 30, 46, 250);
        private static readonly Color Gold = new Color32(157, 131, 77, 240);
        private static readonly Color Highlight = new Color32(66, 91, 108, 255);
        private static readonly FieldInfo DropdownValue = AccessTools.Field(typeof(Dropdown), "m_Value");
        private static UnitReferenceEnhancer active;

        private UnitReference ui;
        private NationPointer pointer;
        private Font font;
        private RectTransform bar, panel, canvas, popup, content;
        private InputField input;
        private Text placeholder, empty;
        private ScrollRect scroll;
        private readonly Dictionary<int, Sprite> imported = new Dictionary<int, Sprite>();
        private readonly List<Option> rows = new List<Option>();
        private UnitSearchMatcher matcher;
        private List<SearchHit> hits;
        private bool nations, sea, editing;
        private bool composing;
        private int selected;
        private string language;

        internal static void Install(Harmony harmony)
        {
            var reference = typeof(UnitReference);
            harmony.Patch(AccessTools.Method(reference, "DisplayUnitReference", new[] { typeof(string), typeof(UnitType) }),
                postfix: Hook(nameof(Attach)));
            harmony.Patch(AccessTools.Method(reference, "PopulateUnitReferencePulldowns", Type.EmptyTypes),
                postfix: Hook(nameof(Populated)));
            harmony.Patch(AccessTools.Method(reference, "SwitchUnitType", Type.EmptyTypes),
                postfix: Hook(nameof(Switched)));
            harmony.Patch(AccessTools.Method(reference, "SwitchUnitReferenceTransform", new[] { typeof(Transform), typeof(bool) }),
                postfix: Hook(nameof(Moved)));
            harmony.Patch(AccessTools.Method(reference, "SetNationFilter", Type.EmptyTypes),
                prefix: Hook(nameof(BeforeNation)));
            harmony.Patch(AccessTools.Method(typeof(EngagementManager), "ClearEngagementScene", Type.EmptyTypes),
                postfix: Hook(nameof(ResetScene)));
            harmony.Patch(AccessTools.Method(typeof(CampaignInterface), "QuitCampaign", Type.EmptyTypes),
                postfix: Hook(nameof(Dispose)));
            foreach (string name in new[] { "ZoomMap", "OnMapDrag", "Update" })
                harmony.Patch(AccessTools.Method(typeof(Map), name, name == "ZoomMap" ? new[] { typeof(bool) } : Type.EmptyTypes),
                    prefix: Hook(nameof(AllowWorldInput)));
            harmony.Patch(AccessTools.Method(typeof(InputManager), "Update", Type.EmptyTypes),
                prefix: Hook(nameof(AllowWorldInput)));
        }

        private static HarmonyMethod Hook(string name) { return new HarmonyMethod(typeof(UnitReferenceEnhancer), name); }
        private static bool AllowWorldInput() { return !TrainerInput.SearchInputFocused; }

        private static void Attach(UnitReference __instance)
        {
            if (active != null && active.ui == __instance && active.panel != null && active.pointer != null &&
                active.panel.gameObject == __instance.unitReferencePanel) return;
            Dispose();
            if (__instance.unitReferencePanel == null || __instance.nationFilter == null ||
                __instance.topTexts == null || __instance.topTexts.Length == 0 || __instance.topTexts[0] == null) return;
            var parent = __instance.unitReferencePanel.transform as RectTransform;
            if (parent == null || __instance.topTexts[0].font == null) return;
            var root = Box("Trainer_UnitSearch", parent, new Vector2(280, 28));
            active = root.gameObject.AddComponent<UnitReferenceEnhancer>();
            active.ui = __instance;
            active.panel = parent;
            active.bar = root;
            active.font = __instance.topTexts[0].font;
            active.pointer = __instance.nationFilter.gameObject.AddComponent<NationPointer>();
            active.BuildInput();
        }

        private static void Populated(UnitReference __instance)
        {
            Attach(__instance);
            if (active == null) return;
            active.matcher = null;
            if (active.popup != null) active.Close(false);
        }

        private static void Moved(UnitReference __instance)
        {
            Attach(__instance);
            if (active != null) active.Close(true);
        }

        private static void Switched(UnitReference __instance)
        {
            Moved(__instance);
            if (active == null) return;
            // The host builds the country list before updating currentUnitType.
            var type = active.SeaMode ? UnitType.Sea : UnitType.Air;
            bool stale = __instance.currentUnitType != type;
            int country = active.CountryIndex;
            __instance.currentUnitType = type;
            __instance.nationFilterIndex = 0;
            Silent(__instance.subtypeFilter, 0);
            __instance.PopulateUnitReferencePulldowns();
            active.ChooseNation(country, !stale);
        }

        private static bool BeforeNation(UnitReference __instance)
        {
            Attach(__instance);
            if (active == null) return true;
            bool click = active.pointer.Consume();
            bool wasOpen = active.nations;
            active.Close(false);
            if (!click || !active.isActiveAndEnabled) return true;
            if (!wasOpen) active.ShowNations();
            return false;
        }

        private bool SeaMode
        {
            get
            {
                return ui.unitTypes[0].gameObject.activeSelf ||
                    (!ui.unitTypes[1].gameObject.activeSelf && ui.currentUnitType == UnitType.Sea);
            }
        }
        private List<string> Filtered { get { return SeaMode ? ui.seaPrefabsFiltered : ui.airPrefabsFiltered; } }

        private int CountryIndex
        {
            get
            {
                int i = ui.nationFilterIndex - 1;
                return i >= 0 && i < ui.countriesPresent.Count ? ui.countriesPresent[i] : -1;
            }
        }

        private Sprite Flag(int index)
        {
            Sprite sprite;
            if (imported.TryGetValue(index, out sprite) && sprite != null) return sprite;
            if (AssetLoader.instance != null && ui.flagPaths != null && index >= -1 && index + 1 < ui.flagPaths.Length)
            {
                string path = ui.flagPaths[index + 1];
                if (!String.IsNullOrEmpty(path))
                {
                    try { sprite = AssetLoader.instance.ImportSprite(path, false, false); }
                    catch (Exception) { sprite = null; }
                    if (sprite != null) return imported[index] = sprite;
                }
            }
            return LibraryFlag(index);
        }

        private static Sprite LibraryFlag(int index)
        {
            var flags = Library.instance != null ? Library.instance.flagSprites : null;
            return flags != null && index >= 0 && index < flags.Length ? flags[index] : null;
        }

        private void SetCountry(int index)
        {
            ui.nationFilterIndex = index < 0 ? 0 : ui.countriesPresent.IndexOf(index) + 1;
            ui.nationFilter.image.sprite = Flag(CountryIndex);
        }

        private static void Silent(Dropdown dropdown, int index)
        {
            DropdownValue.SetValue(dropdown, index);
            dropdown.RefreshShownValue();
        }

        private void ChooseNation(int index, bool keepCurrent = false)
        {
            Close(false);
            SetCountry(index);
            Silent(ui.subtypeFilter, 0);
            ui.PopulateUnitReferencePulldowns();
            if (Filtered.Count == 0) return;
            string prefab = keepCurrent && Filtered.Contains(ui.currentPrefab) ? ui.currentPrefab : Filtered[0];
            Display(prefab, -1);
        }

        private void Display(string prefab, int instance)
        {
            var dropdown = ui.unitTypes[SeaMode ? 0 : 1];
            int index = Filtered.IndexOf(prefab);
            if (index < 0 || index >= dropdown.options.Count) return;
            Silent(dropdown, index);
            var museum = MuseumInterface.instance;
            var db = EngagementManager.instance;
            bool changeModel = museum != null && museum.isActiveAndEnabled && ui.currentPrefab != prefab &&
                (SkirmishManager.instance == null || !SkirmishManager.instance.gameObject.activeSelf) &&
                db != null && dropdown.captionText != null &&
                (SeaMode ? db.unitSeaDisplayNameList : db.unitAirDisplayNameList)?.Contains(dropdown.captionText.text) == true;
            if (changeModel)
            {
                try
                {
                    if (SeaMode) museum.ChangeToSeaUnit();
                    else museum.ChangeToAirUnit();
                }
                catch (NullReferenceException) when (SkirmishManager.instance == null)
                {
                    // Both native model switches read the skirmish singleton on entry.
                    changeModel = false;
                }
            }
            if (!changeModel) ui.DisplayUnitReference(prefab, SeaMode ? UnitType.Sea : UnitType.Air);
            // Display repopulates both lists, even when it bails out on the same prefab.
            index = Filtered.IndexOf(prefab);
            if (index < 0 || index >= dropdown.options.Count || ui.currentPrefab != prefab) return;
            ui.referenceIndex = index;
            Silent(dropdown, index);
            var names = ui.namesInClassDropdown;
            if (!SeaMode || instance < 0 || names == null ||
                instance >= names.options.Count || ui.unitData == null || ui.unitData.namesInClass == null ||
                instance >= ui.unitData.namesInClass.Count) return;
            names.value = instance;
            names.RefreshShownValue();
            if (names.gameObject.activeInHierarchy)
                ui.topTexts[0].text = ui.unitData.namesInClass[instance].ToUpper();
        }

        private void ChooseHit(int row)
        {
            if (hits == null || row < 0 || row >= hits.Count || sea != SeaMode) return;
            SearchHit hit = hits[row];
            Close(false);
            if (!Filtered.Contains(hit.PrefabId))
            {
                var db = EngagementManager.instance;
                UnitData data;
                if (db == null || !db.unitDataDictionary.TryGetValue(hit.PrefabId, out data) || data == null) return;
                int wanted = FilterDesignation();
                if (CountryIndex != hit.NationIndex) SetCountry(-1);
                if (wanted != LanguageManager.instance.GetUnitDesignationIndex(data.unitDesignation)) wanted = -1;
                Silent(ui.subtypeFilter, 0);
                ui.PopulateUnitReferencePulldowns();
                // Designation indices can move when a country filter is cleared.
                if (wanted >= 0 && ui.designationsPresent.Contains(wanted))
                {
                    Silent(ui.subtypeFilter, ui.designationsPresent.IndexOf(wanted) + 1);
                    ui.PopulateUnitReferencePulldowns();
                }
            }
            Display(hit.PrefabId, hit.MatchedInstanceIndex);
        }

        private int FilterDesignation()
        {
            int i = ui.subtypeFilter.value - 1;
            return SeaMode && i >= 0 && i < ui.designationsPresent.Count ? ui.designationsPresent[i] : -1;
        }

        private static string Abbreviation(int index)
        {
            var list = LanguageManager.instance.unitTypeDisplayAbbreviations;
            return index >= 0 && index < list.Count ? list[index] : null;
        }

        private UnitSearchMatcher Index()
        {
            var result = new UnitSearchMatcher();
            var db = EngagementManager.instance;
            if (db == null) return result;
            var order = SeaMode ? PortShips.ActiveSeaOrder(db) : db.unitAirOrderList;
            if (order == null) return result;
            var lang = LanguageManager.instance;
            foreach (string id in order)
            {
                UnitData data;
                if (String.IsNullOrEmpty(id) || !db.unitDataDictionary.TryGetValue(id, out data) || data == null) continue;
                int type = lang.GetUnitDesignationIndex(data.unitDesignation);
                result.Add(new SearchCandidate { PrefabId = id, ClassName = data.unitName,
                    ShipNames = SeaMode ? data.namesInClass : null, NationIndex = data.nationIndex,
                    DesignationAbbr = Abbreviation(type) ?? data.unitDesignation,
                    DesignationName = type >= 0 ? lang.GetUnitDesignationName(data) : data.unitDesignation });
            }
            return result;
        }

        private static RectTransform Box(string name, Transform parent, Vector2 size)
        {
            var rect = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
            rect.SetParent(parent, false);
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0f, 1f);
            rect.sizeDelta = size;
            rect.anchoredPosition = Vector2.zero;
            return rect;
        }

        private static Image Background(RectTransform rect, Color color, bool border = false)
        {
            var image = rect.gameObject.AddComponent<Image>();
            image.color = color;
            if (border)
            {
                var edge = rect.gameObject.AddComponent<Outline>();
                edge.effectColor = Gold;
                edge.effectDistance = new Vector2(1f, -1f);
            }
            return image;
        }

        private Text Label(RectTransform parent, string value, float left, float right)
        {
            var rect = Box("Label", parent, Vector2.zero);
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = new Vector2(left, 0f);
            rect.offsetMax = new Vector2(-right, 0f);
            var text = rect.gameObject.AddComponent<Text>();
            text.font = font;
            text.fontSize = 14;
            text.alignment = TextAnchor.MiddleLeft;
            text.horizontalOverflow = HorizontalWrapMode.Wrap;
            text.resizeTextForBestFit = true;
            text.resizeTextMinSize = 10;
            text.resizeTextMaxSize = 14;
            text.supportRichText = false;
            text.raycastTarget = false;
            text.text = value;
            return text;
        }

        private static Button Clickable(Image image)
        {
            var button = image.gameObject.AddComponent<Button>();
            button.targetGraphic = image;
            button.navigation = new Navigation { mode = Navigation.Mode.None };
            return button;
        }

        private void BuildInput()
        {
            sea = SeaMode;
            language = TrainerLocale.CurrentCode;
            Background(bar, Navy, true);
            var field = Box("Search", bar, new Vector2(252, 28));
            var surface = Background(field, Navy);
            field.gameObject.AddComponent<RectMask2D>();
            placeholder = Label(field, TrainerLocale.T("unitref.placeholder"), 7, 3);
            placeholder.color = new Color32(174, 190, 205, 255);
            var text = Label(field, "", 7, 3);
            text.resizeTextForBestFit = false;
            text.horizontalOverflow = HorizontalWrapMode.Overflow;
            input = field.gameObject.AddComponent<InputField>();
            input.targetGraphic = surface;
            input.textComponent = text;
            input.placeholder = placeholder;
            input.characterLimit = 80;
            input.lineType = InputField.LineType.SingleLine;
            input.navigation = new Navigation { mode = Navigation.Mode.None };
            input.onValueChanged.AddListener(Search);
            var clear = Box("Clear", bar, new Vector2(28, 28));
            clear.anchoredPosition = new Vector2(252, 0);
            Clickable(Background(clear, Navy)).onClick.AddListener(delegate
            {
                Close(true);
                input.ActivateInputField();
            });
            var x = Label(clear, "×", 0, 0);
            x.alignment = TextAnchor.MiddleCenter;
            x.color = new Color32(233, 202, 141, 255);
            Layout();
        }

        private void Layout()
        {
            var owner = panel.GetComponentInParent<Canvas>();
            if (owner == null) return;
            canvas = owner.rootCanvas.transform as RectTransform;
            if (canvas == null) return;
            var bounds = canvas.rect;
            Vector3 min = panel.InverseTransformPoint(canvas.TransformPoint(bounds.min));
            Vector3 max = panel.InverseTransformPoint(canvas.TransformPoint(bounds.max));
            float x = panel.rect.xMax - bar.rect.width;
            float y = panel.rect.yMax + bar.rect.height + 2;
            if (y > max.y - 2)
            {
                if (panel.rect.xMax + bar.rect.width + 4 <= max.x)
                {
                    x = panel.rect.xMax + 2;
                    y = panel.rect.yMax;
                }
                else if (panel.rect.xMin - bar.rect.width - 4 >= min.x)
                {
                    x = panel.rect.xMin - bar.rect.width - 2;
                    y = panel.rect.yMax;
                }
                else if (panel.rect.yMin - bar.rect.height > min.y + 40) y = panel.rect.yMin - 2;
            }
            bar.localPosition = new Vector3(Mathf.Clamp(x, min.x + 2, max.x - bar.rect.width - 2),
                Mathf.Clamp(y, min.y + bar.rect.height + 2, max.y - 2), 0);
            if (popup != null) PlacePopup();
        }

        private void PlacePopup()
        {
            var anchor = nations ? (RectTransform)ui.nationFilter.transform : bar;
            Vector3 upper = canvas.InverseTransformPoint(anchor.TransformPoint(new Vector2(anchor.rect.xMax, anchor.rect.yMax)));
            Vector3 lower = canvas.InverseTransformPoint(anchor.TransformPoint(anchor.rect.min));
            Rect bounds = canvas.rect;
            float above = bounds.yMax - upper.y - 5;
            float below = lower.y - bounds.yMin - 5;
            float height = Mathf.Min(content.rect.height, RowHeight * 8);
            bool up = above >= height || (below < height && above > below);
            height = Mathf.Clamp(height, 1f, Mathf.Max(1f, up ? above : below));
            float width = Mathf.Min(nations ? 216f : 398f, bounds.width - 4);
            popup.sizeDelta = new Vector2(width, height);
            float x = nations ? lower.x : upper.x - width;
            popup.localPosition = new Vector3(Mathf.Clamp(x, bounds.xMin + 2, bounds.xMax - width - 2),
                up ? upper.y + 3 + height : lower.y - 3, 0);
        }

        private void Open(bool countries, int count)
        {
            HidePopup();
            nations = countries;
            TrainerInput.SearchInputFocused = true;
            popup = Box(countries ? "Trainer_NationPopup" : "Trainer_UnitSearchPopup", canvas, Vector2.zero);
            Background(popup, Navy, true);
            popup.gameObject.AddComponent<RectMask2D>();
            scroll = popup.gameObject.AddComponent<ScrollRect>();
            content = Box("Content", popup, new Vector2(0, RowHeight * count));
            content.anchorMax = Vector2.one;
            scroll.viewport = popup;
            scroll.content = content;
            scroll.horizontal = false;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = RowHeight;
            PlacePopup();
        }

        private sealed class Option
        {
            internal Image Background, Icon;
            internal Text Label, Id;
        }

        private void AddRow(int index, int country, string title, string prefab = null)
        {
            // Reuse the search rows while typing. Click handlers resolve the current hit by index.
            if (index == rows.Count)
            {
                var row = Box("Option", content, new Vector2(0, RowHeight));
                row.anchorMax = Vector2.one;
                row.anchoredPosition = new Vector2(0, -RowHeight * index);
                var option = new Option { Background = Background(row, Navy) };
                rows.Add(option);
                Clickable(option.Background).onClick.AddListener(delegate
                {
                    if (nations) ChooseNation(country);
                    else ChooseHit(index);
                });
                var icon = Box("Flag", row, new Vector2(26, 17));
                icon.anchoredPosition = new Vector2(7, -5);
                option.Icon = Background(icon, Color.white);
                option.Icon.preserveAspect = true;
                option.Icon.raycastTarget = false;
                option.Label = Label(row, "", 40, nations ? 6 : 125);
                if (!nations)
                {
                    option.Id = Label(row, "", 0, 7);
                    option.Id.rectTransform.anchorMin = new Vector2(1, 0);
                    option.Id.rectTransform.offsetMin = new Vector2(-122, 0);
                    option.Id.alignment = TextAnchor.MiddleRight;
                    option.Id.color = new Color32(164, 184, 201, 255);
                }
            }
            var current = rows[index];
            current.Icon.sprite = Flag(country);
            current.Icon.enabled = current.Icon.sprite != null;
            current.Label.text = title;
            if (!nations) current.Id.text = "[" + prefab + "]";
        }

        private void HighlightRow(int index)
        {
            int count = nations ? rows.Count : hits != null ? hits.Count : 0;
            if (count == 0) return;
            selected = Mathf.Clamp(index, 0, count - 1);
            for (int i = 0; i < count; i++) rows[i].Background.color = i == selected ? Highlight : Navy;
            scroll.StopMovement();
            float top = selected * RowHeight;
            float offset = Mathf.Clamp(content.anchoredPosition.y, top + RowHeight - popup.rect.height, top);
            content.anchoredPosition = new Vector2(0, offset);
        }

        private void ShowNations()
        {
            Layout();
            if (canvas == null) return;
            var events = EventSystem.current;
            if (events != null && events.currentSelectedGameObject == ui.nationFilter.gameObject)
                events.SetSelectedGameObject(null);
            Open(true, ui.countriesPresent.Count + 1);
            AddRow(0, -1, TrainerLocale.T("unitref.all"));
            for (int i = 0; i < ui.countriesPresent.Count; i++)
            {
                int country = ui.countriesPresent[i];
                AddRow(i + 1, country, TrainerLocale.T("unitref." + (Country)country));
            }
            HighlightRow(ui.nationFilterIndex);
        }

        private void Search(string query)
        {
            if (!isActiveAndEnabled || String.IsNullOrEmpty(query) || query.Trim().Length == 0)
            {
                HidePopup();
                return;
            }
            Layout();
            if (canvas == null || LanguageManager.instance == null) return;
            if (matcher == null) matcher = Index();
            var results = matcher.Search(query, CountryIndex, Abbreviation(FilterDesignation()));
            int count = Math.Max(1, results.Count);
            if (popup == null || nations)
            {
                Open(false, count);
                empty = Label(content, TrainerLocale.T("unitref.empty"), 10, 10);
            }
            else
            {
                content.sizeDelta = new Vector2(0, RowHeight * count);
                content.anchoredPosition = Vector2.zero;
                scroll.StopMovement();
                PlacePopup();
            }
            hits = results;
            empty.enabled = hits.Count == 0;
            for (int i = 0; i < rows.Count; i++) rows[i].Background.gameObject.SetActive(i < hits.Count);
            for (int i = 0; i < hits.Count; i++)
            {
                var hit = hits[i];
                string title = hit.ClassName + " (" + hit.DesignationAbbr + ")";
                if (hit.MatchedInstanceIndex >= 0) title += " · " + hit.MatchedShipName;
                AddRow(i, hit.NationIndex, title, hit.PrefabId);
            }
            HighlightRow(0);
        }

        private bool ContainsMouse(RectTransform rect)
        {
            if (rect == null || canvas == null) return false;
            Canvas root = canvas.GetComponent<Canvas>();
            return RectTransformUtility.RectangleContainsScreenPoint(rect, Input.mousePosition,
                root.renderMode == RenderMode.ScreenSpaceOverlay ? null : root.worldCamera);
        }

        private void LateUpdate()
        {
            if (ui == null || panel == null || pointer == null) { Dispose(); return; }
            if (sea != SeaMode || language != TrainerLocale.CurrentCode)
            {
                Close(true);
                sea = SeaMode;
                language = TrainerLocale.CurrentCode;
                placeholder.text = TrainerLocale.T("unitref.placeholder");
            }
            Layout();
            if (input.isFocused && nations) HidePopup();
            if (input.isFocused && !editing)
            {
                editing = true;
                if (popup == null) Search(input.text);
            }
            if (!editing && popup == null) return;
            TrainerInput.SearchInputFocused = true;
            if (Input.GetKeyDown(KeyCode.Escape))
            {
                TrainerInput.SuppressCancelFrame = Time.frameCount;
                Close(false);
                return;
            }
            if ((Input.GetMouseButtonDown(0) || Input.GetMouseButtonDown(1)) &&
                !ContainsMouse(popup) && !(nations ? ContainsMouse((RectTransform)ui.nationFilter.transform) : ContainsMouse(bar)))
            {
                Close(false);
                return;
            }
            if (!String.IsNullOrEmpty(Input.compositionString)) { composing = true; return; }
            if (composing) { composing = false; return; }
            if (Input.GetKeyDown(KeyCode.UpArrow)) HighlightRow(selected - 1);
            if (Input.GetKeyDown(KeyCode.DownArrow)) HighlightRow(selected + 1);
            if (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter))
            {
                if (nations) ChooseNation(selected == 0 ? -1 : ui.countriesPresent[selected - 1]);
                else if (hits != null && hits.Count > 0) ChooseHit(selected);
                else Close(false);
            }
            else if (popup == null && !input.isFocused) Close(false);
        }

        private void HidePopup()
        {
            if (popup != null)
            {
                popup.gameObject.SetActive(false);
                Object.Destroy(popup.gameObject);
            }
            nations = false;
            popup = content = null;
            scroll = null;
            empty = null;
            rows.Clear();
            hits = null;
        }

        private void Close(bool clear)
        {
            if (input != null)
            {
                input.DeactivateInputField();
                var events = EventSystem.current;
                if (events != null && !events.alreadySelecting && events.currentSelectedGameObject == input.gameObject)
                    events.SetSelectedGameObject(null);
                if (clear) input.text = "";
            }
            HidePopup();
            editing = false;
            composing = false;
            if (clear) matcher = null;
            if (this == active) TrainerInput.SearchInputFocused = false;
        }

        private void OnDisable() { Close(true); }

        private void Release()
        {
            Close(true);
            if (pointer != null) Object.Destroy(pointer);
            if (ui != null && ui.nationFilter != null && ui.nationFilter.image != null &&
                imported.ContainsValue(ui.nationFilter.image.sprite))
            {
                int country = CountryIndex;
                Sprite replacement = LibraryFlag(country);
                if (country < 0 && AssetLoader.instance != null && ui.flagPaths != null &&
                    ui.flagPaths.Length > 0 && !String.IsNullOrEmpty(ui.flagPaths[0]))
                {
                    try { replacement = AssetLoader.instance.ImportSprite(ui.flagPaths[0], false, false); }
                    catch (Exception) { replacement = LibraryFlag(country); }
                }
                ui.nationFilter.image.sprite = replacement;
            }
            // Only sprites created by ImportSprite are ours. Library icons are shared.
            foreach (var sprite in imported.Values)
            {
                if (sprite == null) continue;
                Object.Destroy(sprite.texture);
                Object.Destroy(sprite);
            }
            imported.Clear();
        }

        private void OnDestroy()
        {
            if (active != this) return;
            Release();
            active = null;
        }

        private static void ResetScene()
        {
            // Close(true) invalidates the index but keeps the shared panel and pointer alive.
            if (active != null) active.Close(true);
            TrainerInput.SearchInputFocused = false;
        }

        internal static void Dispose()
        {
            if (active != null)
            {
                active.Release();
                active.gameObject.SetActive(false);
                Object.Destroy(active.gameObject);
            }
            active = null;
            TrainerInput.SearchInputFocused = false;
        }
    }
}
