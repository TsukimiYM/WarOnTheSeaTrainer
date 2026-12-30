// Copyright (C) 2026 TsukimiYM | GPL-3.0-only with Host Application Linking Exception (see LICENSE and LICENSE-EXCEPTION.md)
using System;
using System.Globalization;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;

namespace WotsTrainer109A
{
    internal static class ManualAimLead
    {
        private const int Segments = 12;
        private const float TurnLimit = 110f;
        private static readonly Vector3[] pathPoints = new Vector3[Segments + 1];
        private static readonly Vector3[] corners = new Vector3[4];
        private static Text label;
        private static HorizontalWrapMode oldWrap;
        private static string nativeText;
        private static string decoratedText;
        private static Vector3 originalPosition, labelPosition;
        internal static bool Enabled { get; private set; }

        internal static void Install(Harmony harmony)
        {
            var method = AccessTools.Method(typeof(Map), "DrawWeaponWaypoint", Type.EmptyTypes);
            if (method == null) throw new MissingMethodException("Map", "DrawWeaponWaypoint");
            harmony.Patch(method, postfix: new HarmonyMethod(typeof(ManualAimLead), "AfterDrawWaypoint"));
        }

        internal static void SetEnabled(bool value)
        {
            Enabled = value;
            if (!value) RestoreLabel();
        }

        private static void RestoreLabel()
        {
            if (label != null)
            {
                if (label.text == decoratedText)
                {
                    label.text = nativeText;
                    if (label.transform.position == labelPosition) label.transform.position = originalPosition;
                }
                label.horizontalOverflow = oldWrap;
            }
            label = null;
            nativeText = decoratedText = null;
        }

        // DrawWeaponWaypoint has just written both vertices and the localized bearing/range.
        // The ruler uses the same Text, but does not call this method.
        private static void AfterDrawWaypoint(Map __instance)
        {
            if (!Enabled) return;
            AimWeapon weapon;
            if (!TryGetWeapon(__instance, out weapon) || __instance.bearingDistanceText == null)
            {
                RestoreLabel();
                return;
            }
            var line = __instance.weaponLineRender;
            float range = Vector2.Distance(line.GetPosition(0), line.GetPosition(1));
            float seconds = weapon.TimeAtRange(range);
            if (!Finite(seconds)) { RestoreLabel(); return; }
            var text = __instance.bearingDistanceText;
            if (text != label)
            {
                RestoreLabel();
                label = text;
                oldWrap = label.horizontalOverflow;
                label.horizontalOverflow = HorizontalWrapMode.Overflow;
            }
            nativeText = text.text;
            decoratedText = nativeText + " " + TrainerLocale.F(weapon.IsGun ? "combat.lead.shell_tof" : "combat.lead.torpedo_tof",
                seconds.ToString(weapon.IsGun ? "F1" : "F0", CultureInfo.InvariantCulture));
            text.text = decoratedText;
            // SetBearingDistanceText positions the label in screen pixels at the cursor.
            // Allow the suffix to overflow its rect, but keep it visible at the right edge.
            originalPosition = text.transform.position;
            text.rectTransform.GetWorldCorners(corners);
            float alignment = ((int)text.alignment % 3) * 0.5f;
            float anchor = Mathf.Lerp(corners[0].x, corners[2].x, alignment);
            float width = text.preferredWidth * Mathf.Abs(text.rectTransform.lossyScale.x);
            float left = anchor - width * alignment;
            float shift = Mathf.Max(4f - left, Mathf.Min(0f, Screen.width - 4f - width - left));
            labelPosition = originalPosition + Vector3.right * shift;
            text.transform.position = labelPosition;
        }

        private struct AimWeapon
        {
            internal bool IsGun;
            internal float Speed;
            internal float MountHeight;

