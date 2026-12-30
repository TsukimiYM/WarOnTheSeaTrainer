// Copyright (C) 2026 TsukimiYM | GPL-3.0-only with Host Application Linking Exception (see LICENSE and LICENSE-EXCEPTION.md)
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;
using WorldMapStrategyKit;

namespace WotsTrainer109A
{
    internal static class TrainerInput
    {
        internal static bool Visible;
        internal static bool SearchInputFocused;
        internal static int SuppressCancelFrame = -1;
        internal static bool TextFocused;
        internal static bool PickerOpen;
        internal static bool CapturingHotkey;
        internal static Rect MainWindow;
        internal static bool SuppressKeys { get { return SearchInputFocused || (Visible && (TextFocused || PickerOpen || CapturingHotkey)); } }

        internal static void Install(Harmony harmony)
        {
            var prefix = new HarmonyMethod(typeof(TrainerInput), "AllowShortcut");
            harmony.Patch(AccessTools.Method(typeof(InputManager), "GetButtonDown", new[] { typeof(string), typeof(float), typeof(bool) }), prefix: prefix);
            harmony.Patch(AccessTools.Method(typeof(InputManager), "GetButtonHeld", new[] { typeof(string) }), prefix: prefix);
            var transpiler = new HarmonyMethod(typeof(TrainerInput), "GuardPolling");
            harmony.Patch(AccessTools.Method(typeof(WMSK), "PerformUserInteraction"), transpiler: transpiler);
            harmony.Patch(AccessTools.Method(typeof(ThirdPersonCamera), "Update"), transpiler: transpiler);
            harmony.Patch(AccessTools.Method(typeof(ZoomedCamera), "Update"), transpiler: transpiler);
            harmony.Patch(AccessTools.Method(typeof(MenuSystem), "Update"), transpiler: transpiler);
            harmony.Patch(AccessTools.Method(typeof(CombatInterface), "Update"), transpiler: transpiler);
        }

        private static bool AllowShortcut(string __0, ref bool __result)
        {
            if (!SuppressKeys && !(__0 == "Cancel" && SuppressCancelFrame == Time.frameCount)) return true;
            __result = false;
            return false;
        }

        private static IEnumerable<CodeInstruction> GuardPolling(IEnumerable<CodeInstruction> instructions)
        {
            foreach (CodeInstruction instruction in instructions)
            {
                MethodInfo method = instruction.operand as MethodInfo;
                if (instruction.opcode == OpCodes.Call && method != null && method.DeclaringType == typeof(Input))
                {
                    MethodInfo guarded = typeof(TrainerInput).GetMethod(method.Name, BindingFlags.Static | BindingFlags.NonPublic,
                        null, Array.ConvertAll(method.GetParameters(), delegate(ParameterInfo parameter) { return parameter.ParameterType; }), null);
                    if (guarded != null) instruction.operand = guarded;
                }
                yield return instruction;
            }
        }

        // Unlike the existing trainer's broad guards, the new tactical map hook affects only
        // mouse button polls and only over the consumables HUD. F8's historical map behavior is unchanged.
        private static IEnumerable<CodeInstruction> GuardConsumableMap(IEnumerable<CodeInstruction> instructions)
        {
            foreach (var instruction in instructions)
            {
                var method=instruction.operand as MethodInfo;
                if (instruction.opcode==OpCodes.Call && method!=null && method.DeclaringType==typeof(Input) &&
                    (method.Name=="GetMouseButton" || method.Name=="GetMouseButtonDown" || method.Name=="GetMouseButtonUp"))
                    instruction.operand=AccessTools.Method(typeof(TrainerInput),"Map"+method.Name,new[]{typeof(int)});
                yield return instruction;
            }
        }
        private static bool MapCapture()
        {
            Vector3 mouse=Input.mousePosition;
            return ConsumableHud.Capture(new Vector2(mouse.x,Screen.height-mouse.y));
        }
        private static bool MapGetMouseButton(int b) { return !MapCapture() && Input.GetMouseButton(b); }
        private static bool MapGetMouseButtonDown(int b) { return !MapCapture() && Input.GetMouseButtonDown(b); }
        private static bool MapGetMouseButtonUp(int b) { return !MapCapture() && Input.GetMouseButtonUp(b); }

        private static bool CapturePointer()
        {
            Vector3 mouse = Input.mousePosition;
            var point = new Vector2(mouse.x, Screen.height - mouse.y);
            return SearchInputFocused || (Visible && (PickerOpen || MainWindow.Contains(point))) || ConsumableHud.Capture(point);
        }

        private static bool GetKey(KeyCode key) { return !SuppressKeys && Input.GetKey(key); }
        private static bool GetKeyDown(KeyCode key) { return !SuppressKeys && !(key == KeyCode.Escape && SuppressCancelFrame == Time.frameCount) && Input.GetKeyDown(key); }
        private static bool GetMouseButton(int button) { return !CapturePointer() && Input.GetMouseButton(button); }
        private static bool GetMouseButtonDown(int button) { return !CapturePointer() && Input.GetMouseButtonDown(button); }
        private static bool GetMouseButtonUp(int button) { return !CapturePointer() && Input.GetMouseButtonUp(button); }

        private static float GetAxis(string axis)
        {
            if (axis.StartsWith("Mouse ", StringComparison.Ordinal)) return CapturePointer() ? 0f : Input.GetAxis(axis);
            return SuppressKeys ? 0f : Input.GetAxis(axis);
        }
    }
}
