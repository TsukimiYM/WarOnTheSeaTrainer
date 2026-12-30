using System;
using System.Collections.Generic;
using System.Globalization;

namespace WotsAirOps
{
    public enum AirPlatformKind
    {
        Unknown = 0,
        Carrier = 1,
        SeaplaneShip = 2,
        Airfield = 3
    }

    public enum AircraftCategory
    {
        Unspecified = 0,
        Carrier = 1,
        Land = 2,
        Seaplane = 3
    }

    [Flags]
    public enum AirOpsBlockReason
    {
        None = 0,
        AirfieldBombarded = 1 << 0,
        ShipOnFire = 1 << 1,
        SevereList = 1 << 2,
        DeckDamaged = 1 << 3,
        PlatformDestroyed = 1 << 4,
        Weather = 1 << 5,
        NightOps = 1 << 6,
        ManualOverride = 1 << 7
    }

    public enum AirTaskPhase
    {
        Preparing = 0,
        Launching = 1,
        Recovering = 2,
        Rearming = 3,
        Transferring = 4,
        Airborne = 5
    }

    public static class AirPlatformId
    {
        public const string ShipPrefix = "ship:";
        public const string AirfieldPrefix = "airfield:";

        public static string ForShip(string unitPrefab, int unitInstance)
        {
            string safePrefab = unitPrefab ?? string.Empty;
            return ShipPrefix + safePrefab + ":" + unitInstance.ToString(CultureInfo.InvariantCulture);
        }

        public static string ForAirfield(string locationId)
        {
            string safeId = locationId ?? string.Empty;
            return AirfieldPrefix + safeId;
        }

        public static bool IsShip(string platformId)
        {
            return !string.IsNullOrEmpty(platformId) && platformId.StartsWith(ShipPrefix, StringComparison.Ordinal);
        }

        public static bool IsAirfield(string platformId)
        {
            return !string.IsNullOrEmpty(platformId) && platformId.StartsWith(AirfieldPrefix, StringComparison.Ordinal);
        }

        public static bool TryParseShip(string platformId, out string unitPrefab, out int unitInstance)
        {
            unitPrefab = string.Empty;
            unitInstance = -1;
            if (!IsShip(platformId))
            {
                return false;
            }
            string remainder = platformId.Substring(ShipPrefix.Length);
            int lastColon = remainder.LastIndexOf(':');
            if (lastColon <= 0 || lastColon >= remainder.Length - 1)
            {
                return false;
            }
            string prefabPart = remainder.Substring(0, lastColon);
            string instancePart = remainder.Substring(lastColon + 1);
            int parsed;
            if (!int.TryParse(instancePart, NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed))
            {
                return false;
            }
            unitPrefab = prefabPart;
            unitInstance = parsed;
            return true;
        }

        public static bool TryParseAirfield(string platformId, out string locationId)
        {
            locationId = string.Empty;
            if (!IsAirfield(platformId))
            {
                return false;
            }
            string id = platformId.Substring(AirfieldPrefix.Length);
            if (string.IsNullOrEmpty(id))
            {
                return false;
            }
            locationId = id;
            return true;
        }
    }

    [Serializable]
    public class AirOpsLockoutEntry
    {
        public int reasonMask;
        public bool blocksLaunch;
        public bool blocksRecovery;
        public float remainingSeconds = -1f;
        public string note = string.Empty;

        public AirOpsBlockReason Reason
        {
            get { return (AirOpsBlockReason)this.reasonMask; }
            set { this.reasonMask = (int)value; }
        }

        public bool IsTimed
        {
            get { return this.remainingSeconds >= 0f; }
        }
    }

    [Serializable]
    public class AirOpsLockoutState
    {
        public List<AirOpsLockoutEntry> entries = new List<AirOpsLockoutEntry>();

