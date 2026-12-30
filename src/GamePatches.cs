using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;
using WorldMapStrategyKit;

namespace WotsExtendedTrainer
{
    internal static class GamePatches
    {
        [ThreadStatic] private static ShipEdit buildingShip;
        private static readonly FieldInfo[] HullFields = typeof(UnitData).GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly);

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

        internal static bool TryResolveCreateUnitGroupSite(MethodBase method, out int callIndex, out int localIndex)
        {
            callIndex = -1;
            localIndex = -1;
            if (method == null) return false;
            try
            {
                var code = PatchProcessor.GetOriginalInstructions(method, null);
                CodeInstruction matchedLoad;
                return TryResolveCreateUnitGroupSite(code, method, out callIndex, out localIndex, out matchedLoad);
            }
            catch
            {
                return false;
            }
        }

        internal static bool TryResolveCreateUnitGroupSite(
            IList<CodeInstruction> code,
            MethodBase original,
            out int callIndex,
            out int localIndex,
            out CodeInstruction matchedLoad)
        {
            callIndex = -1;
            localIndex = -1;
            matchedLoad = null;
            if (code == null || original == null) return false;

            MethodBody body;
            try { body = original.GetMethodBody(); }
            catch { return false; }
            if (body == null || body.LocalVariables == null) return false;

            MethodInfo build = AccessTools.Method(typeof(PrefabBuilder), "BuildModelPrefab",
                new[] { typeof(string), typeof(string), typeof(string), typeof(UnitType), typeof(Vector3),
                        typeof(float), typeof(float), typeof(Faction), typeof(int), typeof(List<int>) });
            FieldInfo unitPrefabs = AccessTools.Field(typeof(UnitGroupData), "unitPrefabs");
            FieldInfo unitNames = AccessTools.Field(typeof(UnitGroupData), "unitNames");
            MethodInfo listGetItem = AccessTools.PropertyGetter(typeof(List<string>), "Item");
            if (build == null || unitPrefabs == null || unitNames == null || listGetItem == null) return false;

            int buildMatches = 0;
            for (int i = 0; i < code.Count; i++)
            {
                if (code[i].opcode == OpCodes.Callvirt && Equals(code[i].operand, build))
                {
                    buildMatches++;
                    callIndex = i;
                }
            }
            if (buildMatches != 1 || callIndex < 4) return false;

            int prefabLocal = -1;
            int prefabLoadPos = -1;
            CodeInstruction prefabLoad = null;
            int nameLocal = -1;
            int nameLoadPos = -1;
            CodeInstruction nameLoad = null;

            int start = Math.Max(0, callIndex - 45);
            for (int i = start; i + 3 < callIndex; i++)
            {
                int argIndex;
                if (!GameCapabilities.TryGetArgIndex(code[i], out argIndex) || argIndex != 1) continue;
                int candLocal;
                if (!GameCapabilities.IsLocalLoad(code[i + 2], out candLocal)) continue;
                if (!code[i + 3].Calls(listGetItem)) continue;

                if (code[i + 1].LoadsField(unitPrefabs))
                {
                    prefabLocal = candLocal;
                    prefabLoadPos = i + 2;
                    prefabLoad = code[i + 2];
                }
                else if (code[i + 1].LoadsField(unitNames))
                {
                    nameLocal = candLocal;
                    nameLoadPos = i + 2;
                    nameLoad = code[i + 2];
                }
            }

            if (prefabLocal < 0 || prefabLocal != nameLocal) return false;
            localIndex = prefabLocal;
            if (localIndex >= body.LocalVariables.Count || body.LocalVariables[localIndex].LocalType != typeof(int))
                return false;

            int earliest = Math.Min(prefabLoadPos, nameLoadPos) + 1;
            for (int i = earliest; i < callIndex; i++)
            {
                int stored;
                if (GameCapabilities.IsLocalStore(code[i], out stored) && stored == localIndex)
                    return false;
            }

            matchedLoad = nameLoad ?? prefabLoad;
            return matchedLoad != null;
        }

        private static IEnumerable<CodeInstruction> BuildGroup(IEnumerable<CodeInstruction> instructions, MethodBase original)
        {
            var code = new List<CodeInstruction>(instructions);
            int callIndex;
            int localIndex;
            CodeInstruction matchedLoad;
            if (!TryResolveCreateUnitGroupSite(code, original, out callIndex, out localIndex, out matchedLoad))
                throw new InvalidOperationException("Unexpected campaign battle spawn layout.");

            CodeInstruction originalCall = code[callIndex];
            var group = new CodeInstruction(OpCodes.Ldarg_1);
            group.labels.AddRange(originalCall.labels);
            group.blocks.AddRange(originalCall.blocks);

            var output = new List<CodeInstruction>(code.Count + 2);
            for (int i = 0; i < code.Count; i++)
            {
                if (i == callIndex)
                {
                    output.Add(group);
                    output.Add(GameCapabilities.CloneLocalLoad(matchedLoad));
                    output.Add(new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(GamePatches), "BuildShip")));
                }
                else
                {
                    output.Add(code[i]);
                }
            }
            return output;
        }

        private static Unit BuildShip(PrefabBuilder builder, string path, string prefab, string instanceName, UnitType type,
            Vector3 position, float heading, float speed, Faction faction, int skin, List<int> payloads, UnitGroupData group, int slot)
        {
            ShipEdit edit = null;
            if (type == UnitType.Sea && faction == Faction.Player && group != null && group.unitInstances != null &&
                slot >= 0 && slot < group.unitInstances.Count)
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
                if (TrainerPlugin.IsCarrierEditorActive && ship != null && edit.aircraftTypes != null && edit.aircraftCapacity != null)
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
            string marker = "WotsExtendedTrainer:" + ship.GetInstanceID().ToString(CultureInfo.InvariantCulture);
            if (source.name == marker) return source;
            UnitData copy = ScriptableObject.CreateInstance<UnitData>();
            foreach (FieldInfo field in HullFields)
                if (!field.IsInitOnly) field.SetValue(copy, field.GetValue(source));
            copy.name = marker;
            ship.unitData = copy;
            if (ship.unitSea != null && ship.unitSea.unitData == source) ship.unitSea.unitData = copy;
            if (ship.unitAir != null && ship.unitAir.unitData == source) ship.unitAir.unitData = copy;
            ship.gameObject.AddComponent<ClonedHull>().Data = copy;
            return copy;
        }

        private static void ResetMap()
        {
            BaseAirSuppression.Clear();
            BaseAircraft.Clear();
            try { CampaignOverlay.Disable(); }
            catch (Exception error) { TrainerPlugin.ReportWarning("关闭战役地图覆盖层失败：" + error.Message); }
        }

        private static void BeforeStartCampaign(string __0)
        {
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
