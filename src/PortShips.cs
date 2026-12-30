using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;
using WorldMapStrategyKit;

namespace WotsExtendedTrainer
{
    internal static class PortShips
    {
        private sealed class ConfirmState
        {
            internal MobileMapObject Draft;
            internal int Cost;
            internal bool Waived;
            internal ShipEdit[] Ships;
        }

        private static readonly List<ShipEdit> Pending = new List<ShipEdit>();
        private static readonly MethodInfo SetPurchaseCost = AccessTools.Method(typeof(CampaignInterface), "SetPurchaseCost");
        private static readonly MethodInfo IsShipClassAvailable = AccessTools.Method(typeof(UnitReference), "IsShipClassAvailable");
        private static readonly FieldInfo DropdownValue = AccessTools.Field(typeof(Dropdown), "m_Value");
        internal static bool Enabled { get; private set; }
        internal static bool Ready { get; private set; }

        internal static void Install(Harmony harmony)
        {
            Ready = false;
            Patch(harmony, typeof(CampaignInterface), "SetLocationPanelData", new[] { typeof(GameObjectAnimator) }, postfix: "ShowPortButton");
            Patch(harmony, typeof(CampaignInterface), "OpenCreateTaskForce", Type.EmptyTypes, postfix: "RefreshAfterOpeningPort");
            Patch(harmony, typeof(CampaignInterface), "AddShipUI", new[] { typeof(bool) }, postfix: "RefreshWhenShown");
            Patch(harmony, typeof(CampaignInterface), "ToggleAddShipUI", Type.EmptyTypes, postfix: "RefreshWhenToggled");
            Patch(harmony, typeof(CampaignInterface), "AddShipToTaskForce", new[] { typeof(bool) }, prefix: "AddShip");
            Patch(harmony, typeof(CampaignInterface), "CheckSufficientCommandPoints", Type.EmptyTypes, prefix: "AllowConfirmation");
            Patch(harmony, typeof(CampaignInterface), "PlayerDoneNewTaskForce", Type.EmptyTypes, prefix: "BeforeConfirmation", finalizer: "AfterConfirmation");
            Patch(harmony, typeof(CampaignInterface), "ClearNewGroupData", new[] { typeof(MobileMapObject) }, postfix: "ResetDraft");
            Patch(harmony, typeof(CampaignInterface), "RefundUnpurchasedShips", Type.EmptyTypes, postfix: "RefundDraft");
            Patch(harmony, typeof(CampaignInterface), "RemoveHighlightedShips", Type.EmptyTypes, postfix: "DropUnused", transpiler: "PatchRefundCost");
            Patch(harmony, typeof(CampaignInterface), "SetPurchaseCost", Type.EmptyTypes, postfix: "ShowDraftCost");
            Patch(harmony, typeof(UnitReference), "SetNamesInClassList", new[] { typeof(int) }, prefix: "ShowAllShipNames");
            Patch(harmony, typeof(UnitReference), "DisplayUnitReference", new[] { typeof(string), typeof(UnitType) }, postfix: "ShowUnitCost", transpiler: "PatchAvailabilityLabel");
            Patch(harmony, typeof(UnitReference), "PopulateUnitPulldown", new[] { typeof(List<string>), typeof(Dictionary<string, UnitListData>), typeof(Dropdown) }, prefix: "IncludeDefinedShips", postfix: "LabelUpcomingShips");
            Patch(harmony, typeof(EngagementManager), "BuildUnitDictionaries", Type.EmptyTypes, postfix: "CaptureGlobal");
            Patch(harmony, typeof(CampaignData), "InitialiseCampaignData", new[] { typeof(string) }, postfix: "PrepareRoster");
            Patch(harmony, typeof(UnitReference), "PopulateUnitReferencePulldowns", Type.EmptyTypes, prefix: "BeginCatalogue", transpiler: "PatchCatalogue");
            Patch(harmony, typeof(CampaignInterface), "SelectMapObject", new[] { typeof(GameObjectAnimator) }, postfix: "AfterSelection");
            Patch(harmony, typeof(FleetTools), "AppendPortShip", new[] { typeof(MobileMapObject), typeof(string), typeof(string), typeof(int), typeof(ShipEdit).MakeByRefType() }, transpiler: "PatchAppend");
            Patch(harmony, typeof(CampaignInterface), "DisbandTaskForce", new[] { typeof(bool) }, transpiler: "PatchOwned");
            Patch(harmony, typeof(CampaignInterface), "DestroyMapMobileObject", new[] { typeof(GameObjectAnimator) }, transpiler: "PatchOwned");
            Patch(harmony, typeof(CampaignManager), "CheckRepairedShips", Type.EmptyTypes, transpiler: "PatchOwned");
            Patch(harmony, typeof(Utilities), "GetUnitNationIndex", new[] { typeof(Unit) }, transpiler: "PatchOwned");
            Patch(harmony, typeof(Utilities), "GetUnitNation", new[] { typeof(string) }, transpiler: "PatchNationLookup");
            Patch(harmony, typeof(ResupplyShips), "GetShipResourceCost", new[] { typeof(int), typeof(MobileMapObject) }, transpiler: "PatchOwned");
            Ready = true;
        }

