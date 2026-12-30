using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using WorldMapStrategyKit;
using WotsExtendedTrainer;

namespace WotsAirOps
{
    public static partial class AirOpsCampaignBridge
    {
        private static readonly AirOpsLedger StaticLedger = new AirOpsLedger();
        private static bool initialized;
        public static int SessionEpoch { get; private set; }
        private static bool restoreManaged;
        private static string preservedUnknownVersionJson = string.Empty;
        private static string campaignPayloadJson = string.Empty;
        private static readonly Dictionary<int, UnitMetadataEntry> UnitMetadataById = new Dictionary<int, UnitMetadataEntry>();

        // These plain CLR DTOs must remain separate from Unity-owned resource classes.
        [Serializable]
        private sealed class CampaignEnvelope
        {
            public string airOpsSaveJson = string.Empty;
            public CampaignEnvelope() { }
        }

        [Serializable]
        private sealed class UnitMetadata
        {
            public string aircraftCategory = string.Empty;
            public bool landOnSea = false; // Optional mod metadata, not a Steam UnitData member.
            public float rearmTimeSeconds = -1f;
            public float takeoffTimeSeconds = -1f;
            public float landingTimeSeconds = -1f;
            public List<string> aircraftBlacklist = new List<string>();
            public bool canRecoverSeaplanes = false;
            public int hangarCapacityOverride = -1;
            public UnitMetadata() { }
        }

        private sealed class UnitMetadataEntry
        {
            public WeakReference nativeData;
            public UnitMetadata metadata;
        }

        private static UnitMetadata GetUnitMetadata(UnitData data)
        {
            if (data == null) return new UnitMetadata();
            int id = data.GetInstanceID();
            UnitMetadataEntry entry;
            if (UnitMetadataById.TryGetValue(id, out entry) &&
                object.ReferenceEquals(entry.nativeData.Target, data))
            {
                return entry.metadata;
            }
            // Instance IDs may be reused after asset unload; never inherit configuration.
            if (UnitMetadataById.Count >= 128 && UnitMetadataById.Count % 64 == 0)
            {
                List<int> dead = new List<int>();
                foreach (KeyValuePair<int, UnitMetadataEntry> pair in UnitMetadataById)
                    if (!pair.Value.nativeData.IsAlive || (pair.Value.nativeData.Target as UnitData) == null)
                        dead.Add(pair.Key);
                foreach (int key in dead) UnitMetadataById.Remove(key);
            }
            entry = new UnitMetadataEntry { nativeData = new WeakReference(data), metadata = new UnitMetadata() };
            UnitMetadataById[id] = entry;
            return entry.metadata;
        }

        public static void OverwriteUnitData(string json, object nativeData)
        {
            // Preserve native exception/overwrite behaviour. Only the independently managed
            // extension state is optional. Both language metadata and definition JSON arrive here.
            JsonUtility.FromJsonOverwrite(json, nativeData);
            UnitData data = nativeData as UnitData;
            if (data == null || string.IsNullOrEmpty(json)) return;
            try { JsonUtility.FromJsonOverwrite(json, GetUnitMetadata(data)); }
            catch (Exception ex) { Debug.LogWarning("[WotsAirOps] Could not parse optional unit metadata: " + ex.Message); }
        }

        public static void OverwriteCampaignSaveLine(string json, object nativeData)
        {
            JsonUtility.FromJsonOverwrite(json, nativeData);
            ReadCampaignLine(json);
        }

        public static void ReadCampaignLine(string json)
        {
            campaignPayloadJson = string.Empty;
            if (string.IsNullOrEmpty(json)) return;
            try
            {
                CampaignEnvelope envelope = JsonUtility.FromJson<CampaignEnvelope>(json);
                if (envelope != null) campaignPayloadJson = envelope.airOpsSaveJson ?? string.Empty;
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[WotsAirOps] Could not read optional save extension: " + ex.Message);
            }
        }

        public static string AugmentSaveLine(string nativeJson, CampaignManager cm)
        {
            OnBeforeSaveCampaign(cm);
            // Do not round-trip the native JSON through a generic serializer; simply append
            // a correctly escaped extension property to the top-level object.
            if (string.IsNullOrEmpty(nativeJson) || cm == null || cm.campaignData == null)
                return nativeJson;
            int end = nativeJson.Length - 1;
            while (end >= 0 && char.IsWhiteSpace(nativeJson[end])) end--;
            int start = 0;
            while (start < end && char.IsWhiteSpace(nativeJson[start])) start++;
            if (end <= start || nativeJson[start] != '{' || nativeJson[end] != '}')
                throw new FormatException("Expected native campaign JSON object.");
            string envelope = JsonUtility.ToJson(new CampaignEnvelope { airOpsSaveJson = campaignPayloadJson });
            string member = envelope.Substring(1, envelope.Length - 2);
            bool empty = string.IsNullOrEmpty(nativeJson.Substring(start + 1, end - start - 1).Trim());
            return nativeJson.Substring(0, end) + (empty ? string.Empty : ",") + member + nativeJson.Substring(end);
        }