        public void Normalize()
        {
            if (this.entries == null)
            {
                this.entries = new List<AirOpsLockoutEntry>();
            }
            for (int i = this.entries.Count - 1; i >= 0; i--)
            {
                AirOpsLockoutEntry entry = this.entries[i];
                if (entry == null || entry.reasonMask == 0 || (!entry.blocksLaunch && !entry.blocksRecovery))
                {
                    this.entries.RemoveAt(i);
                }
                else if (entry.note == null)
                {
                    entry.note = string.Empty;
                }
            }
        }

        public AirOpsBlockReason GetActiveLaunchBlocks()
        {
            AirOpsBlockReason mask = AirOpsBlockReason.None;
            if (this.entries == null)
            {
                return mask;
            }
            for (int i = 0; i < this.entries.Count; i++)
            {
                AirOpsLockoutEntry entry = this.entries[i];
                if (entry != null && entry.blocksLaunch)
                {
                    mask |= entry.Reason;
                }
            }
            return mask;
        }

        public AirOpsBlockReason GetActiveRecoveryBlocks()
        {
            AirOpsBlockReason mask = AirOpsBlockReason.None;
            if (this.entries == null)
            {
                return mask;
            }
            for (int i = 0; i < this.entries.Count; i++)
            {
                AirOpsLockoutEntry entry = this.entries[i];
                if (entry != null && entry.blocksRecovery)
                {
                    mask |= entry.Reason;
                }
            }
            return mask;
        }

        public void SetBlock(AirOpsBlockReason reason, bool blockLaunch, bool blockRecovery, float durationSeconds = -1f, string note = "")
        {
            if (reason == AirOpsBlockReason.None || (!blockLaunch && !blockRecovery))
            {
                return;
            }
            this.Normalize();
            int rawMask = (int)reason;
            for (int i = 0; i < this.entries.Count; i++)
            {
                AirOpsLockoutEntry existing = this.entries[i];
                if (existing.reasonMask == rawMask)
                {
                    existing.blocksLaunch = existing.blocksLaunch || blockLaunch;
                    existing.blocksRecovery = existing.blocksRecovery || blockRecovery;
                    if (durationSeconds < 0f || existing.remainingSeconds < 0f)
                    {
                        existing.remainingSeconds = -1f;
                    }
                    else if (durationSeconds > existing.remainingSeconds)
                    {
                        existing.remainingSeconds = durationSeconds;
                    }
                    if (!string.IsNullOrEmpty(note))
                    {
                        existing.note = note;
                    }
                    return;
                }
            }
            AirOpsLockoutEntry created = new AirOpsLockoutEntry();
            created.reasonMask = rawMask;
            created.blocksLaunch = blockLaunch;
            created.blocksRecovery = blockRecovery;
            created.remainingSeconds = durationSeconds;
            created.note = note ?? string.Empty;
            this.entries.Add(created);
        }

        public void ClearBlock(AirOpsBlockReason reason, bool clearLaunch = true, bool clearRecovery = true)
        {
            if (reason == AirOpsBlockReason.None || this.entries == null)
            {
                return;
            }
            int clearMask = (int)reason;
            for (int i = this.entries.Count - 1; i >= 0; i--)
            {
                AirOpsLockoutEntry entry = this.entries[i];
                if (entry == null)
                {
                    this.entries.RemoveAt(i);
                    continue;
                }
                if ((entry.reasonMask & clearMask) != 0)
                {
                    if (clearLaunch)
                    {
                        entry.blocksLaunch = false;
                    }
                    if (clearRecovery)
                    {
                        entry.blocksRecovery = false;
                    }
                    if (!entry.blocksLaunch && !entry.blocksRecovery)
                    {
                        this.entries.RemoveAt(i);
                    }
                }
            }
        }

        public void Tick(float deltaSeconds)
        {
            if (deltaSeconds <= 0f || this.entries == null)
            {
                return;
            }
            for (int i = this.entries.Count - 1; i >= 0; i--)
            {
                AirOpsLockoutEntry entry = this.entries[i];
                if (entry == null)
                {
                    this.entries.RemoveAt(i);
                    continue;
                }
                if (entry.remainingSeconds >= 0f)
                {
                    entry.remainingSeconds -= deltaSeconds;
                    if (entry.remainingSeconds <= 0f)
                    {
                        this.entries.RemoveAt(i);
                    }
                }
            }
        }

