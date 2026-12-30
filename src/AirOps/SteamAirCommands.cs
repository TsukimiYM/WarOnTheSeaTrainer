using System.Collections.Generic;
namespace WotsAirOps {
    // Both native buttons submit a game-state reservation. Never create or
    // debit the stock map object here; the shared queue owns those operations.
    internal static class SteamAirCommands {
        public static AirOpsDecision QueueLaunch(CampaignAirQueue queue,string platform,string plane,int count,string label,List<int> payload,out string id) {
            var decision=queue.Dispatch(platform,"",plane,count,label,payload,out id);
            if(!decision.allowed)return decision;
            decision=queue.SetLaunch(id,true);
            if(!decision.allowed)queue.Cancel(id);
            return decision;
        }
    }
}
