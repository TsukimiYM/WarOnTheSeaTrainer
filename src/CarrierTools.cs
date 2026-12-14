using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;
using WorldMapStrategyKit;

namespace WotsExtendedTrainer
{
    internal static class CarrierTools
    {
        private enum SourceKind
        {
            Fleet = 0,
            Identity = 1,
            InterfaceSelection = 2,
            Animator = 3
        }

        private sealed class Context
        {
            internal CodeInstruction[] Loads;
            internal SourceKind Kind;
            internal int ExpectedTypesReads;
            internal int ExpectedCapacityReads;
        }

        private static readonly Dictionary<MethodBase, Context> Contexts = new Dictionary<MethodBase, Context>();
        private static readonly FieldInfo AircraftTypesField = AccessTools.Field(typeof(UnitData), "aircraftOnBoard");
        private static readonly FieldInfo AircraftTotalField = AccessTools.Field(typeof(UnitData), "aircraftTotal");
        internal static bool Ready { get; private set; }

        internal static void Install(Harmony harmony)
        {
            Ready = false;
            Contexts.Clear();

            Prepare(typeof(CampaignInterface), "OpenCreateAirStrike", Type.EmptyTypes, SourceKind.InterfaceSelection, 3, 0, Arg(0), Local(0));
            Prepare(typeof(CampaignInterface), "GetIndexOfFirstShipWithAircraft", new[] { typeof(MobileMapObject) }, SourceKind.InterfaceSelection, 1, 0, Arg(0), Local(2));
            Prepare(typeof(CampaignInterface), "LaunchFirstIndexFound", new[] { typeof(MobileMapObject) }, SourceKind.Fleet, 1, 0, Arg(1), Local(0));
            Prepare(typeof(CampaignManager), "SetAircraftReturnedToShip", new[] { typeof(MobileMapObject), typeof(MobileMapObject), typeof(bool) }, SourceKind.Fleet, 1, 1, Arg(2), Local(0));
            Prepare(typeof(CampaignManager), "GetShipAircraftAlreadyInAir", new[] { typeof(string), typeof(int), typeof(int) }, SourceKind.Identity, 1, 0, Arg(1), Arg(2), Arg(3));
            Prepare(typeof(ResupplyShips), "ResetAircraft", new[] { typeof(MobileMapObject) }, SourceKind.Fleet, 0, 1, Arg(1), Local(0));
            Prepare(typeof(ResupplyShips), "GetShipAircraftCost", new[] { typeof(int), typeof(MobileMapObject) }, SourceKind.Fleet, 1, 1, Arg(2), Arg(1));
            Prepare(typeof(ResupplyShips), "NumberOfMissingAircraftOnShip", new[] { typeof(MobileMapObject), typeof(int) }, SourceKind.Fleet, 0, 2, Arg(1), Arg(2));
            Prepare(typeof(SummaryStats), "CreateOwnedShipsList", Type.EmptyTypes, SourceKind.Fleet, 0, 1, Local(3), Local(4));
            Prepare(typeof(AutoPlayerManager), "LaunchAutoScout", new[] { typeof(string) }, SourceKind.Animator, 1, 0, Local(0), Local(1));

            HarmonyMethod patch = new HarmonyMethod(typeof(CarrierTools), "Transpile");
            foreach (MethodBase method in Contexts.Keys) harmony.Patch(method, transpiler: patch);
            Ready = true;
        }

        private static CodeInstruction Arg(int index) { return new CodeInstruction(OpCodes.Ldarg, (short)index); }
        private static CodeInstruction Local(int index) { return new CodeInstruction(OpCodes.Ldloc, (short)index); }

        private static void Prepare(Type owner, string name, Type[] args, SourceKind kind, int typesReads, int capacityReads, params CodeInstruction[] loads)
        {
            MethodInfo method = AccessTools.Method(owner, name, args);
            if (method == null || method.GetMethodBody() == null) throw new MissingMethodException(owner.Name, name);
            Contexts.Add(method, new Context
            {
                Loads = loads,
                Kind = kind,
                ExpectedTypesReads = typesReads,
                ExpectedCapacityReads = capacityReads
            });
        }

