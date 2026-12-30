using System;
using System.Collections.Generic;
using System.Globalization;

namespace WotsAirOps
{
    public class AirOpsLedger
    {
        private readonly Dictionary<string, AirPlatformRoster> platformsById = new Dictionary<string, AirPlatformRoster>(StringComparer.Ordinal);
        private readonly List<string> platformOrder = new List<string>();
        private readonly List<CampaignAirTask> activeTasks = new List<CampaignAirTask>();
        private int nextTaskSeq = 1;
        private bool migratedFromLegacy;

        public bool MigratedFromLegacy
        {
            get { return this.migratedFromLegacy; }
            set { this.migratedFromLegacy = value; }
        }

        public int PlatformCount
        {
            get { return this.platformOrder.Count; }
        }

        public IList<CampaignAirTask> ActiveTasks
        {
            get { return this.activeTasks; }
        }

        public bool HasActiveTaskFor(string platformId, string aircraftPrefab)
        {
            if (string.IsNullOrEmpty(platformId) || string.IsNullOrEmpty(aircraftPrefab))
            {
                return false;
            }
            for (int i = 0; i < this.activeTasks.Count; i++)
            {
                CampaignAirTask task = this.activeTasks[i];
                if (task == null)
                {
                    continue;
                }
                if (string.Equals(task.aircraftPrefab, aircraftPrefab, StringComparison.Ordinal) &&
                    (string.Equals(task.sourcePlatformId, platformId, StringComparison.Ordinal) ||
                     string.Equals(task.targetPlatformId, platformId, StringComparison.Ordinal)))
                {
                    return true;
                }
            }
            return false;
        }

        public void Clear()
        {
            this.platformsById.Clear();
            this.platformOrder.Clear();
            this.activeTasks.Clear();
            this.nextTaskSeq = 1;
            this.migratedFromLegacy = false;
        }

        public string AllocateTaskId(string prefix = "task")
        {
            HashSet<string> used = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < this.activeTasks.Count; i++)
            {
                CampaignAirTask task = this.activeTasks[i];
                if (task != null && !string.IsNullOrEmpty(task.taskId)) used.Add(task.taskId);
            }
            if (this.nextTaskSeq <= 0) this.nextTaskSeq = 1;
            // At most used.Count + 1 candidates are needed; wrap before integer overflow.
            string id;
            do
            {
                id = (prefix ?? "task") + "_" + this.nextTaskSeq.ToString(CultureInfo.InvariantCulture);
                this.nextTaskSeq = this.nextTaskSeq == int.MaxValue ? 1 : this.nextTaskSeq + 1;
            } while (used.Contains(id));
            return id;
        }

        public void UpsertPlatform(AirPlatformRoster roster)
        {
            if (roster == null || string.IsNullOrEmpty(roster.platformId))
            {
                return;
            }
            roster.Normalize();
            if (!this.platformsById.ContainsKey(roster.platformId))
            {
                this.platformOrder.Add(roster.platformId);
            }
            this.platformsById[roster.platformId] = roster;
        }

        public bool RemovePlatform(string platformId)
        {
            if (string.IsNullOrEmpty(platformId))
            {
                return false;
            }
            if (!this.platformsById.Remove(platformId))
            {
                return false;
            }
            this.platformOrder.Remove(platformId);
            return true;
        }

        public bool TryGetPlatform(string platformId, out AirPlatformRoster roster)
        {
            roster = null;
            if (string.IsNullOrEmpty(platformId))
            {
                return false;
            }
            return this.platformsById.TryGetValue(platformId, out roster);
        }

        public List<AirPlatformRoster> GetAllPlatforms()
        {
            List<AirPlatformRoster> result = new List<AirPlatformRoster>(this.platformOrder.Count);
            CopyPlatformsTo(result);
            return result;
        }

        // Allow renderers to reuse their snapshot buffer without exposing ledger order.
        public void CopyPlatformsTo(List<AirPlatformRoster> result)
        {
            if (result == null) throw new ArgumentNullException("result");
            result.Clear();
            for (int i = 0; i < this.platformOrder.Count; i++)
            {
                AirPlatformRoster roster;
                if (this.platformsById.TryGetValue(this.platformOrder[i], out roster))
                    result.Add(roster);
            }
        }