        public static AirOpsLedger Ledger
        {
            get { return StaticLedger; }
        }

        public static bool IsInitialized
        {
            get { return initialized; }
        }

        public static bool HasPreservedUnknownVersion
        {
            get { return !string.IsNullOrEmpty(preservedUnknownVersionJson); }
        }

        static partial void ResetNativeLinks();
        static partial void RestoreNativeLinks(CampaignManager cm);
        static partial void IncludeUnmanaged(MobileMapObject group,ref bool include);
        public static void Reset()
        {
            ResetNativeLinks();
            StaticLedger.Clear();
            SessionEpoch = unchecked(SessionEpoch + 1); restoreManaged = false;
            AirOpsRules.ClearLockoutProviders();
            initialized = false;
            preservedUnknownVersionJson = string.Empty;
            campaignPayloadJson = string.Empty;
        }

        public static void OnCampaignInitialized(CampaignManager cm, bool isLoadedSave)
        {
            string capturedJson = isLoadedSave ? campaignPayloadJson : string.Empty;
            Reset();
            campaignPayloadJson = capturedJson;
            if (cm == null || cm.campaignData == null)
            {
                return;
            }

            bool loadedFromSave = false;
            string savedJson = campaignPayloadJson;
            if (isLoadedSave && !string.IsNullOrEmpty(savedJson))
            {
                int detectedVersion;
                if (TryReadSchemaVersion(savedJson, out detectedVersion) &&
                    detectedVersion > AirOpsCampaignSavePayload.CurrentSchemaVersion)
                {
                    preservedUnknownVersionJson = savedJson;
                    Debug.LogWarning("[WotsAirOps] Unsupported future airOpsSaveJson schemaVersion=" +
                        detectedVersion.ToString(CultureInfo.InvariantCulture) +
                        "; preserving raw payload verbatim on save.");
                }
                else
                {
                    try
                    {
                        AirOpsCampaignSavePayload payload = JsonUtility.FromJson<AirOpsCampaignSavePayload>(savedJson);
                        if (payload != null && StaticLedger.ImportPayload(payload))
                        {
                            loadedFromSave = true;
                        }
                        else
                        {
                            Debug.LogWarning("[WotsAirOps] Rejected invalid airOpsSaveJson payload; falling back to legacy migration.");
                        }
                    }
                    catch (Exception ex)
                    {
                        Debug.LogWarning("[WotsAirOps] Failed to parse airOpsSaveJson; falling back to legacy migration. " + ex.Message);
                    }
                }
            }

            if (loadedFromSave)
            {
                RestoreNativeLinks(cm);
                restoreManaged = true;
                try {
                    ReconcilePlatformsWithCampaign(cm);
                    foreach (AirPlatformRoster r in StaticLedger.GetAllPlatforms()) {
                        if (!r.isOperational) continue;
                        foreach (AirInventoryEntry e in r.entries)
                            if (e.campaignManaged) { SyncRosterToNative(cm, r.platformId); break; }
                    }
                } finally { restoreManaged = false; }
            }
            else
            {
                MigrateFromNativeCampaign(cm, isLoadedSave);
            }

            initialized = true;
        }

        public static void OnBeforeSaveCampaign(CampaignManager cm)
        {
            if (cm == null || cm.campaignData == null)
            {
                return;
            }
            if (!string.IsNullOrEmpty(preservedUnknownVersionJson))
            {
                campaignPayloadJson = preservedUnknownVersionJson;
                return;
            }
            if (!initialized)
            {
                MigrateFromNativeCampaign(cm, false);
                initialized = true;
            }
            else
            {
                ReconcilePlatformsWithCampaign(cm);
            }

            string invariantError;
            if (!StaticLedger.VerifyInvariants(out invariantError))
            {
                Debug.LogWarning("[WotsAirOps] Refusing to overwrite the previous save payload with inconsistent inventory: " + invariantError);
                return;
            }
            AirOpsCampaignSavePayload payload = StaticLedger.ExportPayload();
            campaignPayloadJson = JsonUtility.ToJson(payload);
        }

        public static AircraftSpec BuildAircraftSpec(string aircraftPrefab)
        {
            AircraftSpec spec = AircraftSpec.CreateDefault(aircraftPrefab);
            UnitData data = TryGetUnitData(aircraftPrefab);
            if (data != null)
            {
                spec.landOnSea = GetUnitMetadata(data).landOnSea;
                spec.category = AirOpsRules.ResolveAircraftCategory(GetUnitMetadata(data).aircraftCategory, GetUnitMetadata(data).landOnSea);
                spec.rearmTimeSeconds = GetUnitMetadata(data).rearmTimeSeconds;
                spec.takeoffTimeSeconds = GetUnitMetadata(data).takeoffTimeSeconds;
                spec.landingTimeSeconds = GetUnitMetadata(data).landingTimeSeconds;
            }
            return spec;
        }