        private static void Patch(Harmony harmony, Type type, string method, Type[] args, string prefix = null,
            string postfix = null, string transpiler = null, string finalizer = null)
        {
            MethodInfo target = AccessTools.Method(type, method, args);
            if (target == null) throw new MissingMethodException(type.Name, method);
            harmony.Patch(target, Hook(prefix), Hook(postfix), Hook(transpiler), Hook(finalizer), ilmanipulator: null);
        }

        private static HarmonyMethod Hook(string name) { return name == null ? null : new HarmonyMethod(typeof(PortShips), name); }

        internal static void SetEnabled(bool value)
        {
            if (!Ready && !value) { Enabled = false; return; }
            Enabled = Ready && value;
            CampaignInterface ui = CampaignInterface.instance;
            if (ui == null || !ui.gameObject.activeInHierarchy || ui.currentMapObject == null || OwnedPort(ui.currentMapObject) == null) return;
            if (!IsDraft(ui))
            {
                ui.SetLocationPanelData(ui.currentMapObject);
                return;
            }
            SetPurchaseCost.Invoke(ui, null);
            UnitReference browser = UnitReference.instance;
            if (browser != null && browser.currentUnitType == UnitType.Sea)
            {
                if (Enabled) RefreshPortCatalogue(true);
                else
                {
                    browser.nationFilterIndex = browser.countriesPresent.Count;
                    SetDropdownValue(browser.subtypeFilter, 0);
                    browser.SetNationFilter();
                    if (browser.seaPrefabsFiltered.Count == 0) return;
                    if (!browser.seaPrefabsFiltered.Contains(browser.currentPrefab)) browser.currentPrefab = browser.seaPrefabsFiltered[0];
                    if (!String.IsNullOrEmpty(browser.currentPrefab))
                    {
                        string prefab = browser.currentPrefab;
                        browser.currentPrefab = String.Empty;
                        browser.DisplayUnitReference(prefab, UnitType.Sea);
                    }
                }
            }
        }

        // Private recruitment index. Never add to, clear or swap the game's lists.
        private static readonly Dictionary<string, UnitListData> Registered = new Dictionary<string, UnitListData>();
        private static readonly Dictionary<string, UnitListData> Catalogue = new Dictionary<string, UnitListData>(StringComparer.OrdinalIgnoreCase);
        private static readonly List<string> Order = new List<string>();
        private static readonly HashSet<string> Acquired = new HashSet<string>();
        private static Dictionary<string, UnitListData> ownedLookup;
        private static Dictionary<string, UnitListData> nativeRoster;
        private static CampaignData rosterOwner;
        private static bool extendedFilters;

        private static string ResourcePath(string relative)
        {
            var loader = AssetLoader.instance;
            string[] paths = loader == null ? null : loader.fullPathLocations;
            if (paths == null || paths.Length < 2)
                paths = new[] { Application.streamingAssetsPath + "/override", Application.streamingAssetsPath + "/default" };
            for (int i = 0; i < 2; i++)
            {
                if (String.IsNullOrEmpty(paths[i])) continue;
                string p = System.IO.Path.Combine(paths[i], relative);
                if (System.IO.File.Exists(p)) return new System.IO.FileInfo(p).Length > 0 ? p : null;
            }
            return null;
        }

        private static bool ValidID(string id)
        {
            return !String.IsNullOrEmpty(id) && id != "." && id != ".." && id.IndexOfAny(new[] { '/', '\\', ':' }) < 0;
        }

