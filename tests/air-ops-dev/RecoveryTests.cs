using System;
using WotsAirOps;
static class RecoveryTests {
    static int n;
    static void Check(bool b,string k){if(!b)throw new Exception(k);n++;}
    static CampaignAirTask Task(){return new CampaignAirTask{taskId="x",count=2,homePlatformId="base",targetPlatformId="base",Phase=AirTaskPhase.Recovering,remainingSeconds=5,totalSeconds=30,deckTicket=4,deckClaimed=true,nativeBound=true};}
    static void Main(){
        foreach(bool returning in new[]{true,false}){
            var t=Task();var e=new AirInventoryEntry{inFlightCount=3,recoveringCount=2,readyCount=7,rearmingCount=1};
            Check(SteamRecovery.Release(t,e,returning),"release");
            Check(e.inFlightCount==5&&e.recoveringCount==0,"transfer existing claim");
            Check(e.readyCount==7&&e.rearmingCount==1,"receipt not manufactured");
            Check(t.Phase==(returning?AirTaskPhase.Transferring:AirTaskPhase.Airborne),"phase");
            Check(t.targetPlatformId==(returning?"base":""),"route");
            Check(t.deckTicket==0&&!t.deckClaimed&&t.remainingSeconds==0&&t.totalSeconds==0,"release lane and old clock");
            Check(t.nativeBound&&t.count==2,"preserve live identity");
            Check(!SteamRecovery.Release(t,e,returning)&&e.inFlightCount==5,"idempotent cancel");
        }
        var bad=Task();var partial=new AirInventoryEntry{recoveringCount=1};
        Check(!SteamRecovery.Release(bad,partial,false)&&bad.Phase==AirTaskPhase.Recovering&&partial.inFlightCount==0,"fail closed invalid claim");
        Console.WriteLine("Recovery state tests PASS "+n);
    }
}