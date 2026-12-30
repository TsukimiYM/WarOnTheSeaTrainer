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
    internal struct FlagEntry
    {
        public string key;
        public bool value;
    }

    [Serializable]
    internal sealed class FleetSensorEntry
    {
        public string mobileName;
        public List<string> ships = new List<string>();
    }

    [Serializable]
    internal sealed class SidecarData
    {
        public int schemaVersion = 1;
        public bool manualDispersion;
        public bool portShips;
        public bool carrierWeather;
        public bool carrierCooldown;
        public List<string> baseWingRows = new List<string>();
        public List<string> suppressedEnemyBases = new List<string>();
        public List<FleetSensorEntry> enhancedFleets = new List<FleetSensorEntry>();
        public List<FlagEntry> extraFlags = new List<FlagEntry>();
    }

    internal static class CampaignSidecar
    {
        private static SidecarData current = new SidecarData();

        internal static void SetExtraFlag(string key, bool value)
        {
            var entry = new FlagEntry { key = key, value = value };
            for (int i = 0; i < current.extraFlags.Count; i++)
            {
                if (current.extraFlags[i].key != key) continue;
                current.extraFlags[i] = entry;
                return;
            }
            current.extraFlags.Add(entry);
        }

        private static string SidecarPath(string filenameOrPath)
        {
            string name = Path.GetFileName(filenameOrPath);
            if (String.IsNullOrEmpty(name)) throw new ArgumentException("Missing campaign filename.");
            string directory = Path.Combine(Application.persistentDataPath, Path.Combine("save", "campaign_trainer"));
            return Path.Combine(directory, name + ".trainer.json");
        }

        private static IEnumerable<MobileMapObject> PlayerFleets(CampaignManager manager)
        {
            if (manager == null || manager.playerMobile == null) yield break;
            foreach (GameObjectAnimator marker in manager.playerMobile)
            {
                if (marker == null) continue;
                MobileMapObject fleet = marker.mobileMapObject;
                if (FleetTools.IsPlayerSea(fleet) && fleet.unitPrefabs != null && fleet.unitInstances != null &&
                    fleet.unitPrefabs.Count > 0 && fleet.unitPrefabs.Count == fleet.unitInstances.Count)
                    yield return fleet;
            }
        }

        private static List<string> ShipKeys(MobileMapObject fleet)
        {
            var ships = new List<string>(fleet.unitPrefabs.Count);
            for (int i = 0; i < fleet.unitPrefabs.Count; i++)
                if (!String.IsNullOrEmpty(fleet.unitPrefabs[i]))
                    ships.Add(fleet.unitPrefabs[i] + "#" + fleet.unitInstances[i].ToString(CultureInfo.InvariantCulture));
            return ships;
        }

        private static List<FleetSensorEntry> SnapshotFleets()
        {
            var entries = new List<FleetSensorEntry>();
            foreach (MobileMapObject fleet in PlayerFleets(CampaignManager.instance))
            {
                if (!LegacyTools.EnhancedFleets.Contains(fleet)) continue;
                List<string> ships = ShipKeys(fleet);
                if (ships.Count != 0) entries.Add(new FleetSensorEntry { mobileName = fleet.mobileName, ships = ships });
            }
            return entries;
        }

        private sealed class Match
        {
            internal int Saved, Live, Common;
            internal bool Exact, SameName;
        }

        private static void RestoreFleets(List<FleetSensorEntry> saved)
        {
            if (saved == null || saved.Count == 0) return;
            CampaignManager manager = CampaignManager.instance;
            var fleets = new List<MobileMapObject>(PlayerFleets(manager));
            var members = new List<HashSet<string>>();
            foreach (MobileMapObject fleet in fleets)
                members.Add(new HashSet<string>(ShipKeys(fleet), StringComparer.Ordinal));

            var matches = new List<Match>();
            for (int i = 0; i < saved.Count; i++)
            {
                FleetSensorEntry entry = saved[i];
                if (entry == null || entry.ships == null || entry.ships.Count == 0) continue;
                var ships = new HashSet<string>(entry.ships, StringComparer.Ordinal);
                for (int j = 0; j < fleets.Count; j++)
                {
                    int common = 0;
                    foreach (string ship in members[j])
                        if (ships.Contains(ship)) common++;
                    if (common == 0) continue;
                    matches.Add(new Match
                    {
                        Saved = i, Live = j, Common = common,
                        Exact = common == ships.Count && common == members[j].Count,
                        SameName = !String.IsNullOrEmpty(entry.mobileName) && entry.mobileName == fleets[j].mobileName
                    });
                }
            }

            // Rank all pairs before assigning any fleet, so a partial match never takes an exact match.
            matches.Sort(delegate(Match a, Match b)
            {
                if (a.Exact != b.Exact) return a.Exact ? -1 : 1;
                if (a.SameName != b.SameName) return a.SameName ? -1 : 1;
                if (a.Common != b.Common) return b.Common.CompareTo(a.Common);
                return a.Saved != b.Saved ? a.Saved.CompareTo(b.Saved) : a.Live.CompareTo(b.Live);
            });
            var used = new HashSet<int>();
            foreach (Match match in matches)
            {
                MobileMapObject fleet = fleets[match.Live];
                if (used.Contains(match.Saved) || !LegacyTools.EnhancedFleets.Add(fleet)) continue;
                used.Add(match.Saved);
                try { manager.SetMobileMapObjectSensors(fleet); }
                catch (Exception error) { TrainerPlugin.Report(error); }
            }
        }

        private static void Apply(SidecarData data)
        {
            current = data;
            if (TrainerPlugin.IsModuleActive(ModuleId.ManualDispersion)) ManualDispersion.Enabled = data.manualDispersion;
            if (TrainerPlugin.IsModuleActive(ModuleId.CarrierWeather)) CarrierWeather.SetEnabled(data.carrierWeather);
            if (TrainerPlugin.IsModuleActive(ModuleId.PortShips) && PortShips.Ready && PortShips.Enabled != data.portShips)
            {
                try { PortShips.SetEnabled(data.portShips); }
                catch (Exception error) { TrainerPlugin.Report(error); }
            }
            if (TrainerPlugin.IsModuleActive(ModuleId.CarrierCooldown) && LegacyTools.FastLaunch != data.carrierCooldown)
            {
                try { CarrierCooldown.SetEnabled(data.carrierCooldown); }
                catch (Exception error) { TrainerPlugin.Report(error); }
            }
        }

        internal static void ResetForNewCampaign()
        {
            AircraftRegistry.ReleaseLookups();
            BaseAirSuppression.Clear();
            BaseAirWing.Clear();
            UnitBoosts.ClearAll();
            LegacyTools.EnhancedFleets.Clear();
            GamePatches.ClearFleetSensorOriginals();
            LegacyTools.FastSolutions = false;
            LegacyTools.AutoRepair = false;
            try { CampaignOverlay.Disable(); }
            catch (Exception error) { TrainerPlugin.Report(error); }
            Apply(new SidecarData());
        }

        internal static void ResetToMenu()
        {
            ResetForNewCampaign();
        }

        internal static void SaveForFile(string filenameOrPath)
        {
            try
            {
                string path = SidecarPath(filenameOrPath);
                if (TrainerPlugin.IsModuleActive(ModuleId.ManualDispersion)) current.manualDispersion = ManualDispersion.Enabled;
                if (TrainerPlugin.IsModuleActive(ModuleId.PortShips) && PortShips.Ready) current.portShips = PortShips.Enabled;
                if (TrainerPlugin.IsModuleActive(ModuleId.CarrierWeather)) current.carrierWeather = CarrierWeather.Enabled;
                if (TrainerPlugin.IsModuleActive(ModuleId.CarrierCooldown)) current.carrierCooldown = LegacyTools.FastLaunch;
                if (TrainerPlugin.IsModuleActive(ModuleId.FleetSensors)) current.enhancedFleets = SnapshotFleets();

                if (TrainerPlugin.IsModuleActive(ModuleId.BaseAirWing)) current.baseWingRows = BaseAirWing.Save();
                if (TrainerPlugin.IsModuleActive(ModuleId.BaseAirSuppression))
                    current.suppressedEnemyBases = BaseAirSuppression.Snapshot();
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                string temp = path + ".tmp";
                try
                {
                    string json = FleetSensorCodec.Write(JsonUtility.ToJson(current), current.enhancedFleets);
                    File.WriteAllText(temp, json);
                    if (File.Exists(path)) File.Replace(temp, path, null);
                    else File.Move(temp, path);
                }
                finally
                {
                    if (File.Exists(temp)) File.Delete(temp);
                }
            }
            catch (Exception error)
            {
                TrainerPlugin.ReportWarning("写入战役伴生文件失败 " + filenameOrPath + "：" + error.Message);
            }
        }

        internal static void LoadForFile(string filenameOrPath)
        {
            try
            {
                ResetForNewCampaign();
                string path = SidecarPath(filenameOrPath);
                if (!File.Exists(path)) return;
                string raw = File.ReadAllText(path);
                SidecarData data = JsonUtility.FromJson<SidecarData>(raw);
                if (data == null || data.schemaVersion != 1) throw new FormatException("Unsupported campaign sidecar.");
                data.enhancedFleets = FleetSensorCodec.Read(raw);
                if (data.extraFlags == null) data.extraFlags = new List<FlagEntry>();
                Apply(data);
                if (TrainerPlugin.IsModuleActive(ModuleId.BaseAirWing)) BaseAirWing.Load(data.baseWingRows);
                if (TrainerPlugin.IsModuleActive(ModuleId.BaseAirSuppression))
                    BaseAirSuppression.Restore(data.suppressedEnemyBases);
                if (TrainerPlugin.IsModuleActive(ModuleId.FleetSensors)) RestoreFleets(data.enhancedFleets);
            }
            catch (Exception error)
            {
                TrainerPlugin.ReportWarning("读取战役伴生文件失败 " + filenameOrPath + "：" + error.Message);
            }
            finally { LegacyTools.MarkCampaignSynced(); }
        }

        internal static void DeleteForFile(string filenameOrPath)
        {
            try
            {
                string path = SidecarPath(filenameOrPath);
                if (File.Exists(path)) File.Delete(path);
            }
            catch (Exception error)
            {
                TrainerPlugin.ReportWarning("删除战役伴生文件失败 " + filenameOrPath + "：" + error.Message);
            }
        }
    }
}