        private static bool ResourcesPresent(string id)
        {
            if (!ValidID(id)) return false;
            try
            {
                string stem = "unit/sea/" + id + "/" + id;
                string model = ResourcePath(stem + "_model.txt");
                if (model == null || ResourcePath(stem + "_data.txt") == null ||
                    ResourcePath(stem + ".png") == null || ResourcePath(stem + "_s.png") == null) return false;
                // Some complete variants share the model bundle of another class.
                string line;
                using (var reader = System.IO.File.OpenText(model)) line = reader.ReadLine();
                if (String.IsNullOrEmpty(line) || line.IndexOf('{') < 0) return false;
                var alias = System.Text.RegularExpressions.Regex.Match(line, "\"equivalentModelPath\"\\s*:\\s*\"([^\"]+)\"");
                if (alias.Success)
                {
                    string path = alias.Groups[1].Value.TrimEnd('/');
                    if (!path.StartsWith("unit/sea/", StringComparison.OrdinalIgnoreCase)) return false;
                    string other = path.Substring("unit/sea/".Length);
                    if (!ValidID(other)) return false;
                    stem = path + "/" + other;
                }
                string bundle = ResourcePath(stem);
                if (bundle == null) return false;
                using (var stream = System.IO.File.OpenRead(bundle))
                {
                    var header = new byte[8];
                    if (stream.Read(header, 0, header.Length) != header.Length) return false;
                    string magic = System.Text.Encoding.ASCII.GetString(header);
                    return magic == "UnityFS\0" || magic == "UnityRaw" || magic == "UnityWeb";
                }
            }
            catch (System.IO.IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
            catch (ArgumentException) { return false; }
        }

        private static bool Usable(EngagementManager db, string id, UnitListData item)
        {
            UnitData hull;
            return item != null && item.isAvailable && item.unitID == id &&
                db.unitDataDictionary.TryGetValue(id, out hull) && hull != null && hull.unitType == UnitType.Sea &&
                !String.IsNullOrEmpty(hull.unitName) && Enum.IsDefined(typeof(global::Country), hull.nationIndex) &&
                ((global::Country)hull.nationIndex).ToString() == item.nation && ResourcesPresent(id);
        }

        private static void CaptureGlobal(EngagementManager __instance)
        {
            Registered.Clear();
            rosterOwner = null;
            nativeRoster = null;
            ownedLookup = null;
            Acquired.Clear();
            Catalogue.Clear();
            Order.Clear();
            foreach (var row in __instance.unitSeaDictionary)
            {
                UnitListData item = row.Value;
                if (!Usable(__instance, row.Key, item)) continue;
                Registered.Add(row.Key, new UnitListData {
                    unitID = row.Key, nation = item.nation, subType = item.subType, isAvailable = true,
                    available = item.available == null ? new List<int>() : new List<int>(item.available),
                    cost = 0, sunkYield = new int[5], notAtLocation = new List<string>(), resourceCost = new int[4]
                });
            }
        }

        private static void PrepareRoster(CampaignData __instance)
        {
            var db = EngagementManager.instance;
            rosterOwner = __instance;
            nativeRoster = db.unitSeaDictionary;
            ownedLookup = null;
            Acquired.Clear();
            Order.Clear();
            Catalogue.Clear();
            // Keep the campaign's own dates, costs and ordering when the ID already exists.
            foreach (var row in nativeRoster)
                if (!Catalogue.ContainsKey(row.Key) && Usable(db, row.Key, row.Value)) Catalogue.Add(row.Key, row.Value);
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string id in db.unitSeaOrderList)
                if (Catalogue.ContainsKey(id) && seen.Add(id)) Order.Add(id);
            foreach (string id in Catalogue.Keys) if (seen.Add(id)) Order.Add(id);
            foreach (var row in Registered)
            {
                // A few scenarios vary only the letter case of a global ID. Keep the native spelling.
                if (Catalogue.ContainsKey(row.Key) || nativeRoster.ContainsKey(row.Key) || !Usable(db, row.Key, row.Value)) continue;
                Catalogue.Add(row.Key, row.Value);
                Order.Add(row.Key);
                if (__instance.playerOwnedShipClasses != null && __instance.playerOwnedShipClasses.Contains(row.Key))
                    Remember(row.Key);
            }
        }

