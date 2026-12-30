namespace WotsAirOps {
    // Receipt invalidated: the aircraft are still airborne, not returned assets.
    internal static class SteamRecovery {
        internal static bool Release(CampaignAirTask t,AirInventoryEntry e,bool returning){
            if(t==null||t.Phase!=AirTaskPhase.Recovering||e==null||t.count<=0||e.recoveringCount<t.count)return false;
            e.inFlightCount+=t.count;e.recoveringCount-=t.count;
            t.Phase=returning?AirTaskPhase.Transferring:AirTaskPhase.Airborne;
            t.targetPlatformId=returning?t.homePlatformId:"";
            t.totalSeconds=t.remainingSeconds=0;t.deckTicket=0;t.deckClaimed=false;
            t.groundCompleted=0;t.groundScheduled=false;t.groundSlices.Clear();
            t.waitReason="";
            return true;
        }
    }
}