        public void SetInitialStock(string platformId, string aircraftPrefab, int readyCount, int inFlightCount = 0)
        {
            AirPlatformRoster roster;
            if (!this.TryGetPlatform(platformId, out roster) || string.IsNullOrEmpty(aircraftPrefab))
            {
                return;
            }
            if (readyCount < 0) readyCount = 0;
            if (inFlightCount < 0) inFlightCount = 0;
            if (readyCount == 0 && inFlightCount == 0)
            {
                return;
            }
            AirInventoryEntry entry = roster.GetOrCreateEntry(aircraftPrefab);
            entry.readyCount = readyCount;
            entry.inFlightCount = inFlightCount;
            if (roster.TotalCommittedCount() > roster.maxCapacity)
            {
                roster.maxCapacity = roster.TotalCommittedCount();
            }
        }

        public AirOpsDecision TryTransferImmediate(
            string sourcePlatformId,
            string targetPlatformId,
            PlatformSpec targetSpec,
            AircraftSpec aircraft,
            int count,
            AirOpsContext sourceContext,
            AirOpsContext targetContext)
        {
            if (count <= 0)
            {
                return AirOpsDecision.Deny("INVALID_COUNT");
            }
            if (string.Equals(sourcePlatformId, targetPlatformId, StringComparison.Ordinal))
            {
                return AirOpsDecision.Deny("SAME_PLATFORM");
            }
            AirPlatformRoster source;
            if (!this.TryGetPlatform(sourcePlatformId, out source))
            {
                return AirOpsDecision.Deny("SOURCE_NOT_FOUND", AirOpsBlockReason.PlatformDestroyed);
            }
            if (!source.isOperational || sourceContext.platformDestroyed)
            {
                return AirOpsDecision.Deny("SOURCE_NOT_OPERATIONAL", AirOpsBlockReason.PlatformDestroyed);
            }
            AirInventoryEntry srcEntry = source.GetEntry(aircraft.prefab);
            if (srcEntry == null || srcEntry.readyCount < count)
            {
                return AirOpsDecision.Deny("INSUFFICIENT_READY_AIRCRAFT");
            }
            AirPlatformRoster target;
            if (!this.TryGetPlatform(targetPlatformId, out target))
            {
                return AirOpsDecision.Deny("TARGET_NOT_FOUND", AirOpsBlockReason.PlatformDestroyed);
            }
            AirOpsDecision accept = AirOpsRules.CanAcceptAircraft(target, targetSpec, aircraft, count, targetContext, false, false);
            if (!accept.allowed)
            {
                return accept;
            }

            srcEntry.readyCount -= count;
            AirInventoryEntry dstEntry = target.GetOrCreateEntry(aircraft.prefab);
            dstEntry.readyCount += count;
            source.PruneEmptyEntries();
            return AirOpsDecision.Ok();
        }

        public AirOpsDecision TryReserveForLaunch(string sourcePlatformId, string aircraftPrefab, int count, AirOpsContext sourceContext)
        {
            if (count <= 0)
            {
                return AirOpsDecision.Deny("INVALID_COUNT");
            }
            AirPlatformRoster source;
            if (!this.TryGetPlatform(sourcePlatformId, out source))
            {
                return AirOpsDecision.Deny("SOURCE_NOT_FOUND", AirOpsBlockReason.PlatformDestroyed);
            }
            AirOpsDecision launchCheck = AirOpsRules.CanLaunchFromPlatform(source, sourceContext);
            if (!launchCheck.allowed)
            {
                return launchCheck;
            }
            AirInventoryEntry entry = source.GetEntry(aircraftPrefab);
            if (entry == null || entry.readyCount < count)
            {
                return AirOpsDecision.Deny("INSUFFICIENT_READY_AIRCRAFT");
            }
            entry.readyCount -= count;
            entry.launchingCount += count;
            return AirOpsDecision.Ok();
        }

        public AirOpsDecision CommitLaunched(string sourcePlatformId, string aircraftPrefab, int count)
        {
            if (count <= 0)
            {
                return AirOpsDecision.Deny("INVALID_COUNT");
            }
            AirPlatformRoster source;
            if (!this.TryGetPlatform(sourcePlatformId, out source))
            {
                return AirOpsDecision.Deny("SOURCE_NOT_FOUND");
            }
            AirInventoryEntry entry = source.GetEntry(aircraftPrefab);
            if (entry == null || entry.launchingCount < count)
            {
                return AirOpsDecision.Deny("INSUFFICIENT_LAUNCHING_AIRCRAFT");
            }
            entry.launchingCount -= count;
            entry.inFlightCount += count;
            return AirOpsDecision.Ok();
        }