        private static bool Current(EngagementManager db)
        {
            return db != null && rosterOwner != null && rosterOwner == FleetTools.Campaign &&
                ReferenceEquals(nativeRoster, db.unitSeaDictionary);
        }

        private static bool Recruiting(EngagementManager db)
        {
            return Enabled && Current(db) && Order.Count != 0 && FreeDraft(CampaignInterface.instance);
        }

        private static void BeginCatalogue(UnitReference __instance)
        {
            bool extend = __instance.currentUnitType == UnitType.Sea && Recruiting(EngagementManager.instance);
            if (extendedFilters == extend) return;
            extendedFilters = extend;
            __instance.nationFilterIndex = 0;
            __instance.subtypeFilter.ClearOptions();
        }

        private static List<string> PlayerOrder(EngagementManager db)
        {
            return Recruiting(db) ? Order : db.unitSeaOrderList;
        }

        private static Dictionary<string, UnitListData> DraftRoster(EngagementManager db)
        {
            return Recruiting(db) ? Catalogue : db.unitSeaDictionary;
        }

        private static Dictionary<string, UnitListData> DisplayRoster(EngagementManager db)
        {
            return Recruiting(db) ? Catalogue : OwnedRoster(db);
        }

        // This check is substituted only at the port preview call site. The game's
        // IsShipPlayerNation and AI code always see the real campaign affiliation.
        private static bool PreviewNation(CampaignManager manager, string id)
        {
            var db = EngagementManager.instance;
            if (Recruiting(db) && Catalogue.ContainsKey(id)) return true;
            if (Current(db) && Acquired.Contains(id)) return rosterOwner.nations0.Contains(Catalogue[id].nation);
            return manager.IsShipPlayerNation(id);
        }

        private static void Remember(string id)
        {
            if (nativeRoster.ContainsKey(id) || !Acquired.Add(id)) return;
            if (ownedLookup == null) ownedLookup = new Dictionary<string, UnitListData>(nativeRoster);
            ownedLookup.Add(id, Catalogue[id]);
        }

        private static Dictionary<string, UnitListData> OwnedRoster(EngagementManager db)
        {
            return ownedLookup != null && Current(db) ? ownedLookup : db.unitSeaDictionary;
        }

        internal static bool TryLookupGlobalSea(string id, out UnitListData data)
        {
            data = null;
            if (String.IsNullOrEmpty(id)) return false;
            var db = EngagementManager.instance;
            var owned = db != null ? OwnedRoster(db) : null;
            if (owned != null && owned.TryGetValue(id, out data) && data != null && data.isAvailable) return true;
            if (Catalogue.TryGetValue(id, out data) && data != null && data.isAvailable) return true;
            if (Registered.TryGetValue(id, out data) && data != null && data.isAvailable) return true;
            data = null;
            return false;
        }

        private static bool AppendFromRoster(MobileMapObject draft, string id, string label, int ceiling, out ShipEdit added)
        {
            added = null;
            if (!Recruiting(EngagementManager.instance) || draft != CampaignInterface.instance.newTaskForce ||
                !FleetTools.IsPlayerSea(draft) || String.IsNullOrEmpty(id) || !Catalogue.ContainsKey(id)) return false;
            if (!FleetTools.AppendPortShip(draft, id, label, ceiling, out added)) return false;
            Remember(id);
            return true;
        }

        private static void DropUnused()
        {
            if (ownedLookup == null || !Current(EngagementManager.instance) || rosterOwner.playerOwnedShipClasses == null) return;
            foreach (string id in new List<string>(Acquired))
            {
                if (rosterOwner.playerOwnedShipClasses.Contains(id)) continue;
                Acquired.Remove(id);
                ownedLookup.Remove(id);
            }
            if (Acquired.Count == 0) ownedLookup = null;
        }

