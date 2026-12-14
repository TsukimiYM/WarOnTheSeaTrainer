using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using WorldMapStrategyKit;

namespace WotsExtendedTrainer
{
    internal static class CarrierCooldown
    {
        private static readonly MethodInfo Preview = AccessTools.Method(typeof(CampaignInterface), "SetAirStrikeDataText", Type.EmptyTypes);

        internal static void Install(Harmony patches)
        {
            var air = typeof(MobileMapObject);
            Patch(patches, typeof(CampaignManager), "ApplyCooldownToAirLauncher",
                new[] { typeof(MapLocation), air, typeof(int), air }, postfix: "AfterLaunch");
            Patch(patches, typeof(CampaignManager), "SetAircraftReturnedToShip",
                new[] { air, air, typeof(bool) }, postfix: "AfterLanding");
            Patch(patches, typeof(CampaignInterface), "SetAirStrikeDataText",
                Type.EmptyTypes, transpiler: "PreviewTime");
        }

        private static void Patch(Harmony h, Type type, string name, Type[] args, string postfix = null, string transpiler = null)
        {
            MethodInfo method = AccessTools.Method(type, name, args);
            if (method == null) throw new MissingMethodException(type.Name, name);
            h.Patch(method,
                null,
                postfix == null ? null : new HarmonyMethod(typeof(CarrierCooldown), postfix),
                transpiler == null ? null : new HarmonyMethod(typeof(CarrierCooldown), transpiler),
                null,
                ilmanipulator: null);
        }

        internal static bool IsPlayerCarrier(MobileMapObject fleet, int slot)
        {
            CampaignManager cm = CampaignManager.instance;
            return cm != null && cm.playerMobile != null && FleetTools.IsPlayerSea(fleet) && slot >= 0 &&
                slot < fleet.unitPrefabs.Count && slot < fleet.aircraftCooldown.Count &&
                fleet.gameObjectAnimator != null && fleet.gameObjectAnimator.mobileMapObject == fleet &&
                cm.playerMobile.Contains(fleet.gameObjectAnimator) &&
                FleetTools.Data(fleet.unitPrefabs[slot]) != null && Utilities.IsCarrier(fleet.unitPrefabs[slot]);
        }

        private static bool PlayerFlight(MobileMapObject air)
        {
            int instance;
            return air != null && air.type == (int)CampaignObjectType.Air && air.currentFaction == (int)Faction.Player &&
                air.createdBy != null && air.createdBy.Count >= 2 && Int32.TryParse(air.createdBy[1], out instance);
        }

        internal static void SetEnabled(bool enabled)
        {
            LegacyTools.FastLaunch = enabled;
            CampaignManager cm = CampaignManager.instance;
            CampaignInterface ui = CampaignInterface.instance;
            if (cm == null || ui == null) return;
            if (enabled && cm.playerMobile != null)
            {
                foreach (GameObjectAnimator goa in cm.playerMobile)
                {
                    if (goa == null) continue;
                    MobileMapObject mmo = goa.mobileMapObject;
                    if (!FleetTools.IsPlayerSea(mmo)) continue;
                    for (int i = 0; i < mmo.aircraftCooldown.Count; ++i)
                    {
                        if (!String.IsNullOrEmpty(mmo.aircraftCooldown[i]) && IsPlayerCarrier(mmo, i))
                            mmo.aircraftCooldown[i] = String.Empty;
                    }
                }
            }
            if (Preview != null && ui.isSelectingAircraftType && ui.currentMapObject != null && ui.currentMapObject.type == 0)
                Preview.Invoke(ui, null);
        }

        private static void AfterLaunch(MapLocation __0, MobileMapObject __1, int __2, MobileMapObject __3)
        {
            if (!LegacyTools.FastLaunch || __0 != null || __3 == null || __3.currentFaction != (int)Faction.Player) return;
            if (IsPlayerCarrier(__1, __2)) __1.aircraftCooldown[__2] = String.Empty;
        }

        private static void AfterLanding(MobileMapObject __0, MobileMapObject __1)
        {
            if (!LegacyTools.FastLaunch || !PlayerFlight(__0) || !FleetTools.IsPlayerSea(__1)) return;
            CampaignManager cm = CampaignManager.instance;
            int instance;
            if (cm == null || !Int32.TryParse(__0.createdBy[1], out instance)) return;
            int slot = cm.GetIndexOfShipInMobileMapObject(__1, __0.createdBy[0], instance);
            if (IsPlayerCarrier(__1, slot)) __1.aircraftCooldown[slot] = String.Empty;
        }

        private static IEnumerable<CodeInstruction> PreviewTime(IEnumerable<CodeInstruction> instructions)
        {
            FieldInfo cooldown = AccessTools.Field(typeof(Config), "aircraftLaunchPayloadCooldown");
            MethodInfo preview = AccessTools.Method(typeof(CarrierCooldown), "PreviewSeconds");
            int matches = 0;
            foreach (CodeInstruction code in instructions)
            {
                yield return code;
                if (!code.LoadsField(cooldown)) continue;
                ++matches;
                yield return new CodeInstruction(OpCodes.Ldarg_0);
                yield return new CodeInstruction(OpCodes.Call, preview);
            }
            if (matches != 1) throw new InvalidOperationException("Unexpected air launch preview layout");
        }

        private static float PreviewSeconds(float seconds, CampaignInterface ui)
        {
            if (!LegacyTools.FastLaunch || ui == null || ui.currentMapObject == null || ui.currentMapObject.type != 0)
                return seconds;
            MobileMapObject fleet = ui.currentMapObject.mobileMapObject;
            int slot = ui.GetShipHighlightedIndex();
            if (slot == -1 && FleetTools.IsPlayerSea(fleet) && EngagementManager.instance != null && EngagementManager.instance.unitDataDictionary != null)
            {
                for (int i = fleet.unitPrefabs.Count - 1; i >= 0; --i)
                {
                    UnitData hull;
                    if (EngagementManager.instance.unitDataDictionary.TryGetValue(fleet.unitPrefabs[i], out hull) &&
                        hull != null && hull.aircraftOnBoard != null && hull.aircraftOnBoard.Count > 0)
                    {
                        slot = i;
                        break;
                    }
                }
            }
            return IsPlayerCarrier(fleet, slot) ? 0f : seconds;
        }
    }
}
