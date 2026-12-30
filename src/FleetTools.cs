// Copyright (C) 2026 TsukimiYM | GPL-3.0-only with Host Application Linking Exception (see LICENSE and LICENSE-EXCEPTION.md)
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEngine;
using WorldMapStrategyKit;

namespace WotsTrainer109A
{
    [Serializable]
    internal sealed class ShipEdit
    {
        public string prefab;
        public int instance;
        public string displayName;
        public string paintPrefab = String.Empty;
        public int paintIndex = 0;
        public List<string> aircraftTypes;
        public List<int> aircraftCapacity;
    }

    internal sealed class SaveExtras
    {
        public List<ShipEdit> wotsTrainer109AShips = new List<ShipEdit>();
    }

    [Serializable]
    internal sealed class ModelLine
    {
        public string equivalentModelPath = String.Empty;
        public string[] materialName = new string[0];
    }

    internal static class FleetTools
    {
        internal const string InstancePrefix = "wots109a:";
        private static CampaignData campaign;
        private static SaveExtras extras = new SaveExtras();
        private static readonly Dictionary<string, ModelLine[]> Models = new Dictionary<string, ModelLine[]>();

        internal static CampaignData Campaign
        {
            get { return CampaignManager.instance == null ? null : CampaignManager.instance.campaignData; }
        }

        internal static bool IsPlayerSea(MobileMapObject fleet)
        {
            return fleet != null && fleet.currentFaction == (int)Faction.Player && fleet.type == 0;
        }

        internal static MobileMapObject SelectedFleet()
        {
            if (CampaignInterface.instance == null || CampaignManager.instance == null) return null;
            GameObjectAnimator selection = CampaignInterface.instance.currentMapObject;
            if (selection == null || !CampaignManager.instance.playerMobile.Contains(selection)) return null;
            return IsPlayerSea(selection.mobileMapObject) ? selection.mobileMapObject : null;
        }

        private static SaveExtras Extras()
        {
            CampaignData active = Campaign;
            if (active != campaign)
            {
                campaign = active;
                extras = new SaveExtras();
                Models.Clear();
            }
            return extras;
        }

        internal static ShipEdit Find(string prefab, int instance)
        {
            if (instance < 0) return null;
            foreach (ShipEdit ship in Extras().wotsTrainer109AShips)
                if (ship.prefab == prefab && ship.instance == instance) return ship;
            return null;
        }

        internal static ShipEdit Find(MobileMapObject fleet, int slot)
        {
            if (!IsPlayerSea(fleet) || slot < 0 || slot >= fleet.unitPrefabs.Count || slot >= fleet.unitInstances.Count) return null;
            return Find(fleet.unitPrefabs[slot], fleet.unitInstances[slot]);
        }

        internal static ShipEdit GetOrRegister(MobileMapObject fleet, int slot)
        {
            ShipEdit edit = Find(fleet, slot);
            if (edit != null) return edit;
            edit = new ShipEdit { prefab = fleet.unitPrefabs[slot], instance = fleet.unitInstances[slot] };
            Extras().wotsTrainer109AShips.Add(edit);
            return edit;
        }

        internal static UnitData Data(string prefab)
        {
            UnitData data;
            return EngagementManager.instance != null && EngagementManager.instance.unitDataDictionary.TryGetValue(prefab, out data)
                ? data : null;
        }

        internal static string DisplayName(string prefab)
        {
            UnitData data = Data(prefab);
            return data != null && !String.IsNullOrEmpty(data.unitName) ? data.unitName : prefab;
        }

        private static int ReserveInstance(string prefab, UnitData data)
        {
            int highest = Math.Max(data.namesInClass.Count, data.instancesInClass.Count) - 1;
            CampaignData save = Campaign;
            highest = HighestFor(prefab, highest, save.playerOwnedShipClasses, save.playerOwnedShipInstances);
            highest = HighestFor(prefab, highest, save.enemyOwnedShipClasses, save.enemyOwnedShipInstances);
            highest = HighestFor(prefab, highest, save.unavailableShipClasses, save.unavailableShipInstances);
            highest = HighestFor(prefab, highest, save.sunkShipClasses, save.sunkShipInstances);
            foreach (GameObjectAnimator marker in CampaignManager.instance.playerMobile)
                if (marker != null && IsPlayerSea(marker.mobileMapObject))
                    highest = HighestFor(prefab, highest, marker.mobileMapObject.unitPrefabs, marker.mobileMapObject.unitInstances);
            foreach (ShipEdit ship in Extras().wotsTrainer109AShips)
                if (ship.prefab == prefab) highest = Math.Max(highest, ship.instance);
            return checked(highest + 1);
        }

        private static int HighestFor(string prefab, int highest, List<string> names, List<int> instances)
        {
            for (int i = 0; i < Math.Min(names.Count, instances.Count); i++)
                if (names[i] == prefab) highest = Math.Max(highest, instances[i]);
            return highest;
        }

