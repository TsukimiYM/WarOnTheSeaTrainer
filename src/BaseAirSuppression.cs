// Copyright (C) 2026 TsukimiYM | GPL-3.0-only with Host Application Linking Exception (see LICENSE and LICENSE-EXCEPTION.md)
using System;
using System.Collections.Generic;
using HarmonyLib;

namespace WotsTrainer109A
{
    internal static class BaseAirSuppression
    {
        private static readonly HashSet<string> suppressed = new HashSet<string>(StringComparer.Ordinal);

        internal static void Install(Harmony h)
        {
            var ai = typeof(CampaignAI);
            var hooks = typeof(BaseAirSuppression);
            var targetArgs = new[] { typeof(MapLocation), typeof(MobileMapObject) };
            h.Patch(AccessTools.Method(ai, "CheckAirfieldLaunchAirstrikeOnMobile", targetArgs),
                prefix: new HarmonyMethod(hooks, "AllowStrike"));
            h.Patch(AccessTools.Method(ai, "CheckAirfieldLaunchFighterAirSupport", targetArgs),
                prefix: new HarmonyMethod(hooks, "AllowSupport"));
            h.Patch(AccessTools.Method(ai, "CheckAirfieldSelfProtect", new[] { typeof(MapLocation) }),
                prefix: new HarmonyMethod(hooks, "AllowSupport"));
            h.Patch(AccessTools.Method(ai, "CheckStrategicBombing", Type.EmptyTypes),
                prefix: new HarmonyMethod(hooks, "MaskAirfields"),
                finalizer: new HarmonyMethod(hooks, "RestoreAirfields"));
            h.Patch(AccessTools.Method(typeof(CampaignManager), "TakeOverMapLocation",
                new[] { typeof(MapLocation), typeof(bool), typeof(bool) }),
                prefix: new HarmonyMethod(hooks, "BeforeTakeover"));
            h.Patch(AccessTools.Method(typeof(CampaignInterface), "SetFireToLocation",
                new[] { typeof(MapLocation), typeof(bool) }),
                prefix: new HarmonyMethod(hooks, "KeepFire"));
        }

        internal static bool IsSuppressedEnemyBase(MapLocation location)
        {
            return location != null && location.currentFaction == (int)Faction.Enemy &&
                !String.IsNullOrEmpty(location.locationID) && suppressed.Contains(location.locationID);
        }

        private static bool AllowStrike(MapLocation __0) { return !IsSuppressedEnemyBase(__0); }

        private static bool AllowSupport(MapLocation __0, ref bool __result)
        {
            if (!IsSuppressedEnemyBase(__0)) return true;
            __result = false;
            return false;
        }

        // Keep the mask local to this call, including nested or exceptional calls.
        private static void MaskAirfields(out List<KeyValuePair<MapLocation, int>> __state)
        {
            __state = null;
            var manager = CampaignManager.instance;
            if (suppressed.Count == 0 || manager == null || manager.landMapLocations == null) return;
            foreach (var location in manager.landMapLocations)
            {
                if (!IsSuppressedEnemyBase(location) || location.airfieldLevel <= 0) continue;
                if (__state == null) __state = new List<KeyValuePair<MapLocation, int>>();
                __state.Add(new KeyValuePair<MapLocation, int>(location, location.airfieldLevel));
                location.airfieldLevel = 0;
            }
        }

        private static void RestoreAirfields(List<KeyValuePair<MapLocation, int>> __state)
        {
            if (__state == null) return;
            foreach (var entry in __state)
                if (entry.Key != null) entry.Key.airfieldLevel = entry.Value;
        }

        private static void BeforeTakeover(MapLocation __0, bool __1)
        {
            if (__0 != null && __1 && !String.IsNullOrEmpty(__0.locationID))
                suppressed.Remove(__0.locationID);
        }

        private static void KeepFire(MapLocation __0, ref bool __1)
        {
            if (!__1 && IsSuppressedEnemyBase(__0)) __1 = true;
        }

        internal static void Clear() { suppressed.Clear(); }

        internal static List<string> Snapshot()
        {
            var ids = new List<string>();
            var manager = CampaignManager.instance;
            if (manager != null && manager.landMapLocations != null)
                foreach (var location in manager.landMapLocations)
                    if (IsSuppressedEnemyBase(location)) ids.Add(location.locationID);
            return ids;
        }

        internal static void Restore(List<string> ids)
        {
            Clear();
            var manager = CampaignManager.instance;
            var ui = CampaignInterface.instance;
            if (ids == null || ids.Count == 0 || manager == null || manager.landMapLocations == null) return;
            foreach (var location in manager.landMapLocations)
            {
                if (location == null || location.currentFaction != (int)Faction.Enemy ||
                    String.IsNullOrEmpty(location.locationID) || !ids.Contains(location.locationID)) continue;
                suppressed.Add(location.locationID);
                try { if (ui != null) ui.SetFireToLocation(location, true); }
                catch (Exception error) { TrainerPlugin.Report(error); }
            }
        }

        internal static string ToggleSelectedEnemyBase()
        {
            var ui = CampaignInterface.instance;
            var location = LegacyTools.SelectedLocation();
            if (ui == null || location == null || location.currentFaction != (int)Faction.Enemy ||
                String.IsNullOrEmpty(location.locationID))
                return TrainerLocale.T("campaign.msg.select_enemy_base");

            bool enabled = suppressed.Add(location.locationID);
            if (enabled)
            {
                ui.SetFireToLocation(location, true);
                var manager = CampaignManager.instance;
                List<MobileMapObject> pending;
                if (manager != null && manager.aircraftPreparation != null &&
                    manager.aircraftPreparation.TryGetValue(location.locationID, out pending) &&
                    pending != null && pending.Count > 0)
                {
                    // Cancellation can change the live queue.
                    foreach (var air in new List<MobileMapObject>(pending))
                        if (air != null && air.currentFaction == (int)Faction.Enemy && air.createTimer > 0f)
                            manager.CancelAircraftPreparation(air);
                }
            }
            else
            {
                suppressed.Remove(location.locationID);
                var troops = location.troops;
                if (!(troops != null && troops.Length >= 2 && troops[0] > 0 && troops[1] > 0))
                    ui.SetFireToLocation(location, false);
            }
            return TrainerLocale.T("common.done");
        }
    }
}
