using System;
using System.Collections.Generic;
using System.IO;
using HarmonyLib;
using UnityEngine;

namespace WotsExtendedTrainer
{
    internal static class AircraftRegistry
    {
        [Serializable]
        private sealed class ModelHeader { public string equivalentModelPath = null; }

        private static readonly Dictionary<string, UnitListData> registered = new Dictionary<string, UnitListData>(StringComparer.Ordinal);
        private static readonly Dictionary<string, UnitListData> inserted = new Dictionary<string, UnitListData>(StringComparer.Ordinal);
        private static Dictionary<string, UnitListData> owner;

        internal static void Install(Harmony harmony)
        {
            harmony.Patch(AccessTools.Method(typeof(EngagementManager), "BuildUnitDictionaries", Type.EmptyTypes),
                postfix: new HarmonyMethod(typeof(AircraftRegistry), "Capture"));
            harmony.Patch(AccessTools.Method(typeof(CampaignManager), "LoadCampaign", new[] { typeof(string) }),
                prefix: new HarmonyMethod(typeof(AircraftRegistry), "BeforeLoad"),
                postfix: new HarmonyMethod(typeof(AircraftRegistry), "AfterLoad"));
        }

        private static bool SafeId(string id)
        {
            return !String.IsNullOrEmpty(id) && id != "." && id != ".." && id.IndexOfAny(new[] { '/', '\\', ':' }) < 0;
        }

        private static string FileFor(string relative)
        {
            var loader = AssetLoader.instance;
            if (loader == null || loader.fullPathLocations == null) return null;
            foreach (string root in loader.fullPathLocations)
            {
                if (String.IsNullOrEmpty(root)) continue;
                string path = Path.Combine(root, relative);
                if (File.Exists(path)) return new FileInfo(path).Length > 0 ? path : null;
            }
            return null;
        }

        private static bool Terminated(BinaryReader reader)
        {
            for (int i = 0; i < 128; i++) if (reader.ReadByte() == 0) return true;
            return false;
        }

        private static bool HasBundle(string stem)
        {
            string file = FileFor(stem);
            if (file == null) return false;
            using (var r = new BinaryReader(File.OpenRead(file)))
            {
                string signature = System.Text.Encoding.ASCII.GetString(r.ReadBytes(8));
                if (signature == "UnityRaw" || signature == "UnityWeb") return r.BaseStream.Length > 32;
                if (signature != "UnityFS\0" || r.ReadBytes(4).Length != 4 || !Terminated(r) || !Terminated(r)) return false;
                long size = 0;
                for (int i = 0; i < 8; i++) size = (size << 8) | r.ReadByte();
                return size == r.BaseStream.Length && size > r.BaseStream.Position + 12;
            }
        }

        private static bool HasResources(string id)
        {
            string stem = "unit/air/" + id + "/" + id;
            string model = FileFor(stem + "_model.txt");
            if (model == null || FileFor(stem + "_data.txt") == null || FileFor(stem + "_r.png") == null) return false;
            ModelHeader header;
            using (var reader = File.OpenText(model))
            {
                string first = reader.ReadLine();
                if (String.IsNullOrEmpty(first) || String.IsNullOrEmpty(reader.ReadLine())) return false;
                header = JsonUtility.FromJson<ModelHeader>(first);
            }
            if (header == null) return false;
            string alias = header.equivalentModelPath;
            if (!String.IsNullOrEmpty(alias))
            {
                const string prefix = "unit/air/";
                if (!alias.StartsWith(prefix, StringComparison.Ordinal) || !alias.EndsWith("/", StringComparison.Ordinal)) return false;
                string target = alias.Substring(prefix.Length).TrimEnd('/');
                if (!SafeId(target) || alias != prefix + target + "/") return false;
                stem = alias + target;
            }
            return HasBundle(stem);
        }

