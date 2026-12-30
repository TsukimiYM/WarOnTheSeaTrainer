// Copyright (C) 2026 TsukimiYM | GPL-3.0-only with Host Application Linking Exception (see LICENSE and LICENSE-EXCEPTION.md)
using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace WotsTrainer109A
{
    internal static class AirAltitudeSlider
    {
        private const float FeetPerMetre = 3.28084f;
        private static readonly Dictionary<Unit, float> altitudeHoldTargets = new Dictionary<Unit, float>();
        private static readonly List<Unit> expired = new List<Unit>();
        private static CombatInterface owner;
        private static Unit displayed;
        private static Slider slider;
        private static Text output;
        private static bool separateOutput, metric, writingPitch;
        private static bool draggingSlider;
        private static Slider.SliderEvent silentEvent;
        private static RectTransform canvasRect;
        private static readonly Vector3[] corners = new Vector3[4];

        internal sealed class AltitudeDrag : MonoBehaviour, IPointerDownHandler, IPointerUpHandler
        {
            public void OnPointerDown(PointerEventData eventData)
            {
                if (eventData.button == PointerEventData.InputButton.Left) draggingSlider = true;
            }

            public void OnPointerUp(PointerEventData eventData)
            {
                if (eventData.button == PointerEventData.InputButton.Left) draggingSlider = false;
            }

            private void OnDisable() { draggingSlider = false; }
        }

        internal static float ComputeAltitudeHoldPitchRate(float currentY, float targetY, float currentPitchDeg,
            float pitchingDeg, float minSafeAlt, float climbLimitDeg, float speedRatio, float pitchAuthorityDegPerSec)
        {
            if (pitchAuthorityDegPerSec <= 0.001f) return 0f;
            float error = Math.Max(targetY, minSafeAlt) - currentY;
            float maxSafeDive = -Math.Min(89f, Math.Max(0f, currentY - minSafeAlt) * 2f);
            float maxClimb = Math.Max(0f, climbLimitDeg * 0.5f * speedRatio);
            float targetPitch = Math.Abs(error) < 0.01f ? 0f : Math.Max(maxSafeDive, Math.Min(error * 10f, maxClimb));
            float delta = targetPitch - currentPitchDeg;
            if (Math.Abs(delta) < 0.05f) return 0f;
            // Positive pitch velocity points the nose down in upright flight.
            float rate = Math.Max(-100f, Math.Min(100f, delta * 6f / pitchAuthorityDegPerSec * 100f));
            return Math.Cos(pitchingDeg * Math.PI / 180.0) > 0.0 ? -rate : rate;
        }

        internal static string FormatAltitudeLabel(float heightUnits, bool useMetric, string prefix, string unitLabel)
        {
            float value = heightUnits * 10f * (useMetric ? 1f : FeetPerMetre);
            return prefix + " " + value.ToString("F0", CultureInfo.InvariantCulture) + " " + unitLabel;
        }

        private static bool Manual(Unit u)
        {
            return AirControlState.Enabled && AirControlState.IsPlayerAir(u) && !u.unitAI.autoGunnery;
        }

        private static bool CanHold(Unit u)
        {
            return Manual(u) && !u.unitAir.hitWater && !u.unitAir.isLanded && !u.unitAir.isTakeOff &&
                u.unitAI.currentManeuvre == Maneuvre.None && (u.unitAI.currentAIAction == AIAction.Nothing ||
                u.unitAI.currentAIAction == AIAction.Follow_Nav_Points);
        }

        private static Unit Selected(CombatInterface ui)
        {
            if (ui == null || !Manual(ui.currentUnit)) return null;
            // Inspecting an enemy can leave currentUnit pointing at the last player aircraft.
            var map = ui.lastSelectedMapUnit;
            return map == null || map.thisUnit == ui.currentUnit ? ui.currentUnit : null;
        }

        private static bool PitchInput(CombatInterface ui)
        {
            var input = InputManager.instance;
            var modes = ui.cameraModeToggles;
            bool chase = modes != null && modes.Length > 0 && modes[0] != null && modes[0].isOn;
            if (input != null && (input.GetButtonHeld("MoveUp") || input.GetButtonHeld("MoveDown") ||
                (chase && input.GetButtonHeld("DragCamera")))) return true;
            if (draggingSlider || !Input.GetMouseButton(0) || ui.heightChange == null) return false;
            var events = EventSystem.current;
            if (events != null)
            {
                if (slider != null && events.currentSelectedGameObject == slider.gameObject) return false;
                if (events.currentSelectedGameObject == ui.heightChange.gameObject) return true;
            }
            var canvas = ui.heightChange.GetComponentInParent<Canvas>();
            Camera camera = canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay ? canvas.worldCamera : null;
            return RectTransformUtility.RectangleContainsScreenPoint((RectTransform)ui.heightChange.transform,
                Input.mousePosition, camera);
        }

        internal static void OnPitchChanged(CombatInterface ui)
        {
            Unit u = ui.currentUnit;
            float target;
            if (writingPitch || u == null || u.lockSliderInput || !altitudeHoldTargets.TryGetValue(u, out target)) return;
            if (u != Selected(ui)) return;
            if (!CanHold(u) || PitchInput(ui)) ClearHold(u);
            // InputManager also centers the slider without player input. Restore the command even
            // when its Update runs after CombatInterface.Update. Navigation owns its pitch feedback.
            else if (u.unitAI.currentAIAction == AIAction.Nothing) ApplyHold(u, target, ui);
        }

        internal static void TickHold(CombatInterface ui)
        {
            if (altitudeHoldTargets.Count == 0) return;
            Unit current = Selected(ui);
            if (current != null && altitudeHoldTargets.ContainsKey(current) && !current.lockSliderInput && PitchInput(ui))
                ClearHold(current);
            foreach (var pair in altitudeHoldTargets)
            {
                Unit u = pair.Key;
                if (!CanHold(u)) expired.Add(u);
                else ApplyHold(u, pair.Value, u == current ? ui : null);
            }
            foreach (Unit u in expired) altitudeHoldTargets.Remove(u);
            expired.Clear();
        }

        private static float PitchAuthority(Unit u)
        {
            // Match the host's available degrees per second including carried payload.
            UnitData data = u.unitData;
            float weight = Mathf.Max(1f, data.displacement_weight);
            float authority = 1f + data.climb * 0.2f + Mathf.Log(1f + data.acceleration) +
                u.currentActualSpeed * Mathf.Sqrt(6000f / weight) + 36000f / weight;
            var load = u.unitAIAir.customAirAttack;
            if (!u.unitAir.hasDroppedPayload && load != null && data.payloadWeight > 0f)
                authority *= Mathf.Max(0f, 1f - load.weight / data.payloadWeight * data.payloadTurn);
            return authority;
        }

        private static void ApplyHold(Unit u, float target, CombatInterface ui)
        {
            u.wantedHeight = target;
            if (u.unitAI.currentAIAction != AIAction.Nothing || u.unitData == null) return;
            UnitAir air = u.unitAir;
            float floor = Mathf.Max(u.unitAIAir.minAltitudeTerrain + 2f, air.waterLevel + 0.8f);
            float speedRatio = u.currentActualSpeed / Mathf.Max(0.01f, u.unitData.maxSpeed);
            float rate = ComputeAltitudeHoldPitchRate(air.transform.position.y, target, air.currentPitch,
                air.pitching, floor, u.unitData.climb, speedRatio, PitchAuthority(u));
            if (ui != null && ui.heightChange != null && !u.lockSliderInput)
            {
                writingPitch = true;
                try { ui.heightChange.value = Mathf.Round(rate); }
                finally { writingPitch = false; }
            }
            air.pitchRate = rate;
        }

        internal static void ClearHold(Unit u)
        {
            if (!ReferenceEquals(u, null)) altitudeHoldTargets.Remove(u);
        }

        private static void OnAltitudeSliderChanged(float value)
        {
            Unit u = Selected(owner);
            if (u == null || u != displayed || u.lockSliderInput || !CanHold(u) || PitchInput(owner)) return;
            float target = value / (metric ? 1f : FeetPerMetre);
            altitudeHoldTargets[u] = target;
            ApplyHold(u, target, owner);
            UpdateLabel(target);
        }

        internal static void SyncUI(CombatInterface ui)
        {
            if (!ReferenceEquals(owner, null) && owner != ui) DisposeUI();
            if (ui != null && ui.currentUnit != null && !CanHold(ui.currentUnit))
                ClearHold(ui.currentUnit);
            Unit u = Selected(ui);
            if (u == null || ui.heightChange == null || ui.turnChange == null || ui.speedChange == null || ui.heightOutput == null)
            {
                displayed = null;
                SetVisible(false);
                return;
            }
            if (slider == null || output == null) CreateUI(ui);
            displayed = u;
            SetVisible(true);
            PositionUI(ui);
            slider.interactable = CanHold(u);
            var options = OptionsManager.instance;
            metric = options == null || options.optionsData == null || options.optionsData.useMetric;
            float scale = metric ? 1f : FeetPerMetre;
            float currentY = u.unitAir.transform.position.y;
            float shown;
            if (!altitudeHoldTargets.TryGetValue(u, out shown))
                shown = u.unitAI.currentAIAction == AIAction.Follow_Nav_Points ? u.wantedHeight : currentY;
            float top = Mathf.Max(currentY, shown);
            float maximum = Mathf.Clamp(Mathf.Max(333f, Mathf.Ceil(top / 50f) * 50f), 333f, 1800f);
            // Unity 5.6 raises value events even when new limits clamp the old value.
            var listeners = slider.onValueChanged;
            slider.onValueChanged = silentEvent;
            try
            {
                slider.maxValue = maximum * scale;
                slider.minValue = 1.5f * scale;
                slider.value = shown * scale;
            }
            finally { slider.onValueChanged = listeners; }
            UpdateLabel(shown);
        }

        private static void UpdateLabel(float height)
        {
            var language = LanguageManager.instance;
            string units = language != null && LanguageManager.generalDictionary != null
                ? language.GetDictionaryString(LanguageManager.generalDictionary, metric ? "metres" : "feet") : null;
            if (string.IsNullOrEmpty(units)) units = metric ? "m" : "ft";
            output.text = FormatAltitudeLabel(height, metric, TrainerLocale.T("airctrl.alt_slider.prefix"), units);
        }

        private static GameObject CloneControl(GameObject source, string name)
        {
            var clone = Object.Instantiate(source, source.transform.parent, false);
            clone.name = name;
#if !NET
            // Unity only. Let the clone use the spare row without reflowing the native controls.
            if (clone.transform.parent.GetComponent<LayoutGroup>() != null)
            {
                var element = clone.GetComponent<LayoutElement>();
                if (element == null) element = clone.AddComponent<LayoutElement>();
                element.ignoreLayout = true;
                clone.transform.SetAsFirstSibling();
            }
#endif
            foreach (var trigger in clone.GetComponentsInChildren<EventTrigger>(true))
            {
                trigger.enabled = false;
                Object.Destroy(trigger);
            }
            return clone;
        }

        private static Transform MatchingChild(Transform root, Transform child, Transform clone)
        {
            if (child == root) return clone;
            return MatchingChild(root, child.parent, clone).GetChild(child.GetSiblingIndex());
        }

        private static void CreateUI(CombatInterface ui)
        {
            DisposeUI();
            owner = ui;
            var source = ui.heightChange;
            var clone = CloneControl(source.gameObject, "Trainer_AirAltitudeSlider");
            clone.AddComponent<AltitudeDrag>();
            slider = clone.GetComponent<Slider>();
            silentEvent = new Slider.SliderEvent();
            slider.onValueChanged = silentEvent;
            slider.wholeNumbers = false;
            slider.onValueChanged = new Slider.SliderEvent();
            slider.onValueChanged.AddListener(OnAltitudeSliderChanged);
            separateOutput = !ui.heightOutput.transform.IsChildOf(source.transform);
            if (separateOutput)
                output = CloneControl(ui.heightOutput.gameObject, "Trainer_AirAltitudeOutput").GetComponent<Text>();
            else
                output = MatchingChild(source.transform, ui.heightOutput.transform, slider.transform).GetComponent<Text>();
            output.horizontalOverflow = HorizontalWrapMode.Overflow;
            output.raycastTarget = false;
            var canvas = source.GetComponentInParent<Canvas>();
            if (canvas != null) canvasRect = canvas.rootCanvas.transform as RectTransform;
        }

        private static void PositionUI(CombatInterface ui)
        {
            var pitch = (RectTransform)ui.heightChange.transform;
            var turn = (RectTransform)ui.turnChange.transform;
            var speed = (RectTransform)ui.speedChange.transform;
            var rect = (RectTransform)slider.transform;
            Transform parent = pitch.parent;
            // Compare pivots in the pitch slider's parent space, even with different anchors.
            Vector3 turnPos = parent.InverseTransformPoint(turn.position);
            Vector3 speedPos = parent.InverseTransformPoint(speed.position);
            Vector3 pitchPos = pitch.localPosition;
            RectTransform topRect = turnPos.y > speedPos.y ? turn : speed;
            Vector3 top = turnPos.y > speedPos.y ? turnPos : speedPos;
            float next = Mathf.Min(turnPos.y, speedPos.y);
            if (pitchPos.y > top.y)
            {
                next = top.y;
                top = pitchPos;
                topRect = pitch;
            }
            else next = Mathf.Max(next, pitchPos.y);
            float step = top.y - next;
            if (step < 1f) step = topRect.rect.height + 6f;
            Vector2 offset = new Vector2(top.x - pitchPos.x, top.y - pitchPos.y + step);
            rect.anchoredPosition = pitch.anchoredPosition + offset;
            if (separateOutput)
                output.rectTransform.position = ui.heightOutput.rectTransform.position + parent.TransformVector(offset);
            if (canvasRect == null) return;
            float overflow = TopOverflow(rect);
            if (separateOutput) overflow = Mathf.Max(overflow, TopOverflow(output.rectTransform));
            if (overflow <= 0f) return;
            Vector3 delta = canvasRect.TransformVector(Vector3.up * -overflow);
            rect.position += delta;
            if (separateOutput) output.rectTransform.position += delta;
        }

        private static float TopOverflow(RectTransform rect)
        {
            rect.GetWorldCorners(corners);
            float top = canvasRect.InverseTransformPoint(corners[1]).y;
            return Mathf.Max(0f, top - (canvasRect.rect.yMin + canvasRect.rect.height));
        }

        private static void SetVisible(bool visible)
        {
            if (slider != null && slider.gameObject.activeSelf != visible) slider.gameObject.SetActive(visible);
            if (separateOutput && output != null && output.gameObject.activeSelf != visible) output.gameObject.SetActive(visible);
        }

        internal static void DisposeUI()
        {
            draggingSlider = false;
            SetVisible(false);
            if (slider != null)
            {
                slider.onValueChanged.RemoveListener(OnAltitudeSliderChanged);
                Object.Destroy(slider.gameObject);
            }
            if (separateOutput && output != null) Object.Destroy(output.gameObject);
            owner = null;
            displayed = null;
            slider = null;
            output = null;
            canvasRect = null;
            silentEvent = null;
            separateOutput = false;
        }

        internal static void Reset()
        {
            altitudeHoldTargets.Clear();
            expired.Clear();
            writingPitch = false;
            draggingSlider = false;
            DisposeUI();
        }
    }
}