            internal float TimeAtRange(float range)
            {
                if (range <= 0f) return 0f;
                if (!IsGun) return range / Speed;
                // SpawnAmmo uses this elevation and the mount's own v0 for manual fire.
                float pitch = Utilities.GetElevationToRange(Vector3.up * MountHeight,
                    Vector3.forward * range, Speed, 0.98f);
                return range / (Speed * Mathf.Cos(pitch * Mathf.Deg2Rad));
            }
        }

        private static bool TryGetWeapon(Map map, out AimWeapon result)
        {
            result = new AimWeapon();
            var ui = CombatInterface.instance;
            if (map == null || !map.weaponWaypointIsOn || map.mapMain == null || !map.mapMain.activeInHierarchy ||
                map.weaponLineRender == null || !map.weaponLineRender.enabled ||
                !map.weaponLineRender.gameObject.activeInHierarchy || map.weaponLineRender.positionCount < 2 ||
                ui == null || ui.currentUnit == null || ui.currentUnit.isDestroyed || ui.currentUnit.unitSea == null ||
                ui.currentUnit.faction != Faction.Player || ui.fireAtPositionToggle == null ||
                !ui.fireAtPositionToggle.isOn || !ui.fireAtPositionToggle.gameObject.activeSelf) return false;

            var weapons = ui.currentUnit.weapons;
            int index = ui.currentWeaponIndex;
            if (weapons == null || index < 0 || index >= weapons.Count || weapons[index] == null) return false;
            Weapon weapon = weapons[index];
            var type = weapon.weaponType;
            if (type != WeaponType.Primary && type != WeaponType.Torpedo && type != WeaponType.Torpedo_Room) return false;
            if (type == WeaponType.Primary && ui.currentUnit.unitAI != null && ui.currentUnit.unitAI.autoGunnery) return false;
            int slot = FirstCheckedMount(ui);
            if (slot < 0) return false;
            if (type == WeaponType.Primary)
            {
                var mount = weapon as WeaponMount;
                if (mount == null || mount.v0 == null || slot >= mount.v0.Length ||
                    mount.elevateTransforms == null || slot >= mount.elevateTransforms.Length ||
                    mount.elevateTransforms[slot] == null) return false;
                result.IsGun = true;
                result.MountHeight = mount.elevateTransforms[slot].position.y;
                result.Speed = mount.v0[slot];
            }
            else
            {
                // Each Torpedo_Room is a separate Weapon, while a surface mount shares one prefab.
                if (type == WeaponType.Torpedo_Room)
                {
                    if (index + slot >= weapons.Count) return false;
                    weapon = weapons[index + slot];
                    if (weapon == null || weapon.weaponType != type) return false;
                }
                var manager = EngagementManager.instance;
                GameObject prefab;
                if (manager == null || manager.ammunitionDictionary == null || weapon.ammunitionPrefabString == null ||
                    weapon.ammunitionPrefabString.Length == 0 || String.IsNullOrEmpty(weapon.ammunitionPrefabString[0]) ||
                    !manager.ammunitionDictionary.TryGetValue(weapon.ammunitionPrefabString[0], out prefab) || prefab == null) return false;
                var torpedo = prefab.GetComponent<AmmunitionMoveTorpedo>();
                if (torpedo == null || torpedo.runSpeeds == null || torpedo.runSpeeds.Length == 0) return false;
                result.Speed = CruiseSpeed(torpedo, weapon as WeaponMount, slot);
            }
            return result.Speed > 0f && Finite(result.Speed);
        }

        private static float CruiseSpeed(AmmunitionMoveTorpedo torpedo, WeaponMount mount, int slot)
        {
            // 1.09A InitialiseTorpedo always uses entry zero. Other entries are not
            // ordered by speed. Accept a mod's live setting only if it matches a
            // declared gear, never infer it from the distance to the mouse.
            float selected = mount != null && mount.v0 != null && slot < mount.v0.Length ? mount.v0[slot] : 0f;
            float[] gears = torpedo.runSpeeds;
            float first = Utilities.ConvertKnotToMetrePerSecond(gears[0]);
            if (gears.Length == 1) return first;
            float fallback = first;
            for (int i = 0; i < gears.Length; i++)
            {
                float speed = Utilities.ConvertKnotToMetrePerSecond(gears[i]);
                if (!(speed > 0f) || !Finite(speed)) continue;
                if (Mathf.Approximately(torpedo.runSpeed, speed)) return speed;
                if (Mathf.Approximately(selected, speed)) fallback = speed;
            }
            return fallback;
        }

