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
    internal static class CarrierCooldown
    {
        private static readonly MethodInfo Preview = AccessTools.Method(typeof(CampaignInterface), "SetAirStrikeDataText", Type.EmptyTypes);

        internal static void Install(Harmony h)
        {
            Type mmo = typeof(MobileMapObject);
            var creation = ModuleProbe.ResolveCarrierCreation();
            h.Patch(creation, postfix: Hook(creation.GetParameters().Length == 7 ? nameof(AfterCreation7) : nameof(AfterCreation6)));
            Bind(h, typeof(CampaignInterface), "SetAirStrikeDataText", Type.EmptyTypes, transpiler: "PreviewTime");
            Bind(h, typeof(CampaignManager), "ApplyCooldownToAirLauncher",
                new[] { typeof(MapLocation), mmo, typeof(int), mmo }, "AfterLaunch");
            Bind(h, typeof(CampaignManager), "SetAircraftReturnedToLocation",
                new[] { mmo, typeof(int), typeof(bool) }, transpiler: "LocationRecovery");
            Bind(h, typeof(CampaignManager), "SetAircraftReturnedToShip", new[] { mmo, mmo }, transpiler: "ShipRecovery");
            Bind(h, typeof(CampaignManager), "SetAircraftReturnedToShip", new[] { mmo, mmo, typeof(bool) }, transpiler: "ShipRecovery");
        }

        private static void Bind(Harmony h, Type type, string name, Type[] args, string postfix = null, string transpiler = null)
        {
            var target = AccessTools.Method(type, name, args);
            if (target == null) throw new MissingMethodException(type.Name, name);
            h.Patch(target, postfix: Hook(postfix), transpiler: Hook(transpiler));
        }

        private static HarmonyMethod Hook(string method)
        {
            return method == null ? null : new HarmonyMethod(typeof(CarrierCooldown), method);
        }

        private static bool OwnBase(MapLocation value)
        {
            return value != null && value.currentFaction == (int)Faction.Player;
        }

        private static bool OwnAircraft(MobileMapObject value)
        {
            return value != null && value.currentFaction == (int)Faction.Player && value.type == (int)CampaignObjectType.Air;
        }

        private static bool OwnSlot(MobileMapObject fleet, int slot)
        {
            return FleetTools.IsPlayerSea(fleet) && fleet.aircraftCooldown != null && slot >= 0 && slot < fleet.aircraftCooldown.Count;
        }

        internal static void SetEnabled(bool enabled)
        {
            LegacyTools.FastLaunch = enabled;
            if(enabled && WotsAirOps.AirOpsCampaignBridge.IsInitialized) WotsAirOps.ExtendedAirAdapter.FinishAlreadyRunning(WotsAirOps.AirOpsCampaignBridge.Ledger);
            var cm = CampaignManager.instance;
            var ui = CampaignInterface.instance;
            if (enabled && cm != null)
            {
                if (cm.landMapLocations != null)
                    foreach (var location in cm.landMapLocations)
                        if (OwnBase(location)) location.aircraftCooldown = 0f;
                if (cm.playerMobile != null)
                    foreach (var marker in cm.playerMobile)
                    {
                        var mmo = marker == null ? null : marker.mobileMapObject;
                        if (FleetTools.IsPlayerSea(mmo))
                        {
                            var db = EngagementManager.instance;
                            if (mmo.aircraftCooldown == null || mmo.unitPrefabs == null || db == null || db.unitDataDictionary == null) continue;
                            for (int slot = 0; slot < Math.Min(mmo.aircraftCooldown.Count, mmo.unitPrefabs.Count); slot++)
                            {
                                UnitData hull;
                                string id = mmo.unitPrefabs[slot];
                                if (!String.IsNullOrEmpty(id) && db.unitDataDictionary.TryGetValue(id, out hull) &&
                                    hull != null && hull.aircraftOnBoard != null && hull.aircraftOnBoard.Count != 0)
                                    mmo.aircraftCooldown[slot] = String.Empty;
                            }
                        }
                        else if (ui != null && FinishPreparation(cm, marker, false))
                        {
                            if (mmo.endurance > 0f && mmo.mapWaypoints != null && mmo.mapWaypoints.Count != 0)
                            {
                                marker.Stop();
                                ui.MoveMobileToDestination(marker, mmo.mapWaypoints[0], false, false);
                            }
                            if (ui.currentMapObject == marker) cm.RefreshAirData(mmo);
                        }
                    }
            }
            if (ui != null && ui.isSelectingAircraftType && OwnSelection(ui) && ui.airStrikeDataText != null &&
                ui.prefabsToLaunch != null && ui.numberToLaunch != null && ui.payloadDropdown != null &&
                SkirmishManager.instance != null && EngagementManager.instance != null) Preview.Invoke(ui, null);
        }

        private static void AfterLaunch(MapLocation __0, MobileMapObject __1, int __2, MobileMapObject __3)
        {
            if (!LegacyTools.FastLaunch || !OwnAircraft(__3)) return;
            if (__0 != null)
            {
                if (OwnBase(__0)) __0.aircraftCooldown = 0f;
            }
            else if (OwnSlot(__1, __2)) __1.aircraftCooldown[__2] = String.Empty;
        }

        private static void AfterCreation7(CampaignInterface __instance, CampaignObjectType __1,
            MobileMapObject __2, bool __4, GameObjectAnimator __result)
        {
            HandleCreation(__instance, __1, __2, __4, __result);
        }

        private static void AfterCreation6(CampaignInterface __instance, CampaignObjectType __0,
            MobileMapObject __1, bool __3, GameObjectAnimator __result)
        {
            HandleCreation(__instance, __0, __1, __3, __result);
        }

        private static void HandleCreation(CampaignInterface ui, CampaignObjectType type,
            MobileMapObject mmo, bool isLoading, GameObjectAnimator result)
        {
            if (!LegacyTools.FastLaunch || isLoading || type != CampaignObjectType.Air || result == null) return;
            // Air groups recreated due to weather/splits are not new launches.
            if (mmo != ui.newTaskForce &&
                (AutoPlayerManager.instance == null || mmo != AutoPlayerManager.instance.autoPlayerMMO)) return;
            FinishPreparation(CampaignManager.instance, result, true);
        }

        private static bool FinishPreparation(CampaignManager cm, GameObjectAnimator marker, bool newLaunch)
        {
            var air = marker == null ? null : marker.mobileMapObject;
            if (cm == null || cm.playerMobile == null || !OwnAircraft(air) || !cm.playerMobile.Contains(marker) ||
                air.unitPrefabs == null || air.unitPrefabs.Count == 0 || air.createdBy == null ||
                air.createdBy.Count == 0 || String.IsNullOrEmpty(air.createdBy[0])) return false;

            string key = air.createdBy[0];
            GameObjectAnimator origin;
            if (air.createdBy.Count == 1)
            {
                var location = cm.GetMapLocationObject(key);
                if (!OwnBase(location) || location.gameObjectAnimator == null) return false;
                origin = location.gameObjectAnimator;
                if (newLaunch) location.aircraftCooldown = 0f;
            }
            else
            {
                int id;
                if (!Int32.TryParse(air.createdBy[1], out id)) return false;
                int slot;
                var fleet = cm.GetShipMMOThatCreatedAir(air, out slot);
                if (!OwnSlot(fleet, slot) || fleet.gameObjectAnimator == null) return false;
                origin = fleet.gameObjectAnimator;
                key += ";;" + air.createdBy[1];
                if (newLaunch) fleet.aircraftCooldown[slot] = String.Empty;
            }

            List<MobileMapObject> queue;
            if (cm.aircraftPreparation != null && cm.aircraftPreparation.TryGetValue(key, out queue) &&
                queue != null && queue.Remove(air) && queue.Count == 0) cm.aircraftPreparation.Remove(key);

            if (air.createTimer <= 0f) return false;
            // Same ready-state transition as the native queue, without cancel/refund/relaunch.
            air.createdByGOA = origin;
            air.cooldown = -1f;
            air.createTimer = -1f;
            air.speedLevel = 7;
            cm.GetMobileMapObjectSpeed(air);
            return true;
        }

        private static IEnumerable<CodeInstruction> LocationRecovery(IEnumerable<CodeInstruction> instructions)
        {
            var field = AccessTools.Field(typeof(MapLocation), "aircraftCooldown");
            var write = AccessTools.Method(typeof(CarrierCooldown), "WriteBaseRecovery");
            int writes = 0;
            foreach (var code in instructions)
            {
                if (code.opcode != OpCodes.Stfld || !Equals(code.operand, field))
                {
                    yield return code;
                    continue;
                }
                ++writes;
                yield return ReplacementStart(code);
                yield return new CodeInstruction(OpCodes.Call, write);
            }
            if (writes != 1) throw new InvalidOperationException("Unexpected airfield recovery write layout.");
        }

        private static CodeInstruction ReplacementStart(CodeInstruction original)
        {
            var first = new CodeInstruction(OpCodes.Ldarg_1);
            first.labels.AddRange(original.labels);
            first.blocks.AddRange(original.blocks);
            return first;
        }

        private static void WriteBaseRecovery(MapLocation location, float seconds, MobileMapObject air)
        {
            if (!LegacyTools.FastLaunch || !OwnBase(location) || !OwnAircraft(air)) location.aircraftCooldown = seconds;
        }

        private static IEnumerable<CodeInstruction> ShipRecovery(IEnumerable<CodeInstruction> instructions)
        {
            var cooldown = AccessTools.Field(typeof(MobileMapObject), "aircraftCooldown");
            var setItem = AccessTools.PropertySetter(typeof(List<string>), "Item");
            var parse = AccessTools.Method(typeof(Single), "Parse", new[] { typeof(string) });
            var write = AccessTools.Method(typeof(CarrierCooldown), "WriteShipRecovery");
            var read = AccessTools.Method(typeof(CarrierCooldown), "ReadShipRecovery");
            int loads = 0, writes = 0, reads = 0;
            foreach (var code in instructions)
            {
                if (code.LoadsField(cooldown)) ++loads;
                if (loads != 0 && code.Calls(setItem))
                {
                    ++writes;
                    yield return ReplacementStart(code);
                    yield return new CodeInstruction(OpCodes.Ldarg_2);
                    yield return new CodeInstruction(OpCodes.Call, write);
                }
                else if (loads != 0 && code.Calls(parse))
                {
                    ++reads;
                    yield return ReplacementStart(code);
                    yield return new CodeInstruction(OpCodes.Ldarg_2);
                    yield return new CodeInstruction(OpCodes.Call, read);
                }
                else yield return code;
            }
            if (loads != 4 || writes != 2 || reads != 1) throw new InvalidOperationException("Unexpected ship recovery write layout.");
        }

        private static bool SkipShipRecovery(MobileMapObject air, MobileMapObject fleet)
        {
            return LegacyTools.FastLaunch && OwnAircraft(air) && FleetTools.IsPlayerSea(fleet);
        }

        private static float ReadShipRecovery(string value, MobileMapObject air, MobileMapObject fleet)
        {
            return SkipShipRecovery(air, fleet) ? 0f : Single.Parse(value);
        }

        private static void WriteShipRecovery(List<string> cooldowns, int slot, string value, MobileMapObject air, MobileMapObject fleet)
        {
            if (!SkipShipRecovery(air, fleet)) cooldowns[slot] = value;
        }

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
            if (matches != 1) throw new InvalidOperationException("Unexpected air launch preview layout.");
        }

        private static bool OwnSelection(CampaignInterface ui)
        {
            var selected = ui.currentMapObject;
            if (selected == null) return false;
            return selected.type == (int)CampaignObjectType.Sea
                ? FleetTools.IsPlayerSea(selected.mobileMapObject) : OwnBase(selected.GetComponent<MapLocation>());
        }

        private static float PreviewSeconds(float seconds, CampaignInterface ui)
        {
            return LegacyTools.FastLaunch && ui != null && OwnSelection(ui) ? 0f : seconds;
        }
    }
}
