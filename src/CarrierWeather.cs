using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using WorldMapStrategyKit;

namespace WotsExtendedTrainer
{
    internal static class CarrierWeather
    {
        internal static bool Enabled { get; private set; }

        internal static void SetEnabled(bool value)
        {
            Enabled = value;
        }

        internal static void Install(Harmony h)
        {
            SetEnabled(false);
            Patch(h, typeof(CampaignInterface), "CheckAirAllowed", Type.EmptyTypes, prefix: "SelectedLaunch");
            Patch(h, typeof(CampaignManager), "CheckAirEndurance",
                new[] { typeof(List<GameObjectAnimator>), typeof(bool) }, transpiler: "PatchEnduranceHours");
            Patch(h, typeof(AutoPlayerManager), "MoveGoaToEscorted",
                new[] { typeof(GameObjectAnimator) }, transpiler: "PatchAirOpHours");
            Patch(h, typeof(CampaignInterface), "CheckNextWaypoint",
                new[] { typeof(GameObjectAnimator) }, transpiler: "PatchAirOpHours");
        }

        private static void Patch(Harmony h, Type type, string name, Type[] args, string prefix = null, string transpiler = null)
        {
            MethodInfo method = AccessTools.Method(type, name, args);
            if (method == null) throw new MissingMethodException(type.Name, name);
            h.Patch(method,
                prefix == null ? null : new HarmonyMethod(typeof(CarrierWeather), prefix),
                null,
                transpiler == null ? null : new HarmonyMethod(typeof(CarrierWeather), transpiler),
                null,
                ilmanipulator: null);
        }

        private static bool CarrierAt(MobileMapObject fleet, int slot)
        {
            return FleetTools.IsPlayerSea(fleet) && slot >= 0 && slot < fleet.unitPrefabs.Count &&
                Utilities.IsCarrier(fleet.unitPrefabs[slot]);
        }

        private static bool SelectedCarrier(CampaignInterface ui, MobileMapObject fleet)
        {
            if (!FleetTools.IsPlayerSea(fleet) || ui.currentMapObject == null ||
                ui.currentMapObject.mobileMapObject != fleet || CampaignManager.instance == null ||
                CampaignManager.instance.playerMobile == null || !CampaignManager.instance.playerMobile.Contains(ui.currentMapObject))
                return false;
            int slot = ui.GetShipHighlightedIndex();
            // Mirror GetIndexOfFirstShipWithAircraft without mutating player UI selection.
            if (slot == -1 && EngagementManager.instance != null && EngagementManager.instance.unitDataDictionary != null)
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
            return CarrierAt(fleet, slot);
        }

        private static bool SelectedLaunch(CampaignInterface __instance, ref bool __result)
        {
            if (!Enabled || __instance.currentMapObject == null || __instance.currentMapObject.type != 0 ||
                !SelectedCarrier(__instance, __instance.currentMapObject.mobileMapObject))
                return true;
            __result = true;
            return false;
        }

        private static bool HasPlayerCarrier(List<string> source)
        {
            int instance;
            if (source == null || source.Count < 2 || !Int32.TryParse(source[1], out instance)) return false;
            CampaignManager manager = CampaignManager.instance;
            if (manager == null || manager.playerMobile == null) return false;
            GameObjectAnimator marker = manager.GetGameObjectAnimatorContainingShip(manager.playerMobile, source[0], instance);
            if (marker == null || !FleetTools.IsPlayerSea(marker.mobileMapObject)) return false;
            int slot = manager.GetIndexOfShipInMobileMapObject(marker.mobileMapObject, source[0], instance);
            return CarrierAt(marker.mobileMapObject, slot);
        }

        private static bool CarrierFlight(MobileMapObject air)
        {
            return Enabled && air != null && air.type == 1 &&
                air.currentFaction == (int)Faction.Player && HasPlayerCarrier(air.createdBy);
        }

        private static bool OutsideHours(bool outside, List<GameObjectAnimator> list, int index)
        {
            return outside && !(list != null && index >= 0 && index < list.Count &&
                list[index] != null && CarrierFlight(list[index].mobileMapObject));
        }