        private static int FirstCheckedMount(CombatInterface ui)
        {
            if (ui.weaponMountToggles == null) return -1;
            int slot = 0;
            foreach (var toggle in ui.weaponMountToggles)
            {
                if (toggle == null || !toggle.gameObject.activeSelf) continue;
                if (toggle.isOn && toggle.interactable) return slot;
                slot++;
            }
            return -1;
        }

        private static bool EnemyShip(Unit unit)
        {
            return unit != null && unit.unitSea != null && unit.faction == Faction.Enemy &&
                !unit.isDestroyed && !unit.isParked && unit.mapUnit != null;
        }

        private static Unit FindTarget(Map map, CombatInterface ui, Vector3 cursorWorld)
        {
            var director = ui.currentUnit.unitSea.director;
            if (director != null && director.trackingTargets != null)
            {
                for (int i = 0; i < Mathf.Min(2, director.trackingTargets.Length); i++)
                {
                    var contact = director.trackingTargets[i];
                    if (contact != null && EnemyShip(contact.thisUnit)) return contact.thisUnit;
                }
            }
            // lastSelectedMapUnit can be an enemy contact. currentUnit owns this waypoint.
            var selected = ui.currentUnit;
            if (selected.unitAI != null && EnemyShip(selected.unitAI.focusedUnit)) return selected.unitAI.focusedUnit;
            Unit nearest = null;
            float best = float.PositiveInfinity;
            if (map.allMapUnits == null) return null;
            foreach (var contact in map.allMapUnits)
            {
                if (contact == null || !EnemyShip(contact.thisUnit)) continue;
                Vector3 delta = contact.thisUnit.transform.position - cursorWorld;
                float distance = delta.x * delta.x + delta.z * delta.z;
                if (distance >= best) continue;
                best = distance;
                nearest = contact.thisUnit;
            }
            return nearest;
        }

        internal static void Draw()
        {
            var map = Map.instance;
            AimWeapon weapon;
            if (!TryGetWeapon(map, out weapon)) { RestoreLabel(); return; }
            if (map.fullscreenMap || map.unitLayer == null || map.mapCamera == null || !map.mapCamera.isActiveAndEnabled) return;
            var origin = FloatingOrigin.instance;
            if (origin == null || origin.transformsToMove == null || origin.transformsToMove.Length == 0 ||
                origin.transformsToMove[0] == null) return;
            var offset = origin.transformsToMove[0].position;
            var end = map.weaponLineRender.GetPosition(1);
            var target = FindTarget(map, CombatInterface.instance, new Vector3(end.x + offset.x, 0f, end.y + offset.z));
            if (target == null) return;

            // Keep calculations in the game's map units. UnitSea already stores a scaled speed.
            Vector3 world = target.transform.position;
            Vector3 start = new Vector3(world.x - offset.x, world.z - offset.z, -5f);
            Vector3 forward = target.transform.forward;
            forward.y = 0f;
            float yaw = target.currentTurnRate * target.percentMaxSpeed *
                (target.damageableSea == null ? 1f : target.damageableSea.turnPenalty);
            float speed = target.currentActualSpeed;
            if (!Finite(yaw) || !Finite(speed)) return;
            Vector3 own = CombatInterface.instance.currentUnit.transform.position - offset;
            Vector2 source = new Vector2(own.x, own.z);
            float time = weapon.TimeAtRange(Vector2.Distance(source, start));
            for (int pass = 0; pass < 3; pass++)
            {
                if (!Finite(time) || time < 0f) return;
                PredictPath(start, forward, speed, yaw, time);
                time = weapon.TimeAtRange(Vector2.Distance(source, pathPoints[Segments]));
            }
            if (!Finite(time) || time < 0f) return;
            PredictPath(start, forward, speed, yaw, time);
            // Map.UpdateMap refreshes icons only once per game second. Anchor the first sample
            // at the displayed icon and taper that display offset to zero at the live endpoint.
            Vector3 iconOffset = target.mapUnit.gameObject.activeInHierarchy
                ? target.mapUnit.transform.localPosition - start : Vector3.zero;
            DrawMapPath(map, iconOffset);
        }