        public AirOpsLockoutState Clone()
        {
            AirOpsLockoutState copy = new AirOpsLockoutState();
            if (this.entries != null)
            {
                for (int i = 0; i < this.entries.Count; i++)
                {
                    AirOpsLockoutEntry src = this.entries[i];
                    if (src == null)
                    {
                        continue;
                    }
                    AirOpsLockoutEntry dst = new AirOpsLockoutEntry();
                    dst.reasonMask = src.reasonMask;
                    dst.blocksLaunch = src.blocksLaunch;
                    dst.blocksRecovery = src.blocksRecovery;
                    dst.remainingSeconds = src.remainingSeconds;
                    dst.note = src.note ?? string.Empty;
                    copy.entries.Add(dst);
                }
            }
            return copy;
        }
    }

    [Serializable]
    public class AirInventoryEntry
    {
        public string aircraftPrefab = string.Empty;
        public int readyCount;
        public int rearmingCount;
        public int launchingCount;
        public int inFlightCount;
        public int recoveringCount;
        // Side-table snapshots, not native Unity fields. A zero-stock managed slot is significant.
        public bool campaignManaged;
        public bool nativeSnapshotValid;
        public int nativeReady, nativeLaunching, nativeAir;

        public int OnBoardCount
        {
            get { return this.readyCount + this.rearmingCount + this.launchingCount + this.recoveringCount; }
        }

        public int TotalCommitted
        {
            get { return this.readyCount + this.rearmingCount + this.launchingCount + this.inFlightCount + this.recoveringCount; }
        }

        public AirInventoryEntry Clone()
        {
            AirInventoryEntry copy = new AirInventoryEntry();
            copy.aircraftPrefab = this.aircraftPrefab ?? string.Empty;
            copy.readyCount = this.readyCount;
            copy.rearmingCount = this.rearmingCount;
            copy.launchingCount = this.launchingCount;
            copy.inFlightCount = this.inFlightCount;
            copy.recoveringCount = this.recoveringCount;
            copy.campaignManaged = campaignManaged; copy.nativeSnapshotValid = nativeSnapshotValid;
            copy.nativeReady = nativeReady; copy.nativeLaunching = nativeLaunching; copy.nativeAir = nativeAir;
            return copy;
        }
    }

    [Serializable]
    public class AirPlatformRoster
    {
        public string platformId = string.Empty;
        public string displayName = string.Empty;
        public int platformKind;
        public int maxCapacity;
        public float deckCooldownSeconds;
        public bool isOperational = true;
        public List<string> blacklistOverride = new List<string>();
        public AirOpsLockoutState lockout = new AirOpsLockoutState();
        public List<AirInventoryEntry> entries = new List<AirInventoryEntry>();

        public AirPlatformKind Kind
        {
            get { return (AirPlatformKind)this.platformKind; }
            set { this.platformKind = (int)value; }
        }

        public void Normalize()
        {
            if (this.platformId == null) this.platformId = string.Empty;
            if (this.displayName == null) this.displayName = string.Empty;
            if (this.blacklistOverride == null) this.blacklistOverride = new List<string>();
            if (this.lockout == null) this.lockout = new AirOpsLockoutState();
            this.lockout.Normalize();
            if (this.entries == null) this.entries = new List<AirInventoryEntry>();
            for (int i = this.entries.Count - 1; i >= 0; i--)
            {
                AirInventoryEntry entry = this.entries[i];
                if (entry == null || string.IsNullOrEmpty(entry.aircraftPrefab))
                {
                    this.entries.RemoveAt(i);
                }
            }
        }

