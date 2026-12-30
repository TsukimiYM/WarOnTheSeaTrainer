using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace WotsExtendedTrainer
{
    internal static class BaseAircraft
    {
        [Serializable]
        private sealed class Layout
        {
            public string location;
            public List<string> types;
        }

        private static readonly Dictionary<string, List<string>> layouts =
            new Dictionary<string, List<string>>(StringComparer.Ordinal);
        internal static int Revision { get; private set; }

        internal static void Install(Harmony h)
        {
            var target = typeof(CampaignManager);
            var hooks = typeof(BaseAircraft);
            h.Patch(AccessTools.Method(target, "GetAirTypesAtLocation", new[] { typeof(MapLocation) }),
                postfix: new HarmonyMethod(hooks, "ReadTypes"));
            h.Patch(AccessTools.Method(target, "SwitchMapLocationFaction", new[] { typeof(MapLocation), typeof(int) }),
                postfix: new HarmonyMethod(hooks, "AfterOwnership"));
            h.Patch(AccessTools.Method(target, "CheckLocationTakeover", new[] { typeof(MapLocation) }),
                postfix: new HarmonyMethod(hooks, "AfterOwnership"));
        }

        internal static bool Eligible(MapLocation ml)
        {
            return ml != null && ml.currentFaction == 0 && ml.airfieldLevel > 0 && !String.IsNullOrEmpty(ml.locationID);
        }

        private static void AfterOwnership(MapLocation __0)
        {
            if (__0 != null && __0.currentFaction != 0 && !String.IsNullOrEmpty(__0.locationID) &&
                layouts.Remove(__0.locationID)) Revision++;
        }

        // Never replace the location or campaign's serialized aircraft lists.
        private static void ReadTypes(MapLocation __0, ref List<string> __result)
        {
            List<string> types;
            if (Eligible(__0) && __result != null && layouts.TryGetValue(__0.locationID, out types) &&
                types.Count == __result.Count) __result = new List<string>(types);
        }

        internal static void Clear()
        {
            layouts.Clear();
            Revision++;
        }

        internal static List<string> Snapshot()
        {
            var rows = new List<string>();
            var ids = new List<string>(layouts.Keys);
            ids.Sort(StringComparer.Ordinal);
            foreach (string id in ids)
                rows.Add(JsonUtility.ToJson(new Layout { location = id, types = layouts[id] }));
            return rows;
        }

        internal static void Restore(List<string> rows)
        {
            Clear();
            CampaignManager manager = CampaignManager.instance;
            if (rows == null || manager == null || manager.landMapLocations == null) return;
            foreach (string row in rows)
            {
                if (String.IsNullOrEmpty(row)) continue;
                try
                {
                    Layout record = JsonUtility.FromJson<Layout>(row);
                    if (record == null || String.IsNullOrEmpty(record.location)) continue;
                    MapLocation ml = manager.GetMapLocationObject(record.location);
                    if (ml == null || ml.currentFaction != 0) continue;
                    var defaults = Defaults(manager, ml);
                    if (ValidTypes(record.types, defaults))
                    {
                        AircraftRegistry.Supply(record.types);
                        layouts[record.location] = record.types;
                    }
                }
                catch (Exception error) { TrainerPlugin.ReportWarning("Invalid saved airfield layout: " + error.Message); }
            }
        }

        private static List<string> Defaults(CampaignManager manager, MapLocation ml)
        {
            return ml.aircraft0 != null && ml.aircraft0.Count != 0 ? ml.aircraft0 : manager.campaignData.aircraft0;
        }

        private static bool ValidTypes(List<string> types, List<string> defaults)
        {
            if (types == null || defaults == null || types.Count == 0 || types.Count != defaults.Count) return false;
            var unique = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < types.Count; i++)
                if (String.IsNullOrEmpty(types[i]) || !unique.Add(types[i]) ||
                    (types[i] != defaults[i] && !AircraftRegistry.Contains(types[i]))) return false;
            return true;
        }

        // Check both native counters and originating flights; a stale/unlisted type must not bypass the guard.
        private static void CheckGrounded(CampaignManager manager, MapLocation ml)
        {
            if (manager.playerMobile == null) throw Error("base_air.msg.invalid");
            if (ml.inTheAir != null)
                foreach (int n in ml.inTheAir)
                    if (n > 0) throw Error("base_air.msg.airborne");
            foreach (var marker in manager.playerMobile)
            {
                if (marker == null || marker.mobileMapObject == null) continue;
                var group = marker.mobileMapObject;
                if (group.type == 1 && group.createdBy != null && group.createdBy.Count == 1 &&
                    group.createdBy[0] == ml.locationID) throw Error("base_air.msg.airborne");
            }
        }

        private static InvalidOperationException Error(string key)
        {
            return new InvalidOperationException(TrainerLocale.T(key));
        }

        // A null request means restore defaults. Validate everything before changing any live state.
        internal static void Apply(MapLocation ml, List<string> request)
        {
            var manager = CampaignManager.instance;
            if (!TrainerPlugin.IsModuleActive(ModuleId.BaseAircraft) || !Eligible(ml) || ml != LegacyTools.SelectedLocation() ||
                manager == null || manager.campaignData == null || manager.GetMapLocationObject(ml.locationID) != ml)
                throw Error("base_air.msg.changed");
            if (CampaignInterface.instance.isSelectingAircraftType) throw Error("carrier.msg.close_airstrike_ui");
            if(!WotsAirOps.AirOpsCampaignBridge.CanEdit(WotsAirOps.AirPlatformId.ForAirfield(ml.locationID)))throw Error("base_air.msg.airborne");
            CheckGrounded(manager, ml);

            var defaults = Defaults(manager, ml);
            var old = manager.GetAirTypesAtLocation(ml);
            var next = request ?? defaults;
            if (defaults == null || old == null || old.Count != defaults.Count) throw Error("base_air.msg.invalid");
            if (request != null && !ValidTypes(next, defaults)) throw Error("carrier.msg.duplicate_type");
            bool custom = false;
            var changed = new List<int>();
            for (int i = 0; i < old.Count; i++)
            {
                if (old[i] != next[i]) changed.Add(i);
                if (defaults[i] != next[i]) custom = true;
            }
            if (custom)
            {
                AircraftRegistry.Supply(next);
                layouts[ml.locationID] = new List<string>(next);
            }
            else layouts.Remove(ml.locationID);
            // Missing loss slots already represent zero in vanilla; preserve every unrelated counter.
            if (ml.destroyedAir != null)
                foreach (int i in changed)
                    if (i < ml.destroyedAir.Count) ml.destroyedAir[i] = 0;
            WotsAirOps.AirOpsCampaignBridge.AfterRosterEdit(manager,WotsAirOps.AirPlatformId.ForAirfield(ml.locationID),old);
            Revision++;
        }
    }
}
