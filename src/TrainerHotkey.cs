// Copyright (C) 2026 TsukimiYM | GPL-3.0-only with Host Application Linking Exception (see LICENSE and LICENSE-EXCEPTION.md)
using System;
using BepInEx.Configuration;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace WotsTrainer109A
{
    internal static class TrainerHotkey
    {
        private static ConfigEntry<string> togglePanelKey;
        private static KeyCode key = KeyCode.F8;
        private static bool ctrl, alt, shift;
        private static int suppressFrame = -1;

        internal static void BindConfig(ConfigFile config)
        {
            togglePanelKey = config.Bind("Hotkeys", "TogglePanelKey", "F8",
                "主面板开关，例如 F8、Ctrl+F8 或 Alt+M。无效设置恢复为 F8。");
            if (!TryParse(togglePanelKey.Value)) ResetToDefault();
        }

        private static bool IsKeyboardKey(KeyCode code)
        {
            return code > KeyCode.None && code < KeyCode.Mouse0 &&
                code != KeyCode.LeftControl && code != KeyCode.RightControl &&
                code != KeyCode.LeftAlt && code != KeyCode.RightAlt &&
                code != KeyCode.LeftShift && code != KeyCode.RightShift &&
                code != KeyCode.LeftCommand && code != KeyCode.RightCommand &&
                code != KeyCode.LeftWindows && code != KeyCode.RightWindows && code != KeyCode.AltGr &&
                Enum.IsDefined(typeof(KeyCode), code);
        }

        private static bool TryParse(string value)
        {
            if (String.IsNullOrEmpty(value)) return false;
            string[] parts = value.Split('+');
            bool control = false, alternate = false, shifted = false;
            for (int i = 0; i < parts.Length - 1; i++)
            {
                string part = parts[i].Trim();
                if (!control && part.Equals("Ctrl", StringComparison.OrdinalIgnoreCase)) control = true;
                else if (!alternate && part.Equals("Alt", StringComparison.OrdinalIgnoreCase)) alternate = true;
                else if (!shifted && part.Equals("Shift", StringComparison.OrdinalIgnoreCase)) shifted = true;
                else return false;
            }

            string main = parts[parts.Length - 1].Trim();
            // Only accept a named key, never a raw enum number or a comma-separated list.
            foreach (string name in Enum.GetNames(typeof(KeyCode)))
            {
                if (!name.Equals(main, StringComparison.OrdinalIgnoreCase)) continue;
                KeyCode code = (KeyCode)Enum.Parse(typeof(KeyCode), name);
                if (!IsKeyboardKey(code)) return false;
                key = code;
                ctrl = control;
                alt = alternate;
                shift = shifted;
                return true;
            }
            return false;
        }

        internal static string FormatDisplay()
        {
            return (ctrl ? "Ctrl+" : "") + (alt ? "Alt+" : "") + (shift ? "Shift+" : "") + key;
        }

        private static void Save(KeyCode code, bool control, bool alternate, bool shifted)
        {
            string previous = FormatDisplay();
            key = code;
            ctrl = control;
            alt = alternate;
            shift = shifted;
            ConfigFile config = togglePanelKey.ConfigFile;
            bool autoSave = config.SaveOnConfigSet;
            config.SaveOnConfigSet = false;
            try
            {
                togglePanelKey.Value = FormatDisplay();
                config.Save();
            }
            catch
            {
                TryParse(previous);
                togglePanelKey.Value = previous;
                throw;
            }
            finally { config.SaveOnConfigSet = autoSave; }
        }

        internal static void ResetToDefault()
        {
            TrainerInput.CapturingHotkey = false;
            Save(KeyCode.F8, false, false, false);
        }

        internal static bool HandleCaptureEvent(Event e, out string statusMessage)
        {
            statusMessage = String.Empty;
            if (!TrainerInput.CapturingHotkey || e == null || e.type != EventType.KeyDown) return false;
            KeyCode code = e.keyCode;
            if (!IsKeyboardKey(code)) return false;

            TrainerInput.CapturingHotkey = false;
            suppressFrame = Time.frameCount;
            if (code == KeyCode.Escape)
                statusMessage = TrainerLocale.T("settings.hotkey_cancelled");
            else
            {
                try
                {
                    Save(code, e.control, e.alt, e.shift);
                    statusMessage = TrainerLocale.F("settings.hotkey_set", FormatDisplay());
                }
                catch (Exception error)
                {
                    TrainerPlugin.Report(error);
                    statusMessage = TrainerLocale.T("settings.hotkey_save_failed");
                }
            }
            e.Use();
            return true;
        }

        internal static bool IsTriggeredThisFrame()
        {
            if (TrainerInput.CapturingHotkey || suppressFrame == Time.frameCount || !Input.GetKeyDown(key))
                return false;
            if (ctrl != (Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl)) ||
                alt != (Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt)) ||
                shift != (Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift)))
                return false;
            if (ctrl || alt || (key >= KeyCode.F1 && key <= KeyCode.F12)) return true;
            return !TrainerInput.TextFocused && !TrainerInput.PickerOpen && !IsVanillaInputFocused();
        }

        internal static bool IsVanillaInputFocused()
        {
            EventSystem system = EventSystem.current;
            GameObject selected = system == null ? null : system.currentSelectedGameObject;
            InputField field = selected == null ? null : selected.GetComponent<InputField>();
            return field != null && field.isActiveAndEnabled && field.isFocused;
        }
    }
}