        // Change reads at specific player-facing call sites, never the field itself.
        private static IEnumerable<CodeInstruction> Redirect(IEnumerable<CodeInstruction> instructions, string getter,
            int expected, int orderReads = 0, bool preview = false)
        {
            var roster = AccessTools.Field(typeof(EngagementManager), "unitSeaDictionary");
            var order = AccessTools.Field(typeof(EngagementManager), "unitSeaOrderList");
            var nation = AccessTools.Method(typeof(CampaignManager), "IsShipPlayerNation", new[] { typeof(string) });
            int countries = 0;
            foreach (var op in instructions)
            {
                string replacement = null;
                if (op.opcode == OpCodes.Ldfld && Equals(op.operand, roster)) { replacement = getter; expected--; }
                else if (op.opcode == OpCodes.Ldfld && Equals(op.operand, order)) { replacement = "PlayerOrder"; orderReads--; }
                else if (preview && op.opcode == OpCodes.Callvirt && Equals(op.operand, nation))
                { replacement = "PreviewNation"; countries++; }
                if (replacement != null)
                {
                    op.opcode = OpCodes.Call;
                    op.operand = AccessTools.Method(typeof(PortShips), replacement);
                }
                yield return op;
            }
            if (expected != 0 || orderReads != 0 || countries != (preview ? 1 : 0))
                throw new InvalidOperationException("Unexpected port catalogue access layout");
        }

        private static IEnumerable<CodeInstruction> PatchCatalogue(IEnumerable<CodeInstruction> instructions)
        { return Redirect(instructions, "DraftRoster", 1, 6); }
        private static IEnumerable<CodeInstruction> PatchAppend(IEnumerable<CodeInstruction> instructions)
        { return Redirect(instructions, "DraftRoster", 1); }
        private static IEnumerable<CodeInstruction> PatchOwned(IEnumerable<CodeInstruction> instructions)
        { return Redirect(instructions, "OwnedRoster", 1); }
        private static IEnumerable<CodeInstruction> PatchNationLookup(IEnumerable<CodeInstruction> instructions)
        { return Redirect(instructions, "OwnedRoster", 2); }


        internal static void DrawPortActions()
        {
            if (!Enabled) return;
            var ui = CampaignInterface.instance;
            if (ui == null || !ui.gameObject.activeInHierarchy || OwnedPort(ui.currentMapObject) == null) return;
            if (ui.dataPanelText != null && ui.dataPanelText.transform.parent.gameObject.activeInHierarchy)
            {
                if (GUILayout.Button(TrainerLocale.F("campaign.port_new_tf", ui.currentMapObject.GetComponent<MapLocation>().locationName)))
                    ui.OpenCreateTaskForce();
                return;
            }
        }

        private static MapLocation OwnedPort(GameObjectAnimator marker)
        {
            if (marker == null || marker.type != 3) return null;
            MapLocation location = marker.GetComponent<MapLocation>();
            var manager = CampaignManager.instance;
            if (location == null || location.currentFaction != (int)Faction.Player || location.isCanal ||
                String.IsNullOrEmpty(location.locationID) || location.portLevel < 0 ||
                manager == null || manager.landMapLocations == null || !manager.landMapLocations.Contains(location)) return null;
            return location;
        }


        private static bool IsDraft(CampaignInterface ui)
        {
            return ui != null && ui.gameObject.activeInHierarchy && ui.mobileMapSeaToolbars != null &&
                ui.mobileMapSeaToolbars.Length > 0 && ui.mobileMapSeaToolbars[0] != null &&
                ui.mobileMapSeaToolbars[0].activeInHierarchy && FleetTools.IsPlayerSea(ui.newTaskForce) &&
                ui.IsCreatingNewMobileGroup() && OwnedPort(ui.currentMapObject) != null;
        }

        private static bool FreeDraft(CampaignInterface ui) { return Enabled && IsDraft(ui); }

        private static void ShowPortButton(CampaignInterface __instance, GameObjectAnimator __0)
        {
            if (Enabled && OwnedPort(__0) != null) __instance.createMobileButtons[0].SetActive(true);
        }

        private static void AfterSelection(CampaignInterface __instance, GameObjectAnimator __0)
        {
            if (Enabled && __instance.currentMapObject == __0 && OwnedPort(__0) != null)
                __instance.createMobileButtons[0].SetActive(true);
        }

        private static void RefreshAfterOpeningPort()
        {
            RefreshPortCatalogue(true);
        }

        private static void RefreshWhenShown(bool __0)
        {
            if (__0) RefreshPortCatalogue(false);
        }

        private static void RefreshWhenToggled()
        {
            CombatInterface battle = CombatInterface.instance;
            if (battle != null && battle.tabs != null && battle.tabs.Length > 4 &&
                battle.tabs[4] != null && battle.tabs[4].activeSelf) RefreshPortCatalogue(false);
        }