        public AirInventoryEntry GetEntry(string aircraftPrefab)
        {
            if (string.IsNullOrEmpty(aircraftPrefab) || this.entries == null)
            {
                return null;
            }
            for (int i = 0; i < this.entries.Count; i++)
            {
                if (string.Equals(this.entries[i].aircraftPrefab, aircraftPrefab, StringComparison.Ordinal))
                {
                    return this.entries[i];
                }
            }
            return null;
        }

        public AirInventoryEntry GetOrCreateEntry(string aircraftPrefab)
        {
            if (this.entries == null)
            {
                this.entries = new List<AirInventoryEntry>();
            }
            AirInventoryEntry existing = this.GetEntry(aircraftPrefab);
            if (existing != null)
            {
                return existing;
            }
            AirInventoryEntry created = new AirInventoryEntry();
            created.aircraftPrefab = aircraftPrefab;
            this.entries.Add(created);
            return created;
        }

        public int TotalCommittedCount()
        {
            int sum = 0;
            if (this.entries != null)
            {
                for (int i = 0; i < this.entries.Count; i++)
                {
                    sum += this.entries[i].TotalCommitted;
                }
            }
            return sum;
        }

        public int TotalReadyCount()
        {
            int sum = 0;
            if (this.entries != null)
            {
                for (int i = 0; i < this.entries.Count; i++)
                {
                    sum += this.entries[i].readyCount;
                }
            }
            return sum;
        }

        public int TotalInFlightCount()
        {
            int sum = 0;
            if (this.entries != null)
            {
                for (int i = 0; i < this.entries.Count; i++)
                {
                    sum += this.entries[i].inFlightCount;
                }
            }
            return sum;
        }

        public int FreeCapacity()
        {
            int free = this.maxCapacity - this.TotalCommittedCount();
            return free > 0 ? free : 0;
        }

        public void PruneEmptyEntries()
        {
            if (this.entries == null)
            {
                return;
            }
            for (int i = this.entries.Count - 1; i >= 0; i--)
            {
                if (this.entries[i] == null || (!this.entries[i].campaignManaged && this.entries[i].TotalCommitted <= 0))
                {
                    this.entries.RemoveAt(i);
                }
            }
        }

        public AirPlatformRoster Clone()
        {
            AirPlatformRoster copy = new AirPlatformRoster();
            copy.platformId = this.platformId ?? string.Empty;
            copy.displayName = this.displayName ?? string.Empty;
            copy.platformKind = this.platformKind;
            copy.maxCapacity = this.maxCapacity;
            copy.deckCooldownSeconds = this.deckCooldownSeconds;
            copy.isOperational = this.isOperational;
            copy.blacklistOverride = this.blacklistOverride != null ? new List<string>(this.blacklistOverride) : new List<string>();
            copy.lockout = this.lockout != null ? this.lockout.Clone() : new AirOpsLockoutState();
            copy.entries = new List<AirInventoryEntry>();
            if (this.entries != null)
            {
                for (int i = 0; i < this.entries.Count; i++)
                {
                    if (this.entries[i] != null)
                    {
                        copy.entries.Add(this.entries[i].Clone());
                    }
                }
            }
            return copy;
        }
    }

    // Pure campaign bookkeeping: all aircraft in a slice started together and
    // each occupies one servicing slot until its countdown completes.
    [Serializable]
    public class GroundWorkSlice
    {
        public int count;
        public float totalSeconds, remainingSeconds;
        public GroundWorkSlice Clone() { return new GroundWorkSlice { count=count, totalSeconds=totalSeconds, remainingSeconds=remainingSeconds }; }
    }

