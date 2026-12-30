// Copyright (C) 2026 TsukimiYM | GPL-3.0-only with Host Application Linking Exception (see LICENSE and LICENSE-EXCEPTION.md)
using System;
using System.Collections.Generic;
using System.IO;
using HarmonyLib;
using UnityEngine;

namespace WotsTrainer109A
{
    // Global registrations are captured before the campaign rebuilds its dictionary and order lists.
    internal static class AircraftRegistry
    {
        [Serializable]
        private sealed class Header { public string equivalentModelPath = null; }
        [Serializable]
        private sealed class PayloadRecord
        {
            public string weaponTypeString = null;
            public List<string> ammunitionPrefabString = null;
        }
        private static readonly Dictionary<string, UnitListData> catalogue = new Dictionary<string, UnitListData>(StringComparer.Ordinal);
        private static readonly Dictionary<string, UnitListData> supplied = new Dictionary<string, UnitListData>(StringComparer.Ordinal);
        private static Dictionary<string, UnitListData> destination;

        internal static void Install(Harmony h)
        {
            var method = AccessTools.Method(typeof(EngagementManager), "BuildUnitDictionaries", Type.EmptyTypes);
            h.Patch(method, postfix: new HarmonyMethod(typeof(AircraftRegistry), "AfterBuild"));
            h.Patch(AccessTools.Method(typeof(CampaignManager), "LoadCampaign", new[] { typeof(string) }),
                prefix: new HarmonyMethod(typeof(AircraftRegistry), "BeforeLoad"),
                postfix: new HarmonyMethod(typeof(AircraftRegistry), "AfterLoad"));
        }

        private static bool Identifier(string value)
        {
            return !String.IsNullOrEmpty(value) && value != "." && value != ".." && value.IndexOfAny(new[] { '/', '\\', ':' }) < 0;
        }

        private static string Resolve(string name)
        {
            var loader = AssetLoader.instance;
            if (loader == null || loader.fullPathLocations == null) return null;
            foreach (string root in loader.fullPathLocations)
            {
                if (String.IsNullOrEmpty(root)) continue;
                var file = new FileInfo(Path.Combine(root, name));
                if (file.Exists) return file.Length == 0 ? null : file.FullName;
            }
            return null;
        }

        private static bool VerifyBundle(string file)
        {
            if (file == null) return false;
            using (var reader = new BinaryReader(File.OpenRead(file)))
            {
                string kind = System.Text.Encoding.ASCII.GetString(reader.ReadBytes(8));
                if (kind != "UnityFS\0") return (kind == "UnityRaw" || kind == "UnityWeb") && reader.BaseStream.Length > 32;
                reader.ReadUInt32();
                for (int n = 0; n < 2; n++)
                {
                    int count = 0;
                    while (reader.ReadByte() != 0) if (++count > 127) return false;
                }
                ulong declared = 0;
                for (int n = 0; n < 8; ++n) declared = (declared << 8) + reader.ReadByte();
                return declared == (ulong)reader.BaseStream.Length && reader.BaseStream.Length > reader.BaseStream.Position + 12;
            }
        }

        private static bool FilesPresent(string id, UnitListData row)
        {
            string dir = "unit/air/" + id + "/", stem = dir + id;
            string model = Resolve(stem + "_model.txt");
            string dataFile = Resolve(stem + "_data.txt");
            if (model == null || dataFile == null || Resolve(stem + "_r.png") == null) return false;
            int names = row.payloadDisplayNames.Count, indexes = row.payloadIndexes.Count;
            if (indexes != names)
            {
                // Campaign launch treats the last display option as unarmed, without reading its index.
                // Support only the observed sequential layouts; ignore unused trailing indices.
                if (names < 2 || indexes < names - 1 || indexes > names + 2 || row.endurance.Count < names) return false;
                using (var data = File.OpenText(dataFile))
                {
                    data.ReadLine(); // Unit header, followed by one record per payload.
                    for (int i = 0; i < names; i++)
                    {
                        if (String.IsNullOrEmpty(row.payloadDisplayNames[i]) || !(row.endurance[i] > 0f) || Single.IsInfinity(row.endurance[i])) return false;
                        if (i == names - 1) break;
                        if (row.payloadIndexes[i] != i.ToString(System.Globalization.CultureInfo.InvariantCulture)) return false;
                        string line = data.ReadLine();
                        if (String.IsNullOrEmpty(line)) return false;
                        var payload = new PayloadRecord();
                        JsonUtility.FromJsonOverwrite(line, payload);
                        if (String.IsNullOrEmpty(payload.weaponTypeString) || payload.ammunitionPrefabString == null || payload.ammunitionPrefabString.Count == 0) return false;
                    }
                }
            }
            using (var reader = File.OpenText(model))
            {
                string first = reader.ReadLine();
                if (String.IsNullOrEmpty(first) || String.IsNullOrEmpty(reader.ReadLine())) return false;
                var header = JsonUtility.FromJson<Header>(first);
                if (header == null) return false;
                if (!String.IsNullOrEmpty(header.equivalentModelPath))
                {
                    string[] parts = header.equivalentModelPath.Split('/');
                    if (parts.Length != 4 || parts[0] != "unit" || parts[1] != "air" || !Identifier(parts[2]) || parts[3].Length != 0) return false;
                    stem = header.equivalentModelPath + parts[2];
                }
            }
            return VerifyBundle(Resolve(stem));
        }