        private static bool InsideHours(bool inside, GameObjectAnimator goa)
        {
            return inside || (goa != null && CarrierFlight(goa.mobileMapObject));
        }

        internal static bool TryResolveEnduranceSite(MethodBase method, out int insertAt, out int localIndex)
        {
            insertAt = -1;
            localIndex = -1;
            if (method == null) return false;
            try
            {
                var code = PatchProcessor.GetOriginalInstructions(method, null);
                CodeInstruction matchedLoad;
                return TryResolveEnduranceSite(code, method, out insertAt, out localIndex, out matchedLoad);
            }
            catch
            {
                return false;
            }
        }

        internal static bool TryResolveEnduranceSite(
            IList<CodeInstruction> code,
            MethodBase original,
            out int insertAt,
            out int localIndex,
            out CodeInstruction matchedLoad)
        {
            insertAt = -1;
            localIndex = -1;
            matchedLoad = null;
            if (code == null || original == null) return false;

            MethodBody body;
            try { body = original.GetMethodBody(); }
            catch { return false; }
            if (body == null || body.LocalVariables == null) return false;

            MethodInfo check = AccessTools.Method(typeof(CampaignManager), "IsOutsideAirOps", Type.EmptyTypes);
            if (check == null) return false;

            int anchor = -1;
            int matches = 0;
            for (int i = 0; i + 1 < code.Count; i++)
            {
                if (!code[i].Calls(check)) continue;
                if (code[i + 1].opcode.FlowControl != FlowControl.Cond_Branch) return false;
                matches++;
                anchor = i;
            }
            if (matches != 1 || anchor < 0) return false;
            insertAt = anchor + 1;

            int prevLocal = -1;
            int prevPos = -1;
            CodeInstruction prevLoad = null;
            int backStart = Math.Max(0, anchor - 15);
            for (int j = backStart; j + 4 < anchor; j++)
            {
                int argIndex;
                int candLocal;
                if (!GameCapabilities.TryGetArgIndex(code[j], out argIndex) || argIndex != 1) continue;
                if (!GameCapabilities.IsLocalLoad(code[j + 1], out candLocal)) continue;
                if (!IsAnimatorListGetItem(code[j + 2])) continue;
                if (!GameCapabilities.IsFieldLoad(code[j + 3], "WorldMapStrategyKit.GameObjectAnimator", "mobileMapObject")) continue;
                if (!GameCapabilities.IsFieldLoad(code[j + 4], "MobileMapObject", "endurance")) continue;
                prevLocal = candLocal;
                prevPos = j + 1;
                prevLoad = code[j + 1];
            }

            int nextLocal = -1;
            int nextPos = -1;
            CodeInstruction nextLoad = null;
            int fwdLimit = Math.Min(code.Count - 3, insertAt + 6);
            for (int k = insertAt + 1; k <= fwdLimit; k++)
            {
                int argIndex;
                int candLocal;
                if (!GameCapabilities.TryGetArgIndex(code[k], out argIndex) || argIndex != 1) continue;
                if (!GameCapabilities.IsLocalLoad(code[k + 1], out candLocal)) continue;
                if (!IsAnimatorListGetItem(code[k + 2])) continue;
                nextLocal = candLocal;
                nextPos = k + 1;
                nextLoad = code[k + 1];
                break;
            }

            if (prevLocal < 0 && nextLocal < 0) return false;
            if (prevLocal >= 0 && nextLocal >= 0 && prevLocal != nextLocal) return false;
            localIndex = nextLocal >= 0 ? nextLocal : prevLocal;
            if (localIndex < 0 || localIndex >= body.LocalVariables.Count) return false;
            if (body.LocalVariables[localIndex].LocalType != typeof(int)) return false;

            if (prevPos >= 0 && HasLocalStoreInRange(code, prevPos + 1, insertAt, localIndex)) return false;
            if (nextPos >= 0 && HasLocalStoreInRange(code, insertAt + 1, nextPos, localIndex)) return false;

            matchedLoad = nextLoad ?? prevLoad;
            return matchedLoad != null;
        }