        public AirOpsDecision CancelLaunchReservation(string sourcePlatformId, string aircraftPrefab, int count)
        {
            if (count <= 0)
            {
                return AirOpsDecision.Deny("INVALID_COUNT");
            }
            AirPlatformRoster source;
            if (!this.TryGetPlatform(sourcePlatformId, out source))
            {
                return AirOpsDecision.Deny("SOURCE_NOT_FOUND");
            }
            AirInventoryEntry entry = source.GetEntry(aircraftPrefab);
            if (entry == null || entry.launchingCount < count)
            {
                return AirOpsDecision.Deny("INSUFFICIENT_LAUNCHING_AIRCRAFT");
            }
            entry.launchingCount -= count;
            entry.readyCount += count;
            return AirOpsDecision.Ok();
        }

        // Airborne rebase rule: reassign HomeBase while airborne without crediting readyCount prematurely.
        public AirOpsDecision TryRebaseInFlight(
            string oldHomePlatformId,
            string newHomePlatformId,
            PlatformSpec newHomeSpec,
            AircraftSpec aircraft,
            int count,
            AirOpsContext newHomeContext)
        {
            if (count <= 0)
            {
                return AirOpsDecision.Deny("INVALID_COUNT");
            }
            if (string.Equals(oldHomePlatformId, newHomePlatformId, StringComparison.Ordinal))
            {
                return AirOpsDecision.Deny("SAME_PLATFORM");
            }
            AirPlatformRoster oldHome;
            if (!this.TryGetPlatform(oldHomePlatformId, out oldHome))
            {
                return AirOpsDecision.Deny("SOURCE_NOT_FOUND");
            }
            AirInventoryEntry oldEntry = oldHome.GetEntry(aircraft.prefab);
            if (oldEntry == null || oldEntry.inFlightCount < count)
            {
                return AirOpsDecision.Deny("INSUFFICIENT_INFLIGHT_AIRCRAFT");
            }
            AirPlatformRoster newHome;
            if (!this.TryGetPlatform(newHomePlatformId, out newHome))
            {
                return AirOpsDecision.Deny("TARGET_NOT_FOUND", AirOpsBlockReason.PlatformDestroyed);
            }
            AirOpsDecision accept = AirOpsRules.CanAcceptAircraft(newHome, newHomeSpec, aircraft, count, newHomeContext, false, false);
            if (!accept.allowed)
            {
                return accept;
            }

            oldEntry.inFlightCount -= count;
            AirInventoryEntry newEntry = newHome.GetOrCreateEntry(aircraft.prefab);
            newEntry.inFlightCount += count;
            oldHome.PruneEmptyEntries();
            return AirOpsDecision.Ok();
        }

        public AirOpsDecision TryBeginRecovery(
            string hostPlatformId,
            PlatformSpec hostSpec,
            AircraftSpec aircraft,
            int count,
            AirOpsContext hostContext)
        {
            if (count <= 0)
            {
                return AirOpsDecision.Deny("INVALID_COUNT");
            }
            AirPlatformRoster host;
            if (!this.TryGetPlatform(hostPlatformId, out host))
            {
                return AirOpsDecision.Deny("TARGET_NOT_FOUND", AirOpsBlockReason.PlatformDestroyed);
            }
            AirInventoryEntry entry = host.GetEntry(aircraft.prefab);
            if (entry == null || entry.inFlightCount < count)
            {
                return AirOpsDecision.Deny("INSUFFICIENT_INFLIGHT_AIRCRAFT");
            }
            AirOpsDecision recoveryCheck = AirOpsRules.CanAcceptAircraft(host, hostSpec, aircraft, count, hostContext, true, true);
            if (!recoveryCheck.allowed)
            {
                return recoveryCheck;
            }
            entry.inFlightCount -= count;
            entry.recoveringCount += count;
            return AirOpsDecision.Ok();
        }

        public AirOpsDecision CompleteRecoveryToRearm(string hostPlatformId, string aircraftPrefab, int count)
        {
            if (count <= 0)
            {
                return AirOpsDecision.Deny("INVALID_COUNT");
            }
            AirPlatformRoster host;
            if (!this.TryGetPlatform(hostPlatformId, out host))
            {
                return AirOpsDecision.Deny("TARGET_NOT_FOUND");
            }
            AirInventoryEntry entry = host.GetEntry(aircraftPrefab);
            if (entry == null || entry.recoveringCount < count)
            {
                return AirOpsDecision.Deny("INSUFFICIENT_RECOVERING_AIRCRAFT");
            }
            entry.recoveringCount -= count;
            entry.rearmingCount += count;
            return AirOpsDecision.Ok();
        }

