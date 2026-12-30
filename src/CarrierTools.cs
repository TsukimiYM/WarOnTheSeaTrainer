// Copyright (C) 2026 TsukimiYM | GPL-3.0-only with Host Application Linking Exception (see LICENSE and LICENSE-EXCEPTION.md)
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;

namespace WotsTrainer109A
{
    internal static class CarrierTools
    {
        private sealed class Context
        {
            internal CodeInstruction[] Loads;
            internal bool ByIdentity;
            internal int Reads;
        }

        private static readonly Dictionary<MethodBase, Context> Contexts = new Dictionary<MethodBase, Context>();
        private static readonly FieldInfo AircraftTypesField = AccessTools.Field(typeof(UnitData), "aircraftOnBoard");
        private static readonly FieldInfo AircraftTotalField = AccessTools.Field(typeof(UnitData), "aircraftTotal");
        internal static bool Ready { get; private set; }

        internal static void Install(Harmony harmony)
        {
            Prepare(typeof(CampaignInterface), "OpenCreateAirStrike", Type.EmptyTypes, 3, Local(0), Local(1));
            Prepare(typeof(CampaignInterface), "GetIndexOfFirstShipWithAircraft", new[] { typeof(MobileMapObject) }, 1, Arg(1), Local(1));
            Prepare(typeof(CampaignInterface), "LaunchFirstIndexFound", new[] { typeof(MobileMapObject) }, 1, Arg(1), Local(0));
            Prepare(typeof(CampaignManager), "SetAircraftReturnedToShip", new[] { typeof(MobileMapObject), typeof(MobileMapObject), typeof(bool) }, 2, Arg(2), Local(0));
            Prepare(typeof(CampaignManager), "SetAircraftReturnedToShip", new[] { typeof(MobileMapObject), typeof(MobileMapObject) }, 2, Arg(2), Local(0));
            Prepare(typeof(CampaignManager), "GetShipAircraftAlreadyInAir", new[] { typeof(string), typeof(int), typeof(int) }, 2, Arg(1), Arg(2), Arg(3));
            Prepare(typeof(CampaignManager), "CancelAircraftPreparation", new[] { typeof(MobileMapObject) }, 2, Local(7), Local(6));
            Prepare(typeof(ResupplyShips), "ResetAircraft", new[] { typeof(MobileMapObject) }, 1, Arg(1), Local(0));
            Prepare(typeof(ResupplyShips), "GetShipAircraftCost", new[] { typeof(int), typeof(MobileMapObject) }, 2, Arg(2), Arg(1));
            Prepare(typeof(ResupplyShips), "NumberOfMissingAircraftOnShip", new[] { typeof(MobileMapObject), typeof(int) }, 2, Arg(1), Arg(2));
            Prepare(typeof(ResupplyShips), "GetShipAircraftRemainPercent", new[] { typeof(int), typeof(MobileMapObject) }, 2, Arg(2), Arg(1));
            Prepare(typeof(SummaryStats), "CreateOwnedShipsList", Type.EmptyTypes, 1, Local(3), Local(4));
            Prepare(typeof(AutoPlayerManager), "CheckLaunchAutoScout", new[] { typeof(string) }, 1, Local(4), Local(5));
            Prepare(typeof(AutoPlayerManager), "CheckLaunchAutoScout", new[] { typeof(string), typeof(int) }, 1, Local(4), Local(5));

            HarmonyMethod patch = new HarmonyMethod(typeof(CarrierTools), "Transpile");
            foreach (MethodBase method in Contexts.Keys) harmony.Patch(method, transpiler: patch);
            Ready = true;
        }

        private static CodeInstruction Arg(int index) { return new CodeInstruction(OpCodes.Ldarg, (short)index); }
        private static CodeInstruction Local(int index) { return new CodeInstruction(OpCodes.Ldloc, (short)index); }

        private static void Prepare(Type owner, string name, Type[] args, int count, params CodeInstruction[] loads)
        {
            MethodInfo method = AccessTools.Method(owner, name, args);
            if (method == null || method.GetMethodBody() == null) throw new MissingMethodException(owner.Name, name);
            Contexts.Add(method, new Context { Loads = loads, ByIdentity = loads.Length == 3, Reads = count });
        }