        public static PlatformSpec BuildPlatformSpec(CampaignManager cm, string platformId)
        {
            AirPlatformRoster roster;
            StaticLedger.TryGetPlatform(platformId, out roster);
            PlatformSpec spec = PlatformSpec.FromRoster(roster);

            string shipPrefab;
            int shipInstance;
            if (AirPlatformId.TryParseShip(platformId, out shipPrefab, out shipInstance))
            {
                UnitData shipData = TryGetUnitData(shipPrefab);
                if (shipData != null)
                {
                    bool isCarrier = IsCarrierData(shipData);
                    spec.kind = isCarrier ? AirPlatformKind.Carrier : AirPlatformKind.SeaplaneShip;
                    spec.canRecoverSeaplanes = GetUnitMetadata(shipData).canRecoverSeaplanes || (!isCarrier && shipData.aircraftOnBoard != null && shipData.aircraftOnBoard.Count > 0);
                    spec.maxCapacity = roster!=null?roster.maxCapacity:ResolveShipCapacity(shipData);
                    spec.blacklist = GetUnitMetadata(shipData).aircraftBlacklist;
                }
                return spec;
            }

            string locationId;
            if (AirPlatformId.TryParseAirfield(platformId, out locationId))
            {
                spec.kind = AirPlatformKind.Airfield;
                spec.canRecoverSeaplanes = true;
                MapLocation ml = FindPlayerAirfield(cm, locationId);
                if (ml != null && cm != null)
                {
                    int nativeSum = SumInts(FieldTier(cm,ml,cm.GetAirTypesAtLocation(ml)));
                    spec.maxCapacity = AirOpsRules.GetDefaultAirfieldCapacity(ml.airfieldLevel, nativeSum);
                }
            }
            return spec;
        }

        public static AirOpsContext BuildCampaignContext(CampaignManager cm, string platformId)
        {
            AirOpsContext ctx = AirOpsContext.Default;
            ctx.isTactical = false;
            if (cm == null)
            {
                return ctx;
            }

            string shipPrefab;
            int shipInstance;
            if (AirPlatformId.TryParseShip(platformId, out shipPrefab, out shipInstance))
            {
                int shipIdx;
                MobileMapObject shipMmo = FindPlayerShip(cm, shipPrefab, shipInstance, out shipIdx);
                if (shipMmo == null || shipIdx < 0)
                {
                    ctx.platformDestroyed = true;
                    return ctx;
                }
                if (shipMmo.cellVariables != null && shipIdx < shipMmo.cellVariables.Count)
                {
                    string cellVars = shipMmo.cellVariables[shipIdx];
                    if (!string.IsNullOrEmpty(cellVars))
                    {
                        if (string.Equals(cellVars, "DESTROYED", StringComparison.Ordinal))
                        {
                            ctx.platformDestroyed = true;
                            return ctx;
                        }
                        UnitData shipData = TryGetUnitData(shipPrefab);
                        if (shipData != null && shipData.nAir > 0 && !Utilities.GetSubsystemAvailable(shipPrefab, cellVars, CellType.Aircraft))
                        {
                            ctx.flightDeckDamaged = true;
                        }
                        if (cellVars.IndexOf("\"isBurning\":true", StringComparison.Ordinal) >= 0)
                        {
                            ctx.shipOnFire = true;
                        }
                    }
                }
                return ctx;
            }

            string locationId;
            if (AirPlatformId.TryParseAirfield(platformId, out locationId))
            {
                MapLocation ml = FindPlayerAirfield(cm, locationId);
                if (ml == null || ml.currentFaction != 0 || ml.airfieldLevel <= 0)
                {
                    ctx.platformDestroyed = true;
                    return ctx;
                }
            }
            return ctx;
        }

        public static void ReconcilePlatformsWithCampaign(CampaignManager cm)
        {
            ReconcilePlatformsWithCampaign(cm,false);
        }

        private static void ReconcilePlatformsWithCampaign(CampaignManager cm,bool initialize)
        {
            if (cm == null) return;
            var aliveIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (NativePlatformSnapshot snapshot in EnumerateNativePlatforms(cm))
            {
                aliveIds.Add(snapshot.roster.platformId);
                if (initialize) StaticLedger.UpsertPlatform(snapshot.roster);
                else MergeNativeRoster(snapshot.roster,snapshot.prefabs);
            }
            foreach (AirPlatformRoster roster in StaticLedger.GetAllPlatforms())
                if (!aliveIds.Contains(roster.platformId)) roster.isOperational = false;
        }

