// Copyright (C) 2026 TsukimiYM | GPL-3.0-only with Host Application Linking Exception (see LICENSE and LICENSE-EXCEPTION.md)
using System.Collections.Generic;
using BepInEx.Configuration;
using UnityEngine;
using UnityEngine.UI;

namespace WotsTrainer109A
{
    internal static class AirControlState
    {
        private const int MaxDepth = 32;
        // Leader lookups run synchronously on the main thread, including during navigation.
        private static readonly List<Unit> visited = new List<Unit>(MaxDepth + 1);
        internal static ConfigEntry<bool> EnableAirSquadronControl { get; private set; }
        internal static ConfigEntry<float> TorpedoMaxDropSpeedKnots { get; private set; }
        internal static bool Enabled { get { return EnableAirSquadronControl != null && EnableAirSquadronControl.Value; } }

        internal static void BindConfig(ConfigFile config)
        {
            EnableAirSquadronControl = config.Bind("AirControl", "EnableAirSquadronControl", true,
                "Enable player aircraft mode switching and manual formation keeping.");
            TorpedoMaxDropSpeedKnots = config.Bind("AirControl", "TorpedoMaxDropSpeedKnots", 0f,
                new ConfigDescription("Torpedo drop speed in knots. Zero uses the host speed and dive risk checks.",
                    new AcceptableValueRange<float>(0f, 500f)));
        }

        internal static bool IsPlayerAir(Unit u)
        {
            return u != null && u.faction == Faction.Player && !u.isDestroyed && !u.isParked &&
                u.unitAir != null && !u.unitAir.shootDown && u.unitAI != null && u.unitAIAir != null;
        }

        internal static Unit ResolveSquadronLeader(Unit u)
        {
            if (!IsPlayerAir(u)) return null;
            try
            {
                for (int depth = 0; depth <= MaxDepth; depth++)
                {
                    if (visited.Contains(u)) return null;
                    visited.Add(u);
                    Unit next = u.unitAI.followingUnit;
                    if (!IsPlayerAir(next)) return u;
                    u = next;
                }
                return null;
            }
            finally { visited.Clear(); }
        }

        internal static void CollectSquadron(Unit anchor, List<Unit> buffer)
        {
            buffer.Clear();
            Unit leader = ResolveSquadronLeader(anchor);
            if (leader == null) return;
            buffer.Add(leader);
            var battle = EngagementManager.instance;
            if (battle != null && battle.playerUnits != null)
            {
                foreach (Unit u in battle.playerUnits)
                    if (u != leader && ResolveSquadronLeader(u) == leader && !buffer.Contains(u)) buffer.Add(u);
            }
            if (!buffer.Contains(anchor)) buffer.Add(anchor);
        }

        internal static List<Unit> CollectToggleTargets(Unit current)
        {
            var targets = new List<Unit>();
            if (!IsPlayerAir(current)) return targets;
            var roster = RosterInterface.instance;
            var selected = roster == null ? null : roster.GetSelectedRosterUnits();
            int selectedAir = 0;
            if (selected != null)
                foreach (Unit u in selected)
                    if (IsPlayerAir(u) && ++selectedAir == 2) break;
            if (selectedAir < 2)
            {
                CollectSquadron(current, targets);
                return targets;
            }

            var squadron = new List<Unit>();
            foreach (Unit u in selected)
            {
                if (!IsPlayerAir(u) || targets.Contains(u)) continue;
                CollectSquadron(u, squadron);
                foreach (Unit member in squadron)
                    if (!targets.Contains(member)) targets.Add(member);
            }
            return targets;
        }

        internal static bool SquadronDirectActive { get; private set; }
        internal static int CancelFrame { get; set; } = -1;
        internal static Unit SquadronLeader { get; private set; }
        private static readonly List<Unit> members = new List<Unit>();
        private static readonly Dictionary<Unit, Vector3> offsets = new Dictionary<Unit, Vector3>();
        internal static IList<Unit> Squadron { get { return members; } }

        internal static bool ChaseOn(CombatInterface ui)
        {
            return ui != null && ui.cameraModeToggles != null && ui.cameraModeToggles.Length > 0 &&
                ui.cameraModeToggles[0] != null && ui.cameraModeToggles[0].isOn;
        }

        internal static bool InSquadron(Unit u)
        {
            return SquadronDirectActive && u != null && offsets.ContainsKey(u);
        }

        internal static Vector3 SquadronOffset(Unit u)
        {
            return offsets[u];
        }