        public AirOpsDecision CompleteRearmToReady(string hostPlatformId, string aircraftPrefab, int count)
        {
            if (count <= 0)
            {
                return AirOpsDecision.Deny("INVALID_COUNT");
            }
            AirPlatformRoster host;
            if (!this.TryGetPlatform(hostPlatformId, out host))
            {
                return AirOpsDecision.Deny("TARGET_NOT_FOUND");
            }
            AirInventoryEntry entry = host.GetEntry(aircraftPrefab);
            if (entry == null || entry.rearmingCount < count)
            {
                return AirOpsDecision.Deny("INSUFFICIENT_REARMING_AIRCRAFT");
            }
            entry.rearmingCount -= count;
            entry.readyCount += count;
            return AirOpsDecision.Ok();
        }

        public int RecordInFlightLoss(string homePlatformId, string aircraftPrefab, int count)
        {
            if (count <= 0)
            {
                return 0;
            }
            AirPlatformRoster home;
            if (!this.TryGetPlatform(homePlatformId, out home))
            {
                return 0;
            }
            AirInventoryEntry entry = home.GetEntry(aircraftPrefab);
            if (entry == null || entry.inFlightCount <= 0)
            {
                return 0;
            }
            int removed = count < entry.inFlightCount ? count : entry.inFlightCount;
            entry.inFlightCount -= removed;
            home.PruneEmptyEntries();
            return removed;
        }

        public void TickLockouts(float deltaSeconds)
        {
            if (deltaSeconds <= 0f)
            {
                return;
            }
            for (int i = 0; i < this.platformOrder.Count; i++)
            {
                AirPlatformRoster roster;
                if (this.platformsById.TryGetValue(this.platformOrder[i], out roster) && roster.lockout != null)
                {
                    roster.lockout.Tick(deltaSeconds);
                }
            }
        }

        public int GetGlobalAircraftTotal(string aircraftPrefab = null)
        {
            int sum = 0;
            for (int i = 0; i < this.platformOrder.Count; i++)
            {
                AirPlatformRoster roster;
                if (!this.platformsById.TryGetValue(this.platformOrder[i], out roster))
                {
                    continue;
                }
                if (string.IsNullOrEmpty(aircraftPrefab))
                {
                    sum += roster.TotalCommittedCount();
                }
                else
                {
                    AirInventoryEntry entry = roster.GetEntry(aircraftPrefab);
                    if (entry != null)
                    {
                        sum += entry.TotalCommitted;
                    }
                }
            }
            return sum;
        }