        private struct NativePlatformSnapshot
        {
            public AirPlatformRoster roster;
            public List<string> prefabs;
        }

        // The native readers retain their different ship/airfield inventory semantics.
        // Initialization and recurring reconciliation now enumerate the same platforms.
        private static IEnumerable<NativePlatformSnapshot> EnumerateNativePlatforms(CampaignManager cm)
        {
            if (cm.playerMobile != null)
            {
                foreach (GameObjectAnimator goa in cm.playerMobile)
                {
                    MobileMapObject mmo = goa == null ? null : goa.mobileMapObject;
                    if (mmo == null || mmo.currentFaction != 0 || mmo.type != 0 || mmo.unitPrefabs == null)
                        continue;
                    for (int s = 0; s < mmo.unitPrefabs.Count; s++)
                    {
                        UnitData shipData = TryGetUnitData(mmo.unitPrefabs[s]);
                        if (!IsAviationShip(shipData)) continue;
                        yield return new NativePlatformSnapshot {
                            roster = BuildShipRosterFromNative(cm,mmo,s,shipData),
                            prefabs = CarrierTools.SlotTypes(shipData,mmo,s)
                        };
                    }
                }
            }
            if (cm.landMapLocations != null)
            {
                foreach (MapLocation ml in cm.landMapLocations)
                {
                    if (ml == null || ml.currentFaction != 0 || ml.airfieldLevel <= 0) continue;
                    List<string> types = cm.GetAirTypesAtLocation(ml);
                    yield return new NativePlatformSnapshot {
                        roster = BuildAirfieldRosterFromNative(cm,ml,types), prefabs = types
                    };
                }
            }
        }

        private static void MergeNativeRoster(AirPlatformRoster nativeSnap,List<string> nativePrefabs)
        {
            AirPlatformRoster existing;
            if (!StaticLedger.TryGetPlatform(nativeSnap.platformId,out existing))
            {
                StaticLedger.UpsertPlatform(nativeSnap);
                return;
            }
            bool wasOperational = existing.isOperational;
            existing.isOperational = true;
            existing.displayName = nativeSnap.displayName;
            existing.deckCooldownSeconds = 0;
            if (!wasOperational)
            {
                RestoreRecaptured(existing,nativeSnap);
                existing.maxCapacity = Math.Max(nativeSnap.maxCapacity,existing.TotalCommittedCount());
            }
            else
            {
                ReconcileNativeSlots(existing,nativeSnap,nativePrefabs);
                existing.maxCapacity = Math.Max(nativeSnap.maxCapacity,existing.TotalCommittedCount());
            }
        }

