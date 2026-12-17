using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;

namespace WotsExtendedTrainer
{
    internal static class CarrierCooldown
    {
        private static readonly MethodInfo Preview = AccessTools.Method(typeof(CampaignInterface), "SetAirStrikeDataText", Type.EmptyTypes);

        internal static void Install(Harmony patches)
        {
            var mmo = typeof(MobileMapObject);
            Patch(patches, typeof(CampaignManager), "ApplyCooldownToAirLauncher",
                new[] { typeof(MapLocation), mmo, typeof(int), mmo }, "AfterLaunch", null);
            Patch(patches, typeof(CampaignManager), "SetAircraftReturnedToLocation",
                new[] { mmo, typeof(int), typeof(bool) }, null, "LocationLanding");
            Patch(patches, typeof(CampaignManager), "SetAircraftReturnedToShip",
                new[] { mmo, mmo, typeof(bool) }, null, "ShipLanding");
            Patch(patches, typeof(CampaignInterface), "SetAirStrikeDataText", Type.EmptyTypes, null, "PreviewTime");
        }

        private static void Patch(Harmony h, Type type, string name, Type[] args, string postfix, string transpiler)
        {
            MethodInfo method = AccessTools.Method(type, name, args);
            if (method == null) throw new MissingMethodException(type.Name, name);
            h.Patch(method, postfix: Hook(postfix), transpiler: Hook(transpiler));
        }

        private static HarmonyMethod Hook(string name)
        {
            return name == null ? null : new HarmonyMethod(typeof(CarrierCooldown), name);
        }

        private static bool FriendlyBase(MapLocation location)
        {
            return location != null && location.currentFaction == (int)Faction.Player;
        }

        private static bool FriendlyFlight(MobileMapObject air)
        {
            return air != null && air.type == (int)CampaignObjectType.Air && air.currentFaction == (int)Faction.Player;
        }

        private static bool FriendlySlot(MobileMapObject fleet, int slot)
        {
            return FleetTools.IsPlayerSea(fleet) && fleet.aircraftCooldown != null && slot >= 0 && slot < fleet.aircraftCooldown.Count;
        }

        private static bool CanCarryAircraft(MobileMapObject fleet, int slot)
        {
            var db = EngagementManager.instance;
            UnitData hull;
            return fleet.unitPrefabs != null && slot < fleet.unitPrefabs.Count && db != null && db.unitDataDictionary != null &&
                db.unitDataDictionary.TryGetValue(fleet.unitPrefabs[slot], out hull) && hull != null &&
                hull.aircraftOnBoard != null && hull.aircraftOnBoard.Count > 0;
        }

        internal static void SetEnabled(bool enabled)
        {
            LegacyTools.FastLaunch = enabled;
            var manager = CampaignManager.instance;
            if (enabled && manager != null)
            {
                if (manager.landMapLocations != null)
                    foreach (var location in manager.landMapLocations)
                        if (FriendlyBase(location)) location.aircraftCooldown = 0f;
                if (manager.playerMobile != null)
                    foreach (var marker in manager.playerMobile)
                    {
                        var fleet = marker == null ? null : marker.mobileMapObject;
                        if (!FleetTools.IsPlayerSea(fleet) || fleet.aircraftCooldown == null) continue;
                        for (int i = 0; i < fleet.aircraftCooldown.Count; i++)
                            if (CanCarryAircraft(fleet, i)) fleet.aircraftCooldown[i] = String.Empty;
                    }
            }
            var ui = CampaignInterface.instance;
            if (ui != null && ui.isSelectingAircraftType && FriendlySelection(ui)) Preview.Invoke(ui, null);
        }

        private static void AfterLaunch(MapLocation __0, MobileMapObject __1, int __2, MobileMapObject __3)
        {
            if (!LegacyTools.FastLaunch || !FriendlyFlight(__3)) return;
            if (__0 != null)
            {
                if (FriendlyBase(__0)) __0.aircraftCooldown = 0f;
            }
            else if (FriendlySlot(__1, __2)) __1.aircraftCooldown[__2] = String.Empty;
        }

        private static IEnumerable<CodeInstruction> LocationLanding(IEnumerable<CodeInstruction> instructions)
        {
            var target = AccessTools.Field(typeof(Config), "aircraftLandCooldown");
            var adjust = AccessTools.Method(typeof(CarrierCooldown), "LandingSeconds");
            int matches = 0;
            foreach (var code in instructions)
            {
                yield return code;
                if (!code.LoadsField(target)) continue;
                ++matches;
                yield return new CodeInstruction(OpCodes.Ldarg_0);
                yield return new CodeInstruction(OpCodes.Ldarg_1);
                yield return new CodeInstruction(OpCodes.Call, adjust);
            }
            if (matches != 1) throw new InvalidOperationException("Unexpected airfield recovery layout.");
        }

        private static float LandingSeconds(float seconds, CampaignManager manager, MobileMapObject air)
        {
            // Only replace this landing's added delay. The original field, including any damage delay, stays intact.
            return LegacyTools.FastLaunch && FriendlyFlight(air) && air.createdBy != null && air.createdBy.Count == 1 &&
                FriendlyBase(manager.GetMapLocationObject(air.createdBy[0])) ? 0f : seconds;
        }

        private static IEnumerable<CodeInstruction> ShipLanding(IEnumerable<CodeInstruction> instructions)
        {
            var distance = AccessTools.Method(typeof(Vector2), "Distance", new[] { typeof(Vector2), typeof(Vector2) });
            var adjust = AccessTools.Method(typeof(CarrierCooldown), "RecoveryDistance");
            int matches = 0;
            foreach (var code in instructions)
            {
                yield return code;
                if (!code.Calls(distance)) continue;
                ++matches;
                yield return new CodeInstruction(OpCodes.Ldarg_1);
                yield return new CodeInstruction(OpCodes.Ldarg_2);
                yield return new CodeInstruction(OpCodes.Call, adjust);
            }
            if (matches != 1) throw new InvalidOperationException("Unexpected ship recovery layout.");
        }

        private static float RecoveryDistance(float distance, MobileMapObject air, MobileMapObject fleet)
        {
            // The native near-ship case skips the cooldown block entirely, without changing aircraft counts.
            return LegacyTools.FastLaunch && FriendlyFlight(air) && FleetTools.IsPlayerSea(fleet) ? 0f : distance;
        }

        private static IEnumerable<CodeInstruction> PreviewTime(IEnumerable<CodeInstruction> instructions)
        {
            var cooldown = AccessTools.Field(typeof(Config), "aircraftLaunchPayloadCooldown");
            var preview = AccessTools.Method(typeof(CarrierCooldown), "PreviewSeconds");
            int matches = 0;
            foreach (var code in instructions)
            {
                yield return code;
                if (!code.LoadsField(cooldown)) continue;
                ++matches;
                yield return new CodeInstruction(OpCodes.Ldarg_0);
                yield return new CodeInstruction(OpCodes.Call, preview);
            }
            if (matches != 1) throw new InvalidOperationException("Unexpected air launch preview layout.");
        }

        private static bool FriendlySelection(CampaignInterface ui)
        {
            var target = ui.currentMapObject;
            if (target == null) return false;
            return target.type == (int)CampaignObjectType.Sea
                ? FleetTools.IsPlayerSea(target.mobileMapObject) : FriendlyBase(target.GetComponent<MapLocation>());
        }

        private static float PreviewSeconds(float seconds, CampaignInterface ui)
        {
            return LegacyTools.FastLaunch && ui != null && FriendlySelection(ui) ? 0f : seconds;
        }
    }
}