        private static void RefreshPortCatalogue(bool resetFilters)
        {
            if (!FreeDraft(CampaignInterface.instance)) return;
            UnitReference browser = UnitReference.instance;
            if (browser == null || browser.currentUnitType != UnitType.Sea) return;
            if (resetFilters)
            {
                // Invoke the vanilla wraparound so the nation flag and the filter state both return to All.
                browser.nationFilterIndex = browser.countriesPresent.Count;
                SetDropdownValue(browser.subtypeFilter, 0);
                browser.SetNationFilter();
            }
            else browser.PopulateUnitReferencePulldowns();

            if (browser.seaPrefabsFiltered.Count == 0) return;
            string selected = browser.currentPrefab;
            if (!browser.seaPrefabsFiltered.Contains(selected)) selected = browser.seaPrefabsFiltered[0];
            if (browser.currentPrefab != selected) browser.DisplayUnitReference(selected, UnitType.Sea);
            if (browser.unitData != null) browser.SetNamesInClassList(browser.namesInClassDropdown.value);
            ShowUnitCost(browser, UnitType.Sea);
        }

        private static void IncludeDefinedShips(ref List<string> __0, Dictionary<string, UnitListData> __1)
        {
            if (!FreeDraft(CampaignInterface.instance) || __1 != Catalogue) return;
            __0 = PrioritizeUpcoming(__0, __1, CampaignInterface.instance.dateTime);
        }

        internal static List<string> PrioritizeUpcoming(List<string> prefabs, Dictionary<string, UnitListData> catalogue, DateTime date)
        {
            var ordered = new List<string>(prefabs.Count);
            var active = new List<string>(prefabs.Count);
            foreach (string prefab in prefabs)
            {
                if (UpcomingDate(catalogue, prefab, date).HasValue) ordered.Add(prefab);
                else active.Add(prefab);
            }
            ordered.AddRange(active);
            return ordered;
        }

        internal static DateTime? UpcomingDate(Dictionary<string, UnitListData> catalogue, string prefab, DateTime date)
        {
            UnitListData item;
            if (String.IsNullOrEmpty(prefab) || !catalogue.TryGetValue(prefab, out item) || item == null || item.available == null || item.available.Count < 3) return null;
            int day = item.available[0], month = item.available[1], year = item.available[2];
            if (year < 1 || year > 9999 || month < 1 || month > 12 || day < 1 || day > DateTime.DaysInMonth(year, month)) return null;
            var service = new DateTime(year, month, day);
            return date.Date < service ? service : (DateTime?)null;
        }

        private static void LabelUpcomingShips(UnitReference __instance, Dictionary<string, UnitListData> __1, Dropdown __2)
        {
            if (!FreeDraft(CampaignInterface.instance) || __1 != Catalogue) return;
            List<string> prefabs = __instance.seaPrefabsFiltered;
            for (int i = 0; i < Math.Min(prefabs.Count, __2.options.Count); i++)
            {
                DateTime? date = UpcomingDate(__1, prefabs[i], CampaignInterface.instance.dateTime);
                if (date.HasValue) __2.options[i].text = TrainerLocale.T("campaign.port_upcoming_tag") + __2.options[i].text;
            }
            int selected = prefabs.IndexOf(__instance.currentPrefab);
            SetDropdownValue(__2, selected < 0 ? 0 : selected);
        }

        private static void SetDropdownValue(Dropdown list, int index)
        {
            if (list.options.Count == 0) return;
            // Unity 5.6's Dropdown.value fires onValueChanged even when set by code.
            DropdownValue.SetValue(list, Mathf.Clamp(index, 0, list.options.Count - 1));
            list.RefreshShownValue();
        }

        private static bool ShowAllShipNames(UnitReference __instance, int __0)
        {
            UnitData data = __instance.unitData;
            if (!FreeDraft(CampaignInterface.instance) || data == null || data.unitType != UnitType.Sea) return true;
            Dropdown names = __instance.namesInClassDropdown;
            names.gameObject.SetActive(true);
            names.ClearOptions();
            bool named = data.namesInClass != null && data.instancesInClass != null &&
                data.namesInClass.Count > 0 && data.namesInClass.Count == data.instancesInClass.Count;
            names.AddOptions(named ? data.namesInClass : new List<string> { FleetTools.DisplayName(__instance.currentPrefab) });
            names.interactable = names.options.Count > 1;
            SetDropdownValue(names, __0);
            return false;
        }