        public static void SyncRosterToNative(CampaignManager cm, string platformId)
        {
            if (cm == null)
            {
                return;
            }
            AirPlatformRoster roster;
            if (!StaticLedger.TryGetPlatform(platformId, out roster))
            {
                return;
            }

            string shipPrefab;
            int shipInstance;
            if (AirPlatformId.TryParseShip(platformId, out shipPrefab, out shipInstance))
            {
                int shipIdx;
                MobileMapObject mmo = FindPlayerShip(cm, shipPrefab, shipInstance, out shipIdx);
                if (mmo == null || shipIdx < 0 || mmo.currentAircraft == null || shipIdx >= mmo.currentAircraft.Count)
                {
                    return;
                }
                UnitData shipData = TryGetUnitData(shipPrefab);
                if (shipData == null || shipData.aircraftOnBoard == null || shipData.aircraftOnBoard.Count == 0)
                {
                    return;
                }
                var shipTypes=CarrierTools.SlotTypes(shipData,mmo,shipIdx);
                List<int> projected = new List<int>(shipTypes.Count);
                for (int i = 0; i < shipTypes.Count; i++)
                {
                    AirInventoryEntry entry = roster.GetEntry(shipTypes[i]);
                    int ready = entry != null ? Math.Max(0, entry.readyCount) : 0;
                    projected.Add(ready);
                    if(entry!=null && entry.campaignManaged) {
                        // Ship projection writes ready only; native flying/preparing counts are separate groups.
                        if(!entry.nativeSnapshotValid) {
                            AirPlatformRoster snap=BuildShipRosterFromNative(cm,mmo,shipIdx,shipData);
                            AirInventoryEntry se=snap.GetEntry(shipTypes[i]);
                            TrackProjection(entry,ready,se==null?0:se.launchingCount,se==null?0:se.inFlightCount);
                        } else entry.nativeReady=ready;
                    }
                }
                mmo.currentAircraft[shipIdx] = cm.SetIntListToString(projected);
                return;
            }

            string locationId;
            if (AirPlatformId.TryParseAirfield(platformId, out locationId))
            {
                MapLocation ml = FindPlayerAirfield(cm, locationId);
                if (ml == null || ml.currentFaction != 0)
                {
                    return;
                }
                List<string> airTypes = cm.GetAirTypesAtLocation(ml);
                List<int> sourceTotals=cm.GetAirNumbersAtLocation(ml);
                if(sourceTotals==null||airTypes==null||airTypes.Count==0)return;
                int offset=(ml.airfieldLevel-1)*airTypes.Count;
                if(offset<0||offset+airTypes.Count>sourceTotals.Count)return;
                var nativeTotals=new List<int>(sourceTotals);
                if (airTypes == null || airTypes.Count == 0 || ml.inTheAir == null ||
                    nativeTotals == null || nativeTotals.Count < airTypes.Count || ml.inTheAir.Count < airTypes.Count)
                {
                    return;
                }

                // Prepare all native slots first. Native ready = total - busy - destroyed.
                // Preserve the native loss history and the ledger-only rearming/non-default stock.
                int[] nextTotals = new int[airTypes.Count];
                int[] nextBusy = new int[airTypes.Count];
                HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
                for (int i = 0; i < airTypes.Count; i++)
                {
                    if (string.IsNullOrEmpty(airTypes[i]) || !seen.Add(airTypes[i]))
                    {
                        Debug.LogWarning("[WotsAirOps] Invalid or duplicate native airfield inventory slot; projection skipped.");
                        return;
                    }
                    AirInventoryEntry entry = roster.GetEntry(airTypes[i]);
                    long ready = entry != null ? entry.readyCount : 0;
                    long busy = entry != null ? (long)entry.inFlightCount + entry.launchingCount + entry.recoveringCount : 0;
                    int destroyed = (ml.destroyedAir != null && i < ml.destroyedAir.Count) ? ml.destroyedAir[i] : 0;
                    long total = ready + busy + destroyed;
                    if (ready < 0 || busy < 0 || destroyed < 0 || total > int.MaxValue)
                    {
                        Debug.LogWarning("[WotsAirOps] Invalid or overflowing native airfield inventory projection; no slots changed.");
                        return;
                    }
                    nextBusy[i] = (int)busy;
                    nextTotals[i] = (int)total;
                }
                for (int i = 0; i < airTypes.Count; i++)
                {
                    nativeTotals[offset+i] = nextTotals[i];
                    ml.inTheAir[i] = nextBusy[i];
                    AirInventoryEntry e=roster.GetEntry(airTypes[i]);
                    if(e!=null) TrackProjection(e,e.readyCount,0,nextBusy[i]);
                }
                ml.aircraft0Numbers=nativeTotals;
            }
        }

        private static void MigrateFromNativeCampaign(CampaignManager cm, bool fromLegacySave)
        {
            StaticLedger.Clear();
            StaticLedger.MigratedFromLegacy = fromLegacySave;
            ReconcilePlatformsWithCampaign(cm,true);
        }