        internal static void EnterSquadronDirect(Unit current)
        {
            if (!Enabled || SquadronDirectActive || !IsPlayerAir(current)) return;
            var ui = CombatInterface.instance;
            var camera = ThirdPersonCamera.instance;
            var battle = EngagementManager.instance;
            var ai = EngagementAI.instance;
            if (ui == null || camera == null || battle == null || battle.playerUnits == null || ai == null ||
                (ui.lastSelectedMapUnit != null && ui.lastSelectedMapUnit.thisUnit != null &&
                 ui.lastSelectedMapUnit.thisUnit.faction != Faction.Player) ||
                RosterInterface.instance == null || ui.cameraModeToggles == null || ui.cameraModeToggles.Length == 0 ||
                ui.cameraModeToggles[0] == null) return;
            CollectSquadron(current, members);
            if (members.Count == 0) return;
            Unit leader = members[0];
            if (!battle.playerUnits.Contains(leader) || !battle.playerUnits.Contains(current))
            {
                members.Clear();
                return;
            }

            // Store leader-relative slots before the host can reparent a chain on a casualty.
            foreach (Unit u in members)
            {
                Vector3 offset = Vector3.zero;
                Unit link = u;
                for (int depth = 0; link != leader && IsPlayerAir(link) && depth < MaxDepth; depth++)
                {
                    offset += link.unitAI.followOffset;
                    link = link.unitAI.followingUnit;
                }
                offsets[u] = offset;
            }
            bool align = !ChaseOn(ui) || ui.currentUnit != leader || camera.lookAt != leader.transform;
            FocusLeader(ui, camera, leader);
            foreach (Unit u in members)
            {
                if (u.unitAI.autoGunnery) ai.ApplyFireAtWillToUnit(u, false);
                TakeManualControl(u);
            }
            SyncToggle(ui.autoGunnery, false);
            SquadronLeader = leader;
            SquadronDirectActive = true;
            StartFlight(ui, camera, align);
        }

        private static void FocusLeader(CombatInterface ui, ThirdPersonCamera camera, Unit leader)
        {
            ui.ForceOffBinoculars();
            if (ui.currentUnit == leader && camera.lookAt == leader.transform &&
                (ui.lastSelectedMapUnit == null || ui.lastSelectedMapUnit.thisUnit == leader)) return;
            // Selection refreshes the native toggle, whose callback otherwise affects the whole roster selection.
            SyncToggle(ui.autoGunnery, leader.unitAI.autoGunnery);
            camera.SwitchCameraToUnit(leader);
            ui.SelectCurrentUnit(leader, 0);
        }

        private static void StartFlight(CombatInterface ui, ThirdPersonCamera camera, bool align)
        {
            Unit leader = SquadronLeader;
            leader.unitAI.navPoints.Clear();
            leader.unitAI.currentAIAction = AIAction.Nothing;
            SyncManualSliders(ui, leader);
            ui.cameraModeToggles[0].isOn = true;
            camera.EnterFirstPerson();
            if (align) camera.ResetCamera();
            AirFormationServo.BeginFlight(leader);
            AirSquadronCamera.Begin(leader);
            AirAltitudeSlider.SyncUI(ui);
            AirControlPatches.RefreshStatus(ui);
        }

        internal static void ExitSquadronDirect(bool closeChaseCam = true)
        {
            if (!SquadronDirectActive) return;
            var ui = CombatInterface.instance;
            ClearSquadron(closeChaseCam);
            if (ui != null && ui.currentUnit != null) AirControlPatches.RefreshStatus(ui);
        }

        private static void ClearSquadron(bool closeChaseCam)
        {
            bool active = SquadronDirectActive;
            SquadronDirectActive = false;
            SquadronLeader = null;
            AirFormationServo.EndFlight(members);
            members.Clear();
            offsets.Clear();
            AirSquadronCamera.Reset();
            if (!active) return;
            var ui = CombatInterface.instance;
            if (closeChaseCam && ChaseOn(ui)) ui.cameraModeToggles[0].isOn = false;
            if (!ChaseOn(ui))
            {
                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = true;
            }
        }