    [Serializable]
    public class CampaignAirTask
    {
        public long deckTicket;
        public string waveId = string.Empty;
        public string taskId = string.Empty;
        public string sourcePlatformId = string.Empty;
        public string targetPlatformId = string.Empty;
        public string aircraftPrefab = string.Empty;
        public int count;
        public List<int> payloadIndexes = new List<int>();
        public int phase;
        public float remainingSeconds;
        public float totalSeconds;
        public string boundMobileKey = string.Empty;
        // Scheme 4, independently serialized; no fields on any host Unity type.
        public bool groundScheduled, deckClaimed;
        public int groundCompleted;
        public List<GroundWorkSlice> groundSlices = new List<GroundWorkSlice>();
        public bool stagedControls, launchOrdered, nativeBound;
        public float nativeSpawnHeight;
        public string homePlatformId = string.Empty;
        public float startX, startY, endX, endY;
        // Explicit map token position; older schema-2 saves omit it and migrate from their prior leg.
        public bool hasMapPosition;
        public float mapX, mapY;
        public string waitReason = string.Empty;
        public string presetLabel = string.Empty;

        public AirTaskPhase Phase
        {
            get { return (AirTaskPhase)this.phase; }
            set { this.phase = (int)value; }
        }

        public CampaignAirTask Clone()
        {
            CampaignAirTask copy = new CampaignAirTask();
            copy.deckTicket=deckTicket; copy.waveId=this.waveId;copy.taskId = this.taskId ?? string.Empty;
            copy.sourcePlatformId = this.sourcePlatformId ?? string.Empty;
            copy.targetPlatformId = this.targetPlatformId ?? string.Empty;
            copy.aircraftPrefab = this.aircraftPrefab ?? string.Empty;
            copy.count = this.count;
            copy.payloadIndexes = this.payloadIndexes != null ? new List<int>(this.payloadIndexes) : new List<int>();
            copy.phase = this.phase;
            copy.remainingSeconds = this.remainingSeconds;
            copy.totalSeconds = this.totalSeconds;
            copy.groundScheduled=groundScheduled;copy.deckClaimed=deckClaimed;copy.groundCompleted=groundCompleted;
            copy.groundSlices=groundSlices==null?null:groundSlices.ConvertAll(x=>x==null?null:x.Clone());
            copy.stagedControls=stagedControls; copy.launchOrdered=launchOrdered; copy.nativeBound=nativeBound; copy.nativeSpawnHeight=nativeSpawnHeight;
            copy.boundMobileKey = this.boundMobileKey ?? string.Empty;
            copy.homePlatformId = homePlatformId ?? string.Empty;
            copy.startX = startX; copy.startY = startY; copy.endX = endX; copy.endY = endY;
            copy.hasMapPosition = hasMapPosition; copy.mapX = mapX; copy.mapY = mapY;
            copy.waitReason = waitReason ?? string.Empty; copy.presetLabel=presetLabel ?? string.Empty;
            return copy;
        }
    }

    [Serializable]
    public class AirOpsCampaignSavePayload
    {
        public const int CurrentSchemaVersion = 4;

        public int schemaVersion = CurrentSchemaVersion;
        public bool migratedFromLegacy;
        public int nextTaskSeq = 1;
        public List<AirPlatformRoster> platforms = new List<AirPlatformRoster>();
        public List<CampaignAirTask> activeTasks = new List<CampaignAirTask>();

        public void Normalize()
        {
            if (this.nextTaskSeq < 1) this.nextTaskSeq = 1;
            if (this.platforms == null) this.platforms = new List<AirPlatformRoster>();
            if (this.activeTasks == null) this.activeTasks = new List<CampaignAirTask>();
            for (int i = this.platforms.Count - 1; i >= 0; i--)
            {
                if (this.platforms[i] == null || string.IsNullOrEmpty(this.platforms[i].platformId))
                {
                    this.platforms.RemoveAt(i);
                }
                else
                {
                    this.platforms[i].Normalize();
                }
            }
            for (int j = this.activeTasks.Count - 1; j >= 0; j--)
            {
                if (this.activeTasks[j] == null)
                {
                    this.activeTasks.RemoveAt(j);
                }
                else if (this.activeTasks[j].payloadIndexes == null)
                {
                    this.activeTasks[j].payloadIndexes = new List<int>();
                }
            }
        }
    }
}
