using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using WorldMapStrategyKit;
namespace WotsAirOps {
    // Sole adapter for the stock overnight auto-resume list. It stores only
    // already recovered game assets, and requests launch through the common queue.
    internal static class SteamAutoResume {
        const string Prefix="WOTS-AIROPS-RESUME/1:";
        [Serializable] sealed class Receipt {
            public string waveId=""; public string serviceId="";
            public string home="";
            public string aircraft="";
            public int count;
            public List<int> payload=new List<int>();
            public List<Vector2> autoPath=new List<Vector2>();
        }
        static List<string> Data(CampaignManager cm) {
            if(cm==null||cm.campaignData==null)return null;
            if(cm.campaignData.playerAirScoutData==null)cm.campaignData.playerAirScoutData=new List<string>();
            return cm.campaignData.playerAirScoutData;
        }
        public static void Install(Harmony h) {
            var m=AccessTools.Method(typeof(AutoPlayerManager),"LaunchAutoScouts",Type.EmptyTypes);
            var single=AccessTools.Method(typeof(AutoPlayerManager),"LaunchAutoScout",new[]{typeof(string)});
            if(m==null||single==null)throw new MissingMethodException("Stock automated resume");
            h.Patch(m,new HarmonyMethod(typeof(SteamAutoResume),"DeferAll"));
            h.Patch(single,new HarmonyMethod(typeof(SteamAutoResume),"DeferOne"));
        }
        static bool DeferAll(){return !AirOpsCampaignBridge.IsInitialized;}
        static bool DeferOne(string __0){
            if(!AirOpsCampaignBridge.IsInitialized)return true;
            var list=Data(CampaignManager.instance);if(list!=null&&!string.IsNullOrEmpty(__0))list.Add(__0);
            return false;
        }
        static string Home(MobileMapObject m){
            if(m.createdBy==null)return "";
            if(m.createdBy.Count==1)return AirPlatformId.ForAirfield(m.createdBy[0]);
            int n;if(m.createdBy.Count==2&&int.TryParse(m.createdBy[1],out n))return AirPlatformId.ForShip(m.createdBy[0],n);
            return "";
        }
        static Receipt NewReceipt(MobileMapObject m,int count){
            if(m==null||m.unitPrefabs==null||m.unitPrefabs.Count==0||count<=0)return null;
            string home=Home(m);
            if(string.IsNullOrEmpty(home))return null;
            return new Receipt{home=home,aircraft=m.unitPrefabs[0],count=count,
                payload=new List<int>(m.payload??new List<int>()),autoPath=new List<Vector2>(m.autoPath??new List<Vector2>())};
        }
        static string Encode(Receipt r){return Prefix+JsonUtility.ToJson(r);}
        static Receipt Decode(string row){
            if(string.IsNullOrEmpty(row))return null;
            if(row.StartsWith(Prefix,StringComparison.Ordinal))return JsonUtility.FromJson<Receipt>(row.Substring(Prefix.Length));
            // Native rows created before this adapter was installed are read by
            // the original serializer, but never launched by the native bypass.
            var temp=new GameObject("AirOpsAutoResumeReceipt");
            try {
                var m=temp.AddComponent<MobileMapObject>();JsonUtility.FromJsonOverwrite(row,m);
                return m.unitPrefabs==null?null:NewReceipt(m,m.unitPrefabs.Count);
            }finally{UnityEngine.Object.Destroy(temp);}
        }
        public static void Recovered(CampaignAirTask task,MobileMapObject m,string serviceId){
            if(m==null||!m.autoMove||m.currentFaction!=0)return;
            var list=Data(CampaignManager.instance);var rec=NewReceipt(m,1);
            if(rec!=null&&list!=null){rec.home=task.homePlatformId;rec.serviceId=serviceId;list.Add(Encode(rec));}
        }
        static long sampledSecond=-1; static int sampledEpoch=-1;
        public static void Tick(CampaignManager cm) {
            if(!AirOpsCampaignBridge.IsInitialized||CampaignInterface.instance==null||cm==null||cm.campaignData==null)return;
            var list=Data(cm);if(list==null||list.Count==0)return;
            long second=CampaignInterface.instance.dateTime.Ticks/TimeSpan.TicksPerSecond;int epoch=AirOpsCampaignBridge.SessionEpoch;
            if(second==sampledSecond&&epoch==sampledEpoch)return;sampledSecond=second;sampledEpoch=epoch;
            bool dayOps=cm.campaignData.airOpHours[CampaignInterface.instance.dateTime.Hour];
            var ledger=AirOpsCampaignBridge.Ledger;var queue=new CampaignAirQueue(ledger,new CampaignAirWorld(cm));
            for(int i=list.Count-1;i>=0;i--){
                Receipt rec;
                try{rec=Decode(list[i]);}catch(Exception){continue;}
                if(rec==null||rec.count<=0||string.IsNullOrEmpty(rec.home)||string.IsNullOrEmpty(rec.aircraft))continue;
                if(!string.IsNullOrEmpty(rec.waveId)){
                    bool alive=false;
                    foreach(var task in ledger.ActiveTasks)
                        if(task.waveId==rec.waveId&&CampaignAirQueue.BeforeTakeoff(task)){alive=true;break;}
                    // A user may cancel a prepared remainder. Never recreate it.
                    if(!alive)list.RemoveAt(i);
                    continue;
                }
                AirPlatformRoster r;
                if(!ledger.TryGetPlatform(rec.home,out r)||!r.isOperational)continue;
                string hull;int slot;
                if(!dayOps&&!(WotsExtendedTrainer.CarrierWeather.Enabled&&AirPlatformId.TryParseShip(rec.home,out hull,out slot)&&Utilities.IsCarrier(hull)))continue;
                var e=r.GetEntry(rec.aircraft);
                if(e==null||e.readyCount<rec.count)continue;
                bool servicing=false;
                if(!string.IsNullOrEmpty(rec.serviceId))
                    foreach(var task in ledger.ActiveTasks)if(task.taskId==rec.serviceId){servicing=true;break;}
                if(servicing)continue;
                string wave;
                var d=queue.Dispatch(rec.home,"",rec.aircraft,rec.count,"",rec.payload,out wave);
                if(!d.allowed)continue;
                rec.waveId=wave;list[i]=Encode(rec);queue.SetLaunch(wave,true);
            }
        }
        public static void Spawned(CampaignAirTask task,MobileMapObject m){
            var list=Data(CampaignManager.instance);
            if(list==null||m==null||string.IsNullOrEmpty(task.waveId))return;
            for(int i=list.Count-1;i>=0;i--){
                string row=list[i];
                if(string.IsNullOrEmpty(row)||!row.StartsWith(Prefix,StringComparison.Ordinal))continue;
                Receipt rec;
                try{rec=Decode(row);}catch(Exception){continue;}
                if(rec==null||rec.waveId!=task.waveId)continue;
                rec.count-=task.count;if(rec.count<=0)list.RemoveAt(i);else list[i]=Encode(rec);
                // The real stock object is already registered. Delegate existing
                // game's repeated-course continuation; failure leaves one ordinary
                // visible game object, not another inventory issue or phantom.
                try {
                    m.autoMove=true;m.currentCampaignAction=0;
                    m.autoPath=new List<Vector2>(rec.autoPath??new List<Vector2>());
                    var ui=CampaignInterface.instance;
                    if(AirPlatformId.IsAirfield(rec.home))m.mapWaypoints=new List<Vector2>(m.autoPath);
                    else ui.CalculateAutoWaypoints(m.gameObjectAnimator,0);
                    if(m.mapWaypoints!=null&&m.mapWaypoints.Count>0)
                        ui.MoveMobileToDestination(m.gameObjectAnimator,m.mapWaypoints[0],false,false);
                    else m.autoMove=false;
                }catch(Exception ex){m.autoMove=false;Debug.LogWarning("[WotsAirOps] Native auto-resume continuation unavailable: "+ex.Message);}
                return;
            }
        }
    }
}