        private static void Capture(EngagementManager __instance)
        {
            ReleaseLookups();
            registered.Clear();
            if (__instance.unitAirDictionary == null || __instance.unitDataDictionary == null) return;
            foreach (var pair in __instance.unitAirDictionary)
            {
                string id = pair.Key;
                UnitListData row = pair.Value;
                UnitData data;
                if (!SafeId(id) || row == null || !row.isAvailable || row.unitID != id ||
                    !__instance.unitDataDictionary.TryGetValue(id, out data) || data == null || data.unitType != UnitType.Air ||
                    row.payloadDisplayNames == null || row.payloadDisplayNames.Count == 0 ||
                    row.payloadIndexes == null || row.payloadIndexes.Count != row.payloadDisplayNames.Count ||
                    row.endurance == null || row.endurance.Count == 0) continue;
                try { if (HasResources(id)) registered.Add(id, row); }
                catch (Exception error) { TrainerPlugin.ReportWarning("Skipping aircraft " + id + ": " + error.Message); }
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
            if (String.IsNullOrEmpty(__0) || campaign == null || registered.Count == 0) return;
            SupplyFlights(campaign.playerMobileObjectSaveData);
        }

        private static void SupplyFlights(List<string> rows)
        {
            if (rows == null) return;
            foreach (string row in rows)
            {
                if (String.IsNullOrEmpty(row)) continue;
                try
                {
                    var flight = new SavedFlight();
                    JsonUtility.FromJsonOverwrite(row, flight);
                    if (flight.type == 1) Supply(flight.unitPrefabs);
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

        internal static bool Contains(string id) { return id != null && registered.ContainsKey(id); }

        internal static List<TrainerPanel.Choice> Choices()
        {
            var result = new List<TrainerPanel.Choice>();
            var db = EngagementManager.instance;
            if (db == null || db.unitAirDictionary == null || db.unitDataDictionary == null) return result;
            foreach (string id in registered.Keys)
            {
                UnitData data = FleetTools.Data(id);
                if (data != null) result.Add(new TrainerPanel.Choice(id, TrainerCatalog.AircraftTitle(FleetTools.DisplayName(id)),
                    "[" + id + "]", data.unitDesignation + " " + data.unitSubtypeString));
            }
            result.Sort(delegate(TrainerPanel.Choice a, TrainerPanel.Choice b) {
                int cmp = StringComparer.CurrentCulture.Compare(a.Label, b.Label);
                return cmp != 0 ? cmp : StringComparer.Ordinal.Compare(a.Value, b.Value);
            });
            return result;
        }

        // Dictionaries are rebuilt in-place by the game. Never remove a native replacement.
        internal static void ReleaseLookups()
        {
            if (owner != null) foreach (var pair in inserted)
            {
                UnitListData current;
                if (owner.TryGetValue(pair.Key, out current) && ReferenceEquals(current, pair.Value)) owner.Remove(pair.Key);
            }
            inserted.Clear();
            owner = null;
        }

        internal static void Supply(List<string> ids)
        {
            var db = EngagementManager.instance;
            if (ids == null || db == null || db.unitAirDictionary == null) return;
            var dict = db.unitAirDictionary;
            if (!ReferenceEquals(owner, dict)) { ReleaseLookups(); owner = dict; }
            foreach (string id in ids)
            {
                UnitListData row;
                if (id == null || dict.ContainsKey(id) || !registered.TryGetValue(id, out row)) continue;
                // Global rows need not specify a campaign price. Native resupply indexes four entries.
                var price = new int[4];
                if (row.resourceCost != null) Array.Copy(row.resourceCost, price, Math.Min(4, row.resourceCost.Length));
                var supplied = new UnitListData { unitID = id, nation = row.nation, subType = row.subType, isAvailable = row.isAvailable,
                    available = row.available, cost = row.cost, sunkYield = row.sunkYield, notAtLocation = row.notAtLocation,
                    payloadDisplayNames = row.payloadDisplayNames, payloadIndexes = row.payloadIndexes, endurance = row.endurance, resourceCost = price };
                dict.Add(id, supplied);
                inserted[id] = supplied;
            }
        }
    }
}
