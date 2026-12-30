// Copyright (C) 2026 TsukimiYM | GPL-3.0-only with Host Application Linking Exception (see LICENSE and LICENSE-EXCEPTION.md)
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;

namespace WotsTrainer109A
{
    internal static class AirControlPatches
    {
        private static readonly MethodInfo updateStatus = AccessTools.Method(typeof(CombatInterface), "UpdateSelfInterface", Type.EmptyTypes);
        private static readonly Vector3[] statusCorners = new Vector3[4];
        private static RectTransform badge;
        private static Text badgeText;
        private static Texture2D badgeTexture;
        private static Sprite badgeSprite;

        internal static void Install(Harmony harmony)
        {
            harmony.Patch(AccessTools.Method(typeof(InputManager), "GetButtonDown",
                new[] { typeof(string), typeof(float), typeof(bool) }), prefix: Hook(nameof(GuardChaseCam)));
            harmony.Patch(AccessTools.Method(typeof(InputManager), "Update", Type.EmptyTypes),
                prefix: Hook(nameof(BeforeInput)), postfix: Hook(nameof(AfterInput)), transpiler: Hook(nameof(RouteMouse)));
            harmony.Patch(AccessTools.Method(typeof(ThirdPersonCamera), "LateUpdate", Type.EmptyTypes),
                postfix: new HarmonyMethod(typeof(AirSquadronCamera), nameof(AirSquadronCamera.LateUpdate)));
            harmony.Patch(AccessTools.Method(typeof(CombatInterface), "Update", Type.EmptyTypes), postfix: Hook(nameof(CheckShortcut)));
            harmony.Patch(AccessTools.Method(typeof(CombatInterface), "SetUnitNavigationPanel", Type.EmptyTypes),
                postfix: Hook(nameof(NavigationPanel)));
            harmony.Patch(AccessTools.Method(typeof(CombatInterface), "HeightSlider", Type.EmptyTypes),
                postfix: Hook(nameof(PitchChanged)));
            harmony.Patch(updateStatus, postfix: Hook(nameof(AppendMode)));
            harmony.Patch(AccessTools.Method(typeof(UnitAIAir), "FollowUnit", new[] { typeof(Unit) }), prefix: Hook(nameof(Follow)));
            harmony.Patch(AccessTools.Method(typeof(UnitAir), "ApplyUnitMovement", new[] { typeof(float) }), postfix: Hook(nameof(Align)));
            harmony.Patch(AccessTools.Method(typeof(UnitAIAir), "CheckNavigation", Type.EmptyTypes), transpiler: Hook(nameof(FilterProximity)));
            harmony.Patch(AccessTools.Method(typeof(EngagementManager), "ClearEngagementScene", Type.EmptyTypes), postfix: Hook(nameof(Clear)));
        }

        private static HarmonyMethod Hook(string name)
        {
            return new HarmonyMethod(typeof(AirControlPatches), name);
        }