        private static AirPlatformRoster BuildShipRosterFromNative(CampaignManager cm, MobileMapObject shipMmo, int shipIndex, UnitData shipData)
        {
            string prefab = shipMmo.unitPrefabs[shipIndex];
            int instance = (shipMmo.unitInstances != null && shipIndex < shipMmo.unitInstances.Count) ? shipMmo.unitInstances[shipIndex] : -1;
            bool isCarrier = IsCarrierData(shipData);

            AirPlatformRoster roster = new AirPlatformRoster();
            roster.platformId = AirPlatformId.ForShip(prefab, instance);
            roster.displayName = ResolveShipDisplayName(shipMmo, shipIndex, shipData);
            roster.Kind = isCarrier ? AirPlatformKind.Carrier : AirPlatformKind.SeaplaneShip;
            var shipTypes=CarrierTools.SlotTypes(shipData,shipMmo,shipIndex);
            var shipCaps=CarrierTools.SlotCapacity(shipData,shipMmo,shipIndex);
            roster.maxCapacity=SumInts(shipCaps);
            roster.isOperational = true;

            if (shipMmo.aircraftCooldown != null && shipIndex < shipMmo.aircraftCooldown.Count)
            {
                roster.deckCooldownSeconds=0;
            }

            if (shipData != null && shipData.aircraftOnBoard != null && shipData.aircraftOnBoard.Count > 0)
            {
                List<int> counts = null;
                if (shipMmo.currentAircraft != null && shipIndex < shipMmo.currentAircraft.Count && !string.IsNullOrEmpty(shipMmo.currentAircraft[shipIndex]))
                {
                    counts = cm.GetIntListFromString(shipMmo.currentAircraft[shipIndex]);
                }
                for (int i = 0; i < shipTypes.Count; i++)
                {
                    string airPrefab = shipTypes[i];
                    int ready = 0;
                    if (counts != null && i < counts.Count)
                    {
                        ready = Math.Max(0, counts[i]);
                    }
                    else if (shipCaps != null && i < shipCaps.Count)
                    {
                        ready = Math.Max(0, shipCaps[i]);
                    }
                    if (ready > 0)
                    {
                        AirInventoryEntry entry = roster.GetOrCreateEntry(airPrefab);
                        entry.readyCount += ready;
                    }
                }
            }

            // Include airborne / preparing player aircraft currently belonging to this ship.
            if (cm.playerMobile != null)
            {
                string instanceText = instance.ToString(CultureInfo.InvariantCulture);
                for (int i = 0; i < cm.playerMobile.Count; i++)
                {
                    GameObjectAnimator goa = cm.playerMobile[i];
                    if (goa == null || goa.mobileMapObject == null)
                    {
                        continue;
                    }
                    MobileMapObject airMmo = goa.mobileMapObject;
                    bool include=true;IncludeUnmanaged(airMmo,ref include);if(!include) continue;
                    if (airMmo.currentFaction != 0 || airMmo.type != 1 || airMmo.unitPrefabs == null || airMmo.unitPrefabs.Count == 0)
                    {
                        continue;
                    }
                    if (airMmo.createdBy == null || airMmo.createdBy.Count < 2)
                    {
                        continue;
                    }
                    if (string.Equals(airMmo.createdBy[0], prefab, StringComparison.Ordinal) &&
                        string.Equals(airMmo.createdBy[1], instanceText, StringComparison.Ordinal))
                    {
                        string airPrefab = airMmo.unitPrefabs[0];
                        AirInventoryEntry entry = roster.GetOrCreateEntry(airPrefab);
                        entry.inFlightCount += airMmo.unitPrefabs.Count;
                    }
                }
            }

            if (roster.TotalCommittedCount() > roster.maxCapacity)
            {
                roster.maxCapacity = roster.TotalCommittedCount();
            }
            return roster;
        }

        private static AirPlatformRoster BuildAirfieldRosterFromNative(CampaignManager cm, MapLocation ml,List<string> airTypes)
        {
            List<int> airNumbers = FieldTier(cm,ml,airTypes);
            int nativeSum = SumInts(airNumbers);

            AirPlatformRoster roster = new AirPlatformRoster();
            roster.platformId = AirPlatformId.ForAirfield(ml.locationID);
            roster.displayName = !string.IsNullOrEmpty(ml.locationName) ? ml.locationName : ml.locationID;
            roster.Kind = AirPlatformKind.Airfield;
            roster.maxCapacity = AirOpsRules.GetDefaultAirfieldCapacity(ml.airfieldLevel, nativeSum);
            roster.deckCooldownSeconds = 0;
            roster.isOperational = true;

            if (airTypes != null && airNumbers != null)
            {
                int count = Math.Min(airTypes.Count, airNumbers.Count);
                for (int i = 0; i < count; i++)
                {
                    string airPrefab = airTypes[i];
                    int total = Math.Max(0, airNumbers[i]);
                    int inAir = (ml.inTheAir != null && i < ml.inTheAir.Count) ? Math.Max(0, ml.inTheAir[i]) : 0;
                    int destroyed = (ml.destroyedAir != null && i < ml.destroyedAir.Count) ? Math.Max(0, ml.destroyedAir[i]) : 0;
                    int ready = (int)Math.Max(0L, (long)total - inAir - destroyed);

                    if (ready > 0 || inAir > 0)
                    {
                        AirInventoryEntry entry = roster.GetOrCreateEntry(airPrefab);
                        entry.readyCount += ready;
                        entry.inFlightCount += inAir;
                    }
                }
            }

            if (roster.TotalCommittedCount() > roster.maxCapacity)
            {
                roster.maxCapacity = roster.TotalCommittedCount();
            }
            return roster;
        }

        internal static List<int> FieldTier(CampaignManager cm,MapLocation ml,List<string> types){
            var table=cm.GetAirNumbersAtLocation(ml);
            int n=types==null?0:types.Count, i=(ml.airfieldLevel-1)*n;
            return table==null||i<0||i+n>table.Count?new List<int>():table.GetRange(i,n);
        }
        internal static bool CanEdit(string id){
            foreach(var t in StaticLedger.ActiveTasks)
                if(CampaignAirQueue.Ours(t)&&(t.homePlatformId==id||t.sourcePlatformId==id||t.targetPlatformId==id))return false;
            return true;
        }
        internal static void AfterRosterEdit(CampaignManager cm,string id,List<string> oldTypes){
            // Explicit editor replacement, not an observational merge. Keep independently
            // received foreign stock, but retire replaced native slots from the ledger.
            AirPlatformRoster r;if(!initialized||!StaticLedger.TryGetPlatform(id,out r))return;
            foreach(var k in oldTypes){var e=r.GetEntry(k);if(e!=null)r.entries.Remove(e);}
            ReconcilePlatformsWithCampaign(cm);
        }
        private static UnitData TryGetUnitData(string unitPrefab)
        {
            if (string.IsNullOrEmpty(unitPrefab) || EngagementManager.instance == null || EngagementManager.instance.unitDataDictionary == null)
            {
                return null;
            }
            UnitData data;
            if (EngagementManager.instance.unitDataDictionary.TryGetValue(unitPrefab, out data))
            {
                return data;
            }
            return null;
        }

