namespace WotsAirOps {
    // All durations are in campaign game seconds. Servicing batches run concurrently.
    internal static class SteamAirTimings {
        // The host resets each native slot to target-unavailable. Keep foreign stock,
        // over-slot transfers and inbound reservations; grant only genuine free seats.
        public static System.Collections.Generic.List<int> PortTargets(System.Collections.Generic.IList<int> caps,System.Collections.Generic.IList<int> ready,System.Collections.Generic.IList<int> busy,int other){
            var targets=new System.Collections.Generic.List<int>();long free=-System.Math.Max(0,other);
            for(int i=0;i<caps.Count;i++){int have=(i<ready.Count?System.Math.Max(ready[i],0):0)+(i<busy.Count?System.Math.Max(busy[i],0):0);targets.Add(have);free+=(long)System.Math.Max(0,caps[i])-have;}
            for(int i=0;i<caps.Count&&free>0;i++){int n=(int)System.Math.Min(free,System.Math.Max(0,caps[i]-targets[i]));targets[i]+=n;free-=n;}
            return targets;
        }
        public static float Seconds(CampaignOperation op,int n,bool fast,bool hasExtraPayload) {
            if(fast)return 0;
            if(op==CampaignOperation.Preparation)return hasExtraPayload?160:0;
            if(op==CampaignOperation.Supply)return 210;
            return (op==CampaignOperation.Takeoff?20f:30f)*System.Math.Max(1,n);
        }
    }
}
