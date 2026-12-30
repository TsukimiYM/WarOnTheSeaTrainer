// Copyright (C) 2026 TsukimiYM | GPL-3.0-only with Host Application Linking Exception (see LICENSE and LICENSE-EXCEPTION.md)
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Reflection.Emit;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;
using WorldMapStrategyKit;

namespace WotsTrainer109A
{
    internal static class GamePatches
    {
        [ThreadStatic] private static ShipEdit buildingShip;
        private static readonly FieldInfo[] HullFields = typeof(UnitData).GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly);
        private static readonly Dictionary<MobileMapObject, FleetSensorFields> FleetSensorOriginals = new Dictionary<MobileMapObject, FleetSensorFields>();

        private struct FleetSensorFields
        {
            private readonly float visual, surfaceBase, airBase, passiveSonar, surfaceTotal, airTotal;

            internal FleetSensorFields(MobileMapObject fleet)
            {
                visual = fleet.visualBaseRange;
                surfaceBase = fleet.surfaceDetectionBaseRange;
                airBase = fleet.airDetectionBaseRange;
                passiveSonar = fleet.passiveSonarBaseRange;
                surfaceTotal = fleet.surfaceDetectionTotalRange;
                airTotal = fleet.airDetectionTotalRange;
            }

            internal void Put(MobileMapObject fleet)
            {
                fleet.visualBaseRange = visual;
                fleet.surfaceDetectionBaseRange = surfaceBase;
                fleet.airDetectionBaseRange = airBase;
                fleet.passiveSonarBaseRange = passiveSonar;
                fleet.surfaceDetectionTotalRange = surfaceTotal;
                fleet.airDetectionTotalRange = airTotal;
            }
        }

        internal static void ClearFleetSensorOriginals()
        {
            FleetSensorOriginals.Clear();
        }

        internal static void InstallLifecycle(Harmony harmony)
        {
            Patch(harmony, typeof(CampaignManager), "StartCampaign", new[] { typeof(string) }, prefix: "BeforeStartCampaign");
            Patch(harmony, typeof(CampaignManager), "LoadCampaign", new[] { typeof(string) }, prefix: "ResetMap", postfix: "LoadSidecar");
            Patch(harmony, typeof(CampaignManager), "SaveCampaign", new[] { typeof(string) }, postfix: "SaveSidecar");
            Patch(harmony, typeof(CampaignManager), "ExportWorldData", Type.EmptyTypes, prefix: "RestoreCombatUnits");
            Patch(harmony, typeof(EngagementData), "SaveCombat", new[] { typeof(string) }, prefix: "RestoreCombatUnits", postfix: "SaveCombatSidecar");
            Patch(harmony, typeof(CampaignInterface), "QuitCampaign", Type.EmptyTypes, prefix: "BeforeQuitCampaign");

            try
            {
                Type menu = typeof(MenuSystem);
                if (AccessTools.Method(menu, "DeleteSelection", Type.EmptyTypes) != null &&
                    menu.GetField("selectionFileNames") != null && menu.GetField("currentSelectedIndex") != null &&
                    menu.GetField("selectType") != null)
                    Patch(harmony, menu, "DeleteSelection", Type.EmptyTypes, prefix: "BeforeDeleteSelection", postfix: "AfterDeleteSelection");
            }
            catch (Exception error)
            {
                TrainerPlugin.ReportWarning("跳过战役伴生文件删除挂钩：" + error.Message);
            }
        }

        internal static void InstallOverlay(Harmony harmony)
        {
            Patch(harmony, typeof(CampaignInterface), "SetContactColor", new[] { typeof(MobileMapObject), typeof(bool) }, postfix: "RefreshIcon");
            Patch(harmony, typeof(WMSK), "UpdateFogOfWarLayer", Type.EmptyTypes, postfix: "RefreshFog");
        }

