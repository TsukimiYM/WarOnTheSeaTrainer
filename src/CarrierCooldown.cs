using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using WorldMapStrategyKit;

namespace WotsTrainer109A
{
    internal static class CarrierCooldown
    {
        private static readonly MethodInfo Preview = AccessTools.Method(typeof(CampaignInterface), "SetAirStrikeDataText");

        internal static void Install(Harmony patches)
        {
            var air = typeof(MobileMapObject);
            patches.Patch(AccessTools.Method(typeof(CampaignInterface), "CreateNewMobileObject"),
                postfix: new HarmonyMethod(typeof(CarrierCooldown), "AfterCreation"));
            patches.Patch(AccessTools.Method(typeof(CampaignManager), "SetAircraftReturnedToShip", new[] { air, air }),
                postfix: new HarmonyMethod(typeof(CarrierCooldown), "AfterLanding"));
            patches.Patch(AccessTools.Method(typeof(CampaignManager), "SetAircraftReturnedToShip", new[] { air, air, typeof(bool) }),
                prefix: new HarmonyMethod(typeof(CarrierCooldown), "BeforeLegacyReturn"),
                postfix: new HarmonyMethod(typeof(CarrierCooldown), "AfterLegacyReturn"));
            patches.Patch(Preview, transpiler: new HarmonyMethod(typeof(CarrierCooldown), "PreviewTime"));
        }

        internal static bool IsPlayerCarrier(MobileMapObject fleet, int slot)
        {
            var cm = CampaignManager.instance;
            var catalog = EngagementManager.instance;
            return cm != null && cm.playerMobile != null && FleetTools.IsPlayerSea(fleet) && slot >= 0 &&
                fleet.unitPrefabs != null && fleet.aircraftCooldown != null &&
                slot < fleet.unitPrefabs.Count && slot < fleet.aircraftCooldown.Count &&
                fleet.gameObjectAnimator != null && fleet.gameObjectAnimator.mobileMapObject == fleet &&
                cm.playerMobile.Contains(fleet.gameObjectAnimator) &&
                catalog != null && catalog.unitDataDictionary != null && !String.IsNullOrEmpty(fleet.unitPrefabs[slot]) &&
                FleetTools.Data(fleet.unitPrefabs[slot]) != null && Utilities.IsCarrier(fleet.unitPrefabs[slot]);
        }

        private static bool PlayerFlight(MobileMapObject air)
        {
            int instance;
            return air != null && air.type == (int)CampaignObjectType.Air && air.currentFaction == (int)Faction.Player &&
                air.createdBy != null && air.createdBy.Count == 2 && Int32.TryParse(air.createdBy[1], out instance);
        }

        // This runs once at the toggle edge, including when paused before the first Check1Min.
        internal static void SetEnabled(bool enabled)
        {
            LegacyTools.FastLaunch = enabled;
            var cm = CampaignManager.instance;
            var ui = CampaignInterface.instance;
            if (cm == null || ui == null) return;
            if (enabled && cm.playerMobile != null)
            {
                foreach (var goa in cm.playerMobile)
                {
                    if (goa == null) continue;
                    var mmo = goa.mobileMapObject;
                    if (FleetTools.IsPlayerSea(mmo))
                    {
                        if (mmo.aircraftCooldown == null) continue;
                        for (int i = 0; i < mmo.aircraftCooldown.Count; ++i)
                            if (!String.IsNullOrEmpty(mmo.aircraftCooldown[i]) && IsPlayerCarrier(mmo, i))
                                mmo.aircraftCooldown[i] = String.Empty;
                    }
                    else if (Complete(cm, goa) && ui.currentMapObject == goa)
                        cm.RefreshAirData(mmo);
                }
            }
            if (Preview != null && ui.isSelectingAircraftType && ui.shipRosters != null && ui.currentMapObject != null &&
                ui.currentMapObject.type == 0 && ui.currentMapObject.mobileMapObject != null &&
                ui.airStrikeDataText != null && ui.prefabsToLaunch != null && ui.numberToLaunch != null &&
                ui.payloadDropdown != null && SkirmishManager.instance != null && EngagementManager.instance != null)
                Preview.Invoke(ui, null);
        }

        private static void AfterCreation(CampaignInterface __instance, CampaignObjectType __0,
            MobileMapObject __1, bool __3, GameObjectAnimator __result)
        {
            if (!LegacyTools.FastLaunch || __3 || __0 != CampaignObjectType.Air || __result == null) return;
            // Only the manual and automatic launch drafts. Weather splits also call this factory.
            if (__1 != __instance.newTaskForce &&
                (AutoPlayerManager.instance == null || __1 != AutoPlayerManager.instance.autoPlayerMMO)) return;
            Complete(CampaignManager.instance, __result);
        }