        private static IEnumerable<CodeInstruction> Transpile(IEnumerable<CodeInstruction> instructions, MethodBase original)
        {
            Context context = Contexts[original];
            var output = new List<CodeInstruction>();
            int reads = 0;
            foreach (CodeInstruction instruction in instructions)
            {
                bool types = instruction.opcode == OpCodes.Ldfld && Equals(instruction.operand, AircraftTypesField);
                bool capacity = instruction.opcode == OpCodes.Ldfld && Equals(instruction.operand, AircraftTotalField);
                if (!types && !capacity)
                {
                    output.Add(instruction);
                    continue;
                }

                ++reads;
                int start = output.Count;
                foreach (CodeInstruction load in context.Loads) output.Add(new CodeInstruction(load.opcode, load.operand));
                output[start].labels.AddRange(instruction.labels);
                output[start].blocks.AddRange(instruction.blocks);
                string getter = capacity ? "ReadCapacity" : context.ByIdentity ? "ReadTypesByIdentity" : "ReadTypes";
                output.Add(new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(CarrierTools), getter)));
            }
            if (reads != context.Reads) throw new InvalidOperationException("Aircraft field layout changed in " + original.DeclaringType.Name + "." + original.Name);
            return output;
        }

        internal static List<string> ReadTypes(UnitData hull, MobileMapObject fleet, int slot)
        {
            ShipEdit edit = FleetTools.Find(fleet, slot);
            return edit != null && edit.aircraftTypes != null ? edit.aircraftTypes : hull.aircraftOnBoard;
        }

        private static List<string> ReadTypesByIdentity(UnitData hull, string prefab, int index, int faction)
        {
            ShipEdit edit = faction == (int)Faction.Player ? FleetTools.Find(prefab, index) : null;
            return edit != null && edit.aircraftTypes != null ? edit.aircraftTypes : hull.aircraftOnBoard;
        }

        internal static List<int> ReadCapacity(UnitData hull, MobileMapObject fleet, int slot)
        {
            ShipEdit edit = FleetTools.Find(fleet, slot);
            return edit != null && edit.aircraftCapacity != null ? edit.aircraftCapacity : hull.aircraftTotal;
        }

        internal static bool CanEdit(MobileMapObject fleet, int slot)
        {
            if (!Ready || !FleetTools.IsPlayerSea(fleet) || slot < 0 || slot >= fleet.unitPrefabs.Count ||
                slot >= fleet.unitInstances.Count || slot >= fleet.currentAircraft.Count || slot >= fleet.aircraftCooldown.Count) return false;
            UnitData hull = FleetTools.Data(fleet.unitPrefabs[slot]);
            return hull != null && hull.aircraftOnBoard.Count > 0 && hull.aircraftOnBoard.Count == hull.aircraftTotal.Count &&
                Utilities.IsCarrier(fleet.unitPrefabs[slot]);
        }

        internal static List<string> CurrentTypes(MobileMapObject fleet, int slot)
        {
            return new List<string>(ReadTypes(FleetTools.Data(fleet.unitPrefabs[slot]), fleet, slot));
        }

        internal static List<int> CurrentCounts(MobileMapObject fleet, int slot)
        {
            return CampaignManager.instance.GetIntListFromString(fleet.currentAircraft[slot]);
        }

        private static void RequireSafeEdit(MobileMapObject fleet, int slot)
        {
            if (fleet == null || fleet != FleetTools.SelectedFleet() || !CanEdit(fleet, slot)) throw new InvalidOperationException(TrainerLocale.T("carrier.msg.select_in_fleet"));
            if (CampaignInterface.instance.isSelectingAircraftType) throw new InvalidOperationException(TrainerLocale.T("carrier.msg.close_airstrike_ui"));
            string ship = fleet.unitPrefabs[slot];
            int id = fleet.unitInstances[slot];
            WotsAirOps.ExtendedAirAdapter.Guard(WotsAirOps.AirPlatformId.ForShip(ship,id));
            CampaignManager manager = CampaignManager.instance;
            foreach (int airborne in manager.GetShipAircraftAlreadyInAir(ship, id, (int)Faction.Player))
                if (airborne > 0) throw new InvalidOperationException(TrainerLocale.T("carrier.msg.airborne"));
            string sourceIndex = id.ToString(System.Globalization.CultureInfo.InvariantCulture);
            foreach (List<MobileMapObject> pending in manager.aircraftPreparation.Values)
                foreach (MobileMapObject squadron in pending)
                    if (squadron != null && squadron.currentFaction == (int)Faction.Player && squadron.createdBy.Count >= 2 &&
                        squadron.createdBy[0] == ship && squadron.createdBy[1] == sourceIndex)
                        throw new InvalidOperationException(TrainerLocale.T("carrier.msg.preparing"));
        }

        internal static void RestoreDefault(MobileMapObject fleet, int slot)
        {
            RequireSafeEdit(fleet, slot);
            var hull = FleetTools.Data(fleet.unitPrefabs[slot]);
            var id=WotsAirOps.AirPlatformId.ForShip(fleet.unitPrefabs[slot],fleet.unitInstances[slot]);var prior=CurrentTypes(fleet,slot);
            WotsAirOps.ExtendedAirAdapter.GuardCollision(id,prior,hull.aircraftOnBoard);
            string original = CampaignManager.instance.SetIntListToString(hull.aircraftTotal);
            var edit = FleetTools.Find(fleet, slot);
            if (edit != null)
            {
                edit.aircraftTypes = null;
                edit.aircraftCapacity = null;
            }
            fleet.currentAircraft[slot] = original;
            WotsAirOps.ExtendedAirAdapter.Edited(CampaignManager.instance,id,prior);
            FleetTools.Refresh(fleet);
        }

        internal static void Apply(MobileMapObject fleet, int slot, List<string> types, List<int> counts)
        {
            RequireSafeEdit(fleet, slot);
            var manager = CampaignManager.instance;
            List<string> original = CurrentTypes(fleet, slot);
            if (types.Count != original.Count || counts.Count != original.Count) throw new InvalidOperationException(TrainerLocale.T("carrier.msg.slots_changed"));
            var unique = new HashSet<string>();
            for (int i = 0; i < types.Count; i++)
            {
                if ((!AircraftRegistry.Has(types[i]) && types[i] != original[i]) || !unique.Add(types[i]))
                    throw new InvalidOperationException(TrainerLocale.T("carrier.msg.duplicate_type"));
                if (counts[i] < 0 || counts[i] > 999) throw new InvalidOperationException(TrainerLocale.T("carrier.msg.count_range"));
            }

            var id=WotsAirOps.AirPlatformId.ForShip(fleet.unitPrefabs[slot],fleet.unitInstances[slot]);
            WotsAirOps.ExtendedAirAdapter.GuardCollision(id,original,types);
            AircraftRegistry.Supply(types);
            var edit = FleetTools.GetOrRegister(fleet, slot);
            edit.aircraftTypes = new List<string>(types);
            edit.aircraftCapacity = new List<int>(counts);
            fleet.currentAircraft[slot] = manager.SetIntListToString(counts);
            WotsAirOps.ExtendedAirAdapter.Edited(manager,id,original);
            FleetTools.Refresh(fleet);
        }
    }
}