        internal static void InstallSaveAndBattle(Harmony harmony)
        {
            Patch(harmony, typeof(CampaignManager), "GetCampaignDataString", Type.EmptyTypes, postfix: "Save");
            Patch(harmony, typeof(CampaignManager), "LoadCampaign", new[] { typeof(string) }, postfix: "Load");
            Patch(harmony, typeof(CampaignManager), "GenerateUnitGroupData", new[] { typeof(GameObjectAnimator), typeof(Vector3), typeof(float), typeof(float), typeof(int) }, postfix: "StampGroup");
            Patch(harmony, typeof(Utilities), "GetShipDisplayName", new[] { typeof(string), typeof(string), typeof(int) }, prefix: "LookupName");
            Patch(harmony, typeof(EngagementData), "CreateUnitGroup", new[] { typeof(UnitGroupData) }, transpiler: "BuildGroup");
            Patch(harmony, typeof(PrefabBuilder), "ApplyMaterials", new[] { typeof(UnitType), typeof(Faction) }, prefix: "ApplyLivery", finalizer: "RestoreMaterials");
        }

        internal static ConfigEntry<float> FleetSensorMultiplier { get; private set; }

        internal static void BindFleetSensorConfig(ConfigFile config)
        {
            FleetSensorMultiplier = config.Bind("Campaign", "FleetSensorMultiplier", 10f,
                new ConfigDescription("Detection multiplier for enhanced player fleets.", new AcceptableValueRange<float>(1f, 100f)));
        }

        internal static void InstallFleetSensors(Harmony harmony)
        {
            Patch(harmony, typeof(CampaignManager), "SetMobileMapObjectSensors", new[] { typeof(MobileMapObject) },
                postfix: "BoostFleetSensors", transpiler: "CaptureFleetSensors");
            Patch(harmony, typeof(CampaignManager), "GetGOADataForMobileMapObject", new[] { typeof(GameObjectAnimator) },
                transpiler: "WrapFleetSensorJson");
            Patch(harmony, typeof(CampaignManager), "GetGOADataForMobileMapObject",
                new[] { typeof(GameObjectAnimator), typeof(List<GameObjectAnimator>) }, transpiler: "WrapFleetSensorJson");
            Patch(harmony, typeof(CampaignManager), "CheckMobileSpotMobile",
                new[] { typeof(List<GameObjectAnimator>), typeof(List<GameObjectAnimator>) }, transpiler: "ScaleSearchGates");
        }

        private static void Patch(Harmony harmony, Type type, string name, Type[] args, string prefix = null, string postfix = null, string transpiler = null, string finalizer = null)
        {
            MethodInfo method = AccessTools.Method(type, name, args);
            if (method == null) throw new MissingMethodException(type.Name, name);
            harmony.Patch(method, Method(prefix), Method(postfix), Method(transpiler), Method(finalizer), ilmanipulator: null);
        }

        private static HarmonyMethod Method(string name)
        {
            return name == null ? null : new HarmonyMethod(typeof(GamePatches), name);
        }

        private static void Save(ref string __result)
        {
            __result = FleetTools.SavePostfixText(__result);
        }

        private static void Load(string __0)
        {
            try { FleetTools.LoadExtras(__0); }
            catch (Exception error) { TrainerPlugin.Report(error); }
        }

        private static void StampGroup(GameObjectAnimator __0, int __4, ref string __result)
        {
            if (__4 != (int)Faction.Player || __0 == null || String.IsNullOrEmpty(__result)) return;
            MobileMapObject fleet = __0.mobileMapObject;
            if (!FleetTools.IsPlayerSea(fleet)) return;
            var ids = new List<string>();
            bool edited = false;
            for (int i = 0; i < fleet.unitPrefabs.Count; i++)
            {
                ShipEdit ship = FleetTools.Find(fleet, i);
                ids.Add(ship == null ? String.Empty : FleetTools.MakeToken(ship.instance));
                edited |= ship != null;
            }
            if (!edited) return;
            UnitGroupData group = JsonUtility.FromJson<UnitGroupData>(__result);
            if (group.unitNames.Count != ids.Count || group.unitPrefabs.Count != ids.Count) return;
            group.unitInstances = ids;
            __result = JsonUtility.ToJson(group);
        }