        private static IEnumerable<CodeInstruction> Transpile(IEnumerable<CodeInstruction> instructions, MethodBase original)
        {
            Context context = Contexts[original];
            var output = new List<CodeInstruction>();
            int typesReads = 0;
            int capacityReads = 0;
            foreach (CodeInstruction instruction in instructions)
            {
                bool types = instruction.opcode == OpCodes.Ldfld && Equals(instruction.operand, AircraftTypesField);
                bool capacity = instruction.opcode == OpCodes.Ldfld && Equals(instruction.operand, AircraftTotalField);
                if (!types && !capacity)
                {
                    output.Add(instruction);
                    continue;
                }

                if (types) ++typesReads;
                else ++capacityReads;

                int start = output.Count;
                foreach (CodeInstruction load in context.Loads) output.Add(new CodeInstruction(load.opcode, load.operand));
                output[start].labels.AddRange(instruction.labels);
                output[start].blocks.AddRange(instruction.blocks);
                string getter = HelperName(context.Kind, capacity);
                output.Add(new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(CarrierTools), getter)));
            }
            if (typesReads != context.ExpectedTypesReads || capacityReads != context.ExpectedCapacityReads)
                throw new InvalidOperationException("Aircraft field layout changed in " + original.DeclaringType.Name + "." + original.Name);
            return output;
        }

        private static string HelperName(SourceKind kind, bool capacity)
        {
            switch (kind)
            {
                case SourceKind.Identity:
                    return capacity ? "ReadCapacityByIdentity" : "ReadTypesByIdentity";
                case SourceKind.InterfaceSelection:
                    return capacity ? "ReadCapacityFromInterface" : "ReadTypesFromInterface";
                case SourceKind.Animator:
                    return capacity ? "ReadCapacityFromAnimator" : "ReadTypesFromAnimator";
                default:
                    return capacity ? "ReadCapacity" : "ReadTypes";
            }
        }

        private static List<string> ReadTypes(UnitData hull, MobileMapObject fleet, int slot)
        {
            ShipEdit edit = FleetTools.Find(fleet, slot);
            return edit != null && edit.aircraftTypes != null ? edit.aircraftTypes : hull.aircraftOnBoard;
        }

        private static List<string> ReadTypesByIdentity(UnitData hull, string prefab, int index, int faction)
        {
            ShipEdit edit = faction == (int)Faction.Player ? FleetTools.Find(prefab, index) : null;
            return edit != null && edit.aircraftTypes != null ? edit.aircraftTypes : hull.aircraftOnBoard;
        }

        private static List<string> ReadTypesFromInterface(UnitData hull, CampaignInterface ui, int slot)
        {
            return ui != null && ui.currentMapObject != null
                ? ReadTypes(hull, ui.currentMapObject.mobileMapObject, slot)
                : hull.aircraftOnBoard;
        }

        private static List<string> ReadTypesFromAnimator(UnitData hull, GameObjectAnimator goa, int slot)
        {
            return goa != null ? ReadTypes(hull, goa.mobileMapObject, slot) : hull.aircraftOnBoard;
        }

        private static List<int> ReadCapacity(UnitData hull, MobileMapObject fleet, int slot)
        {
            ShipEdit edit = FleetTools.Find(fleet, slot);
            return edit != null && edit.aircraftCapacity != null ? edit.aircraftCapacity : hull.aircraftTotal;
        }

        private static List<int> ReadCapacityByIdentity(UnitData hull, string prefab, int index, int faction)
        {
            ShipEdit edit = faction == (int)Faction.Player ? FleetTools.Find(prefab, index) : null;
            return edit != null && edit.aircraftCapacity != null ? edit.aircraftCapacity : hull.aircraftTotal;
        }

        private static List<int> ReadCapacityFromInterface(UnitData hull, CampaignInterface ui, int slot)
        {
            return ui != null && ui.currentMapObject != null
                ? ReadCapacity(hull, ui.currentMapObject.mobileMapObject, slot)
                : hull.aircraftTotal;
        }

        private static List<int> ReadCapacityFromAnimator(UnitData hull, GameObjectAnimator goa, int slot)
        {
            return goa != null ? ReadCapacity(hull, goa.mobileMapObject, slot) : hull.aircraftTotal;
        }

        internal static bool CanEdit(MobileMapObject fleet, int slot)
        {
            if (!Ready || !FleetTools.IsPlayerSea(fleet) || slot < 0 || slot >= fleet.unitPrefabs.Count ||
                slot >= fleet.unitInstances.Count || slot >= fleet.currentAircraft.Count || slot >= fleet.aircraftCooldown.Count)
                return false;
            UnitData hull = FleetTools.Data(fleet.unitPrefabs[slot]);
            return hull != null && hull.aircraftOnBoard != null && hull.aircraftTotal != null &&
                hull.aircraftOnBoard.Count > 0 && hull.aircraftOnBoard.Count == hull.aircraftTotal.Count &&
                Utilities.IsCarrier(fleet.unitPrefabs[slot]);
        }

        internal static List<string> NavalAircraft()
        {
            var ids = new List<string>();
            EngagementManager database = EngagementManager.instance;
            if (database == null || database.unitSeaDictionary == null || database.unitAirDictionary == null) return ids;
            foreach (string ship in database.unitSeaDictionary.Keys)
            {
                UnitData hull = FleetTools.Data(ship);
                if (hull == null || hull.aircraftOnBoard == null) continue;
                foreach (string aircraft in hull.aircraftOnBoard)
                {
                    UnitData plane = FleetTools.Data(aircraft);
                    if (plane != null && plane.unitType == UnitType.Air && database.unitAirDictionary.ContainsKey(aircraft) && !ids.Contains(aircraft))
                        ids.Add(aircraft);
                }
            }
            ids.Sort(delegate(string left, string right) { return StringComparer.CurrentCulture.Compare(FleetTools.DisplayName(left), FleetTools.DisplayName(right)); });
            return ids;
        }

        internal static List<string> CurrentTypes(MobileMapObject fleet, int slot)
        {
            return new List<string>(ReadTypes(FleetTools.Data(fleet.unitPrefabs[slot]), fleet, slot));
        }

        internal static List<int> CurrentCounts(MobileMapObject fleet, int slot)
        {
            return CampaignManager.instance.GetIntListFromString(fleet.currentAircraft[slot]);
        }

        internal static void Apply(MobileMapObject fleet, int slot, List<string> types, List<int> counts)
        {
            if (types == null || counts == null) throw new InvalidOperationException(TrainerLocale.T("carrier.msg.empty_args"));
            if (fleet == null || fleet != FleetTools.SelectedFleet() || !CanEdit(fleet, slot))
                throw new InvalidOperationException(TrainerLocale.T("carrier.msg.select_in_fleet"));
            CampaignInterface ui = CampaignInterface.instance;
            CampaignManager manager = CampaignManager.instance;
            if (ui == null || manager == null) throw new InvalidOperationException(TrainerLocale.T("common.enter_campaign_first"));
            if (ui.isSelectingAircraftType) throw new InvalidOperationException(TrainerLocale.T("carrier.msg.close_airstrike_ui"));

            string ship = fleet.unitPrefabs[slot];
            int id = fleet.unitInstances[slot];
            if (String.IsNullOrEmpty(ship) || id < 0)
                throw new InvalidOperationException(TrainerLocale.T("carrier.msg.invalid_id"));
            int[] inAir = manager.GetShipAircraftAlreadyInAir(ship, id, (int)Faction.Player);
            if (inAir != null)
            {
                foreach (int airborne in inAir)
                    if (airborne > 0) throw new InvalidOperationException(TrainerLocale.T("carrier.msg.airborne"));
            }

            List<string> original = CurrentTypes(fleet, slot);
            List<int> existingCounts = CurrentCounts(fleet, slot);
            if (existingCounts == null || existingCounts.Count != original.Count)
                throw new InvalidOperationException(TrainerLocale.T("carrier.msg.invalid_data"));
            if (types.Count != original.Count || counts.Count != original.Count)
                throw new InvalidOperationException(TrainerLocale.T("carrier.msg.slots_changed"));

            List<string> naval = NavalAircraft();
            var unique = new HashSet<string>();
            for (int i = 0; i < types.Count; i++)
            {
                if (String.IsNullOrEmpty(types[i]) || (!naval.Contains(types[i]) && types[i] != original[i]) || !unique.Add(types[i]))
                    throw new InvalidOperationException(TrainerLocale.T("carrier.msg.duplicate_type"));
                if (counts[i] < 0 || counts[i] > 999)
                    throw new InvalidOperationException(TrainerLocale.T("carrier.msg.count_range"));
            }

            string encoded = manager.SetIntListToString(counts);
            var edit = FleetTools.GetOrRegister(fleet, slot);
            edit.aircraftTypes = new List<string>(types);
            edit.aircraftCapacity = new List<int>(counts);
            fleet.currentAircraft[slot] = encoded;
            FleetTools.Refresh(fleet);
        }
    }
}
