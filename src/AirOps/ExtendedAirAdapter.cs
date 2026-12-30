using System;
using System.Collections.Generic;
using WotsTrainer109A;
using WorldMapStrategyKit;

namespace WotsAirOps {
    internal static class ExtendedAirAdapter {
        internal static List<string> Types(UnitData hull,MobileMapObject ship,int slot) {
            return hull==null?null:CarrierTools.ReadTypes(hull,ship,slot);
        }
        internal static List<int> Capacity(UnitData hull,MobileMapObject ship,int slot) {
            return hull==null?null:CarrierTools.ReadCapacity(hull,ship,slot);
        }
        internal static bool PlatformBusy(AirOpsLedger book,string id) {
            foreach(var t in book.ActiveTasks)if(CampaignAirQueue.Ours(t)&&
                (id==t.homePlatformId||id==t.targetPlatformId||id==t.sourcePlatformId))return true;
            AirPlatformRoster r;if(!book.TryGetPlatform(id,out r))return false;
            foreach(var e in r.entries)if(e.launchingCount>0||e.inFlightCount>0||e.recoveringCount>0||e.rearmingCount>0)return true;
            return false;
        }
        internal static void Guard(string id) {
            if(!AirOpsCampaignBridge.IsInitialized)return;
            AirOpsCampaignBridge.ReconcilePlatformsWithCampaign(CampaignManager.instance);
            if(AirOpsCampaignBridge.HasPreservedUnknownVersion||PlatformBusy(AirOpsCampaignBridge.Ledger,id))
                throw new InvalidOperationException(TrainerLocale.T("base_air.msg.busy"));
        }
        internal static bool ExistingForeign(AirPlatformRoster r,List<string> prior,List<string> next){
            if(r==null)return false;
            foreach(var type in next)if(!prior.Contains(type)){var e=r.GetEntry(type);if(e!=null&&e.TotalCommitted>0)return true;}
            return false;
        }
        internal static void GuardCollision(string id,List<string> prior,List<string> next){
            AirPlatformRoster r;if(AirOpsCampaignBridge.IsInitialized&&AirOpsCampaignBridge.Ledger.TryGetPlatform(id,out r)&&ExistingForeign(r,prior,next))
                throw new InvalidOperationException(TrainerLocale.T("carrier.msg.foreign_stock"));
        }
        internal static void Edited(CampaignManager cm,string id,List<string> prior) {
            AirPlatformRoster r;if(!AirOpsCampaignBridge.IsInitialized||!AirOpsCampaignBridge.Ledger.TryGetPlatform(id,out r))return;
            // Explicit edits replace the old mapped slots; foreign ready stock stays intact.
            foreach(var type in prior){var e=r.GetEntry(type);if(e!=null)r.entries.Remove(e);}
            r.maxCapacity=0;AirOpsCampaignBridge.ReconcilePlatformsWithCampaign(cm);
        }
        [ThreadStatic] internal static bool CheckingPanelOrigin;
        internal static bool CheckLaunchGate(CampaignInterface ui,MobileMapObject origin) {
            bool previous=CheckingPanelOrigin;CheckingPanelOrigin=true;
            try{return ui.CheckAirAllowed(origin);}finally{CheckingPanelOrigin=previous;}
        }
        internal static bool WeatherOverride {get{return CarrierWeather.Enabled;}}
        internal static bool Fast {get{return LegacyTools.FastLaunch;}}
        internal static bool FastDuration(CampaignOperation op) {
            return Fast&&(op==CampaignOperation.Preparation||op==CampaignOperation.Supply);
        }
        internal static void FinishAlreadyRunning(AirOpsLedger book){
            foreach(var t in book.ActiveTasks){
                if(!CampaignAirQueue.Ours(t)||!t.groundScheduled||(t.Phase!=AirTaskPhase.Preparing&&t.Phase!=AirTaskPhase.Rearming))continue;
                foreach(var s in t.groundSlices)t.groundCompleted+=s.count;
                t.groundSlices.Clear();t.remainingSeconds=t.totalSeconds=0;
                if(t.groundCompleted<t.count)t.waitReason="GROUND_QUEUE";
            }
        }
        internal static void ProtectPortSlots(AirPlatformRoster roster,List<string> types,List<int> caps,List<int> ready,int[] native,List<int> held,int arriving=0) {
            if(types==null||caps==null||ready==null||native==null||native.Length!=types.Count||caps.Count<types.Count||ready.Count<types.Count)return;
            long total=0;for(int i=0;i<native.Length;i++){
                int max=Math.Max(0,caps[i]);long busy=(long)native[i]+held[i];
                native[i]=(int)Math.Max(0,Math.Min(max,busy));total+=Math.Max(0,(long)max-native[i]-ready[i]);
            }
            // Do not let ordinary port resupply create replacement aircraft in space
            // already occupied by transferred non-native aircraft or incoming commitments.
            long excess=Math.Max(0,total-Math.Max(0,roster.FreeCapacity()-arriving));
            for(int i=native.Length-1;i>=0&&excess>0;i--){
                var take=(int)Math.Min(excess,Math.Max(0,(long)caps[i]-native[i]-ready[i]));native[i]+=take;excess-=take;
            }
        }
        internal static int[] PortUnavailable(CampaignManager cm,string prefab,int instance,int faction) {
            var result=cm.GetShipAircraftAlreadyInAir(prefab,instance,faction);
            if(faction!=0||!AirOpsCampaignBridge.IsInitialized||result==null)return result;
            var id=AirPlatformId.ForShip(prefab,instance);AirPlatformRoster r;
            var book=AirOpsCampaignBridge.Ledger;if(!book.TryGetPlatform(id,out r))return result;
            int slot;var go=cm.GetGameObjectAnimatorContainingShip(cm.playerMobile,prefab,instance,out slot);
            if(go==null||go.mobileMapObject==null||slot<0)return result;
            var m=go.mobileMapObject;var hull=FleetTools.Data(prefab);var types=Types(hull,m,slot);var caps=Capacity(hull,m,slot);
            if(types==null||types.Count!=result.Length)return result;
            var held=new List<int>(new int[types.Count]);
            foreach(var t in book.ActiveTasks)if(CampaignAirQueue.Ours(t)&&t.homePlatformId==id){
                int i=types.IndexOf(t.aircraftPrefab);
                if(i>=0&&!NativeCampaignFlights.VisibleToNativeCount(cm,t,prefab,instance))held[i]+=t.count;
            }
            int arriving=0;foreach(var t in book.ActiveTasks)if(CampaignAirQueue.Ours(t)&&CampaignAirQueue.BeforeTakeoff(t)&&t.targetPlatformId==id&&t.homePlatformId!=id)arriving+=t.count;
            ProtectPortSlots(r,types,caps,CarrierTools.CurrentCounts(m,slot),result,held,arriving);
            return result;
        }
    }
    public static partial class NativeCampaignFlights {
        internal static bool VisibleToNativeCount(CampaignManager cm,CampaignAirTask task,string ship,int instance){
            MobileMapObject m;if(!groups.TryGetValue(task.taskId,out m)||m==null||m.gameObjectAnimator==null||cm.playerMobile==null||
                !cm.playerMobile.Contains(m.gameObjectAnimator)||m.createdBy==null||m.createdBy.Count!=2||
                m.unitPrefabs==null||m.unitPrefabs.Count==0||m.unitPrefabs[0]!=task.aircraftPrefab)return false;
            return m.createdBy[0]==ship&&m.createdBy[1]==instance.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
    }
}
