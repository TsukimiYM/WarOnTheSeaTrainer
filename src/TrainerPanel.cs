// Copyright (C) 2026 TsukimiYM | GPL-3.0-only with Host Application Linking Exception (see LICENSE and LICENSE-EXCEPTION.md)
using System;
using System.Collections.Generic;
using UnityEngine;

namespace WotsTrainer109A
{
    internal sealed class TrainerPanel
    {
        internal sealed class Choice
        {
            internal readonly string Value;
            internal readonly string Label;
            internal readonly string Hint;
            internal readonly string Search;

            internal Choice(string value, string label, string hint = "", string alias = "")
            {
                Value = value;
                Label = label;
                Hint = hint;
                Search = TrainerCatalog.NormalizeSearch(value + " " + label + " " + hint + " " + alias);
            }
        }

        private const int PickerId = 109035;
        private readonly List<Texture2D> textures = new List<Texture2D>();
        private Choice[] choices;
        private Action<string> onSelect;
        private string picked;
        private string pickerTitle;
        private string searchName;
        private string text = String.Empty;
        private bool focusSearch;
        private Vector2 scroll;
        private Rect overlay;
        private GUIStyle pane;
        private GUIStyle pickerRow;
        private GUIStyle selectedRow;
        private GUIStyle pickerName;
        private GUIStyle pickerHint;
        private GUIStyle close;
        private Font font;

        internal GUISkin Skin { get; private set; }
        internal GUIStyle Window { get; private set; }
        internal GUIStyle Toolbar { get; private set; }
        internal GUIStyle Dropdown { get; private set; }
        internal GUIStyle Primary { get; private set; }
        internal GUIStyle Muted { get; private set; }
        internal GUIStyle Heading { get; private set; }
        internal int Row { get; private set; }
        internal bool PickerOpen { get { return choices != null; } }

        internal TrainerPanel(GUISkin original, int size)
        {
            Row = size + 12;
            Skin = UnityEngine.Object.Instantiate(original);
            font = Font.CreateDynamicFontFromOSFont(new[] { "Microsoft YaHei", "Malgun Gothic", "Meiryo",
                "Yu Gothic UI", "Segoe UI", "Arial Unicode MS" }, size);
            if (font == null) font = Font.CreateDynamicFontFromOSFont("Microsoft YaHei", size);
            if (font != null) Skin.font = font;
            Texture2D window = Flat(27, 38, 52);
            Texture2D field = Flat(17, 27, 40);
            Texture2D button = Flat(44, 61, 79);
            Texture2D hover = Flat(57, 81, 103);
            Texture2D active = Flat(30, 95, 122);
            Texture2D main = Flat(22, 107, 108);
            Texture2D mainHover = Flat(24, 131, 131);
            Texture2D frame = Flat(91, 124, 150);
            Texture2D option = Flat(34, 49, 65);
            var ink = new Color32(234, 241, 248, 255);
            var soft = new Color32(175, 196, 211, 255);

            Window = new GUIStyle(Skin.window) { fontSize = size + 1, fontStyle = FontStyle.Bold, padding = new RectOffset(12, 12, 34, 12) };
            SetBackground(Window, window, window, window, ink);
            Skin.label = Label(Skin.label, size, ink, TextAnchor.MiddleLeft);
            Skin.toggle.fontSize = size;
            Skin.toggle.normal.textColor = ink;
            Skin.toggle.onNormal.textColor = ink;
            Skin.toggle.hover.textColor = ink;
            Skin.toggle.onHover.textColor = ink;
            Skin.toggle.fixedHeight = Row;
            Skin.button = new GUIStyle(Skin.button) { fontSize = size, fixedHeight = Row, clipping = TextClipping.Clip, padding = new RectOffset(9, 9, 0, 0) };
            SetBackground(Skin.button, button, hover, active, ink);
            Skin.textField = new GUIStyle(Skin.textField) { fontSize = size, fixedHeight = Row, alignment = TextAnchor.MiddleLeft, padding = new RectOffset(8, 8, 0, 0) };
            SetBackground(Skin.textField, field, field, field, ink);
            Toolbar = new GUIStyle(Skin.button) { fontStyle = FontStyle.Bold };
            Dropdown = new GUIStyle(Skin.button) { alignment = TextAnchor.MiddleLeft };
            Primary = new GUIStyle(Skin.button) { fontStyle = FontStyle.Bold };
            SetBackground(Primary, main, mainHover, main, ink);
            Muted = Label(Skin.label, size - 1, soft, TextAnchor.MiddleLeft);
            Heading = Label(Skin.label, size + 2, ink, TextAnchor.MiddleLeft);
            Heading.fontStyle = FontStyle.Bold;

            pane = new GUIStyle(Window) { padding = new RectOffset(), alignment = TextAnchor.UpperLeft };
            SetBackground(pane, frame, frame, frame, ink);
            pickerRow = new GUIStyle(Dropdown);
            SetBackground(pickerRow, option, hover, active, ink);
            selectedRow = new GUIStyle(pickerRow);
            SetBackground(selectedRow, active, active, active, ink);
            pickerName = Label(Skin.label, size, ink, TextAnchor.MiddleLeft);
            pickerName.clipping = TextClipping.Clip;
            pickerHint = Label(Skin.label, size - 2, soft, TextAnchor.MiddleRight);
            pickerHint.clipping = TextClipping.Clip;
            close = new GUIStyle(Skin.button) { alignment = TextAnchor.MiddleCenter };
        }