        private static bool LookupName(string __0, string __1, int __2, ref string __result)
        {
            ShipEdit ship = FleetTools.Find(__0, __2 >= 0 ? __2 : FleetTools.InstanceFromToken(__1));
            if (ship == null || String.IsNullOrEmpty(ship.displayName)) return true;
            __result = ship.displayName;
            return false;
        }

        private static IEnumerable<CodeInstruction> BuildGroup(IEnumerable<CodeInstruction> instructions)
        {
            MethodInfo build = AccessTools.Method(typeof(PrefabBuilder), "BuildModelPrefab");
            var output = new List<CodeInstruction>();
            int patched = 0;
            foreach (CodeInstruction instruction in instructions)
            {
                if (instruction.opcode != OpCodes.Callvirt || !Equals(instruction.operand, build))
                {
                    output.Add(instruction);
                    continue;
                }
                ++patched;
                var group = new CodeInstruction(OpCodes.Ldarg_1);
                group.labels.AddRange(instruction.labels);
                group.blocks.AddRange(instruction.blocks);
                output.Add(group);
                output.Add(new CodeInstruction(OpCodes.Ldloc_S, (byte)9));
                output.Add(new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(GamePatches), "BuildShip")));
            }
            if (patched != 1) throw new InvalidOperationException("Unexpected campaign battle spawn layout.");
            return output;
        }

        private static Unit BuildShip(PrefabBuilder builder, string path, string prefab, string instanceName, UnitType type,
            Vector3 position, float heading, float speed, Faction faction, int skin, List<int> payloads, UnitGroupData group, int slot)
        {
            ShipEdit edit = null;
            if (type == UnitType.Sea && faction == Faction.Player && group.unitInstances != null && slot < group.unitInstances.Count)
                edit = FleetTools.Find(prefab, FleetTools.InstanceFromToken(group.unitInstances[slot]));
            if (edit == null) return builder.BuildModelPrefab(path, prefab, instanceName, type, position, heading, speed, faction, skin, payloads);

            ShipEdit previous = buildingShip;
            buildingShip = edit;
            try
            {
                if (edit.paintPrefab == prefab)
                {
                    ModelLine[] lines = FleetTools.Model(prefab);
                    if (edit.paintIndex >= 0 && edit.paintIndex + 1 < lines.Length) skin = edit.paintIndex;
                }
                Unit ship = builder.BuildModelPrefab(path, prefab, instanceName, type, position, heading, speed, faction, skin, payloads);
                if (CarrierTools.Ready && ship != null && edit.aircraftTypes != null && edit.aircraftCapacity != null)
                {
                    UnitData data = CopyUnitData(ship);
                    data.aircraftOnBoard = new List<string>(edit.aircraftTypes);
                    data.aircraftTotal = new List<int>(edit.aircraftCapacity);
                }
                return ship;
            }
            finally { buildingShip = previous; }
        }

        private static void ApplyLivery(PrefabBuilder __instance, ref List<string> __state)
        {
            ShipEdit ship = buildingShip;
            if (ship == null || String.IsNullOrEmpty(ship.paintPrefab) || ship.paintPrefab == ship.prefab) return;
            ModelLine[] model = FleetTools.Model(ship.paintPrefab);
            int line = ship.paintIndex + 1;
            if (line < 1 || line >= model.Length || model[line] == null) return;
            List<string> original = __instance.modelReference.materialName;
            string[] materialNames = model[line].materialName ?? new string[0];
            if (materialNames.Length == 0 && (original == null || original.Count == 0))
            {
                ApplyEmbeddedLivery(__instance, ship.paintPrefab, model[0]);
                return;
            }
            if (original == null || original.Count != materialNames.Length) return;
            __state = original;
            __instance.modelReference.materialName = new List<string>(materialNames);
        }

        private static void ApplyEmbeddedLivery(PrefabBuilder builder, string prefab, ModelLine model)
        {
            try
            {
                string prefix = String.IsNullOrEmpty(model.equivalentModelPath) ? "unit/sea/" + prefab + "/" : model.equivalentModelPath;
                string modelName = String.IsNullOrEmpty(model.equivalentModelPath) ? prefab : prefix.TrimEnd('/').Substring(prefix.TrimEnd('/').LastIndexOf('/') + 1);
                GameObject source = AssetLoader.instance.LoadGameObjectFromAssetBundle(prefix + modelName + "/" + modelName);
                if (source == null) return;
                foreach (MeshRenderer from in source.GetComponentsInChildren<MeshRenderer>(true))
                {
                    GameObject target;
                    if (!builder.everything.TryGetValue(from.gameObject.name, out target) || target == null) continue;
                    MeshRenderer to = target.GetComponent<MeshRenderer>();
                    MeshFilter fromFilter = from.GetComponent<MeshFilter>();
                    MeshFilter toFilter = target.GetComponent<MeshFilter>();
                    if (to == null || fromFilter == null || toFilter == null || fromFilter.sharedMesh == null || toFilter.sharedMesh == null) continue;
                    if (fromFilter.sharedMesh.vertexCount != toFilter.sharedMesh.vertexCount ||
                        fromFilter.sharedMesh.subMeshCount != toFilter.sharedMesh.subMeshCount) continue;
                    Material[] alternate = from.sharedMaterials;
                    if (alternate.Length == to.sharedMaterials.Length) to.sharedMaterials = alternate;
                }
            }
            catch (Exception error) { TrainerPlugin.Report(error); }
        }

        private static void RestoreMaterials(PrefabBuilder __instance, List<string> __state)
        {
            if (__state != null && __instance.modelReference != null) __instance.modelReference.materialName = __state;
        }

        internal static UnitData CopyUnitData(Unit ship)
        {
            UnitData source = ship.unitData;
            if (source.name == "WotsTrainer109A:" + ship.GetInstanceID().ToString(CultureInfo.InvariantCulture)) return source;
            UnitData copy = ScriptableObject.CreateInstance<UnitData>();
            foreach (FieldInfo field in HullFields)
                if (!field.IsInitOnly) field.SetValue(copy, field.GetValue(source));
            copy.name = "WotsTrainer109A:" + ship.GetInstanceID().ToString(CultureInfo.InvariantCulture);
            ship.unitData = copy;
            if (ship.unitSea != null && ship.unitSea.unitData == source) ship.unitSea.unitData = copy;
            if (ship.unitAir != null && ship.unitAir.unitData == source) ship.unitAir.unitData = copy;
            ship.gameObject.AddComponent<ClonedHull>().Data = copy;
            return copy;
        }

        private static void ResetMap()
        {
            DirectCargo.ResetMode();
            BaseAirSuppression.Clear();
            BaseAirWing.Clear();
            LegacyTools.EnhancedFleets.Clear();
            ClearFleetSensorOriginals();
            try { CampaignOverlay.Disable(); }
            catch (Exception error) { TrainerPlugin.ReportWarning("关闭战役地图覆盖层失败：" + error.Message); }
        }

        private static void BeforeStartCampaign(string __0)
        {
            DirectCargo.ResetMode();
            if (String.IsNullOrEmpty(__0)) CampaignSidecar.ResetForNewCampaign();
            else ResetMap();
        }

        private static void LoadSidecar(string __0)
        {
            CampaignSidecar.LoadForFile(__0);
        }

        private static void SaveSidecar(string __0)
        {
            CampaignSidecar.SaveForFile(__0);
        }

        private static void RestoreCombatUnits()
        {
            MainGunReload.Disable();
            UnitBoosts.RestoreAllUnits();
        }

        private static void SaveCombatSidecar(EngagementData __instance, string __0)
        {
            if (__instance != null && __instance.isCampaignEngagement)
                CampaignSidecar.SaveForFile(__0);
        }

        private static void BeforeQuitCampaign()
        {
            DirectCargo.ResetMode();
            CampaignSidecar.ResetToMenu();
        }

        private static void BeforeDeleteSelection(MenuSystem __instance, out string __state)
        {
            __state = null;
            try
            {
                if (__instance == null || (__instance.selectType != SelectType.Load_Campaign &&
                    __instance.selectType != SelectType.Save_Campaign)) return;
                List<string> names = __instance.selectionFileNames;
                int index = __instance.currentSelectedIndex;
                if (names == null || index < 0 || index >= names.Count || String.IsNullOrEmpty(names[index])) return;
                string path = Path.Combine(Application.persistentDataPath, Path.Combine(Library.instance.campaignPath, names[index]));
                if (File.Exists(path)) __state = path;
            }
            catch (Exception error)
            {
                TrainerPlugin.ReportWarning("检查待删战役存档失败：" + error.Message);
            }
        }

        private static void AfterDeleteSelection(string __state)
        {
            if (__state != null && !File.Exists(__state)) CampaignSidecar.DeleteForFile(__state);
        }

        private static void RefreshIcon(CampaignInterface __instance, MobileMapObject __0)
        {
            CampaignOverlay.Paint(__instance, __0);
        }

        private static void RefreshFog(WMSK __instance)
        {
            CampaignOverlay.HideFog(__instance);
        }

        internal static float SensorMultiplier
        {
            get
            {
                float value = FleetSensorMultiplier != null ? FleetSensorMultiplier.Value : 10f;
                return value >= 1f && value <= 100f ? value : 10f;
            }
        }

        private static IEnumerable<CodeInstruction> CaptureFleetSensors(IEnumerable<CodeInstruction> instructions)
        {
            MethodInfo record = AccessTools.Method(typeof(GamePatches), "RecordFleetSensors", new[] { typeof(MobileMapObject) });
            int count = 0;
            foreach (CodeInstruction instruction in instructions)
            {
                if (instruction.opcode == OpCodes.Ret)
                {
                    var loadArg = new CodeInstruction(OpCodes.Ldarg_1);
                    loadArg.labels.AddRange(instruction.labels);
                    instruction.labels.Clear();
                    loadArg.blocks.AddRange(instruction.blocks);
                    instruction.blocks.Clear();
                    yield return loadArg;
                    yield return new CodeInstruction(OpCodes.Call, record);
                    count++;
                }
                yield return instruction;
            }
            if (count == 0) throw new InvalidOperationException("No native return in SetMobileMapObjectSensors.");
        }

        private static void RecordFleetSensors(MobileMapObject fleet)
        {
            if (object.ReferenceEquals(fleet, null)) return;
            if (LegacyTools.IsFleetSensorEnhanced(fleet)) FleetSensorOriginals[fleet] = new FleetSensorFields(fleet);
            else FleetSensorOriginals.Remove(fleet);
        }

        private static IEnumerable<CodeInstruction> WrapFleetSensorJson(IEnumerable<CodeInstruction> instructions)
        {
            MethodInfo unityToJson = AccessTools.Method(typeof(JsonUtility), "ToJson", new[] { typeof(object) });
            MethodInfo cleanToJson = AccessTools.Method(typeof(GamePatches), "CleanFleetSensorJson", new[] { typeof(object) });
            if (unityToJson == null || cleanToJson == null)
                throw new MissingMethodException("JsonUtility.ToJson(object)");
            int count = 0;
            foreach (CodeInstruction instruction in instructions)
            {
                if ((instruction.opcode == OpCodes.Call || instruction.opcode == OpCodes.Callvirt) &&
                    unityToJson.Equals(instruction.operand))
                {
                    instruction.opcode = OpCodes.Call;
                    instruction.operand = cleanToJson;
                    count++;
                }
                yield return instruction;
            }
            if (count != 1) throw new InvalidOperationException("Unexpected JsonUtility.ToJson call count in GetGOADataForMobileMapObject: " + count);
        }

        private static string CleanFleetSensorJson(object target)
        {
            MobileMapObject fleet = target as MobileMapObject;
            if (object.ReferenceEquals(fleet, null)) return JsonUtility.ToJson(target);
            FleetSensorFields clean;
            if (!FleetSensorOriginals.TryGetValue(fleet, out clean))
            {
                if (LegacyTools.IsFleetSensorEnhanced(fleet))
                    throw new InvalidOperationException("Enabled fleet lacks a native sensor snapshot; refusing to write a contaminated save.");
                return JsonUtility.ToJson(target);
            }
            FleetSensorFields live = new FleetSensorFields(fleet);
            try
            {
                clean.Put(fleet);
                return JsonUtility.ToJson(target);
            }
            finally
            {
                live.Put(fleet);
            }
        }

        private static void BoostFleetSensors(MobileMapObject __0)
        {
            if (!LegacyTools.IsFleetSensorEnhanced(__0)) return;
            // 1.09A adds air strengths to Base before overwriting it with Max, leaving Total zero.
            float airTotal = 0f;
            var units = EngagementManager.instance.unitDataDictionary;
            foreach (string prefab in __0.unitPrefabs) airTotal += units[prefab].airRadarStrength;
            float multiplier = SensorMultiplier;
            __0.airDetectionTotalRange = airTotal * multiplier;
            __0.surfaceDetectionTotalRange *= multiplier;
            __0.airDetectionBaseRange *= multiplier;
            __0.surfaceDetectionBaseRange *= multiplier;
            __0.passiveSonarBaseRange *= multiplier;
            __0.visualBaseRange *= multiplier;
        }

        private static float SearchDistance(float km, MobileMapObject observer)
        {
            return LegacyTools.IsFleetSensorEnhanced(observer) ? km / SensorMultiplier : km;
        }

        // Scale only the two preliminary rolls before TotalRange. Keep physical km for
        // BaseRange, TotalRange, and encounters. The earlier /1000 converts metres to km.
        private static IEnumerable<CodeInstruction> ScaleSearchGates(IEnumerable<CodeInstruction> instructions)
        {
            var code = new List<CodeInstruction>(instructions);
            var field = AccessTools.Field(typeof(MobileMapObject), "surfaceDetectionTotalRange");
            int total = code.FindIndex(i => i.LoadsField(field));
            int roll = code.FindIndex(i => i.LoadsConstant(0.001f));
            int limit = roll > 0 ? code.FindLastIndex(roll, i => i.LoadsConstant(1000f)) : -1;
            if (limit < 1 || total <= roll || !code[total - 1].IsLdloc() ||
                !code[limit - 1].IsLdloc() || code[limit - 1].opcode != code[roll - 1].opcode ||
                !Equals(code[limit - 1].operand, code[roll - 1].operand) ||
                code[limit + 1].opcode.FlowControl != FlowControl.Cond_Branch || code[roll + 1].opcode != OpCodes.Mul)
            {
                TrainerPlugin.Report(new InvalidOperationException("Unexpected CheckMobileSpotMobile layout. Search gates unchanged."));
                return code;
            }
            var observer = code[total - 1];
            var scale = AccessTools.Method(typeof(GamePatches), "SearchDistance");
            foreach (int index in new[] { roll, limit })
            {
                code.Insert(index, new CodeInstruction(observer.opcode, observer.operand));
                code.Insert(index + 1, new CodeInstruction(OpCodes.Call, scale));
            }
            return code;
        }

    }

    internal sealed class ClonedHull : MonoBehaviour
    {
        internal UnitData Data;

        private void OnDestroy()
        {
            if (Data != null) Destroy(Data);
        }
    }
}
