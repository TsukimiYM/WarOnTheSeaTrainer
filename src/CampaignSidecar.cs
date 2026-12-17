using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace WotsExtendedTrainer
{
    [Serializable]
    internal struct FlagEntry
    {
        public string key;
        public bool value;
    }

    [Serializable]
    internal sealed class SidecarData
    {
        public int schemaVersion = 1;
        public bool manualDispersion;
        public bool portShips;
        public bool carrierWeather;
        public bool carrierCooldown;
        public List<string> baseAircraftLayouts = new List<string>();
        public List<string> suppressedEnemyBases = new List<string>();
        public List<FlagEntry> extraFlags = new List<FlagEntry>();
    }

    internal static class CampaignSidecar
    {
        private static SidecarData current = new SidecarData();

        internal static bool GetExtraFlag(string key, bool defaultValue)
        {
            foreach (FlagEntry entry in current.extraFlags)
                if (entry.key == key) return entry.value;
            return defaultValue;
        }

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
            if (String.IsNullOrEmpty(name)) throw new ArgumentException("战役存档名为空。");
            string directory = Path.Combine(Application.persistentDataPath, Path.Combine("save", "campaign_trainer"));
            return Path.Combine(directory, name + ".trainer.json");
        }

        private static void Apply(SidecarData data)
        {
            current = data;
            if (TrainerPlugin.IsModuleActive(ModuleId.ManualDispersion))
                ManualDispersion.Enabled = data.manualDispersion;
            if (TrainerPlugin.IsModuleActive(ModuleId.CarrierWeather))
                CarrierWeather.SetEnabled(data.carrierWeather);

            // Both setters can refresh vanilla UI while scenes are changing.
            if (TrainerPlugin.IsModuleActive(ModuleId.PortShips) && PortShips.Ready)
            {
                try { PortShips.SetEnabled(data.portShips); }
                catch (Exception error) { TrainerPlugin.ReportWarning("应用港口开关失败：" + error.Message); }
            }
            if (TrainerPlugin.IsModuleActive(ModuleId.CarrierCooldown))
            {
                try { CarrierCooldown.SetEnabled(data.carrierCooldown); }
                catch (Exception error) { TrainerPlugin.ReportWarning("应用航母冷却开关失败：" + error.Message); }
            }
        }

        internal static void ResetForNewCampaign()
        {
            AircraftRegistry.ReleaseLookups();
            BaseAirSuppression.Clear();
            BaseAircraft.Clear();
            UnitBoosts.ClearAll();
            Apply(new SidecarData());
            LegacyTools.FastSolutions = false;
            LegacyTools.AutoRepair = false;
            try { CampaignOverlay.Disable(); }
            catch (Exception error) { TrainerPlugin.ReportWarning("关闭战役地图覆盖层失败：" + error.Message); }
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
                // Keep loaded values for modules unavailable in this session.
                if (TrainerPlugin.IsModuleActive(ModuleId.ManualDispersion))
                    current.manualDispersion = ManualDispersion.Enabled;
                if (TrainerPlugin.IsModuleActive(ModuleId.PortShips) && PortShips.Ready)
                    current.portShips = PortShips.Enabled;
                if (TrainerPlugin.IsModuleActive(ModuleId.CarrierWeather))
                    current.carrierWeather = CarrierWeather.Enabled;
                if (TrainerPlugin.IsModuleActive(ModuleId.CarrierCooldown))
                    current.carrierCooldown = LegacyTools.FastLaunch;

                if (TrainerPlugin.IsModuleActive(ModuleId.BaseAircraft))
                    current.baseAircraftLayouts = BaseAircraft.Snapshot();
                if (TrainerPlugin.IsModuleActive(ModuleId.BaseAirSuppression))
                    current.suppressedEnemyBases = BaseAirSuppression.Snapshot();
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                string temp = path + ".tmp";
                try
                {
                    File.WriteAllText(temp, JsonUtility.ToJson(current));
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
                BaseAirSuppression.Clear();
                BaseAircraft.Clear();
                Apply(new SidecarData());
                string path = SidecarPath(filenameOrPath);
                if (!File.Exists(path)) return;
                SidecarData data = JsonUtility.FromJson<SidecarData>(File.ReadAllText(path));
                if (data == null) throw new FormatException("伴生文件内容为空。");
                if (data.extraFlags == null) data.extraFlags = new List<FlagEntry>();
                Apply(data);
                if (TrainerPlugin.IsModuleActive(ModuleId.BaseAircraft))
                    BaseAircraft.Restore(data.baseAircraftLayouts);
                if (TrainerPlugin.IsModuleActive(ModuleId.BaseAirSuppression))
                    BaseAirSuppression.Restore(data.suppressedEnemyBases);
            }
            catch (Exception error)
            {
                TrainerPlugin.ReportWarning("读取战役伴生文件失败 " + filenameOrPath + "：" + error.Message);
            }
            finally
            {
                LegacyTools.MarkCampaignSynced();
            }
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