        internal static bool AppendPortShip(MobileMapObject fleet, string prefab, string displayName, int capacity, out ShipEdit entry)
        {
            entry = null;
            if (!IsPlayerSea(fleet) || !EngagementManager.instance.unitSeaDictionary.ContainsKey(prefab)) return false;
            CampaignData save = Campaign;
            UnitData hull = Data(prefab);
            if (hull == null || hull.unitType != UnitType.Sea) return false;
            int count = fleet.unitPrefabs.Count;
            if (count >= capacity) return false;
            if (fleet.unitInstances.Count != count || fleet.unitDisplayNames.Count != count || fleet.cellVariables.Count != count ||
                fleet.ammunitionRemaining.Count != count || fleet.aircraftCooldown.Count != count || fleet.cargo.Count != count ||
                fleet.bombardments.Count != count || fleet.paint.Count != count || fleet.speedModifier.Count != count || fleet.currentAircraft.Count != count ||
                save.playerOwnedShipClasses.Count != save.playerOwnedShipInstances.Count || save.playerOwnedShipInstances.Count != save.playerOwnedRepairDays.Count)
                throw new InvalidOperationException("舰队或所有权记录的长度不一致，无法安全添加。");

            int instance = ReserveInstance(prefab, hull);
            string name = (displayName ?? String.Empty).Trim();
            if (name.Length == 0) name = DisplayName(prefab) + " " + (instance + 1).ToString(CultureInfo.InvariantCulture);
            entry = new ShipEdit { prefab = prefab, instance = instance, displayName = name };
            string aircraft = hull.aircraftTotal.Count == 0 ? String.Empty : CampaignManager.instance.SetIntListToString(hull.aircraftTotal);

            fleet.unitPrefabs.Add(prefab);
            fleet.unitInstances.Add(instance);
            fleet.unitDisplayNames.Add(name);
            fleet.cellVariables.Add(String.Empty);
            fleet.ammunitionRemaining.Add(String.Empty);
            fleet.aircraftCooldown.Add(String.Empty);
            fleet.cargo.Add("0|0|0|0");
            fleet.bombardments.Add(0);
            fleet.paint.Add(0);
            fleet.speedModifier.Add(1f);
            fleet.currentAircraft.Add(aircraft);
            CampaignManager.instance.ModifyShipInLists(true, prefab, instance, 0, save.playerOwnedShipClasses, save.playerOwnedShipInstances, save.playerOwnedRepairDays);
            return true;
        }

        internal static void RegisterPortShip(ShipEdit entry)
        {
            if (Find(entry.prefab, entry.instance) == null) Extras().wotsTrainer109AShips.Add(entry);
        }

        internal static void Refresh(MobileMapObject fleet)
        {
            CampaignManager.instance.GetMobileMapObjectSpeed(fleet);
            if (SelectedFleet() == fleet) CampaignInterface.instance.UpdateMobileForceDisplay(fleet, false, true);
        }

        internal static ModelLine[] Model(string prefab)
        {
            ModelLine[] model;
            if (Models.TryGetValue(prefab, out model)) return model;
            var lines = new List<ModelLine>();
            string[] source = AssetLoader.instance.ImportText("unit/sea/" + prefab + "/" + prefab + "_model.txt", false);
            if (source != null)
                foreach (string line in source)
                {
                    ModelLine modelLine = null;
                    if (!String.IsNullOrEmpty(line) && line.TrimStart().StartsWith("{", StringComparison.Ordinal))
                        try { modelLine = JsonUtility.FromJson<ModelLine>(line); }
                        catch (ArgumentException) { }
                    lines.Add(modelLine);
                }
            model = lines.ToArray();
            Models[prefab] = model;
            return model;
        }

        internal static string SavePostfixText(string json)
        {
            return ShipSave.Append(json, Extras().wotsTrainer109AShips);
        }

        internal static void LoadExtras(string path)
        {
            campaign = Campaign;
            extras = new SaveExtras();
            Models.Clear();
            if (String.IsNullOrEmpty(path)) return;
            using (var reader = File.OpenText(path))
                extras.wotsTrainer109AShips = ShipSave.Read(reader.ReadLine());
            foreach (ShipEdit ship in extras.wotsTrainer109AShips) AircraftRegistry.Supply(ship.aircraftTypes);
        }

        internal static string MakeToken(int instance)
        {
            return InstancePrefix + instance.ToString(CultureInfo.InvariantCulture);
        }

        internal static int InstanceFromToken(string token)
        {
            int instance;
            return token != null && token.StartsWith(InstancePrefix, StringComparison.Ordinal) &&
                Int32.TryParse(token.Substring(InstancePrefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out instance) ? instance : -1;
        }
    }
}