        private static void ShowUnitCost(UnitReference __instance, UnitType __1)
        {
            if (__1 != UnitType.Sea || !FreeDraft(CampaignInterface.instance)) return;
            DateTime? date = UpcomingDate(DisplayRoster(EngagementManager.instance), __instance.currentPrefab, CampaignInterface.instance.dateTime);
            __instance.costText.text = date.HasValue
                ? TrainerLocale.F("campaign.port_upcoming_cost", date.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))
                : TrainerLocale.T("campaign.port_free_cost");
            int selected = __instance.seaPrefabsFiltered.IndexOf(__instance.currentPrefab);
            if (selected >= 0) SetDropdownValue(__instance.unitTypes[0], selected);
        }

        private static string DisplayAvailability(UnitReference reference, string prefab)
        {
            return FreeDraft(CampaignInterface.instance) ? String.Empty : reference.IsShipClassAvailable(prefab);
        }

        private static IEnumerable<CodeInstruction> PatchAvailabilityLabel(IEnumerable<CodeInstruction> instructions)
        {
            int count = 0;
            foreach (CodeInstruction instruction in Redirect(instructions, "DisplayRoster", 2, 0, true))
            {
                if (instruction.opcode == OpCodes.Call && Equals(instruction.operand, IsShipClassAvailable))
                {
                    instruction.operand = AccessTools.Method(typeof(PortShips), "DisplayAvailability");
                    count++;
                }
                yield return instruction;
            }
            if (count != 1) throw new InvalidOperationException("Native port availability label layout changed.");
        }

        private static bool AddShip(CampaignInterface __instance)
        {
            if (!FreeDraft(__instance)) return true;
            UnitReference browser = UnitReference.instance;
            if (browser == null || browser.unitData == null || browser.unitData.unitType != UnitType.Sea || String.IsNullOrEmpty(browser.currentPrefab)) return true;
            try
            {
                MobileMapObject draft = __instance.newTaskForce;
                int ceiling = FleetTools.Campaign.maxShipsInTaskForce;
                // Capacity follows both campaign rules and the native roster's available rows.
                if (draft.unitPrefabs.Count >= Math.Min(ceiling, __instance.shipRosters.Count)) return false;
                List<string> names = browser.unitData.namesInClass;
                int index = browser.namesInClassDropdown.value;
                string label = names != null && browser.unitData.instancesInClass != null &&
                    names.Count == browser.unitData.instancesInClass.Count && index >= 0 && index < names.Count ? names[index] : null;
                ShipEdit added;
                if (!AppendFromRoster(draft, browser.currentPrefab, label, ceiling, out added)) return false;
                Pending.Add(added);
                FleetTools.Refresh(draft);
                __instance.UpdateMobileForceDisplay(draft, false, true);
                __instance.SetUpFormationPreview();
                SetPurchaseCost.Invoke(__instance, null);
            }
            catch (Exception error) { TrainerPlugin.Report(error); }
            return false;
        }

        private static bool AllowConfirmation(CampaignInterface __instance, ref bool __result)
        {
            if (!FreeDraft(__instance)) return true;
            __result = true;
            return false;
        }

        private static void ShowDraftCost(CampaignInterface __instance)
        {
            if (FreeDraft(__instance)) __instance.purchaseCostText.text = "0";
        }

        private static void BeforeConfirmation(CampaignInterface __instance, out ConfirmState __state)
        {
            __state = null;
            if (!IsDraft(__instance) || __instance.newTaskForce.unitPrefabs.Count == 0) return;
            __state = new ConfirmState { Draft = __instance.newTaskForce, Cost = __instance.currentCommandCost, Waived = Enabled, Ships = Pending.ToArray() };
            if (__state.Waived) __instance.currentCommandCost = 0;
        }

        private static void AfterConfirmation(CampaignInterface __instance, ConfirmState __state)
        {
            if (__state == null) return;
            if (__state.Draft.unitPrefabs.Count != 0)
            {
                if (__state.Waived) __instance.currentCommandCost = __state.Cost;
                return;
            }
            foreach (ShipEdit ship in __state.Ships) FleetTools.RegisterPortShip(ship);
            Pending.Clear();
        }

        private static void ResetDraft(CampaignInterface __instance, MobileMapObject __0)
        {
            if (__0 == __instance.newTaskForce) RefundDraft();
        }

        private static void RefundDraft() { Pending.Clear(); DropUnused(); }