        private Texture2D Flat(byte red, byte green, byte blue)
        {
            var texture = new Texture2D(1, 1, TextureFormat.RGBA32, false);
            texture.SetPixel(0, 0, new Color32(red, green, blue, 255));
            texture.Apply();
            textures.Add(texture);
            return texture;
        }

        private GUIStyle Label(GUIStyle original, int size, Color ink, TextAnchor alignment)
        {
            var style = new GUIStyle(original) { fontSize = size, alignment = alignment };
            style.normal.textColor = ink;
            return style;
        }

        private static void SetBackground(GUIStyle style, Texture2D normal, Texture2D hover, Texture2D active, Color ink)
        {
            style.border = new RectOffset();
            style.normal.background = normal;
            style.hover.background = hover;
            style.active.background = active;
            style.focused.background = normal;
            style.onNormal.background = active;
            style.onHover.background = active;
            style.onActive.background = active;
            style.onFocused.background = active;
            style.normal.textColor = style.hover.textColor = style.active.textColor = style.focused.textColor = ink;
            style.onNormal.textColor = style.onHover.textColor = style.onActive.textColor = style.onFocused.textColor = ink;
        }

        internal void Select(string label, string title, List<Choice> options, string current, Action<string> select, string search = null)
        {
            Rect anchor = GUILayoutUtility.GetRect(0, Row, GUILayout.ExpandWidth(true));
            if (!GUI.Button(anchor, label + "  ▾", Dropdown)) return;
            Vector2 position = GUIUtility.GUIToScreenPoint(new Vector2(anchor.x, anchor.yMax));
            float width = Mathf.Min(Screen.width - 16, Mathf.Max(search == "PlaneSearchInput" ? 480 : 265, anchor.width));
            float rows = Mathf.Min(8, Mathf.Max(search == "PlaneSearchInput" ? 6 : 1, options.Count)) * (Row + 2);
            float height = Mathf.Min(Screen.height - 16, rows + Row + 15 + (search == null ? 0 : Row + 7));
            float y = position.y + 4;
            if (y + height > Screen.height - 8) y = position.y - anchor.height - height - 4;
            overlay = new Rect(Mathf.Clamp(position.x, 8, Screen.width - width - 8), Mathf.Clamp(y, 8, Screen.height - height - 8), width, height);
            pickerTitle = title;
            choices = options.ToArray();
            onSelect = select;
            picked = current;
            searchName = search;
            text = String.Empty;
            scroll = Vector2.zero;
            focusSearch = search != null;
            TrainerInput.PickerOpen = true;
        }

        internal void DismissOnOutsideEvent()
        {
            if (!PickerOpen) return;
            Event current = Event.current;
            if ((current.type == EventType.MouseDown && !overlay.Contains(current.mousePosition)) ||
                (current.type == EventType.KeyDown && current.keyCode == KeyCode.Escape))
            {
                Close();
                GUI.FocusControl(null);
                current.Use();
            }
        }

        internal void DrawPicker()
        {
            if (!PickerOpen) return;
            overlay = GUI.ModalWindow(PickerId, overlay, DrawOptions, String.Empty, pane);
        }