        private static void AfterBuild(EngagementManager __instance)
        {
            ReleaseLookups();
            catalogue.Clear();
            if (__instance.unitDataDictionary == null || __instance.unitAirDictionary == null) return;
            foreach (var item in __instance.unitAirDictionary)
            {
                UnitData data;
                var row = item.Value;
                if (row == null || !row.isAvailable || !Identifier(item.Key) || item.Key != row.unitID ||
                    !__instance.unitDataDictionary.TryGetValue(item.Key, out data) || data == null || data.unitType != UnitType.Air ||
                    row.payloadDisplayNames == null || row.payloadDisplayNames.Count == 0 || row.payloadIndexes == null ||
                    row.endurance == null || row.endurance.Count == 0) continue;
                try { if (FilesPresent(item.Key, row)) catalogue.Add(item.Key, row); }
                catch (Exception ex) { TrainerPlugin.ReportWarning("Ignoring incomplete air unit " + item.Key + ": " + ex.Message); }
            }
        }


        [Serializable]
        private sealed class SavedFlight
        {
            public int type = -1;
            public List<string> unitPrefabs = null;
        }

        // Vanilla can query endurance while constructing fleets, before any load postfix.
        private static void BeforeLoad(CampaignManager __instance, string __0)
        {
            ReleaseLookups();
            var campaign = __instance.campaignData;
            if (String.IsNullOrEmpty(__0) || campaign == null || catalogue.Count == 0) return;
            SupplyFlights(campaign.playerMobileObjectSaveData, true);
            SupplyFlights(campaign.playerAirScoutData, false);
        }

        private static void SupplyFlights(List<string> rows, bool requireAirType)
        {
            if (rows == null) return;
            foreach (string row in rows)
            {
                if (String.IsNullOrEmpty(row)) continue;
                try
                {
                    var flight = new SavedFlight();
                    JsonUtility.FromJsonOverwrite(row, flight);
                    if (!requireAirType || flight.type == 1) Supply(flight.unitPrefabs);
                }
                catch (Exception error) { TrainerPlugin.ReportWarning("Could not read saved flight aircraft: " + error.Message); }
            }
        }

        private static void AfterLoad(CampaignManager __instance, string __0)
        {
            // The game also normalizes the type on the live object during loading.
            if (String.IsNullOrEmpty(__0) || __instance.playerMobile == null) return;
            foreach (var marker in __instance.playerMobile)
            {
                if (marker == null) continue;
                var flight = marker.mobileMapObject;
                if (flight != null && flight.type == 1) Supply(flight.unitPrefabs);
            }
        }

        internal static bool Has(string id) { return id != null && catalogue.ContainsKey(id); }

        internal static List<TrainerPanel.Choice> Choices()
        {
            var options = new List<TrainerPanel.Choice>();
            var db = EngagementManager.instance;
            if (db == null || db.unitAirDictionary == null || db.unitDataDictionary == null) return options;
            foreach (string id in catalogue.Keys)
            {
                UnitData plane;
                if (!db.unitDataDictionary.TryGetValue(id, out plane) || plane == null) continue;
                options.Add(new TrainerPanel.Choice(id, TrainerCatalog.AircraftTitle(FleetTools.DisplayName(id)),
                    "[" + id + "]", plane.unitDesignation + " " + plane.unitSubtypeString));
            }
            options.Sort(delegate(TrainerPanel.Choice a, TrainerPanel.Choice b) {
                int cmp = StringComparer.CurrentCulture.Compare(a.Label, b.Label);
                return cmp != 0 ? cmp : StringComparer.Ordinal.Compare(a.Value, b.Value);
            });
            return options;
        }

        internal static void ReleaseLookups()
        {
            if (destination != null) foreach (var item in supplied)
            {
                UnitListData now;
                if (destination.TryGetValue(item.Key, out now) && ReferenceEquals(now, item.Value)) destination.Remove(item.Key);
            }
            supplied.Clear();
            destination = null;
        }

        internal static void Supply(List<string> types)
        {
            var db = EngagementManager.instance;
            if (types == null || db == null || db.unitAirDictionary == null) return;
            if (!ReferenceEquals(destination, db.unitAirDictionary)) { ReleaseLookups(); destination = db.unitAirDictionary; }
            foreach (string type in types)
            {
                UnitListData source;
                if (type == null || destination.ContainsKey(type) || !catalogue.TryGetValue(type, out source)) continue;
                int[] cost = new int[4];
                if (source.resourceCost != null) Array.Copy(source.resourceCost, cost, Math.Min(source.resourceCost.Length, cost.Length));
                var copy = new UnitListData { unitID = source.unitID, subType = source.subType, nation = source.nation,
                    isAvailable = source.isAvailable, available = source.available, cost = source.cost, resourceCost = cost,
                    notAtLocation = source.notAtLocation, sunkYield = source.sunkYield, payloadDisplayNames = source.payloadDisplayNames,
                    payloadIndexes = source.payloadIndexes, endurance = source.endurance };
                destination.Add(type, copy);
                supplied[type] = copy;
            }
        }
    }
}