        private static int CostForRemoval(UnitListData listing, CampaignInterface ui, int index)
        {
            MobileMapObject draft = ui.newTaskForce;
            string prefab = draft.unitPrefabs[index];
            int instance = draft.unitInstances[index];
            int pending = Pending.FindIndex(delegate(ShipEdit ship) { return ship.prefab == prefab && ship.instance == instance; });
            if (pending < 0) return listing.cost;
            Pending.RemoveAt(pending);
            return 0;
        }

        internal static bool TryResolveRefundSite(MethodBase method, out int costIndex, out int localIndex)
        {
            costIndex = -1;
            localIndex = -1;
            if (method == null) return false;
            try
            {
                var code = PatchProcessor.GetOriginalInstructions(method, null);
                CodeInstruction matchedLoad;
                return TryResolveRefundSite(code, method, out costIndex, out localIndex, out matchedLoad);
            }
            catch
            {
                return false;
            }
        }

        internal static bool TryResolveRefundSite(
            IList<CodeInstruction> code,
            MethodBase original,
            out int costIndex,
            out int localIndex,
            out CodeInstruction matchedLoad)
        {
            costIndex = -1;
            localIndex = -1;
            matchedLoad = null;
            if (code == null || original == null) return false;

            MethodBody body;
            try { body = original.GetMethodBody(); }
            catch { return false; }
            if (body == null || body.LocalVariables == null) return false;

            FieldInfo cost = AccessTools.Field(typeof(UnitListData), "cost");
            FieldInfo newTaskForce = AccessTools.Field(typeof(CampaignInterface), "newTaskForce");
            FieldInfo unitPrefabs = AccessTools.Field(typeof(MobileMapObject), "unitPrefabs");
            MethodInfo listGetItem = AccessTools.PropertyGetter(typeof(List<string>), "Item");
            MethodInfo dictGetItem = AccessTools.PropertyGetter(typeof(Dictionary<string, UnitListData>), "Item");
            if (cost == null || newTaskForce == null || unitPrefabs == null || listGetItem == null || dictGetItem == null)
                return false;

            int count = 0;
            for (int i = 0; i < code.Count; i++)
            {
                if (code[i].opcode == OpCodes.Ldfld && Equals(code[i].operand, cost))
                {
                    count++;
                    costIndex = i;
                }
            }
            if (count != 1 || costIndex < 6) return false;

            int argIndex;
            if (!GameCapabilities.TryGetArgIndex(code[costIndex - 6], out argIndex) || argIndex != 0) return false;
            if (!code[costIndex - 5].LoadsField(newTaskForce)) return false;
            if (!code[costIndex - 4].LoadsField(unitPrefabs)) return false;
            if (!GameCapabilities.IsLocalLoad(code[costIndex - 3], out localIndex)) return false;
            if (!code[costIndex - 2].Calls(listGetItem)) return false;
            if (!code[costIndex - 1].Calls(dictGetItem)) return false;
            if (localIndex < 0 || localIndex >= body.LocalVariables.Count ||
                body.LocalVariables[localIndex].LocalType != typeof(int))
                return false;

            matchedLoad = code[costIndex - 3];
            return true;
        }

        private static IEnumerable<CodeInstruction> PatchRefundCost(IEnumerable<CodeInstruction> instructions, MethodBase original)
        {
            var code = new List<CodeInstruction>(Redirect(instructions, "OwnedRoster", 1));
            int costIndex;
            int localIndex;
            CodeInstruction matchedLoad;
            if (!TryResolveRefundSite(code, original, out costIndex, out localIndex, out matchedLoad))
                throw new InvalidOperationException("Native port refund layout changed.");

            CodeInstruction costInstruction = code[costIndex];
            var load = new CodeInstruction(OpCodes.Ldarg_0);
            load.labels.AddRange(costInstruction.labels);
            load.blocks.AddRange(costInstruction.blocks);

            var output = new List<CodeInstruction>(code.Count + 2);
            for (int i = 0; i < code.Count; i++)
            {
                if (i == costIndex)
                {
                    output.Add(load);
                    output.Add(GameCapabilities.CloneLocalLoad(matchedLoad));
                    output.Add(new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(PortShips), "CostForRemoval")));
                }
                else
                {
                    output.Add(code[i]);
                }
            }
            return output;
        }
    }
}