        public bool VerifyInvariants(out string error)
        {
            error = string.Empty;
            if (this.platformsById.Count != this.platformOrder.Count)
            {
                error = "Platform dictionary and order list count mismatch.";
                return false;
            }
            long globalTotal = 0L;
            HashSet<string> orderedIds = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < this.platformOrder.Count; i++)
            {
                string id = this.platformOrder[i];
                AirPlatformRoster roster;
                if (string.IsNullOrEmpty(id) || !orderedIds.Add(id) || !this.platformsById.TryGetValue(id, out roster) || roster == null)
                {
                    error = "Invalid or duplicate platform entry for ordered id: " + id;
                    return false;
                }
                if (!string.Equals(roster.platformId, id, StringComparison.Ordinal))
                {
                    error = "Platform id mismatch: " + id + " vs " + roster.platformId;
                    return false;
                }
                if (roster.maxCapacity < 0)
                {
                    error = "Negative maxCapacity on platform: " + id;
                    return false;
                }
                if (roster.entries == null)
                {
                    error = "Missing inventory list on platform: " + id;
                    return false;
                }
                long total = 0L;
                HashSet<string> seenPrefabs = new HashSet<string>(StringComparer.Ordinal);
                for (int j = 0; j < roster.entries.Count; j++)
                {
                    AirInventoryEntry e = roster.entries[j];
                    if (e == null || string.IsNullOrEmpty(e.aircraftPrefab) || !seenPrefabs.Add(e.aircraftPrefab) ||
                        e.readyCount < 0 || e.rearmingCount < 0 || e.launchingCount < 0 || e.inFlightCount < 0 || e.recoveringCount < 0)
                    {
                        error = "Invalid or duplicate inventory entry on platform " + id;
                        return false;
                    }
                    // Cast before adding; the public count APIs are Int32 for compatibility.
                    total += (long)e.readyCount + e.rearmingCount + e.launchingCount + e.inFlightCount + e.recoveringCount;
                    if (total > int.MaxValue)
                    {
                        error = "Inventory count overflow on platform " + id;
                        return false;
                    }
                }
                if (roster.isOperational && total > roster.maxCapacity)
                {
                    error = "Committed aircraft (" + total + ") exceeds maxCapacity (" + roster.maxCapacity + ") on platform " + id;
                    return false;
                }
                globalTotal += total;
                if (globalTotal > int.MaxValue)
                {
                    error = "Global inventory count overflow.";
                    return false;
                }
            }
            HashSet<string> taskIds = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < this.activeTasks.Count; i++)
            {
                CampaignAirTask task = this.activeTasks[i];
                if (task == null || string.IsNullOrEmpty(task.taskId) || !taskIds.Add(task.taskId) ||
                    task.count <= 0 || string.IsNullOrEmpty(task.aircraftPrefab))
                {
                    error = "Invalid or duplicate task record.";
                    return false;
                }
            }
            return CampaignAirQueue.Validate(this, out error);
        }

        public AirOpsCampaignSavePayload ExportPayload()
        {
            AirOpsCampaignSavePayload payload = new AirOpsCampaignSavePayload();
            payload.schemaVersion = AirOpsCampaignSavePayload.CurrentSchemaVersion;
            payload.migratedFromLegacy = this.migratedFromLegacy;
            payload.nextTaskSeq = this.nextTaskSeq;
            for (int i = 0; i < this.platformOrder.Count; i++)
            {
                AirPlatformRoster roster;
                if (this.platformsById.TryGetValue(this.platformOrder[i], out roster))
                {
                    payload.platforms.Add(roster.Clone());
                }
            }
            for (int j = 0; j < this.activeTasks.Count; j++)
            {
                if (this.activeTasks[j] != null)
                {
                    payload.activeTasks.Add(this.activeTasks[j].Clone());
                }
            }
            return payload;
        }

        public bool ImportPayload(AirOpsCampaignSavePayload payload)
        {
            if (payload == null)
            {
                return false;
            }
            if (payload.schemaVersion <= 0 || payload.schemaVersion > AirOpsCampaignSavePayload.CurrentSchemaVersion)
            {
                return false;
            }

            AirOpsLedger staged = new AirOpsLedger();
            staged.migratedFromLegacy = payload.migratedFromLegacy;
            staged.nextTaskSeq = payload.nextTaskSeq >= 1 ? payload.nextTaskSeq : 1;

            HashSet<string> seenPlatformIds = new HashSet<string>(StringComparer.Ordinal);
            if (payload.platforms != null)
            {
                for (int i = 0; i < payload.platforms.Count; i++)
                {
                    AirPlatformRoster src = payload.platforms[i];
                    if (src == null || string.IsNullOrEmpty(src.platformId))
                    {
                        return false;
                    }
                    if (!seenPlatformIds.Add(src.platformId))
                    {
                        return false;
                    }
                    if (src.maxCapacity < 0 || src.deckCooldownSeconds < 0f)
                    {
                        return false;
                    }
                    if (src.entries != null)
                    {
                        HashSet<string> seenPrefabs = new HashSet<string>(StringComparer.Ordinal);
                        for (int j = 0; j < src.entries.Count; j++)
                        {
                            AirInventoryEntry e = src.entries[j];
                            if (e == null || string.IsNullOrEmpty(e.aircraftPrefab))
                            {
                                return false;
                            }
                            if (!seenPrefabs.Add(e.aircraftPrefab))
                            {
                                return false;
                            }
                            if (e.readyCount < 0 || e.rearmingCount < 0 || e.launchingCount < 0 || e.inFlightCount < 0 || e.recoveringCount < 0)
                            {
                                return false;
                            }
                        }
                    }
                    staged.UpsertPlatform(src.Clone());
                }
            }

            if (payload.activeTasks != null)
            {
                for (int k = 0; k < payload.activeTasks.Count; k++)
                {
                    CampaignAirTask t = payload.activeTasks[k];
                    if (t == null || t.count <= 0 || string.IsNullOrEmpty(t.aircraftPrefab))
                    {
                        return false;
                    }
                    staged.activeTasks.Add(t.Clone());
                }
            }

            string invariantError;
            if (!staged.VerifyInvariants(out invariantError))
            {
                return false;
            }

            this.Clear();
            this.migratedFromLegacy = staged.migratedFromLegacy;
            this.nextTaskSeq = staged.nextTaskSeq;
            for (int i = 0; i < staged.platformOrder.Count; i++)
            {
                string id = staged.platformOrder[i];
                this.platformOrder.Add(id);
                this.platformsById[id] = staged.platformsById[id];
            }
            for (int j = 0; j < staged.activeTasks.Count; j++)
            {
                this.activeTasks.Add(staged.activeTasks[j]);
            }
            return true;
        }
    }
}