        private static bool Complete(CampaignManager cm, GameObjectAnimator goa)
        {
            var air = goa.mobileMapObject;
            if (cm == null || cm.playerMobile == null || !PlayerFlight(air) || air.unitPrefabs == null ||
                air.unitPrefabs.Count == 0 || !cm.playerMobile.Contains(goa)) return false;
            int slot;
            var fleet = cm.GetShipMMOThatCreatedAir(air, out slot);
            if (!IsPlayerCarrier(fleet, slot)) return false;

            // Auto-scout checks Count, including completed entries until the next minute.
            List<MobileMapObject> queue;
            string key = air.createdBy[0] + ";;" + air.createdBy[1];
            if (cm.aircraftPreparation != null && cm.aircraftPreparation.TryGetValue(key, out queue) && queue != null)
            {
                queue.Remove(air);
                if (queue.Count == 0) cm.aircraftPreparation.Remove(key);
            }
            if (air.createTimer <= 0f) return false;
            // Mirror Check1Min completion on the existing object. Never cancel or re-debit it.
            air.createdByGOA = fleet.gameObjectAnimator;
            air.cooldown = -1f;
            air.createTimer = -1f;
            air.speedLevel = 7;
            cm.GetMobileMapObjectSpeed(air);
            return true;
        }

        private static void AfterLanding(MobileMapObject __0, MobileMapObject __1, bool __result)
        {
            if (LegacyTools.FastLaunch && __result) ClearReturnedSlot(__0, __1);
        }

        private static void BeforeLegacyReturn(MobileMapObject __0, out bool __state)
        {
            // The three-argument overload can cancel preparation, changing createTimer in place.
            __state = LegacyTools.FastLaunch && PlayerFlight(__0) && __0.createTimer <= 0f &&
                (__0.payload.Count != 0 || __0.unitPrefabs.Count > 2);
        }

        private static void AfterLegacyReturn(MobileMapObject __0, MobileMapObject __1, bool __state)
        {
            if (__state) ClearReturnedSlot(__0, __1);
        }

        private static void ClearReturnedSlot(MobileMapObject air, MobileMapObject fleet)
        {
            if (!PlayerFlight(air) || !FleetTools.IsPlayerSea(fleet)) return;
            int slot = CampaignManager.instance.GetIndexOfShipInMobileMapObject(fleet, air.createdBy[0], Int32.Parse(air.createdBy[1]));
            if (IsPlayerCarrier(fleet, slot)) fleet.aircraftCooldown[slot] = String.Empty;
        }

        // The launch panel uses a separate 90 seconds per aircraft estimate. Keep the
        // native localized format and endurance calculation, including when disabled.
        private static IEnumerable<CodeInstruction> PreviewTime(IEnumerable<CodeInstruction> instructions)
        {
            int matches = 0;
            foreach (var code in instructions)
            {
                yield return code;
                if (code.opcode != OpCodes.Ldc_R4 || (float)code.operand != 90f) continue;
                ++matches;
                yield return new CodeInstruction(OpCodes.Ldarg_0);
                yield return new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(CarrierCooldown), "PreviewSeconds"));
            }
            if (matches != 1) throw new InvalidOperationException("Unexpected air launch preview layout");
        }

        private static float PreviewSeconds(float seconds, CampaignInterface ui)
        {
            if (!LegacyTools.FastLaunch || ui == null || ui.currentMapObject == null || ui.currentMapObject.type != 0)
                return seconds;
            var fleet = ui.currentMapObject.mobileMapObject;
            if (!FleetTools.IsPlayerSea(fleet) || fleet.unitPrefabs == null || ui.shipRosters == null ||
                ui.shipRosters.Exists(roster => roster == null || roster.highlightToggle == null))
                return seconds;
            int slot = ui.GetShipHighlightedIndex();
            var catalog = EngagementManager.instance;
            if (slot == -1 && catalog != null && catalog.unitDataDictionary != null)
            {
                for (int i = fleet.unitPrefabs.Count - 1; i >= 0; --i)
                {
                    string prefab = fleet.unitPrefabs[i];
                    UnitData hull;
                    if (!String.IsNullOrEmpty(prefab) && catalog.unitDataDictionary.TryGetValue(prefab, out hull) &&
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