        private static bool IsCarrierData(UnitData shipData)
        {
            if (shipData == null)
            {
                return false;
            }
            return shipData.unitSubtype == UnitSubType.Aircraft_Carrier || shipData.unitSubtype == UnitSubType.Light_Carrier;
        }

        private static bool IsAviationShip(UnitData shipData)
        {
            if (shipData == null)
            {
                return false;
            }
            if (IsCarrierData(shipData))
            {
                return true;
            }
            if (GetUnitMetadata(shipData).canRecoverSeaplanes || GetUnitMetadata(shipData).hangarCapacityOverride > 0)
            {
                return true;
            }
            return shipData.aircraftOnBoard != null && shipData.aircraftOnBoard.Count > 0;
        }

        private static int ResolveShipCapacity(UnitData shipData)
        {
            if (shipData == null)
            {
                return 0;
            }
            if (GetUnitMetadata(shipData).hangarCapacityOverride > 0)
            {
                return GetUnitMetadata(shipData).hangarCapacityOverride;
            }
            return SumInts(shipData.aircraftTotal);
        }

        private static string ResolveShipDisplayName(MobileMapObject mmo, int shipIndex, UnitData shipData)
        {
            if (mmo != null && mmo.unitDisplayNames != null && shipIndex >= 0 && shipIndex < mmo.unitDisplayNames.Count && !string.IsNullOrEmpty(mmo.unitDisplayNames[shipIndex]))
            {
                return mmo.unitDisplayNames[shipIndex];
            }
            if (shipData != null && !string.IsNullOrEmpty(shipData.unitName))
            {
                return shipData.unitName;
            }
            return (mmo != null && mmo.unitPrefabs != null && shipIndex >= 0 && shipIndex < mmo.unitPrefabs.Count) ? mmo.unitPrefabs[shipIndex] : string.Empty;
        }

        private static MobileMapObject FindPlayerShip(CampaignManager cm, string unitPrefab, int unitInstance, out int shipIndex)
        {
            shipIndex = -1;
            if (cm == null || cm.playerMobile == null)
            {
                return null;
            }
            for (int i = 0; i < cm.playerMobile.Count; i++)
            {
                GameObjectAnimator goa = cm.playerMobile[i];
                if (goa == null || goa.mobileMapObject == null)
                {
                    continue;
                }
                MobileMapObject mmo = goa.mobileMapObject;
                if (mmo.currentFaction != 0 || mmo.type != 0 || mmo.unitPrefabs == null || mmo.unitInstances == null)
                {
                    continue;
                }
                int count = Math.Min(mmo.unitPrefabs.Count, mmo.unitInstances.Count);
                for (int s = 0; s < count; s++)
                {
                    if (string.Equals(mmo.unitPrefabs[s], unitPrefab, StringComparison.Ordinal) && mmo.unitInstances[s] == unitInstance)
                    {
                        shipIndex = s;
                        return mmo;
                    }
                }
            }
            return null;
        }

        private static MapLocation FindPlayerAirfield(CampaignManager cm, string locationId)
        {
            if (cm == null || cm.landMapLocations == null || string.IsNullOrEmpty(locationId))
            {
                return null;
            }
            for (int i = 0; i < cm.landMapLocations.Count; i++)
            {
                MapLocation ml = cm.landMapLocations[i];
                if (ml != null && string.Equals(ml.locationID, locationId, StringComparison.Ordinal))
                {
                    return ml;
                }
            }
            return null;
        }

        private static int SumInts(List<int> list)
        {
            int sum = 0;
            if (list != null)
            {
                for (int i = 0; i < list.Count; i++)
                {
                    if (list[i] > 0)
                    {
                        sum += list[i];
                    }
                }
            }
            return sum;
        }

        private static float ParseCooldownSeconds(string raw)
        {
            if (string.IsNullOrEmpty(raw))
            {
                return 0f;
            }
            string first = raw.Split(new char[] { '|' })[0];
            float val;
            if (float.TryParse(first, NumberStyles.Float, CultureInfo.InvariantCulture, out val) && val > 0f)
            {
                return val;
            }
            return 0f;
        }