        private static void PredictPath(Vector3 start, Vector3 forward, float speed, float yaw, float time)
        {
            pathPoints[0] = start;
            float turningTime = yaw == 0f ? time : Mathf.Min(time, TurnLimit / Mathf.Abs(yaw));
            // Reserve one segment for the tangent. Even on a long torpedo run the turn
            // retains eleven visible segments and the transition lands exactly at the cap.
            int turnSegments = turningTime < time ? Segments - 1 : Segments;
            float step = turningTime / turnSegments;
            // Integrate on the map plane. A chord at the midpoint heading gives
            // the exact displacement for a constant angular rate over each step.
            double angle = Math.Atan2(forward.x, forward.z);
            double increment = yaw * step * Math.PI / 180;
            double half = increment / 2;
            double chord = speed * step * (half == 0 ? 1 : Math.Sin(half) / half);
            for (int i = 0; i < turnSegments; i++)
            {
                double mid = angle + half;
                pathPoints[i + 1] = pathPoints[i] +
                    new Vector3((float)(Math.Sin(mid) * chord), (float)(Math.Cos(mid) * chord), 0);
                angle += increment;
            }
            if (turnSegments < Segments)
            {
                var tangent = new Vector3((float)Math.Sin(angle), (float)Math.Cos(angle), 0);
                pathPoints[Segments] = pathPoints[turnSegments] +
                    tangent * (speed * (time - turningTime));
            }
        }

        private static void DrawMapPath(Map map, Vector3 iconOffset)
        {
            Rect pixels = map.mapCamera.pixelRect;
            Rect clip = new Rect(pixels.x, Screen.height - pixels.yMax, pixels.width, pixels.height);
            Color previous = GUI.color;
            GUI.BeginGroup(clip);
            try
            {
                GUI.color = Color.cyan;
                Vector2 last = Vector2.zero;
                for (int i = 0; i <= Segments; i++)
                {
                    Vector3 local = pathPoints[i] + iconOffset * (1f - i / (float)Segments);
                    Vector3 screen = map.mapCamera.WorldToScreenPoint(map.unitLayer.TransformPoint(local));
                    if (!Finite(screen.x) || !Finite(screen.y)) return;
                    Vector2 point = new Vector2(screen.x - clip.x, Screen.height - screen.y - clip.y);
                    if (i > 0) DrawLine(last, point);
                    last = point;
                }
                GUI.DrawTexture(new Rect(last.x - 6f, last.y - 1f, 12f, 2f), Texture2D.whiteTexture);
                GUI.DrawTexture(new Rect(last.x - 1f, last.y - 6f, 2f, 12f), Texture2D.whiteTexture);
            }
            finally { GUI.color = previous; GUI.EndGroup(); }
        }

        private static void DrawLine(Vector2 a, Vector2 b)
        {
            Vector2 delta = b - a;
            if (delta.sqrMagnitude < 0.0001f) return;
            Matrix4x4 matrix = GUI.matrix;
            try
            {
                GUIUtility.RotateAroundPivot(Mathf.Atan2(delta.y, delta.x) * Mathf.Rad2Deg, a);
                GUI.DrawTexture(new Rect(a.x, a.y - 1f, delta.magnitude, 2f), Texture2D.whiteTexture);
            }
            finally { GUI.matrix = matrix; }
        }

        private static bool Finite(float value)
        {
            return !Single.IsNaN(value) && !Single.IsInfinity(value);
        }
    }
}