        private static bool Ctrl { get { return Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl); } }
        private static bool Shift { get { return Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift); } }

        private static bool GuardChaseCam(string buttonName, ref bool __result)
        {
            if (buttonName == "Cancel" && AirControlState.CancelFrame == Time.frameCount)
            {
                __result = false;
                return false;
            }
            if (buttonName != "ChaseCam" || !AirControlState.Enabled || (!Ctrl && !Shift)) return true;
            __result = false;
            return false;
        }

        private static bool DirectInput()
        {
            if (!AirControlState.SquadronDirectActive) return false;
            var ui = CombatInterface.instance;
            return AirControlState.ChaseOn(ui) && ui.currentUnit == AirControlState.SquadronLeader &&
                AirControlState.IsPlayerAir(ui.currentUnit) && !ui.currentUnit.unitAI.autoGunnery;
        }

        private static void BeforeInput()
        {
            if (!AirControlState.SquadronDirectActive) return;
            if (Input.GetKeyDown(KeyCode.Escape))
            {
                AirControlState.CancelFrame = Time.frameCount;
                AirControlState.ExitSquadronDirect();
                return;
            }
            AirControlState.TickSquadronLifecycle();
        }

        private static void AfterInput(InputManager __instance)
        {
            if (!AirControlState.SquadronDirectActive || !LoadScreen.loadComplete) return;
            if (!AirControlState.ChaseOn(CombatInterface.instance)) AirControlState.ExitSquadronDirect(false);
            else if (DirectInput())
            {
                AirFormationServo.FlyLeader(AirControlState.SquadronLeader, InputManager.instance, Time.deltaTime);
                AirFormationServo.SquadronWeapons(__instance);
            }
        }

        // Only replace mouse polling inside InputManager.Update. Keep the host's flight axes,
        // shortcuts and all mouse input elsewhere, including the map and UI, intact.
        private static IEnumerable<CodeInstruction> RouteMouse(IEnumerable<CodeInstruction> instructions)
        {
            var down = AccessTools.Method(typeof(Input), "GetMouseButtonDown", new[] { typeof(int) });
            var up = AccessTools.Method(typeof(Input), "GetMouseButtonUp", new[] { typeof(int) });
            var routedDown = AccessTools.Method(typeof(AirControlPatches), nameof(MouseDown));
            var routedUp = AccessTools.Method(typeof(AirControlPatches), nameof(MouseUp));
            int downs = 0, ups = 0;
            foreach (var instruction in instructions)
            {
                if (instruction.Calls(down))
                {
                    instruction.operand = routedDown;
                    downs++;
                }
                else if (instruction.Calls(up))
                {
                    instruction.operand = routedUp;
                    ups++;
                }
                yield return instruction;
            }
            if (downs != 2 || ups != 1) throw new InvalidOperationException("Unexpected aircraft mouse input.");
        }

        private static bool MouseDown(int button)
        {
            return (button != 0 || !DirectInput()) && Input.GetMouseButtonDown(button);
        }

        private static bool MouseUp(int button)
        {
            return (button != 0 || !DirectInput()) && Input.GetMouseButtonUp(button);
        }

        private static void CheckShortcut(CombatInterface __instance)
        {
            BeforeInput();
            if (AirControlState.Enabled && !TrainerInput.SuppressKeys && Input.GetKeyDown(KeyCode.C) &&
                AirControlState.CancelFrame != Time.frameCount && AirControlState.IsPlayerAir(__instance.currentUnit))
            {
                if (Ctrl && !Shift) AirControlState.ToggleFlightMode(__instance.currentUnit);
                else if (Shift && !Ctrl)
                {
                    if (AirControlState.SquadronDirectActive) AirControlState.ExitSquadronDirect();
                    else AirControlState.EnterSquadronDirect(__instance.currentUnit);
                }
            }
            AirAltitudeSlider.TickHold(__instance);
            if (AirControlState.SquadronDirectActive && DirectInput())
                AirFormationServo.FlyLeader(AirControlState.SquadronLeader, InputManager.instance, Time.deltaTime);
            AirAltitudeSlider.SyncUI(__instance);
            // The native status refresh runs on a timer. Hide stale aircraft UI immediately.
            if (badge != null && badge.gameObject.activeSelf && StatusAircraft(__instance) == null) HideBadge();
        }

        private static void NavigationPanel(CombatInterface __instance)
        {
            AirAltitudeSlider.SyncUI(__instance);
        }

        private static void PitchChanged(CombatInterface __instance)
        {
            AirAltitudeSlider.OnPitchChanged(__instance);
        }

        internal static void RefreshStatus(CombatInterface ui)
        {
            updateStatus.Invoke(ui, null);
        }

        private static Unit StatusAircraft(CombatInterface ui)
        {
            var map = ui.lastSelectedMapUnit;
            Unit u = map != null ? map.thisUnit : null;
            return AirControlState.Enabled && AirControlState.IsPlayerAir(u) ? u : null;
        }

        private static void AppendMode(CombatInterface __instance)
        {
            Unit u = StatusAircraft(__instance);
            var texts = __instance.currentUnitTexts;
            Text source = texts != null && texts.Length > 1 ? texts[1] : null;
            if (u == null || source == null || !source.isActiveAndEnabled)
            {
                HideBadge();
                return;
            }

            var canvas = source.GetComponentInParent<Canvas>();
            var parent = canvas != null ? canvas.rootCanvas.transform as RectTransform : null;
            if (parent == null)
            {
                HideBadge();
                return;
            }
            if (badge == null || badgeText == null || badge.parent != parent)
            {
                ResetStatus();
                CreateBadge(parent, source);
            }

            bool direct = AirControlState.InSquadron(u);
            bool auto = u.unitAI.autoGunnery;
            badgeText.text = TrainerLocale.T(direct ? "airctrl.mode.squadron" : auto ? "airctrl.mode.auto" : "airctrl.mode.manual");
            badgeText.color = direct ? new Color32(102, 224, 255, 255) :
                auto ? new Color32(255, 194, 92, 255) : new Color32(124, 247, 199, 255);

            source.rectTransform.GetWorldCorners(statusCorners);
            Vector3 lower = parent.InverseTransformPoint(statusCorners[0]);
            Vector3 upper = parent.InverseTransformPoint(statusCorners[1]);
            float right = Mathf.Max(parent.rect.xMin + badge.rect.width + 4f, lower.x - 20f);
            badge.localPosition = new Vector3(right, (lower.y + upper.y) * 0.5f, 0f);
            if (!badge.gameObject.activeSelf) badge.gameObject.SetActive(true);
        }

        private static void CreateBadge(RectTransform parent, Text source)
        {
            const int width = 152, height = 26;
            var panel = new GameObject("Trainer_AirModeBadge", typeof(RectTransform), typeof(Image));
            badge = (RectTransform)panel.transform;
            badge.SetParent(parent, false);
            badge.pivot = new Vector2(1f, 0.5f);
            badge.sizeDelta = new Vector2(width, height);

            // A one-pixel antialiased edge around the two semicircular ends.
            badgeTexture = new Texture2D(width, height, TextureFormat.RGBA32, false);
            badgeTexture.wrapMode = TextureWrapMode.Clamp;
            badgeTexture.filterMode = FilterMode.Bilinear;
            float radius = height * 0.5f;
            for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++)
                {
                    float dx = Mathf.Max(0f, radius - Mathf.Min(x + 0.5f, width - x - 0.5f));
                    float dy = y + 0.5f - radius;
                    float alpha = Mathf.Clamp01(radius + 0.5f - Mathf.Sqrt(dx * dx + dy * dy));
                    badgeTexture.SetPixel(x, y, new Color(1f, 1f, 1f, alpha));
                }
            badgeTexture.Apply(false, true);
            badgeSprite = Sprite.Create(badgeTexture, new Rect(0f, 0f, width, height), new Vector2(0.5f, 0.5f),
                100f, 0, SpriteMeshType.FullRect);
            var image = panel.GetComponent<Image>();
            image.sprite = badgeSprite;
            image.color = new Color(0.05f, 0.08f, 0.11f, 0.86f);
            image.raycastTarget = false;

            badgeText = UnityEngine.Object.Instantiate(source, badge, false);
            badgeText.raycastTarget = false;
            badgeText.alignment = TextAnchor.MiddleCenter;
            badgeText.horizontalOverflow = HorizontalWrapMode.Wrap;
            badgeText.verticalOverflow = VerticalWrapMode.Truncate;
            badgeText.resizeTextForBestFit = true;
            badgeText.resizeTextMinSize = 9;
            badgeText.resizeTextMaxSize = 15;
            RectTransform rect = badgeText.rectTransform;
            rect.localScale = Vector3.one;
            rect.localRotation = Quaternion.identity;
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = new Vector2(6f, 1f);
            rect.offsetMax = new Vector2(-6f, -1f);
        }

        private static void HideBadge()
        {
            if (badge != null && badge.gameObject.activeSelf) badge.gameObject.SetActive(false);
        }

        internal static void ResetStatus()
        {
            HideBadge();
            if (badge != null) UnityEngine.Object.Destroy(badge.gameObject);
            if (badgeSprite != null) UnityEngine.Object.Destroy(badgeSprite);
            if (badgeTexture != null) UnityEngine.Object.Destroy(badgeTexture);
            badge = null;
            badgeText = null;
            badgeSprite = null;
            badgeTexture = null;
        }

        private static bool Follow(UnitAIAir __instance, Unit unitToFollow)
        {
            return !AirFormationServo.Follow(__instance, unitToFollow);
        }

        private static void Align(UnitAir __instance, float fixedDuration, GameObject ___efMark, GameObject ___groundCrosshair)
        {
            AirFormationServo.Align(__instance, fixedDuration);
            if (AirDropOverlay.SuppressNativeGroundCrosshair && ___groundCrosshair != null && ___groundCrosshair.activeSelf)
                ___groundCrosshair.SetActive(false);
            if (AirControlState.InSquadron(__instance) && __instance.faction == Faction.Player &&
                !__instance.unitAI.autoGunnery && ___efMark != null && ___efMark.activeSelf &&
                AirControlState.ChaseOn(CombatInterface.instance) && __instance != CombatInterface.instance.currentUnit)
                ___efMark.SetActive(false);
        }

        // Reuse the host's "too far" branch for a close squadron mate. This leaves all raycasts
        // intact and continues the loop so a second, unrelated contact still triggers avoidance.
        private static IEnumerable<CodeInstruction> FilterProximity(IEnumerable<CodeInstruction> instructions)
        {
            var code = new List<CodeInstruction>(instructions);
            var air = AccessTools.Field(typeof(Unit), "unitAir");
            var breakAway = AccessTools.Method(typeof(UnitAI), "BreakAwayFromUnit", new[] { typeof(Unit) });
            var same = AccessTools.Method(typeof(AirFormationServo), nameof(AirFormationServo.SameFormation));
            CodeInstruction candidate = null;
            int matches = 0;
            for (int i = 1; i < code.Count; i++)
            {
                if (code[i].opcode == OpCodes.Ldfld && air.Equals(code[i].operand) && code[i - 1].IsLdloc())
                    candidate = code[i - 1];
                if (candidate == null || i < 5 || !code[i].Calls(breakAway) ||
                    code[i - 1].opcode != OpCodes.Ldnull || code[i - 2].opcode != OpCodes.Ldarg_0 ||
                    (code[i - 3].opcode != OpCodes.Bge_Un_S && code[i - 3].opcode != OpCodes.Bge_Un) ||
                    code[i - 4].opcode != OpCodes.Ldc_R4 || !Equals(code[i - 4].operand, 2f)) continue;
                object next = code[i - 3].operand;
                code.InsertRange(i - 2, new[]
                {
                    new CodeInstruction(OpCodes.Ldarg_0),
                    new CodeInstruction(candidate.opcode, candidate.operand),
                    new CodeInstruction(OpCodes.Call, same),
                    new CodeInstruction(OpCodes.Brtrue, next)
                });
                i += 4;
                matches++;
            }
            if (matches != 1) throw new InvalidOperationException("Unexpected aircraft navigation proximity check.");
            return code;
        }

        private static void Clear()
        {
            AirControlState.Reset();
        }
    }
}