        internal static bool TryResolveAirOpHoursSite(MethodBase method, out int insertAt)
        {
            insertAt = -1;
            if (method == null) return false;
            try
            {
                var code = PatchProcessor.GetOriginalInstructions(method, null);
                return TryResolveAirOpHoursSite(code, out insertAt);
            }
            catch
            {
                return false;
            }
        }

        internal static bool TryResolveAirOpHoursSite(IList<CodeInstruction> code, out int insertAt)
        {
            insertAt = -1;
            if (code == null) return false;
            FieldInfo airOpHours = AccessTools.Field(typeof(CampaignData), "airOpHours");
            MethodInfo getItem = AccessTools.PropertyGetter(typeof(List<bool>), "Item");
            if (airOpHours == null || getItem == null) return false;

            int matches = 0;
            for (int i = 0; i < code.Count; i++)
            {
                if (!code[i].LoadsField(airOpHours)) continue;
                int found = -1;
                int limit = Math.Min(code.Count - 1, i + 10);
                for (int j = i + 1; j < limit; j++)
                {
                    if (code[j].Calls(getItem))
                    {
                        if (code[j + 1].opcode.FlowControl == FlowControl.Cond_Branch)
                            found = j + 1;
                        break;
                    }
                    FlowControl fc = code[j].opcode.FlowControl;
                    if (fc == FlowControl.Branch || fc == FlowControl.Cond_Branch ||
                        fc == FlowControl.Return || fc == FlowControl.Throw)
                        break;
                    FieldInfo f = code[j].operand as FieldInfo;
                    if (f != null && f.FieldType == typeof(List<bool>))
                        break;
                }
                if (found < 0) return false;
                matches++;
                insertAt = found;
            }
            return matches == 1 && insertAt >= 0;
        }

        private static bool IsAnimatorListGetItem(CodeInstruction ins)
        {
            if (ins == null || (ins.opcode != OpCodes.Call && ins.opcode != OpCodes.Callvirt)) return false;
            MethodInfo method = ins.operand as MethodInfo;
            if (method == null || method.Name != "get_Item" || method.DeclaringType == null || !method.DeclaringType.IsGenericType)
                return false;
            if (method.DeclaringType.GetGenericTypeDefinition() != typeof(List<>)) return false;
            Type[] args = method.DeclaringType.GetGenericArguments();
            return args.Length == 1 && args[0] == typeof(GameObjectAnimator) && method.GetParameters().Length == 1;
        }

        private static bool HasLocalStoreInRange(IList<CodeInstruction> code, int start, int endExclusive, int localIndex)
        {
            for (int i = start; i < endExclusive && i < code.Count; i++)
            {
                int stored;
                if (GameCapabilities.IsLocalStore(code[i], out stored) && stored == localIndex)
                    return true;
            }
            return false;
        }

        private static IEnumerable<CodeInstruction> PatchEnduranceHours(IEnumerable<CodeInstruction> instructions, MethodBase original)
        {
            var code = new List<CodeInstruction>(instructions);
            int insertAt;
            int localIndex;
            CodeInstruction matchedLoad;
            if (!TryResolveEnduranceSite(code, original, out insertAt, out localIndex, out matchedLoad))
                throw new InvalidOperationException("Unexpected CheckAirEndurance layout.");

            code.InsertRange(insertAt, new[]
            {
                new CodeInstruction(OpCodes.Ldarg_1),
                GameCapabilities.CloneLocalLoad(matchedLoad),
                new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(CarrierWeather), "OutsideHours"))
            });
            return code;
        }

        private static IEnumerable<CodeInstruction> PatchAirOpHours(IEnumerable<CodeInstruction> instructions, MethodBase original)
        {
            var code = new List<CodeInstruction>(instructions);
            int insertAt;
            if (!TryResolveAirOpHoursSite(code, out insertAt))
                throw new InvalidOperationException("Unexpected airOpHours layout in " + original.Name);

            code.InsertRange(insertAt, new[]
            {
                new CodeInstruction(OpCodes.Ldarg_1),
                new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(CarrierWeather), "InsideHours"))
            });
            return code;
        }
    }
}
