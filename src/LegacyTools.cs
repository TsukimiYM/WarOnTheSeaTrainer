using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace WotsTrainer109A
{
    internal static class LegacyTools
    {
        private const int PlayerFactionIndex = (int)Faction.Player;
        private const long CommandPointLimit = 999999999L;
        private const float TargetFireControlSolution = 0.99f;
        private const float MaxValidFireControlSolution = 1.0f;
        private const float AutoRepairIntervalSeconds = 0.4f;
        private const int WeaponMagazineFloor = 2000;
        private const float AirGunSecondsFloor = 9999f;
        private const int BaseFullIntegrity = 100;
        private const int BaseFacilityMinLevel = 5;
        private const int BaseStockpileFloor = 5000;

        private static readonly MethodInfo TakeOverLocationMethod = AccessTools.Method(
            typeof(CampaignManager),
            "TakeOverMapLocation",
            new[] { typeof(MapLocation), typeof(bool), typeof(bool) });

        internal static bool FastSolutions;
        internal static bool AutoRepair;
        internal static bool FastLaunch;
        internal static readonly HashSet<MobileMapObject> EnhancedFleets = new HashSet<MobileMapObject>();

        private static CombatInterface activeCombat;
        private static CampaignData activeCampaign;
        private static float nextRepairTimestamp;

        internal static CombatInterface Combat
        {
            get
            {
                CombatInterface ui = CombatInterface.instance;
                return ui != null && ui.gameObject.activeInHierarchy ? ui : null;
            }
        }

        internal static bool IsPlayer(Unit unit)
        {
            return unit != null && !unit.isDestroyed && unit.faction == Faction.Player;
        }

        internal static void Tick()
        {
            CombatInterface ui = Combat;
            if (ui == null) return;
            if (FastSolutions) MaintainFireControlSolution(ui);
            if (AutoRepair) StepScheduledRepairs();
        }

        internal static void MarkCampaignSynced()
        {
            activeCampaign = FleetTools.Campaign;
        }

        internal static void SyncSessionBoundaries()
        {
            CampaignData currentCampaign = FleetTools.Campaign;
            if (!ReferenceEquals(activeCampaign, currentCampaign))
            {
                activeCampaign = currentCampaign;
                if (currentCampaign == null) CampaignSidecar.ResetToMenu();
            }

            CombatInterface currentCombat = Combat;
            if (!ReferenceEquals(activeCombat, currentCombat))
            {
                UnitBoosts.ClearAll();
                activeCombat = currentCombat;
                AutoRepair = false;
                FastSolutions = false;
                PlayerAirDefense.Enabled = false;
                nextRepairTimestamp = 0f;
            }
        }

        private static void MaintainFireControlSolution(CombatInterface ui)
        {
            Unit attacker = ui.currentUnit;
            Unit target = ResolveFocusedEnemy(attacker);
            if (target == null || target.unitSea == null || target.unitSea.attackingVesselTMAData == null) return;
            TMAData track;
            if (target.unitSea.attackingVesselTMAData.TryGetValue(attacker, out track))
                ApplyFireControlFloor(track);
        }

        private static Unit ResolveFocusedEnemy(Unit attacker)
        {
            if (!IsPlayer(attacker) || attacker.unitAI == null) return null;
            Unit target = attacker.unitAI.focusedUnit;
            if (target == null || target.isDestroyed || target.faction != Faction.Enemy) return null;
            return target;
        }

        internal static void ApplyFireControlFloor(TMAData track)
        {
            if (track == null) return;
            float current = track.currentSolution;
            if (!IsFinite(current) || current < TargetFireControlSolution || current > MaxValidFireControlSolution)
                track.currentSolution = TargetFireControlSolution;
        }

        private static void StepScheduledRepairs()
        {
            float now = Time.realtimeSinceStartup;
            if (now < nextRepairTimestamp) return;
            nextRepairTimestamp = now + AutoRepairIntervalSeconds;
            foreach (Unit ship in ResolvePlayerTargets())
                RepairHull(ship);
        }

        private static void RepairHull(Unit ship)
        {
            if (!IsPlayer(ship) || ship.damageableSea == null) return;
            DamageableSea damage = ship.damageableSea;
            var affected = new HashSet<string>();
            AddRangeIfPresent(affected, damage.cellsBurning);
            AddRangeIfPresent(affected, damage.cellsFlooded);
            AddRangeIfPresent(affected, damage.cellsOffline);
            AddRangeIfPresent(affected, damage.cellsDamaged);
            if (affected.Count == 0) return;

            if (damage.cellsFlooded != null && damage.cellsFlooded.Count > 0)
            {
                string[] floodedSnapshot = damage.cellsFlooded.ToArray();
                for (int i = 0; i < floodedSnapshot.Length; i++)
                    damage.UnfloodCompartment(floodedSnapshot[i]);
            }

            foreach (string cellId in affected)
                damage.RepairCompartment(cellId);
        }

        private static void AddRangeIfPresent(HashSet<string> destination, List<string> source)
        {
            if (source == null) return;
            for (int i = 0; i < source.Count; i++)
                destination.Add(source[i]);
        }

        internal static List<Unit> ResolvePlayerTargets()
        {
            var targets = new List<Unit>();
            var seen = new HashSet<Unit>();
            RosterInterface roster = RosterInterface.instance;
            if (roster != null)
            {
                List<Unit> selected = roster.GetSelectedRosterUnits();
                if (selected != null)
                {
                    for (int i = 0; i < selected.Count; i++)
                    {
                        Unit candidate = selected[i];
                        if (IsPlayer(candidate) && seen.Add(candidate))
                            targets.Add(candidate);
                    }
                }
            }
            if (targets.Count == 0)
            {
                CombatInterface ui = Combat;
                if (ui != null && IsPlayer(ui.currentUnit))
                    targets.Add(ui.currentUnit);
            }
            return targets;
        }

        internal static int ReplenishSelectedUnits()
        {
            List<Unit> targets = ResolvePlayerTargets();
            for (int i = 0; i < targets.Count; i++)
                RefillUnitOrdnance(targets[i], WeaponMagazineFloor, AirGunSecondsFloor);
            return targets.Count;
        }

        private static void RefillUnitOrdnance(Unit unit, int minMagazineRounds, float minAirGunSeconds)
        {
            if (unit.weapons != null)
            {
                for (int i = 0; i < unit.weapons.Count; i++)
                {
                    Weapon weapon = unit.weapons[i];
                    if (weapon == null || weapon.parentUnit != unit) continue;
                    if (!(weapon is WeaponRepeat && weapon.usePositions && weapon.destroyBaseTransforms))
                        weapon.totalNumberFired = 0;
                    WeaponMount mount = weapon as WeaponMount;
                    if (mount != null)
                        ApplyMagazineFloor(mount.ammoRemaining, minMagazineRounds);
                }
            }
            if (unit.unitAir != null)
                RefillAirborneGuns(unit, minAirGunSeconds);
        }

        internal static void ApplyMagazineFloor(int[,] magazine, int minimumRounds)
        {
            if (magazine == null) return;
            int rows = magazine.GetLength(0);
            int cols = magazine.GetLength(1);
            for (int row = 0; row < rows; row++)
            {
                for (int col = 0; col < cols; col++)
                    RaiseFloor(ref magazine[row, col], minimumRounds);
            }
        }

        private static void RefillAirborneGuns(Unit aircraft, float minimumSeconds)
        {
            WeaponParticle[] guns = aircraft.GetComponentsInChildren<WeaponParticle>(true);
            if (guns == null) return;
            for (int i = 0; i < guns.Length; i++)
            {
                WeaponParticle gun = guns[i];
                if (gun != null && gun.parentUnit == aircraft)
                    RaiseFloor(ref gun.secondsFiring, minimumSeconds);
            }
        }

        internal static bool SinkFocusedEnemyShip()
        {
            CombatInterface ui = Combat;
            if (ui == null) return false;
            Unit target = ResolveFocusedEnemy(ui.currentUnit);
            if (target == null || target.damageableSea == null) return false;
            target.damageableSea.SinkShip();
            return true;
        }

        internal static bool ApplyCommandPointsDelta(long delta, out string result)
        {
            if (delta == 0)
            {
                result = TrainerLocale.T("campaign.cp_zero");
                return false;
            }
            CampaignData campaign = FleetTools.Campaign;
            CampaignInterface ui = CampaignInterface.instance;
            if (campaign == null || ui == null)
            {
                result = TrainerLocale.T("common.enter_campaign_first");
                return false;
            }
            if (campaign.commandPoints == null || campaign.commandPoints.Length <= PlayerFactionIndex ||
                campaign.commandBonusPoints == null || campaign.commandBonusPoints.Length <= PlayerFactionIndex ||
                campaign.commandPointSpent == null || campaign.commandPointSpent.Length <= PlayerFactionIndex)
            {
                result = TrainerLocale.T("campaign.cp_unavailable");
                return false;
            }

            long points = campaign.commandPoints[PlayerFactionIndex];
            long available = points + campaign.commandBonusPoints[PlayerFactionIndex]
                - campaign.commandPointSpent[PlayerFactionIndex];
            // Bound the delta before addition, including Int64.MinValue and Int64.MaxValue.
            long effective;
            if (delta > 0)
            {
                effective = Math.Min(delta, CommandPointLimit - Math.Max(points, available));
                if (effective <= 0)
                {
                    result = TrainerLocale.T("campaign.cp_maxed");
                    return false;
                }
            }
            else
            {
                if (available <= 0)
                {
                    result = TrainerLocale.T("campaign.cp_empty");
                    return false;
                }
                effective = Math.Max(delta, Math.Max(-available, Int32.MinValue - points));
                if (effective == 0)
                {
                    result = TrainerLocale.T("campaign.cp_mined");
                    return false;
                }
            }

            campaign.commandPoints[PlayerFactionIndex] = (int)(points + effective);
            ui.SetCommandTotal();
            result = TrainerLocale.F(effective > 0 ? "campaign.cp_added" : "campaign.cp_deducted",
                Math.Abs(effective), available + effective);
            return true;
        }

        internal static bool IsFleetSensorEnhanced(MobileMapObject fleet)
        {
            return FleetTools.IsPlayerSea(fleet) && EnhancedFleets.Contains(fleet);
        }

        internal static void RefreshEnhancedFleets()
        {
            EnhancedFleets.RemoveWhere(fleet => fleet == null);
            CampaignManager manager = CampaignManager.instance;
            if (manager == null || manager.playerMobile == null) return;
            foreach (var marker in manager.playerMobile)
            {
                if (marker == null) continue;
                MobileMapObject fleet = marker.mobileMapObject;
                if (IsFleetSensorEnhanced(fleet)) manager.SetMobileMapObjectSensors(fleet);
            }
        }

        internal static string ToggleSelectedFleetSensorBoost()
        {
            MobileMapObject fleet = FleetTools.SelectedFleet();
            if (fleet == null) return TrainerLocale.T("campaign.msg.select_friendly_fleet");
            CampaignManager manager = CampaignManager.instance;
            if (manager == null) return TrainerLocale.T("common.enter_campaign_first");
            bool enabled = EnhancedFleets.Add(fleet);
            if (!enabled) EnhancedFleets.Remove(fleet);
            manager.SetMobileMapObjectSensors(fleet);
            return enabled ? TrainerLocale.F("campaign.msg.fleet_sensor_on", GamePatches.SensorMultiplier.ToString("G", System.Globalization.CultureInfo.InvariantCulture))
                : TrainerLocale.T("campaign.msg.fleet_sensor_off");
        }

        internal static MapLocation SelectedLocation()
        {
            CampaignInterface ui = CampaignInterface.instance;
            if (ui == null || ui.currentMapObject == null) return null;
            return ui.currentMapObject.GetComponent<MapLocation>();
        }

        internal enum BaseReinforceStatus
        {
            Failed = 0,
            PartialSuccess = 1,
            FullSuccess = 2
        }

        internal struct BaseReinforceResult
        {
            internal readonly BaseReinforceStatus Status;
            internal readonly string Message;
            internal readonly string[] SkippedResources;
            internal readonly bool OverlayRefreshFailed;
            internal readonly bool SelectionRefreshFailed;

            internal BaseReinforceResult(
                BaseReinforceStatus status,
                string message,
                string[] skippedResources,
                bool overlayRefreshFailed,
                bool selectionRefreshFailed = false)
            {
                Status = status;
                Message = message;
                SkippedResources = skippedResources ?? new string[0];
                OverlayRefreshFailed = overlayRefreshFailed;
                SelectionRefreshFailed = selectionRefreshFailed;
            }
        }

        internal sealed class BaseRangeOverlayOps
        {
            internal int LocationCount;
            internal bool LocationsValid;
            internal bool HasOverlay = true;
            internal bool ConfigShown;
            internal bool OverlayActive;
            internal bool HasPrefab;
            internal Func<int> GetRendererCount;
            internal Func<int, bool> IsRendererValid;
            internal Func<int, object> GetRendererIdentity;
            internal Func<int, bool> IsRendererBound;
            internal Action ClearRenderers;
            internal Action CreateRenderers;
            internal Action SetRadii;
            internal Action<bool> SetActive;
            internal Action<bool> SetConfig;
        }

        private sealed class MapRadiiBinding
        {
            private readonly MapRadii overlay;
            private readonly Config config;
            private readonly CampaignManager manager;
            private readonly List<GameObject> createdDuringLastAttempt = new List<GameObject>();

            internal MapRadiiBinding(MapRadii overlay, Config config, CampaignManager manager)
            {
                this.overlay = overlay;
                this.config = config;
                this.manager = manager;
            }

            internal int GetRendererCount()
            {
                return overlay == null || overlay.mapRadiiMeshRenderers == null ? 0 : overlay.mapRadiiMeshRenderers.Count;
            }

            internal bool IsRendererValid(int index)
            {
                if (overlay == null || overlay.mapRadiiMeshRenderers == null || index < 0 || index >= overlay.mapRadiiMeshRenderers.Count)
                    return false;
                MeshRenderer renderer = overlay.mapRadiiMeshRenderers[index];
                return renderer != null && renderer.transform != null;
            }

            internal object GetRendererIdentity(int index)
            {
                if (overlay == null || overlay.mapRadiiMeshRenderers == null || index < 0 || index >= overlay.mapRadiiMeshRenderers.Count)
                    return null;
                return overlay.mapRadiiMeshRenderers[index];
            }

            internal bool IsRendererBound(int index)
            {
                if (overlay == null || overlay.transform == null || overlay.mapRadiiMeshRenderers == null ||
                    manager == null || manager.landMapLocations == null || manager.landMapLocations.Count == 0 ||
                    index < 0 || index >= overlay.mapRadiiMeshRenderers.Count)
                    return false;

                MeshRenderer renderer = overlay.mapRadiiMeshRenderers[index];
                if (renderer == null || renderer.transform == null || renderer.transform.parent != overlay.transform)
                    return false;

                MapLocation loc = manager.landMapLocations[index % manager.landMapLocations.Count];
                return !object.ReferenceEquals(loc, null) && IsPositionMatchingBase(renderer.transform.localPosition, loc.locationPosition);
            }

            internal void ClearRenderers()
            {
                if (overlay == null) return;
                if (overlay.mapRadiiMeshRenderers == null)
                    overlay.mapRadiiMeshRenderers = new List<MeshRenderer>();

                var destroyed = new HashSet<GameObject>();
                int orphanCount = 0;

                for (int i = 0; i < overlay.mapRadiiMeshRenderers.Count; i++)
                {
                    MeshRenderer renderer = overlay.mapRadiiMeshRenderers[i];
                    if (renderer == null || renderer.gameObject == null) continue;
                    if (overlay.transform != null && renderer.transform != null && renderer.transform.parent != overlay.transform)
                    {
                        TrainerPlugin.ReportWarning("跳过非范围图层子节点的渲染器清理: " + renderer.gameObject.name);
                        continue;
                    }
                    if (!destroyed.Add(renderer.gameObject)) continue;
                    try
                    {
                        renderer.gameObject.SetActive(false);
                        UnityEngine.Object.Destroy(renderer.gameObject);
                    }
                    catch (Exception error)
                    {
                        TrainerPlugin.Report(error);
                    }
                }
                overlay.mapRadiiMeshRenderers.Clear();

                for (int i = 0; i < createdDuringLastAttempt.Count; i++)
                {
                    GameObject tracked = createdDuringLastAttempt[i];
                    if (tracked == null || tracked.transform == null) continue;
                    if (overlay.transform != null && tracked.transform.parent != overlay.transform) continue;
                    if (!destroyed.Add(tracked)) continue;
                    orphanCount++;
                    try
                    {
                        tracked.SetActive(false);
                        UnityEngine.Object.Destroy(tracked);
                    }
                    catch (Exception error)
                    {
                        TrainerPlugin.Report(error);
                    }
                }
                createdDuringLastAttempt.Clear();

                if (overlay.transform != null && overlay.mapRadius != null &&
                    manager != null && manager.landMapLocations != null && manager.landMapLocations.Count > 0)
                {
                    string cloneName = overlay.mapRadius.name + "(Clone)";
                    var children = new List<Transform>(overlay.transform.childCount);
                    for (int i = 0; i < overlay.transform.childCount; i++)
                        children.Add(overlay.transform.GetChild(i));

                    for (int i = 0; i < children.Count; i++)
                    {
                        Transform child = children[i];
                        if (child == null || child.gameObject == null) continue;
                        if (destroyed.Contains(child.gameObject)) continue;
                        if (!String.Equals(child.name, cloneName, StringComparison.Ordinal)) continue;
                        if (!MatchesAnyBasePosition(child.localPosition, manager.landMapLocations)) continue;
                        if (!destroyed.Add(child.gameObject)) continue;
                        orphanCount++;
                        try
                        {
                            child.gameObject.SetActive(false);
                            UnityEngine.Object.Destroy(child.gameObject);
                        }
                        catch (Exception error)
                        {
                            TrainerPlugin.Report(error);
                        }
                    }
                }

                if (orphanCount > 0)
                    TrainerPlugin.ReportWarning("清理基地范围图层孤儿对象数: " + orphanCount);
            }

            internal void CreateRenderers()
            {
                if (overlay == null)
                    throw new InvalidOperationException(TrainerLocale.T("campaign.msg.no_range_layer"));
                if (overlay.mapRadiiMeshRenderers == null)
                    overlay.mapRadiiMeshRenderers = new List<MeshRenderer>();

                var preExisting = new HashSet<Transform>();
                if (overlay.transform != null)
                {
                    for (int i = 0; i < overlay.transform.childCount; i++)
                        preExisting.Add(overlay.transform.GetChild(i));
                }

                createdDuringLastAttempt.Clear();
                try
                {
                    overlay.CreateMapRadii();
                }
                finally
                {
                    if (overlay.transform != null)
                    {
                        for (int i = 0; i < overlay.transform.childCount; i++)
                        {
                            Transform child = overlay.transform.GetChild(i);
                            if (child != null && child.gameObject != null && !preExisting.Contains(child))
                                createdDuringLastAttempt.Add(child.gameObject);
                        }
                    }
                }
            }

            internal void SetRadii()
            {
                if (overlay == null)
                    throw new InvalidOperationException(TrainerLocale.T("campaign.msg.no_range_layer"));
                overlay.SetMapRadii();
            }

            internal void SetActive(bool active)
            {
                if (overlay != null && overlay.gameObject != null)
                    overlay.gameObject.SetActive(active);
            }

            internal void SetConfig(bool shown)
            {
                if (config != null)
                    config.showCampaignLocationRadii = shown;
            }
        }

        internal static string ReinforceSelectedBase()
        {
            MapLocation location = SelectedLocation();
            if (location == null)
                throw new InvalidOperationException(TrainerLocale.T("campaign.msg.select_friendly_base"));
            BaseReinforceResult result = ReinforceLocation(
                location,
                RefreshSelectedMapObject,
                RefreshBaseRangeOverlayIfVisible);
            if (result.Status == BaseReinforceStatus.Failed)
                throw new InvalidOperationException(result.Message);
            return result.Message;
        }

        internal static BaseReinforceResult ReinforceLocation(
            MapLocation location,
            Action refreshSelection,
            Func<bool> refreshOverlay)
        {
            if (object.ReferenceEquals(location, null) || location.currentFaction != PlayerFactionIndex)
                return new BaseReinforceResult(BaseReinforceStatus.Failed, TrainerLocale.T("campaign.msg.select_friendly_base"), null, false, false);

            UpgradeBaseInfrastructure(location);
            string[] skipped = ReplenishBaseStockpiles(location, BaseStockpileFloor);

            bool selectionOk = true;
            if (refreshSelection != null)
            {
                try { refreshSelection(); }
                catch (Exception error)
                {
                    selectionOk = false;
                    TrainerPlugin.Report(error);
                }
            }

            bool overlayOk = true;
            if (refreshOverlay != null)
            {
                try { overlayOk = refreshOverlay(); }
                catch (Exception error)
                {
                    overlayOk = false;
                    TrainerPlugin.Report(error);
                }
            }

            if (skipped.Length == 0 && selectionOk && overlayOk)
                return new BaseReinforceResult(BaseReinforceStatus.FullSuccess, TrainerLocale.T("campaign.msg.base_reinforced"), skipped, false, false);

            var issues = new List<string>();
            if (skipped.Length > 0)
                issues.Add(TrainerLocale.F("campaign.msg.resources_skipped", String.Join(TrainerLocale.IsCompactCjk ? "、" : ", ", skipped)));
            if (!selectionOk)
                issues.Add(TrainerLocale.T("campaign.msg.note_panel_refresh"));
            if (!overlayOk)
            {
                issues.Add(skipped.Length == 0 && selectionOk
                    ? TrainerLocale.T("campaign.msg.note_range_updated_closed")
                    : TrainerLocale.T("campaign.msg.note_range_closed"));
            }
            string detail = TrainerLocale.F("campaign.msg.base_partial", String.Join(TrainerLocale.IsCompactCjk ? "；" : "; ", issues.ToArray()));
            return new BaseReinforceResult(BaseReinforceStatus.PartialSuccess, detail, skipped, !overlayOk, !selectionOk);
        }

        private static void UpgradeBaseInfrastructure(MapLocation location)
        {
            location.integrity = BaseFullIntegrity;
            location.createShips = true;
            RaiseFloor(ref location.portLevel, BaseFacilityMinLevel);
            RaiseFloor(ref location.airfieldLevel, BaseFacilityMinLevel);
            location.aircraftCooldown = 0f;
        }

        private static string[] ReplenishBaseStockpiles(MapLocation location, int minimumStock)
        {
            var skipped = new List<string>();
            if (!ApplyStockpileFloor(location.troops, minimumStock)) skipped.Add(TrainerLocale.T("campaign.msg.res_troops"));
            if (!ApplyStockpileFloor(location.supplies, minimumStock)) skipped.Add(TrainerLocale.T("campaign.msg.res_supplies"));
            if (!ApplyStockpileFloor(location.engineering, minimumStock)) skipped.Add(TrainerLocale.T("campaign.msg.res_engineering"));
            if (!ApplyStockpileFloor(location.fuel, minimumStock)) skipped.Add(TrainerLocale.T("campaign.msg.res_fuel"));
            return skipped.ToArray();
        }

        internal static bool ApplyStockpileFloor(int[] stockpile, int minimumStock)
        {
            if (stockpile == null || stockpile.Length <= PlayerFactionIndex) return false;
            RaiseFloor(ref stockpile[PlayerFactionIndex], minimumStock);
            return true;
        }

        internal static bool CanCaptureLocation(CampaignManager manager, MapLocation location)
        {
            return !object.ReferenceEquals(manager, null)
                && !object.ReferenceEquals(manager.campaignData, null)
                && !object.ReferenceEquals(location, null)
                && manager.AllowTakeOverLocation(location);
        }

        private static bool HasBothFactionSlots(int[] values)
        {
            return values != null && values.Length >= 2;
        }

        private static bool HasPlayerSlot(IList<int> values)
        {
            return values != null && values.Count > PlayerFactionIndex;
        }

        private static Exception UnwrapException(Exception error)
        {
            while (error is TargetInvocationException && error.InnerException != null)
                error = error.InnerException;
            return error;
        }

        internal static bool HasUnrelocatableReturningEnemyFleet(
            CampaignManager manager,
            MapLocation location,
            CampaignAI ai)
        {
            if (object.ReferenceEquals(manager, null) ||
                object.ReferenceEquals(manager.campaignData, null) ||
                object.ReferenceEquals(location, null) ||
                manager.otherMobile == null ||
                manager.otherMobile.Count == 0 ||
                object.ReferenceEquals(location.gameObjectAnimator, null) ||
                object.ReferenceEquals(ai, null) ||
                ai.seaMissions == null)
                return false;

            if (manager.landMapLocations != null)
            {
                for (int i = 0; i < manager.landMapLocations.Count; i++)
                {
                    MapLocation candidate = manager.landMapLocations[i];
                    if (!object.ReferenceEquals(candidate, null) &&
                        !object.ReferenceEquals(candidate, location) &&
                        candidate.currentFaction == (int)Faction.Enemy)
                        return false;
                }
            }

            Vector2 locationPos = location.gameObjectAnimator.currentMap2DLocation;
            for (int i = 0; i < manager.otherMobile.Count; i++)
            {
                WorldMapStrategyKit.GameObjectAnimator mobile = manager.otherMobile[i];
                if (object.ReferenceEquals(mobile, null) ||
                    mobile.type != 0 ||
                    object.ReferenceEquals(mobile.mobileMapObject, null))
                    continue;

                int missionIndex = mobile.mobileMapObject.missionIndex;
                if (missionIndex < 0 || missionIndex >= ai.seaMissions.Count) continue;
                MissionData mission = ai.seaMissions[missionIndex];
                if (object.ReferenceEquals(mission, null) || mission.missionType != MissionType.Home) continue;

                float distanceKm = manager.GetDistanceInMetresBetweenMapObjects(
                    mobile.mobileMapObject.homePosition,
                    locationPos) / 1000f;
                if (distanceKm <= 10f)
                    return true;
            }
            return false;
        }

        private static void InvokeTakeOverMapLocation(CampaignManager manager, MapLocation location, bool clearLoser)
        {
            if (TakeOverLocationMethod == null)
                throw new InvalidOperationException(TrainerLocale.T("campaign.msg.capture_unavailable"));
            TakeOverLocationMethod.Invoke(manager, new object[] { location, true, clearLoser });
        }

        internal static string CaptureSelectedBase()
        {
            MapLocation location = SelectedLocation();
            if (location == null)
                throw new InvalidOperationException(TrainerLocale.T("campaign.msg.select_non_friendly_base"));
            CampaignManager manager = CampaignManager.instance;
            if (manager == null || manager.campaignData == null || CampaignInterface.instance == null || TakeOverLocationMethod == null)
                throw new InvalidOperationException(TrainerLocale.T("campaign.msg.capture_unavailable"));
            return CaptureLocation(
                manager,
                location,
                CampaignAI.instance,
                InvokeTakeOverMapLocation,
                RefreshSelectedMapObject,
                RefreshBaseRangeOverlayIfVisible);
        }

        internal static string CaptureLocation(
            CampaignManager manager,
            MapLocation location,
            Action<CampaignManager, MapLocation, bool> takeOverAction,
            Action refreshSelection,
            Func<bool> refreshOverlay)
        {
            return CaptureLocation(manager, location, null, takeOverAction, refreshSelection, refreshOverlay);
        }

        internal static string CaptureLocation(
            CampaignManager manager,
            MapLocation location,
            CampaignAI ai,
            Action<CampaignManager, MapLocation, bool> takeOverAction,
            Action refreshSelection,
            Func<bool> refreshOverlay)
        {
            if (object.ReferenceEquals(location, null) || location.currentFaction == PlayerFactionIndex)
                throw new InvalidOperationException(TrainerLocale.T("campaign.msg.select_non_friendly_base"));
            if (object.ReferenceEquals(manager, null) || object.ReferenceEquals(manager.campaignData, null) || takeOverAction == null)
                throw new InvalidOperationException(TrainerLocale.T("campaign.msg.capture_unavailable"));
            if (!CanCaptureLocation(manager, location))
                throw new InvalidOperationException(TrainerLocale.T("campaign.msg.capture_protected"));
            if (!HasPlayerSlot(manager.campaignData.maxPort) || !HasPlayerSlot(manager.campaignData.maxAirfield))
                throw new InvalidOperationException(TrainerLocale.T("campaign.msg.capture_no_cap"));
            if (HasUnrelocatableReturningEnemyFleet(manager, location, ai))
                throw new InvalidOperationException(TrainerLocale.T("campaign.msg.capture_last_enemy_returning"));

            int initialFaction = location.currentFaction;
            bool clearLoser = HasBothFactionSlots(location.engineering) && HasBothFactionSlots(location.fuel);
            int initialEng0 = clearLoser ? location.engineering[0] : 0;
            int initialEng1 = clearLoser ? location.engineering[1] : 0;
            int initialFuel0 = clearLoser ? location.fuel[0] : 0;
            int initialFuel1 = clearLoser ? location.fuel[1] : 0;

            Exception takeOverError = null;
            try
            {
                takeOverAction(manager, location, clearLoser);
            }
            catch (Exception error)
            {
                takeOverError = UnwrapException(error);
                TrainerPlugin.Report(takeOverError);
            }

            bool factionChangedToPlayer = location.currentFaction == PlayerFactionIndex;
            bool factionChanged = location.currentFaction != initialFaction;
            bool stockpilesMutated = clearLoser && (
                location.engineering[0] != initialEng0 ||
                location.engineering[1] != initialEng1 ||
                location.fuel[0] != initialFuel0 ||
                location.fuel[1] != initialFuel1);

            if (takeOverError != null)
            {
                if (!factionChanged && !stockpilesMutated)
                {
                    if (takeOverError is InvalidOperationException)
                        throw takeOverError;
                    throw new InvalidOperationException(TrainerLocale.T("campaign.msg.capture_failed"));
                }
                if (!factionChangedToPlayer)
                    throw new InvalidOperationException(TrainerLocale.T("campaign.msg.capture_error_unchanged"));

                bool partialSelectionOk = RunCaptureSelectionRefresh(refreshSelection);
                bool partialOverlayOk = RunCaptureOverlayRefresh(refreshOverlay);
                var partialNotes = new List<string>();
                partialNotes.Add(TrainerLocale.T("campaign.msg.note_partial_commit"));
                if (!clearLoser) partialNotes.Add(TrainerLocale.T("campaign.msg.note_skip_stock"));
                if (!partialSelectionOk) partialNotes.Add(TrainerLocale.T("campaign.msg.note_panel_refresh_short"));
                if (!partialOverlayOk) partialNotes.Add(TrainerLocale.T("campaign.msg.note_range_closed"));
                return TrainerLocale.F("campaign.msg.capture_error_owned", String.Join(TrainerLocale.IsCompactCjk ? "；" : "; ", partialNotes.ToArray()));
            }

            if (!factionChangedToPlayer)
            {
                if (stockpilesMutated)
                    throw new InvalidOperationException(TrainerLocale.T("campaign.msg.capture_no_effect_dirty"));
                throw new InvalidOperationException(TrainerLocale.T("campaign.msg.capture_no_effect"));
            }

            bool selectionOk = RunCaptureSelectionRefresh(refreshSelection);
            bool overlayOk = RunCaptureOverlayRefresh(refreshOverlay);

            var notes = new List<string>();
            if (!clearLoser)
                notes.Add(TrainerLocale.T("campaign.msg.note_skip_stock"));
            if (!selectionOk)
                notes.Add(TrainerLocale.T("campaign.msg.note_panel_refresh"));
            if (!overlayOk)
                notes.Add(TrainerLocale.T("campaign.msg.note_range_closed"));

            if (notes.Count == 0)
                return TrainerLocale.T("campaign.msg.capture_done");
            return TrainerLocale.F("campaign.msg.capture_done_notes", String.Join(TrainerLocale.IsCompactCjk ? "；" : "; ", notes.ToArray()));
        }

        private static bool RunCaptureSelectionRefresh(Action refreshSelection)
        {
            if (refreshSelection == null) return true;
            try
            {
                refreshSelection();
                return true;
            }
            catch (Exception error)
            {
                TrainerPlugin.Report(error);
                return false;
            }
        }

        private static bool RunCaptureOverlayRefresh(Func<bool> refreshOverlay)
        {
            if (refreshOverlay == null) return true;
            try
            {
                return refreshOverlay();
            }
            catch (Exception error)
            {
                TrainerPlugin.Report(error);
                return false;
            }
        }

        internal static string IgniteSelectedEnemyBase()
        {
            CampaignInterface ui = CampaignInterface.instance;
            MapLocation location = SelectedLocation();
            if (ui == null || location == null || location.currentFaction != (int)Faction.Enemy)
                return TrainerLocale.T("campaign.msg.select_enemy_base");
            ui.SetFireToLocation(location, true);
            return TrainerLocale.T("common.done");
        }

        private static void RefreshSelectedMapObject()
        {
            CampaignInterface ui = CampaignInterface.instance;
            if (ui != null && ui.currentMapObject != null)
                ui.SelectMapObject(ui.currentMapObject);
        }

        internal static string ToggleWaypointLayer()
        {
            CampaignManager manager = CampaignManager.instance;
            Transform layer = manager == null ? null : manager.transform.Find("NavPoints");
            if (layer == null) return TrainerLocale.T("campaign.msg.no_waypoint_layer");
            bool nextState = !layer.gameObject.activeSelf;
            layer.gameObject.SetActive(nextState);
            return TrainerLocale.T(nextState ? "campaign.msg.waypoints_shown" : "campaign.msg.waypoints_hidden");
        }

        internal static string ToggleBaseRangeOverlay()
        {
            return ToggleBaseRangeOverlayCore(
                CreateBaseRangeOverlayOps(MapRadii.instance, Config.instance, CampaignManager.instance));
        }

        private static bool RefreshBaseRangeOverlayIfVisible()
        {
            Config config = Config.instance;
            if (config == null || !config.showCampaignLocationRadii) return true;
            return RefreshBaseRangeOverlayCore(
                CreateBaseRangeOverlayOps(MapRadii.instance, config, CampaignManager.instance));
        }

        private static BaseRangeOverlayOps CreateBaseRangeOverlayOps(
            MapRadii overlay,
            Config config,
            CampaignManager manager)
        {
            if (config == null)
                return null;

            bool hasOverlay = overlay != null && overlay.gameObject != null;
            bool locationsValid = manager != null && manager.campaignData != null &&
                manager.landMapLocations != null && manager.landMapLocations.Count > 0;
            if (locationsValid)
            {
                for (int i = 0; i < manager.landMapLocations.Count; i++)
                {
                    if (manager.landMapLocations[i] == null)
                    {
                        locationsValid = false;
                        break;
                    }
                }
            }

            var binding = new MapRadiiBinding(overlay, config, manager);
            var ops = new BaseRangeOverlayOps
            {
                LocationCount = manager != null && manager.landMapLocations != null ? manager.landMapLocations.Count : 0,
                LocationsValid = locationsValid,
                HasOverlay = hasOverlay,
                ConfigShown = config.showCampaignLocationRadii,
                OverlayActive = hasOverlay && overlay.gameObject.activeSelf,
                HasPrefab = hasOverlay && HasValidRadiusPrefab(overlay.mapRadius),
                SetConfig = binding.SetConfig
            };
            if (hasOverlay)
            {
                ops.GetRendererCount = binding.GetRendererCount;
                ops.IsRendererValid = binding.IsRendererValid;
                ops.GetRendererIdentity = binding.GetRendererIdentity;
                ops.IsRendererBound = binding.IsRendererBound;
                ops.ClearRenderers = binding.ClearRenderers;
                ops.CreateRenderers = binding.CreateRenderers;
                ops.SetRadii = binding.SetRadii;
                ops.SetActive = binding.SetActive;
            }
            return ops;
        }

        internal static bool HasValidRadiusPrefab(GameObject prefab)
        {
            return prefab != null && prefab.GetComponent<MeshRenderer>() != null;
        }

        internal static Vector3 ExpectedRadiusLocalPosition(Vector3 locationPosition)
        {
            Vector3 pos = locationPosition * 200f;
            pos.y *= 0.5f;
            return pos;
        }

        internal static bool IsPositionMatchingBase(Vector3 actualLocalPos, Vector3 locationPosition)
        {
            return (actualLocalPos - ExpectedRadiusLocalPosition(locationPosition)).sqrMagnitude <= 0.01f;
        }

        private static bool MatchesAnyBasePosition(Vector3 actualLocalPos, List<MapLocation> locations)
        {
            if (locations == null) return false;
            for (int i = 0; i < locations.Count; i++)
            {
                MapLocation loc = locations[i];
                if (!object.ReferenceEquals(loc, null) && IsPositionMatchingBase(actualLocalPos, loc.locationPosition))
                    return true;
            }
            return false;
        }

        internal static bool AreBaseRangeMeshesReady(BaseRangeOverlayOps ops, int expectedCount)
        {
            if (ops == null || !ops.HasOverlay || expectedCount <= 0 ||
                ops.GetRendererCount == null || ops.IsRendererValid == null)
                return false;
            if (ops.GetRendererCount() != expectedCount) return false;

            HashSet<object> seen = ops.GetRendererIdentity != null ? new HashSet<object>() : null;
            for (int i = 0; i < expectedCount; i++)
            {
                if (!ops.IsRendererValid(i)) return false;
                if (seen != null)
                {
                    object identity = ops.GetRendererIdentity(i);
                    if (identity == null || !seen.Add(identity)) return false;
                }
                if (ops.IsRendererBound != null && !ops.IsRendererBound(i)) return false;
            }
            return true;
        }

        internal static void RecoverBaseRangeOverlay(BaseRangeOverlayOps ops, int expectedCount)
        {
            if (ops == null) return;
            if (ops.SetConfig != null)
            {
                try { ops.SetConfig(false); }
                catch (Exception error) { TrainerPlugin.Report(error); }
            }
            if (ops.SetActive != null)
            {
                try { ops.SetActive(false); }
                catch (Exception error) { TrainerPlugin.Report(error); }
            }
            bool shouldClear = expectedCount <= 0;
            if (!shouldClear)
            {
                try { shouldClear = !AreBaseRangeMeshesReady(ops, expectedCount); }
                catch (Exception error)
                {
                    TrainerPlugin.Report(error);
                    shouldClear = true;
                }
            }
            if (shouldClear && ops.ClearRenderers != null)
            {
                try { ops.ClearRenderers(); }
                catch (Exception error) { TrainerPlugin.Report(error); }
            }
        }

        private static void RebuildBaseRangeMeshes(BaseRangeOverlayOps ops, int expectedCount, string invalidMessage)
        {
            if (!ops.HasPrefab)
                throw new InvalidOperationException(TrainerLocale.T("campaign.msg.no_range_layer"));
            if (ops.CreateRenderers == null)
                throw new InvalidOperationException(TrainerLocale.T("campaign.msg.no_range_layer"));
            if (ops.ClearRenderers != null) ops.ClearRenderers();
            ops.CreateRenderers();
            if (!AreBaseRangeMeshesReady(ops, expectedCount))
                throw new InvalidOperationException(invalidMessage);
        }

        internal static string ToggleBaseRangeOverlayCore(BaseRangeOverlayOps ops)
        {
            if (ops == null)
                return TrainerLocale.T("campaign.msg.no_range_layer");

            if (!ops.HasOverlay || !ops.LocationsValid || ops.LocationCount <= 0)
            {
                if (ops.ConfigShown || ops.OverlayActive)
                {
                    RecoverBaseRangeOverlay(ops, 0);
                    return TrainerLocale.T("campaign.msg.range_closed_dirty");
                }
                return TrainerLocale.T("campaign.msg.no_range_layer");
            }

            int expectedCount = ops.LocationCount * 2;
            bool meshesReady = AreBaseRangeMeshesReady(ops, expectedCount);
            bool currentlyShown = ops.ConfigShown && ops.OverlayActive && meshesReady;
            if (currentlyShown)
            {
                if (ops.SetConfig != null) ops.SetConfig(false);
                if (ops.SetActive != null) ops.SetActive(false);
                return TrainerLocale.T("campaign.msg.range_hidden");
            }

            if (!meshesReady && !ops.HasPrefab)
            {
                RecoverBaseRangeOverlay(ops, expectedCount);
                throw new InvalidOperationException(TrainerLocale.T("campaign.msg.no_range_layer"));
            }

            try
            {
                if (!meshesReady)
                    RebuildBaseRangeMeshes(ops, expectedCount, TrainerLocale.T("campaign.msg.note_range_closed"));
                if (ops.SetRadii == null)
                    throw new InvalidOperationException(TrainerLocale.T("campaign.msg.no_range_layer"));
                ops.SetRadii();
                if (ops.SetActive != null) ops.SetActive(true);
                if (ops.SetConfig != null) ops.SetConfig(true);
                return TrainerLocale.T("campaign.msg.range_shown");
            }
            catch
            {
                RecoverBaseRangeOverlay(ops, expectedCount);
                throw;
            }
        }

        internal static bool RefreshBaseRangeOverlayCore(BaseRangeOverlayOps ops)
        {
            if (ops == null)
            {
                TrainerPlugin.Report(new InvalidOperationException("基地范围图层绑定不可用，无法刷新。"));
                return false;
            }
            if (!ops.ConfigShown) return true;
            if (!ops.HasOverlay || !ops.LocationsValid || ops.LocationCount <= 0)
            {
                TrainerPlugin.Report(new InvalidOperationException(!ops.HasOverlay
                    ? "MapRadii 实例不可用，无法刷新基地范围图层，已关闭显示配置。"
                    : "基地列表无效，无法刷新基地范围图层，已关闭显示配置。"));
                RecoverBaseRangeOverlay(ops, 0);
                return false;
            }

            int expectedCount = ops.LocationCount * 2;
            try
            {
                if (!AreBaseRangeMeshesReady(ops, expectedCount))
                    RebuildBaseRangeMeshes(ops, expectedCount, "基地范围圈重建结果无效。");
                if (ops.SetRadii == null)
                    throw new InvalidOperationException(TrainerLocale.T("campaign.msg.no_range_layer"));
                ops.SetRadii();
                if (!ops.OverlayActive && ops.SetActive != null) ops.SetActive(true);
                return true;
            }
            catch (Exception error)
            {
                RecoverBaseRangeOverlay(ops, expectedCount);
                TrainerPlugin.Report(error);
                return false;
            }
        }

        private static bool IsFinite(float value)
        {
            return !Single.IsNaN(value) && !Single.IsInfinity(value);
        }

        internal static void RaiseFloor(ref float value, float minimum)
        {
            if (!IsFinite(value) || value < minimum) value = minimum;
        }

        internal static void RaiseFloor(ref int value, int minimum)
        {
            if (value < minimum) value = minimum;
        }
    }
}
