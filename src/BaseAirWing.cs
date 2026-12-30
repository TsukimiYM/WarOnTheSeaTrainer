// Copyright (C) 2026 TsukimiYM | GPL-3.0-only with Host Application Linking Exception (see LICENSE and LICENSE-EXCEPTION.md)
using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace WotsTrainer109A
{
    // Flat records serialized individually: no dictionaries or nested custom lists in JsonUtility.
    [Serializable]
    internal sealed class BaseWingEntry
    {
        public string id;
        public int level;
        public string schedule;
        public List<string> native;
        public List<string> types;
    }

    internal static class BaseAirWing
    {
        private static readonly Dictionary<string, BaseWingEntry> edits = new Dictionary<string, BaseWingEntry>(StringComparer.Ordinal);
        private static List<string> pending;
        private static FieldInfo stamps;
        internal static int Revision { get; private set; }

        internal static void Install(Harmony h)
        {
            var cm = typeof(CampaignManager);
            var hooks = typeof(BaseAirWing);
            stamps = AccessTools.Field(cm, "lastLandAircraft");
            if (stamps == null || stamps.FieldType != typeof(Dictionary<string, string>))
                throw new MissingFieldException("Campaign aircraft schedule tokens");
            h.Patch(AccessTools.Method(cm, "GetAirTypesAtLocation", new[] { typeof(MapLocation) }),
                postfix: new HarmonyMethod(hooks, "ReadTypes"));
            h.Patch(AccessTools.Method(cm, "CheckMapLandLoctionsAircraft", new[] { typeof(bool) }),
                postfix: new HarmonyMethod(hooks, "AfterRefreshAll"));
            h.Patch(AccessTools.Method(cm, "CheckMapLandLoctionsAircraft", new[] { typeof(bool), typeof(MapLocation) }),
                postfix: new HarmonyMethod(hooks, "AfterRefreshOne"));
            h.Patch(AccessTools.Method(cm, "CheckLocationTakeover", new[] { typeof(MapLocation) }),
                postfix: new HarmonyMethod(hooks, "AfterOwnership"));
            h.Patch(AccessTools.Method(cm, "SwitchMapLocationFaction", new[] { typeof(MapLocation), typeof(int) }),
                postfix: new HarmonyMethod(hooks, "AfterOwnership"));
        }

        private static bool Friendly(MapLocation location)
        {
            return location != null && location.currentFaction == 0 && location.airfieldLevel > 0 &&
                !String.IsNullOrEmpty(location.locationID);
        }

        internal static bool CanShow(MapLocation location)
        {
            return Friendly(location) && location.aircraft0 != null && location.aircraft0.Count > 0;
        }

        private static string Stamp(CampaignManager manager, string id)
        {
            var tokens = (Dictionary<string, string>)stamps.GetValue(manager);
            string value;
            return tokens != null && tokens.TryGetValue(id, out value) ? value ?? String.Empty : String.Empty;
        }

        private static bool Same(List<string> a, List<string> b)
        {
            if (a == null || b == null || a.Count != b.Count) return false;
            for (int i = 0; i < a.Count; ++i)
                if (!String.Equals(a[i], b[i], StringComparison.Ordinal)) return false;
            return true;
        }

        internal static bool Matches(CampaignManager manager, MapLocation location, BaseWingEntry entry)
        {
            return manager != null && Friendly(location) && entry != null && entry.id == location.locationID &&
                entry.level == location.airfieldLevel && (entry.schedule ?? String.Empty) == Stamp(manager, entry.id) &&
                Same(entry.native, location.aircraft0);
        }

        private static BaseWingEntry Active(CampaignManager manager, MapLocation location)
        {
            BaseWingEntry entry;
            if (location == null || String.IsNullOrEmpty(location.locationID) || !edits.TryGetValue(location.locationID, out entry)) return null;
            if (Matches(manager, location, entry)) return entry;
            edits.Remove(location.locationID);
            ++Revision;
            return null;
        }

        private static void ReadTypes(CampaignManager __instance, MapLocation __0, ref List<string> __result)
        {
            var entry = Active(__instance, __0);
            if (entry != null) __result = new List<string>(entry.types);
        }

        private static void AfterRefreshOne(CampaignManager __instance, MapLocation __1) { Active(__instance, __1); }
        private static void AfterOwnership(CampaignManager __instance, MapLocation __0) { Active(__instance, __0); }

        private static void AfterRefreshAll(CampaignManager __instance, bool __0)
        {
            // SetupCampaign loads the sidecar before the native timetable and this initial false refresh.
            if (!__0 && pending != null)
            {
                var rows = pending;
                pending = null;
                foreach (string row in rows)
                {
                    try
                    {
                        var entry = new BaseWingEntry();
                        JsonUtility.FromJsonOverwrite(row, entry);
                        if (String.IsNullOrEmpty(entry.id)) continue;
                        var location = __instance.GetMapLocationObject(entry.id);
                        if (Matches(__instance, location, entry) && Valid(entry.types, entry.native))
                        {
                            AircraftRegistry.Supply(entry.types);
                            edits[entry.id] = entry;
                        }
                    }
                    catch (Exception error) { TrainerPlugin.ReportWarning("Skipped airfield record: " + error.Message); }
                }
                ++Revision;
            }
            if (edits.Count != 0)
                foreach (var location in __instance.landMapLocations) Active(__instance, location);
        }

        internal static void Clear()
        {
            edits.Clear();
            pending = null;
            ++Revision;
        }

        internal static void Load(List<string> rows)
        {
            Clear();
            if (rows != null && rows.Count != 0) pending = new List<string>(rows);
        }

        internal static List<string> Save()
        {
            if (pending != null) return new List<string>(pending);
            var manager = CampaignManager.instance;
            if (edits.Count != 0 && manager != null && manager.landMapLocations != null)
                foreach (var location in manager.landMapLocations) Active(manager, location);
            var rows = new List<string>();
            foreach (var entry in edits.Values)
            {
                string row = JsonUtility.ToJson(entry);
                var check = new BaseWingEntry();
                JsonUtility.FromJsonOverwrite(row, check);
                if (check.id != entry.id || check.level != entry.level || check.schedule != entry.schedule ||
                    !Same(check.native, entry.native) || !Same(check.types, entry.types))
                    throw new FormatException("Airfield record failed round-trip validation.");
                rows.Add(row);
            }
            return rows;
        }

        internal static BaseWingEntry Draft(CampaignManager manager, MapLocation location)
        {
            var active = Active(manager, location);
            return new BaseWingEntry { id = location.locationID, level = location.airfieldLevel,
                schedule = Stamp(manager, location.locationID), native = new List<string>(location.aircraft0),
                types = new List<string>(active == null ? location.aircraft0 : active.types) };
        }

        private static bool Valid(List<string> types, List<string> native)
        {
            if (types == null || native == null || types.Count == 0 || types.Count != native.Count) return false;
            var unique = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < types.Count; ++i)
                if (String.IsNullOrEmpty(types[i]) || !unique.Add(types[i]) ||
                    (types[i] != native[i] && !AircraftRegistry.Has(types[i]))) return false;
            return true;
        }

        private static void Guard(CampaignManager manager, MapLocation location)
        {
            if (manager == null || CampaignInterface.instance == null || !CanShow(location) ||
                location != LegacyTools.SelectedLocation() || !manager.landMapLocations.Contains(location))
                throw new InvalidOperationException(TrainerLocale.T("base_air.msg.invalid"));
            if (CampaignInterface.instance.isSelectingAircraftType)
                throw new InvalidOperationException(TrainerLocale.T("carrier.msg.close_airstrike_ui"));
            WotsAirOps.ExtendedAirAdapter.Guard(WotsAirOps.AirPlatformId.ForAirfield(location.locationID));
            int n = location.aircraft0.Count;
            if (location.aircraft0Numbers == null || location.aircraft0Numbers.Count != n ||
                location.destroyedAir == null || location.destroyedAir.Count != n ||
                location.inTheAir == null || location.inTheAir.Count != n)
                throw new InvalidOperationException(TrainerLocale.T("base_air.msg.changed"));
            List<MobileMapObject> queue;
            if (manager.aircraftPreparation.TryGetValue(location.locationID, out queue) && queue != null && queue.Exists(x => x != null))
                throw new InvalidOperationException(TrainerLocale.T("base_air.msg.busy"));
            if (location.inTheAir.Exists(x => x > 0)) throw new InvalidOperationException(TrainerLocale.T("base_air.msg.busy"));
            foreach (var marker in manager.playerMobile)
            {
                if (marker == null) continue;
                var air = marker.mobileMapObject;
                if (air != null && air.type == 1 && air.createdBy != null && air.createdBy.Count == 1 &&
                    air.createdBy[0] == location.locationID)
                    throw new InvalidOperationException(TrainerLocale.T("base_air.msg.busy"));
            }
        }

        internal static void Apply(MapLocation location, BaseWingEntry draft, bool reset)
        {
            var manager = CampaignManager.instance;
            Guard(manager, location);
            if (pending != null || !Matches(manager, location, draft))
                throw new InvalidOperationException(TrainerLocale.T("base_air.msg.changed"));
            var before = Draft(manager, location);
            var target = reset ? location.aircraft0 : draft.types;
            if (!reset && !Valid(target, before.native)) throw new InvalidOperationException(TrainerLocale.T("carrier.msg.duplicate_type"));
            var id=WotsAirOps.AirPlatformId.ForAirfield(location.locationID);
            WotsAirOps.ExtendedAirAdapter.GuardCollision(id,before.types,target);
            if (Same(target, before.native)) edits.Remove(location.locationID);
            else
            {
                var entry = Draft(manager, location);
                AircraftRegistry.Supply(target);
                entry.types = new List<string>(target);
                edits[entry.id] = entry;
            }
            for (int i = 0; i < target.Count; ++i)
                if (target[i] != before.types[i]) location.destroyedAir[i] = 0;
            WotsAirOps.ExtendedAirAdapter.Edited(manager,id,before.types);
            ++Revision;
        }
    }
}
