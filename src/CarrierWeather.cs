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
    internal static class CarrierWeather
    {
        internal static bool Enabled { get; private set; }

        internal static void SetEnabled(bool enabled) { Enabled = enabled; }

        internal static void Install(Harmony h)
        {
            h.Patch(AccessTools.Method(typeof(CampaignInterface), "CheckAirAllowed", Type.EmptyTypes),
                prefix: new HarmonyMethod(typeof(CarrierWeather), "SelectedLaunch"));
            h.Patch(AccessTools.Method(typeof(CampaignInterface), "CheckAirAllowed", new[] { typeof(MobileMapObject) }),
                prefix: new HarmonyMethod(typeof(CarrierWeather), "ObjectLaunch"));
            h.Patch(AccessTools.Method(typeof(CampaignManager), "CheckAirWeatherReturn"),
                prefix: new HarmonyMethod(typeof(CarrierWeather), "AllowWeatherReturn"));
            h.Patch(AccessTools.Method(typeof(CampaignManager), "CheckAirEndurance"),
                transpiler: new HarmonyMethod(typeof(CarrierWeather), "FlightHours"));
            h.Patch(AccessTools.Method(typeof(AutoPlayerManager), "MoveGoaToEscorted"),
                transpiler: new HarmonyMethod(typeof(CarrierWeather), "FlightHours"));
            h.Patch(AccessTools.Method(typeof(CampaignManager), "Check5Min"),
                postfix: new HarmonyMethod(typeof(CarrierWeather), "NightScouts"));
        }

        private static bool CarrierAt(MobileMapObject fleet, int slot)
        {
            if (!FleetTools.IsPlayerSea(fleet) || fleet.unitPrefabs == null ||
                slot < 0 || slot >= fleet.unitPrefabs.Count) return false;
            string prefab = fleet.unitPrefabs[slot];
            var engagement = EngagementManager.instance;
            UnitData data;
            return !String.IsNullOrEmpty(prefab) && engagement != null && engagement.unitDataDictionary != null &&
                engagement.unitDataDictionary.TryGetValue(prefab, out data) && data != null &&
                data.aircraftOnBoard != null && data.aircraftOnBoard.Count > 0;
        }

        private static bool SelectedCarrier(CampaignInterface ui, MobileMapObject fleet)
        {
            var manager = CampaignManager.instance;
            if (!FleetTools.IsPlayerSea(fleet) || fleet.unitPrefabs == null || ui.currentMapObject == null ||
                ui.currentMapObject.mobileMapObject != fleet || manager == null || manager.playerMobile == null ||
                !manager.playerMobile.Contains(ui.currentMapObject))
                return false;
            int slot = ui.GetShipHighlightedIndex();
            // Mirror GetIndexOfFirstShipWithAircraft, which selects the LAST eligible ship.
            // Calling the original here would change the player's UI selection.
            if (slot == -1)
                for (int i = fleet.unitPrefabs.Count - 1; i >= 0; --i)
                    if (CarrierAt(fleet, i)) return true;
            return CarrierAt(fleet, slot);
        }

        private static bool SelectedLaunch(CampaignInterface __instance, ref bool __result)
        {
            var marker = __instance.currentMapObject;
            if (!Enabled || marker == null) return true;
            if (marker.type == 3)
            {
                var loc = marker.GetComponent<MapLocation>();
                if (loc == null || loc.currentFaction != (int)Faction.Player || loc.airfieldLevel <= 0) return true;
            }
            else if (marker.type != 0 || !SelectedCarrier(__instance, marker.mobileMapObject)) return true;
            __result = true;
            return false;
        }

        private static bool ObjectLaunch(CampaignInterface __instance, MobileMapObject __0, ref bool __result)
        {
            if (!Enabled || (!WotsAirOps.ExtendedAirAdapter.CheckingPanelOrigin && !SelectedCarrier(__instance, __0) && !CarrierFlight(__0))) return true;
            __result = true;
            return false;
        }

        private static bool HasPlayerAirSource(List<string> source)
        {
            int instance, slot;
            if (source == null || source.Count == 0 || String.IsNullOrEmpty(source[0])) return false;
            var manager = CampaignManager.instance;
            if (manager == null) return false;
            if (source.Count == 1)
            {
                if (manager.landMapLocations == null) return false;
                var loc = manager.GetMapLocationObject(source[0]);
                return loc != null && loc.currentFaction == (int)Faction.Player;
            }
            if (manager.playerMobile == null || !int.TryParse(source[1], out instance)) return false;
            var marker = manager.GetGameObjectAnimatorContainingShip(manager.playerMobile, source[0], instance, out slot);
            return marker != null && CarrierAt(marker.mobileMapObject, slot);
        }

        private static bool CarrierFlight(MobileMapObject air)
        {
            return Enabled && air != null && air.type == 1 &&
                air.currentFaction == (int)Faction.Player && HasPlayerAirSource(air.createdBy);
        }

        private static bool AllowWeatherReturn(MobileMapObject __0) { return !CarrierFlight(__0); }
        private static bool OutsideHours(bool outside, MobileMapObject air) { return outside && !CarrierFlight(air); }
        private static bool InsideHours(bool inside, MobileMapObject air) { return inside || CarrierFlight(air); }

        // Both methods test the hour immediately before loading this flight's endurance.
        // Change just the boolean on the evaluation stack, leaving the fuel test intact.
        private static IEnumerable<CodeInstruction> FlightHours(IEnumerable<CodeInstruction> instructions, MethodBase original)
        {
            var code = new List<CodeInstruction>(instructions);
            bool escort = original.DeclaringType == typeof(AutoPlayerManager);
            var check = escort ? AccessTools.PropertyGetter(typeof(List<bool>), "Item")
                : AccessTools.Method(typeof(CampaignManager), "IsOutsideAirOps");
            var endurance = AccessTools.Field(typeof(MobileMapObject), "endurance");
            int site = code.FindIndex(i => i.Calls(check));
            if (site < 0 || site + 3 >= code.Count || code[site + 1].opcode.FlowControl != FlowControl.Cond_Branch ||
                !code[site + 2].IsLdloc() || !code[site + 3].LoadsField(endurance))
                throw new InvalidOperationException("Unexpected flight hour check in " + original.Name);
            var air = code[site + 2];
            code.Insert(site + 1, new CodeInstruction(air.opcode, air.operand));
            code.Insert(site + 2, new CodeInstruction(OpCodes.Call,
                AccessTools.Method(typeof(CarrierWeather), escort ? "InsideHours" : "OutsideHours")));
            return code;
        }

        [Serializable]
        private sealed class ScoutSource
        {
            public int currentFaction = -1;
            public List<string> createdBy = null;
        }

        private static void NightScouts(CampaignManager __instance)
        {
            if (!Enabled) return;
            var ui = CampaignInterface.instance;
            var data = __instance.campaignData;
            var auto = AutoPlayerManager.instance;
            if (data.airOpHours[ui.dateTime.Hour] || auto == null || data.playerAirScoutData.Count == 0) return;
            var selected = ui.currentMapObject;
            try
            {
                for (int i = data.playerAirScoutData.Count - 1; i >= 0; --i)
                {
                    string record = data.playerAirScoutData[i];
                    var source = JsonUtility.FromJson<ScoutSource>(record);
                    if (source == null || source.currentFaction != (int)Faction.Player || !HasPlayerAirSource(source.createdBy) ||
                        i >= auto.playerAirScoutEscorting.Count || !auto.CheckLaunchAutoScout(record, i)) continue;
                    data.playerAirScoutData.RemoveAt(i);
                    auto.playerAirScoutEscorting.RemoveAt(i);
                }
            }
            finally { ui.currentMapObject = selected; }
        }
    }
}