        internal static void TickSquadronLifecycle()
        {
            if (!SquadronDirectActive) return;
            var ui = CombatInterface.instance;
            var camera = ThirdPersonCamera.instance;
            if (!Enabled || !ChaseOn(ui) || camera == null || ReferenceEquals(ui.currentUnit, null) ||
                (ui.currentUnit != SquadronLeader && !InSquadron(ui.currentUnit)) ||
                (ui.currentUnit != null && (ui.currentUnit.unitAir == null || ui.currentUnit.faction != Faction.Player)))
            {
                ExitSquadronDirect();
                return;
            }

            bool promote = !IsPlayerAir(SquadronLeader);
            for (int i = members.Count - 1; i >= 0; i--)
            {
                Unit u = members[i];
                if (IsPlayerAir(u) && !u.unitAI.autoGunnery) continue;
                if (u == SquadronLeader && !promote)
                {
                    ExitSquadronDirect();
                    return;
                }
                AirFormationServo.Release(u);
                offsets.Remove(u);
                members.RemoveAt(i);
            }
            if (members.Count == 0 || (!promote && ui.currentUnit != SquadronLeader))
            {
                ExitSquadronDirect();
                return;
            }
            if (!promote) return;

            Unit next = members[0];
            Vector3 pivot = offsets[next];
            SquadronLeader = next;
            next.unitAI.followingUnit = null;
            offsets[next] = Vector3.zero;
            for (int i = 1; i < members.Count; i++)
            {
                Unit wing = members[i];
                // Translate the origin only. All pairwise slot separations remain unchanged.
                offsets[wing] -= pivot;
                wing.unitAI.followingUnit = next;
                wing.unitAI.followOffset = offsets[wing];
                wing.unitAI.currentAIAction = AIAction.Follow_Unit;
            }
            FocusLeader(ui, camera, next);
            StartFlight(ui, camera, false);
        }

        internal static void ToggleFlightMode(Unit current)
        {
            var ai = EngagementAI.instance;
            var battle = EngagementManager.instance;
            var ui = CombatInterface.instance;
            if (!Enabled || !IsPlayerAir(current) || ai == null || battle == null || ui == null ||
                RosterInterface.instance == null || battle.playerUnits == null) return;
            if (ResolveSquadronLeader(current) == null) return;
            bool automatic = !current.unitAI.autoGunnery;
            var targets = CollectToggleTargets(current);
            // The host indexes the fire-at-will icon by playerUnits.IndexOf without checking for -1.
            if (!targets.Contains(current) || !battle.playerUnits.Contains(current)) return;
            if (automatic) ExitSquadronDirect();
            bool started = battle.startCombatButton != null && !battle.startCombatButton.activeSelf;
            foreach (Unit u in targets)
            {
                if (!IsPlayerAir(u) || !battle.playerUnits.Contains(u)) continue;
                ai.ApplyFireAtWillToUnit(u, automatic);
                if (automatic)
                {
                    AirAltitudeSlider.ClearHold(u);
                    u.unitAI.navPoints.Clear();
                    if (started && u.unitAI.focusedUnit == null) ai.OnTargetDestroyed(u);
                }
                else TakeManualControl(u);
            }

            SyncToggle(ui.autoGunnery, automatic);
            if (!automatic) SyncManualSliders(ui, current);
            AirAltitudeSlider.SyncUI(ui);
            AirControlPatches.RefreshStatus(ui);
            if (MessageLog.instance != null)
                MessageLog.instance.SendMessageToLog(automatic ? "AutoDogfightOn" : "AutoDogfightOff",
                    TrainerLocale.T(automatic ? "airctrl.msg.auto_on" : "airctrl.msg.manual_on"),
                    LogMessageType.Combat, false);
        }

        private static void SyncManualSliders(CombatInterface ui, Unit current)
        {
            if (ui.turnChange != null) ui.turnChange.value = current.unitAir.rollRate;
            if (ui.heightChange != null) ui.heightChange.value = current.unitAir.pitchRate;
            if (ui.speedChange != null) ui.speedChange.value = current.wantedSpeed;
        }

        private static void TakeManualControl(Unit u)
        {
            var ai = u.unitAIAir;
            ai.focusedUnit = null;
            ai.retreating = false;
            ai.goAttack = false;
            ai.goSearch = false;
            u.unitAir.escapeFrom = null;
            if (ai.currentManeuvre != Maneuvre.Shot_Down) ai.currentManeuvre = Maneuvre.None;
            if (u.weaponParticle != null) u.weaponParticle.FireAll(false);
            if (IsPlayerAir(ai.followingUnit)) ai.currentAIAction = AIAction.Follow_Unit;
            else if (ai.currentAIAction == AIAction.Attack_Unit || ai.currentAIAction == AIAction.Retreat)
                ai.currentAIAction = AIAction.Nothing;
        }

        private static void SyncToggle(Toggle toggle, bool automatic)
        {
            if (toggle == null || toggle.isOn == automatic) return;
            // Unity 5.6 has no SetIsOnWithoutNotify. The native callback clears selected waypoints.
            var listeners = toggle.onValueChanged;
            try
            {
                toggle.onValueChanged = new Toggle.ToggleEvent();
                toggle.isOn = automatic;
            }
            finally { toggle.onValueChanged = listeners; }
        }

        internal static void Reset()
        {
            visited.Clear();
            CancelFrame = -1;
            ClearSquadron(true);
            AirDropOverlay.Dispose();
            AirAltitudeSlider.Reset();
            AirControlPatches.ResetStatus();
        }
    }
}