        private void DrawOptions(int id)
        {
            Choice[] options = choices;
            if (options == null) return;
            float width = overlay.width;
            GUI.Box(new Rect(1, 1, width - 2, overlay.height - 2), GUIContent.none, Window);
            GUI.Label(new Rect(10, 5, width - Row - 23, Row), pickerTitle, Heading);
            if (GUI.Button(new Rect(width - Row - 6, 5, Row, Row), "×", close)) { Close(); GUI.FocusControl(null); return; }
            int top = Row + 9;
            if (searchName != null)
            {
                GUI.SetNextControlName(searchName);
                string updated = GUI.TextField(new Rect(9, top, width - Row - 23, Row), text, 75);
                if (focusSearch && Event.current.type == EventType.Repaint)
                {
                    GUI.FocusControl(searchName);
                    focusSearch = false;
                }
                if (GUI.Button(new Rect(width - Row - 8, top, Row, Row), "×", close))
                {
                    updated = String.Empty;
                    focusSearch = true;
                }
                if (text != updated) { text = updated; scroll = Vector2.zero; }
                if (updated.Length == 0 && Event.current.type == EventType.Repaint)
                    GUI.Label(new Rect(20, top, width - Row - 37, Row), searchName == "PlaneSearchInput" ? TrainerLocale.T("picker.search_plane") : TrainerLocale.T("picker.search_generic"), Muted);
                top += Row + 6;
            }

            string[] words = Tokens(text);
            var matches = new List<Choice>();
            foreach (Choice choice in options)
                if (Array.TrueForAll(words, delegate(string word) { return choice.Search.IndexOf(word, StringComparison.Ordinal) >= 0; })) matches.Add(choice);
            float rowWidth = width - 36;
            float viewHeight = overlay.height - top - 7;
            scroll = GUI.BeginScrollView(new Rect(8, top, width - 16, viewHeight), scroll,
                new Rect(0, 0, rowWidth, Mathf.Max(viewHeight, matches.Count * (Row + 2))), false, false);
            Choice chosen = null;
            if (matches.Count == 0) GUI.Label(new Rect(5, 0, rowWidth - 10, Row), TrainerLocale.T("picker.no_match"), Muted);
            int first = Mathf.Clamp(Mathf.FloorToInt(scroll.y / (Row + 2)), 0, matches.Count);
            int end = Mathf.Min(matches.Count, first + Mathf.CeilToInt(viewHeight / (Row + 2)) + 1);
            for (int i = first; i < end; i++)
            {
                Choice choice = matches[i];
                float y = i * (Row + 2);
                if (GUI.Button(new Rect(0, y, rowWidth, Row), GUIContent.none, choice.Value == picked ? selectedRow : pickerRow)) chosen = choice;
                float hintWidth = choice.Hint.Length == 0 ? 0 : Mathf.Min(rowWidth * 0.41f, pickerHint.CalcSize(new GUIContent(choice.Hint)).x + 8);
                GUI.Label(new Rect(8, y, rowWidth - hintWidth - 16, Row), choice.Label, pickerName);
                if (hintWidth > 0) GUI.Label(new Rect(rowWidth - hintWidth - 7, y, hintWidth, Row), choice.Hint, pickerHint);
            }
            GUI.EndScrollView();
            if (chosen != null)
            {
                Action<string> apply = onSelect;
                Close();
                GUI.FocusControl(null);
                apply(chosen.Value);
            }
            Event current = Event.current;
            if (current.isKey || current.type == EventType.ScrollWheel) current.Use();
        }

        internal static string[] Tokens(string value)
        {
            var tokens = new List<string>();
            foreach (string part in value.Split(new[] { ' ', '\t', '\u3000' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string normalized = TrainerCatalog.NormalizeSearch(part);
                if (normalized.Length != 0) tokens.Add(normalized);
            }
            return tokens.ToArray();
        }

        internal void Close()
        {
            if (!PickerOpen) return;
            choices = null;
            onSelect = null;
            TrainerInput.PickerOpen = false;
            TrainerInput.TextFocused = false;
        }

        internal void Destroy()
        {
            foreach (Texture2D texture in textures) UnityEngine.Object.Destroy(texture);
            if (font != null) UnityEngine.Object.Destroy(font);
            UnityEngine.Object.Destroy(Skin);
        }
    }
}