        // Native recapture starts a new garrison; keep receipts for previously owned in-transit work.
        // Never project these while a platform is enemy controlled.
        private static void RestoreRecaptured(AirPlatformRoster existing,AirPlatformRoster snap) {
            existing.entries=snap.entries;
            foreach(CampaignAirTask task in StaticLedger.ActiveTasks) {
                if(!CampaignAirQueue.Ours(task)||task.homePlatformId!=existing.platformId)continue;
                AirInventoryEntry e=existing.GetOrCreateEntry(task.aircraftPrefab);
                e.campaignManaged=true;e.nativeSnapshotValid=false;
                if(CampaignAirQueue.BeforeTakeoff(task))e.launchingCount+=task.count;
                else if(CampaignAirQueue.Flying(task))e.inFlightCount+=task.count;
                else if(task.Phase==AirTaskPhase.Recovering)e.recoveringCount+=task.count;
                else if(task.Phase==AirTaskPhase.Rearming)e.rearmingCount+=task.count;
            }
        }

        private static int SaturatedDelta(int count,int current,int previous,int floor) {
            long n = (long)count + current - previous;
            return (int)Math.Min(int.MaxValue, Math.Max(floor,n));
        }

        private static void TrackProjection(AirInventoryEntry e,int ready,int launching,int air) {
            if (e==null || !e.campaignManaged) return;
            e.nativeReady=ready; e.nativeLaunching=launching; e.nativeAir=air; e.nativeSnapshotValid=true;
        }

        private static void ReconcileNativeSlots(AirPlatformRoster existing, AirPlatformRoster nativeSnap, List<string> nativePrefabs)
        {
            if (existing == null || nativeSnap == null || nativePrefabs == null || nativePrefabs.Count == 0)
            {
                return;
            }

            HashSet<string> handled = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < nativePrefabs.Count; i++)
            {
                string prefab = nativePrefabs[i];
                if (string.IsNullOrEmpty(prefab) || !handled.Add(prefab))
                {
                    continue;
                }

                AirInventoryEntry cur = existing.GetEntry(prefab);
                if (cur != null && cur.campaignManaged) {
                    AirInventoryEntry ns = nativeSnap.GetEntry(prefab);
                    int nr = ns == null ? 0 : ns.readyCount, nf = ns == null ? 0 : ns.inFlightCount, nl = ns == null ? 0 : ns.launchingCount;
                    if (!restoreManaged && cur.nativeSnapshotValid) {
                        int pend, air, rec, arm;
                        CampaignAirQueue.Claimed(StaticLedger, existing.platformId, prefab, out pend,out air,out rec,out arm);
                        cur.readyCount = SaturatedDelta(cur.readyCount,nr,cur.nativeReady,0);
                        cur.inFlightCount = SaturatedDelta(cur.inFlightCount,nf,cur.nativeAir,air);
                        cur.launchingCount = SaturatedDelta(cur.launchingCount,nl,cur.nativeLaunching,pend);
                    }
                    TrackProjection(cur,nr,nl,nf);
                    continue;
                }
                if (StaticLedger.HasActiveTaskFor(existing.platformId, prefab) ||
                    (cur != null && (cur.rearmingCount > 0 || cur.recoveringCount > 0)))
                {
                    continue;
                }

                AirInventoryEntry nat = nativeSnap.GetEntry(prefab);
                int natReady = nat != null ? nat.readyCount : 0;
                int natLaunching = nat != null ? nat.launchingCount : 0;
                int natInFlight = nat != null ? nat.inFlightCount : 0;

                if (natReady > 0 || natLaunching > 0 || natInFlight > 0)
                {
                    AirInventoryEntry target = cur ?? existing.GetOrCreateEntry(prefab);
                    target.readyCount = natReady;
                    target.launchingCount = natLaunching;
                    target.inFlightCount = natInFlight;
                }
                else if (cur != null)
                {
                    cur.readyCount = 0;
                    cur.launchingCount = 0;
                    cur.inFlightCount = 0;
                }
            }

            existing.PruneEmptyEntries();
        }

        [Serializable]
        private sealed class SaveSchemaProbe
        {
            public int schemaVersion = 0;
            public SaveSchemaProbe() { }
        }

        private static bool TryReadSchemaVersion(string json, out int schemaVersion)
        {
            schemaVersion = 0;
            if (string.IsNullOrEmpty(json)) return false;
            try
            {
                // Deserialize only the top-level version; do not interpret the rest of a future schema.
                SaveSchemaProbe probe = JsonUtility.FromJson<SaveSchemaProbe>(json);
                if (probe == null) return false;
                schemaVersion = probe.schemaVersion;
                return schemaVersion > 0;
            }
            catch (Exception)
            {
                return false;
            }
        }
    }
}
